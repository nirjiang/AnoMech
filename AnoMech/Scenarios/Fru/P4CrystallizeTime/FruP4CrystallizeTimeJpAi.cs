using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using static AnoMech.Scenarios.Fru.FruConstants;
using static AnoMech.Scenarios.Fru.P4CrystallizeTime.FruP4CrystallizeTimeRoutes;
using static AnoMech.Scenarios.Fru.P4CrystallizeTime.FruP4CrystallizeTimeState;

namespace AnoMech.Scenarios.Fru.P4CrystallizeTime;

public sealed class FruP4CrystallizeTimeJpAi : IScenarioAi<FruP4CrystallizeTimeState>
{
    public string Name => "JP · Nukemaru / red ice sprint / Y Return + anti-KB / ST solo";
    public string Group => "JP";

    private const float RunSpeed = 6f;
    private const float AeroKnockbackEndsAt = 27.45f;
    private const float StopCleansingAt = 41.1f;
    private const float ArrivalMargin = 0.25f;

    private static readonly PartyRole[] Priority =
        [PartyRole.RegenHealer, PartyRole.MainTank, PartyRole.OffTank, PartyRole.MeleeDpsA,
         PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps, PartyRole.ShieldHealer];

    private FruP4CrystallizeTimeState state = null!;
    private SimWorld world = null!;
    private readonly Dictionary<PartyRole, CrystallizeTimeAssignment> assignments = new();
    private readonly Dictionary<PartyRole, CrystallizeTimeAssignment> puddleTargets = new();
    private readonly HashSet<PartyRole> knockedByAero = [];
    private readonly HashSet<PartyRole> holdingClaw = [];
    private readonly HashSet<PartyRole> holdingFang = [];
    private readonly Dictionary<PartyRole, int> moveOrders = new();
    private float elapsed;

    public void Run(FruP4CrystallizeTimeState stateParam, SimWorld worldParam)
    {
        state = stateParam;
        world = worldParam;
        elapsed = 0f;
        puddleTargets.Clear();
        knockedByAero.Clear();
        holdingClaw.Clear();
        holdingFang.Clear();
        moveOrders.Clear();
        AssignSidesByPriority();

        world.Events.Add(DebuffsAt, AnnouncePuddles);
        foreach (var (at, route, arriveBy) in Routes())
            world.Events.Add(at, () => FollowRoute(route, arriveBy));
        world.Events.Add(25.9f, RememberWhoAeroKnocksBack);
        world.Events.Add(StopCleansingAt, () => MoveEveryBot(RewindSpot, arriveBy: 42.5f));
        world.Events.Add(44.85f, SpreadForSpiritTaker);
        world.Events.Add(49.8f, UseKnockbackImmunity);
        world.Events.Add(61.7f, () => MoveEveryBot(AkhMornSpot, arriveBy: 68.9f));
    }

    public void Tick(FruP4CrystallizeTimeState stateParam, SimWorld worldParam, float delta)
    {
        elapsed += delta;
        foreach (var bot in Bots())
        {
            var role = ((ISimPartyMember)bot).Role;
            ReactToClawCaught(bot, role);
            ReactToFangCleansed(bot, role);
        }
        ChasePuddles();
    }

    private void AssignSidesByPriority()
    {
        assignments.Clear();
        foreach (var role in Enum.GetValues<PartyRole>())
            assignments[role] = state.Debuff(role) switch
            {
                CrystallizeDebuff.RedAero => IsWestOfPair(role) ? CrystallizeTimeAssignment.AeroWest : CrystallizeTimeAssignment.AeroEast,
                CrystallizeDebuff.RedIce => IsWestOfPair(role) ? CrystallizeTimeAssignment.IceWest : CrystallizeTimeAssignment.IceEast,
                CrystallizeDebuff.BlueEruption => CrystallizeTimeAssignment.Eruption,
                CrystallizeDebuff.BlueIce => CrystallizeTimeAssignment.Ice,
                CrystallizeDebuff.BlueDarkness => CrystallizeTimeAssignment.Darkness,
                _ => CrystallizeTimeAssignment.Water,
            };
    }

    private bool IsWestOfPair(PartyRole role) => Priority.First(r => state.Debuff(r) == state.Debuff(role)) == role;

    // The routes the bots follow, in order: when they set off, and when they must be there by.
    private (float At, IReadOnlyDictionary<CrystallizeTimeAssignment, CrystallizeTimeDestination> Route, float? ArriveBy)[] Routes() =>
    [
        (15.5f, state.SlowNorthwest ? PRE_HG_1_NW : PRE_HG_1_NE, 22.7f),
        (23.3f, state.SlowNorthwest ? POST_HG_1_NW : POST_HG_1_NE, 25.9f),
        (26f, PUDDLE_DODGE, null),
        (26.7f, state.SlowNorthwest ? POST_KB_NW : POST_KB_NE, 28.2f),
        (28.5f, state.SlowNorthwest ? POST_HG_2_NW : POST_HG_2_NE, 28.8f),
        (29.8f, state.East ? POST_UD_E : POST_UD_W, 31.5f),
        (31.5f, state.East ? POST_EARLY_SOAK_E : POST_EARLY_SOAK_W, 32f),
        (33.6f, state.East ? POST_HG_3_E : POST_HG_3_W, 34.1f),
        (34.6f, state.East ? POST_EXA_2_E : POST_EXA_2_W, 36.1f),
        (36.5f, state.Corner switch
        {
            CrystallizeCorner.NW => POST_EXA_3_NW,
            CrystallizeCorner.NE => POST_EXA_3_NE,
            CrystallizeCorner.SE => POST_EXA_3_SE,
            _ => POST_EXA_3_SW,
        }, 38.1f),
        (38.9f, state.Corner switch
        {
            CrystallizeCorner.NW => POST_EXA_4_NW,
            CrystallizeCorner.NE => POST_EXA_4_NE,
            CrystallizeCorner.SE => POST_EXA_4_SE,
            _ => POST_EXA_4_SW,
        }, 40.5f),
    ];

    // Shown before the fight: the strat decides every blue's puddle, so the party is told the rule.
    public static IReadOnlyList<string> AssignmentPolicy =>
    [
        "P4 Crystallize Time (JP): fixed assignment, no markers. Red pairs split by priority "
        + string.Join(" > ", Priority.Select(RoleLabel)) + ", the earlier one west.",
        "JP labels vs the party panel: ST = OT, D1 = M1, D2 = M2, D3 = R1, D4 = R2.",
        "Each blue cleanses in the head puddle of the red player the strat routes it to; the four pairs are announced as the debuffs go out. Step in yourself.",
    ];

    // Who takes whose head's puddle, in the order the routes send them, read off those same routes.
    private void AnnouncePuddles()
    {
        foreach (var (blue, destination) in Routes().SelectMany(r => r.Route).Where(d => d.Value.Puddle is not null).DistinctBy(d => d.Key))
        {
            var source = destination.Puddle!.Value;
            world.Announce($"Crystallize Time (JP fixed): {Describe(blue)} {RoleLabel(RoleOf(blue))} takes the head puddle of {Describe(source)} {RoleLabel(RoleOf(source))}");
        }
    }

    private static string Describe(CrystallizeTimeAssignment assignment) => assignment switch
    {
        CrystallizeTimeAssignment.AeroWest => "Red Aero West",
        CrystallizeTimeAssignment.AeroEast => "Red Aero East",
        CrystallizeTimeAssignment.IceWest => "Red Ice West",
        CrystallizeTimeAssignment.IceEast => "Red Ice East",
        CrystallizeTimeAssignment.Eruption => "Blue Fire",
        CrystallizeTimeAssignment.Ice => "Blue Ice",
        CrystallizeTimeAssignment.Darkness => "Blue Dark",
        _ => "Blue Water",
    };

    // The JP party labels the room and the strat's priority use.
    private static string RoleLabel(PartyRole role) => role switch
    {
        PartyRole.MainTank => "MT",
        PartyRole.OffTank => "ST",
        PartyRole.RegenHealer => "H1",
        PartyRole.ShieldHealer => "H2",
        PartyRole.MeleeDpsA => "D1",
        PartyRole.MeleeDpsB => "D2",
        PartyRole.PhysRangedDps => "D3",
        _ => "D4",
    };

    private PartyRole RoleOf(CrystallizeTimeAssignment assignment) => assignments.First(a => a.Value == assignment).Key;

    private IEnumerable<SimCharacter> Bots() => world.Party.ActiveMembers().Where(world.Party.IsBotDriven).ToList();

    private void FollowRoute(IReadOnlyDictionary<CrystallizeTimeAssignment, CrystallizeTimeDestination> route, float? arriveBy = null)
    {
        foreach (var (assignment, destination) in route)
        {
            var role = RoleOf(assignment);
            puddleTargets.Remove(role);
            if (world.Party.Get(role) is not { } bot || !bot.IsAlive() || !world.Party.IsBotDriven(bot)) continue;
            if (destination.Puddle is { } source)
            {
                CancelPendingMove(role);
                puddleTargets[role] = source;
            }
            else
            {
                var leaveNoSoonerThan = knockedByAero.Contains(role) ? AeroKnockbackEndsAt : 0f;
                MoveLeavingAsLateAsPossible(bot, role, destination.Position, arriveBy, leaveNoSoonerThan);
            }
        }
    }

    private void MoveEveryBot(Func<PartyRole, Vector3> spot, float arriveBy)
    {
        puddleTargets.Clear();
        foreach (var bot in Bots())
        {
            var role = ((ISimPartyMember)bot).Role;
            MoveLeavingAsLateAsPossible(bot, role, spot(role), arriveBy);
        }
    }

    private void MoveLeavingAsLateAsPossible(SimCharacter bot, PartyRole role, Vector3 destination, float? arriveBy, float leaveNoSoonerThan = 0f)
    {
        var walk = Vector2.Distance(new Vector2(bot.Position.X, bot.Position.Z), new Vector2(destination.X, destination.Z)) / RunSpeed;
        var leaveAt = MathF.Max(leaveNoSoonerThan, arriveBy is { } deadline ? deadline - ArrivalMargin - walk : 0f);
        var order = CancelPendingMove(role);
        if (leaveAt <= elapsed)
        {
            bot.MoveTo(destination, RunSpeed);
            return;
        }
        world.Events.Add(leaveAt - elapsed, () =>
        {
            if (moveOrders[role] == order && bot.IsAlive()) bot.MoveTo(destination, RunSpeed);
        });
    }

    private void MoveNow(SimCharacter bot, PartyRole role, Vector3 destination)
    {
        CancelPendingMove(role);
        bot.MoveTo(destination, RunSpeed);
    }

    private int CancelPendingMove(PartyRole role) => moveOrders[role] = moveOrders.GetValueOrDefault(role) + 1;

    private void RememberWhoAeroKnocksBack()
    {
        var aeros = state.Holders(CrystallizeDebuff.RedAero).Select(world.Party.Get).OfType<SimCharacter>().ToList();
        foreach (var member in world.Party.ActiveMembers())
            if (member is ISimPartyMember slot && aeros.Any(a => a != member && Vector3.Distance(a.Position, member.Position) <= 15f))
                knockedByAero.Add(slot.Role);
    }

    private void ReactToClawCaught(SimCharacter bot, PartyRole role)
    {
        var holds = bot.HasStatus(StatusId.Wyrmclaw);
        if (holds) { holdingClaw.Add(role); return; }
        if (!holdingClaw.Remove(role) || state.Debuff(role) != CrystallizeDebuff.RedAero) return;
        var escape = state.East ? POST_EARLY_SOAK_E : POST_EARLY_SOAK_W;
        MoveNow(bot, role, escape[assignments[role]].Position);
    }

    private void ReactToFangCleansed(SimCharacter bot, PartyRole role)
    {
        var holds = bot.HasStatus(StatusId.Wyrmfang);
        if (holds) { holdingFang.Add(role); return; }
        if (!holdingFang.Remove(role) || elapsed >= StopCleansingAt) return;
        puddleTargets.Remove(role);
        if (AfterCleanse.TryGetValue(assignments[role], out var next)) MoveNow(bot, role, next.Position);
    }

    private IReadOnlyDictionary<CrystallizeTimeAssignment, CrystallizeTimeDestination> AfterCleanse => state.Corner switch
    {
        CrystallizeCorner.NW => POST_SOAK_TARGET_NW,
        CrystallizeCorner.NE => POST_SOAK_TARGET_NE,
        CrystallizeCorner.SE => POST_SOAK_TARGET_SE,
        _ => POST_SOAK_TARGET_SW,
    };

    private void ChasePuddles()
    {
        foreach (var (role, source) in puddleTargets)
            if (world.Party.Get(role) is { } bot && bot.IsAlive()
                && state.DragonPuddles.TryGetValue(RoleOf(source), out var puddle))
                bot.MoveTo(puddle, RunSpeed);
    }

    private Vector3 RewindSpot(PartyRole role)
    {
        var x = role switch
        {
            PartyRole.MainTank => -3.2f,
            PartyRole.OffTank => 3.2f,
            _ => 0f,
        };
        var z = role switch
        {
            PartyRole.MainTank => 10f,
            PartyRole.OffTank => 9.8f,
            _ => 9f + (int)role * 0.02f,
        };
        return new Vector3(x, 0, -z) * (state.North ? 1 : -1);
    }

    private static Vector3 AkhMornSpot(PartyRole role) => role == PartyRole.OffTank ? new Vector3(9.3f, 0, 0) : Vector3.Zero;

    private Vector3 SpiritTakerSpot(PartyRole role)
    {
        var point = role switch
        {
            PartyRole.MainTank => state.North ? new Vector3(-10, 0, -16.5f) : new Vector3(0, 0, -18),
            PartyRole.OffTank => state.North ? new Vector3(0, 0, 18) : new Vector3(10, 0, 16.5f),
            PartyRole.RegenHealer => new Vector3(-14, 0, 0),
            PartyRole.ShieldHealer => new Vector3(14, 0, 0),
            PartyRole.MeleeDpsA => new Vector3(-9.9f, 0, 9.9f),
            PartyRole.MeleeDpsB => new Vector3(9.9f, 0, 9.9f),
            PartyRole.PhysRangedDps => new Vector3(-9.9f, 0, -9.9f),
            _ => new Vector3(9.9f, 0, -9.9f),
        };
        return state.North ? point : -point;
    }

    private void SpreadForSpiritTaker()
    {
        puddleTargets.Clear();
        foreach (var bot in Bots())
        {
            var role = ((ISimPartyMember)bot).Role;
            ((ISimPartyMember)bot).UseAction(JobActions.Sprint);
            CancelPendingMove(role);
            bot.MoveTo(SpiritTakerSpot(role), AiManager.SprintSpeed);
        }
    }

    private void UseKnockbackImmunity()
    {
        foreach (var bot in Bots()) bot.AddStatus(KnockbackImmunity.ArmsLength, 6f);
    }
}
