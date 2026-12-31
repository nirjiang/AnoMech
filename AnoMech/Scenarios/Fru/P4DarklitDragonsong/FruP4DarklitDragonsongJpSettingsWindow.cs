using AnoMech.Core.Game.Party;
using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Fru.P4DarklitDragonsong;

public sealed class FruP4DarklitDragonsongJpSettingsWindow
{
    public FruP4DarklitDragonsongJpStateOverrides Overrides { get; } = new();

    // The full duty has one strat here, so it picks the Somber Dance tank as a setting.
    public void Draw(bool somberDanceTank = false)
    {
        if (ImGui.Button("全部隨機"))
        {
            Overrides.EastWing = null;
            Overrides.UsurperNorth = null;
            Overrides.SomberDanceTank = null;
        }
        if (SettingsGrid.Begin("##frup4darklit"))
        {
            SettingsGrid.FightOnlyNote();
            var north = Overrides.UsurperNorth;
            SettingsGrid.Row("希瓦開場位置");
            if (ImGui.RadioButton("隨機##dlopening", north == null)) Overrides.UsurperNorth = null;
            ImGui.SameLine();
            if (ImGui.RadioButton("北##dlopening", north == true)) Overrides.UsurperNorth = true;
            ImGui.SameLine();
            if (ImGui.RadioButton("南（Fragment 對面）##dlopening", north == false)) Overrides.UsurperNorth = false;
            var v = Overrides.EastWing;
            SettingsGrid.Row("Hallowed Wings");
            if (ImGui.RadioButton("隨機##dlwing", v == null)) Overrides.EastWing = null;
            ImGui.SameLine();
            if (ImGui.RadioButton("東##dlwing", v == true)) Overrides.EastWing = true;
            ImGui.SameLine();
            if (ImGui.RadioButton("西##dlwing", v == false)) Overrides.EastWing = false;
            if (somberDanceTank)
            {
                var tank = Overrides.SomberDanceTank;
                SettingsGrid.Row("Somber Dance 誘導");
                if (ImGui.RadioButton("依打法##dlsomber", tank == null)) Overrides.SomberDanceTank = null;
                ImGui.SameLine();
                if (ImGui.RadioButton("MT##dlsomber", tank == PartyRole.MainTank)) Overrides.SomberDanceTank = PartyRole.MainTank;
                ImGui.SameLine();
                if (ImGui.RadioButton("OT##dlsomber", tank == PartyRole.OffTank)) Overrides.SomberDanceTank = PartyRole.OffTank;
            }
            SettingsGrid.End();
        }
    }
}
