using System;
using AnoMech.Localization;
using AnoMech.NativeUi;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru.P1ToP5;
using AnoMech.Scenarios.Fru.P4CrystallizeTime;

namespace AnoMech.Windows;

// What the settings window shows for the selected scenario, solo and in a session.
internal static class ScenarioSettings
{
    private const string SetLock = "連續練習進行中，結束後才能更改。";
    private const string RunLock = "戰鬥進行中無法更改，結束後再改，下次開始時生效。";

    internal static void Draw(IScenario? scenario, bool inSession)
    {
        if (scenario == null) SettingsUi.TextDisabled("先在練習面板選擇練習項目，這裡會列出它的設定。");
        else if (inSession) DrawForSession(scenario);
        else
        {
            var locked = Plugin.Practice.InSet;
            if (locked) SettingsUi.TextDisabled(SetLock);
            SettingsUi.BeginDisabled(locked);
            scenario.DrawSettings();
            scenario.DrawMultiplayerSettings();
            SettingsUi.EndDisabled();
        }
    }

    // The host edits the scenario as in solo play; everyone else sees what the host forced.
    private static void DrawForSession(IScenario scenario)
    {
        var mp = Plugin.Multiplayer;
        if (!mp.IsHost)
        {
            var lines = mp.Session.ScenarioSettings;
            SettingsUi.TextDisabled(lines.Count == 0 ? "由主持人設定，目前全部隨機。" : "由主持人設定：");
            foreach (var line in lines) SettingsUi.TextWrapped($"・{Summary(line)}");
            if (scenario is FruP1ToP5Scenario)
                foreach (var line in FruP4CrystallizeTimeJpAi.AssignmentPolicy) SettingsUi.TextWrapped(ZhTw.Text(line));
            return;
        }
        if (!scenario.SupportsMultiplayer)
        {
            SettingsUi.TextDisabled("這個場景不支援多人練習。");
            return;
        }
        var started = mp.Session.Started;
        if (started) SettingsUi.TextDisabled(RunLock);
        SettingsUi.BeginDisabled(started);
        scenario.DrawSettings();
        if (scenario.HasPerPlayerSettings) DrawPerPlayer(scenario);
        SettingsUi.EndDisabled();
        scenario.DrawMultiplayerSettings();
    }

    // The mechanic a given player carries (a number, an Accretion, a tether) is a different
    // question from the fight-wide rolls, so it folds away.
    private static void DrawPerPlayer(IScenario scenario)
    {
        if (!SettingsUi.CollapsingHeader("為每位玩家指定機制")) return;
        SettingsUi.TextDisabled(PerRole.SeatsActive
            ? "先選位置，再選那位玩家要拿到什麼。留在「隨機」的人照原本的方式抽選。"
            : "只設定你自己。留在「隨機」的項目照原本的方式抽選。");
        scenario.DrawPerPlayerSettings();
    }

    // The host's "Label: value" lines arrive in English.
    private static string Summary(string line)
    {
        var colon = line.IndexOf(": ", StringComparison.Ordinal);
        return colon < 0 ? ZhTw.Text(line) : $"{SettingsGrid.Word(line[..colon])}：{SettingsGrid.Values(line[(colon + 2)..])}";
    }
}
