using System;
using System.Drawing;
using System.Globalization;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using Dalamud.Bindings.ImGui;

namespace AnoMech.NativeUi;

// The general settings, read from and written straight to the plugin's configuration.
internal sealed class SettingsPanel(Action openLogs) : NativePanel(new Vector2(PanelWidth, PanelHeight), collapsed: false)
{
    private const float PanelWidth = 440f;
    private const float RowHeight = 40f;
    private const float DetailRowHeight = 54f;
    private const float Gap = 10f;
    private const float SafeModeHeight = 96f;
    private const float ThresholdStep = 0.05f;
    private const float ThresholdMax = 5f;
#if DEBUG
    private const float PanelHeight = ReleaseHeight + Gap + SafeModeHeight;
#else
    private const float PanelHeight = ReleaseHeight;
#endif
    private const float ReleaseHeight = HeaderHeight + RowHeight * 5f + DetailRowHeight * 3f + Gap * 3f;

    private readonly record struct Shown(bool OpenOnInn, bool AutoCollapse, bool SuppressBgm, bool Marks, bool Actions, float Threshold, bool Mitigation, bool Logging, bool SafeMode);

    private Shown shown;

    protected override bool CanCollapse => false;

    protected override void Refresh()
    {
        var config = Plugin.Config;
        var next = new Shown(config.OpenSimMenuOnInn, config.AutoCollapseWhileRunning, config.SuppressBgm, config.EnableMechanicResultMarks,
            config.EnableUserActions, config.CastInterruptThreshold, config.EnableTankMitigation, config.EnableEventLogging, config.SafeMode);
        if (next == shown) return;
        CancelPress();
        shown = next;
        Dirty = true;
    }

    protected override void PaintHeaderText(NativeCanvas canvas)
        => canvas.Text("一般設定", new RectangleF(20f, 0f, 200f, HeaderHeight), 15f, Ink, bold: true);

    protected override void PaintBody(NativeCanvas canvas)
    {
        var config = Plugin.Config;
        var y = HeaderHeight;
        PaintGroup(canvas, Rows(4, RowHeight), y + RowHeight, y + RowHeight * 2f, y + RowHeight * 3f);
        PaintSwitch(canvas, "open-on-inn", "進入旅館時自動開啟主視窗", null, Row(RowHeight), shown.OpenOnInn, on => Save(() => config.OpenSimMenuOnInn = on));
        PaintSwitch(canvas, "auto-collapse", "練習中自動收合主視窗", null, Row(RowHeight), shown.AutoCollapse, on => Save(() => config.AutoCollapseWhileRunning = on));
        PaintSwitch(canvas, "bgm", "播放場景背景音樂", null, Row(RowHeight), !shown.SuppressBgm, SetBgm);
        PaintSwitch(canvas, "marks", "顯示機制成功／失敗標記", null, Row(RowHeight), shown.Marks, on => Save(() => config.EnableMechanicResultMarks = on));

        y += Gap;
        var locked = shown.Actions ? null : "開啟「處理自己的技能」後才能設定。";
        PaintGroup(canvas, Rows(3, DetailRowHeight), y + DetailRowHeight, y + DetailRowHeight * 2f);
        PaintSwitch(canvas, "actions", "處理自己的技能", "練習時由插件計算你施放的技能效果。", Row(DetailRowHeight), shown.Actions, SetActions);
        PaintThreshold(canvas, Row(DetailRowHeight), locked);
        PaintSwitch(canvas, "mitigation", "檢查坦克減傷", locked ?? "部分死刑會檢查你的減傷，依場景支援而定。", Row(DetailRowHeight), shown.Mitigation,
            on => Save(() => config.EnableTankMitigation = on), locked);

        y += Gap;
        PaintGroup(canvas, Rows(1, RowHeight));
        var logging = Row(RowHeight);
        PaintSwitch(canvas, "logging", "記錄事件", null, logging, shown.Logging, SetLogging);
        const string folder = "開啟記錄資料夾";
        PaintQuietButton(canvas, "open-logs", folder, new RectangleF(logging.X + 88f, logging.Y + 8f, QuietButtonWidth(canvas, folder), 24f), openLogs);

#if DEBUG
        y += Gap;
        PaintGroup(canvas, Rows(1, SafeModeHeight));
        PaintSwitch(canvas, "safe-mode", "安全模式（除錯）", shown.SafeMode
                ? "在模擬區域內不接收伺服器訊息，不會看到隊員進出、準備確認或副本配對通知。"
                : "關閉時，伺服器封包會送進遊戲，你會看到隊伍更新、準備確認和副本配對通知，但也比較容易弄壞模擬區域。在副本內仍然不會送出任何東西給伺服器。",
            Row(SafeModeHeight), shown.SafeMode, on => Save(() => config.SafeMode = on));
#endif

        RectangleF Rows(int count, float height) => new(8f, y, PanelWidth - 16f, count * height);
        RectangleF Row(float height)
        {
            var row = Rows(1, height);
            y += height;
            return row;
        }
    }

    private void PaintThreshold(NativeCanvas canvas, RectangleF area, string? locked)
    {
        PaintLabel(canvas, "滑步判定時間", locked ?? "詠唱結束前的這段時間，移動不會中斷詠唱。", area, locked, controlWidth: 178f);
        var y = area.Y + area.Height / 2f - 14f;
        PaintQuietButton(canvas, "threshold-less", "−", new RectangleF(area.Right - 162f, y, 28f, 28f), () => StepThreshold(-ThresholdStep), locked == null && shown.Threshold > 0f, locked);
        PaintTextBox(canvas, "threshold", new RectangleF(area.Right - 130f, y, 58f, 28f), shown.Threshold.ToString("F2", CultureInfo.InvariantCulture), "", 16, ImGuiInputTextFlags.CharsDecimal, TypeThreshold, locked: locked);
        canvas.Text("秒", new RectangleF(area.Right - 72f, y, 30f, 28f), 13f, locked == null ? Ink : Faded(Ink), center: true);
        PaintQuietButton(canvas, "threshold-more", "＋", new RectangleF(area.Right - 42f, y, 28f, 28f), () => StepThreshold(ThresholdStep), locked == null && shown.Threshold < ThresholdMax, locked);
    }

    private void StepThreshold(float by) => SetThreshold(MathF.Round(shown.Threshold + by, 2));

    private static void TypeThreshold(string text)
    {
        if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)) SetThreshold(seconds);
    }

    private static void SetThreshold(float seconds) => Save(() => Plugin.Config.CastInterruptThreshold = Math.Clamp(seconds, 0f, ThresholdMax));

    private static void SetBgm(bool on)
    {
        Plugin.Config.SuppressBgm = !on;
        if (!on) Natives.Bgm.Reset();
        else if (Plugin.Game.ActiveScenario is { } scenario && scenario.Phase.Bgm != 0)
            Plugin.Game.World.PlayBgm(scenario.Phase.Bgm, scenario.BgmSecondsAtStart + Plugin.Game.Events.Elapsed);
        Plugin.Config.Save();
    }

    private static void SetActions(bool on)
    {
        Save(() => Plugin.Config.EnableUserActions = on);
        if (on) Natives.UserActions.Enable();
        else Natives.UserActions.Disable();
    }

    private static void SetLogging(bool on)
    {
        Save(() => Plugin.Config.EnableEventLogging = on);
        if (on) Plugin.LogManager.Open();
        else Plugin.LogManager.Close();
    }

    private static void Save(Action change)
    {
        change();
        Plugin.Config.Save();
    }
}
