using AnoMech.Core.Game.Party;
using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Uwu.P1Garuda;

// The rolls worth forcing by hand: where the sisters sing from and who the first song picks.
// Plume spots and target lists are pinned only by a lesson's toolbox example.
public class UwuP1GarudaSettingsWindow
{
    public UwuP1GarudaStateOverrides Overrides { get; } = new();

    private static readonly (string Label, float Bearing)[] Cardinals = [("北", 0f), ("東", 90f), ("南", 180f), ("西", 270f)];

    public void Draw()
    {
        if (ImGui.Button("全部隨機")) Overrides.Clear();
        if (SettingsGrid.Begin("##uwup1garuda"))
        {
            DrawBearing("Suparna 施放方位", "suparna", Overrides.SuparnaSongBearing, Overrides.ChiradaSongBearing, b => Overrides.SuparnaSongBearing = b);
            DrawBearing("Chirada 施放方位", "chirada", Overrides.ChiradaSongBearing, Overrides.SuparnaSongBearing, b => Overrides.ChiradaSongBearing = b);
            DrawSongTarget();
            SettingsGrid.End();
        }
        if (Overrides.SatinPlumesFirst != null || Overrides.SatinPlumesSecond != null || Overrides.SistersSongTargets != null || Overrides.FrictionTargets != null || Overrides.MesohighTargets != null)
            ImGui.TextDisabled("教學範例也會固定羽毛和目標，直到教學結束。");
    }

    private static void DrawBearing(string label, string id, float? current, float? otherSister, System.Action<float?> set)
    {
        SettingsGrid.Row(label);
        if (ImGui.RadioButton($"隨機##{id}", current == null)) set(null);
        foreach (var (name, bearing) in Cardinals)
        {
            ImGui.SameLine();
            ImGui.BeginDisabled(otherSister == bearing);
            if (ImGui.RadioButton($"{name}##{id}", current == bearing)) set(bearing);
            ImGui.EndDisabled();
        }
    }

    private void DrawSongTarget()
    {
        var v = Overrides.MistralSongTarget;
        SettingsGrid.Row("第一次 Mistral Song");
        if (ImGui.RadioButton("隨機##song", v == null)) Overrides.MistralSongTarget = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("H1##song", v == PartyRole.RegenHealer)) Overrides.MistralSongTarget = PartyRole.RegenHealer;
        ImGui.SameLine();
        if (ImGui.RadioButton("H2##song", v == PartyRole.ShieldHealer)) Overrides.MistralSongTarget = PartyRole.ShieldHealer;
    }
}
