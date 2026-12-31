using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Uwu.UltimateAnnihilation;

public class UltimateAnnihilationSettingsWindow
{
    public UltimateAnnihilationStateOverrides Overrides { get; } = new();

    public void Draw()
    {
        if (ImGui.Button("全部隨機"))
        {
            ResetAll();
        }

        if (SettingsGrid.Begin("##ultimateannihilation"))
        {
            DrawIfritCorner();
            DrawSearingWind();
            DrawFlamingCrush();
            SettingsGrid.End();
        }
    }

    private void DrawIfritCorner()
    {
        var v = Overrides.IfritCorner;
        SettingsGrid.Row("Ifrit 位置");
        if (ImGui.RadioButton("隨機##ifritcorner", v == IfritCorner.Random)) Overrides.IfritCorner = IfritCorner.Random;
        ImGui.SameLine();
        if (ImGui.RadioButton("東南##ifritcorner", v == IfritCorner.SouthEast)) Overrides.IfritCorner = IfritCorner.SouthEast;
        ImGui.SameLine();
        if (ImGui.RadioButton("西南##ifritcorner", v == IfritCorner.SouthWest)) Overrides.IfritCorner = IfritCorner.SouthWest;
    }

    private void DrawSearingWind()
    {
        var v = Overrides.SearingWindOnPlayer;
        SettingsGrid.Row("Searing Wind（限補師）");
        if (ImGui.RadioButton("隨機##searingwind", !v)) Overrides.SearingWindOnPlayer = false;
        ImGui.SameLine();
        if (ImGui.RadioButton("自己##searingwind", v)) Overrides.SearingWindOnPlayer = true;
    }

    private void DrawFlamingCrush()
    {
        var v = Overrides.FlamingCrushOnPlayer;
        SettingsGrid.Row("Flaming Crush（限 DPS）");
        if (ImGui.RadioButton("隨機##flamingcrush", !v)) Overrides.FlamingCrushOnPlayer = false;
        ImGui.SameLine();
        if (ImGui.RadioButton("自己##flamingcrush", v)) Overrides.FlamingCrushOnPlayer = true;
    }

    private void ResetAll()
    {
        Overrides.IfritCorner = IfritCorner.Random;
        Overrides.SearingWindOnPlayer = false;
        Overrides.FlamingCrushOnPlayer = false;
    }
}
