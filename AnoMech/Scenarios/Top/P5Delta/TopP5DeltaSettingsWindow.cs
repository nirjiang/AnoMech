using AnoMech.Core.Game.Party;
using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Top.P5Delta;

public sealed class TopP5DeltaSettingsWindow
{
    public TopP5DeltaStateOverrides Overrides { get; } = new();

    // Which seat the per-player rows are showing. UI state only; never broadcast.
    private PartyRole editingSeat = PartyRole.MainTank;

    // Solo, the player's own picks sit in this panel; a host assigns seats from the Multiplayer
    // window.
    public void Draw()
    {
        var solo = !PerRole.SeatsActive;
#if !DEBUG
        if (!solo)
        {
            ImGui.TextDisabled("這裡的項目都要逐位玩家設定，請展開下方的「為每位玩家指定機制」。");
            return;
        }
#endif
        if (ImGui.Button("全部隨機"))
        {
            ResetFight();
            if (solo) ResetMine();
        }
        if (SettingsGrid.Begin("##p5delta"))
        {
#if DEBUG
            DrawEyeSpawn();
            DrawSwivelCannon();
#endif
            if (solo) DrawPlayerRows();
            SettingsGrid.End();
        }
    }

    public void DrawPerPlayer()
    {
        if (ImGui.Button("全部隨機")) ResetPerPlayer();
        if (SettingsGrid.Begin("##p5deltaplayers"))
        {
            editingSeat = SettingsGrid.SeatRow("##deltaseat", editingSeat);
            DrawPlayerRows();
            SettingsGrid.ForcedRecapRow("已指定連線", Overrides.Tether);
            SettingsGrid.ForcedRecapRow("已指定 Monitor", Overrides.Monitor);
            SettingsGrid.ForcedRecapRow("已指定 Hello World", Overrides.HelloWorld);
            SettingsGrid.ForcedRecapRow("已指定 Beyond Defence", Overrides.BeyondDefence);
            SettingsGrid.End();
        }
        SettingsGrid.ConflictRows(Overrides.Validate());
    }

    private void DrawPlayerRows()
    {
        DrawTetherAssignment();

        var tether = Overrides.Tether.Effective(editingSeat);
        var closeOnly = tether is
            PlayerTetherAssignment.FarAny or
            PlayerTetherAssignment.FarInner or
            PlayerTetherAssignment.FarOuter;
        var bdOnly = closeOnly || tether == PlayerTetherAssignment.CloseOuter;

        if (closeOnly) ImGui.BeginDisabled();
        DrawMonitor();
        DrawHelloWorld();
        if (closeOnly) ImGui.EndDisabled();

        if (bdOnly) ImGui.BeginDisabled();
        DrawBeyondDefence();
        if (bdOnly) ImGui.EndDisabled();
    }

    private void ResetFight()
    {
#if DEBUG
        Overrides.EyeSpawn = null;
        Overrides.SwivelCannonSide = null;
#endif
    }

    private void ResetPerPlayer()
    {
        Overrides.Tether.Clear();
        Overrides.Monitor.Clear();
        Overrides.HelloWorld.Clear();
        Overrides.BeyondDefence.Clear();
    }

    // Solo's own picks only: a host's seat assignments are kept apart.
    private void ResetMine()
    {
        Overrides.Tether.Mine = null;
        Overrides.Monitor.Mine = null;
        Overrides.HelloWorld.Mine = null;
        Overrides.BeyondDefence.Mine = null;
    }

#if DEBUG
    private void DrawEyeSpawn()
    {
        var mode = 0;
        if (Overrides.EyeSpawn == NorthSouth.North) mode = 1;
        if (Overrides.EyeSpawn == NorthSouth.South) mode = 2;
        SettingsGrid.Row("眼睛出現位置");
        if (ImGui.RadioButton("隨機##eye",  mode == 0)) Overrides.EyeSpawn = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("北##eye", mode == 1)) Overrides.EyeSpawn = NorthSouth.North;
        ImGui.SameLine();
        if (ImGui.RadioButton("南##eye", mode == 2)) Overrides.EyeSpawn = NorthSouth.South;
    }

    private void DrawSwivelCannon()
    {
        var mode = Overrides.SwivelCannonSide == null ? 0
            : Overrides.SwivelCannonSide == Side.Left ? 1
            : 2;
        SettingsGrid.Row("Swivel Cannon");
        if (ImGui.RadioButton("隨機##swivel",  mode == 0)) Overrides.SwivelCannonSide = null;
        ImGui.SameLine();
        if (ImGui.RadioButton("左##swivel",  mode == 1)) Overrides.SwivelCannonSide = Side.Left;
        ImGui.SameLine();
        if (ImGui.RadioButton("右##swivel", mode == 2)) Overrides.SwivelCannonSide = Side.Right;
    }
#endif

    private void DrawTetherAssignment()
    {
        var t = Overrides.Tether.Effective(editingSeat);
        SettingsGrid.PlayerRow("連線");
        if (ImGui.RadioButton("隨機##tether",        t == null))                             SetTether(null);
        ImGui.SameLine();
        if (ImGui.RadioButton("近線（皆可）##tether",   t == PlayerTetherAssignment.CloseAny))   SetTether(PlayerTetherAssignment.CloseAny);
        ImGui.SameLine();
        if (ImGui.RadioButton("近線（內側）##tether", t == PlayerTetherAssignment.CloseInner)) SetTether(PlayerTetherAssignment.CloseInner);
        ImGui.SameLine();
        if (ImGui.RadioButton("近線（外側）##tether", t == PlayerTetherAssignment.CloseOuter)) SetTether(PlayerTetherAssignment.CloseOuter);
        // Second row: drop the leading SameLine so the Far options wrap within the cell.
        if (ImGui.RadioButton("遠線（皆可）##tether",     t == PlayerTetherAssignment.FarAny))     SetTether(PlayerTetherAssignment.FarAny);
        ImGui.SameLine();
        if (ImGui.RadioButton("遠線（內側）##tether",   t == PlayerTetherAssignment.FarInner))   SetTether(PlayerTetherAssignment.FarInner);
        ImGui.SameLine();
        if (ImGui.RadioButton("遠線（外側）##tether",   t == PlayerTetherAssignment.FarOuter))   SetTether(PlayerTetherAssignment.FarOuter);
    }

    private void SetTether(PlayerTetherAssignment? value) => Overrides.Tether.Set(editingSeat, value);

    private void DrawMonitor()
    {
        var m = Overrides.Monitor.Effective(editingSeat);
        SettingsGrid.PlayerRow("Monitor");
        if (ImGui.RadioButton("隨機##mon", m == null))  Overrides.Monitor.Set(editingSeat, null);
        ImGui.SameLine();
        if (ImGui.RadioButton("有##mon",  m == true))  Overrides.Monitor.Set(editingSeat, true);
        ImGui.SameLine();
        if (ImGui.RadioButton("無##mon",   m == false)) Overrides.Monitor.Set(editingSeat, false);
    }

    private void DrawHelloWorld()
    {
        var h = Overrides.HelloWorld.Effective(editingSeat);
        SettingsGrid.PlayerRow("Hello World");
        if (ImGui.RadioButton("隨機##hw", h == null))                  Overrides.HelloWorld.Set(editingSeat, null);
        ImGui.SameLine();
        if (ImGui.RadioButton("近##hw", h == HelloWorldOption.Near)) Overrides.HelloWorld.Set(editingSeat, HelloWorldOption.Near);
        ImGui.SameLine();
        if (ImGui.RadioButton("遠##hw",  h == HelloWorldOption.Far))  Overrides.HelloWorld.Set(editingSeat, HelloWorldOption.Far);
        ImGui.SameLine();
        if (ImGui.RadioButton("無##hw",   h == HelloWorldOption.No))   Overrides.HelloWorld.Set(editingSeat, HelloWorldOption.No);
    }

    private void DrawBeyondDefence()
    {
        var b = Overrides.BeyondDefence.Effective(editingSeat);
        SettingsGrid.PlayerRow("Beyond Defence");
        if (ImGui.RadioButton("隨機##bd", b == null))  Overrides.BeyondDefence.Set(editingSeat, null);
        ImGui.SameLine();
        if (ImGui.RadioButton("有##bd",  b == true))  Overrides.BeyondDefence.Set(editingSeat, true);
        ImGui.SameLine();
        if (ImGui.RadioButton("無##bd",   b == false)) Overrides.BeyondDefence.Set(editingSeat, false);
    }
}
