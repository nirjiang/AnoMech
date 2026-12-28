using System.Collections.Generic;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Scenarios.Fru.P5Pandora;

public sealed class FruP5PandorasBoxPracticeScenario : IDutyScenario
{
    private readonly FruP5PandoraScenario fight = new();
    internal FruPracticeResources Resources { get; } = new();

    public string Name => "Pandora's Box checkpoint (JP practice)";
    public IPhase Phase => fight.Phase;
    public IReadOnlyList<IScenarioAi> AiStrats => fight.AiStrats;
    public object SettingsOverrides => Resources;
    public bool VictoryReached => fight.VictoryReached;
    public bool IsCheckpointPractice => true;

    public void DrawSettings()
    {
        ImGui.TextWrapped($"Starts with Pandora on the field and Pandora's Box {FruP5PandoraScenario.BoxCheckpointAt:0}s later. "
                          + "A tank's limit break 3 must cover the party as the bar ends. It ends on the Box and does not count as a P5 clear.");
        Resources.DrawSettings(offersBoxRefill: true);
    }

    public void Run(SimWorld world, int? selectedAi) => fight.RunBoxCheckpoint(world, selectedAi, Resources);
    public void Tick(float delta, float elapsed) => fight.Tick(delta, elapsed);
    public void OnActionResolved(ActionResolved resolved) => fight.OnActionResolved(resolved);
    public void OnVictory() => fight.OnVictory();
    public void OnRunEnded() => fight.OnRunEnded();
}
