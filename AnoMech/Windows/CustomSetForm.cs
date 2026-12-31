using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Localization;
using AnoMech.NativeUi;
using AnoMech.Scenarios;

namespace AnoMech.Windows;

// The list of practices a set plays in order, and what adds to it.
internal static class CustomSetForm
{
    internal static void Draw(ScenarioSelection? selection, RunController runs)
    {
        var list = Plugin.Config.CustomSet;
        var practice = Plugin.Practice;
        var game = Plugin.Game;
        var steps = list.Select(entry => entry.Resolve(game.Catalog)).ToArray();
        var first = steps.FirstOrDefault();
        var zone = first?.Scenario.Phase.Zone;
        var different = zone != null && selection != null && zone != selection.Scenario.Phase.Zone;
        SettingsUi.TextWrapped("從左側選擇同一副本的練習，設定打法和職責後加入。可重複加入同一段。");
        SettingsUi.BeginDisabled(practice.InSet || different || selection == null);
        var add = SettingsUi.Button("＋ 加入目前練習");
        SettingsUi.EndDisabled();
        SettingsUi.SameLine();
        if (practice.InSet)
        {
            if (SettingsUi.Button("停止連續練習")) runs.Reset();
        }
        else
        {
            string? reason = list.Count == 0 ? "請先加入練習。"
                : steps.Any(s => s == null) ? "有練習或打法已失效，請移除後重新加入。"
                : steps.Any(s => s!.Scenario.Phase.Zone != zone) ? "請選擇同一副本的練習。"
                : game.Zone != null && game.Zone != zone ? "請先離開目前副本。"
                : steps.Any(s => s!.Scenario.SettingsConflicts.Count > 0) ? "請先修正機制設定衝突。"
                : Plugin.Multiplayer.IsConnected ? "請先離開多人連線。"
                : MainWindow.Chinese(runs.StartRefusal(new ScenarioSelection(first!.Scenario, first.SelectedAi, first.SelectedWaymark, null, null), false));
            SettingsUi.BeginDisabled(reason != null);
            if (SettingsUi.Button("開始連續練習", NativePanel.Accent)) runs.StartSet(steps.Cast<RunScenarioParams>().ToArray());
            SettingsUi.EndDisabled();
            if (reason != null) SettingsUi.TextWrapped(reason);
            else if (different) SettingsUi.TextWrapped("目前選擇的練習屬於其他副本。");
        }
        SettingsUi.Separator();
        SettingsUi.TextUnformatted($"播放順序（{list.Count}）");
        int remove = -1, swap = -1;
        SettingsUi.BeginDisabled(practice.InSet);
        for (var i = 0; i < list.Count; ++i)
        {
            var item = list[i];
            var label = steps[i] is { } step ? ZhTw.Text(item.Label(step.Scenario)) : $"失效：{item.Scenario}";
            var now = practice.InSet && practice.SetIndex == i ? "▶ " : "";
            SettingsUi.TextWrapped($"{now}{i + 1}. {label}");
            SettingsUi.TextDisabled($"{item.Region} {item.Strategy}  ·  {(item.Role is { } role ? MainWindow.SetRoleLabel(role) : "自動")}".TrimStart());
            SettingsUi.BeginDisabled(i == 0);
            if (SettingsUi.Button($"上移##{i}")) swap = i - 1;
            SettingsUi.EndDisabled();
            SettingsUi.SameLine();
            SettingsUi.BeginDisabled(i == list.Count - 1);
            if (SettingsUi.Button($"下移##{i}")) swap = i;
            SettingsUi.EndDisabled();
            SettingsUi.SameLine();
            if (SettingsUi.Button($"移除##{i}")) remove = i;
            if (i < list.Count - 1) SettingsUi.Separator();
        }
        SettingsUi.EndDisabled();
        if (add && selection != null) list.Add(CustomSetEntry.Capture(selection));
        else if (remove >= 0) list.RemoveAt(remove);
        else if (swap >= 0) (list[swap], list[swap + 1]) = (list[swap + 1], list[swap]);
        else return;
        Plugin.Config.Save();
    }
}
