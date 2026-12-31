using System.Linq;
using AnoMech.Core.Game.Party;
using AnoMech.Localization;
using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Uwu.PrimalRoulette;

public sealed class PrimalRouletteSettingsWindow
{
    public PrimalRouletteStateOverrides Overrides { get; } = new();

    // Which seat the per-player rows are showing. UI state only; never broadcast.
    private PartyRole editingSeat = PartyRole.MainTank;

    // Solo, the player's own rows sit in this panel; a host assigns seats from the Multiplayer window.
    public void Draw()
    {
        var solo = !PerRole.SeatsActive;
        if (ImGui.Button("全部隨機"))
        {
            Overrides.Order = null;
            if (solo) Overrides.Viscous.Mine = null;
        }

        if (!SettingsGrid.Begin("##primalroulette")) return;
        DrawOrder();
        if (solo) DrawPlayerRows();
        SettingsGrid.End();
    }

    public void DrawPerPlayer()
    {
        if (ImGui.Button("全部隨機"))
        {
            Overrides.Viscous.Clear();
        }
        if (SettingsGrid.Begin("##primalrouletteplayers"))
        {
            editingSeat = SettingsGrid.SeatRow("##primalrouletteseat", editingSeat);
            DrawPlayerRows();
            SettingsGrid.ForcedRecapRow("已指定 Viscous", Overrides.Viscous);
            SettingsGrid.End();
        }
        SettingsGrid.ConflictRows(Overrides.Validate());
    }

    private void DrawPlayerRows()
    {
        UwuSettings.CarryRow("Viscous Aetheroplasm", "viscous", Overrides.Viscous, editingSeat);
    }

    private void DrawOrder()
    {
        SettingsGrid.Row("輪盤順序");
        if (ImGui.RadioButton("隨機##rouletteorder", Overrides.Order == null)) Overrides.Order = null;
        for (var i = 0; i < PrimalRouletteState.Orders.Length; i++)
        {
            ImGui.SameLine();
            var label = string.Join(" > ", PrimalRouletteState.Orders[i].Select(p => ZhTw.Text(p.ToString())));
            if (ImGui.RadioButton($"{label}##rouletteorder{i}", Overrides.Order == i)) Overrides.Order = i;
        }
    }
}
