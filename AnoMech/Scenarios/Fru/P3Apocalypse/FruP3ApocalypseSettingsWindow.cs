using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Fru.P3Apocalypse;

public sealed class FruP3ApocalypseSettingsWindow
{
    private static readonly string[] Spokes = ["北／南", "東北／西南", "東／西", "東南／西北"];

    public FruP3ApocalypseStateOverrides Overrides { get; } = new();

    public void Draw()
    {
        if (ImGui.Button("全部隨機")) ResetAll();
        if (SettingsGrid.Begin("##frup3apocalypse"))
        {
            SettingsGrid.FightOnlyNote();
            DrawStart();
            DrawRotation();
            DrawSpiritTaker();
            SettingsGrid.End();
        }
    }

    private void ResetAll()
    {
        Overrides.Rotation = null;
        Overrides.Clockwise = null;
        Overrides.SpiritTakerTarget = null;
    }

    private void DrawStart()
    {
        SettingsGrid.Row("第一波光");
        if (ImGui.RadioButton("隨機##apocstart", Overrides.Rotation == null)) Overrides.Rotation = null;
        for (var i = 0; i < Spokes.Length; i++)
        {
            ImGui.SameLine();
            if (ImGui.RadioButton($"{Spokes[i]}##apocstart", Overrides.Rotation == i)) Overrides.Rotation = i;
        }
    }

    private void DrawRotation()
    {
        var v = Overrides.Clockwise;
        SettingsGrid.Row("旋轉方向");
        if (ImGui.RadioButton("隨機##apocrot", v == null)) Overrides.Clockwise = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("順時針##apocrot", v == true)) Overrides.Clockwise = true;
        ImGui.SameLine();
        if (ImGui.RadioButton("逆時針##apocrot", v == false)) Overrides.Clockwise = false;
    }

    private void DrawSpiritTaker()
    {
        SettingsGrid.Row("Spirit Taker");
        if (ImGui.RadioButton("隨機##apocspirit", Overrides.SpiritTakerTarget == null)) Overrides.SpiritTakerTarget = null;
        foreach (var role in PerRole.All)
        {
            ImGui.SameLine();
            if (ImGui.RadioButton($"{SettingsGrid.RoleLabel(role)}##apocspirit", Overrides.SpiritTakerTarget == role))
                Overrides.SpiritTakerTarget = role;
        }
    }
}
