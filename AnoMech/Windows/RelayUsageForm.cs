#if DEBUG
using System;
using System.Numerics;
using AnoMech.Multiplayer;
using AnoMech.NativeUi;

namespace AnoMech.Windows;

// What this client is spending against the relay's per-connection caps, plus the traffic either
// way. The relay enforces these; the plugin only reports them.
internal static class RelayUsageForm
{
    internal static void Draw(MultiplayerManager mp)
    {
        if (!SettingsUi.CollapsingHeader("中繼伺服器用量（除錯）")) return;
        RelayStats.ObservePeers(mp.Session.Names.Count);
        var s = RelayStats.Current;

        SettingsUi.BeginGrid();
        Row("項目", "目前／上限", "本次最高", MultiplayerForm.MutedColor);
        Capped("每秒訊息數", s.MessagesPerSecond, RelayStats.MaxMessagesPerSecond, s.MaxMessagesPerSecond, v => v.ToString());
        Capped("每秒送出", s.SentBytesPerSecond, RelayStats.MaxBytesPerSecond, s.MaxSentBytesPerSecond, Bytes);
        Capped("單則訊息大小", s.LastMessageBytes, RelayStats.MaxMessageBytes, s.LargestMessageBytes, Bytes);
        Capped("房間人數", s.Peers, RelayStats.MaxPeersPerSession, s.MaxPeers, v => v.ToString());
        Row("每秒接收", Bytes(s.ReceivedBytesPerSecond), Bytes(s.MaxReceivedBytesPerSecond), NativePanel.Ink);
        Row("送出總量", Bytes(s.TotalSentBytes), "", NativePanel.Ink);
        Row("接收總量", Bytes(s.TotalReceivedBytes), "", NativePanel.Ink);
        SettingsUi.EndGrid();
        SettingsUi.TextDisabled("上限是中繼伺服器的預設值，用其他參數啟動的伺服器會不同。");
    }

    private static void Row(string label, string now, string max, Vector4 color)
    {
        SettingsUi.GridRow(label);
        SettingsUi.AlignRight();
        SettingsUi.TextUnformatted(max);
        SettingsUi.SameLine();
        SettingsUi.TextColored(color, now);
    }

    // Amber past half the cap (the relay's own [NEAR-LIMIT] point), red at it.
    private static void Capped(string label, long now, long cap, long max, Func<long, string> format)
    {
        var fraction = cap <= 0 ? 0d : (double)now / cap;
        Row(label, $"{format(now)} / {format(cap)}", format(max),
            fraction >= 1d ? MultiplayerForm.BadColor : fraction >= 0.5d ? MultiplayerForm.CodeColor : new Vector4(0.8f, 0.8f, 0.8f, 1f));
    }

    private static string Bytes(long value)
        => value >= 1024 * 1024 ? $"{value / (1024f * 1024f):F2} MB"
            : value >= 1024 ? $"{value / 1024f:F1} KB"
            : $"{value} B";
}
#endif
