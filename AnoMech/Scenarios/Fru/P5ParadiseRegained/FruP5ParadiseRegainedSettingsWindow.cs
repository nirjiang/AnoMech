using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Fru.P5ParadiseRegained;

public sealed class FruP5ParadiseRegainedSettingsWindow
{
    public FruP5ParadiseRegainedStateOverrides Overrides { get; } = new();

    public void Draw()
    {
        if (ImGui.Button("全部隨機")) ResetAll();
        if (SettingsGrid.Begin("##frup5paradise"))
        {
            SettingsGrid.FightOnlyNote();
            DrawWings();
            DrawSecondTower();
            SettingsGrid.End();
        }
    }

    private void ResetAll()
    {
        Overrides.Rotation = null;
        Overrides.EastSecond = null;
        Overrides.DarkFirst = null;
    }

    private void DrawWings()
    {
        var v = Overrides.DarkFirst;
        SettingsGrid.Row("第一片翅膀");
        if (ImGui.RadioButton("隨機##prwing", v == null)) Overrides.DarkFirst = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("闇##prwing", v == true)) Overrides.DarkFirst = true;
        ImGui.SameLine();
        if (ImGui.RadioButton("光##prwing", v == false)) Overrides.DarkFirst = false;
    }

    private void DrawSecondTower()
    {
        var v = Overrides.EastSecond;
        SettingsGrid.Row("第二座塔");
        if (ImGui.RadioButton("隨機##prtower", v == null)) Overrides.EastSecond = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("東##prtower", v == true)) Overrides.EastSecond = true;
        ImGui.SameLine();
        if (ImGui.RadioButton("西##prtower", v == false)) Overrides.EastSecond = false;
    }
}
