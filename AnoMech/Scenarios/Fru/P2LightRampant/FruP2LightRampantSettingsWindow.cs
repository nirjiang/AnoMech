using AnoMech.Core.Game.Party;
using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Fru.P2LightRampant;

public sealed class FruP2LightRampantSettingsWindow
{
    public FruP2LightRampantStateOverrides Overrides { get; } = new();

    // Which seat the per-player rows are showing. UI state only; never broadcast.
    private PartyRole editingSeat = PartyRole.MainTank;

    // Solo, the player's own pick sits in this panel; a host assigns seats from the Multiplayer
    // window.
    public void Draw()
    {
        var solo = !PerRole.SeatsActive;
        if (ImGui.Button("全部隨機")) ResetAll();
        if (SettingsGrid.Begin("##frup2lightrampant"))
        {
            if (solo) DrawDuty();
            DrawOrbs();
            DrawBanish();
            SettingsGrid.End();
        }
    }

    public void DrawPerPlayer()
    {
        if (ImGui.Button("全部隨機")) Overrides.Duty.Clear();
        if (SettingsGrid.Begin("##frup2lightrampantplayers"))
        {
            editingSeat = SettingsGrid.SeatRow("##lrseat", editingSeat);
            DrawDuty();
            SettingsGrid.ForcedRecapRow("已指定任務", Overrides.Duty);
            SettingsGrid.End();
        }
        SettingsGrid.ConflictRows(Overrides.Validate());
    }

    // Solo's own pick only: a host's seat assignments are kept apart.
    private void ResetAll()
    {
        Overrides.NorthOrbsFirst = null;
        Overrides.Pairs = null;
        Overrides.Duty.Mine = null;
    }

    private void DrawDuty()
    {
        var v = Overrides.Duty.Effective(editingSeat);
        SettingsGrid.PlayerRow("任務");
        if (ImGui.RadioButton("隨機##lrduty", v == null)) Overrides.Duty.Set(editingSeat, null);
        ImGui.SameLine();
        if (ImGui.RadioButton("連線##lrduty", v == LightRampantDuty.Tether)) Overrides.Duty.Set(editingSeat, LightRampantDuty.Tether);
        ImGui.SameLine();
        if (ImGui.RadioButton("誘導##lrduty", v == LightRampantDuty.Bait)) Overrides.Duty.Set(editingSeat, LightRampantDuty.Bait);
    }

    private void DrawOrbs()
    {
        var v = Overrides.NorthOrbsFirst;
        SettingsGrid.Row("第一波光球");
        if (ImGui.RadioButton("隨機##lrorbs", v == null)) Overrides.NorthOrbsFirst = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("北##lrorbs", v == true)) Overrides.NorthOrbsFirst = true;
        ImGui.SameLine();
        if (ImGui.RadioButton("南##lrorbs", v == false)) Overrides.NorthOrbsFirst = false;
    }

    private void DrawBanish()
    {
        var v = Overrides.Pairs;
        SettingsGrid.Row("Banish III");
        if (ImGui.RadioButton("隨機##lrbanish", v == null)) Overrides.Pairs = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("兩人分傷##lrbanish", v == true)) Overrides.Pairs = true;
        ImGui.SameLine();
        if (ImGui.RadioButton("分散##lrbanish", v == false)) Overrides.Pairs = false;
    }
}
