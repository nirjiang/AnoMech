using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using Actions = AnoMech.Scenarios.Uwu.UwuActions;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Uwu.UwuConstants;
using static AnoMech.Scenarios.Uwu.UwuUtils;

namespace AnoMech.Scenarios.Uwu.PrimalRoulette;

public sealed class PrimalRouletteScenario : IScenario
{
    public string Name => "Primal Roulette";
    public IPhase Phase => UwuZone.Ultima;
    public IReadOnlyList<IScenarioAi> AiStrats => [new PrimalRouletteAi(), new PrimalRouletteJpAi()];
    public void DrawSettings() => settingsWindow.Draw();
    public object SettingsOverrides => settingsWindow.Overrides;
    public bool HasPerPlayerSettings => true;
    public void DrawPerPlayerSettings() => settingsWindow.DrawPerPlayer();
    public IReadOnlyList<string> SettingsConflicts => settingsWindow.Overrides.Validate().Problems;
    public float BgmSecondsAtStart => TrackAtZero;

    private const float TrackAtZero = 241.5f;

    private const float TankPurgeDamage = 0.6f;
    private const float UltimaDamage = 0.66f;
    private const float AethericBoomDamage = 0.35f;
    private const float AethericBoomKnockback = 8f;
    private const float UltimaplasmBurstDamage = 0.52f;
    private const float FusionBurstDamage = 0.86f;
    private const float EarthenFuryDamage = 0.71f;
    private const float HellfireDamage = 0.61f;
    private const float AerialBlastDamage = 0.62f;
    private const int ViscousMinStack = 6;
    private const float OrbTouchRadius = 1.5f;
    private const float OrbDriftSpeed = 0.42f;
    private const float PoppedOrbFadeOut = 0.9f;
    private const float PartnerOrbFadeOut = 1f;
    private const int Eruptions = 3;

    private static readonly Placement UltimaAfterSuppression = new(new Vector3(13.7f, 0f, -13.7f), float.DegreesToRadians(-45f));
    private static readonly Placement CentreFacingNorth = new(Vector3.Zero, MathF.PI);
    private static readonly Placement CrimsonCycloneSouth = new(new Vector3(0f, 0f, 19.5f), MathF.PI);
    private static readonly Placement CrimsonCycloneEast = new(new Vector3(19.5f, 0f, 0f), float.DegreesToRadians(-90f));
    private static readonly Vector3 UltimaTankedNorth = new(-3f, 0f, -12f);
    private static readonly Vector3 UltimaForTheBurn = new(0f, 0f, -12f);

    private static readonly Vector3[][] OrbPairs =
    [
        [new(-6.5f, 0f, 9.5f), new(-9.5f, 0f, 6.5f)],
        [new(6.5f, 0f, 9.5f), new(9.5f, 0f, 6.5f)],
        [new(6.5f, 0f, -9.5f), new(9.5f, 0f, -6.5f)],
        [new(-6.5f, 0f, -9.5f), new(-9.5f, 0f, -6.5f)],
    ];

    private readonly PrimalRouletteSettingsWindow settingsWindow = new();

    private SimWorld world = null!;
    private SimParty party = null!;
    private UwuUtils utils = null!;
    private PrimalRouletteState state = null!;

    public PrimalRouletteState? LastState { get; private set; }

    private SimEnemy? ultima;
    private SimEnemy? garuda;
    private SimEnemy? ifrit;
    private SimEnemy? titan;
    private SimEnemy? crimsonSouth;
    private SimEnemy? crimsonEast;
    private readonly List<Orb> orbs = [];
    private readonly PartyRole[] eruptionBaits = new PartyRole[Eruptions];

    private sealed class Orb(SimEnemy enemy, int pair)
    {
        public SimEnemy Enemy { get; } = enemy;
        public int Pair { get; } = pair;
        public float? GoneAt { get; set; }
    }

    public void RunInstanceEvents(SimWorld instanceWorld)
    {
        var instanceUtils = new UwuUtils(instanceWorld);
        instanceWorld.Events.Add(1f, () =>
        {
            instanceUtils.UpdateArena(1);
            instanceUtils.UpdateArena(2);
        });
    }

    public void Run(SimWorld worldParam, int? selectedAi)
    {
        world = worldParam;
        party = world.Party;
        utils = new UwuUtils(world);
        state = new PrimalRouletteState(world.Rng, party.Player != null ? party.PlayerRole : null, settingsWindow.Overrides);
        LastState = state;
        orbs.Clear();

        RunAi(selectedAi);

        world.Events.Add(0f, () => utils.SpawnArenaFloor());
        world.Events.Add(0f, SpawnBosses);

        world.Events.Add(2.50f, () => Raidwide(ultima, ActionId.TankPurge, TankPurgeDamage, 2.1f));
        world.Events.Add(8.60f, () => ultima?.SetTargetable(false));
        world.Events.Add(8.60f, () => ultima?.PlayActionTimeline(ActionTimelineId.WarpStart));
        world.Events.Add(10.65f, () => ultima?.SetPosition(CentreFacingNorth));
        world.Events.Add(10.74f, () => ultima?.PlayActionTimeline(ActionTimelineId.WarpEnd));
        world.Events.Add(12.88f, () => ultima?.SetTargetable(true));
        world.Events.Add(12.88f, () => Raidwide(ultima, ActionId.Ultima, UltimaDamage, 2.1f));
        world.Events.Add(18.00f, UltimaFacesMainTank);
        world.Events.Add(24.10f, AethericBoom);
        world.Events.Add(30.06f, SpawnOrbs);
        world.Events.Add(33.32f, DriftOrbsTogether);
        world.Events.Add(36.67f, FuseUnpoppedPairs);
        world.Events.Add(37.00f, () => ultima?.MoveTo(UltimaTankedNorth, 3f, 2.7f));
        world.Events.Add(49.28f, () => ultima?.Cast(ActionId.ViscousAetheroplasmRoulette, animationLock: 1.1f));
        world.Events.Add(50.03f, ApplyViscousAetheroplasm);

        Roulette(0, PrimalRouletteState.SegmentStarts[0]);
        world.Events.Add(62.03f, () => ResolveViscousAetheroplasm(0));
        Roulette(1, PrimalRouletteState.SegmentStarts[1]);
        world.Events.Add(82.03f, () => ResolveViscousAetheroplasm(1));
        Roulette(2, PrimalRouletteState.SegmentStarts[2]);
        world.Events.Add(102.03f, () => ResolveViscousAetheroplasm(2));

        world.Events.Add(111.73f, () => ultima?.SetTargetable(false));
        world.Events.Add(111.73f, () => ultima?.PlayActionTimeline(ActionTimelineId.WarpStart));
        world.Events.Add(113.87f, () => ultima?.SetPosition(new Placement(UltimaForTheBurn, 0f)));
        world.Events.Add(113.96f, () => ultima?.PlayActionTimeline(ActionTimelineId.WarpEnd));
        world.Events.Add(116.01f, () => ultima?.SetTargetable(true));
        world.Events.Add(116.10f, () => ultima?.Cast(ActionId.UltimaAfterRoulette, animationLock: 1.1f));
        world.Events.Add(122.00f, DespawnAll);
    }

    private void RunAi(int? selectedAi)
    {
        if (selectedAi is { } idx && idx >= 0 && idx < AiStrats.Count)
            ((IScenarioAi<PrimalRouletteState>)AiStrats[idx]).Run(state, world);
    }

    public void Tick(float delta, float elapsed)
    {
        if (orbs.Count == 0) return;
        var now = world.Events.Elapsed;
        foreach (var orb in orbs.ToList())
        {
            if (!orb.Enemy.IsActive)
                orbs.Remove(orb);
            else if (orb.GoneAt is { } goneAt)
            {
                if (now < goneAt) continue;
                orb.Enemy.Despawn();
                orbs.Remove(orb);
            }
            else if (party.Find.InsideCircle(orb.Enemy.Position, OrbTouchRadius).Count > 0)
                BurstOrb(orb, now);
        }
    }

    private SimCharacter? Get(PartyRole role) => party.Get(role);

    private SimEnemy? SpawnEnemy(uint baseId, uint nameId, Placement placement, bool targetable, bool visible, EnemyListMode enemyList, byte? modeAttributeFlags = null) =>
        world.SpawnEnemy(new EnemySpawnConfig(
            BNpcBaseId: baseId,
            NameId: nameId,
            Level: Level,
            Targetable: targetable,
            EnemyList: enemyList,
            Visibility: visible ? SpawnVisibility.Visible : SpawnVisibility.HiddenUntilShown,
            Placement: placement,
            InitialModeAttributeFlags: modeAttributeFlags));

    private SimEnemy? SpawnHiddenPrimal(uint baseId, uint nameId) =>
        SpawnEnemy(baseId, nameId, new Placement(Vector3.Zero, 0f), false, false, EnemyListMode.Never);

    private void SpawnBosses()
    {
        ultima = SpawnEnemy(BNpcBaseId.UltimaWeapon, BNpcNameId.UltimaWeapon, UltimaAfterSuppression, true, true, EnemyListMode.Always, 0x11);
        garuda = SpawnHiddenPrimal(BNpcBaseId.Garuda, BNpcNameId.Garuda);
        ifrit = SpawnHiddenPrimal(BNpcBaseId.Ifrit, BNpcNameId.Ifrit);
        titan = SpawnHiddenPrimal(BNpcBaseId.Titan, BNpcNameId.Titan);
        crimsonSouth = SpawnHiddenPrimal(BNpcBaseId.Ifrit, BNpcNameId.Ifrit);
        crimsonEast = SpawnHiddenPrimal(BNpcBaseId.Ifrit, BNpcNameId.Ifrit);

        utils.Awaken(ultima, true);
        utils.Awaken(garuda, false);

        UltimaFacesMainTank();
    }

    private void UltimaFacesMainTank()
    {
        if (Get(PartyRole.MainTank) is not { } tank) return;
        ultima?.SetTarget(tank, follow: false);
        ultima?.Face(tank);
    }

    private sealed class FractionalHit(float fraction) : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            foreach (var hit in hits)
                if (hit.Proxy is { } actor)
                    ctx.ShowDamage(hit, (uint)MathF.Round(actor.MaxHealth * fraction), DamageKind.Magic);
        }
    }

    private static void Raidwide(SimEnemy? caster, uint actionId, float fraction, float animationLock)
    {
        caster?.Cast(new EnemyAction(actionId)
        {
            Cast = new() { AnimationLock = animationLock },
            Effects = [new FractionalHit(fraction)],
        });
    }

    private void AethericBoom() => ultima?.Cast(new EnemyAction(ActionId.AethericBoom)
    {
        Cast = new() { AnimationLock = 2.1f },
        Effects = [new FractionalHit(AethericBoomDamage), EnemyActionEffects.Push(AethericBoomKnockback, 20f)],
    });

    private void SpawnOrbs()
    {
        for (var pair = 0; pair < OrbPairs.Length; pair++)
            foreach (var at in OrbPairs[pair])
                if (SpawnEnemy(BNpcBaseId.Ultimaplasm, BNpcNameId.Ultimaplasm, new Placement(at, 0f), false, true, EnemyListMode.Never) is { } enemy)
                    orbs.Add(new Orb(enemy, pair));
    }

    private void DriftOrbsTogether()
    {
        foreach (var orb in orbs.Where(o => o.GoneAt == null))
        {
            var pair = OrbPairs[orb.Pair];
            orb.Enemy.MoveTo((pair[0] + pair[1]) / 2f, OrbDriftSpeed);
        }
    }

    private void BurstOrb(Orb orb, float now)
    {
        orb.GoneAt = now + PoppedOrbFadeOut;
        Raidwide(orb.Enemy, ActionId.UltimaplasmBurst, UltimaplasmBurstDamage, 1.1f);
        foreach (var partner in orbs.Where(o => o.Pair == orb.Pair && o != orb && o.GoneAt == null))
            partner.GoneAt = now + PartnerOrbFadeOut;
    }

    private void FuseUnpoppedPairs()
    {
        foreach (var pair in orbs.Where(o => o.GoneAt == null).GroupBy(o => o.Pair).Where(g => g.Count() == 2).ToList())
        {
            var fused = pair.First();
            Raidwide(fused.Enemy, ActionId.FusionBurst, FusionBurstDamage, 1.1f);
            foreach (var orb in pair) orb.GoneAt = world.Events.Elapsed;
        }
    }

    private void ApplyViscousAetheroplasm()
    {
        for (var i = 0; i < state.ViscousTargets.Count; i++)
            if (Get(state.ViscousTargets[i]) is { } carrier && carrier.IsAlive())
                carrier.AddStatus(StatusId.ViscousAetheroplasm, PrimalRouletteState.ViscousDurations[i]);
    }

    private void ResolveViscousAetheroplasm(int index)
    {
        if (Get(state.ViscousTargets[index]) is not { } carrier || !carrier.IsAlive()) return;
        carrier.RemoveStatus(StatusId.ViscousAetheroplasm);
        ultima?.CastFromHelper(Actions.ViscousAetheroplasm with
        {
            Effects = [EnemyActionEffects.Damage(split: Distribution.Stack(ViscousMinStack))],
        }, carrier, at: carrier.Placement());
    }

    private void Roulette(int segment, float start)
    {
        var primal = state.Order[segment];
        var absorb = primal switch
        {
            Primal.Garuda => ActionId.PostUltimatePredation1,
            Primal.Ifrit => ActionId.PostUltimatePredation2,
            _ => ActionId.PostUltimatePredation3,
        };
        world.Events.Add(start, () => ultima?.Cast(absorb, animationLock: 1.1f));
        switch (primal)
        {
            case Primal.Garuda: GarudaRoulette(start); break;
            case Primal.Ifrit: IfritRoulette(start); break;
            default: TitanRoulette(start); break;
        }
    }

    private void WarpIn(SimEnemy? primal, Placement at)
    {
        primal?.SetPosition(at);
        primal?.PlayActionTimeline(ActionTimelineId.WarpEnd);
    }

    private void TitanRoulette(float s)
    {
        world.Events.Add(s + 4.01f, () => titan?.SetPosition(CentreFacingNorth));
        WeightOfTheLand(s + 4.09f);
        WeightOfTheLand(s + 7.13f);
        WeightOfTheLand(s + 10.11f);
        world.Events.Add(s + 10.84f, () => WarpIn(titan, CentreFacingNorth));
        world.Events.Add(s + 13.28f, () => Raidwide(titan, ActionId.EarthenFury, EarthenFuryDamage, 2.1f));
        world.Events.Add(s + 21.43f, () => titan?.PlayActionTimeline(ActionTimelineId.WarpStart));
    }

    private void WeightOfTheLand(float castAt)
    {
        world.Events.Add(castAt, () =>
        {
            foreach (var role in RoleList.Random(world.Rng, party, 4).List)
                if (Get(role) is { } target) CastOnLocation(titan, Actions.WeightOfTheLand, target.Position);
        });
    }

    private void IfritRoulette(float s)
    {
        world.Events.Add(s + 4.01f, () =>
        {
            WarpIn(ifrit, CentreFacingNorth);
            WarpIn(crimsonSouth, CrimsonCycloneSouth);
            WarpIn(crimsonEast, CrimsonCycloneEast);
        });
        world.Events.Add(s + 6.19f, () =>
        {
            crimsonSouth?.Cast(Actions.CrimsonCyclone);
            crimsonEast?.Cast(Actions.CrimsonCyclone);
        });
        world.Events.Add(s + 6.20f, PickEruptionBaits);
        for (var i = 0; i < Eruptions; i++)
        {
            var index = i;
            utils.EruptionPuddle(() => ifrit, () => Get(eruptionBaits[index]), s + 6.23f);
        }
        world.Events.Add(s + 6.24f, () => ifrit?.Cast(ActionId.EruptionIfrit, animationLock: 1.1f));
        world.Events.Add(s + 13.45f, () =>
        {
            crimsonSouth?.Despawn();
            crimsonEast?.Despawn();
            crimsonSouth = crimsonEast = null;
        });
        world.Events.Add(s + 14.21f, () => Raidwide(ifrit, ActionId.Hellfire, HellfireDamage, 2.1f));
        world.Events.Add(s + 22.36f, () => ifrit?.PlayActionTimeline(ActionTimelineId.WarpStart));
    }

    private void PickEruptionBaits()
    {
        var picked = RoleList.Random(world.Rng, party, Eruptions).List;
        for (var i = 0; i < Eruptions; i++) eruptionBaits[i] = picked[i];
    }

    private void GarudaRoulette(float s)
    {
        world.Events.Add(s + 4.01f, () => WarpIn(garuda, CentreFacingNorth));
        world.Events.Add(s + 6.22f, () => garuda?.Cast(Actions.WickedWheelAwaken));
        world.Events.Add(s + 11.30f, () => garuda?.CastFromHelper(Actions.WickedTornado with { Area = new() { Size = 7f } }));
        world.Events.Add(s + 13.08f, () => Raidwide(garuda, ActionId.AerialBlast, AerialBlastDamage, 2.1f));
        world.Events.Add(s + 21.24f, () => garuda?.PlayActionTimeline(ActionTimelineId.WarpStart2));
        utils.FeatherRain(() => garuda, s + 22.60f, s + 22.75f);
    }

    private void DespawnAll()
    {
        foreach (var enemy in new[] { ultima, garuda, ifrit, titan, crimsonSouth, crimsonEast })
            enemy?.Despawn();
        foreach (var orb in orbs) orb.Enemy.Despawn();
        orbs.Clear();
        ultima = garuda = ifrit = titan = crimsonSouth = crimsonEast = null;
    }
}
