using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Uwu;

namespace AnoMech.Scenarios.Uwu.P1Garuda;

public sealed class UwuP1GarudaJpAi : IScenarioAi<UwuP1GarudaState>
{
    public string Name => "新みんとっと";
    public string Group => "JP · PF";

    private const float RingRadius = 9.8f;
    private const float InterceptAheadOfStack = 2.2f;
    private const float MesohighInterceptFromSister = 5.5f;
    private const float FeatherClearance = 3.8f;
    private const float TornadoClearance = 8.8f;
    private const float GigastormClearance = 7.5f;
    private const float ArenaReach = 17.5f;
    private const float SearchStep = 0.5f;
    private const float LastCallForBubble = 65.75f;

    private static readonly Vector2 Centre = Vector2.Zero;
    private static readonly Vector2 PartySouth = new(0f, 2.8f);
    private static readonly Vector2 MainTankNorth = new(0f, -3.9f);
    private static readonly Vector2 WestOfBubble = new(0.3f, 1.4f);
    private static readonly Vector2 BubbleCleanseSpot = new(4.0f, 0.8f);
    private static readonly Vector2 EastOfFirstSpinyCyclone = new(0.3f, 1.2f);
    private static readonly Vector2 EastOfSecondSpinyCyclone = new(8.4f, 0.4f);
    private static readonly Vector2 EastOfGigastorm = new(10.0f, 0f);
    private static readonly Vector2 WestTetherHold = new(-7.1f, 0f);
    private static readonly Vector2 EastTetherHold = new(8.2f, 0.6f);
    private static readonly Vector2 EastInterceptInsideWickedWheel = new(4.5f, 0f);
    private static readonly Vector2 MainTankAtSecondPlumes = new(3f, -4.7f);

    private static readonly UwuP1GarudaPulls Pulls = new()
    {
        AfterFirstSong = null,
        FirstPlumes = new Vector3(0f, 0f, 2f),
        SpinyFixate = new Vector3(-0.4f, 0f, 1.2f),
        SpinyCyclone = new Vector3(7f, 0f, 0.3f),
        Gigastorm = new Vector3(8.6f, 0f, 0f),
        SistersSong = new Vector3(14f, 0f, 0f),
        SecondPlumes = (new Vector3(3f, 0f, -1.5f), 4f),
    };

    private UwuP1GarudaState state = null!;
    private SimWorld world = null!;

    public void Run(UwuP1GarudaState stateParam, SimWorld worldParam)
    {
        state = stateParam;
        world = worldParam;
        state.Pulls = Pulls;
        var ai = new AiManager(world);

        ai.Move(0.5f, () => AiMove.Create(OpenerSpots()).NaturalOrder());
        ai.Move(5.4f, HealersToEastEdgeOffTankInFront);
        ai.Move(5.6f, () => Only(PartyRole.MainTank, new Vector2(-3.6f, 0.4f)));
        ai.Move(8.0f, () => Only(PartyRole.MainTank, MainTankNorth));
        ai.Move(10.8f, ReturnToCentre);
        ai.Move(20.9f, () => Only(PartyRole.MainTank, new Vector2(-3.6f, 0.4f)));
        ai.Move(23.3f, () => Only(PartyRole.MainTank, MainTankNorth));
        ai.Move(24.0f, () => Only(PartyRole.OffTank, EastOfFirstSpinyCyclone));
        ai.Move(28.8f, () => Only(PartyRole.OffTank, EastOfSecondSpinyCyclone));
        ai.Move(30.0f, PartySouthOffTankLeadsTheSpinyPlume);
        ai.Move(34.3f, () => DodgeFeathers(34.3f, -ArenaReach, Keepout.Around(Pulls.Gigastorm, GigastormClearance) with { Exempt = PartyRole.OffTank }), jitter: 0f);
        ai.Move(37.0f, () => Only(PartyRole.OffTank, EastOfGigastorm));
        ai.Move(38.4f, () => StackAt(WestOfBubble, new Vector2(-0.1f, -2.3f)));
        ai.Move(46.6f, () => SingleIntoBubble(PartyRole.OffTank));
        ai.Move(47.8f, EveryoneOutsideBubbleForFirstFriction);
        ai.Move(51.0f, FiveIntoBubbleWithTheirFirstLowPressure);
        ai.Move(52.8f, () => StackAt(WestOfBubble, WestOfBubble));
        ai.Move(60.6f, () => SingleIntoBubble(PartyRole.MeleeDpsA));
        ai.Move(61.9f, () => StackAt(WestOfBubble, WestOfBubble));
        for (var t = 63.5f; t < LastCallForBubble; t += 0.1f)
            ai.Move(t, MeleeDpsBIntoBubbleOnceMeleeDpsAIsClear, jitter: 0f);
        ai.Move(66.8f, () => StackAt(PartySouth, PartySouth));
        ai.Move(69.2f, () => DodgeFeathers(69.2f, -ArenaReach), jitter: 0f);
        ai.Move(72.3f, () => StackAt(PartySouth, MainTankNorth));
        ai.Move(90.1f, () => DodgeFeathers(90.1f, -ArenaReach), jitter: 0f);
        ai.Move(92.6f, MainTankPullsGarudaEastPartyCentre);
        ai.Move(94.3f, OffTankInterceptsMainTankWaitsForWickedWheel);
        ai.Move(96.8f, MainTankIntercepts);
        ai.Move(101.35f, () => DodgeFeathers(101.35f, -ArenaReach, Keepout.Around(state.SuparnaSongIntercept, TornadoClearance), Keepout.Around(state.ChiradaSongIntercept, TornadoClearance)), jitter: 0f);
        ai.Move(106.0f, () => StackAt(PartySouth, MainTankAtSecondPlumes));
        for (var t = 119.7f; t < 123.9f; t += 0.3f)
            ai.Move(t, TakeMesohighTethersAt(t), jitter: 0f);
        ai.Move(125.0f, () => StackAt(PartySouth, EastTetherHold));
        ai.Move(127.1f, () => DodgeFeathers(127.1f, -ArenaReach), jitter: 0f);
    }

    private static Vector2?[] OpenerSpots() =>
    [
        MainTankNorth,
        new(3.2f, 0.3f),
        new(6.5f, -0.8f),
        new(6.5f, 0.8f),
        new(-2.0f, 3.0f),
        new(-1.0f, 3.5f),
        new(-3.0f, 4.0f),
        new(-2.0f, 4.5f),
    ];

    private static IAiMove HealersToEastEdgeOffTankInFront()
    {
        var spots = new Vector2?[8];
        spots[(int)PartyRole.OffTank] = new Vector2(9.6f, 0f);
        spots[(int)PartyRole.RegenHealer] = new Vector2(14.4f, -0.5f);
        spots[(int)PartyRole.ShieldHealer] = new Vector2(14.4f, 0.5f);
        return AiMove.Create(spots).NaturalOrder();
    }

    private static IAiMove ReturnToCentre()
    {
        var spots = StackSpots(PartySouth + new Vector2(-1.5f, 0f), MainTankNorth);
        spots[(int)PartyRole.OffTank] = new Vector2(-4.5f, 1.5f);
        return AiMove.Create(spots).NaturalOrder();
    }

    private static IAiMove PartySouthOffTankLeadsTheSpinyPlume()
    {
        var spots = StackSpots(PartySouth, MainTankNorth);
        spots[(int)PartyRole.OffTank] = null;
        return AiMove.Create(spots).NaturalOrder();
    }

    private static IAiMove EveryoneOutsideBubbleForFirstFriction() => AiMove.Create(
        new(-0.2f, 1.5f),
        new(1.1f, 1.0f),
        new(0.4f, 1.1f),
        new(0.7f, 1.9f),
        new(0f, 0.8f),
        new(-0.3f, 2.0f),
        new(0.3f, 1.6f),
        new(0.4f, 2.4f)
    ).NaturalOrder();

    private static readonly PartyRole[] CleansersAfterFirstFriction =
        [PartyRole.OffTank, PartyRole.RegenHealer, PartyRole.ShieldHealer, PartyRole.PhysRangedDps, PartyRole.CasterDps];

    private IAiMove FiveIntoBubbleWithTheirFirstLowPressure()
    {
        var spots = new Vector2?[8];
        foreach (var role in CleansersAfterFirstFriction.Where(HoldsLowPressure)) spots[(int)role] = BubbleCleanseSpot;
        return AiMove.Create(spots).NaturalOrder();
    }

    private static IAiMove Only(PartyRole role, Vector2 spot)
    {
        var spots = new Vector2?[8];
        spots[(int)role] = spot;
        return AiMove.Create(spots).NaturalOrder();
    }

    private static IAiMove StackAt(Vector2 party, Vector2 mainTank) => AiMove.Create(StackSpots(party, mainTank)).NaturalOrder();

    private static Vector2?[] StackSpots(Vector2 party, Vector2 mainTank)
    {
        var spots = new Vector2?[8];
        spots[0] = mainTank;
        for (var slot = 1; slot < 8; slot++) spots[slot] = party;
        return spots;
    }

    private static IAiMove SingleIntoBubble(PartyRole cleanser)
    {
        var spots = StackSpots(WestOfBubble, WestOfBubble);
        spots[(int)cleanser] = BubbleCleanseSpot;
        return AiMove.Create(spots).NaturalOrder();
    }

    private IAiMove MeleeDpsBIntoBubbleOnceMeleeDpsAIsClear() =>
        HoldsLowPressure(PartyRole.MeleeDpsB) && !HoldsLowPressure(PartyRole.MeleeDpsA)
            ? Only(PartyRole.MeleeDpsB, BubbleCleanseSpot)
            : AiMove.Create(new Vector2?[8]).NaturalOrder();

    private bool HoldsLowPressure(PartyRole role) =>
        world.Party.Get(role) is { } member && member.IsAlive() && member.HasStatus(UwuConstants.StatusId.ThermalLow);

    private static IAiMove MainTankPullsGarudaEastPartyCentre() => StackAt(Centre, new Vector2(16.5f, 0f));

    private IAiMove OffTankInterceptsMainTankWaitsForWickedWheel()
    {
        state.SuparnaSongIntercept = ToWorld(InterceptClearOfWickedWheel(state.SuparnaSongSpot));
        state.ChiradaSongIntercept = ToWorld(InterceptClearOfWickedWheel(state.ChiradaSongSpot));
        var spots = new Vector2?[8];
        spots[(int)PartyRole.MainTank] = MainTankSister() switch
        {
            0f => new Vector2(11.5f, -5f),
            180f => new Vector2(11.5f, 5f),
            _ => new Vector2(16.5f, 0f),
        };
        spots[(int)PartyRole.OffTank] = Flat(MainTankTakesSuparna() ? state.ChiradaSongIntercept : state.SuparnaSongIntercept);
        return AiMove.Create(spots).NaturalOrder();
    }

    private IAiMove MainTankIntercepts() =>
        Only(PartyRole.MainTank, Flat(MainTankTakesSuparna() ? state.SuparnaSongIntercept : state.ChiradaSongIntercept));

    private static Vector2 InterceptClearOfWickedWheel(Vector3 sister) =>
        Cardinal(sister) == 90f ? EastInterceptInsideWickedWheel : InterceptSpot(sister, Centre);

    private static readonly float[] MainTankPriorityEastNorthSouthWest = [90f, 0f, 180f, 270f];

    private static float Cardinal(Vector3 spot) => MathF.Round(UwuP1GarudaState.BearingOf(spot) / 90f) * 90f % 360f;

    private float MainTankSister() =>
        MainTankPriorityEastNorthSouthWest.First(c => c == Cardinal(state.SuparnaSongSpot) || c == Cardinal(state.ChiradaSongSpot));

    private bool MainTankTakesSuparna() => Cardinal(state.SuparnaSongSpot) == MainTankSister();

    private static Vector2 InterceptSpot(Vector3 sister, Vector2 stack)
    {
        var start = Flat(sister);
        var ring = PointOnRingTowards(start, stack);
        if (Vector2.Distance(ring, stack) >= InterceptAheadOfStack && Vector2.Distance(start, ring) < Vector2.Distance(start, stack))
            return ring;
        return stack + Vector2.Normalize(start - stack) * InterceptAheadOfStack;
    }

    private static Vector2 PointOnRingTowards(Vector2 start, Vector2 towards)
    {
        var direction = Vector2.Normalize(towards - start);
        var b = Vector2.Dot(start, direction);
        var c = start.LengthSquared() - RingRadius * RingRadius;
        var along = -b - MathF.Sqrt(MathF.Max(0f, b * b - c));
        return start + direction * along;
    }

    private Func<IAiMove> TakeMesohighTethersAt(float now) => TakeMesohighTethers;

    private IAiMove TakeMesohighTethers()
    {
        var spots = StackSpots(PartySouth, EastTetherHold);
        spots[(int)PartyRole.CasterDps] = TetherTakeSpot(state.SuparnaMesohigh, PartyRole.CasterDps, WestTetherHold);
        spots[(int)PartyRole.MainTank] = TetherTakeSpot(state.ChiradaMesohigh, PartyRole.MainTank, EastTetherHold);
        return AiMove.Create(spots).NaturalOrder();
    }

    private Vector2 TetherTakeSpot(SimTether? tether, PartyRole taker, Vector2 holdSpot)
    {
        if (tether?.A is not { } sister || tether.B is not { } holder || holder == world.Party.Get(taker)) return holdSpot;
        var anchor = Flat(sister.Position);
        var toHolder = Flat(holder.Position) - anchor;
        return toHolder.Length() < 0.1f ? holdSpot : anchor + Vector2.Normalize(toHolder) * MesohighInterceptFromSister;
    }

    private readonly record struct Keepout(Vector2 Centre, float Radius)
    {
        public PartyRole? Exempt { get; init; }

        public static Keepout Around(Vector3 centre, float radius) => new(Flat(centre), radius);
    }

    private IAiMove DodgeFeathers(float now, float nonMainTankMinZ, params Keepout[] hazards) =>
        EveryoneOffTheFeathers(nonMainTankMinZ, hazards);

    private IAiMove EveryoneOffTheFeathers(float nonMainTankMinZ, Keepout[] hazards)
    {
        var puddles = new List<Vector2>();
        for (var slot = 0; slot < 8; slot++)
            if (world.Party.Get(slot) is { } member && member.IsAlive()) puddles.Add(Flat(member.Position));

        var spots = new Vector2?[8];
        for (var slot = 0; slot < 8; slot++)
        {
            if (world.Party.Get(slot) is not { } member || !member.IsAlive()) continue;
            var minZ = slot == (int)PartyRole.MainTank ? -ArenaReach : nonMainTankMinZ;
            spots[slot] = NearestSafeSpot(Flat(member.Position), puddles, hazards.Where(h => h.Exempt != (PartyRole)slot).ToList(), minZ);
        }
        return AiMove.Create(spots).NaturalOrder();
    }

    private static Vector2 NearestSafeSpot(Vector2 from, IReadOnlyList<Vector2> puddles, IReadOnlyList<Keepout> hazards, float minZ)
    {
        var best = from;
        var bestDistance = float.MaxValue;
        for (var x = -ArenaReach; x <= ArenaReach; x += SearchStep)
            for (var z = -ArenaReach; z <= ArenaReach; z += SearchStep)
            {
                var spot = new Vector2(x, z);
                if (spot.Length() > ArenaReach || z < minZ) continue;
                if (puddles.Any(p => Vector2.Distance(p, spot) < FeatherClearance)) continue;
                if (hazards.Any(h => Vector2.Distance(h.Centre, spot) < h.Radius)) continue;
                var distance = Vector2.Distance(from, spot);
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                best = spot;
            }
        return best;
    }

    private static Vector2 Flat(Vector3 p) => new(p.X, p.Z);

    private static Vector3 ToWorld(Vector2 p) => new(p.X, 0f, p.Y);
}
