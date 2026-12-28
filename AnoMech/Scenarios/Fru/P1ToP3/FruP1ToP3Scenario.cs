using System.Collections.Generic;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P1ToP2;
using AnoMech.Scenarios.Fru.P3Oracle;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Scenarios.Fru.P1ToP3;

// P1 to P3 as one fight on one ledger: the P1 to P2 fight itself up to the Ice Veil's fall, then the
// Oracle stage itself on the HP, MP, shields and cooldowns the party has left. Nothing but that fall
// moves it on: a wipe restarts it in P1, and an enrage or any reported failure ends it there.
public sealed class FruP1ToP3Scenario : IDutyScenario
{
    public string Name => "Fatebreaker to Oracle of Darkness (JP; experimental)";
    public IPhase Phase => FruZone.P1;
    public IReadOnlyList<IScenarioAi> AiStrats => oracle.AiStrats;

    private readonly FruP1ToP2Scenario earlier = new();
    private readonly FruP3OracleScenario oracle = new();
    private SimWorld world = null!;
    private int? selectedAi;
    private bool oracleStage;
    private bool failed;
    private IScenario Stage => oracleStage ? oracle : earlier;

    public bool VictoryReached => oracleStage && oracle.VictoryReached;

    public void DrawSettings()
        => ImGui.TextWrapped("Experimental P1 to P3 as one fight: each stage follows the last on the same HP, MP and cooldowns, and it ends at "
                             + "Memory's End. Timelines, positions, HP and damage are uncalibrated prototype values.");

    public void Run(SimWorld worldParam, int? selectedAiParam)
    {
        world = worldParam;
        OnRunEnded();
        selectedAi = selectedAiParam;
        oracleStage = failed = false;
        world.Failed += OnFailed;
        earlier.Run(world, selectedAi is null ? null : 0);
    }

    public void Tick(float delta, float elapsed)
    {
        if (oracleStage)
        {
            oracle.Tick(delta, elapsed);
            return;
        }
        earlier.Tick(delta, elapsed);
        if (failed || DutyRestartPolicy.ShouldRestart(world.Mode, world.Party) || earlier.HandOver() is not { } ledger) return;
        oracleStage = true;
        DiagnosticLog.Info("[Fru] P2: the Ice Veil fell; the Oracle stage (P3) starts.");
        ledger.ContinueWith(FruP3OracleScenario.Tuning);
        FruP1ToP2Scenario.SetTheStage(world, FruZone.P3);
        oracle.RunOn(ledger, world, selectedAi);
    }

    // For a fight that goes on past the Oracle stage, as FruP3OracleScenario.HandOver.
    internal DutyCombat? HandOver() => oracleStage ? oracle.HandOver() : null;

    private void OnFailed(string reason, bool freeze) => failed = true;

    public void OnActionResolved(ActionResolved resolved) => Stage.OnActionResolved(resolved);
    public void OnStatusAdded(StatusAdded added) => Stage.OnStatusAdded(added);
    public void OnStatusLost(StatusLost lost) => Stage.OnStatusLost(lost);
    public void OnTetherEnded(TetherEnded ended) => Stage.OnTetherEnded(ended);

    public void OnVictory()
    {
        oracle.OnVictory();
        OnRunEnded();
    }

    public void OnRunEnded()
    {
        if (world is null) return;
        world.Failed -= OnFailed;
        earlier.OnRunEnded();
        oracle.OnRunEnded();
    }
}
