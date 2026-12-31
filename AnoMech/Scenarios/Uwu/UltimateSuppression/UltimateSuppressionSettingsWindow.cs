using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Uwu.UltimateSuppression;

public class UltimateSuppressionSettingsWindow
{
    public UltimateSuppressionStateOverrides Overrides { get; } = new();

    public void Draw()
    {
        if (ImGui.Button("全部隨機"))
        {
            ResetAll();
        }

        if (SettingsGrid.Begin("##ultimatesuppression"))
        {
            DrawAssignment();
            SettingsGrid.End();
        }
    }

    private void DrawAssignment()
    {
        var v = Overrides.Assignment;
        SettingsGrid.Row("分配（坦克除外）");
        if (ImGui.RadioButton("隨機##assignment", v == UltimateSuppressionAssignment.Auto)) Overrides.Assignment = UltimateSuppressionAssignment.Auto;
        ImGui.SameLine();
        if (ImGui.RadioButton("Light Pillar##assignment", v == UltimateSuppressionAssignment.LightPillar)) Overrides.Assignment = UltimateSuppressionAssignment.LightPillar;
        ImGui.SameLine();
        if (ImGui.RadioButton("Mistral Song##assignment", v == UltimateSuppressionAssignment.MistralSong)) Overrides.Assignment = UltimateSuppressionAssignment.MistralSong;
        ImGui.SameLine();
        if (ImGui.RadioButton("Eruption##assignment", v == UltimateSuppressionAssignment.Eruption)) Overrides.Assignment = UltimateSuppressionAssignment.Eruption;
        ImGui.SameLine();
        if (ImGui.RadioButton("Gaol##assignment", v == UltimateSuppressionAssignment.Gaol)) Overrides.Assignment = UltimateSuppressionAssignment.Gaol;
    }

    private void ResetAll()
    {
        Overrides.Assignment = UltimateSuppressionAssignment.Auto;
    }
}
