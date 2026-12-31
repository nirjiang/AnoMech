using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Localization;
using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios;

// Two-column "Label : options" layout for scenario config panels. Every option group
// in the second column starts at the same x. See TopP5DeltaSettingsWindow for the canonical usage.
internal static class SettingsGrid
{
    public static bool Begin(string id)
    {
        ImGui.BeginGrid();
        return true;
    }

    // The least a combo takes; it widens to its longest option.
    public static void ItemWidth(float width) => ImGui.NextItemWidth(width);

    private static readonly string[] RoleLabels = ["MT", "OT", "H1", "H2", "M1", "M2", "R1", "R2"];

    public static string RoleLabel(PartyRole role) => RoleLabels[(int)role];

    // A divider inside the grid: the rows below it are a different kind of setting. Used to
    // split a panel's fight-wide rolls from its per-player ones.
    public static void Section(string label, string? tooltip = null)
    {
        ImGui.GridSection(label);
        if (tooltip != null && ImGui.IsItemHovered()) ImGui.SetTooltip(tooltip);
    }

    // For a panel with no per-player rows at all. Only worth saying while hosting, where the
    // host would otherwise go looking for a seat picker that isn't there.
    public static void FightOnlyNote()
    {
        if (!PerRole.SeatsActive) return;
        Section("全場共用", "這個場景的每項設定都是全員共用的同一次抽選。");
    }

    // Who the per-player rows below are editing. Every seat keeps its own values, so this only
    // chooses which one is on screen. Drawn while hosting a session, where the eight seats are
    // real and claimed; solo has a single player whose seat follows their job, so the rows just
    // say "you". Returns the seat to edit.
    public static PartyRole SeatRow(string id, PartyRole current)
    {
        var mp = Plugin.Multiplayer;
        if (!PerRole.SeatsActive || mp == null) return current;
        Row("正在設定");
        var labels = new string[8];
        for (var i = 0; i < 8; i++)
        {
            var role = (PartyRole)i;
            var seat = mp.Session.ClaimedBy.TryGetValue(role, out var peerId)
                ? peerId == mp.MyPeerId ? "你" : mp.Session.NameOf(peerId)
                : "模擬隊友";
            labels[i] = $"{RoleLabel(role)} — {seat}";
        }
        var idx = (int)current;
        ItemWidth(220);
        if (ImGui.Combo(id, ref idx, labels, labels.Length) && idx is >= 0 and < 8)
            current = (PartyRole)idx;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("下面的項目屬於哪個位置。每個位置各自保留設定，留在「隨機」的人照原本的方式抽選。");
        return current;
    }

    // Read-only recap of every seat a per-player setting is forced for, so the host can see the
    // whole assignment without clicking through eight seats.
    public static void ForcedRecapRow(string label, IPerRoleSetting setting)
    {
        if (!PerRole.SeatsActive || setting.Describe() is not { } text) return;
        Row(label);
        ImGui.TextDisabled(Values(text));
    }

    // Combinations the fight can't produce, shown while the host is still editing rather than
    // left for the run to drop and log. Drawn at the bottom of the panel, after End().
    public static void ConflictRows(SettingsConflicts conflicts)
    {
        if (!conflicts.Any) return;
        foreach (var problem in conflicts.Problems)
            ImGui.TextColored(new Vector4(1f, 0.45f, 0.35f, 1f), $"無法成立：{Problem(problem)}");
    }

    // "MT Yes, OT No": each value is looked up without its seat.
    internal static string Values(string text) => string.Join("、", text.Split(", ").Select(part =>
        Array.Find(RoleLabels, role => part.StartsWith($"{role} ", StringComparison.Ordinal)) is { } seat
            ? $"{seat} {Word(part[(seat.Length + 1)..])}" : Word(part)));

    // A setting's name or value. These few are also the names of actions and statuses, which stay as
    // they are everywhere else, so the shared table can't hold them.
    internal static string Word(string text) => text switch
    {
        "Fire" => "火",
        "Aero" => "風",
        "Headwind" => "逆風",
        "Tailwind" => "順風",
        "Bait" => "誘導",
        "Tether" => "連線",
        "Assignment" => "分工",
        "Order" => "順序",
        "Rotation" => "旋轉",
        _ => ZhTw.Text(text),
    };

    // "MT, OT all want ...": the sentence is looked up without the seats it starts with.
    internal static string Problem(string text)
    {
        var words = text.Split(' ');
        var seats = words.TakeWhile(word => RoleLabels.Contains(word.TrimEnd(','))).ToArray();
        return seats.Length == 0 ? ZhTw.Text(text) : $"{string.Join(' ', seats)} {ZhTw.Text(string.Join(' ', words.Skip(seats.Length)))}";
    }

    // Begin a new option row: the widgets after it are its options.
    public static void Row(string label) => ImGui.GridRow(label);

    // A per-player row. Solo it is one of the scenario panel's own rows, so it starts with a
    // capital; with seats it reads after the seat picker.
    public static void PlayerRow(string label) =>
        Row(PerRole.SeatsActive ? label : char.ToUpperInvariant(label[0]) + label[1..]);

    public static void End() => ImGui.EndGrid();
}
