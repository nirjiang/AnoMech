using System;
using System.Collections.Generic;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Multiplayer;

internal enum ActionVerdict
{
    Accept,
    StaleRun,
    NotActionable,
    UnknownTarget,
    Replayed,
    OutOfOrder,
}

// The host's check on a peer's reported action (ActedMessage) before anything is shown or settled
// for it. A peer numbers its presses (PressSeq): a cast's start and its end share one, an instant
// action takes its own. The host takes each number once, and only within the run it started
// (RunId), so a resent, stale or replayed report can't act twice. An instant action (an
// auto-attack, an oGCD) may fall between a cast's start and its end without ending the cast.
internal sealed class PeerActionGate
{
    private sealed class Press
    {
        // The highest press that has finished.
        public uint Closed;
        public uint Open;
        public uint OpenAction;
    }

    private readonly Dictionary<Guid, Press> peers = [];
    private long runId;

    public void BeginRun(long id)
    {
        runId = id;
        peers.Clear();
    }

    public bool IsOpenCast(Guid peer, long run, uint press)
        => run == runId && press != 0 && peers.TryGetValue(peer, out var known) && known.Open == press;

    public ActionVerdict Check(Guid peer, long run, uint pressSeq, PlayerActionStep step, uint actionId, bool actionable, bool targetKnown)
    {
        if (runId == 0 || run != runId) return ActionVerdict.StaleRun;
        if (!actionable) return ActionVerdict.NotActionable;
        if (!targetKnown) return ActionVerdict.UnknownTarget;
        if (pressSeq == 0) return ActionVerdict.OutOfOrder;
        if (!peers.TryGetValue(peer, out var press)) peers[peer] = press = new Press();
        var endsOpenCast = pressSeq == press.Open;
        if (pressSeq <= press.Closed && !endsOpenCast) return ActionVerdict.Replayed;

        switch (step)
        {
            case PlayerActionStep.CastStarted:
                if (endsOpenCast) return ActionVerdict.Replayed;
                press.Open = pressSeq;
                press.OpenAction = actionId;
                return ActionVerdict.Accept;
            case PlayerActionStep.Resolved when !endsOpenCast:
                if (pressSeq < press.Open) return ActionVerdict.OutOfOrder;
                press.Closed = pressSeq;
                return ActionVerdict.Accept;
            default:
                if (!endsOpenCast || press.OpenAction != actionId) return ActionVerdict.OutOfOrder;
                press.Closed = Math.Max(press.Closed, pressSeq);
                press.Open = 0;
                return ActionVerdict.Accept;
        }
    }
}
