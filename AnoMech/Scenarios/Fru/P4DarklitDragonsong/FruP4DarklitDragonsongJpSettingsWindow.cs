using AnoMech.Core.Game.Party;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Scenarios.Fru.P4DarklitDragonsong;

public sealed class FruP4DarklitDragonsongJpSettingsWindow
{
    public FruP4DarklitDragonsongJpStateOverrides Overrides { get; } = new();

    // The full duty has one strat here, so it picks the Somber Dance tank as a setting.
    public void Draw(bool somberDanceTank = false)
    {
        if (ImGui.Button("Auto"))
        {
            Overrides.EastWing = null;
            Overrides.UsurperNorth = null;
            Overrides.SomberDanceTank = null;
        }
        if (SettingsGrid.Begin("##frup4darklit"))
        {
            SettingsGrid.FightOnlyNote();
            var north = Overrides.UsurperNorth;
            SettingsGrid.Row("Shiva opening:");
            if (ImGui.RadioButton("Random##dlopening", north == null)) Overrides.UsurperNorth = null;
            ImGui.SameLine();
            if (ImGui.RadioButton("North##dlopening", north == true)) Overrides.UsurperNorth = true;
            ImGui.SameLine();
            if (ImGui.RadioButton("South (opposite Fragment)##dlopening", north == false)) Overrides.UsurperNorth = false;
            var v = Overrides.EastWing;
            SettingsGrid.Row("Hallowed Wings:");
            if (ImGui.RadioButton("Auto##dlwing", v == null)) Overrides.EastWing = null;
            ImGui.SameLine();
            if (ImGui.RadioButton("East##dlwing", v == true)) Overrides.EastWing = true;
            ImGui.SameLine();
            if (ImGui.RadioButton("West##dlwing", v == false)) Overrides.EastWing = false;
            if (somberDanceTank)
            {
                var tank = Overrides.SomberDanceTank;
                SettingsGrid.Row("Somber Dance bait:");
                if (ImGui.RadioButton("Strat##dlsomber", tank == null)) Overrides.SomberDanceTank = null;
                ImGui.SameLine();
                if (ImGui.RadioButton("MT##dlsomber", tank == PartyRole.MainTank)) Overrides.SomberDanceTank = PartyRole.MainTank;
                ImGui.SameLine();
                if (ImGui.RadioButton("OT##dlsomber", tank == PartyRole.OffTank)) Overrides.SomberDanceTank = PartyRole.OffTank;
            }
            SettingsGrid.End();
        }
    }
}
