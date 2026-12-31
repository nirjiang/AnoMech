using System;
using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Fru.P2DiamondDust;

public sealed class FruP2DiamondDustSettingsWindow
{
    public FruP2DiamondDustStateOverrides Overrides { get; } = new();

    private static readonly string[] OctantLabels = ["隨機", "北", "東北", "東", "東南", "南", "西南", "西", "西北"];
    private static readonly string[] IcicleLabels = ["隨機", "北／南", "東北／西南", "東／西", "東南／西北"];

    public void Draw()
    {
        if (ImGui.Button("全部隨機")) ResetAll();
        if (SettingsGrid.Begin("##frup2diamonddust"))
        {
            SettingsGrid.FightOnlyNote();
            DrawKick();
            DrawTwin();
            DrawMarked();
            OctantRow("第一波冰柱", "##ddicicle", IcicleLabels, Overrides.FirstIcicle, v => Overrides.FirstIcicle = v);
            OctantRow("鏡子", "##ddmirror", OctantLabels, Overrides.MirrorOctant, v => Overrides.MirrorOctant = v);
            OctantRow("視線", "##ddgaze", OctantLabels, Overrides.GazeOctant, v => Overrides.GazeOctant = v);
            SettingsGrid.End();
        }
    }

    private void ResetAll()
    {
        Overrides.Axe = null;
        Overrides.Stillness = null;
        Overrides.FirstIcicle = null;
        Overrides.SupportsMarked = null;
        Overrides.MirrorOctant = null;
        Overrides.GazeOctant = null;
    }

    private void DrawMarked()
    {
        var v = Overrides.SupportsMarked;
        SettingsGrid.Row("Frigid Stone");
        if (ImGui.RadioButton("隨機##ddmarked", v == null)) Overrides.SupportsMarked = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("坦補##ddmarked", v == true)) Overrides.SupportsMarked = true;
        ImGui.SameLine();
        if (ImGui.RadioButton("DPS##ddmarked", v == false)) Overrides.SupportsMarked = false;
    }

    private static void OctantRow(string label, string id, string[] labels, int? value, Action<int?> set)
    {
        SettingsGrid.Row(label);
        var selected = (value ?? -1) + 1;
        SettingsGrid.ItemWidth(140);
        if (ImGui.Combo(id, ref selected, labels, labels.Length))
            set(selected == 0 ? null : selected - 1);
    }

    private void DrawKick()
    {
        var v = Overrides.Axe;
        SettingsGrid.Row("開場踢擊");
        if (ImGui.RadioButton("隨機##ddkick", v == null)) Overrides.Axe = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("Axe（遠離）##ddkick", v == true)) Overrides.Axe = true;
        ImGui.SameLine();
        if (ImGui.RadioButton("Scythe（靠近）##ddkick", v == false)) Overrides.Axe = false;
    }

    private void DrawTwin()
    {
        var v = Overrides.Stillness;
        SettingsGrid.Row("Twin");
        if (ImGui.RadioButton("隨機##ddtwin", v == null)) Overrides.Stillness = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("Stillness##ddtwin", v == true)) Overrides.Stillness = true;
        ImGui.SameLine();
        if (ImGui.RadioButton("Silence##ddtwin", v == false)) Overrides.Stillness = false;
    }
}
