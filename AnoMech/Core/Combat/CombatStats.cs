using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios;

namespace AnoMech.Core.Combat;

public enum CombatStatsSource
{
    Baseline,
    // The client's own attributes: every item within the duty's item level, so nothing for the sync to cap.
    PlayerState,
    // Worked out from the equipped items as the duty's sync caps them, and food.
    Synced,
}

// A seat's critical hit and direct hit rate at the duty's level, for the host's damage and heals. Output, when its client
// could read it, is the calibration input no amount reads yet.
public sealed record CombatStats(byte Level, int CriticalHit, int DirectHitRate, CombatStatsSource Source, OutputStats? Output = null)
{
    public const byte SupportedLevel = 100;
    // Level 100's base for every substat.
    public const int LevelBase = 420;
    // Past anything gear reaches; a bound on what a peer may send, not a game value.
    private const int MaxSubstat = 10_000;

    // For an AI seat, and any seat with no usable snapshot of its player's own.
    public static readonly CombatStats Baseline = new(SupportedLevel, LevelBase, LevelBase, CombatStatsSource.Baseline);

    public bool Usable => Source is CombatStatsSource.PlayerState or CombatStatsSource.Synced && Level == SupportedLevel
        && CriticalHit is >= LevelBase and <= MaxSubstat && DirectHitRate is >= LevelBase and <= MaxSubstat;

    // Only the client's own attributes carry it: for gear above the sync no cap of these is known.
    internal bool OutputUsable => Source == CombatStatsSource.PlayerState && Output is { InBounds: true };

    public override string ToString() => $"critical hit {CriticalHit}, direct hit {DirectHitRate} at level {Level} ({Source})";

    // Level 100's substat divisor. The rates and multiplier below are the community formulas (Xivgear's xivmath at
    // de26c8f, Allagan Studies), in thousandths and floored as they floor them; UNVERIFIED against 7.58 itself.
    private const int LevelDivisor = 2780;
    public int CriticalRate => Math.Clamp(200 * (CriticalHit - LevelBase) / LevelDivisor + 50 + CriticalRateBonus, 0, 1000);
    // What a party buff the ledger holds on the seat adds to that rate, in thousandths; never sent with the stats.
    internal int CriticalRateBonus { get; init; }
    // The damage percents of the party buffs the ledger holds on the seat, never sent with the stats. The ledger's ruling: each
    // multiplies a hit or tick in turn after its spread, floored.
    internal IReadOnlyList<int> DamageBonuses { get; init; } = [];
    public int CriticalMultiplier => 1400 + 200 * (CriticalHit - LevelBase) / LevelDivisor;
    public int DirectHitChance => Math.Clamp(550 * (DirectHitRate - LevelBase) / LevelDivisor + DirectHitRateBonus, 0, 1000);
    // What a party buff the ledger holds on the seat adds to that chance, in thousandths; never sent with the stats.
    internal int DirectHitRateBonus { get; init; }
    private const int DirectHitMultiplier = 125;

    // One target's direct hit: its own critical and direct rolls, each flag forced or rolled, then a ±5% spread, each step
    // floored. UNVERIFIED: a forced direct hit's added determination, which these stats don't carry, is left out.
    // Every hit draws its three numbers whether or not a flag is forced, so the stream moves by hits alone.
    internal (uint Amount, byte Flags) Roll(uint amount, byte forced, Rng rng)
    {
        var flags = Flags(forced, rng);
        var variance = Variance(rng);
        return ((uint)Buffed(Scaled(amount, flags) * variance / 100), flags);
    }

    // A DoT tick: as Roll, but the spread first, as the community's older formula has it; its packet carries no flags.
    internal uint RollTick(uint amount, Rng rng)
    {
        var flags = Flags(0, rng);
        return (uint)Buffed(Scaled(amount * Variance(rng) / 100, flags));
    }

    // One target's heal: its critical roll, forced or rolled, then a 97-103% spread, each floored; no direct hit. Two draws
    // whether or not it is forced. UNVERIFIED: the community's Shadowbringers model (Allagan Studies), not 7.58 itself.
    internal (uint Amount, bool Critical) RollHeal(uint amount, bool forced, Rng rng)
    {
        var critical = rng.Next(1000) < CriticalRate | forced;
        var spread = 97 + rng.Next(7);
        return ((uint)((critical ? (long)amount * CriticalMultiplier / 1000 : amount) * spread / 100), critical);
    }

    // A regen's pulse: as RollHeal, but the spread first.
    internal uint RollHealTick(uint amount, Rng rng)
    {
        var critical = rng.Next(1000) < CriticalRate;
        var healed = (long)amount * (97 + rng.Next(7)) / 100;
        return (uint)(critical ? healed * CriticalMultiplier / 1000 : healed);
    }

    private byte Flags(byte forced, Rng rng)
    {
        var critical = rng.Next(1000) < CriticalRate ? ActionEffectEntry.CriticalHit : (byte)0;
        var direct = rng.Next(1000) < DirectHitChance ? ActionEffectEntry.DirectHit : (byte)0;
        return (byte)(forced | critical | direct);
    }

    private static long Variance(Rng rng) => 95 + rng.Next(11);

    private long Buffed(long amount)
    {
        foreach (var percent in DamageBonuses) amount = amount * (100 + percent) / 100;
        return amount;
    }

    private long Scaled(long amount, byte flags)
    {
        if ((flags & ActionEffectEntry.CriticalHit) != 0) amount = amount * CriticalMultiplier / 1000;
        if ((flags & ActionEffectEntry.DirectHit) != 0) amount = amount * DirectHitMultiplier / 100;
        return amount;
    }

    // One equipped item's stat, as the game reads it with its HQ bonus: with its materia, and without them, which an item
    // above the sync loses; and the cap the sync puts on that item.
    internal readonly record struct GearStat(int WithMateria, int WithoutMateria, int SyncCap, bool AboveSync);

    // Food's bonus to the stat, at its HQ values when the meal was HQ.
    internal readonly record struct FoodStat(int Value, int Max, bool Relative);

    // The level's base and each item, an item above the sync without its materia and at most its cap, then food on the total.
    internal static int SyncedStat(int levelBase, IEnumerable<GearStat> gear, FoodStat? food)
    {
        var total = levelBase + gear.Sum(item => item.AboveSync ? Math.Min(item.WithoutMateria, item.SyncCap) : item.WithMateria);
        if (food is not { } meal) return total;
        return total + (meal.Relative ? Math.Min(total * meal.Value / 100, meal.Max) : meal.Value);
    }
}

// The client's own main attributes and determination, apart, since a spell, a heal and an auto-attack each take their own;
// and the main-hand weapon's damage, its HQ bonus included, and delay.
public sealed record OutputStats(int Strength, int Dexterity, int Intelligence, int Mind, int Determination,
    int PhysicalDamage, int MagicDamage, int DelayMs)
{
    // Past anything gear reaches; bounds on what a peer may send, not game values.
    private const int MaxAttribute = 10_000;
    private const int MaxWeaponDamage = 1_000;
    private const int MaxDelayMs = 10_000;

    internal bool InBounds => Strength is > 0 and <= MaxAttribute && Dexterity is > 0 and <= MaxAttribute
        && Intelligence is > 0 and <= MaxAttribute && Mind is > 0 and <= MaxAttribute
        && Determination is >= CombatStats.LevelBase and <= MaxAttribute
        && PhysicalDamage is >= 0 and <= MaxWeaponDamage && MagicDamage is >= 0 and <= MaxWeaponDamage
        && PhysicalDamage + MagicDamage > 0 && DelayMs is > 0 and <= MaxDelayMs;

    public override string ToString() => $"strength {Strength}, dexterity {Dexterity}, intelligence {Intelligence}, mind {Mind}, "
        + $"determination {Determination}, weapon damage {PhysicalDamage} physical / {MagicDamage} magic, delay {DelayMs} ms";
}
