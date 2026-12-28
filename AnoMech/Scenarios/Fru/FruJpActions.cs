using AnoMech.Core.EnemyActions;
using static AnoMech.Core.EnemyActions.Distribution;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Core.EnemyActions.Severity;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Scenarios.Fru;

public static class FruJpActions
{
    // UNVERIFIED: the 30% threshold approximates surviving a repeated front hit for movement practice.
    public static readonly EnemyAction HallowedWingsKnockback = new(ActionId.HallowedWingsKnockback)
    {
        Cast = new() { AnimationLock = 2.1f },
        Effects =
        [
            OnFront(4,
                Damage(VulnerableTo(StatusId.MagicVulnerabilityUp, requiredMitigation: 0.30f), split: WildCharge(front: 1, frontHit: TankBuster)),
                ApplyStatus(StatusId.MagicVulnerabilityUp, 6f, delayToEffectResult: true)),
            OnBehindFront(4, Damage()),
            ResistibleKnockback.Create(KnockbackId.HallowedWings, 1.36f),
        ],
        // 7.58 FRU 11.08 17.39.50: both wings' players' EffectResults came 1.505-1.699s after the ActionEffect.
        Timing = new() { DamageDelay = 1.62f },
    };

    // The Usurper's Akh Morn in Darklit Dragonsong, the first round, for the full P4 stage's reused actors
    // only: its hit on a lone tank lands for a prototype amount; two or three in it, and a full stack,
    // keep the original's. UNVERIFIED stand-in,
    // not a raw hit: the mean of the one P4 replay's (17.39.50) four single-target hits of this round
    // (10,103, 50,507, 17,289, 26,425; effect type 3), which landed under mitigation of unknown amount.
    public static readonly EnemyAction AkhMornUsurperHitFirstRound = FruActions.AkhMornUsurperHit with
    {
        Effects =
        [
            Damage(VulnerableTo(StatusId.DarknessDesign), split: Stack(4, understacked: TankBuster, alone: TankBuster.PrototypeHit(26_081))),
            ApplyStatus(StatusId.LightsDesign, 3.96f, delayToEffectResult: true)
        ],
    };

    // The Oracle's Akh Morn in Crystallize Time, the second round, for the full P4 stage's reused actors
    // only: its hit on a lone tank lands for a prototype amount; two or three in it, and a full stack,
    // keep the original's. UNVERIFIED stand-in,
    // not a raw hit: the mean of the one P4 replay's (17.39.50) four single-target hits of this round
    // (13,700, 5,194, 50,056, 33,959), which landed as effect type 5 (read as blocked or absorbed, per
    // the prototype's field reading) under mitigation of unknown amount.
    public static readonly EnemyAction AkhMornOracleHitSecondRound = FruActions.AkhMornOracleHit with
    {
        Effects =
        [
            Damage(VulnerableTo(StatusId.LightsDesign), split: Stack(4, understacked: TankBuster, alone: TankBuster.PrototypeHit(25_727))),
            ApplyStatus(StatusId.DarknessDesign, 3.96f, delayToEffectResult: true)
        ],
    };
}
