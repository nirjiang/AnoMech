using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Uwu.UwuConstants;

namespace AnoMech.Scenarios.Uwu.UltimateSuppression;

public class UltimateSuppressionAi(bool jp = false) : IScenarioAi<UltimateSuppressionState>
{
    public string Group => jp ? "JP · PF" : "NA";
    public string Name => jp ? "新みんとっと" : "NAUR";

    private static readonly Placement West = new(new(-18.5f, 0, 0), Geometry.LookAtCenterRotation[DirectionEnum.W]);
    private UltimateSuppressionState state = null!;

    public void Run(UltimateSuppressionState state, SimWorld world)
    {
        this.state = state;

        var ai = new AiManager(world);

        if (jp)
        {
            RunTankLimitBreak(world, ai);
            return;
        }

        ai.Move(5f, SuppressionStart, jitter: 0);
        ai.Move(15f, Eruptions1);
        ai.Move(18.3f, Eruptions2);
        ai.Move(18.8f, Eruptions3);
        ai.Move(21f, Eruptions4);
        ai.Move(23.25f, FeatherRain1);
        ai.Move(23.6f, MainTankFollowsGaol);
        ai.Move(25.25f, FeatherRain2);
        ai.Move(27.05f, () => AiMove.Single(((ISimPartyMember)state.PlayerLightPillar!).Role, new(6, -5)));
        ai.Move(29.3f, () => AiMove.Single(((ISimPartyMember)state.PlayerLightPillar!).Role, new(6.25f, 0)));
        ai.Move(31f, () => AiMove.All(new(6.7f, 0)));
        ai.Move(33f, () => AiMove.Single(PartyRole.MainTank, new(-5, -7.5f)));
        ai.Move(33.25f, Landslide1);
        ai.Move(35.75f, Landslide2);
        ai.Move(42f, () => AiMove.All(new(7, 5)));
    }

    private void RunTankLimitBreak(SimWorld world, AiManager ai)
    {
        ai.Move(5f, () => AiMove.Create(new(3, 3), new(-3, -3), Vector2.Zero, Vector2.Zero,
            Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero).NaturalOrder(), jitter: 0f);
        if (world.Mode != SessionMode.Peer) ScheduleLimitBreaks(world);
        ai.Move(22.65f, () => AiMove.All(new(0, -6.7f)), jitter: 0f);
        ai.Move(24.55f, () => AiMove.All(new(-9f, -8f)), jitter: 0f);
        ai.Move(26.2f, () => AiMove.All(new(-12f, 0)), jitter: 0f);
        ai.Move(28.5f, () => AiMove.All(new(-11.5f, 3f)), jitter: 0f);
        var west = new Vector2(-6.7f, 0);
        ai.Move(29.5f, () => AiMove.Create(west, new(-6.7f, 3), west, west, west, west, west, west).NaturalOrder(), jitter: 0f);
        ai.Move(30.25f, () => AiMove.Single(PartyRole.OffTank, west), jitter: 0f);
        ai.Move(30.3f, () => AiMove.Single(((ISimPartyMember)state.PlayerGaol!).Role, new(-6.7f, 0)), jitter: 0f);
        ai.Move(33f, () => AiMove.All(new(-12, 0)), jitter: 0f);
        ai.Move(35.2f, () => AiMove.All(new(-6.7f, 0)), jitter: 0f);
        ai.Move(35.25f, () => AiMove.Single(PartyRole.OffTank, new(-7, -7)), jitter: 0f);
        if (world.Mode != SessionMode.Peer)
            world.Events.Add(37.71f, () =>
            {
                if (state.MesohighTether?.B != world.Party.Get(PartyRole.OffTank)) world.Fail("ST must take Mesohigh");
            });
        ai.Move(42f, () => AiMove.All(Vector2.Zero));
    }

    private static void ScheduleLimitBreaks(SimWorld world)
    {
        world.Events.Add(14.5f, () => UwuJpAi.ShieldParty(world.Party));
        world.Events.Add(14.6f, () => UwuJpAi.LimitBreak(world));
        var first = 0f;
        world.Events.Add(17.05f, () =>
        {
            first = LimitBreakAt(world);
            if (!InFormation(world.Party) || first < 14.3f)
                world.Fail("First eruption needs MT LB3, tanks SE/NW and the party at 1");
        });
        world.Events.Add(20.45f, () =>
        {
            if (!InFormation(world.Party) || !UwuJpAi.ShieldedSince(world, 12.08f))
                world.Fail("Hold formation with ST party mitigation for Mistral Song");
        });
        world.Events.Add(20.6f, () => UwuJpAi.LimitBreak(world));
        world.Events.Add(23.15f, () =>
        {
            var interval = LimitBreakAt(world) - first;
            if (interval is < 4.9f or > 6.6f)
                world.Fail("Refresh MT LB3 with about two seconds left");
        });
    }

    private static float LimitBreakAt(SimWorld world)
    {
        var party = world.Party;
        var status = UwuJpAi.LimitBreakStatus(party);
        if (party.LimitBreak.FilledBars != 0 || party.ActiveMembers().Any(m => !m.HasStatus(status))
            || party.Get(PartyRole.MainTank)?.FindStatus(status) is not { } protection) return -1;
        return world.Events.Elapsed + protection.RemainingTime - 8f;
    }

    private static bool InFormation(SimParty party) => party.FilledSlots().All(slot =>
    {
        var spot = new Vector2(slot.member.Position.X, slot.member.Position.Z);
        return slot.role switch
        {
            PartyRole.MainTank => Vector2.Distance(spot, new(3, 3)) <= 2.5f,
            PartyRole.OffTank => Vector2.Distance(spot, new(-3, -3)) <= 2.5f,
            _ => spot.Length() <= 2f,
        };
    });

    private IAiMove SuppressionStart()
    {
        var fraction = 90 / (UltimateSuppressionState.SuppressionSpots - 1);
        var spots = state.SuppressionSpotOrder
            .Select(x => RotateSuppresionSpot(fraction * x))
            .ToArray();

        return AiMove.Create(
            new(-5.2f, 8.1f), // MT, Chirada
            new(-5.8f, 7.6f), // OT, Suparna
            spots[0], // H1
            spots[1], // H2
            spots[2], // M1
            spots[3], // M2
            spots[4], // R1
            spots[5] // R2
            ).NaturalOrder();
    }

    private IAiMove Eruptions1()
    {
        return AiMove.Create(
            null, null, // Tanks
            new(0, 0), // H1
            new(0, 0), // H2
            new(0, 0), // M1
            new(0, 0), // M2
            new(0, 0), // R1
            new(0, 0) // R2
            ).NaturalOrder();
    }

    private IAiMove Eruptions2()
    {
        return AiMove.Create(
            null, null, // Tanks
            new(2, 2), // Light Pillar
            new(2, 2), // Mistral Song
            new(2, 2), // Mistral Song
            new(2, 2), // Eruption
            new(2, 2), // Eruption
            new(2, 2) // Gaol
            )
            .Assignments([
                PartyRole.MainTank,
                PartyRole.OffTank,
                ((ISimPartyMember)state.PlayerLightPillar!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[0]!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[1]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[0]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[1]!).Role,
                ((ISimPartyMember)state.PlayerGaol!).Role,
            ]);
    }

    private IAiMove Eruptions3()
    {
        return AiMove.Create(
            null, null, // Tanks
            new(-8, 10), // Light Pillar
            new(-8, 10), // Mistral Song
            new(-8, 10), // Mistral Song
            new(8, 8), // Eruption
            new(8, 8), // Eruption
            new(8, 8) // Gaol
            )
            .Assignments([
                PartyRole.MainTank,
                PartyRole.OffTank,
                ((ISimPartyMember)state.PlayerLightPillar!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[0]!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[1]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[0]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[1]!).Role,
                ((ISimPartyMember)state.PlayerGaol!).Role,
            ]);
    }

    private IAiMove Eruptions4()
    {
        return AiMove.Create(
            null, null, // Tanks
            null, null, null,
            new(12, -2), new(12, -2), // Eruption
            null
            )
            .Assignments([
                PartyRole.MainTank,
                PartyRole.OffTank,
                ((ISimPartyMember)state.PlayerLightPillar!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[0]!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[1]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[0]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[1]!).Role,
                ((ISimPartyMember)state.PlayerGaol!).Role,
            ]);
    }

    private IAiMove FeatherRain1()
    {
        var gaol = state.PlayerGaol!;
        var gaolPos = new Vector2(gaol.Position.X, gaol.Position.Z);

        return AiMove.Create(
            null,  // MT
            gaolPos, // OT
            new(-12, -2), // Light Pillar
            gaolPos, // Mistral Song
            gaolPos, // Mistral Song
            new(6, -5), // Eruption
            new(6, -5), // Eruption
            null // Gaol
            )
            .Assignments([
                PartyRole.MainTank,
                PartyRole.OffTank,
                ((ISimPartyMember)state.PlayerLightPillar!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[0]!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[1]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[0]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[1]!).Role,
                ((ISimPartyMember)gaol).Role,
            ]);
    }

    private IAiMove MainTankFollowsGaol()
    {
        var gaol = state.PlayerGaol!;
        return AiMove.Single(PartyRole.MainTank, new(gaol.Position.X, gaol.Position.Z));
    }

    private IAiMove FeatherRain2()
    {
        return AiMove.Create(
            new(6, 4),  // MT
            new(6, 4), // OT
            new(-4, -7), // Light Pillar
            new(6, 4), // Mistral Song
            new(6, 4), // Mistral Song
            new(6, 4), // Eruption
            new(6, 4), // Eruption
            null // Gaol
            )
            .Assignments([
                PartyRole.MainTank,
                PartyRole.OffTank,
                ((ISimPartyMember)state.PlayerLightPillar!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[0]!).Role,
                ((ISimPartyMember)state.PlayerMistralSongs[1]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[0]!).Role,
                ((ISimPartyMember)state.PlayerEruptions[1]!).Role,
                ((ISimPartyMember)state.PlayerGaol!).Role,
            ]);
    }

    private IAiMove Landslide1()
    {
        return AiMove.Create(
            null, // MT
            new(7, 5),// OT
            new(7, 5), // H1
            new(7, 5), // H2
            new(7, 5), // M1
            new(7, 5), // M2
            new(7, 5), // R1
            new(7, 5) // R2
            ).NaturalOrder();
    }

    private IAiMove Landslide2()
    {
        return AiMove.Create(
            null, // MT
            new(6.7f, 0), // OT
            new(6.7f, 0), // H1
            new(6.7f, 0), // H2
            new(6.7f, 0), // M1
            new(6.7f, 0), // M2
            new(6.7f, 0), // R1
            new(6.7f, 0) // R2
            ).NaturalOrder();
    }

    private static Vector2 RotateSuppresionSpot(float rotationDegrees)
    {
        var rot = float.DegreesToRadians(rotationDegrees);
        var placement = West.RotateAroundOrigin(rot);

        return placement.Position2;
    }
}
