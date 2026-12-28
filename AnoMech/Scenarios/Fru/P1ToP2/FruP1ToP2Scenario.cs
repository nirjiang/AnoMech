using System.Collections.Generic;
using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P1Fatebreaker;
using AnoMech.Scenarios.Fru.P2Usurper;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Scenarios.Fru.P1ToP2;

// P1 and P2 as one fight on one ledger: the Fatebreaker stage itself up to its boss's defeat, then
// the Usurper stage itself on the HP, MP, shields and cooldowns the party has left. Nothing but that
// defeat moves it on: a wipe restarts it in P1, and an enrage or any reported failure ends it there.
public sealed class FruP1ToP2Scenario : IDutyScenario
{
    // The replays put the Usurper's spawn 0.21-0.64s after the Fatebreaker's HP reaches 0.
    private const float UsurperArrivesAfter = 0.5f;

    public string Name => "Fatebreaker to Usurper of Frost (JP; experimental)";
    public IPhase Phase => FruZone.P1;
    public IReadOnlyList<IScenarioAi> AiStrats => fatebreaker.AiStrats;

    private readonly FruP1FatebreakerScenario fatebreaker = new();
    private readonly FruP2UsurperScenario usurper = new();
    private SimWorld world = null!;
    private int? selectedAi;
    // The ledger between the stages, which neither holds then.
    private DutyCombat? carried;
    private bool usurperStage;
    private bool failed;
    private IScenario Stage => usurperStage ? usurper : fatebreaker;

    public bool VictoryReached => usurperStage && usurper.VictoryReached;

    public void DrawSettings()
        => ImGui.TextWrapped("Experimental P1 and P2 as one fight: the Usurper stage follows the Fatebreaker's defeat on the same HP, MP and cooldowns, "
                             + "and ends with its crystal intermission. Timelines, positions, HP and damage are uncalibrated prototype values.");

    public void Run(SimWorld worldParam, int? selectedAiParam)
    {
        world = worldParam;
        OnRunEnded();
        selectedAi = selectedAiParam;
        usurperStage = failed = false;
        world.Failed += OnFailed;
        fatebreaker.Run(world, selectedAi);
    }

    public void Tick(float delta, float elapsed)
    {
        if (usurperStage)
        {
            usurper.Tick(delta, elapsed);
            return;
        }
        fatebreaker.Tick(delta, elapsed);
        carried?.Tick(delta);
        if (carried is not null || failed || DutyRestartPolicy.ShouldRestart(world.Mode, world.Party) || fatebreaker.HandOver() is not { } ledger) return;
        carried = ledger;
        DiagnosticLog.Info("[Fru] P1: the Fatebreaker fell; the ledger goes on to P2.");
        ledger.ContinueWith(FruP2UsurperScenario.Tuning);
        world.Events.Add(UsurperArrivesAfter, StartTheUsurperStage);
    }

    private void StartTheUsurperStage()
    {
        if (failed || DutyRestartPolicy.ShouldRestart(world.Mode, world.Party) || carried is not { } ledger) return;
        carried = null;
        usurperStage = true;
        DiagnosticLog.Info("[Fru] P2: the Usurper stage starts.");
        SetTheStage(world, FruZone.P2);
        usurper.RunOn(ledger, world, selectedAi is null ? null : 0);
    }

    // For a fight that goes on past the Usurper stage, as FruP2UsurperScenario.HandOver.
    internal DutyCombat? HandOver() => usurperStage ? usurper.HandOver() : null;

    // What a run started in that phase is given at its start. UNVERIFIED: retail's own packets for the change.
    internal static void SetTheStage(SimWorld world, Phase phase)
    {
        world.Map.SetPhaseWeather(phase.Weather, freshLoad: false);
        var arena = FruZone.Instance.DutyInitData.MapEffectSnapshot.ToArray();
        foreach (var (slot, resting) in phase.ArenaMapEffectOverrides) arena[slot] = resting;
        if (arena.Length > 0) world.Map.SetEffectSnapshot(arena, zoneIn: false);
        world.ChangeScenarioBgm(phase.Bgm);
    }

    private void OnFailed(string reason, bool freeze) => failed = true;

    public void OnActionResolved(ActionResolved resolved) => Stage.OnActionResolved(resolved);
    public void OnStatusAdded(StatusAdded added) => Stage.OnStatusAdded(added);
    public void OnStatusLost(StatusLost lost) => Stage.OnStatusLost(lost);
    public void OnTetherEnded(TetherEnded ended) => Stage.OnTetherEnded(ended);

    public void OnVictory()
    {
        usurper.OnVictory();
        OnRunEnded();
    }

    public void OnRunEnded()
    {
        if (world is null) return;
        world.Failed -= OnFailed;
        fatebreaker.OnRunEnded();
        usurper.OnRunEnded();
        if (carried is not { } between) return;
        carried = null;
        between.Dispose();
        if (ReferenceEquals(world.Combat, between)) world.Combat = null;
    }
}
