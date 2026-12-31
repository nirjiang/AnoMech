using AnoMech.Core.Game.Party;
using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Uwu.P2Ifrit;

public sealed class UwuP2IfritSettingsWindow
{
    public UwuP2IfritStateOverrides Overrides { get; } = new();

    // Which seat the per-player rows are showing. UI state only; never broadcast.
    private PartyRole editingSeat = PartyRole.MainTank;

    // Solo, the player's own rows sit in this panel; a host assigns seats from the Multiplayer window.
    public void Draw()
    {
        if (PerRole.SeatsActive) return;
        if (ImGui.Button("全部隨機")) Overrides.SearingWind.Mine = null;
        if (!SettingsGrid.Begin("##uwup2ifrit")) return;
        DrawPlayerRows();
        SettingsGrid.End();
    }

    public void DrawPerPlayer()
    {
        if (ImGui.Button("全部隨機"))
        {
            Overrides.SearingWind.Clear();
        }
        if (SettingsGrid.Begin("##uwup2ifritplayers"))
        {
            editingSeat = SettingsGrid.SeatRow("##uwup2ifritseat", editingSeat);
            DrawPlayerRows();
            SettingsGrid.ForcedRecapRow("已指定 Searing Wind", Overrides.SearingWind);
            SettingsGrid.End();
        }
        SettingsGrid.ConflictRows(Overrides.Validate());
    }

    private void DrawPlayerRows()
    {
        SettingsGrid.PlayerRow("Searing Wind（限補師）");
        var choice = Overrides.SearingWind.Effective(editingSeat);
        if (ImGui.RadioButton("隨機##searingwind", choice is null)) Overrides.SearingWind.Set(editingSeat, null);
        ImGui.SameLine();
        if (ImGui.RadioButton("第 1 和第 3 次 Howl##searingwind", choice == SearingWindChoice.FirstAndThirdHowl)) Overrides.SearingWind.Set(editingSeat, SearingWindChoice.FirstAndThirdHowl);
        ImGui.SameLine();
        if (ImGui.RadioButton("第 2 次 Howl##searingwind", choice == SearingWindChoice.SecondHowl)) Overrides.SearingWind.Set(editingSeat, SearingWindChoice.SecondHowl);
    }
}
