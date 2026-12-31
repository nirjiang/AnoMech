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
using static AnoMech.Scenarios.Uwu.P2Ifrit.UwuP2IfritState;

namespace AnoMech.Scenarios.Uwu.P2Ifrit;

public sealed class UwuP2IfritScenario : IScenario
{
    public string Name => "Ifrit Complete";
    public IPhase Phase => UwuZone.Ifrit;
    public void DrawSettings() => settingsWindow.Draw();
    public object SettingsOverrides => settingsWindow.Overrides;
    public bool HasPerPlayerSettings => true;
    public void DrawPerPlayerSettings() => settingsWindow.DrawPerPlayer();
    public IReadOnlyList<string> SettingsConflicts => settingsWindow.Overrides.Validate().Problems;

    public IReadOnlyList<IScenarioAi> AiStrats => [new UwuP2IfritAi(), new UwuP2IfritJpAi()];

    private const int FlamingCrushMinStack = 5;
    private const uint NailMaxHp = 26870;
    private const float NailDrainFrom = 45f;
    private const float NailDrainTo = 69.46f;
    private const float HelperLifetime = 1.5f;
    private readonly UwuP2IfritSettingsWindow settingsWindow = new();
    private SimWorld world = null!;
    private SimParty party = null!;
    private UwuUtils utils = null!;
    private UwuP2IfritState state = null!;

    public UwuP2IfritState? LastState { get; private set; }

    private SimEnemy? ifrit;
    private bool ifritTanked;
    private bool followTankAfterMove;
    private Vector3 destination;
    private PartyRole Tank => world.Events.Elapsed >= 134f ? state.FinalTank : PartyRole.MainTank;
    private readonly Dictionary<float, SimEnemy?> nails = [];
    private readonly Dictionary<float, float> nailKillAt = [];
    private IReadOnlyList<SimCharacter> eruptionBaits = [];
    private readonly Dictionary<float, SimEnemy?> dashClones = [];

    public void Run(SimWorld worldParam, int? selectedAi)
    {
        world = worldParam;
        party = world.Party;
        utils = new UwuUtils(world);
        state = new UwuP2IfritState(world.Rng, party, settingsWindow.Overrides, selectedAi is 1);
        LastState = state;
        nails.Clear();
        nailKillAt.Clear();
        dashClones.Clear();
        eruptionBaits = [];
        ifritTanked = false;
        followTankAfterMove = false;

        if (selectedAi is { } idx && idx >= 0 && idx < AiStrats.Count)
            ((IScenarioAi<UwuP2IfritState>)AiStrats[idx]).Run(state, world);

        world.Events.Add(0f, () => utils.SpawnArenaFloor());
        world.Events.Add(0f, SpawnIfrit);
        world.Events.Add(0f, StartPartyInTheMiddle);
        world.Events.Add(3.02f, () => Arrive(ifrit));
        world.Events.Add(5.12f, () => ifrit?.Cast(Actions.CrimsonCyclone));
        world.Events.Add(5.16f, CastRadiantPlumes);
        world.Events.Add(10.15f, PlaceIfritFacingSouth);
        world.Events.Add(10.24f, () => Arrive(ifrit));
        world.Events.Add(12.29f, () => TankIfrit(true));
        world.Events.Add(12.38f, () => ifrit?.Cast(Actions.Hellfire));

        world.Events.Add(23.56f, VulcanBurst);
        world.Events.Add(26.38f, Incinerate);
        world.Events.Add(29.50f, Incinerate);
        world.Events.Add(33.60f, Incinerate);

        world.Events.Add(39.89f, SpawnNails);
        world.Events.Add(40.82f, SetNailsTargetable);
        world.Events.Add(41.50f, () => MoveIfrit(state.FromReference(state.NailPull)));
        world.Events.Add(45.76f, TetherInfernalFetters);
        world.Events.Add(46.03f, () => CastInfernoHowl(state.HowlFirst));
        world.Events.Add(47.99f, () => ResolveInfernoHowl(state.HowlFirst, 18f));

        world.Events.Add(51.16f, MarkEruptionBaits);
        world.Events.Add(51.16f, () => ifrit?.Cast(ActionId.EruptionIfrit, animationLock: 2.4f));
        world.Events.Add(51.16f, CastEruptions);
        world.Events.Add(53.12f, CastEruptions);
        world.Events.Add(53.96f, () => SearingWind(state.HowlFirst));
        world.Events.Add(55.12f, CastEruptions);
        world.Events.Add(57.12f, CastEruptions);
        world.Events.Add(57.66f, () => KillNail(state.NailKillBearings[0]));
        world.Events.Add(59.97f, () => SearingWind(state.HowlFirst));
        world.Events.Add(62.55f, () => KillNail(state.NailKillBearings[1]));
        world.Events.Add(65.99f, () => SearingWind(state.HowlFirst));
        world.Events.Add(66.03f, () => KillNail(state.NailKillBearings[2]));
        world.Events.Add(69.46f, () => KillNail(state.NailKillBearings[3]));

        world.Events.Add(71.02f, () => TankIfrit(false));
        world.Events.Add(71.02f, () => Leave(ifrit));
        world.Events.Add(73.15f, PlaceIfritFacingSouth);
        world.Events.Add(73.24f, () => Arrive(ifrit));
        world.Events.Add(75.30f, () => TankIfrit(true));
        world.Events.Add(75.38f, () => ifrit?.Cast(Actions.Hellfire));
        world.Events.Add(79.50f, () => MoveIfrit(state.FromReference(IfritAtCornerReference, atCorner: true)));

        world.Events.Add(84.74f, () => CastInfernoHowl(state.HowlSecond));
        world.Events.Add(86.70f, () => ResolveInfernoHowl(state.HowlSecond, 30f));
        world.Events.Add(89.87f, MarkEruptionBaits);
        world.Events.Add(89.87f, () => ifrit?.Cast(ActionId.EruptionIfrit, animationLock: 2.4f));
        world.Events.Add(89.87f, CastEruptions);
        world.Events.Add(91.83f, CastEruptions);
        world.Events.Add(92.68f, () => SearingWind(state.HowlSecond));
        world.Events.Add(92.68f, () => SpawnDashClone(180f));
        world.Events.Add(92.68f, () => SpawnDashClone(90f));
        world.Events.Add(93.83f, CastEruptions);
        world.Events.Add(94.81f, () => RevealDashClone(180f));
        world.Events.Add(94.81f, () => RevealDashClone(90f));
        world.Events.Add(95.84f, CastEruptions);
        world.Events.Add(96.91f, () => CastDash(180f));
        world.Events.Add(96.91f, () => CastDash(90f));
        world.Events.Add(98.69f, () => SearingWind(state.HowlSecond));
        world.Events.Add(101.10f, () => DespawnDashClone(180f));
        world.Events.Add(101.10f, () => DespawnDashClone(90f));

        world.Events.Add(102.84f, () => CastInfernoHowl(state.HowlThird));
        world.Events.Add(104.70f, () => SearingWind(state.HowlSecond));
        world.Events.Add(104.79f, () => ResolveInfernoHowl(state.HowlThird, 30f));
        world.Events.Add(109.88f, () => Lockon(Get(state.FlamingCrushTargets[0]), LockonId.FlamingCrush));
        world.Events.Add(110.72f, () => SearingWind(state.HowlSecond));
        world.Events.Add(110.77f, () => SearingWind(state.HowlThird));
        world.Events.Add(115.00f, () => FlamingCrush(state.FlamingCrushTargets[0]));
        world.Events.Add(116.74f, () => SearingWind(state.HowlSecond));
        world.Events.Add(116.78f, () => SearingWind(state.HowlThird));

        world.Events.Add(119.02f, () => TankIfrit(false));
        world.Events.Add(119.02f, () => Leave(ifrit));
        world.Events.Add(119.02f, () =>
        {
            foreach (var bearing in state.NailKillBearings) SpawnDashClone(bearing);
        });
        world.Events.Add(121.33f, () => RevealDashClone(state.NailKillBearings[0], awakened: state.AwakenedDash == 0));
        world.Events.Add(121.33f, () => RevealDashClone(state.NailKillBearings[1], awakened: state.AwakenedDash == 1));
        world.Events.Add(121.33f, () => RevealDashClone(state.NailKillBearings[2], awakened: state.AwakenedDash == 2));
        world.Events.Add(121.33f, () => RevealDashClone(state.NailKillBearings[3], awakened: state.AwakenedDash == 3));
        world.Events.Add(122.80f, () => SearingWind(state.HowlThird));
        world.Events.Add(123.43f, () => CastDash(state.NailKillBearings[0]));
        world.Events.Add(124.85f, () => CastDash(state.NailKillBearings[1]));
        world.Events.Add(126.24f, () => CastDash(state.NailKillBearings[2]));
        world.Events.Add(127.61f, () => DespawnDashClone(state.NailKillBearings[0]));
        world.Events.Add(127.66f, () => CastDash(state.NailKillBearings[3]));
        world.Events.Add(128.56f, () => AwakenedCross(0));
        world.Events.Add(128.82f, () => SearingWind(state.HowlThird));
        world.Events.Add(129.03f, () => DespawnDashClone(state.NailKillBearings[1]));
        world.Events.Add(129.98f, () => AwakenedCross(1));
        world.Events.Add(130.42f, () => DespawnDashClone(state.NailKillBearings[2]));
        world.Events.Add(131.37f, () => AwakenedCross(2));
        world.Events.Add(131.84f, () => DespawnDashClone(state.NailKillBearings[3]));
        world.Events.Add(132.69f, PlaceIfritFacingSouth);
        world.Events.Add(132.78f, () => Arrive(ifrit));
        world.Events.Add(132.79f, () => AwakenedCross(3));
        world.Events.Add(134.83f, () => SearingWind(state.HowlThird));
        world.Events.Add(134.83f, () => TankIfrit(true));
        world.Events.Add(135.50f, () => MoveIfrit(state.FinalPull));
        world.Events.Add(138.98f, Incinerate);
        world.Events.Add(142.10f, Incinerate);
        world.Events.Add(146.19f, Incinerate);

        world.Events.Add(152.29f, MarkEruptionBaits);
        world.Events.Add(152.29f, () => ifrit?.Cast(ActionId.EruptionIfrit, animationLock: 2.4f));
        world.Events.Add(152.29f, CastEruptions);
        world.Events.Add(154.25f, CastEruptions);
        world.Events.Add(156.26f, CastEruptions);
        world.Events.Add(158.26f, CastEruptions);
        world.Events.Add(159.15f, () => Lockon(Get(state.FlamingCrushTargets[1]), LockonId.FlamingCrush));
        world.Events.Add(164.27f, () => FlamingCrush(state.FlamingCrushTargets[1]));
        world.Events.Add(166.50f, KillIfrit);
        world.Events.Add(168.00f, DespawnAll);
    }

    public void Tick(float delta, float elapsed)
    {
        var timeline = world.Events.Elapsed;
        if (timeline >= NailDrainFrom && timeline < NailDrainTo) DrainNails(timeline);
        if (!followTankAfterMove || ifrit is not { } boss || Vector3.DistanceSquared(boss.Position, destination) > 0.01f) return;
        followTankAfterMove = false;
        if (ifritTanked) boss.SetTarget(Get(Tank));
    }

    private void TankIfrit(bool tanked)
    {
        ifritTanked = tanked;
        ifrit?.SetTargetable(tanked);
        if (tanked) ifrit?.SetTarget(Get(Tank));
        else ifrit?.Follow();
    }

    private SimCharacter? Get(PartyRole role) => party.Get(role);

    private SimEnemy? SpawnEnemy(uint baseId, uint nameId, Placement placement, bool targetable, bool visible, EnemyListMode enemyList) =>
        world.SpawnEnemy(new EnemySpawnConfig(
            BNpcBaseId: baseId,
            NameId: nameId,
            Level: Level,
            Targetable: targetable,
            EnemyList: enemyList,
            Visibility: visible ? SpawnVisibility.Visible : SpawnVisibility.HiddenUntilShown,
            Placement: placement));

    private void SpawnIfrit()
    {
        var edge = EdgeSpot(state.OpenerBearing);
        ifrit = SpawnEnemy(BNpcBaseId.Ifrit, BNpcNameId.Ifrit, new Placement(edge, FacingCentre(edge)), false, false, EnemyListMode.Always);
    }

    private static void Arrive(SimEnemy? enemy)
    {
        enemy?.PlayActionTimeline(ActionTimelineId.WarpEnd);
    }

    private static void Leave(SimEnemy? enemy)
    {
        enemy?.SetTargetable(false);
        enemy?.PlayActionTimeline(ActionTimelineId.WarpStart);
    }

    private void PlaceIfritFacingSouth() => ifrit?.SetPosition(new Placement(Vector3.Zero, 0f));

    private void StartPartyInTheMiddle()
    {
        for (var slot = 0; slot < 8; slot++)
        {
            var angle = slot * MathF.PI / 4f;
            party.Get(slot)?.TeleportTo(new Placement(new Vector3(MathF.Cos(angle) * 1.2f, 0f, MathF.Sin(angle) * 1.2f), MathF.PI));
        }
    }

    private void MoveIfrit(Vector2 to) => MoveIfrit(new Vector3(to.X, 0f, to.Y));

    private void MoveIfrit(Vector3 to)
    {
        if (ifrit == null) return;
        var tank = Get(Tank);
        ifrit.Follow();
        destination = to;
        ifrit.MoveTo(to, 4f, tank == null ? null : Facing(to, tank.Position));
        followTankAfterMove = true;
    }

    private void CastRadiantPlumes()
    {
        foreach (var at in state.RadiantPlumes)
            CastOnLocation(ifrit, Actions.RadiantPlumePuddle, at);
    }

    private void VulcanBurst() => ifrit?.Cast(Actions.VulcanBurst);

    private void Incinerate() => ifrit?.Cast(Actions.Incinerate, Get(Tank));

    private void SpawnNails()
    {
        foreach (var bearing in state.NailKillBearings)
        {
            var nail = SpawnEnemy(BNpcBaseId.InfernalNail, BNpcNameId.InfernalNail, new Placement(NailSpot(bearing), 0f), false, true, EnemyListMode.Always);
            nails[bearing] = nail;
            SetNailHp(nail, 1f);
        }
        nailKillAt[state.NailKillBearings[0]] = 57.66f;
        nailKillAt[state.NailKillBearings[1]] = 62.55f;
        nailKillAt[state.NailKillBearings[2]] = 66.03f;
        nailKillAt[state.NailKillBearings[3]] = 69.46f;
    }

    private void SetNailsTargetable()
    {
        if (!state.SequentialNails)
        {
            foreach (var nail in nails.Values) nail?.SetTargetable(true);
            return;
        }

        var next = state.NailKillBearings.Select(b => nails.GetValueOrDefault(b)).FirstOrDefault(n => n != null);
        next?.SetTargetable(true);
        if ((next ?? ifrit) is not { } target) return;
        foreach (var bot in party.ActiveMembers().OfType<SimPartyNpc>())
            if (bot.Role != PartyRole.MainTank) bot.ActorControl.SetTarget(target.GameObjectId);
    }

    private void DrainNails(float now)
    {
        var from = NailDrainFrom;
        foreach (var bearing in state.NailKillBearings)
        {
            var until = nailKillAt[bearing];
            if (nails.TryGetValue(bearing, out var nail))
            {
                SetNailHp(nail, (until - now) / (until - from));
                if (state.SequentialNails) break;
            }
            if (state.SequentialNails) from = until;
        }
    }

    private static void SetNailHp(SimEnemy? nail, float fraction)
    {
        if (nail?.Proxy is not { } actor) return;
        // The spawned actor owns its maximum HP. Scale the simulated nail HP for the target bar.
        var hp = MathF.Ceiling(NailMaxHp * Math.Clamp(fraction, 0f, 1f));
        nail.ShowVitals((uint)MathF.Ceiling(hp / NailMaxHp * actor.MaxHealth), actor.Mana, 0);
    }

    private void KillNail(float bearing)
    {
        if (!nails.Remove(bearing, out var nail) || nail == null) return;
        nail.Cast(Actions.InfernalSurge);
        nail.SetTargetable(false);
        SetNailHp(nail, 0f);
        if (state.SequentialNails) SetNailsTargetable();
        world.Events.Add(HelperLifetime, nail.Despawn);
    }

    private void TetherInfernalFetters() =>
        world.Tether(Get(PartyRole.OffTank), Get(state.FettersDps), TetherId.InfernalFetters, 21f, StatusId.InfernalFetters);

    private void CastInfernoHowl(PartyRole healer)
    {
        if (Get(healer) is not { } target) return;
        ifrit?.Cast(Actions.InfernoHowl, target);
    }

    private void ResolveInfernoHowl(PartyRole healer, float searingWindSeconds)
    {
        if (Get(healer) is not { } target) return;
        target.AddStatus(StatusId.SearingWind, searingWindSeconds + 0.9f);
    }

    private void SearingWind(PartyRole healer)
    {
        if (Get(healer) is not { } holder || !holder.IsAlive()) return;
        ifrit?.CastFromHelper(Actions.SearingWind, holder, at: holder.Placement());
    }

    private void MarkEruptionBaits()
    {
        if (ifrit == null) return;
        eruptionBaits = party.Find.FarestN(ifrit.Position, 8).Where(m => !m.HasStatus(StatusId.SearingWind)).Take(2).ToList();
    }

    private void CastEruptions()
    {
        foreach (var bait in eruptionBaits.Where(b => b.IsAlive()))
            CastOnLocation(ifrit, Actions.EruptionPuddle, bait.Position);
    }

    // WarpEnd is lost if the client's spawn packet has not yet produced an actor.
    private void SpawnDashClone(float fromBearing)
    {
        var edge = EdgeSpot(fromBearing);
        dashClones[fromBearing] = SpawnEnemy(BNpcBaseId.Ifrit, BNpcNameId.Ifrit, new Placement(edge, FacingCentre(edge)), false, false, EnemyListMode.Never);
    }

    private void RevealDashClone(float fromBearing, bool awakened = false)
    {
        var clone = dashClones.GetValueOrDefault(fromBearing);
        Arrive(clone);
        if (awakened && clone != null) utils.Awaken(clone, false);
    }

    private void CastDash(float fromBearing) => dashClones.GetValueOrDefault(fromBearing)?.Cast(Actions.CrimsonCyclone);

    private void DespawnDashClone(float fromBearing)
    {
        if (!dashClones.Remove(fromBearing, out var clone)) return;
        clone?.Despawn();
    }

    private void AwakenedCross(int dash)
    {
        if (state.AwakenedDash != dash) return;
        foreach (var lane in state.AwakenedCrossLanes)
        {
            var edge = AtBearing(lane.Bearing, EdgeRadius);
            ifrit?.CastFromHelper(Actions.CrimsonCycloneAwaken, at: new Placement(edge, FacingCentre(edge)));
        }
    }

    private void FlamingCrush(PartyRole role)
    {
        if (Get(role) is not { } target || !target.IsAlive()) return;
        ifrit?.Cast(Actions.FlamingCrush with
        {
            Effects = [EnemyActionEffects.Damage(split: Distribution.Stack(FlamingCrushMinStack))],
        }, target);
    }

    private void KillIfrit()
    {
        ifrit?.Despawn();
        ifrit = null;
    }

    private void DespawnAll()
    {
        KillIfrit();
        foreach (var nail in nails.Values) nail?.Despawn();
        foreach (var clone in dashClones.Values) clone?.Despawn();
        nails.Clear();
        dashClones.Clear();
    }
}
