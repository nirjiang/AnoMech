using System.Collections.Generic;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Scenarios.Fru.P2Usurper;

public sealed class FruP2CrystalPracticeScenario : IDutyScenario
{
    private readonly FruP2UsurperScenario fight = new();
    internal FruPracticeResources Resources { get; } = new();

    public string Name => "Ice Veil checkpoint (JP practice)";
    public IPhase Phase => fight.Phase;
    public IReadOnlyList<IScenarioAi> AiStrats => fight.AiStrats;
    public object SettingsOverrides => Resources;
    public bool VictoryReached => fight.VictoryReached;
    public bool IsCheckpointPractice => true;

    public void DrawSettings()
    {
        ImGui.TextWrapped("Starts at the ice crystals. Destroy the four Crystals of Light, then the Ice Veil before Endless Ice Age.");
        Resources.DrawSettings();
    }

    public void Run(SimWorld world, int? selectedAi) => fight.RunCrystalPractice(world, selectedAi, Resources);
    public void Tick(float delta, float elapsed) => fight.Tick(delta, elapsed);
    public void OnActionResolved(ActionResolved resolved) => fight.OnActionResolved(resolved);
    public void OnVictory() => fight.OnVictory();
    public void OnRunEnded() => fight.OnRunEnded();
}
