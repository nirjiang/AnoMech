using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Native.Implementations;
using AnoMech.Localization;
using AnoMech.Multiplayer;
using AnoMech.NativeUi;
using AnoMech.Network;
using AnoMech.Scenarios;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Windows;

// The multiplayer window: hosting and joining, then the session's own state and messages.
internal sealed class MultiplayerForm(Action openSettings, Action toggleParty)
{
    internal static readonly Vector4 GoodColor = new(0.4f, 0.9f, 0.4f, 1f);
    internal static readonly Vector4 FairColor = new(0.95f, 0.85f, 0.3f, 1f);
    internal static readonly Vector4 WarnColor = new(1f, 0.7f, 0.3f, 1f);
    internal static readonly Vector4 BadColor = new(1f, 0.4f, 0.4f, 1f);
    internal static readonly Vector4 MutedColor = new(0.6f, 0.6f, 0.6f, 1f);
    internal static readonly Vector4 CodeColor = new(1f, 0.85f, 0.3f, 1f);
    // Hidden until EmbeddedRelay is backed by a real server.
    private static bool ShowEmbeddedServer => false;
    internal const string ConflictPrefix = "The fight can't produce these settings together:";

    private string joinCode = "";
    private string? embeddedError;
    // Shown until the code is edited.
    private (string Code, string Message)? codeError;
    private bool wasInSession;

    private static MultiplayerManager Mp => Plugin.Multiplayer;

    // Every frame, open or not: a session opens the window, and so does one that ended on someone
    // else's terms, as its reason is shown here.
    internal void Follow(ref bool open)
    {
        var inSession = Mp.InSession;
        if (inSession == wasInSession) return;
        wasInSession = inSession;
        open |= inSession || Mp.SessionEndReason != null;
    }

    internal void Draw(ScenarioSelection? selection)
    {
        if (!Mp.InSession)
        {
            DrawSetup();
            return;
        }
        DrawSession();
        DrawMessages(selection);
    }

    // ObjectTable.LocalPlayer is main-thread-only, so the name is read at Host/Join time.
    private static void UseCharacterName()
    {
        if (Plugin.ObjectTable.LocalPlayer?.Name.TextValue is { Length: > 0 } name) Mp.DisplayName = name;
    }

    // ---- Setup ----------------------------------------------------------------------------

    private void DrawSetup()
    {
        if (ShowEmbeddedServer)
        {
            if (SettingsUi.Button("啟動內建伺服器"))
            {
                UseCharacterName();
                embeddedError = Mp.HostEmbeddedSession(Plugin.Config.EmbeddedRelayPort);
            }
            if (SettingsUi.IsItemHovered()) SettingsUi.SetTooltip("在這台電腦執行伺服器，並在上面建立房間。");
            if (embeddedError != null) SettingsUi.TextColored(BadColor, ZhTw.Text(embeddedError));
            SettingsUi.Separator();
        }
        SettingsUi.BeginGrid();
        var serverProblem = DrawServer();
        var canConnect = serverProblem == null;
        var relayUrl = Plugin.Config.ActiveRelayUrl();
        var group = RelayGroups.Current;

        SettingsUi.GridRow("建立");
        SettingsUi.BeginDisabled(!canConnect);
        if (SettingsUi.Button("建立房間", NativePanel.Accent))
        {
            UseCharacterName();
            embeddedError = null;
            codeError = null;
            Mp.HostSession(group is null
                ? [relayUrl]
                : RelayGroups.HostOrder(group, Plugin.Config.HostRelayUrl, RelayPings.Of).Select(m => RelayGroups.DialUrl(group, m, relayUrl)).ToList());
        }
        if (serverProblem != null && SettingsUi.IsItemHovered()) SettingsUi.SetTooltip(serverProblem);

        // The code only matters for joining: a hosted session gets one from the server.
        SettingsUi.GridRow("加入");
        SettingsUi.NextItemWidth(130f);
        var join = SettingsUi.InputTextWithHint("##joincode", "房間代碼", ref joinCode, 16,
            ImGuiInputTextFlags.CharsUppercase | ImGuiInputTextFlags.EnterReturnsTrue);
        var code = joinCode.Trim().ToUpperInvariant();
        var codeProblem = code.Length == 0 ? "請先輸入房間代碼。"
            : RelayWire.IsValidCode(code) ? null
            : code.Length != RelayWire.CodeLength ? $"房間代碼是 {RelayWire.CodeLength} 個字元。"
            : "房間代碼不會有 0、O、1、I，請檢查是否打錯。";
        SettingsUi.BeginDisabled(codeProblem != null);
        SettingsUi.SameLine();
        join |= SettingsUi.Button("加入房間");
        SettingsUi.EndDisabled();
        if ((serverProblem ?? codeProblem) is { } joinBlocked && SettingsUi.IsItemHovered()) SettingsUi.SetTooltip(joinBlocked);
        SettingsUi.EndDisabled();
        SettingsUi.EndGrid();
        if (join && canConnect)
        {
            // The server has listed every member of its group, so a code naming none of them is mistyped.
            var problem = codeProblem ?? (group is not null && RelayGroups.Confirmed && group.Member(RelayWire.CodeServer(code)) is null
                ? $"沒有伺服器有 {code} 這個房間，請檢查代碼是否打錯。"
                : null);
            codeError = problem is null ? null : (code, problem);
            if (problem is null)
            {
                UseCharacterName();
                embeddedError = null;
                Mp.JoinSession(RelayGroups.JoinUrl(group, code, relayUrl), code);
            }
        }

        if (codeError is { } shown && shown.Code == code) SettingsUi.TextColored(BadColor, shown.Message);
        else if (Mp.ConnectionError is { } err) SettingsUi.TextColored(BadColor, $"連線失敗：{ZhTw.Text(err)}");
        else if (Mp.SessionEndReason is { } endReason) SettingsUi.TextColored(WarnColor, ZhTw.Text(endReason));
    }

    // The server hosting and joining use. Returns why it can't be used yet.
    private string? DrawServer()
    {
        var config = Plugin.Config;
        var url = config.ActiveRelayUrl();
        var valid = IsPlausibleRelayUrl(url);
        var (state, needsPassword) = valid ? RelayServerStatus.Of(url) : default;
        var group = valid ? RelayGroups.Current : null;
        if (group is not null) RelayPings.Measure(url, group);

        SettingsUi.GridRow("伺服器");
        SettingsUi.AlignRight();
        if (SettingsUi.Button("設定…")) openSettings();
        if (SettingsUi.IsItemHovered()) SettingsUi.SetTooltip("開啟一般設定。");
        SettingsUi.SameLine();
        if (valid)
        {
            SettingsUi.TextUnformatted(config.UseCustomRelay ? url : "預設伺服器");
            SettingsUi.SameLine();
            DrawServerStatus(state);
        }
        else SettingsUi.TextColored(WarnColor, "沒有設定位址");
        if (group is not null) DrawHostTarget(group);
        else SettingsUi.TextDisabled(config.UseCustomRelay ? "自訂伺服器" : DefaultRelay.Location);

        if (!valid) return "目前沒有可用的伺服器位址，無法連線。";
        if (!needsPassword || config.TokenForRelay(url).Length != 0) return null;
        const string passwordMissing = "這個伺服器需要密碼，目前沒有設定密碼，無法連線。";
        SettingsUi.TextColored(WarnColor, passwordMissing);
        return passwordMissing;
    }

    // Where a session hosted now would run.
    private static void DrawHostTarget(RelayGroupInfo group)
    {
        var chosen = Plugin.Config.HostRelayUrl;
        var target = RelayGroups.HostOrder(group, chosen, RelayPings.Of)[0];
        var ping = RelayPings.Of(target.Url) is { } ms ? $" · {ms:F0} 毫秒" : "";
        SettingsUi.TextDisabled(RelayGroups.SameServer(target.Url, chosen) ? $"{target.Location}{ping}（已指定）"
            : ping.Length > 0 ? $"最近：{target.Location}{ping}"
            : RelayPings.Measuring ? "正在尋找最近的伺服器…"
            : target.Location);
        if (SettingsUi.IsItemHovered()) SettingsUi.SetTooltip("你建立的房間會在這個伺服器上執行，加入的玩家會自動連到它。");
    }

    private static void DrawServerStatus(RelayServerStatus.Reachability state)
    {
        switch (state)
        {
            case RelayServerStatus.Reachability.Online:
                SettingsUi.TextColored(GoodColor, "● 線上");
                break;
            case RelayServerStatus.Reachability.Unreachable:
                SettingsUi.TextColored(BadColor, "● 連不上");
                if (SettingsUi.IsItemHovered()) SettingsUi.SetTooltip("這個伺服器沒有回應。請確認位址，或稍後再試。");
                break;
            default:
                SettingsUi.TextColored(MutedColor, "● 檢查中…");
                break;
        }
    }

    // Fails fast on a blank/garbled field, not reachability. A bare "host:port" parses as an
    // absolute URI on its own (scheme "host"), so "://" is checked first.
    internal static bool IsPlausibleRelayUrl(string url)
    {
        var trimmed = url.Trim();
        if (trimmed.Length == 0) return false;
        if (trimmed.Contains("://", StringComparison.Ordinal))
            return Uri.TryCreate(trimmed, UriKind.Absolute, out var explicitUri)
                && explicitUri.Scheme is "ws" or "wss" or "http" or "https";
        return Uri.TryCreate($"ws://{trimmed}", UriKind.Absolute, out var probe) && !string.IsNullOrEmpty(probe.Host);
    }

    // ---- Session --------------------------------------------------------------------------

    private void DrawSession()
    {
        DrawConnectionDot();
        SettingsUi.SameLine();
        if (Mp.IsHostConnecting || !Mp.IsHost && !Mp.EverHeardFromHost)
        {
            SettingsUi.TextUnformatted(Mp.IsHostConnecting ? "正在建立房間…" : $"正在加入 {Mp.SessionCode}：{JoinProgress()}");
            if (SettingsUi.Button("取消##leave")) LeaveSession();
            return;
        }

        if (Mp.IsHost)
        {
            SettingsUi.TextUnformatted("已建立房間，代碼");
            SettingsUi.SameLine();
            SettingsUi.TextColored(CodeColor, Mp.SessionCode!);
            SettingsUi.SameLine();
            if (SettingsUi.Button("複製##code")) ImGui.SetClipboardText(Mp.SessionCode);
            if (SettingsUi.IsItemHovered())
                SettingsUi.SetTooltip(Plugin.Config.UseCustomRelay
                    ? "複製房間代碼。其他人需要這個代碼和你的伺服器位址才能加入。"
                    : "複製房間代碼。使用預設伺服器的人都能用它加入。");
        }
        else SettingsUi.TextUnformatted($"已加入 {Mp.SessionCode} · 主持人 {Mp.Session.NameOf(Mp.Session.HostId)}");

        if (SettingsUi.Button($"隊伍 {Mp.Session.Names.Count}/8##party")) toggleParty();
        if (Mp.Embedded.IsRunning)
        {
            SettingsUi.SameLine();
            SettingsUi.TextColored(GoodColor, $"伺服器 :{Mp.Embedded.Port}");
            if (SettingsUi.IsItemHovered()) SettingsUi.SetTooltip($"伺服器在這台電腦上執行（連接埠 {Mp.Embedded.Port}），離開時停止。");
        }
        SettingsUi.SameLine();
        if (SettingsUi.Button("中斷連線##leave", NativePanel.Danger)) LeaveSession();
        if (SettingsUi.IsItemHovered())
            SettingsUi.SetTooltip(Mp.IsHost ? "結束所有人的連線，回到單人練習。" : "離開房間，回到單人練習。戰鬥中離開會結束所有人的練習。");
    }

    // Where the join is, and how long until it gives up.
    private static string JoinProgress()
    {
        var step = Mp.IsReconnecting ? "連不上伺服器，正在重試"
            : Mp.IsWaitingForHost ? "正在等待主持人回應"
            : "正在連線到伺服器";
        return $"{step}…（{Mp.JoinElapsedSeconds:F0}/{MultiplayerManager.JoinDeadlineSeconds:F0} 秒）";
    }

    private static void DrawConnectionDot()
    {
        Vector4 color;
        string tooltip;
        if (Mp.IsConnected)
        {
            color = Mp.IsEncrypted ? GoodColor : WarnColor;
            tooltip = (RelayGroups.LocationOf(Mp.RelayUrl) is { } location ? $"已連上 {location} 的伺服器" : "已連上伺服器")
                      + (Mp.IsEncrypted ? "（已加密）。"
                         : Mp.FellBackToUnencrypted ? "，沒有加密，這個伺服器不支援 wss://。"
                         : "，沒有加密。");
            if (!Mp.SupportsCompression) tooltip += "\n這個伺服器不支援壓縮。";
        }
        else if (Mp.IsReconnecting)
        {
            color = WarnColor;
            tooltip = $"正在重新連線到伺服器…（第 {Mp.ReconnectAttempt} 次）";
        }
        else if (Mp.IsHostConnecting || (!Mp.IsHost && !Mp.EverHeardFromHost))
        {
            color = MutedColor;
            tooltip = "正在連線…";
        }
        else
        {
            color = BadColor;
            tooltip = "尚未連上伺服器。";
        }
        if (!Mp.IsConnected && Mp.ConnectionError is { } err) tooltip += $"\n上次錯誤：{ZhTw.Text(err)}";

        SettingsUi.TextColored(color, "●");
        if (SettingsUi.IsItemHovered()) SettingsUi.SetTooltip(tooltip);
    }

    private static void LeaveSession()
    {
        Mp.LeaveSession();
        // Leave() assumes a zone was entered.
        if (Plugin.Game.World.Map.IsInInstance) Plugin.Game.Leave();
    }

    // ---- Messages -------------------------------------------------------------------------

    private static void DrawMessages(ScenarioSelection? selection)
    {
        if (Mp.IsHostConnecting) return;
        if (!Mp.IsHost && !Mp.EverHeardFromHost)
        {
            if (Mp.ConnectionError is { } joinError) SettingsUi.TextColored(WarnColor, $"上次嘗試：{ZhTw.Text(joinError)}");
            return;
        }

        if (!Mp.IsConnected)
        {
            SettingsUi.TextColored(Mp.IsReconnecting ? WarnColor : BadColor, Mp.IsReconnecting
                ? $"正在重新連線到伺服器…（第 {Mp.ReconnectAttempt} 次）"
                : "尚未連上伺服器。");
            if (Mp.ConnectionError is { } err) SettingsUi.TextColored(BadColor, $"上次錯誤：{ZhTw.Text(err)}");
        }

        // Shown with both checksums rather than as a silently rejected Claim.
        if (!Mp.IsHost && Mp.IsVersionMismatched(Mp.Session.HostId))
        {
            SettingsUi.TextColored(WarnColor, "你的插件版本和主持人不同，更新後才能選位。");
            if (SettingsUi.IsItemHovered()) SettingsUi.SetTooltip(Builds("主持人", Mp.Session.Builds.GetValueOrDefault(Mp.Session.HostId)));
        }

        if (Mp.IsHost)
        {
            if (Mp.IsStartCheckPending) SettingsUi.TextColored(CodeColor, "正在確認所有人是否準備好…");
            else if (Mp.StartWaitingOn is { } waitingOn) SettingsUi.TextColored(CodeColor, ZhTw.Text($"Waiting for {waitingOn} to settle before starting..."));
            else if (Mp.StartCheckFailureReason is { } startFail) SettingsUi.TextColored(BadColor, ZhTw.Text(startFail));
            else if (Mp.IsConnected && StartBlockedReason(selection) is { } blocked && !Mp.Session.Started)
            {
                SettingsUi.TextColored(WarnColor, MainWindow.Chinese(blocked));
                if (blocked.StartsWith(ConflictPrefix, StringComparison.Ordinal))
                    foreach (var conflict in selection!.Scenario.SettingsConflicts) SettingsUi.TextColored(WarnColor, $"・{SettingsGrid.Problem(conflict)}");
            }
            else DrawOwnMessages();
        }
        else DrawOwnMessages();
    }

    private static void DrawOwnMessages()
    {
        // What keeps this client out of a run, shown before anyone presses Start; a settle passes by itself.
        if (Mp.IsConnected && !Mp.Session.Started && ZoneControl.StartBlockedReason(out var settling) is { } blocked && settling == null)
            SettingsUi.TextColored(WarnColor, ZhTw.Text($"You cannot start: {blocked}."));
        else if (Mp.RunEndReason is { } runEnd) SettingsUi.TextColored(WarnColor, $"上次練習中止：{ZhTw.Text(runEnd)}");
    }

    internal static string Builds(string who, PeerBuildInfo? theirs)
        => $"你：{PluginBuildInfo.Version}（{PluginBuildInfo.ShortChecksum}）\n{who}：{theirs?.Version ?? "?"}（{theirs?.ShortChecksum ?? "?"}）";

    internal static string? StartBlockedReason(ScenarioSelection? selection)
    {
        if (!Mp.IsConnected) return "Not connected to the server.";
        if (selection is not { Scenario: { SupportsMultiplayer: true } scenario })
            return "Select a multiplayer-supported scenario.";
        if (selection.Strat is null) return "No strat available for the selected scenario/region.";
        var conflicts = scenario.SettingsConflicts;
        if (conflicts.Count > 0) return $"{ConflictPrefix}\n{string.Join("\n", conflicts)}";
        if (Mp.PeerDebugBotRefusal(scenario) is { } debugBot) return $"{debugBot}.";
        if (Mp.Session.ClaimedBy.Values.Any(Mp.IsVersionMismatched))
            return "A player is on a different plugin build -- everyone needs to match.";
        if (Mp.MyClaimedRole == null) return "Take a seat in the Party panel first.";
        // A connected person without a seat would be left behind at Start.
        var seated = Mp.Session.ClaimedBy.Values.ToHashSet();
        if (Mp.Session.Names.Keys.FirstOrDefault(id => !seated.Contains(id)) is var unseated && unseated != Guid.Empty)
            return $"{Mp.Session.NameOf(unseated)} hasn't taken a seat.";
        return null;
    }
}
