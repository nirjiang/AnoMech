using AnoMech.Core.Game.Party;
using AnoMech.Localization;
using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Top.P5Sigma;

public sealed class TopP5SigmaSettingsWindow
{
    public TopP5SigmaStateOverrides Overrides { get; } = new();

    // Which seat the per-player rows are showing. UI state only; never broadcast.
    private PartyRole editingSeat = PartyRole.MainTank;

    // Solo, the player's own picks sit in this panel; a host assigns seats from the Multiplayer
    // window.
    public void Draw()
    {
        var solo = !PerRole.SeatsActive;
        if (ImGui.Button("全部隨機"))
        {
            ResetFight();
            if (solo) ResetMine();
        }
        if (SettingsGrid.Begin("##p5sigma"))
        {
#if DEBUG
            DrawNewNorthA();
#endif
            DrawCloseFar();
            DrawTowerNorthFlip();
#if DEBUG
            DrawNewNorthB();
#endif
            DrawSpinnerRotation();
            DrawOmegaFForm();
            if (solo)
            {
                DrawHelloWorld();
                DrawDynamis();
            }
            SettingsGrid.End();
        }
    }

    public void DrawPerPlayer()
    {
        if (ImGui.Button("全部隨機")) ResetPerPlayer();
        if (SettingsGrid.Begin("##p5sigmaplayers"))
        {
            editingSeat = SettingsGrid.SeatRow("##sigmaseat", editingSeat);
            DrawHelloWorld();
            DrawDynamis();
            SettingsGrid.ForcedRecapRow("已指定 Hello World", Overrides.HelloWorld);
            SettingsGrid.ForcedRecapRow("已指定 Dynamis", Overrides.Dynamis);
            SettingsGrid.End();
        }
        SettingsGrid.ConflictRows(Overrides.Validate());
    }

    private void ResetFight()
    {
#if DEBUG
        Overrides.NewNorthA = null;
        Overrides.NewNorthB = null;
#endif
        Overrides.CloseFarTether = null;
        Overrides.TowerNorthFlip = null;
        Overrides.SpinnerRotation = null;
        Overrides.OmegaFForm = null;
    }

    private void ResetPerPlayer()
    {
        Overrides.HelloWorld.Clear();
        Overrides.Dynamis.Clear();
    }

    // Solo's own picks only: a host's seat assignments are kept apart.
    private void ResetMine()
    {
        Overrides.HelloWorld.Mine = null;
        Overrides.Dynamis.Mine = null;
    }

#if DEBUG
    private void DrawNewNorthA()
    {
        SettingsGrid.Row("新北方（A，前半）");
        if (ImGui.RadioButton("隨機##northA", Overrides.NewNorthA == null)) Overrides.NewNorthA = null;
        foreach (var d in Direction.All)
        {
            ImGui.SameLine();
            if (ImGui.RadioButton($"{ZhTw.Text(d.Name())}##northA", Overrides.NewNorthA == d)) Overrides.NewNorthA = d;
        }
    }
#endif

    private void DrawCloseFar()
    {
        var v = Overrides.CloseFarTether;
        SettingsGrid.Row("連線距離");
        if (ImGui.RadioButton("隨機##cf",  v == null))            Overrides.CloseFarTether = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("中距離##cf", v == GlitchType.Mid))  Overrides.CloseFarTether = GlitchType.Mid;
        ImGui.SameLine();
        if (ImGui.RadioButton("遠距離##cf",   v == GlitchType.Far))    Overrides.CloseFarTether = GlitchType.Far;
    }

    private void DrawTowerNorthFlip()
    {
        var v = Overrides.TowerNorthFlip;
        SettingsGrid.Row("塔的北方反轉");
        if (ImGui.RadioButton("隨機##flip", v == null))  Overrides.TowerNorthFlip = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("是##flip",  v == true))  Overrides.TowerNorthFlip = true;
        ImGui.SameLine();
        if (ImGui.RadioButton("否##flip",   v == false)) Overrides.TowerNorthFlip = false;
    }

#if DEBUG
    private void DrawNewNorthB()
    {
        SettingsGrid.Row("新北方（B，後半）");
        if (ImGui.RadioButton("隨機##northB", Overrides.NewNorthB == null)) Overrides.NewNorthB = null;
        foreach (var d in Direction.All)
        {
            ImGui.SameLine();
            if (ImGui.RadioButton($"{ZhTw.Text(d.Name())}##northB", Overrides.NewNorthB == d)) Overrides.NewNorthB = d;
        }
    }
#endif

    private void DrawSpinnerRotation()
    {
        var v = Overrides.SpinnerRotation;
        SettingsGrid.Row("旋轉方向");
        if (ImGui.RadioButton("隨機##spin", v == null))                       Overrides.SpinnerRotation = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("順時針##spin",   v == Rotation.Clockwise))         Overrides.SpinnerRotation = Rotation.Clockwise;
        ImGui.SameLine();
        if (ImGui.RadioButton("逆時針##spin",  v == Rotation.CounterClockwise))  Overrides.SpinnerRotation = Rotation.CounterClockwise;
    }

    private void DrawOmegaFForm()
    {
        var v = Overrides.OmegaFForm;
        SettingsGrid.Row("Omega-F 型態");
        if (ImGui.RadioButton("隨機##form",       v == null))                  Overrides.OmegaFForm = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("腿刀##form", v == OmegaAttack.Legs))  Overrides.OmegaFForm = OmegaAttack.Legs;
        ImGui.SameLine();
        if (ImGui.RadioButton("杖##form",      v == OmegaAttack.Staff))      Overrides.OmegaFForm = OmegaAttack.Staff;
    }

    private void DrawHelloWorld()
    {
        var h = Overrides.HelloWorld.Effective(editingSeat);
        SettingsGrid.PlayerRow("Hello World");
        if (ImGui.RadioButton("隨機##hw", h == null)) Overrides.HelloWorld.Set(editingSeat, null);
        ImGui.SameLine();
        if (ImGui.RadioButton("近##hw", h == HelloWorldOption.Near)) Overrides.HelloWorld.Set(editingSeat, HelloWorldOption.Near);
        ImGui.SameLine();
        if (ImGui.RadioButton("遠##hw",  h == HelloWorldOption.Far))  Overrides.HelloWorld.Set(editingSeat, HelloWorldOption.Far);
        ImGui.SameLine();
        if (ImGui.RadioButton("無##hw", h == HelloWorldOption.No))   Overrides.HelloWorld.Set(editingSeat, HelloWorldOption.No);
    }

    private void DrawDynamis()
    {
        var d = Overrides.Dynamis.Effective(editingSeat);
        SettingsGrid.PlayerRow("開場帶 Dynamis");
        if (ImGui.RadioButton("隨機##dyn", d == null))  Overrides.Dynamis.Set(editingSeat, null);
        ImGui.SameLine();
        if (ImGui.RadioButton("是##dyn",  d == true))  Overrides.Dynamis.Set(editingSeat, true);
        ImGui.SameLine();
        if (ImGui.RadioButton("否##dyn",   d == false)) Overrides.Dynamis.Set(editingSeat, false);
    }
}
