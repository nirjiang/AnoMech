using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Uwu.P3TitanGaols;
using static AnoMech.Scenarios.Uwu.UwuConstants;
using Actions = AnoMech.Scenarios.Uwu.UwuActions;

namespace AnoMech.Scenarios.Uwu.P3Titan;

// Titan's whole phase around the Titan Gaols scenario, with the sacrifice that settles who the gaols take.
public sealed class UwuP3TitanScenario : IScenario
{
    public string Name => "Titan Complete";
    public IPhase Phase => UwuZone.Titan;
    public IReadOnlyList<IScenarioAi> AiStrats => [new UwuP3TitanAi()];

    // UNVERIFIED: how many land at once.
    private const int WeightOfTheLandPuddles = 4;
    private const float WeightOfTheLandSnapshot = 2.7f;
    private const float WeaknessSeconds = 100f;
    private const float TranscendentSeconds = 5f;
    private const float TumultInterval = 1.115f;

    private readonly UwuP3TitanGaolsScenario gaols = new();

    private SimWorld world = null!;
    private SimParty party = null!;
    private UwuP3TitanState state = null!;

    internal UwuP3TitanState LastState => state;
    private SimEnemy? Titan => gaols.Titan;

    public void Run(SimWorld worldParam, int? selectedAi)
    {
        world = worldParam;
        party = world.Party;
        state = new UwuP3TitanState(world.Rng);
        gaols.Prepare(world, state.Gaols);

        if (selectedAi is { } idx && idx >= 0 && idx < AiStrats.Count)
            ((UwuP3TitanAi)AiStrats[idx]).Run(state, world);

        world.Events.Add(0f, () => new UwuUtils(world).SpawnArenaFloor());
        world.Events.Add(0f, () => gaols.SpawnTitan(targetable: false, rotation: 0f));
        world.Events.Add(0.10f, () => Titan?.PlayActionTimeline(ActionTimelineId.WarpStart));
        world.Events.Add(2.00f, () => Titan?.Cast(Actions.GeocrushLanding));
        world.Events.Add(7.30f, () => gaols.TitanTargetable(true));
        world.Events.Add(7.32f, () => TargetTank(PartyRole.MainTank));
        world.Events.Add(7.33f, () => Titan?.Cast(Actions.EarthenFury));
        world.Events.Add(18.40f, () => Titan?.Cast(Actions.RockBuster, Get(PartyRole.MainTank)));
        world.Events.Add(21.50f, () => Titan?.Cast(Actions.MountainBuster, Get(PartyRole.MainTank)));
        world.Events.Add(23.50f, CastWeightOfTheLand);
        world.Events.Add(23.50f, () => WeightOfTheLand(Actions.WeightOfTheLand));

        world.Events.Add(26.13f, gaols.ScheduleGaols);
        world.Events.Add(26.50f, () => WeightOfTheLand(Actions.WeightOfTheLandSacrifice));
        world.Events.Add(29.30f, () => Titan?.Follow());
        world.Events.Add(30.30f, FailUnlessSacrificed);
        world.Events.Add(51.00f, RaiseSacrifices);

        world.Events.Add(69.00f, CastWeightOfTheLand);
        world.Events.Add(69.00f, () => WeightOfTheLand(Actions.WeightOfTheLand));
        world.Events.Add(72.00f, () => WeightOfTheLand(Actions.WeightOfTheLand));
        world.Events.Add(74.80f, () => gaols.AwakenedLandslide(state.LandslideBaits[0]));

        world.Events.Add(82.80f, () => Titan?.Follow());
        // UNVERIFIED: the arena's second beat; the first one is retail's.
        gaols.ScheduleJump(79.66f, state.SecondJumpBearing, UwuP3TitanState.SecondShrinkRadius, arenaBeat: (0x10, 0x20));
        world.Events.Add(90.70f, () => TargetTank(PartyRole.MainTank));
        world.Events.Add(90.70f, () => gaols.JailOne(HealerToJail()));
        world.Events.Add(102.70f, () => gaols.AwakenedLandslide(state.LandslideBaits[1]));
        world.Events.Add(107.00f, () => TargetTank(PartyRole.OffTank));
        ScheduleTumults(110.00f, 6);

        world.Events.Add(117.60f, () => Titan?.Cast(Actions.RockBuster, Get(PartyRole.OffTank)));
        world.Events.Add(121.60f, () => Titan?.Cast(Actions.MountainBuster, Get(PartyRole.OffTank)));
        world.Events.Add(122.70f, () => TargetTank(PartyRole.MainTank));
        world.Events.Add(123.60f, () => Titan?.Cast(ActionId.BoulderTitan, animationLock: 1.9f));
        for (var i = 0; i < state.CentralBombs.Count; i++)
            gaols.ScheduleBomb(i, 125.96f + 2f * i, state.CentralBombs[i]);
        world.Events.Add(125.60f, CastWeightOfTheLand);
        world.Events.Add(125.60f, () => WeightOfTheLand(Actions.WeightOfTheLand));
        world.Events.Add(128.60f, () => WeightOfTheLand(Actions.WeightOfTheLand));
        world.Events.Add(131.70f, () => WeightOfTheLand(Actions.WeightOfTheLand));
        world.Events.Add(131.70f, () => gaols.AwakenedLandslide(state.LandslideBaits[2]));

        world.Events.Add(142.00f, () => Titan?.Cast(Actions.RockBuster, Get(PartyRole.MainTank)));
        world.Events.Add(146.00f, () => Titan?.Cast(Actions.MountainBuster, Get(PartyRole.MainTank)));
        world.Events.Add(148.10f, CastWeightOfTheLand);
        world.Events.Add(148.10f, () => WeightOfTheLand(Actions.WeightOfTheLand));
        world.Events.Add(151.10f, () => WeightOfTheLand(Actions.WeightOfTheLand));
        world.Events.Add(154.10f, () => WeightOfTheLand(Actions.WeightOfTheLand));
        ScheduleTumults(158.80f, 8);
        world.Events.Add(168.00f, () => Titan?.Defeat(corpseFadeDelay: 3f));
    }

    public void OnActionResolved(ActionResolved resolved)
    {
        gaols.OnActionResolved(resolved);
        if (resolved.Action != Actions.WeightOfTheLandSacrifice) return;
        foreach (var hit in resolved.Hits)
            world.Events.Add(resolved.Action.Timing.DamageDelay, () => TakeDown(hit));
    }

    public void Tick(float delta, float elapsed) => gaols.Tick(delta, elapsed);

    private SimCharacter? Get(PartyRole role) => party.Get(role);

    private void TargetTank(PartyRole tank) => Titan?.SetTarget(Get(tank));

    private void ScheduleTumults(float at, int hits)
    {
        for (var i = 0; i < hits; i++) world.Events.Add(at + TumultInterval * i, gaols.Tumult);
    }

    private void CastWeightOfTheLand() => Titan?.Cast(ActionId.WeightOfTheLandTitan, animationLock: 2.1f);

    private void WeightOfTheLand(Core.EnemyActions.EnemyAction action)
    {
        foreach (var role in RoleList.Random(world.Rng, party, WeightOfTheLandPuddles).List)
        {
            if (Get(role) is not { } target) continue;
            UwuUtils.CastOnLocation(Titan, action, target.Position);
            state.Puddles.Add((new Vector2(target.Position.X, target.Position.Z), world.Events.Elapsed + WeightOfTheLandSnapshot));
        }
    }

    // Straight to the floor: Die would end the run on a death the strat asks for.
    private static void TakeDown(SimCharacter hit)
    {
        if (hit is ISimPartyMember member && UwuP3TitanState.Sacrifices.Contains(member.Role)) member.OnKilled(byEnvironment: false);
        else hit.Die(ActionId.WeightOfTheLand);
    }

    private void FailUnlessSacrificed()
    {
        var standing = UwuP3TitanState.Sacrifices.Where(role => Get(role).IsAlive()).ToList();
        if (standing.Count > 0)
            world.Fail($"{string.Join(", ", standing)} must go down in the second Weight of the Land");
    }

    private void RaiseSacrifices()
    {
        Raise(PartyRole.OffTank, by: PartyRole.RegenHealer);
        Raise(PartyRole.MeleeDpsA, by: PartyRole.ShieldHealer);
        Raise(PartyRole.MeleeDpsB, by: PartyRole.CasterDps);
        Raise(PartyRole.PhysRangedDps, by: PartyRole.CasterDps);
    }

    private void Raise(PartyRole role, PartyRole by)
    {
        if (Get(role) is not { Dead: true } member || !Get(by).IsAlive()) return;
        member.ClearRunState();
        member.TeleportTo(new Placement(state.RaiseSpot, member.Rotation));
        member.AddStatus(StatusId.Weakness, WeaknessSeconds);
        member.AddStatus(StatusId.Transcendent, TranscendentSeconds);
    }

    // Only with both healers down does another role get jailed.
    private PartyRole HealerToJail()
    {
        PartyRole[] healers = [state.JailedHealer, PartyRole.RegenHealer, PartyRole.ShieldHealer];
        return healers.Concat(RoleList.Random(world.Rng, party, 8).List).FirstOrDefault(role => Get(role).IsAlive());
    }
}
