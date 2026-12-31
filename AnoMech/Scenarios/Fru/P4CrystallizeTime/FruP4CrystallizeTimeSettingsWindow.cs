using System;
using AnoMech.Localization;
using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Fru.P4CrystallizeTime;

public sealed class FruP4CrystallizeTimeSettingsWindow
{
    private static readonly (string Label, CrystallizeDebuff[]? Debuffs)[] PlayerChoices =
    [
        ("隨機", null),
        ("紅＋Ice", [CrystallizeDebuff.RedIce]),
        ("紅＋Aero", [CrystallizeDebuff.RedAero]),
        ("藍＋Darkness", [CrystallizeDebuff.BlueDarkness]),
        ("藍＋Ice／Water／Eruption", [CrystallizeDebuff.BlueIce, CrystallizeDebuff.BlueWater, CrystallizeDebuff.BlueEruption]),
    ];

    private int selected;

    public FruP4CrystallizeTimeStateOverrides Overrides { get; } = new();

    public void Draw()
    {
        if (ImGui.Button("全部隨機")) Reset();
        if (SettingsGrid.Begin("##frup4crystallize"))
        {
            SettingsGrid.FightOnlyNote();
            SettingsGrid.Row("你的負面狀態");
            SettingsGrid.ItemWidth(300);
            var labels = Array.ConvertAll(PlayerChoices, c => c.Label);
            if (ImGui.Combo("##ctplayer", ref selected, labels, labels.Length)) Select(selected);

            var slow = Overrides.SlowNorthwest;
            SettingsGrid.Row("減速的沙漏");
            if (ImGui.RadioButton("隨機##ctslow", slow == null)) Overrides.SlowNorthwest = null;
            ImGui.SameLine();
            if (ImGui.RadioButton("西北＋東南##ctslow", slow == true)) Overrides.SlowNorthwest = true;
            ImGui.SameLine();
            if (ImGui.RadioButton("東北＋西南##ctslow", slow == false)) Overrides.SlowNorthwest = false;

            var corner = Overrides.Corner;
            SettingsGrid.Row("最後的安全角");
            if (ImGui.RadioButton("隨機##ctcorner", corner == null)) Overrides.Corner = null;
            foreach (var choice in Enum.GetValues<CrystallizeCorner>())
            {
                ImGui.SameLine();
                if (ImGui.RadioButton($"{ZhTw.Text(choice.ToString())}##ctcorner", corner == choice)) Overrides.Corner = choice;
            }
            SettingsGrid.End();
        }
    }

    private void Select(int index)
    {
        selected = index;
        Overrides.PlayerDebuffs = PlayerChoices[index].Debuffs;
    }

    private void Reset()
    {
        Select(0);
        Overrides.SlowNorthwest = null;
        Overrides.Corner = null;
    }
}
