using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Uwu.UltimatePredation;

public class UltimatePredationSettingsWindow
{
    public UltimatePredationStateOverrides Overrides { get; } = new();

    public void Draw()
    {
        if (ImGui.Button("全部隨機"))
        {
            ResetAll();
        }

        if (SettingsGrid.Begin("##ultimatepredation"))
        {
            SettingsGrid.FightOnlyNote();
            DrawCenterDodge();
            SettingsGrid.End();
        }
    }

    private void DrawCenterDodge()
    {
        var v = Overrides.CenterDodge;
        SettingsGrid.Row("王的位置");
        if (ImGui.RadioButton("隨機##centerdodge", v == null)) Overrides.CenterDodge = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("中央躲避##centerdodge", v == true)) Overrides.CenterDodge = true;
    }

    private void ResetAll()
    {
        Overrides.CenterDodge = null;
    }
}
