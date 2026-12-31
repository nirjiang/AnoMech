using System;
using AnoMech.Core.Game.Party;
using AnoMech.Localization;
using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Top.P2PartySynergy;

public sealed class TopP2PartySynergySettingsWindow
{
    public TopP2PartySynergyStateOverrides Overrides { get; } = new();

    // Which seat the per-player rows are showing. UI state only; never broadcast.
    private PartyRole editingSeat = PartyRole.MainTank;

    public void Draw()
    {
        var solo = !PerRole.SeatsActive;
        if (ImGui.Button("全部隨機"))
        {
            ResetAll();
            if (solo) ResetMine();
        }
        if (SettingsGrid.Begin("##partysynergy"))
        {
#if DEBUG
            DrawNewNorthA();
            DrawNewNorthB();
#endif
            DrawGlitch();
            DrawAttackM();
            DrawAttackF();
            if (solo) DrawPlayerRows();
            SettingsGrid.End();
        }
    }

    public void DrawPerPlayer()
    {
        if (ImGui.Button("全部隨機")) ResetPerPlayer();
        if (SettingsGrid.Begin("##partysynergyplayers"))
        {
            editingSeat = SettingsGrid.SeatRow("##partysynergyseat", editingSeat);
            DrawPlayerRows();
            SettingsGrid.ForcedRecapRow("已指定符號", Overrides.Symbol);
            SettingsGrid.ForcedRecapRow("已指定分傷", Overrides.Stack);
            SettingsGrid.End();
        }
        SettingsGrid.ConflictRows(Overrides.Validate());
    }

    private void DrawPlayerRows()
    {
        DrawSymbol();
        DrawStack();
    }

    private void ResetAll()
    {
#if DEBUG
        Overrides.NewNorthA = null;
        Overrides.NewNorthB = null;
#endif
        Overrides.Glitch    = null;
        Overrides.AttackM   = null;
        Overrides.AttackF   = null;
    }

    private void ResetPerPlayer()
    {
        Overrides.Symbol.Clear();
        Overrides.Stack.Clear();
    }

    // Solo's own picks only: a host's seat assignments are kept apart.
    private void ResetMine()
    {
        Overrides.Symbol.Mine = null;
        Overrides.Stack.Mine = null;
    }

    private void DrawSymbol()
    {
        var s = Overrides.Symbol.Effective(editingSeat);
        SettingsGrid.PlayerRow("符號");
        if (ImGui.RadioButton("隨機##symbol", s == null)) Overrides.Symbol.Set(editingSeat, null);
        foreach (var symbol in Enum.GetValues<PlaystationSymbol>())
        {
            ImGui.SameLine();
            if (ImGui.RadioButton($"{ZhTw.Text(symbol.ToString())}##symbol", s == symbol)) Overrides.Symbol.Set(editingSeat, symbol);
        }
    }

    private void DrawStack()
    {
        var s = Overrides.Stack.Effective(editingSeat);
        SettingsGrid.PlayerRow("分傷點名");
        if (ImGui.RadioButton("隨機##stack", s == null))  Overrides.Stack.Set(editingSeat, null);
        ImGui.SameLine();
        if (ImGui.RadioButton("有##stack",  s == true))  Overrides.Stack.Set(editingSeat, true);
        ImGui.SameLine();
        if (ImGui.RadioButton("無##stack",   s == false)) Overrides.Stack.Set(editingSeat, false);
    }

#if DEBUG
    private void DrawNewNorthA()
    {
        SettingsGrid.Row("新北方（A）");
        if (ImGui.RadioButton("隨機##northA", Overrides.NewNorthA == null)) Overrides.NewNorthA = null;
        foreach (var d in Direction.All)
        {
            ImGui.SameLine();
            if (ImGui.RadioButton($"{ZhTw.Text(d.Name())}##northA", Overrides.NewNorthA == d)) Overrides.NewNorthA = d;
        }
    }

    private void DrawNewNorthB()
    {
        SettingsGrid.Row("新北方（B）");
        if (ImGui.RadioButton("隨機##northB", Overrides.NewNorthB == null)) Overrides.NewNorthB = null;
        foreach (var d in Direction.All)
        {
            ImGui.SameLine();
            if (ImGui.RadioButton($"{ZhTw.Text(d.Name())}##northB", Overrides.NewNorthB == d)) Overrides.NewNorthB = d;
        }
    }
#endif

    private void DrawGlitch()
    {
        var v = Overrides.Glitch;
        SettingsGrid.Row("Glitch");
        if (ImGui.RadioButton("隨機##glitch", v == null))           Overrides.Glitch = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("中距離##glitch",  v == GlitchType.Mid)) Overrides.Glitch = GlitchType.Mid;
        ImGui.SameLine();
        if (ImGui.RadioButton("遠距離##glitch",  v == GlitchType.Far)) Overrides.Glitch = GlitchType.Far;
    }

    private void DrawAttackM()
    {
        var v = Overrides.AttackM;
        SettingsGrid.Row("Omega-M 型態");
        if (ImGui.RadioButton("隨機##atkM",   v == null))               Overrides.AttackM = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("劍##atkM",  v == OmegaAttack.Sword))  Overrides.AttackM = OmegaAttack.Sword;
        ImGui.SameLine();
        if (ImGui.RadioButton("盾##atkM", v == OmegaAttack.Shield)) Overrides.AttackM = OmegaAttack.Shield;
    }

    private void DrawAttackF()
    {
        var v = Overrides.AttackF;
        SettingsGrid.Row("Omega-F 型態");
        if (ImGui.RadioButton("隨機##atkF",  v == null))              Overrides.AttackF = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("杖##atkF", v == OmegaAttack.Staff)) Overrides.AttackF = OmegaAttack.Staff;
        ImGui.SameLine();
        if (ImGui.RadioButton("腿刀##atkF",  v == OmegaAttack.Legs))  Overrides.AttackF = OmegaAttack.Legs;
    }
}
