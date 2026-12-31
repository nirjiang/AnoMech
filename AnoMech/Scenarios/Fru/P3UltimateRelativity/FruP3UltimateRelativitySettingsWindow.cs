using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Fru.P3UltimateRelativity;

public sealed class FruP3UltimateRelativitySettingsWindow
{
    public FruP3UltimateRelativityStateOverrides Overrides { get; } = new();

    public void Draw()
    {
        if (ImGui.Button("全部隨機")) Overrides.DpsIce = null;
        if (SettingsGrid.Begin("##frup3relativity"))
        {
            SettingsGrid.FightOnlyNote();
            var v = Overrides.DpsIce;
            SettingsGrid.Row("Dark Blizzard");
            if (ImGui.RadioButton("隨機##urice", v == null)) Overrides.DpsIce = null;
            ImGui.SameLine();
            if (ImGui.RadioButton("長秒 DPS##urice", v == true)) Overrides.DpsIce = true;
            ImGui.SameLine();
            if (ImGui.RadioButton("短秒坦補##urice", v == false)) Overrides.DpsIce = false;
            SettingsGrid.End();
        }
    }
}
