using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Numerics;
using AnoMech.Localization;
using AnoMech.Scenarios;
using Dalamud.Bindings.ImGui;

namespace AnoMech.NativeUi;

// The practice window: the scenario menu on the left and the selected scenario's options on the right.
internal sealed class PracticePanel : DropdownPanel
{
    public const float Width = 800f;
    public const float FullHeight = 624f;

    private const float SidebarWidth = 280f;
    private const float RoleWidth = 112f;
    internal const float FieldBoxHeight = 44f;
    internal const float TitleWidth = Width - SidebarWidth - 56f;
    internal const float ZoneNameWidth = SidebarWidth - 64f;
    internal const float ItemNameWidth = SidebarWidth - 50f;
    internal const float StratNameWidth = TitleWidth - RoleWidth - 12f - 42f;
    internal const float DescriptionHeight = 36f;
    internal const float DescriptionSize = 11.5f;
    private const float WaymarkLabelWidth = 48f;
    private const float RowHeight = 32f;
    private const float ZoneRowHeight = 38f;
    private const float GroupRowHeight = 26f;
    private const float SeedHeight = 118f;
#if DEBUG
    private const float DebugHeight = 72f;
#else
    private const float DebugHeight = 0f;
#endif
    private const string RoleId = "role", StratId = "strat", WaymarkId = "waymark", StatusId = "status";

    private readonly IPracticeView view;
    private readonly ScrollArea menu = new("menu");
    private PracticeViewState state;
    private MenuZone? openZone;
    private bool revealSelection = true;

    public float MenuScroll => menu.At;

    public PracticePanel(IPracticeView view, bool collapsed) : base(new Vector2(Width, FullHeight), collapsed && view.Read().CanCollapse)
    {
        this.view = view;
        state = view.Read();
        openZone = ZoneOf(state.Selected);
    }

    protected override bool CanClose => state.CanClose;
    protected override bool CanCollapse => state.CanCollapse;
    protected override ScrollArea Content => menu;

    protected override void Refresh()
    {
        Follow(view.Read());
        CloseStaleDropdown();
    }

    private void Follow(PracticeViewState next)
    {
        if (next == state) return;
        if (next.RunActive && !state.RunActive) Collapsed |= next.AutoCollapse;
        else if ((next.RunSettled && !state.RunSettled) || (!next.RunActive && state.RunActive)) Collapsed = false;
        if (!next.CanCollapse) Collapsed = false;
        if (next.Selected != state.Selected) StopTyping();
        if (next.Selected != state.Selected || next.Zones != state.Zones)
        {
            openZone = next.Zones.FirstOrDefault(zone => zone.Name == openZone?.Name);
            if (next.Selected != state.Selected) openZone = next.Zones.FirstOrDefault(zone => Contains(zone, next.Selected)) ?? openZone;
        }
        if ((OpenDropdown == RoleId && next.RoleLock != null)
            || (OpenDropdown == StratId && (next.StratLock != null || next.Strats != state.Strats))
            || (OpenDropdown == WaymarkId && (next.WaymarkLock != null || next.Waymarks != state.Waymarks))) OpenDropdown = null;
        // What a run reports isn't a change to any control.
        if (next with
            {
                Status = state.Status, StatusColor = state.StatusColor, IssueCount = state.IssueCount, RunIssues = state.RunIssues,
                RunIssueCount = state.RunIssueCount, Streak = state.Streak, LastResult = state.LastResult,
            } != state) CancelPress();
        state = next;
        Dirty = true;
    }

    private MenuZone? ZoneOf(MenuItem? item) => state.Zones.FirstOrDefault(zone => Contains(zone, item));

    private static bool Contains(MenuZone zone, MenuItem? item) => item != null && zone.Groups.Any(group => group.Items.Contains(item));

    protected override void PaintHeaderText(NativeCanvas canvas)
    {
        canvas.Text("AnoMech", new RectangleF(20f, 0f, 90f, HeaderHeight), 15f, Ink, bold: true);
        if (state.Selected == null) canvas.Text("練習面板", new RectangleF(112f, 0f, 200f, HeaderHeight), 13f, Muted);
        else if (Collapsed)
        {
            canvas.Text(state.Title, new RectangleF(112f, 0f, 330f, HeaderHeight), 13f, Muted);
            PaintStatus(canvas, 456f, HeaderHeight / 2f);
        }
    }

    protected override void PaintHeaderButtons(NativeCanvas canvas, float right)
        => PaintQuietButton(canvas, "settings", "設定", new RectangleF(right - 52f, 10f, 48f, 26f), view.OpenSettings);

    protected override void PaintBody(NativeCanvas canvas)
    {
        PaintMenu(canvas);
        PaintCard(canvas);
    }

    protected override void PaintOverlay(NativeCanvas canvas)
    {
        if (OpenDropdown != null) PaintDropdown(canvas);
        else if (Hovered == StatusId && state.RunIssueCount > 0 && AreaOf(StatusId) is { } status) PaintRunIssues(canvas, status);
    }

    private void PaintMenu(NativeCanvas canvas)
    {
        canvas.Text(state.Zones.Count == 1 ? ZhTw.Text(state.Zones[0].Name) : "練習項目", new RectangleF(20f, 48f, SidebarWidth - 30f, 26f), 12f, Muted, bold: true);
        var bottom = FullHeight - 34f - DebugHeight - (state.Seed == null ? 0f : SeedHeight);
        menu.Area = new RectangleF(8f, 78f, SidebarWidth - 12f, bottom - 78f);
        if (state.Seed != null) PaintSeed(canvas, bottom);
#if DEBUG
        PaintDebug(canvas, FullHeight - 34f - DebugHeight);
#endif
        canvas.Text($"版本 {state.Version}", new RectangleF(20f, FullHeight - 30f, SidebarWidth - 30f, 22f), 11f, Muted);

        var outer = PushClip(canvas, menu.Area);
        // A lone zone is the one the player stands in: its scenarios show without a header to fold.
        var single = state.Zones.Count == 1;
        var y = menu.Area.Top - ScrollPosition(menu);
        var top = y;
        foreach (var zone in state.Zones)
        {
            var open = single || zone == openZone;
            if (!single) PaintZoneRow(canvas, zone, open, ref y);
            var shown = Ease($"zone:{zone.Name}", open ? 1f : 0f, open ? 1f : 0f);
            if (shown <= 0f) continue;
            var height = zone.Groups.Sum(group => (group.Name == null ? 0f : GroupRowHeight) + group.Items.Count * RowHeight);
            var outerZone = PushClip(canvas, new RectangleF(menu.Area.X, y, menu.Area.Width, height * shown));
            var rowY = y;
            foreach (var group in zone.Groups)
            {
                if (group.Name != null)
                {
                    canvas.Text(ZhTw.Text(group.Name), new RectangleF(menu.Area.X + 14f, rowY + 2f, menu.Area.Width - 30f, GroupRowHeight - 2f), 11.5f, Muted);
                    rowY += GroupRowHeight;
                }
                foreach (var item in group.Items)
                {
                    if (revealSelection && item == state.Selected) menu.At = MathF.Max(0f, rowY - top - menu.Area.Height / 2f);
                    PaintScenarioRow(canvas, item, new RectangleF(menu.Area.X + 6f, rowY, menu.Area.Width - 18f, RowHeight - 2f));
                    rowY += RowHeight;
                }
            }
            PopClip(canvas, outerZone);
            y += height * shown;
        }
        SetContent(menu, y - top);
        if (revealSelection)
        {
            // The first layout has only just learned where the selection is.
            revealSelection = false;
            JumpTo(menu, menu.At);
        }
        PaintEdgeFade(canvas, menu, Base);
        PaintScrollbar(canvas, menu);
        PopClip(canvas, outer);
    }

    private void PaintZoneRow(NativeCanvas canvas, MenuZone zone, bool open, ref float y)
    {
        var id = $"zone-row:{zone.Name}";
        var area = new RectangleF(menu.Area.X, y, menu.Area.Width - 12f, ZoneRowHeight - 4f);
        AddHit(id, area, () => openZone = open ? null : zone);
        canvas.Fill(area, 8f, HoverFill(id, Base, Field, FieldHover));
        var holdsSelection = Contains(zone, state.Selected);
        canvas.Text(ZhTw.Text(zone.Name), new RectangleF(area.X + 12f, area.Y, ZoneNameWidth, area.Height), 13.5f, holdsSelection ? AccentHover : Ink, bold: true);
        Chevron(canvas, new Vector2(area.Right - 16f, area.Y + area.Height / 2f), Ease($"zone:{zone.Name}:arrow", open ? -1f : 1f, open ? -1f : 1f), Muted);
        y += ZoneRowHeight;
    }

    private void PaintScenarioRow(NativeCanvas canvas, MenuItem item, RectangleF area)
    {
        if (area.Bottom < menu.Area.Top || area.Top > menu.Area.Bottom) return;
        var id = ItemId(item);
        var locked = state.MenuLock ?? (state.InSession && !item.Scenario.SupportsMultiplayer ? "這個場景不支援多人練習。" : null);
        var selected = item == state.Selected;
        AddHit(id, area, () => view.Select(item), locked == null, locked ?? (item.Description is { } description ? ZhTw.Text(description) : null));
        canvas.Fill(area, 7f, selected ? Mix(Base, Accent, 0.30f) : locked == null ? HoverFill(id, Base, Field, FieldHover) : Base);
        if (selected) canvas.Fill(new RectangleF(area.X, area.Y + 7f, 3f, area.Height - 14f), 1.5f, Accent);
        canvas.Text(ZhTw.Text(item.Label), new RectangleF(area.X + 14f, area.Y, ItemNameWidth, area.Height), 13f, locked == null || selected ? Ink : Faded(Muted));
    }

    private void PaintSeed(NativeCanvas canvas, float top)
    {
        const float x = 20f, right = SidebarWidth - 12f;
        canvas.Line(x, top + 4f, right, top + 4f, Mix(Base, Border, 0.6f), 1f);
        canvas.Text("種子", new RectangleF(x, top + 10f, 30f, 24f), 12f, Ink);
        PaintTextBox(canvas, "seed", new RectangleF(x + 32f, top + 10f, right - x - 128f, 24f), state.Seed!, "每次隨機", 16, ImGuiInputTextFlags.CharsDecimal, view.SetSeed,
            locked: state.SeedLock, tip: "填入數字，重現那次練習的隨機結果。不包含玩家的操作和網路時間差。");
        PaintQuietButton(canvas, "seed-paste", "貼上", new RectangleF(right - 90f, top + 10f, 43f, 24f), view.PasteSeed, state.SeedLock == null, state.SeedLock ?? "使用剪貼簿裡的數字。");
        PaintQuietButton(canvas, "seed-clear", "清除", new RectangleF(right - 43f, top + 10f, 43f, 24f), view.ClearSeed, state.SeedLock == null && state.Seed.Length > 0, state.SeedLock);
        canvas.Text(state.LastSeed, new RectangleF(x, top + 38f, right - x, 18f), 11f, Muted);
        PaintQuietButton(canvas, "seed-reuse", "沿用", new RectangleF(right - 90f, top + 58f, 43f, 24f), view.ReuseSeed, state.SeedLock == null && state.CanReuseSeed, state.SeedLock);
        PaintQuietButton(canvas, "seed-copy", "複製", new RectangleF(right - 43f, top + 58f, 43f, 24f), view.CopySeed, state.CanReuseSeed);
        if (state.LastResult is not { } result) return;
        var area = new RectangleF(x, top + 60f, right - x - 96f, 52f);
        AddHit("last-result", area, null, hint: result);
        canvas.Text(result, area, 11f, Muted, wrap: true);
    }

#if DEBUG
    private void PaintDebug(NativeCanvas canvas, float top)
    {
        const float x = 20f, right = SidebarWidth - 12f, speedWidth = 32f;
        canvas.Line(x, top + 4f, right, top + 4f, Mix(Base, Border, 0.6f), 1f);
        PaintSwitch(canvas, "bot-controls", "由 AI 操作自己（除錯）", null, new RectangleF(x - 16f, top + 6f, right - x + 30f, 32f), state.BotControls, view.SetBotControls, state.BotControlsLock);
        canvas.Text("速度", new RectangleF(x, top + 42f, 30f, 24f), 12f, Ink);
        for (var speed = 1; speed <= 4; speed++)
        {
            var picked = speed;
            PaintQuietButton(canvas, $"speed-{speed}", $"x{speed}", new RectangleF(x + 32f + (speed - 1) * (speedWidth + 4f), top + 42f, speedWidth, 24f), () => view.SetSpeed(picked),
                state.SpeedLock == null, state.SpeedLock, state.Speed == speed ? Accent : null);
        }
        PaintQuietButton(canvas, "debug-tools", "除錯工具", new RectangleF(right - 68f, top + 42f, 68f, 24f), view.ToggleDebugTools);
    }
#endif

    private void PaintCard(NativeCanvas canvas)
    {
        var card = new RectangleF(SidebarWidth, HeaderHeight, Width - SidebarWidth - 8f, FullHeight - HeaderHeight - 8f);
        canvas.Fill(card, 10f, Card);
        var x = card.X + 24f;
        const float width = TitleWidth;
        var actionsY = card.Bottom - 58f;
        var linksY = actionsY - 42f;
        var hintArea = new RectangleF(x, linksY - 52f, width, 46f);
        if (state.Selected == null)
        {
            canvas.Text("從左側選擇練習項目", card, 15f, Muted, center: true);
            if (HoveredHint() is { } description) canvas.Text(description, hintArea, 12f, Muted, wrap: true);
            if (state.HasMultiplayer) PaintQuietButton(canvas, "multiplayer", "多人連線", new RectangleF(x, actionsY + 10f, width, 32f), view.ToggleMultiplayer);
            return;
        }
        canvas.Text(ZhTw.Text(state.ZoneName), new RectangleF(x, card.Y + 14f, width, 20f), 12f, Muted);
        canvas.Text(state.Title, new RectangleF(x, card.Y + 34f, width, 34f), 22f, Ink, bold: true);
        PaintProgress(canvas, x + PaintStatus(canvas, x, card.Y + 84f), x + width, card.Y + 72f);

        var y = card.Y + 108f;
        if (state.Description is { } text)
        {
            canvas.Text(ZhTw.Text(text), new RectangleF(x, y - 4f, width, DescriptionHeight), DescriptionSize, Muted, wrap: true);
            y += DescriptionHeight + 2f;
        }
        var stratX = x;
        if (state.Roles.Count > 0)
        {
            PaintField(canvas, RoleId, "職責", new RectangleF(x, y, RoleWidth, FieldBoxHeight + 22f), state.Roles, state.Role, view.SelectRole, state.RoleLock);
            stratX += RoleWidth + 12f;
        }
        if (state.Strats.Count > 0)
            PaintField(canvas, StratId, "打法", new RectangleF(stratX, y, x + width - stratX, FieldBoxHeight + 22f), state.Strats, state.Strat, view.SelectStrat, state.StratLock);
        if (state.Roles.Count > 0 || state.Strats.Count > 0) y += FieldBoxHeight + 32f;
        if (state.Waymarks.Count > 0)
        {
            canvas.Text("場標", new RectangleF(x, y, WaymarkLabelWidth, 36f), 12f, Muted);
            PaintFieldBox(canvas, WaymarkId, new RectangleF(x + WaymarkLabelWidth, y, width - WaymarkLabelWidth, 36f), state.Waymarks, state.Waymark, view.SelectWaymark, state.WaymarkLock == null, state.WaymarkLock);
            y += 48f;
        }

        const float godHeight = 80f, rowHeight = 62f;
        PaintGroup(canvas, new RectangleF(x, y, width, godHeight + rowHeight), y + godHeight);
        PaintSwitch(canvas, "god-mode", "無敵模式", "受到致命傷害時補滿血繼續，失誤列入記錄，不會自動跳出。\n時間切與未通過的檢查點仍會結束練習。", new RectangleF(x, y, width, godHeight), state.GodMode, view.SetGodMode, state.OptionsLock, detailTop: 36f);
        var issues = $"失誤記錄（{state.IssueCount}）";
        PaintQuietButton(canvas, "issues", issues, new RectangleF(x + 88f, y + 5f, QuietButtonWidth(canvas, issues), 24f), view.ToggleIssues, state.OptionsLock == null, state.OptionsLock);
        var half = state.HasSolo ? width / 2f : width;
        PaintSwitch(canvas, "auto-restart", "自動重試", "完成後立即重玩，失敗時自動關閉。", new RectangleF(x, y + godHeight, half, rowHeight), state.AutoRestart, view.SetAutoRestart, state.AutoRestartLock);
        if (state.HasSolo)
            PaintSwitch(canvas, "solo", "單人練習", "不生成模擬隊友。", new RectangleF(x + half, y + godHeight, half, rowHeight), state.Solo, view.SetSolo, state.SoloLock);

        var note = state.StartLock != null && state.SetMessage != null ? $"{state.StartLock}\n{state.SetMessage}" : state.StartLock ?? state.SetMessage;
        if ((HoveredHint() ?? note) is { } hint) canvas.Text(hint, hintArea, 12f, Muted, wrap: true);

        var links = new List<(string Id, string Label, Action Open)> { ("scenario-settings", "機制設定", view.ToggleScenarioSettings) };
        if (!state.InSession) links.Add(("custom-set", "連續練習", view.ToggleCustomSet));
        if (state.HasMultiplayer) links.Add(("multiplayer", "多人連線", view.ToggleMultiplayer));
        var linkWidth = (width - 12f * (links.Count - 1)) / links.Count;
        for (var i = 0; i < links.Count; i++)
            PaintQuietButton(canvas, links[i].Id, links[i].Label, new RectangleF(x + i * (linkWidth + 12f), linksY, linkWidth, 32f), links[i].Open);

        var stopWidth = state.StopLabel == null ? 0f : 132f;
        PaintButton(canvas, "start", state.StartLabel, new RectangleF(x, actionsY, width - stopWidth, 42f), view.Start, state.StartLock == null, primary: true);
        if (state.StopLabel is { } stop)
            PaintButton(canvas, "stop", stop, new RectangleF(x + width - 120f, actionsY, 120f, 42f), view.StopOrLeave, true, primary: false);
    }

    private float PaintStatus(NativeCanvas canvas, float x, float centerY)
    {
        var width = canvas.Measure(state.Status, 12.5f, bold: true).Width + 34f;
        var area = new RectangleF(x, centerY - 12f, width, 24f);
        AddHit(StatusId, area, null);
        canvas.Fill(area, 12f, state.StatusColor with { W = 0.16f });
        canvas.Fill(new RectangleF(x + 11f, centerY - 3.5f, 7f, 7f), 3.5f, state.StatusColor with { W = 1f });
        canvas.Text(state.Status, new RectangleF(x + 24f, centerY - 12f, width, 24f), 12.5f, state.StatusColor with { W = 1f }, bold: true);
        return width;
    }

    private void PaintProgress(NativeCanvas canvas, float left, float right, float y)
    {
        var streak = $"連勝 {state.Streak}";
        var streakWidth = canvas.Measure(streak, 12f).Width + 2f;
        canvas.Text(streak, new RectangleF(right - streakWidth, y, streakWidth, 24f), 12f, Muted);
        if (state.SetProgress is not { } progress) return;
        var width = canvas.Measure(progress, 12f).Width + 2f;
        canvas.Text(progress, new RectangleF(left + 10f, y, width, 24f), 12f, Ink);
        if (state.CanStopSet) PaintQuietButton(canvas, "stop-set", "停止連續練習", new RectangleF(left + 18f + width, y, QuietButtonWidth(canvas, "停止連續練習"), 24f), view.StopSet);
    }

    // The newest that fit; the rest are counted.
    private void PaintRunIssues(NativeCanvas canvas, RectangleF status)
    {
        const float timeWidth = 52f, width = TitleWidth - 24f, omittedHeight = 22f;
        var rows = new List<IssueRow>();
        var room = FullHeight - status.Bottom - 60f;
        var omitted = state.RunIssueCount;
        while (omitted > 0)
        {
            var row = IssueRow.Of(canvas, state.RunIssues[omitted - 1], width - timeWidth, "F1");
            if (row.Height > room) break;
            room -= row.Height;
            omitted--;
            rows.Insert(0, row);
        }
        var area = new RectangleF(status.X, status.Bottom + 6f, TitleWidth, rows.Sum(row => row.Height) + (omitted > 0 ? omittedHeight : 0f) + 12f);
        PaintPopupFrame(canvas, area);
        var y = area.Y + 6f;
        if (omitted > 0)
        {
            canvas.Text($"（較早的 {omitted} 筆未列出）", new RectangleF(area.X + 12f, y, width, omittedHeight), 12f, Muted);
            y += omittedHeight;
        }
        foreach (var row in rows)
        {
            row.Paint(canvas, new RectangleF(area.X + 12f, y, width, row.Height), timeWidth, Ink, Muted);
            y += row.Height;
        }
        canvas.Stroke(RectangleF.Inflate(area, -0.5f, -0.5f), 9.5f, Border);
    }

    private void PaintField(NativeCanvas canvas, string id, string label, RectangleF area, IReadOnlyList<string> options, int index, Action<int> choose, string? locked)
    {
        canvas.Text(label, area with { Height = 18f }, 12f, Muted);
        PaintFieldBox(canvas, id, new RectangleF(area.X, area.Y + 22f, area.Width, area.Height - 22f), options, index, choose, locked == null, locked);
    }

    private void PaintButton(NativeCanvas canvas, string id, string label, RectangleF area, Action click, bool enabled, bool primary)
    {
        AddHit(id, area, click, enabled);
        if (enabled && Pressing(id)) area = RectangleF.Inflate(area, -1f, -1f);
        var fill = !enabled ? Field
            : primary ? HoverFill(id, Accent, AccentHover, AccentPressed)
            : HoverFill(id, Mix(Card, Danger, 0.16f), Mix(Card, Danger, 0.32f), Mix(Card, Danger, 0.10f));
        canvas.Fill(area, 9f, fill);
        if (!primary) canvas.Stroke(RectangleF.Inflate(area, -0.5f, -0.5f), 8.5f, Danger with { W = 0.55f });
        canvas.Text(label, area, 14.5f, !enabled ? Muted : primary ? Base : Mix(Danger, Ink, 0.45f), bold: true, center: true);
    }

    internal static string ItemId(MenuItem item) => $"item:{item.Scenario.FullName()}:{item.Japan}";
}
