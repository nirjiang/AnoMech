using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P5CombatPreview;
using static AnoMech.Scenarios.Fru.FruConstants;
using static AnoMech.Scenarios.Fru.P2Usurper.FruP2UsurperState;
using Actions = AnoMech.Scenarios.Fru.FruActions;

namespace AnoMech.Scenarios.Fru.P2Usurper;

// The stage's own mechanics; Diamond Dust and Light Rampant bring their own JP strats. Quadruple Slap:
// the co-tank provokes between the two slaps, a bot by itself, a player by their own press. Mirror, Mirror:
// melee bait the Usurper's cones and ranged the white mirror's, then melee take the red mirror on the
// Usurper's side and ranged the other, each group with its tanks or healers flanking the mirror and
// its DPS in front. Banish III's pairs are MT/D1, ST/D2, H1/D3 and H2/D4. In the intermission each
// pair breaks one Crystal of Light, stepping out of what the crystals put on a cast bar, then all
// take the Ice Veil.
public sealed class FruP2UsurperJpAi : IScenarioAi<FruP2UsurperState>
{
    public string Name => "JP · Lily Doll mirrors / DPS pairs + prototype actions (experimental)";
    public string Group => "JP";

    // UNVERIFIED when: once the first slap's hit is confirmed, before the second's bar starts.
    private const float CoTankProvokesAt = QuadrupleSlapFirstAt + 6f;
    private const float BaitDistance = 2.5f;
    private const float FrontBearing = 22f;
    private const float FlankBearing = 75f;
    private const float BanishSideOctants = 0.6f;
    private const float PairRadius = 16f;
    private const float SpreadOuterRadius = 17f;
    private const float SpreadInnerRadius = 11f;
    // After the cones' damage lands, so no one walks into another's.
    private const float LeaveConesAfter = 0.9f;
    // The last look at where everyone stands before a wave of cones, and when bots have settled.
    private const float AdjustBefore = 1f;
    private const float SettleBefore = 0.3f;
    // How far a bot keeps from a cone it isn't baiting, and its own cone from anyone else.
    private const float ConeClearance = 1f;
    // Where a bot may shift to: inside the Scythe Kick's 4y hole, and on the platform.
    private static readonly float[] ShiftRadii = [1.5f, 2.5f, 3.3f];
    private const int ShiftDirections = 24;
    private const float PlatformRadius = 19.5f;
    private static readonly Vector3 RayStack = new(0, 0, 4);
    private const float RunSpeed = 6.5f;
    // Inside a melee action's reach of a crystal's 1.5y hitbox and of the Ice Veil's 5y one.
    private const float CrystalStandOff = 4.2f;
    private const float VeilStandOff = 7f;
    private const float StandOffSlack = 0.3f;
    private const float ReplanEvery = 0.5f;
    private const float DodgeClearance = 0.75f;
    private const int RingSpots = 24;
    private const int WaySamples = 5;

    private FruP2UsurperState state = null!;

    public void Run(FruP2UsurperState stateParam, SimWorld world)
    {
        state = stateParam;
        var ai = new AiManager(world);
        FruP5CombatPreviewAi.CloseOnBossAfterMechanics(world, 0f);
        world.Events.Add(CoTankProvokesAt, () => ProvokeForTheSecondSlap(world));
        ai.Move(HallowedRayAt, () => ByRole(_ => RayStack), jitter: 0f);
        ai.Move(MirrorsShowAt, () => ByRole(FirstBaitSpot), jitter: 0f, arrivalTime: MirrorKicksAt - 1f);
        ai.Move(FirstConesAt - AdjustBefore, () => ClearOfOtherCones(world, FirstBaitSpot, FirstAnchor), jitter: 0f, arrivalTime: FirstConesAt - SettleBefore);
        ai.Move(FirstConesAt + LeaveConesAfter, () => ByRole(RedBaitSpot), jitter: 0f, arrivalTime: RedKicksLandAt - 0.5f);
        ai.Move(RedConesAt - AdjustBefore, () => ClearOfOtherCones(world, RedBaitSpot, RedAnchor), jitter: 0f, arrivalTime: RedConesAt - SettleBefore);
        ai.Move(RedConesAt + LeaveConesAfter, () => ByRole(BanishSpot), jitter: 0f, arrivalTime: BanishLandsAt - 0.5f);
        FruP5CombatPreviewAi.CloseOnBossAfterMechanics(world, LightRampantEndsAt);
    }

    internal void RunCrystals(FruP2UsurperState stateParam, SimWorld world, float startAt)
    {
        state = stateParam;
        var ai = new AiManager(world);
        ai.Move(SwellingFrostAt + SwellingFrostEndsAfter - startAt, () => ByRole(CrystalSpot), jitter: 0f);
        for (var step = 0; CrystalsOpenAt + step * ReplanEvery < EndlessIceAgeAt + EndlessIceAgeSeconds; step++)
            world.Events.Add(CrystalsOpenAt + step * ReplanEvery - startAt, () => HoldTheCrystals(world));
    }

    // The second slap then goes to the tank without the first's vulnerability.
    private void ProvokeForTheSecondSlap(SimWorld world)
    {
        if (state.Targeting is not { } targeting || state.FirstSlapTarget is not { } top || targeting.CurrentTarget() != top) return;
        var coTank = world.Party.Get(ReferenceEquals(top, world.Party.Get(PartyRole.MainTank)) ? PartyRole.OffTank : PartyRole.MainTank);
        if (coTank is not null && coTank.IsAlive() && world.Party.IsBotDriven(coTank)) targeting.TryProvoke(coTank);
    }

    // UNVERIFIED which pair takes which Crystal of Light: Banish III's pairs, clockwise from north.
    private static int CrystalOf(PartyRole role) => role switch
    {
        PartyRole.MainTank or PartyRole.MeleeDpsA => 0,
        PartyRole.ShieldHealer or PartyRole.CasterDps => 1,
        PartyRole.OffTank or PartyRole.MeleeDpsB => 2,
        _ => 3,
    };

    // Either side of the pair's crystal along the rim, the DPS clockwise of it.
    private static Vector3 CrystalSpot(PartyRole role)
    {
        var crystal = LightCrystalPosition(CrystalOf(role));
        var outward = Vector3.Normalize(crystal);
        var clockwise = new Vector3(-outward.Z, 0, outward.X);
        return crystal + clockwise * (role.IsDps() ? CrystalStandOff : -CrystalStandOff);
    }

    // Each bot on the crystal it is to break: its pair's Crystal of Light, then the nearest still
    // standing, then the Ice Veil. It stays put unless an area on a cast bar takes in where it
    // stands or is headed; then it takes the nearest clear spot round its crystal, by a way that
    // enters no area it is clear of where there is one.
    private void HoldTheCrystals(SimWorld world)
    {
        if (state.IceVeil is not { } veil || world.Combat is not { } combat) return;
        var now = world.Events.Elapsed;
        var shown = state.Telegraphs.Where(telegraph => telegraph.Until > now).Select(telegraph => telegraph.Area).ToList();
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            if (world.Party.Get(role) is not { } bot || !bot.IsAlive() || !world.Party.IsBotDriven(bot)) continue;
            var from = bot.Position;
            var crystal = Standing(state.LightCrystalsOnField[CrystalOf(role)])
                          ?? state.LightCrystalsOnField.Select(Standing).OfType<SimEnemy>().MinBy(light => Vector3.DistanceSquared(light.Position, from))
                          ?? veil;
            combat.SetFocus(bot, crystal);
            var standOff = ReferenceEquals(crystal, veil) ? VeilStandOff : CrystalStandOff;
            var held = bot.MoveDestination ?? from;
            if (Vector3.Distance(held, crystal.Position) <= standOff + StandOffSlack && Clear(shown, held)) continue;
            var clearOfNow = shown.Where(area => Clear([area], from)).ToList();
            var spots = Ring(crystal.Position, standOff).Where(spot => Clear(shown, spot)).OrderBy(spot => Vector3.DistanceSquared(spot, from)).ToList();
            var ways = spots.Where(spot => Enumerable.Range(1, WaySamples).All(i => Clear(clearOfNow, Vector3.Lerp(from, spot, i / (float)WaySamples))));
            foreach (var spot in ways.Concat(spots).Take(1)) bot.MoveTo(spot, speed: RunSpeed);
        }
    }

    private static SimEnemy? Standing(SimEnemy? crystal) => crystal is { Dead: false, IsActive: true } ? crystal : null;

    private static bool Clear(IReadOnlyList<AoeQuery> areas, Vector3 spot)
        => areas.All(area => area.SignedDistance(spot) is not { } toEdge || toEdge > DodgeClearance);

    private static IEnumerable<Vector3> Ring(Vector3 centre, float radius)
        => from k in Enumerable.Range(0, RingSpots)
           let angle = k * MathF.Tau / RingSpots
           let spot = centre + new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle)) * radius
           where new Vector2(spot.X, spot.Z).Length() <= PlatformRadius
           select spot;

    private static bool Melee(PartyRole role) => role is PartyRole.MainTank or PartyRole.OffTank or PartyRole.MeleeDpsA or PartyRole.MeleeDpsB;

    // Bearing from the group's forward, left negative: tanks and healers flank, DPS in front.
    private static float Bearing(PartyRole role, float flank, float front) => role switch
    {
        PartyRole.MainTank or PartyRole.RegenHealer => -flank,
        PartyRole.OffTank or PartyRole.ShieldHealer => flank,
        PartyRole.MeleeDpsA or PartyRole.PhysRangedDps => -front,
        _ => front,
    };

    // Melee around the Usurper, forward away from the white mirror; ranged on the white mirror,
    // forward toward her.
    private Vector3 FirstBaitSpot(PartyRole role)
        => Melee(role)
            ? Around(state.ScytheKickPosition, state.ScytheKickPosition, Bearing(role, 90f, 45f))
            : Around(state.WhitePosition, -state.WhitePosition, Bearing(role, FlankBearing, FrontBearing));

    private Vector3 RedBaitSpot(PartyRole role)
    {
        var mirror = Melee(role) ? state.MeleeRedPosition : state.RangedRedPosition;
        return Around(mirror, -mirror, Bearing(role, FlankBearing, FrontBearing));
    }

    // Each group's cone source, whose Scythe Kick hole it stands in.
    private Vector3 FirstAnchor(PartyRole role) => Melee(role) ? state.ScytheKickPosition : state.WhitePosition;
    private Vector3 RedAnchor(PartyRole role) => Melee(role) ? state.MeleeRedPosition : state.RangedRedPosition;

    // Each bot's spot for a wave of cones, shifted within its hole where it would stand in a cone
    // baited off someone else or its own cone would take someone in. Players count where they stand.
    private static IAiMove ClearOfOtherCones(SimWorld world, Func<PartyRole, Vector3> spotFor, Func<PartyRole, Vector3> anchorFor)
    {
        var roles = Enum.GetValues<PartyRole>();
        var members = roles.Select(role => world.Party.Get(role) is { } m && m.IsAlive() ? m : null).ToArray();
        var spots = roles.Select(role => members[(int)role] is { } m && !world.Party.IsBotDriven(m) ? m.Position : spotFor(role)).ToArray();
        var sources = roles.Select(anchorFor).Distinct().ToArray();
        for (var pass = 0; pass < 2; pass++)
            foreach (var role in roles)
            {
                var i = (int)role;
                if (members[i] is not { } bot || !world.Party.IsBotDriven(bot)) continue;
                var preferred = spotFor(role);
                var best = spots[i];
                var bestClearance = Clearance(spots, members, sources, i);
                foreach (var candidate in ShiftsAround(anchorFor(role)).Prepend(preferred))
                {
                    spots[i] = candidate;
                    var clearance = Clearance(spots, members, sources, i);
                    if (clearance > bestClearance
                        || (clearance == bestClearance && Vector3.DistanceSquared(candidate, preferred) < Vector3.DistanceSquared(best, preferred)))
                        (best, bestClearance) = (candidate, clearance);
                }
                spots[i] = best;
            }
        return ByRole(role => spots[(int)role]);
    }

    // Up to ConeClearance: how far member `i` is from every cone it isn't baiting, and everyone else
    // from its own cone.
    private static float Clearance(Vector3[] spots, SimCharacter?[] members, Vector3[] sources, int i)
    {
        var clearance = ConeClearance;
        foreach (var source in sources)
            foreach (var bait in Enumerable.Range(0, spots.Length).Where(j => members[j] is not null)
                         .OrderBy(j => Vector3.DistanceSquared(spots[j], source)).Take(ConeBaits))
            {
                var cone = new AoeQuery(ActionId.HouseOfLightDiamondDust, new Placement(source, 0f).Face(spots[bait]), size: Actions.HouseOfLightDiamondDust.Area.Size);
                for (var j = 0; j < spots.Length; j++)
                    if (j != bait && members[j] is not null && (j == i || bait == i))
                        clearance = MathF.Min(clearance, cone.SignedDistance(spots[j]) ?? clearance);
            }
        return clearance;
    }

    private static IEnumerable<Vector3> ShiftsAround(Vector3 anchor)
        => from radius in ShiftRadii
           from k in Enumerable.Range(0, ShiftDirections)
           let angle = k * MathF.Tau / ShiftDirections
           let spot = anchor + new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle)) * radius
           where new Vector2(spot.X, spot.Z).Length() <= PlatformRadius
           select spot;

    private Vector3 BanishSpot(PartyRole role)
    {
        var octant = Melee(role) ? state.MeleeRedOctant : state.RangedRedOctant;
        var left = role is PartyRole.MainTank or PartyRole.RegenHealer or PartyRole.MeleeDpsA or PartyRole.PhysRangedDps;
        var side = octant + (left ? -BanishSideOctants : BanishSideOctants);
        if (state.BanishPairs) return Point(side, PairRadius);
        return Point(side, role.IsDps() ? SpreadInnerRadius : SpreadOuterRadius);
    }

    private static Vector3 Around(Vector3 anchor, Vector3 forward, float degrees)
    {
        var f = Vector3.Normalize(forward);
        var right = new Vector3(-f.Z, 0, f.X);
        var angle = degrees * MathF.PI / 180f;
        return anchor + (f * MathF.Cos(angle) + right * MathF.Sin(angle)) * BaitDistance;
    }

    private static IAiMove ByRole(Func<PartyRole, Vector3> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => (Vector2?)new Vector2(at(role).X, at(role).Z)).ToArray()).NaturalOrder();
}
