using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Uwu.P3TitanGaols;
using static AnoMech.Scenarios.Uwu.UwuConstants;

namespace AnoMech.Scenarios.Uwu.P3Titan;

public sealed class UwuP3TitanAi : IScenarioAi<UwuP3TitanState>
{
    string IScenarioAi.Group => "JP · PF";
    public string Name => "新みんとっと";

    private const float Spread = 0.3f;
    private const float RimRadius = 11.3f;
    private const float PuddleClearance = 6.7f;
    private const float LandslideClearance = 0.8f;

    private const float TitanStopsShort = 5f;
    private const float SecondBusters = 180f;
    private const float ThirdBuster = SecondBusters - 82f;

    private static readonly Vector2 North = new(0f, -TitanStopsShort);
    private static readonly Vector2 East = new(TitanStopsShort, 0f);
    private static readonly Vector2 South = new(0f, 6.7f);
    private static readonly Vector2 West = new(-6.7f, 0f);
    private static readonly Vector2 TitansLeftSide = new(12f, -5.8f);
    private static readonly Vector2 TitansRightSide = new(12f, 5.8f);
    private static readonly Vector2 InFrontOfTitan = new(1f, 0f);

    private UwuP3TitanState state = null!;
    private SimWorld world = null!;

    public void Run(UwuP3TitanState stateParam, SimWorld worldParam)
    {
        state = stateParam;
        world = worldParam;
        var ai = new AiManager(world);

        ai.Move(0f, () => TankAndParty(PartyRole.MainTank, new(0f, -18.3f), new(0f, 18.3f)), jitter: 0f, arrivalTime: 4.5f);
        ai.Move(5.5f, () => TankAndParty(PartyRole.MainTank, North, South), jitter: 0f);
        ai.Move(23.7f, () => TankAndParty(PartyRole.MainTank, East, West), jitter: 0f);
        ai.Move(26.7f, SurvivorsBackWhereTheyStood, jitter: 0f);

        world.Events.Add(26.13f, () => new UwuP3TitanGaolsAi(jp: true, wholePhase: true).RunFromFirstJump(state.Gaols, world));

        ai.Move(51.1f, () => RaisedTo(state.Gaols.FromJumpFrame(TitansLeftSide)), jitter: 0f);
        ai.Move(52.25f, RaisedBetweenTheLandslidesClearOfTheGaols, jitter: 0f);

        ai.Move(67.05f, () => Together(state.Gaols.FromJumpFrame(TitansLeftSide)), jitter: 0f, arrivalTime: 69f);
        ai.Move(69.2f, () => Together(state.Gaols.FromJumpFrame(TitansRightSide)), jitter: 0f);
        ai.Move(72.2f, () => Together(state.Gaols.FromJumpFrame(InFrontOfTitan)), jitter: 0f);
        ai.Move(74.85f, () => BetweenTheVisibleLandslides(0f, 15f), jitter: 0f);
        ai.Move(76.75f, () => WhereTheVisibleLandslidesWere(0f, 15f), jitter: 0f);

        ai.Move(79.1f, PullTitanToTheMiddle, jitter: 0f);
        ai.Move(83.1f, () => Together(Rim(180f)), jitter: 0f, arrivalTime: 88f);
        ai.Move(90.8f, () => TankAndParty(PartyRole.MainTank, Towards(0f, 4f), Vector2.Zero), jitter: 0f);
        ai.Move(102.75f, () => BetweenTheVisibleLandslides(0f, RimRadius), jitter: 0f);
        ai.Move(104.65f, () => WhereTheVisibleLandslidesWere(0f, RimRadius), jitter: 0f);

        ai.Move(107.1f, () => TankAndParty(PartyRole.OffTank, Towards(SecondBusters, 8f), Vector2.Zero), jitter: 0f);
        ai.Move(110.1f, () => TankAndParty(PartyRole.OffTank, Rim(SecondBusters), Vector2.Zero), jitter: 0f);
        ai.Move(121.8f, () => Together(Rim(SecondBusters)), jitter: 0f);
        ai.Move(125.8f, () => TankAndParty(PartyRole.MainTank, Rim(SecondBusters - 41f), Rim(SecondBusters + 38f)), jitter: 0f);
        ai.Move(128.8f, () => TankAndParty(PartyRole.MainTank, Rim(ThirdBuster), Rim(SecondBusters + 75f)), jitter: 0f);
        ai.Move(131.75f, () => BetweenTheVisibleLandslides(RimRadius, RimRadius), jitter: 0f);
        ai.Move(134.45f, () => WhereTheVisibleLandslidesWere(RimRadius, RimRadius), jitter: 0f);

        ai.Move(138.2f, () => TankAndParty(PartyRole.MainTank, Rim(ThirdBuster), Vector2.Zero), jitter: 0f);
        ai.Move(146.2f, () => Together(Vector2.Zero), jitter: 0f);
        ai.Move(148.3f, () => Together(Rim(ThirdBuster + 180f)), jitter: 0f);
        ai.Move(151.3f, () => Together(Vector2.Zero), jitter: 0f);
        ai.Move(154.3f, () => Together(Rim(ThirdBuster + 180f)), jitter: 0f);
    }

    private Vector2 Rim(float clockwiseFromTheJump) => Towards(clockwiseFromTheJump, RimRadius);

    private Vector2 Towards(float clockwiseFromTheJump, float radius) =>
        Flat(UwuP3TitanGaolsState.AtBearing(state.SecondJumpBearing + clockwiseFromTheJump, radius));

    private static IAiMove TankAndParty(PartyRole tank, Vector2 tankSpot, Vector2 partySpot) =>
        Move(role => role == tank ? tankSpot : partySpot + Apart(role));

    private static IAiMove Together(Vector2 spot) => Move(role => spot + Apart(role));

    private IAiMove SurvivorsBackWhereTheyStood() =>
        Move(role => role == PartyRole.MainTank ? North : UwuP3TitanState.Sacrifices.Contains(role) ? null : South + Apart(role));

    private static IAiMove RaisedTo(Vector2 spot) =>
        Move(role => UwuP3TitanState.Sacrifices.Contains(role) ? spot + Apart(role) : null);

    private IAiMove RaisedBetweenTheLandslidesClearOfTheGaols()
    {
        var clear = SpotsClearOf(ActionId.LandslideLine, Geometry.TitanLandslideOffsets.ToArray(), 0f, 15f)
            .Where(spot => Enumerable.Range(0, 3).All(order => Vector2.Distance(state.Gaols.GaolSpot(order), spot) > PuddleClearance))
            .ToList();
        return RaisedTo(NearestTo(state.Gaols.FromJumpFrame(TitansLeftSide), clear));
    }

    private IAiMove PullTitanToTheMiddle() => Together(-TitanStopsShort * Vector2.Normalize(Flat(Titan().Position)));

    private IAiMove BetweenTheVisibleLandslides(float minRadius, float maxRadius) =>
        ToNearestSpotClearOf(ActionId.LandslideLine, Geometry.TitanLandslideOffsets.ToArray(), minRadius, maxRadius);

    private IAiMove WhereTheVisibleLandslidesWere(float minRadius, float maxRadius) =>
        ToNearestSpotClearOf(ActionId.LandslideAwaken, Geometry.TitanLandslideAwakenOffsets.ToArray(), minRadius, maxRadius);

    private IAiMove ToNearestSpotClearOf(uint landslide, float[] offsets, float minRadius, float maxRadius)
    {
        var clear = SpotsClearOf(landslide, offsets, minRadius, maxRadius);
        var party = NearestTo(PartyCentre(), clear);
        return Move(role => role == PartyRole.MainTank ? NearestTo(Flat(world.Party.Get(role)!.Position), clear) : party + Apart(role));
    }

    private SimEnemy Titan() => world.Children.OfType<SimEnemy>().First(enemy => enemy.BNpcBaseId == BNpcBaseId.Titan);

    private List<Vector2> SpotsClearOf(uint landslide, float[] offsets, float minRadius, float maxRadius)
    {
        var titan = Titan().Placement();
        var lines = offsets.Select(offset => new AoeQuery(landslide, titan with { Rotation = titan.Rotation + offset })).ToList();
        var puddles = state.Puddles.Where(puddle => puddle.Until > world.Events.Elapsed).ToList();
        return SpotsAround(minRadius, maxRadius)
            .Where(spot => lines.All(line => line.SignedDistance(new Vector3(spot.X, 0f, spot.Y)) > LandslideClearance))
            .Where(spot => puddles.All(puddle => Vector2.Distance(puddle.At, spot) > PuddleClearance))
            .ToList();
    }

    private static Vector2 NearestTo(Vector2 from, List<Vector2> spots) => spots.MinBy(spot => Vector2.DistanceSquared(spot, from));

    private Vector2 PartyCentre()
    {
        var others = Enum.GetValues<PartyRole>().Where(role => role != PartyRole.MainTank).Select(role => Flat(world.Party.Get(role)!.Position)).ToList();
        return others.Aggregate(Vector2.Add) / others.Count;
    }

    private static IEnumerable<Vector2> SpotsAround(float minRadius, float maxRadius)
    {
        for (var radius = maxRadius; radius >= minRadius; radius -= 0.5f)
            for (var bearing = 0f; bearing < 360f; bearing += 3f)
                yield return Flat(UwuP3TitanGaolsState.AtBearing(bearing, radius));
    }

    private static IAiMove Move(Func<PartyRole, Vector2?> spot) =>
        AiMove.Create(Enum.GetValues<PartyRole>().Select(spot).ToArray()).NaturalOrder();

    private static Vector2 Apart(PartyRole role) => Flat(UwuP3TitanGaolsState.AtBearing(45f * (int)role, Spread));

    private static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}
