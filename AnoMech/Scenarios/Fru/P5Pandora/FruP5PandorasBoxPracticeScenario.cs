using System.Collections.Generic;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;
using ImGui = AnoMech.NativeUi.SettingsUi;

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
        ImGui.TextWrapped($"潘朵拉已在場上，{FruP5PandoraScenario.BoxCheckpointAt:0} 秒後施放 Pandora's Box。讀條結束時，坦克的 LB3 必須保護到全隊。練習到 Pandora's Box 為止，不算通過 P5。");
        Resources.DrawSettings(offersBoxRefill: true);
    }

    public void Run(SimWorld world, int? selectedAi) => fight.RunBoxCheckpoint(world, selectedAi, Resources);
    public void Tick(float delta, float elapsed) => fight.Tick(delta, elapsed);
    public void OnActionResolved(ActionResolved resolved) => fight.OnActionResolved(resolved);
    public void OnVictory() => fight.OnVictory();
    public void OnRunEnded() => fight.OnRunEnded();
}
