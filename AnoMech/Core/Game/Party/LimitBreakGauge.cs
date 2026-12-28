using System;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Game.Party;

// The duty's shared gauge. Its ActorControlSelf updates each player's HUD, and the original
// native value is restored when the run is torn down.
public sealed class LimitBreakGauge
{
    private const ushort UnitsPerBar = 10000;
    private const byte Bars = 3;

    private readonly Func<ActorControl?> player;
    private readonly Func<bool> canPublish;
    private ushort units;
    private LimitBreakBars? saved;

    internal LimitBreakGauge(Func<ActorControl?> player, Func<bool> canPublish)
    {
        this.player = player;
        this.canPublish = canPublish;
    }

    public int FilledBars => units / UnitsPerBar;
    internal ushort Units => units;

    public void Set(float bars) => Publish((ushort)(Math.Clamp(bars, 0f, Bars) * UnitsPerBar));

    internal void Gain(uint amount, uint reason = 0)
    {
        var next = (ushort)Math.Min((ulong)units + amount, Bars * (ulong)UnitsPerBar);
        if (next != units) Publish(next, reason);
    }

    // The host's actual limit break; a refill or a peer's copy is no spend.
    internal event Action? Spent;

    internal void Spend()
    {
        if (!canPublish()) return;
        Publish(0);
        Spent?.Invoke();
    }

    private void Publish(ushort current, uint reason = 0)
    {
        if (!canPublish()) return;
        saved ??= Natives.LimitBreak.Read();
        units = current;
        player()?.SetLimitBreakGauge(Bars, units, UnitsPerBar, reason);
    }

    internal void Mirror(uint bars, uint current, uint perBar)
    {
        if (bars != Bars || perBar != UnitsPerBar || current > Bars * UnitsPerBar) return;
        saved ??= Natives.LimitBreak.Read();
        units = (ushort)current;
    }

    internal void Restore()
    {
        units = 0;
        if (saved is not { } s) return;
        saved = null;
        player()?.SetLimitBreakGauge(s.BarCount, s.CurrentUnits, s.BarUnits);
    }
}
