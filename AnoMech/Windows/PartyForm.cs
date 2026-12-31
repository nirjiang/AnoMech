using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using AnoMech.NativeUi;
using AnoMech.Scenarios;
using static AnoMech.Windows.MultiplayerForm;

namespace AnoMech.Windows;

// Seats and host moderation for a multiplayer session.
internal sealed class PartyForm
{
    // The player whose menu is unfolded under their name, and the kick or ban waiting for a yes there.
    private Guid? menuFor;
    private bool? confirmBan;

    internal void Draw()
    {
        var mp = Plugin.Multiplayer;
        DrawSeats(mp);
        DrawLobby(mp);
        DrawBanned(mp);

        SettingsUi.Separator();
        // Locked once Started: the choreography only makes sense replayed from a fresh Start.
        var botControlled = mp.DebugBotControlled;
        var noPeerBot = !mp.IsHost && mp.TryResolveScenario() is { } selected && !MultiplayerManager.ReplaysOnPeers(selected);
        // Left free to turn off, so a peer can still clear it once the host picks such a scenario.
        SettingsUi.BeginDisabled(mp.Session.Started || (noPeerBot && !botControlled));
        if (SettingsUi.Checkbox("由 AI 操作自己的角色（除錯）", ref botControlled)) mp.SetDebugBotControlled(botControlled);
        SettingsUi.EndDisabled();
        if (SettingsUi.IsItemHovered())
            SettingsUi.SetTooltip(noPeerBot
                ? "這個場景不能在成員的用戶端使用，請自己操作。主持人的空位仍由模擬隊友補上。"
                : "測試用。由這個位置的模擬隊友 AI 在你的用戶端操作你的角色。戰鬥開始後無法更改。");
        if (noPeerBot && botControlled)
            SettingsUi.TextColored(WarnColor, "請關閉「由 AI 操作自己的角色」，開著時主持人無法開始這個場景。");
#if DEBUG
        RelayUsageForm.Draw(mp);
#endif
    }

    private void DrawSeats(MultiplayerManager mp)
    {
        var myMismatchVsHost = !mp.IsHost && mp.IsVersionMismatched(mp.Session.HostId);
        SettingsUi.BeginGrid();
        for (var i = 0; i < 8; i++)
        {
            var role = (PartyRole)i;
            var claimed = mp.Session.ClaimedBy.TryGetValue(role, out var peerId);
            var mine = claimed && peerId == mp.MyPeerId;
            SettingsUi.GridRow(SettingsGrid.RoleLabel(role));
            if (mine)
            {
                SettingsUi.BeginDisabled(mp.Session.Started);
                SettingsUi.AlignRight();
                if (SettingsUi.Button($"離座##{i}")) mp.ReleaseRole();
                SettingsUi.EndDisabled();
            }
            else if (!claimed)
            {
                SettingsUi.BeginDisabled(mp.Session.Started || myMismatchVsHost);
                SettingsUi.AlignRight();
                if (SettingsUi.Button($"選位##{i}")) mp.ClaimRole(role);
                SettingsUi.EndDisabled();
            }
            else if (mp.IsHost) MenuButton(peerId);

            if (mine || !claimed || mp.IsHost) SettingsUi.SameLine();
            if (!claimed) SettingsUi.TextColored(MutedColor, "模擬隊友");
            else if (mine) SettingsUi.TextUnformatted($"{mp.Session.NameOf(peerId)}（你）");
            else DrawPeerName(mp, peerId);
            if (claimed && !mine && mp.IsHost) DrawPeerMenu(mp, peerId, role);
        }
        SettingsUi.EndGrid();
    }

    // Names has everyone who said Hello, seated or not.
    private void DrawLobby(MultiplayerManager mp)
    {
        var unseated = mp.Session.Names.Keys
            .Where(id => id != mp.MyPeerId && !mp.Session.ClaimedBy.ContainsValue(id))
            .ToList();
        if (unseated.Count == 0) return;
        SettingsUi.Separator();
        SettingsUi.TextDisabled("還沒選位");
        foreach (var id in unseated)
        {
            if (mp.IsHost)
            {
                MenuButton(id);
                SettingsUi.SameLine();
            }
            DrawPeerName(mp, id);
            if (mp.IsHost) DrawPeerMenu(mp, id, null);
        }
    }

    // A ban lasts the session.
    private static void DrawBanned(MultiplayerManager mp)
    {
        if (!mp.IsHost || mp.BannedPeers.Count == 0) return;
        SettingsUi.Separator();
        if (!SettingsUi.CollapsingHeader($"已封鎖（{mp.BannedPeers.Count}）##banned")) return;
        foreach (var (id, name) in mp.BannedPeers.ToList())
        {
            SettingsUi.AlignRight();
            if (SettingsUi.Button($"解除封鎖##{id}")) mp.UnbanPeer(id);
            SettingsUi.SameLine();
            SettingsUi.TextUnformatted(name);
        }
    }

    private static void DrawPeerName(MultiplayerManager mp, Guid peerId)
    {
        // The host doesn't ping itself, so its row tracks time since its last broadcast.
        var isHostRow = peerId == mp.Session.HostId;
        var stale = isHostRow ? mp.IsHostStale : mp.IsPeerStale(peerId);
        if (isHostRow) DrawHostStatusDot(stale, mp.SecondsSinceHostMessage);
        else DrawStatusDot(mp.GetPeerStatus(peerId), stale);
        SettingsUi.SameLine();

        var mismatched = mp.IsVersionMismatched(peerId);
        var name = mp.Session.NameOf(peerId) + (isHostRow ? "（主持人）" : "");
        if (mismatched) SettingsUi.TextColored(WarnColor, $"{name}（版本不同）");
        else if (stale) SettingsUi.TextColored(BadColor, name);
        else SettingsUi.TextUnformatted(name);
        if (mismatched && SettingsUi.IsItemHovered())
            SettingsUi.SetTooltip($"插件版本和你不同，所有人的版本一致才能開始。\n{Builds("對方", mp.Session.Builds.GetValueOrDefault(peerId))}");
    }

    private void MenuButton(Guid peerId)
    {
        SettingsUi.AlignRight();
        if (!SettingsUi.Button($"…##{peerId}")) return;
        menuFor = menuFor == peerId ? null : peerId;
        confirmBan = null;
    }

    private void DrawPeerMenu(MultiplayerManager mp, Guid peerId, PartyRole? seat)
    {
        if (menuFor != peerId) return;
        if (confirmBan is { } ban)
        {
            DrawConfirm(mp, peerId, ban);
            return;
        }
        SettingsUi.BeginDisabled(mp.Session.Started);
        var seats = Enumerable.Range(0, 8).Select(i => SettingsGrid.RoleLabel((PartyRole)i)
            + (mp.Session.ClaimedBy.TryGetValue((PartyRole)i, out var holder) && holder != peerId ? $"（{mp.Session.NameOf(holder)}）" : "")).ToArray();
        var at = seat is { } role ? (int)role : -1;
        SettingsUi.TextDisabled("移到位置");
        SettingsUi.SameLine();
        if (SettingsUi.Combo("##move", ref at, seats, seats.Length))
        {
            mp.AssignRole(peerId, (PartyRole)at);
            menuFor = null;
        }
        if (seat != null && SettingsUi.Button("取消座位##unseat"))
        {
            mp.UnassignRole(peerId);
            menuFor = null;
        }
        SettingsUi.EndDisabled();
        if (seat != null) SettingsUi.SameLine();
        if (SettingsUi.Button("踢出…##kick")) confirmBan = false;
        SettingsUi.SameLine();
        if (SettingsUi.Button("封鎖…##ban")) confirmBan = true;
    }

    private void DrawConfirm(MultiplayerManager mp, Guid peerId, bool ban)
    {
        var who = mp.Session.NameOf(peerId);
        SettingsUi.TextUnformatted(ban ? $"要封鎖 {who} 嗎？" : $"要踢出 {who} 嗎？");
        SettingsUi.TextDisabled(ban ? "解除封鎖前，對方無法再加入這個房間。" : "對方可以用房間代碼再次加入。戰鬥中踢出會結束這次練習。");
        if (SettingsUi.Button(ban ? "確定封鎖##confirm" : "確定踢出##confirm", NativePanel.Danger))
        {
            if (ban) mp.BanPeer(peerId);
            else mp.KickPeer(peerId);
            (menuFor, confirmBan) = (null, null);
        }
        SettingsUi.SameLine();
        if (SettingsUi.Button("取消##cancel")) (menuFor, confirmBan) = (null, null);
    }

    // Time since last broadcast, not latency, so no "fair" band.
    private static void DrawHostStatusDot(bool stale, float secondsSince)
    {
        SettingsUi.TextColored(stale ? BadColor : GoodColor, "●");
        if (SettingsUi.IsItemHovered())
            SettingsUi.SetTooltip(stale
                ? $"已經 {secondsSince:F0} 秒沒有收到主持人的訊息，可能已斷線。"
                : $"主持人，{secondsSince:F0} 秒前有訊息。");
    }

    // Grey for "no number yet", so the dot never reads as a suspicious 0ms.
    private static void DrawStatusDot(PeerStatusEntry? status, bool stale)
    {
        Vector4 color;
        string tooltip;
        if (stale)
        {
            color = BadColor;
            tooltip = "已經一段時間沒有收到訊息，可能已斷線。";
        }
        else if (status is not { } s)
        {
            color = MutedColor;
            tooltip = "已連線，正在等待狀態更新…";
        }
        else if (s.LatencyMs is not { } ms)
        {
            color = MutedColor;
            tooltip = "已連線，正在測量延遲…";
        }
        else
        {
            color = ms < 100f ? GoodColor : ms <= 300f ? FairColor : BadColor;
            tooltip = $"延遲：{ms:F0} 毫秒（{(ms < 100f ? "良好" : ms <= 300f ? "普通" : "不佳")}）";
        }
        if (status is { } shown) tooltip += $"\n上次訊息：{shown.SecondsSinceLastSeen:F0} 秒前";

        SettingsUi.TextColored(color, "●");
        if (SettingsUi.IsItemHovered()) SettingsUi.SetTooltip(tooltip);
    }
}
