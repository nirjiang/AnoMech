using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Scenarios;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace AnoMech.Windows;

internal sealed unsafe class CustomSetWindow : Window
{
    private const float PanelWidth = 340f;
    private readonly MainWindow main;
    private readonly RunController runs;
    internal bool Requested { get; set; }
    internal float NaturalHeight { get; private set; }

    internal CustomSetWindow(MainWindow main, RunController runs) : base("###AnoMechCustomSet")
    {
        this.main = main;
        this.runs = runs;
        Flags = ImGuiWindowFlags.NoTitleBar
            | ImGuiWindowFlags.NoResize
            | ImGuiWindowFlags.NoMove
            | ImGuiWindowFlags.NoCollapse
            | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoFocusOnAppearing
            | ImGuiWindowFlags.NoBringToFrontOnFocus
            | ImGuiWindowFlags.NoNavFocus
            | ImGuiWindowFlags.NoScrollbar
            | ImGuiWindowFlags.NoScrollWithMouse;
        RespectCloseHotkey = false;
        ShowCloseButton = false;
        DisableWindowSounds = true;
    }

    internal bool Visible => Requested && !Plugin.Multiplayer.InSession;

    public override void PreOpenCheck()
    {
        IsOpen = Visible && main.IsOpen && !main.IsActuallyCollapsed && !main.ShowingMultiplayerSetup;
    }

    public override void PreDraw()
    {
        var style = ImGui.GetStyle();
        var background = *ImGui.GetStyleColorVec4(ImGuiCol.WindowBg);
        var panelBackground = Vector4.Lerp(background, *ImGui.GetStyleColorVec4(ImGuiCol.Header), 0.10f);
        panelBackground.W = background.W;
        var border = Vector4.Lerp(
            *ImGui.GetStyleColorVec4(ImGuiCol.Border),
            *ImGui.GetStyleColorVec4(ImGuiCol.ButtonHovered),
            0.12f);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, panelBackground);
        ImGui.PushStyleColor(ImGuiCol.Border, border);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, MathF.Max(style.WindowBorderSize, 1f * ImGuiHelpers.GlobalScale));

        var logicalHeight = MathF.Max(main.ScenarioPanelHeight, NaturalHeight) / ImGuiHelpers.GlobalScale;
        var anchor = main.RightPanelAnchor;
        Position = new Vector2(anchor.X - style.WindowBorderSize, anchor.Y);
        PositionCondition = ImGuiCond.Always;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(PanelWidth, logicalHeight),
            MaximumSize = new Vector2(PanelWidth, logicalHeight),
        };
    }

    public override void PostDraw()
    {
        ImGui.PopStyleVar();
        ImGui.PopStyleColor(2);
    }

    public override void Draw()
    {
        DrawList();
        NaturalHeight = ImGui.GetCursorPosY() + ImGui.GetStyle().WindowPadding.Y;
    }

    private void DrawList()
    {
        var list = Plugin.Config.CustomSet;
        var practice = Plugin.Practice;
        var game = Plugin.Game;
        var steps = list.Select(entry => entry.Resolve(game.Catalog)).ToArray();
        var first = steps.FirstOrDefault();
        var zone = first?.Scenario.Phase.Zone;
        var selection = main.Selection;
        var different = zone != null && selection != null && zone != selection.Scenario.Phase.Zone;
        ImGui.TextUnformatted("Custom Set");
        ImGui.Separator();
        ImGui.TextWrapped("從左側選擇同一副本的練習，設定打法和職責後加入。可重複加入同一段。");
        ImGui.BeginDisabled(practice.InSet || different || selection == null);
        var add = ImGui.Button("＋ 加入目前練習");
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (practice.InSet)
        {
            if (ImGui.Button("停止連續練習")) runs.Reset();
        }
        else
        {
            string? reason = list.Count == 0 ? "請先加入練習。"
                : steps.Any(s => s == null) ? "有練習或打法已失效，請移除後重新加入。"
                : steps.Any(s => s!.Scenario.Phase.Zone != zone) ? "請選擇同一副本的練習。"
                : game.Zone != null && game.Zone != zone ? "請先離開目前副本。"
                : steps.Any(s => s!.Scenario.SettingsConflicts.Count > 0) ? "請先修正機制設定衝突。"
                : Plugin.Multiplayer.IsConnected ? "請先離開多人連線。"
                : runs.StartRefusal(new ScenarioSelection(first!.Scenario, first.SelectedAi, first.SelectedWaymark, null, null), false);
            ImGui.BeginDisabled(reason != null);
            if (ImGui.Button("開始連續練習")) runs.StartSet(steps.Cast<RunScenarioParams>().ToArray());
            ImGui.EndDisabled();
            if (reason != null) ImGui.TextWrapped(reason);
            else if (different) ImGui.TextWrapped("目前選擇的練習屬於其他副本。");
        }
        ImGui.Separator();
        ImGui.TextUnformatted($"播放順序（{list.Count}）");
        int remove = -1, swap = -1;
        ImGui.BeginDisabled(practice.InSet);
        for (int i = 0; i < list.Count; ++i)
        {
            var item = list[i];
            ImGui.PushID(i);
            var label = steps[i] is { } step ? item.Label(step.Scenario) : $"失效：{item.Scenario}";
            var now = practice.InSet && practice.SetIndex == i ? "▶ " : "";
            ImGui.TextWrapped($"{now}{i + 1}. {label}");
            ImGui.TextDisabled($"{item.Region} {item.Strategy}  ·  {(item.Role is { } role ? MainWindow.SetRoleLabel(role) : "自動")}");
            ImGui.BeginDisabled(i == 0);
            if (ImGui.SmallButton("上移")) swap = i - 1;
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(i == list.Count - 1);
            if (ImGui.SmallButton("下移")) swap = i;
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.SmallButton("移除")) remove = i;
            ImGui.PopID();
            ImGui.Separator();
        }
        ImGui.EndDisabled();
        if (add && selection != null) list.Add(CustomSetEntry.Capture(selection));
        else if (remove >= 0) list.RemoveAt(remove);
        else if (swap >= 0) (list[swap], list[swap + 1]) = (list[swap + 1], list[swap]);
        else return;
        Plugin.Config.Save();
    }
}
