using AnoMech.Core.EnemyActions;
using static AnoMech.Core.EnemyActions.Distribution;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Core.EnemyActions.Severity;

namespace AnoMech.Scenarios.Fru.P4UsurperAndOracle;

// Ids from BossMod's FRU enums at 6e410ef8; cast times and shapes from the Action sheet. UNVERIFIED:
// every animation lock, damage delay and severity.
public static class FruP4UsurperAndOracleActions
{
    public static class Id
    {
        public const uint Materialization = 40246;
        public const uint MornAfahUsurper = 40249;
        public const uint MornAfahOracle = 40304;
        public const uint MornAfahHit = 40250;
        public const uint AbsoluteZero = 40245;
        public const uint MemorysEnd = 40305;
    }

    // The bars alone: the Fragment of Fate follows the first, and the stack the second.
    public static readonly EnemyAction Materialization = new(Id.Materialization);
    public static readonly EnemyAction MornAfah = new(Id.MornAfahUsurper);

    // UNVERIFIED: how few sharing it is lethal.
    public static readonly EnemyAction MornAfahHit = new(Id.MornAfahHit)
    {
        Effects = [Damage(split: Stack(5))],
        Timing = new() { DamageDelay = 0.9f },
    };

    public static readonly EnemyAction MornAfahUnbalanced = MornAfahHit with
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "the Usurper's and the Oracle's HP were more than 5% apart",
    };

    // The Oracle's Memory's End is its bar alone beside it.
    public static readonly EnemyAction AbsoluteZero = new(Id.AbsoluteZero)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "enrage",
    };

    // The full duty's: it goes off by itself once the Usurper has fallen with her bar cut.
    public static readonly EnemyAction MemorysEnd = AbsoluteZero with { ActionId = Id.MemorysEnd };
}
