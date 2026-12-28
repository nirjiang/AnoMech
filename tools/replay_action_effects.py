"""Pair the ActionEffects of ARealmRecorded .dat replays with the EffectResult(Basic) packets that
confirm them, and print statistics for chosen actions or effect types: how many actions and target
entries, where an effect sits in a target's list, its params and amounts, which confirmation each
target got (same global sequence, entity and target index), its delay and the HP it carries.

Opcodes change every game build, so the packets are found by shape, as in
replay_export_duty_init.py. The layouts were read from 7.58 FRU replays and checked against Kawari
16ecb8c (core/src/ipc/zone/server/action_effect.rs, effect_result.rs, mod.rs):

  ActionEffect{1,8,16,24,32}: header 0x2A bytes (action u32 @0x08, global sequence u32 @0x0C,
      animation lock f32 @0x10, action type u8 @0x1F, target count u8 @0x21), then 8 entries of
      8 bytes (type, param0..param4, value u16) per target slot from 0x2A, then the target ids
      (u64) from the next 8-byte boundary. ActionEffect1/8 were checked against Kawari. Replays support
      16/24 through matching confirmations above index 7; 32 was not observed. ActionEffect1/8 replay
      segments are 4 bytes shorter than Kawari's sizes.
  EffectResultBasic (24 bytes): count, global sequence @0x04, entity @0x08, HP @0x0C, and the
      target index u8 @0x10, which Kawari leaves unnamed; target_index_matches checks it.
  EffectResult (96 bytes): as Basic, max HP @0x10, MP @0x14, target index @0x16, shield @0x18,
      status entry count @0x19 and up to four 16-byte status entries (id u16 @2, param @4,
      duration f32 @8, source @12) from 0x1C.
  Either can be sent on another actor than its entity, the source of a player's hit, and then
      carries that actor's HP. confirmed_on_other_owner counts targets with these packets, separately
      from confirmed, which counts targets with their own confirmation. A target can have both.

A replay of another header version, or with no ActionEffect of these sizes, is reported as an old or
unknown layout and skipped; a missing confirmation packet is reported too. Only
entity ids are printed, never names.

Confirmation statistics omit reused global sequences because their action instances can be ambiguous.

A Chronofoil capture (.cfcap/.ccfcap, or the .rawcfcap/.rawccfcap of `cfcli cf raw --capture`) is read
in place of a replay through chronofoil_capture.py: its server-to-client Zone segments of the same
build, ms from its first. It has no ActionEffect16/24/32.

Usage:
    python tools/replay_action_effects.py <replay.dat|capture> [...] [--action ID ...] [--effect TYPE ...]
        [--targets N] [--target-npc BNPCBASE] [--target-status ID] [--source player|npc] [--zero-damage]
        [--status ID] [--samples N] [--json]
        [--expect KEY=VALUE ...]

--action and --effect take decimal or 0x hex. --effect keeps the target entries holding one of
those types; --zero-damage keeps damage (0x03) entries of amount 0. --targets keeps actions with
exactly N targets, --source those of a player or an NPC source, and --target-npc the target
entries on an NPC spawned with that BNpcBase.
--target-status keeps targets with an observed GainEffect still active, based on packet order.
--status counts the actions whose source puts that status in an EffectResult of the same sequence,
and those with an ActorControl GainEffect (0x14) or LoseEffect (0x15) of it on the source or a
target in the same millisecond. Each --expect compares a printed statistic and exits 1 when any
differs.

The ten 7.58 FRU replays of 2026-11-07 to 11-14 give, for example:
    --action 40265 --targets 8 --expect actions=19 targets=152 "confirm_hp=1 (n=152)"
        "confirmation_kind=basic (n=132), full (n=20)" "confirm_delay_ms_basic=732..1189 median 980"
    --action 24290 --status 2606 --expect actions=507 "amount=262 (n=507)" status_gain_same_ms=506
    --action 24291 24314 37034 --status 2606 --expect actions=502 status_lose_same_ms=502
    --zero-damage --target-npc 17829 --target-status 775 --source player --expect targets=142 confirmed=41
        confirmed_on_other_owner=25 "action_effect_capacity=1 (n=88), 8 (n=46), 16 (n=8)"
"""
import argparse, collections, json, os, statistics, struct, sys

import chronofoil_capture
from replay_export_duty_init import DATA_START, actor_control_op, npc_spawn_op, read_segments

# The header's build number at 0x10 in the 7.58 replays the layouts were read from, converted ones too.
LAYOUT_VERSION = 0x00D975A5
ACTION_EFFECT_SIZES = {120: 1, 632: 8, 1208: 16, 1784: 24, 2360: 32}
EFFECTS_OFFSET = 0x2A
EFFECTS_PER_TARGET = 8
BASIC_SIZE, FULL_SIZE = 24, 96
DAMAGE, LARGE_VALUE, AT_SOURCE = 0x03, 0x40, 0x80
AC_GAIN_EFFECT, AC_LOSE_EFFECT = 0x14, 0x15
SHAPE_SHARE = 0.95


def u16(b, o): return struct.unpack_from("<H", b, o)[0]
def u32(b, o): return struct.unpack_from("<I", b, o)[0]
def f32(b, o): return struct.unpack_from("<f", b, o)[0]


def number(text): return int(text, 0)


def amount(entry):
    _, _, _, _, p3, p4, value = entry
    return value | (p3 << 16 if p4 & LARGE_VALUE else 0)


# ---------------------------------------------------------------- opcode identification

def action_effect_ops(by_op):
    ops = {}
    for op, packets in by_op.items():
        sizes = {len(b) for _, _, b in packets}
        if len(sizes) != 1 or (size := sizes.pop()) not in ACTION_EFFECT_SIZES:
            continue
        cap = ACTION_EFFECT_SIZES[size]
        sane = sum(b[0x21] <= cap and b[0x1F] <= 20 and 0 <= f32(b, 0x10) < 30 for _, _, b in packets)
        if sane >= SHAPE_SHARE * len(packets):
            ops[op] = cap
    return ops


def result_op(by_op, size, sequences):
    # Naming the sequences the ActionEffects carry, mostly sent on the entity they confirm (a full
    # EffectResult in 7.58 FRU is on it about three times in four).
    best = None
    for op, packets in by_op.items():
        if any(len(b) != size for _, _, b in packets):
            continue
        on_actor = sum(u32(b, 8) == actor for _, actor, b in packets)
        known = sum(u32(b, 4) in sequences for _, _, b in packets)
        if known >= SHAPE_SHARE * len(packets) and on_actor >= len(packets) / 2 and (best is None or known > best[0]):
            best = (known, op)
    return best and best[1]


# ---------------------------------------------------------------- parsing

def parse(path, target_status=None):
    notes = []
    is_capture = path.lower().endswith(chronofoil_capture.EXTENSIONS)
    if is_capture:
        try:
            segments, notes = chronofoil_capture.read_segments(path, LAYOUT_VERSION)
        except ValueError as error:
            return None, str(error)
    else:
        with open(path, "rb") as f:
            header = f.read(DATA_START)
        if len(header) < DATA_START or not header.startswith(b"FFXIVREPLAY"):
            return None, "invalid or truncated FFXIVREPLAY header"
        data_size = struct.unpack_from("<i", header, 0x48)[0]
        if data_size <= 0 or DATA_START + data_size > os.path.getsize(path):
            return None, "missing or truncated replay data"
        version = u32(header, 0x10)
        if version != LAYOUT_VERSION:
            return None, f"old or unknown layout: header version 0x{version:08X}, not 7.58's 0x{LAYOUT_VERSION:08X}"
        segments = read_segments(path)
    by_op = collections.defaultdict(list)
    for op, ms, actor, b in segments:
        by_op[op].append((ms, actor, b))
    if is_capture:
        ae_ops = {op: capacity for op, capacity in chronofoil_capture.ACTION_EFFECTS.items() if op in by_op}
        ac = chronofoil_capture.ACTOR_CONTROL if chronofoil_capture.ACTOR_CONTROL in by_op else None
        npc = chronofoil_capture.NPC_SPAWN if chronofoil_capture.NPC_SPAWN in by_op else None
    else:
        ae_ops = action_effect_ops(by_op)
        ac, npc = actor_control_op(by_op), npc_spawn_op(by_op)
    if not ae_ops:
        return None, f"unknown layout: no ActionEffect of size {sorted(ACTION_EFFECT_SIZES)}"
    actions = []
    bnpc_base = {}
    active_status = set()
    for op, ms, actor, b in segments:
        if op == npc and len(b) == 656:
            bnpc_base[actor] = u32(b, 0x40)
            active_status.discard(actor)
        if target_status is not None and op == ac and len(b) == 24 and u32(b, 4) == target_status:
            category = u16(b, 0)
            if category == AC_GAIN_EFFECT:
                active_status.add(actor)
            elif category == AC_LOSE_EFFECT:
                active_status.discard(actor)
        if (cap := ae_ops.get(op)) is None:
            continue
        count = b[0x21]
        if count > cap or b[0x1F] > 20 or not 0 <= f32(b, 0x10) < 30:
            continue
        ids_at = (EFFECTS_OFFSET + cap * EFFECTS_PER_TARGET * 8 + 7) & ~7
        targets = []
        for i in range(count):
            base = EFFECTS_OFFSET + i * EFFECTS_PER_TARGET * 8
            entries = [struct.unpack_from("<6BH", b, base + k * 8) for k in range(EFFECTS_PER_TARGET)]
            target = u32(b, ids_at + i * 8)
            targets.append((target, entries, bnpc_base.get(target), target in active_status))
        actions.append(dict(ms=ms, source=actor, action=u32(b, 8), sequence=u32(b, 0xC), lock=f32(b, 0x10),
                            action_type=b[0x1F], capacity=cap, targets=targets))
    counts = collections.Counter(a["sequence"] for a in actions)
    reused = {sequence for sequence, count in counts.items() if count > 1}
    if reused:
        notes.append(f"{len(reused)} reused global sequences omitted from confirmation matching")
    if is_capture:
        basic = chronofoil_capture.RESULT_BASIC if chronofoil_capture.RESULT_BASIC in by_op else None
        full = chronofoil_capture.RESULT_FULL if chronofoil_capture.RESULT_FULL in by_op else None
    else:
        basic, full = result_op(by_op, BASIC_SIZE, counts), result_op(by_op, FULL_SIZE, counts)
    results = collections.defaultdict(list)  # by global sequence: (entity, result)
    for op, kind, index_at in ((basic, "basic", 0x10), (full, "full", 0x16)):
        for ms, actor, b in by_op.get(op, []) if op is not None else []:
            sequence = u32(b, 4)
            if sequence in reused:
                continue
            statuses = []
            if kind == "full":
                statuses = [(u16(b, 0x1C + i * 16 + 2), u32(b, 0x1C + i * 16 + 12)) for i in range(min(b[0x19], 4))]
            results[sequence].append((u32(b, 8), dict(ms=ms, owner=actor, kind=kind, hp=u32(b, 0xC), index=b[index_at],
                                                      statuses=statuses)))
    notes += [f"no {label} packet identified" for label, opcode in (("EffectResultBasic", basic), ("EffectResult", full))
              if opcode is None]
    # ActorControl GainEffect/LoseEffect: status id in its first parameter, on the one it changes.
    status_changes = collections.defaultdict(set)
    for ms, actor, b in by_op.get(ac, []) if ac is not None else []:
        if len(b) == 24 and u16(b, 0) in (AC_GAIN_EFFECT, AC_LOSE_EFFECT):
            status_changes[(ms, actor)].add((u16(b, 0), u32(b, 4)))
    if ac is None:
        notes.append("no ActorControl packet identified")
    if npc is None:
        notes.append("no NpcSpawn packet identified")
    return dict(actions=actions, results=results, status_changes=status_changes,
                ops=dict(action_effect=sorted(ae_ops), basic=basic, full=full)), "; ".join(notes)


# ---------------------------------------------------------------- statistics

def span(values):
    if not values:
        return "-"
    return f"{min(values)}..{max(values)} median {statistics.median(values):g}"


def top(counter, n=6):
    return ", ".join(f"{k} (n={v})" for k, v in counter.most_common(n)) or "-"


def keep_entry(entry, args):
    if args.zero_damage and not (entry[0] == DAMAGE and amount(entry) == 0):
        return False
    return not args.effect or entry[0] in args.effect


def analyse(replays, args):
    stats = dict.fromkeys(("actions", "source_player", "source_npc", "targets", "entries", "target_is_source",
                          "confirmed", "confirmed_on_other_owner", "unconfirmed", "target_index_checked",
                          "target_index_matches"), 0)
    if args.status is not None:
        stats.update(status_in_effect_result=0, status_gain_same_ms=0, status_lose_same_ms=0)
    effect_at, params, values, hps, kinds, flags = (collections.Counter() for _ in range(6))
    delay_list, by_action, by_capacity = [], collections.Counter(), collections.Counter()
    kind_delays = collections.defaultdict(list)
    samples = []
    for name, data in replays:
        for a in data["actions"]:
            if args.action and a["action"] not in args.action:
                continue
            if args.targets is not None and len(a["targets"]) != args.targets:
                continue
            if args.source and (a["source"] >> 28 == 1) != (args.source == "player"):
                continue
            chosen = []
            for index, (target, entries, npc_base, has_status) in enumerate(a["targets"]):
                kept = [(k, e) for k, e in enumerate(entries) if e[0] and keep_entry(e, args)]
                if (args.effect or args.zero_damage) and not kept:
                    continue
                if args.target_npc is not None and npc_base != args.target_npc:
                    continue
                if args.target_status is not None and not has_status:
                    continue
                chosen.append((index, target, entries, kept))
            if (args.effect or args.zero_damage or args.target_npc is not None or args.target_status is not None) and not chosen:
                continue
            stats["actions"] += 1
            by_action[a["action"]] += 1
            by_capacity[a["capacity"]] += 1
            stats["source_player" if a["source"] >> 28 == 1 else "source_npc"] += 1
            confirmations = [(entity, result) for entity, result in data["results"].get(a["sequence"], [])
                             if result["ms"] >= a["ms"]]
            positions = dict(enumerate(target[0] for target in a["targets"]))
            if args.status is not None:
                stats["status_in_effect_result"] += any(positions.get(r["index"]) == entity
                    and (args.status, a["source"]) in r["statuses"] for entity, r in confirmations)
                changed = set().union(*(data["status_changes"].get((a["ms"], who), set())
                                        for who in [a["source"]] + [target[0] for target in a["targets"]]))
                stats["status_gain_same_ms"] += (AC_GAIN_EFFECT, args.status) in changed
                stats["status_lose_same_ms"] += (AC_LOSE_EFFECT, args.status) in changed
            for index, target, entries, kept in chosen:
                stats["targets"] += 1
                stats["target_is_source"] += target == a["source"]
                for k, e in kept:
                    stats["entries"] += 1
                    effect_at[k] += 1
                    params[f"0x{e[0]:02X}:" + "/".join(f"{p:X}" for p in e[1:6])] += 1
                    values[amount(e)] += 1
                    flags["at_source"] += bool(e[5] & AT_SOURCE)
                found = [r for entity, r in confirmations if entity == target and r["index"] == index]
                # One sent on another actor (the source) carries that actor's HP, not the target's.
                other_owner = next((r for r in found if r["owner"] != target), None)
                stats["confirmed_on_other_owner"] += other_owner is not None
                found = [r for r in found if r["owner"] == target]
                if not found:
                    stats["unconfirmed"] += 1
                    if len(samples) < args.samples:
                        note = f"confirmation on 0x{other_owner['owner']:08X} only" if other_owner else "no confirmation"
                        samples.append(f"{name} t={a['ms']}ms seq={a['sequence']} action={a['action']} target#{index} 0x{target:08X}: {note}")
                    continue
                first = min(found, key=lambda r: r["ms"])
                stats["confirmed"] += 1
                kinds[first["kind"]] += 1
                delay_list.append(first["ms"] - a["ms"])
                kind_delays[first["kind"]].append(first["ms"] - a["ms"])
                hps[first["hp"]] += 1
                if len(samples) < args.samples:
                    samples.append(f"{name} t={a['ms']}ms seq={a['sequence']} action={a['action']} target#{index} 0x{target:08X} "
                                   f"{[f'{e[0]:02X}:{amount(e)}' for e in entries if e[0]]} -> {first['kind']} +{first['ms'] - a['ms']}ms hp={first['hp']}")
            for entity, r in confirmations:
                stats["target_index_checked"] += 1
                stats["target_index_matches"] += positions.get(r["index"]) == entity
    out = {k: str(v) for k, v in sorted(stats.items())}
    out.update({
        "by_action": top(by_action),
        "action_effect_capacity": top(by_capacity),
        "effect_position": top(effect_at),
        "entry_type:params": top(params),
        "amount": top(values),
        "at_source_entries": str(flags["at_source"]),
        "confirmation_kind": top(kinds),
        "confirm_delay_ms": span(delay_list),
        "confirm_delay_ms_basic": span(kind_delays["basic"]),
        "confirm_delay_ms_full": span(kind_delays["full"]),
        "confirm_hp": top(hps),
    })
    return out, samples


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("replays", nargs="+")
    parser.add_argument("--action", type=number, nargs="*", default=[])
    parser.add_argument("--effect", type=number, nargs="*", default=[])
    parser.add_argument("--targets", type=int)
    parser.add_argument("--zero-damage", action="store_true")
    parser.add_argument("--status", type=number)
    parser.add_argument("--target-npc", type=number)
    parser.add_argument("--target-status", type=number)
    parser.add_argument("--source", choices=["player", "npc"])
    parser.add_argument("--samples", type=int, default=0)
    parser.add_argument("--json", action="store_true")
    parser.add_argument("--expect", nargs="*", default=[])
    args = parser.parse_args(argv)

    replays, report = [], []
    for path in args.replays:
        name = os.path.basename(path)
        try:
            data, note = parse(path, args.target_status)
        except OSError as error:
            parser.error(f"{name}: {error.strerror}")
        report.append(f"{name}: " + (note if data is None else
                      f"ActionEffect ops {data['ops']['action_effect']}, EffectResultBasic {data['ops']['basic']}, "
                      f"EffectResult {data['ops']['full']}, {len(data['actions'])} actions" + (f"; {note}" if note else "")))
        if data is not None:
            replays.append((name, data))
    out, samples = analyse(replays, args)

    if args.json:
        print(json.dumps(dict(files=report, stats=out, samples=samples), ensure_ascii=False, indent=2))
    else:
        print("\n".join(report))
        print("\n".join(f"{k}: {v}" for k, v in out.items()))
        print("\n".join(samples))

    failed = []
    for expectation in args.expect:
        key, sep, wanted = expectation.partition("=")
        if not sep or not key:
            parser.error(f"expected KEY=VALUE after --expect, got {expectation!r}")
        if key not in out:
            parser.error(f"unknown or disabled statistic: {key}")
        if out[key] != wanted:
            failed.append(f"{key}: expected {wanted}, got {out[key]}")
    if failed:
        print("EXPECTATION FAILED\n" + "\n".join(failed), file=sys.stderr)
        return 1
    return 0 if replays else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
