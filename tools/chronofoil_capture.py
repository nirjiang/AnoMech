"""Read a Chronofoil capture as the server-to-client Zone IPC segments of an ARealmRecorded replay,
(opcode, ms, actor, data), for replay_action_effects.py.

Formats, from Chronofoil.CaptureFile 535b183 (CaptureWriter.cs, Proto/ChronofoilCaptureFile.proto,
Binary/Packet/*.cs), Chronofoil.CLI 3550e86 (RawCaptureWriter.cs, Resources/raw_capture_file.ksy) and
Chronofoil.Plugin 9e2a93b (Capture/IO/CaptureHookManager.cs):

  .cfcap/.ccfcap      zip of VersionInfo and CaptureInfo (varint-delimited protobuf) and Data, zstd of
                      delimited CaptureFrame {1: header {1: protocol, 2: direction}, 2: frame}. Reading
                      Data needs Python 3.14's compression.zstd.
  .rawcfcap/.rawccfcap what `cfcli cf raw --capture` writes: per frame, protocol u8, direction u8, the
                      frame. It has no version info, so the capture it came from must sit beside it.
  frame               a 40-byte header (time ms u64 @0x10, size u32 @0x18, segment count u16 @0x1E,
                      compression u8 @0x21), then segments: size u32, source actor u32, target actor
                      u32, type u16, padding u16; an IPC segment (type 3) then has 0x14 u16, opcode u16,
                      padding u16 and 10 bytes the two sources place differently, before its data. The
                      plugin stores frames decompressed and drops compressed ones.

Protocol 1 (Zone) with direction 1 (Rx) is server to client. The source actor is the actor a packet is
about, as the replay's actor (Kawari 16ecb8c servers/world/src/zone_connection/mod.rs send_ipc_from).

Only captures with VersionInfo dx11Revision equal to the 7.58 replays' header build are read. The
opcodes and wire sizes below are Kawari 16ecb8c resources/data/opcodes.yml, for game version
2026.11.03.0000.0000; the 7.58 replays use the same opcodes. The replays omit the last four zero
padding bytes of ActionEffect1 and AoeEffect8. Kawari has no ActionEffect16/24/32, so those are not
read. Any other opcode is skipped.
"""
import collections, io, os, struct, zipfile

try:
    from compression import zstd
except ImportError:
    zstd = None

EXTENSIONS = (".cfcap", ".ccfcap", ".rawcfcap", ".rawccfcap")
RAW_TO_ARCHIVE = {".rawcfcap": ".cfcap", ".rawccfcap": ".ccfcap"}
ZONE, RX, IPC = 1, 1, 3
FRAME_HEADER, SEGMENT_HEADER, IPC_HEADER = 40, 16, 16
ACTION_EFFECTS = {400: 1, 563: 8}
RESULT_BASIC, RESULT_FULL, ACTOR_CONTROL, NPC_SPAWN = 586, 659, 735, 374
# opcode: (wire size, replay size)
WIRE = {
    400: (124, 120),  # ActionEffect1
    563: (636, 632),  # AoeEffect8
    RESULT_BASIC: (24, 24),
    RESULT_FULL: (96, 96),
    ACTOR_CONTROL: (24, 24),
    NPC_SPAWN: (656, 656),
}
NOTE = "ActionEffect16/24/32 not read (no Kawari wire layout)"


def varint(read):
    value = 0
    for shift in range(0, 64, 7):
        byte = read(1)
        if not byte:
            if shift == 0:
                return None
            raise ValueError("truncated capture data")
        if shift == 63 and byte[0] > 1:
            raise ValueError("protobuf varint exceeds 64 bits")
        value |= (byte[0] & 0x7F) << shift
        if byte[0] < 0x80:
            return value


def exactly(stream, size):
    if size is None:
        raise ValueError("truncated capture data")
    data = stream.read(size)
    if len(data) != size:
        raise ValueError("truncated capture data")
    return data


def message(data):
    fields, o = collections.defaultdict(list), io.BytesIO(data)
    while o.tell() < len(data):
        key = varint(o.read)
        kind = key & 7
        if kind == 0:
            value = varint(o.read)
        elif kind == 2:
            value = exactly(o, varint(o.read))
        elif kind in (1, 5):
            value = exactly(o, 8 if kind == 1 else 4)
        else:
            raise ValueError(f"unknown protobuf wire type {kind}")
        if value is None:
            raise ValueError("truncated capture data")
        fields[key >> 3].append(value)
    return fields


def delimited(stream):
    while (size := varint(stream.read)) is not None:
        yield message(exactly(stream, size))


def version_info(path, build):
    try:
        with zipfile.ZipFile(path) as archive:
            names = set(archive.namelist())
            if not {"VersionInfo", "CaptureInfo", "Data"} <= names:
                raise ValueError("not a Chronofoil capture: no VersionInfo, CaptureInfo and Data")
            with archive.open("VersionInfo") as version:
                info = next(delimited(version), None)
    except zipfile.BadZipFile:
        raise ValueError("not a Chronofoil capture: not a zip") from None
    revision = (info or {}).get(3, [None])[0]
    if revision != build:
        raise ValueError(f"old or unknown layout: capture build {revision}, not 7.58's {build}")
    game = info.get(6, [b"?"])[0]
    if not isinstance(game, bytes):
        raise ValueError("invalid game version field")
    return game.decode(errors="replace")


def frames(path, raw):
    if raw:
        with open(path, "rb") as f:
            end = os.fstat(f.fileno()).st_size
            while head := f.read(2):
                header = f.read(FRAME_HEADER)
                if len(head) != 2 or len(header) != FRAME_HEADER:
                    raise ValueError("truncated raw capture")
                size = struct.unpack_from("<I", header, 0x18)[0]
                if size < FRAME_HEADER or size - FRAME_HEADER > end - f.tell():
                    raise ValueError("truncated raw capture")
                yield head[0], head[1], header + exactly(f, size - FRAME_HEADER)
        return
    if zstd is None:
        raise ValueError("reading .cfcap needs Python 3.14 (compression.zstd); or convert it with `cfcli cf raw`")
    try:
        with zipfile.ZipFile(path) as archive, archive.open("Data") as data_entry, zstd.ZstdFile(data_entry) as data:
            for capture_frame in delimited(data):
                header_bytes, frame = capture_frame.get(1, [None])[0], capture_frame.get(2, [None])[0]
                if not isinstance(header_bytes, bytes) or not isinstance(frame, bytes):
                    raise ValueError("invalid capture frame fields")
                header = message(header_bytes)
                yield header.get(1, [0])[0], header.get(2, [0])[0], frame
    except (zstd.ZstdError, EOFError, zipfile.BadZipFile, OverflowError) as error:
        raise ValueError(f"invalid Chronofoil Data: {error}") from None


def read_segments(path, build):
    stem, extension = os.path.splitext(path)
    packed = RAW_TO_ARCHIVE.get(extension.lower())
    source = stem + packed if packed else path
    try:
        game = version_info(source, build)
    except FileNotFoundError:
        if source == path:
            raise
        raise ValueError(f"no version info: keep {source} that `cfcli cf raw` converted beside it") from None
    segments, start = [], None
    for protocol, direction, frame in frames(path, raw=packed is not None):
        if len(frame) < FRAME_HEADER or struct.unpack_from("<I", frame, 0x18)[0] != len(frame):
            raise ValueError("frame size does not match its header")
        if frame[0x21]:
            raise ValueError(f"compressed frame (type {frame[0x21]})")
        if protocol != ZONE or direction != RX:
            continue
        ms = struct.unpack_from("<Q", frame, 0x10)[0]
        start = ms if start is None else start
        o = FRAME_HEADER
        for _ in range(struct.unpack_from("<H", frame, 0x1E)[0]):
            if o + SEGMENT_HEADER > len(frame):
                raise ValueError("segment overruns its frame")
            size, actor, _, kind = struct.unpack_from("<IIIH", frame, o)
            if size < SEGMENT_HEADER or o + size > len(frame):
                raise ValueError("segment overruns its frame")
            segment, o = frame[o:o + size], o + size
            if kind != IPC:
                continue
            if size < SEGMENT_HEADER + IPC_HEADER or struct.unpack_from("<HxxH", segment, SEGMENT_HEADER) != (0x14, 0):
                raise ValueError("IPC header is not 0x14 with zero padding")
            op = struct.unpack_from("<H", segment, SEGMENT_HEADER + 2)[0]
            if op not in WIRE:
                continue
            data, (wire, kept) = segment[SEGMENT_HEADER + IPC_HEADER:], WIRE[op]
            if len(data) != wire:
                raise ValueError(f"unknown layout: opcode {op} is {len(data)} bytes, not Kawari's {wire}")
            if any(data[kept:]):
                raise ValueError(f"opcode {op}: nonzero padding after byte {kept}")
            segments.append((op, ms - start, actor, data[:kept]))
        if o != len(frame):
            raise ValueError("segments do not fill their frame")
    return segments, [f"game {game}", NOTE]
