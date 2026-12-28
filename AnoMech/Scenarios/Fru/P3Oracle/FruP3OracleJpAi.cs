using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P5CombatPreview;
using static AnoMech.Scenarios.Fru.P3Oracle.FruP3OracleScenario;

namespace AnoMech.Scenarios.Fru.P3Oracle;

// The stage's own mechanics; Ultimate Relativity and Apocalypse bring their own JP strats, and this
// one's choice is the Apocalypse strat's. Black Halo: both tanks north of the Oracle, the rest south.
public sealed class FruP3OracleJpAi(bool safeSpotReference = false) : IScenarioAi
{
    public string Name => safeSpotReference
        ? "JP · Atobe modified / first safe spot + prototype actions (experimental)"
        : "JP · Atobe modified / first Apocalypse + prototype actions (experimental)";
    public string Group => "JP";

    private const float HaloDistance = 3f;
    private const float HaloSpacing = 1.2f;
    private const float HaloMoveBefore = 6f;

    public void Run(SimWorld world)
    {
        FruP5CombatPreviewAi.CloseOnBossAfterMechanics(world, OracleArrivesAt);
        new AiManager(world).Move(BlackHaloAt - HaloMoveBefore, () => ByRole(BlackHaloSpot), jitter: 0f, arrivalTime: BlackHaloAt);
    }

    // The Oracle stands in the centre through Ultimate Relativity.
    private static Vector3 BlackHaloSpot(PartyRole role) => role switch
    {
        PartyRole.MainTank => new Vector3(-HaloSpacing / 2f, 0, -HaloDistance),
        PartyRole.OffTank => new Vector3(HaloSpacing / 2f, 0, -HaloDistance),
        _ => new Vector3(((int)role - 4.5f) * HaloSpacing, 0, HaloDistance),
    };

    private static IAiMove ByRole(Func<PartyRole, Vector3> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => (Vector2?)new Vector2(at(role).X, at(role).Z)).ToArray()).NaturalOrder();
}
