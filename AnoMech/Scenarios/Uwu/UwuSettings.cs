using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game.Party;
using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Uwu;

internal static class UwuSettings
{
    // A mechanic a seat asks to carry; on Random the fight's own roll decides.
    public static void CarryRow(string label, string id, PerRoleSetting<bool> setting, PartyRole seat)
    {
        SettingsGrid.PlayerRow(label);
        var wanted = setting.Effective(seat) == true;
        if (ImGui.RadioButton($"隨機##{id}", !wanted)) setting.Set(seat, null);
        ImGui.SameLine();
        if (ImGui.RadioButton($"{(PerRole.SeatsActive ? "這位玩家" : "自己")}##{id}", wanted)) setting.Set(seat, true);
    }

    // Puts every seat that asked among the rolled targets, each in the place of one that didn't.
    public static void SeatInto(this PerRoleSetting<bool> setting, List<PartyRole> targets, PartyRole localRole, Rng rng, Func<PartyRole, bool>? allowed = null)
    {
        var asked = setting.Resolve(localRole).Where(s => s.Value && allowed?.Invoke(s.Role) != false).Select(s => s.Role).ToList();
        foreach (var role in asked.Where(r => !targets.Contains(r)))
        {
            var replaceable = Enumerable.Range(0, targets.Count).Where(i => !asked.Contains(targets[i])).ToList();
            if (replaceable.Count == 0) return;
            targets[replaceable[rng.Next(replaceable.Count)]] = role;
        }
    }
}
