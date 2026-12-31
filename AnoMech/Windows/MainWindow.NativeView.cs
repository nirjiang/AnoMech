using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Localization;
using AnoMech.NativeUi;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Umad;
using Dalamud.Bindings.ImGui;
using Presets = AnoMech.Core.Game.WaymarkPresets;
using SessionMode = AnoMech.Core.Game.SessionMode;
using SessionStatus = AnoMech.Core.Game.SessionStatus;

namespace AnoMech.Windows;

public unsafe partial class MainWindow : IPracticeView
{
    private static readonly string NativeVersion = Assembly.GetExecutingAssembly().GetName().Version!.ToString();
    private const string SetLock = "連續練習進行中，結束後才能更改。";
    private const string SessionLock = "多人連線中無法使用。";
    private const string GuestLock = "多人連線中由主持人決定。";
    private const string RunLock = "戰鬥進行中無法更改。";
    private const string InnLock = "請先進入旅館房間。";

    private IReadOnlyList<MenuZone>? nativeZones;
    private (IZone? Zone, bool Japan) nativeZonesFor;
    private (string? Group, int Index)[] nativeStrats = [];
    private string[] nativeStratLabels = [];
    private (IScenario? Scenario, bool Japan) nativeStratsFor;
    private string[] nativeWaymarks = [];
    private (IZone? Zone, bool Zenith) nativeWaymarksFor;

    bool IPracticeView.IssuesOpen
    {
        get => ShowPracticeIssues && !InSession;
        set => ShowPracticeIssues = value;
    }

    private readonly MultiplayerForm multiplayerForm;
    private readonly PartyForm partyForm;
    private bool customSetRequested;
    private bool partyHidden;
    private bool multiplayerRequested;

    bool IPracticeView.CustomSetOpen
    {
        get => customSetRequested && !InSession;
        set => customSetRequested = value;
    }

    bool IPracticeView.PartyOpen
    {
        get => !partyHidden && InSession;
        set => partyHidden = !value;
    }

    bool IPracticeView.MultiplayerOpen
    {
        get => multiplayerRequested;
        set => multiplayerRequested = value;
    }

    long? IPracticeView.RaiseOffer => Plugin.Multiplayer.LocalRaiseOffer()?.Id;

    bool IPracticeView.StaysOpen => Plugin.Game.World.Map.IsInInstance;

    void IPracticeView.Follow()
    {
        FollowHostScenario();
#if DEBUG
        if (InSession) Plugin.Game.EventTimeScale = 1f;
#endif
        multiplayerForm.Follow(ref multiplayerRequested);
    }

    PracticeViewState IPracticeView.Read()
    {
        var game = Plugin.Game;
        var practice = Plugin.Practice;
        var multiplayer = Plugin.Multiplayer;
        var inSession = InSession;
        var guest = IsGuest;
        var inInstance = game.World.Map.IsInInstance;
        var runLocked = inSession && multiplayer.Session.Started;
        if (inSession) practice.AutoRestart = false;
        if (_selectedScenario != null) ReconcileSetup(inSession, guest);

        var setLock = practice.InSet ? SetLock : null;
        var state = new PracticeViewState
        {
            Version = NativeVersion,
            Zones = NativeZones(inInstance ? _selectedScenario?.Phase.Zone : null),
            MenuLock = guest ? GuestLock : runLocked ? RunLock : setLock,
            InSession = inSession,
            CanClose = !inInstance,
            CanCollapse = !inInstance || RunActive,
            RunActive = RunActive,
            RunSettled = game.Status >= SessionStatus.Frozen,
            AutoCollapse = Plugin.Config.AutoCollapseWhileRunning,
            HasMultiplayer = inSession || CanOpenMultiplayer,
#if DEBUG
            // In a session MultiplayerManager owns DebugBotControl.Enabled per run; solo nothing else writes it.
            BotControls = inSession ? multiplayer.DebugBotControlled : DebugBotControl.Enabled,
            BotControlsLock = runLocked ? RunLock : setLock,
            Speed = MathF.Abs(game.EventTimeScale - MathF.Round(game.EventTimeScale)) < 0.01f ? (int)MathF.Round(game.EventTimeScale) : 0,
            SpeedLock = inSession ? SessionLock : setLock,
#endif
        };
        if (_selectedScenario is not { } scenario) return state;

        ReadNativeStrats(scenario);
        ReadNativeWaymarks(scenario);
        var primary = scenarioRegions.Primary(scenario);
        var (status, statusColor) = RunStatus(game);
        var (startLabel, startLock) = NativeStart(inSession);
        var issues = game.LastRun?.Issues ?? [];
        return WithSeed(state with
        {
            Selected = NativeItem(primary, umadJapan),
            ZoneName = umadJapan ? UmadMenu.JapanTitle : scenario.Phase.Zone.Name,
            Title = NativeTitle(primary),
            Description = primary.Phase.Zone is FruZone ? FruEntry(primary).Tooltip : NeedsBlackHoleNote(scenario) ? BlackHoleNote : null,
            RunIssues = issues,
            RunIssueCount = issues.Count,
            Streak = practice.Streak,
            Status = Chinese(status),
            StatusColor = statusColor,
            Roles = inSession ? [] : JapanRoles,
            Role = _roleOverride is { } role ? (int)role + 1 : 0,
            RoleLock = setLock,
            Strats = nativeStratLabels,
            Strat = Array.FindIndex(nativeStrats, strat => strat.Index == _selectedStrat && strat.Group == _selectedStratGroup),
            StratLock = guest ? GuestLock : runLocked ? RunLock : setLock,
            Waymarks = nativeWaymarks,
            Waymark = nativeWaymarksFor.Zenith ? 0 : guest ? HostWaymark : _selectedWaymark,
            WaymarkLock = guest ? GuestLock : runLocked ? RunLock : setLock,
            GodMode = !inSession && Plugin.Config.KeepGoingAfterHits,
            IssueCount = game.PracticeIssues.Count,
            AutoRestart = practice.AutoRestart,
            OptionsLock = inSession ? SessionLock : null,
            AutoRestartLock = inSession ? SessionLock : setLock,
            HasSolo = !inSession && scenario.SupportsSolo,
            Solo = SoloSelected,
            SoloLock = RunLive(game) ? "請先停止練習再切換模式。" : null,
            SetProgress = !inSession && practice.InSet ? $"連續練習 {practice.SetIndex + 1} / {practice.SetCount}" : null,
            CanStopSet = !RunLive(game),
            SetMessage = inSession || practice.InSet || practice.SetMessage is not { } message ? null : ZhTw.Text(message),
            StartLabel = startLabel,
            StartLock = startLock,
            StopLabel = (inSession ? RunActive : RunLive(game)) ? "停止" : !inInstance ? null : inSession ? "返回旅館" : "離開",
        }, scenario);
    }

    void IPracticeView.Select(MenuItem item)
        => SelectScenario(scenarioRegions.Resolve(item.Scenario, _stratGroupMemory.GetValueOrDefault(item.Scenario)), japan: item.Japan);

    void IPracticeView.SelectRole(int index) => _roleOverride = index == 0 ? null : (PartyRole)(index - 1);

    void IPracticeView.SelectStrat(int index)
    {
        var (group, strat) = nativeStrats[index];
        if (group != null && group != _selectedStratGroup) SelectRegion(group);
        _selectedStrat = strat;
    }

    void IPracticeView.SelectWaymark(int index) => SelectWaymark(index);

    void IPracticeView.SetGodMode(bool on)
    {
        Plugin.Config.KeepGoingAfterHits = on;
        Plugin.Config.Save();
    }

    void IPracticeView.ToggleIssues() => ShowPracticeIssues = !ShowPracticeIssues;

    void IPracticeView.SetAutoRestart(bool on) => Plugin.Practice.AutoRestart = on;

    void IPracticeView.SetSolo(bool on) => _soloMode = on;

    void IPracticeView.StopSet() => plugin.Runs.Reset();

    void IPracticeView.SetSeed(string text) => _seedText = text;

    void IPracticeView.PasteSeed()
    {
        if (int.TryParse(ImGui.GetClipboardText().Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seed))
            _seedText = seed.ToString(CultureInfo.InvariantCulture);
    }

    void IPracticeView.ClearSeed() => _seedText = "";

    void IPracticeView.ReuseSeed() => _seedText = LastSeedText;

    void IPracticeView.CopySeed() => ImGui.SetClipboardText(LastSeedText);

    void IPracticeView.OpenSettings() => plugin.ToggleConfigUi();

    void IPracticeView.ToggleScenarioSettings() => plugin.ToggleScenarioSettings();

    IScenario? IPracticeView.SelectedScenario => _selectedScenario;

    string IPracticeView.ScenarioTitle => _selectedScenario is { } scenario ? NativeTitle(scenarioRegions.Primary(scenario)) : "";

    void IPracticeView.DrawScenarioSettings() => ScenarioSettings.Draw(_selectedScenario, InSession);

    void IPracticeView.DrawCustomSet() => CustomSetForm.Draw(Selection, plugin.Runs);

    void IPracticeView.DrawParty() => partyForm.Draw();

    void IPracticeView.DrawMultiplayer() => multiplayerForm.Draw(Selection);

    void IPracticeView.DrawRaiseOffer() => RaiseOfferForm.Draw();

    void IPracticeView.ToggleCustomSet() => customSetRequested ^= true;

    void IPracticeView.ToggleMultiplayer() => multiplayerRequested ^= true;

#if DEBUG
    void IPracticeView.SetBotControls(bool on)
    {
        if (InSession) Plugin.Multiplayer.SetDebugBotControlled(on);
        else DebugBotControl.Enabled = on;
    }

    void IPracticeView.SetSpeed(int speed) => Plugin.Game.EventTimeScale = speed;

    void IPracticeView.ToggleDebugTools() => plugin.ToggleDebugTools();
#endif

    void IPracticeView.Start()
    {
        if (InSession) Plugin.Multiplayer.StartScenario(Selection);
        else plugin.Runs.Start(Selection, SoloSelected);
    }

    void IPracticeView.StopOrLeave()
    {
        if (InSession ? RunActive : RunLive(Plugin.Game)) plugin.Runs.Reset();
        else plugin.Runs.Leave();
    }

    private (string Label, string? Lock) NativeStart(bool inSession)
    {
        if (inSession)
        {
            var multiplayer = Plugin.Multiplayer;
            if (!multiplayer.IsHost) return ("等待主持人開始", Natives.Zone.IsInInn() ? GuestLock : InnLock);
            var waiting = multiplayer.StartWaitingOn != null || multiplayer.IsStartCheckPending;
            return (waiting ? "等待開始…" : "開始", RunActive ? RunLock : Chinese(MultiplayerForm.StartBlockedReason(Selection)));
        }
        var restart = Plugin.Game.ActiveScenario is { } active && active == _selectedScenario;
        return (plugin.Runs.StartWaitingOn != null ? "等待開始…" : restart ? "重新開始" : "開始",
            Plugin.Practice.InSet ? SetLock : Chinese(plugin.Runs.StartRefusal(Selection, SoloSelected)));
    }

    private FruMenuGroup.Entry FruEntry(IScenario primary) => fruGroups.SelectMany(group => group.Entries).Single(entry => entry.Scenario == primary);

    private MenuItem NativeItem(IScenario primary, bool japan)
        => primary.Phase.Zone is FruZone && FruEntry(primary) is var entry
            ? new(primary, entry.Label, japan, entry.Tooltip)
            : new(primary, UmadMenu.Label(primary, japan), japan);

    private string NativeTitle(IScenario primary)
    {
        if (primary.Phase.Zone is not FruZone) return UmadMenu.Label(primary, umadJapan);
        var entry = FruEntry(primary);
        var label = ZhTw.Text(entry.Label);
        return entry.Title == entry.Label ? label : $"{ZhTw.Text(primary.Phase.Name)} {label}";
    }

    private PracticeViewState WithSeed(PracticeViewState state, IScenario scenario)
    {
        if (!SeedApplies(scenario)) return state;
        state = state with { SeedLock = Plugin.Practice.InSet ? SetLock : null };
        // A run Start has rolled, not the world's seed from before any run; a guest's run is the host's.
        if (Plugin.Game.LastRun is not { StartedAt: { } startedAt } last) return state with { Seed = _seedText, LastSeed = "上次種子：尚未練習" };
        var peer = last.Mode == SessionMode.Peer;
        return state with
        {
            Seed = _seedText,
            LastSeed = peer ? $"第 {last.RunNumber} 次由主持人開始，種子在主持人的記錄檔" : $"上次 {last.Seed}（第 {last.RunNumber} 次，{startedAt:HH:mm:ss}）",
            CanReuseSeed = !peer,
            LastResult = last.Result is { } result ? $"結果（{last.ResultAt:HH:mm:ss}）：{ZhTw.Text(result)}"
                : last.Ended && last.Scenario is IDutyScenario ? "已結束，沒有結果"
                : $"狀態：{ZhTw.Text(last.Status.ToString())}{(last.Ended ? "（已結束）" : "")}",
        };
    }

    private IReadOnlyList<MenuZone> NativeZones(IZone? locked)
    {
        if (nativeZones != null && nativeZonesFor == (locked, locked != null && umadJapan)) return nativeZones;
        nativeZonesFor = (locked, locked != null && umadJapan);
        var zones = new List<MenuZone>();
        if (locked != null) zones.Add(NativeZone(locked, umadJapan));
        else
            foreach (var zone in Plugin.Game.Catalog.Zones)
            {
                if (zone is UmadZone) zones.Add(NativeZone(zone, true));
                zones.Add(NativeZone(zone, false));
            }
        return nativeZones = zones;
    }

    private MenuZone NativeZone(IZone zone, bool japan)
    {
        if (zone is FruZone)
            return new MenuZone(zone.Name, fruGroups.Select(group => new MenuGroup(group.Name,
                group.Entries.Select(entry => NativeItem(entry.Scenario, false)).ToArray())).ToArray());
        var listed = japan ? japanEntries : regularEntries;
        var items = Plugin.Game.Catalog.PhasesOf(zone).SelectMany(scenarioRegions.ScenariosOf).Where(listed.Contains)
            .Select(scenario => NativeItem(scenario, japan)).ToArray();
        return new MenuZone(japan ? UmadMenu.JapanTitle : zone.Name, [new MenuGroup(null, items)]);
    }

    // The region buttons and the strategy list as one list: every strat of every region.
    private void ReadNativeStrats(IScenario scenario)
    {
        var primary = scenarioRegions.Primary(scenario);
        if (nativeStratsFor == (primary, umadJapan)) return;
        nativeStratsFor = (primary, umadJapan);
        var groups = StratGroups(scenario);
        var strats = groups.Count == 0
            ? scenario.AiStrats.Select((strat, index) => (Group: (string?)null, Index: index, strat.Name)).ToArray()
            : groups.SelectMany(group =>
            {
                var member = scenarioRegions.Resolve(scenario, group);
                return member.AiStrats.Select((strat, index) => (Strat: strat, Index: index))
                    .Where(entry => scenarioRegions.Region(member, entry.Strat) == group)
                    .Select(entry => (Group: (string?)group, entry.Index,
                        Name: groups.Count == 1 || entry.Strat.Name.StartsWith(group, StringComparison.Ordinal) ? entry.Strat.Name : $"{group} · {entry.Strat.Name}"));
            }).ToArray();
        if (groups.Count == 0 && strats.Length <= 1) strats = [];
        nativeStrats = strats.Select(strat => (strat.Group, strat.Index)).ToArray();
        nativeStratLabels = strats.Select(strat => strat.Name).ToArray();
    }

    private void ReadNativeWaymarks(IScenario scenario)
    {
        var zone = scenario.Phase.Zone;
        var zenith = Presets.UsesZenithOnly(scenario, _selectedStratGroup);
        if (nativeWaymarksFor == (zone, zenith)) return;
        nativeWaymarksFor = (zone, zenith);
        nativeWaymarks = zenith ? [ZhTw.Text(Presets.Zenith.Name)]
            : HasWaymarkChoice(scenario) ? zone.WaymarkPresets.Select(preset => ZhTw.Text(preset.Name)).ToArray()
            : [];
    }

    // Texts written in English at their source. Only what the shared table leaves out is added here.
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
    internal static string? Chinese(string? text) => text switch
    {
        null => null,
        "Idle" => "待命",
        "Practice failed" => "練習失敗",
        "Practice cleared with mistakes" => "練習完成但有失誤",
        "Practice cleared" => "練習成功",
        "Cleared with mistakes" => "完成但有失誤",
        "Cleared" => "成功",
        "Stopped" => "已停止",
        "Running with mistakes" => "進行中（有失誤）",
        _ when text.StartsWith(MultiplayerForm.ConflictPrefix, StringComparison.Ordinal) => "機制設定互相衝突，請到「機制設定」修正。",
        _ => ZhTw.Text(text),
    };
}
