using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Fru.P5FulgentBlade;

public sealed class FruP5FulgentBladeSettingsWindow
{
    private static readonly string[] Pockets = ["南", "北", "東", "西"];

    public FruP5FulgentBladeStateOverrides Overrides { get; } = new();

    public void Draw()
    {
        if (ImGui.Button("全部隨機")) ResetAll();
        if (SettingsGrid.Begin("##frup5fulgentblade"))
        {
            SettingsGrid.FightOnlyNote();
            DrawPocket();
            DrawMirrored();
            SettingsGrid.End();
        }
    }

    private void ResetAll()
    {
        Overrides.PositionIndex = null;
        Overrides.RotationIndex = null;
        Overrides.Mirrored = null;
    }

    private void DrawPocket()
    {
        SettingsGrid.Row("起始安全區");
        if (ImGui.RadioButton("隨機##fbpocket", Overrides.PositionIndex == null)) Overrides.PositionIndex = null;
        for (var i = 0; i < Pockets.Length; i++)
        {
            ImGui.SameLine();
            if (ImGui.RadioButton($"{Pockets[i]}##fbpocket", Overrides.PositionIndex == i)) Overrides.PositionIndex = i;
        }
    }

    private void DrawMirrored()
    {
        var v = Overrides.Mirrored;
        SettingsGrid.Row("左右鏡像");
        if (ImGui.RadioButton("隨機##fbmirror", v == null)) Overrides.Mirrored = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("否##fbmirror", v == false)) Overrides.Mirrored = false;
        ImGui.SameLine();
        if (ImGui.RadioButton("是##fbmirror", v == true)) Overrides.Mirrored = true;
    }
}
