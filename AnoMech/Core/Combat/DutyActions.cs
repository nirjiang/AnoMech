using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.UserActions;

namespace AnoMech.Core.Combat;

internal enum DutyActionKind
{
    Damage,
    SingleHeal,
    PartyHeal,
    SingleShield,
    PartyShield,
    SelfMitigation,
    Raise,
    Esuna,
}

// Amount, ManaCost and Recast are UNVERIFIED prototype values. Cast times come from the
// Action sheet. A mitigation's status comes from JobActions, so a press applies it once.
// RequiredStatusId: the caster's status the action needs and spends, as Sage's Eukrasia.
// CasterEntry: what the release lists on its caster when nothing else is listed.
// ShieldPercent: the shield as a share of the heal rolled; CriticalShieldStatusId
// and CriticalShieldPercent: the second shield only a critical heal adds. The shares are the job guides' (Scholar,
// Sage); what they are a share of stays the prototype Amount.
internal sealed record DutyAction(
    uint ActionId,
    JobId Job,
    DutyActionKind Kind,
    float Range,
    uint Amount = 0,
    uint ShieldPercent = 0,
    ushort ShieldStatusId = 0,
    float ShieldSeconds = 0f,
    uint ManaCost = 0,
    float Recast = DutyActions.GcdSeconds,
    bool OnGcd = true,
    ushort HotStatusId = 0,
    float HotSeconds = 0f,
    uint HotAmount = 0,
    ushort RequiredStatusId = 0,
    ActionEffectEntry? CasterEntry = null,
    ushort CriticalShieldStatusId = 0,
    uint CriticalShieldPercent = 0);

// SelfGround and TargetGround: the caster's own status, a circle from the action's row centred on the
// caster or on the enemy it was aimed at. Target: a status on the one enemy it was aimed at.
// Circle and cone effects apply a status to each enemy caught by the action.
internal enum DotShape
{
    SelfGround,
    TargetGround,
    Target,
    SelfCircle,
    TargetCircle,
    AimedCone,
}

// AmountPerTick is an UNVERIFIED prototype value. NeedsCombo: only the combo's last step applies it.
// RequiredStatusId: as DutyAction's, spent only when the DoT is placed.
internal sealed record PlayerDot(
    JobId Job,
    uint ActionId,
    ushort StatusId,
    float Seconds,
    uint AmountPerTick,
    DotShape Shape,
    bool NeedsCombo = false,
    ushort RequiredStatusId = 0);

// The default bots' small named kit, plus the same actions' explicit costs for a player.
internal static class DutyActions
{
    public const float GcdSeconds = 2.5f;
    public const float DotIntervalSeconds = 3f;

    private const float MeleeRange = 3f;
    private const float RangedRange = 25f;
    private const float HealRange = 30f;
    private const uint WeaponskillHit = 1_000;
    // UNVERIFIED: an auto-attack swing against a weaponskill.
    public const uint AutoAttackHit = 100;

    internal const ushort Galvanize = 297;
    private const float GalvanizeSeconds = 30f;
    private const ushort Catalyze = 1918;
    private const ushort DifferentialDiagnosis = 2608;
    internal const ushort EukrasianDiagnosisShield = 2607;
    internal const ushort EukrasianPrognosisShield = 2609;
    public const ushort EukrasiaStatus = 2606;

    public const uint HeavySwing = 31;
    public const uint FastBlade = 9;
    public const uint Rampart = 7531;
    public const uint GlareIII = 25859;
    public const uint CureII = 135;
    public const uint Medica = 124;
    public const uint Regen = 137;
    public const uint MedicaII = 133;
    public const uint MedicaIII = 37010;
    public const uint AspectedBenefic = 3595;
    public const uint BroilIV = 25865;
    public const uint Adloquium = 185;
    public const uint Succor = 186;
    public const uint Concitation = 37013;
    // The ledger's, not the bots': its next Adloquium or Concitation (JobActions' list) critical and free of MP.
    internal const uint Recitation = 16542;
    internal const ushort RecitationStatus = 1896;
    // The ledger's: 786 on the Dragoon and the party around it, critical rate +10 points (the job guide).
    internal const uint BattleLitany = 3557;
    internal const ushort BattleLitanyStatus = 786;
    // The ledger's too: 2599 and 3685 on the Reaper's and the Pictomancer's party, damage dealt +3% and +5% (the job guides).
    internal const uint ArcaneCircle = 24405;
    internal const ushort ArcaneCircleStatus = 2599;
    internal const uint StarryMuse = 34675;
    internal const ushort StarryMuseStatus = 3685;
    // The Landscape canvas Starry Muse spends (Landscape Motif's replacement). Named so a peer's press passes SimAssets: the
    // sheet doesn't mark it a player action.
    public const uint StarrySkyMotifActionId = 34669;
    // The ledger's too: 2703 on the Summoner's party, damage dealt +5%, and 1221 on the Scholar's enemy, critical hit rate on it
    // +10 points (the job guides).
    internal const uint SearingLight = 25801;
    internal const ushort SearingLightStatus = 2703;
    internal const uint ChainStratagem = 7436;
    internal const ushort ChainStratagemStatus = 1221;
    // The ledger's too: a Dancer's partner by Closed Position, 1823 on the Dancer and 1824 on the partner until Ending, and
    // Devilment's 1825 on both, critical hit and direct hit rates +20 points (the job guide).
    internal const uint ClosedPosition = 16006;
    internal const ushort ClosedPositionStatus = 1823;
    internal const ushort DancePartnerStatus = 1824;
    // Named so a peer's press passes SimAssets: the sheet doesn't mark it a player action.
    public const uint EndingActionId = 18073;
    internal const uint Devilment = 16011;
    internal const ushort DevilmentStatus = 1825;
    public const uint HeliosConjunction = 37030;
    public const uint Eukrasia = 24290;
    public const uint EukrasianDiagnosis = 24291;
    public const uint EukrasianPrognosisII = 37034;
    public const uint TrueThrust = 75;
    internal const uint Superbolide = 16152;
    internal const ushort SuperbolideStatus = 1836;
    internal const uint LivingDead = 3638;
    public const uint LeapingOpo = 36945;
    public const uint Bootshine = 53;
    public const uint FullMetalField = 36982;
    public const uint BurstShot = 16495;
    public const uint Fire = 141;
    public const uint Raise = 125;
    public const uint Resurrection = 173;
    public const uint Ascend = 3603;
    public const uint Verraise = 7523;
    public const uint Egeiro = 24287;
    public const uint Esuna = 7568;

    public static readonly IReadOnlyList<DutyAction> All =
    [
        new(HeavySwing, JobId.Warrior, DutyActionKind.Damage, MeleeRange, WeaponskillHit),
        new(Rampart, JobId.Warrior, DutyActionKind.SelfMitigation, 0f, Recast: 90f, OnGcd: false),
        new(FastBlade, JobId.Paladin, DutyActionKind.Damage, MeleeRange, WeaponskillHit),
        new(Rampart, JobId.Paladin, DutyActionKind.SelfMitigation, 0f, Recast: 90f, OnGcd: false),
        new(GlareIII, JobId.WhiteMage, DutyActionKind.Damage, RangedRange, WeaponskillHit, ManaCost: 100),
        new(CureII, JobId.WhiteMage, DutyActionKind.SingleHeal, HealRange, 60_000, ManaCost: 1_000),
        new(Medica, JobId.WhiteMage, DutyActionKind.PartyHeal, 0f, 30_000, ManaCost: 1_000),
        new(Regen, JobId.WhiteMage, DutyActionKind.SingleHeal, HealRange, ManaCost: 400, HotStatusId: 158, HotSeconds: 18f, HotAmount: 18_750),
        new(MedicaII, JobId.WhiteMage, DutyActionKind.PartyHeal, 0f, 18_750, ManaCost: 1_000, HotStatusId: 150, HotSeconds: 15f, HotAmount: 11_250),
        new(MedicaIII, JobId.WhiteMage, DutyActionKind.PartyHeal, 0f, 18_750, ManaCost: 1_000, HotStatusId: 3880, HotSeconds: 15f, HotAmount: 13_125),
        new(AspectedBenefic, JobId.Astrologian, DutyActionKind.SingleHeal, HealRange, 18_750, ManaCost: 400, HotStatusId: 835, HotSeconds: 15f, HotAmount: 18_750),
        new(BroilIV, JobId.Scholar, DutyActionKind.Damage, RangedRange, WeaponskillHit, ManaCost: 100),
        new(Adloquium, JobId.Scholar, DutyActionKind.SingleShield, HealRange, 40_000, 180, Galvanize, GalvanizeSeconds, 1_000,
            CriticalShieldStatusId: Catalyze, CriticalShieldPercent: 180),
        new(Succor, JobId.Scholar, DutyActionKind.PartyShield, 0f, 20_000, 160, Galvanize, GalvanizeSeconds, 1_000),
        // The 7.58 replays: Concitation leaves Galvanize, Helios Conjunction a 15s 3894, and the Sage
        // heals spend Eukrasia (2606) for 2607 or 2609.
        new(Concitation, JobId.Scholar, DutyActionKind.PartyShield, 0f, 20_000, 180, Galvanize, GalvanizeSeconds, 1_000),
        new(HeliosConjunction, JobId.Astrologian, DutyActionKind.PartyHeal, 0f, 18_750, ManaCost: 1_000, HotStatusId: 3894, HotSeconds: 15f, HotAmount: 13_125),
        new(Eukrasia, JobId.Sage, DutyActionKind.SelfMitigation, 0f, Recast: 1f, OnGcd: false, CasterEntry: ActionEffectEntry.Eukrasia()),
        new(EukrasianDiagnosis, JobId.Sage, DutyActionKind.SingleShield, HealRange, 40_000, 180, EukrasianDiagnosisShield, 30f, 1_000, RequiredStatusId: EukrasiaStatus,
            CriticalShieldStatusId: DifferentialDiagnosis, CriticalShieldPercent: 180),
        new(EukrasianPrognosisII, JobId.Sage, DutyActionKind.PartyShield, 0f, 20_000, 360, EukrasianPrognosisShield, 30f, 1_000, RequiredStatusId: EukrasiaStatus),
        new(TrueThrust, JobId.Dragoon, DutyActionKind.Damage, MeleeRange, WeaponskillHit),
        // Bootshine's upgrade at the preview's level, listed first for the bots; a press of either lands.
        new(LeapingOpo, JobId.Monk, DutyActionKind.Damage, MeleeRange, WeaponskillHit),
        new(Bootshine, JobId.Monk, DutyActionKind.Damage, MeleeRange, WeaponskillHit),
        new(BurstShot, JobId.Bard, DutyActionKind.Damage, RangedRange, WeaponskillHit),
        new(Fire, JobId.BlackMage, DutyActionKind.Damage, RangedRange, WeaponskillHit, ManaCost: 200),
        new(Raise, JobId.Conjurer, DutyActionKind.Raise, HealRange, ManaCost: 2_400),
        new(Raise, JobId.WhiteMage, DutyActionKind.Raise, HealRange, ManaCost: 2_400),
        new(Resurrection, JobId.Arcanist, DutyActionKind.Raise, HealRange, ManaCost: 2_400),
        new(Resurrection, JobId.Scholar, DutyActionKind.Raise, HealRange, ManaCost: 2_400),
        new(Resurrection, JobId.Summoner, DutyActionKind.Raise, HealRange, ManaCost: 2_400),
        new(Ascend, JobId.Astrologian, DutyActionKind.Raise, HealRange, ManaCost: 2_400),
        new(Verraise, JobId.RedMage, DutyActionKind.Raise, HealRange, ManaCost: 2_400),
        new(Egeiro, JobId.Sage, DutyActionKind.Raise, HealRange, ManaCost: 2_400),
        new(Esuna, JobId.WhiteMage, DutyActionKind.Esuna, HealRange, ManaCost: 400),
        new(Esuna, JobId.Scholar, DutyActionKind.Esuna, HealRange, ManaCost: 400),
        new(Esuna, JobId.Astrologian, DutyActionKind.Esuna, HealRange, ManaCost: 400),
        new(Esuna, JobId.Sage, DutyActionKind.Esuna, HealRange, ManaCost: 400),
    ];

    private static readonly Dictionary<(JobId Job, uint ActionId), DutyAction> ByJobAndId = All.ToDictionary(a => (a.Job, a.ActionId));

    public static DutyAction? Find(JobId job, uint actionId) => ByJobAndId.GetValueOrDefault((job, actionId));

    public static IEnumerable<DutyAction> Of(JobId job) => All.Where(a => a.Job == job);

    public static bool Supports(JobId job) => All.Any(a => a.Job == job);

    // 7.58 replays: ActorControl 0x605 about every 3s, p1 a ground DoT's status (0 for direct), p2 damage.
    // ActionEffect applies a status on the target for a direct DoT, or on the caster for a ground one.
    // Seconds are the job guide's. Amounts are potency x 10/3 to the nearest 10: 30, 50, 85, 70, 90, 45,
    // 20, 25, 120, 60, 80. Bard's bites (7406 -> 1200, 7407 -> 1201; Iron Jaws 3560 refreshes both) come from
    // the guide, the pinned Status sheet and a supplementary 7.58 replay (22.11.31: 16, 16 and 13 casts), not
    // the four original attachments; Sonic Break, Bow Shock and Doton have no replay cast yet.
    // Wildfire (861 on the target) is a delayed burst, and Blizzard in Cyan's self status (3675) is no DoT.
    // Pure DoTs (Biolysis, Combust III, Eukrasian Dosis III) are already kept out of PlayerDamage.
    private static readonly IReadOnlyList<PlayerDot> Dots =
    [
        new(JobId.DarkKnight, 3639, 749, 15f, 170, DotShape.SelfGround),
        new(JobId.Summoner, 25837, 2706, 15f, 100, DotShape.TargetGround),
        new(JobId.Paladin, 23, 248, 15f, 100, DotShape.SelfCircle),
        new(JobId.Samurai, 7489, 1228, 60f, 170, DotShape.Target),
        new(JobId.WhiteMage, 16532, 1871, 30f, 280, DotShape.Target),
        new(JobId.Scholar, 16540, 1895, 30f, 280, DotShape.Target),
        new(JobId.Scholar, 37012, 3883, 15f, 470, DotShape.TargetCircle),
        new(JobId.Astrologian, 16554, 1881, 30f, 230, DotShape.Target),
        new(JobId.Sage, 24314, 2616, 30f, 300, DotShape.Target, RequiredStatusId: EukrasiaStatus),
        new(JobId.Sage, 37032, 3897, 30f, 130, DotShape.SelfCircle, RequiredStatusId: EukrasiaStatus),
        new(JobId.Machinist, 16499, 1866, 15f, 170, DotShape.AimedCone),
        new(JobId.Dragoon, 88, 118, 24f, 150, DotShape.Target, NeedsCombo: true),
        new(JobId.Dragoon, 25772, 2719, 24f, 150, DotShape.Target, NeedsCombo: true),
        new(JobId.Bard, 7406, 1200, 45f, 70, DotShape.Target),
        new(JobId.Bard, 7407, 1201, 45f, 80, DotShape.Target),
        new(JobId.Gunbreaker, 16153, 1837, 15f, 400, DotShape.Target),
        new(JobId.Gunbreaker, 16159, 1838, 15f, 200, DotShape.SelfCircle),
        new(JobId.Ninja, 2270, 501, 18f, 270, DotShape.SelfGround),
        new(JobId.Ninja, 18880, 501, 18f, 270, DotShape.SelfGround),
    ];

    public static PlayerDot? FindDot(JobId job, uint actionId) => Dots.FirstOrDefault(d => d.Job == job && d.ActionId == actionId);

    // Listed here, so a party member's press: the Eukrasian actions' rows are no player actions.
    public static bool Lists(uint actionId) => All.Any(a => a.ActionId == actionId) || Dots.Any(d => d.ActionId == actionId);

    private const uint IronJaws = 3560;

    // Iron Jaws renews its caster's own bites on its target and applies neither.
    public static IEnumerable<PlayerDot> RefreshedBy(JobId job, uint actionId)
        => job == JobId.Bard && actionId == IronJaws ? Dots.Where(d => d.Job == JobId.Bard && d.ActionId is 7406 or 7407) : [];

    public static ActionRow? PlayerDamage(JobId job, uint actionId)
    {
        if (Natives.Data.Action(actionId) is not { IsPvP: false, IsRoleAction: false, ClassJobCategoryId: > 1, AttackType: not 0 } row
            || row.ActionCategory is not (2 or 3 or 4)) return null;
        // Adjusted combo and follow-up actions may have ClassJob 0 and IsPlayerAction false.
        if (!row.UsableBy(job) || (row.ClassJobId != 0 && !row.IsPlayerAction)) return null;
        if (!row.CanTargetHostile && !(row.EffectRange > 0 && (row.TargetArea || row.CanTargetSelf && !row.CanTargetParty))) return null;

        return actionId switch
        {
            2270 or 18880 or 2878 or 16766 or 2887 or 3639 => null, // Doton, Wildfire/Detonator, Dismantle, Salted Earth
            3599 or 3608 or 16554 or 16540 or 17864 or 17865 or 37012 => null, // Combust, Bio and Baneful Impaction
            24293 or 24308 or 24314 or 37032 => null, // Eukrasian DoT skills
            11401 or 11406 => null, // Loom and White Wind
            44880 => null, // Capture
            _ => row,
        };
    }

    public static float PlayerRange(JobId job, ActionRow action) => action.Range >= 0 ? action.Range
        : job is JobId.Archer or JobId.Bard or JobId.Machinist or JobId.Dancer ? RangedRange : MeleeRange;

    // UNVERIFIED prototype damage: single-target melee hits harder than the two area families.
    public static uint LimitBreakHit(ActionRow action, int level) => (action.CastType, level) switch
    {
        (CastType.SingleTarget, 1) => 8_000,
        (CastType.SingleTarget, 2) => 18_000,
        (CastType.SingleTarget, 3) => 30_000,
        (_, 1) => 5_000,
        (_, 2) => 11_000,
        (_, 3) => 18_000,
        _ => 0,
    };

    // Prototype damage in the same units as the named kit. The client gates the player's recast and charges.
    public static uint PlayerHit(ActionRow action) => action.ActionCategory == 4 ? WeaponskillHit / 2 : WeaponskillHit;

    // Always critical, and the Warrior's also direct, per the job guides; every target of each in the 7.58
    // replays carries these flags. Each hit still rolls the seat's own rates on top (CombatStats.Roll); buffs' rates aren't modelled.
    public static byte GuaranteedHit(JobId job, uint actionId) => (job, actionId) switch
    {
        // Midare Setsugekka, Kaeshi: Setsugekka, Ogi Namikiri, Kaeshi: Namikiri, Tendo Setsugekka, Tendo Kaeshi Setsugekka
        (JobId.Samurai, 7487 or 16486 or 25781 or 25782 or 36966 or 36968) => ActionEffectEntry.CriticalHit,
        // Chaotic Cyclone, Inner Chaos, Primal Rend, Primal Ruination
        (JobId.Warrior, 16463 or 16465 or 25753 or 36925) => ActionEffectEntry.CriticalHit | ActionEffectEntry.DirectHit,
        (JobId.Machinist, FullMetalField) => ActionEffectEntry.CriticalHit | ActionEffectEntry.DirectHit,
        _ => 0,
    };
}
