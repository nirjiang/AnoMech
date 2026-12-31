using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using AnoMech.Core.Map;
using AnoMech.Core;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using SessionStatus = AnoMech.Core.Game.SessionStatus;
using PracticeLoop = AnoMech.Core.Game.PracticeLoop;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.P1ToP5;
using AnoMech.Scenarios.Umad;
using Presets = AnoMech.Core.Game.WaymarkPresets;
using static AnoMech.Core.Game.Game;
using AnoMech.Core.Native.Implementations;

namespace AnoMech.Windows;

// What the windows show and change: the selection for the next run, and the run's state. Drawing is the NativeUi panels'.
public unsafe partial class MainWindow : IDisposable
{
    private static readonly Vector4 RunningColor = new(0.35f, 0.85f, 0.45f, 1f);
    private static readonly Vector4 MistakeColor = new(1f, 0.65f, 0.25f, 1f);
    private static readonly Vector4 FailedColor = new(1f, 0.38f, 0.35f, 1f);

    private readonly Plugin plugin;
    private bool umadJapan;
    private readonly HashSet<IScenario> japanEntries = Plugin.Game.Catalog.Scenarios.Where(s => UmadMenu.Includes(s, true)).ToHashSet();
    private readonly HashSet<IScenario> regularEntries = Plugin.Game.Catalog.Scenarios.Where(s => UmadMenu.Includes(s, false)).ToHashSet();
    private int EffectiveWaymark => _selectedScenario is { } scenario && Presets.UsesZenithOnly(scenario, _selectedStratGroup)
        ? scenario.Phase.Zone.WaymarkPresets.ToList().IndexOf(Presets.Zenith)
        : _selectedWaymark;
    private readonly ScenarioRegionMenu scenarioRegions;
    private readonly FruMenuGroup[] fruGroups;
    internal IScenario? SelectedScenario => _selectedScenario;
    private IScenario? _selectedScenario;

    internal ScenarioSelection? Selection => _selectedScenario is { } scenario
        ? new ScenarioSelection(scenario, HasStartableStrat() ? _selectedStrat : null, EffectiveWaymark, SelectedSeed, _roleOverride)
        : null;

    private PartyRole? _roleOverride;
    private bool _soloMode;

    // Index into the selected scenario's AiStrats; reset to the first strat whenever the
    // selected scenario changes. -1 when a grouped scenario's selected region has no strats
    // (Start is then gated off).
    private int _selectedStrat;

    // Index into the selected zone's WaymarkPresets. Remembered per zone so switching between
    // scenarios in the same encounter keeps the chosen layout.
    private int _selectedWaymark;
    private readonly Dictionary<IZone, int> _waymarkMemory = new();

    // Seed for the next Start: empty rolls a fresh one each time, a number replays it every time. A
    // release build offers it for the whole FRU duty only.
    private int? SelectedSeed => SeedApplies(_selectedScenario)
        && int.TryParse(_seedText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seed) ? seed : null;
    private string _seedText = "";
#if DEBUG
    private static bool SeedApplies(IScenario? scenario) => true;
#else
    private static bool SeedApplies(IScenario? scenario) => scenario is FruP1ToP5Scenario;
#endif

    // The region/group label currently selected in the strat picker, for scenarios that
    // declare StratGroups. Null until a grouped scenario is drawn (then it snaps to the
    // first group); stays null for ungrouped scenarios. Filters AiStrats under the buttons.
    private string? _selectedStratGroup;

    // The last region picked per grouped scenario, restored on a switch back to it.
    private readonly Dictionary<IScenario, string> _stratGroupMemory = new();

    public MainWindow(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.Practice.SetStepStarted += FollowSet;
        multiplayerForm = new MultiplayerForm(plugin.OpenSettings, () => partyHidden ^= true);
        partyForm = new PartyForm();
        scenarioRegions = new ScenarioRegionMenu(Plugin.Game.Catalog);
        fruGroups = FruMenuGroup.Create(Plugin.Game.Catalog);
        RestoreSelectedScenario();
    }

    private void FollowSet(Core.Game.RunScenarioParams step)
    {
        var group = step.SelectedAi is int index ? scenarioRegions.Region(step.Scenario, step.Scenario.AiStrats[index]) : null;
        SelectScenario(step.Scenario, persist: false, japan: group == "JP");
        _selectedStratGroup = group;
        _selectedStrat = step.SelectedAi ?? 0;
        _roleOverride = (step.Party as Core.Game.Party.LocalPartyProvider)?.RoleOverride;
        if (!Presets.UsesZenithOnly(step.Scenario, group)) _selectedWaymark = step.SelectedWaymark;
    }

    public void Dispose()
    {
        Plugin.Practice.SetStepStarted -= FollowSet;
    }

    // In a session the run counts from the start handshake, before Game has one.
    private bool RunActive => Plugin.Multiplayer.SessionCode != null ? Plugin.Multiplayer.IsRunning : Plugin.Game.Status >= SessionStatus.Running;

    private bool InSession => Plugin.Multiplayer.InSession;
    internal bool ShowPracticeIssues { get; set; }
    private bool IsGuest => Plugin.Multiplayer.SessionCode != null && !Plugin.Multiplayer.IsHost;

    // A guest runs whatever the host picked, so its windows show that scenario.
    private void FollowHostScenario()
    {
        if (!IsGuest || Plugin.Multiplayer.TryResolveScenario() is not { } hostScenario) return;
        var index = Plugin.Multiplayer.Session.SelectedAi;
        var jp = japanEntries.Contains(hostScenario) && (!regularEntries.Contains(hostScenario)
            || (index >= 0 && index < hostScenario.AiStrats.Count && hostScenario.AiStrats[index].Group == "JP"));
        if (_selectedScenario != hostScenario || jp != umadJapan) SelectScenario(hostScenario, persist: false, japan: jp);
    }

    private void RestoreSelectedScenario()
    {
        if (string.IsNullOrEmpty(Plugin.Config.LastSelectedScenario)) return;
        foreach (var scenario in Plugin.Game.Catalog.Scenarios)
        {
            if (!string.Equals(
                    scenario.FullName(),
                    Plugin.Config.LastSelectedScenario,
                    StringComparison.Ordinal))
                continue;
            SelectScenario(scenario, persist: false, japan: Plugin.Config.LastUmadJapan);
            return;
        }
    }

    // Select a scenario and reset its per-scenario UI state (strat, waymark, remembered region).
    private void SelectScenario(IScenario scenario, bool persist = true, bool japan = false)
    {
        if (_selectedScenario is { } previousScenario)
            _waymarkMemory[previousScenario.Phase.Zone] = _selectedWaymark;

        _selectedScenario = scenario;
        umadJapan = japanEntries.Contains(scenario) && (japan || !regularEntries.Contains(scenario));
        if (scenario is IUmadMenuLanguage language) language.TraditionalChinese = umadJapan;
        _soloMode = false;
        _selectedStrat = 0;
        _selectedWaymark = _waymarkMemory.GetValueOrDefault(scenario.Phase.Zone);
        if (_selectedWaymark < 0 || _selectedWaymark >= scenario.Phase.Zone.WaymarkPresets.Count)
            _selectedWaymark = 0;
        // Restore the last region picked for this scenario; ReconcileStrat snaps null to its first region.
        var remembered = _stratGroupMemory.GetValueOrDefault(scenarioRegions.Primary(scenario));
        _selectedStratGroup = scenarioRegions.HasVariants(scenario) && (remembered is null || scenarioRegions.Resolve(scenario, remembered) != scenario)
            ? scenarioRegions.DefaultRegion(scenario)
            : remembered;
        if (_selectedStratGroup is { } region) _stratGroupMemory[scenarioRegions.Primary(scenario)] = region;
        ReconcileStrat();

        if (persist)
        {
            Plugin.Config.LastSelectedScenario = scenario.FullName();
            Plugin.Config.LastUmadJapan = umadJapan;
            Plugin.Config.Save();
        }
    }

    // Distinct, ordered region labels from the strats' IScenarioAi.Group; empty = ungrouped.
    private IReadOnlyList<string> StratGroups(IScenario scenario) => scenario.Phase.Zone is UmadZone
        ? scenarioRegions.Groups(scenario).Where(group => (group == "JP") == umadJapan).ToArray()
        : scenarioRegions.Groups(scenario);

    // In a session the role comes from the Party panel seat, and only the host's region/strat
    // is broadcast and run; a guest shows the host's, or nothing while the host's isn't ready.
    private void ReconcileSetup(bool mpConnected, bool mpGuest)
    {
        if (mpConnected) _roleOverride = null;
        if (mpGuest)
        {
            var strats = _selectedScenario!.AiStrats;
            var hostStrat = Plugin.Multiplayer.Session.SelectedAi;
            _selectedStrat = Plugin.Multiplayer.TryResolveScenario() == _selectedScenario && hostStrat >= 0 && hostStrat < strats.Count
                ? hostStrat
                : -1;
            _selectedStratGroup = _selectedStrat >= 0 ? scenarioRegions.Region(_selectedScenario, strats[_selectedStrat]) : null;
            return;
        }
        ReconcileStrat();
    }

    private static string LastSeedText => Plugin.Game.LastRun!.Seed.ToString(CultureInfo.InvariantCulture);

    // _selectedStrat stays an absolute index into AiStrats (what RunScenario consumes): for a
    // grouped scenario, a strat of the selected region (its first when the pick isn't in it, -1
    // when it has none); otherwise in range.
    private void ReconcileStrat()
    {
        if (_selectedScenario is not { } scenario) return;
        var strats = scenario.AiStrats;
        var groups = StratGroups(scenario);
        if (groups.Count == 0)
        {
            if (strats.Count > 0) _selectedStrat = Math.Clamp(_selectedStrat, 0, strats.Count - 1);
            return;
        }
        if (!GroupsContain(groups, _selectedStratGroup))
            _selectedStratGroup = scenarioRegions.HasVariants(scenario) ? scenarioRegions.DefaultRegion(scenario) : groups[0];
        var inRegion = RegionStrats(strats);
        if (inRegion.Count == 0) _selectedStrat = -1;
        else if (!inRegion.Contains(_selectedStrat)) _selectedStrat = inRegion[0];
    }

    private List<int> RegionStrats(IReadOnlyList<IScenarioAi> strats)
    {
        var inRegion = new List<int>();
        for (var i = 0; i < strats.Count; i++)
            if (scenarioRegions.Region(_selectedScenario!, strats[i]) == _selectedStratGroup) inRegion.Add(i);
        return inRegion;
    }

    private static bool HasWaymarkChoice(IScenario scenario) =>
        scenario.Phase.Zone.WaymarkPresets.Count > 1;

    private const string BlackHoleNote = "目前 Original 打法沒有自動頭上標記。要練習隨機標記接線，請選「妖星亂舞 → P3 黑洞」。";

    private bool NeedsBlackHoleNote(IScenario scenario)
        => scenario is AnoMech.Scenarios.Umad.P3BlackHole.UmadP3BlackHoleScenario
            && HasStartableStrat() && scenario.AiStrats[_selectedStrat].Group != "JP";

    // The live run's state, else how the selected scenario's last run ended.
    private (string Label, Vector4 Color) RunStatus(AnoMech.Core.Game.Game game)
    {
        var idle = ("Idle", StyleColor(ImGuiCol.TextDisabled));
        if (game.LastRun is not { } run) return RunActive ? ("Running", RunningColor) : idle;
        if (run.Ended && run.Scenario != _selectedScenario) return idle;
        var status = run.Status;
        var practice = run.Scenario is IDutyScenario { IsCheckpointPractice: true };
        if (IsFailed(status)) return (practice ? "Practice failed" : "Failed", FailedColor);
        return status switch
        {
            SessionStatus.Succeeded => (practice ? "Practice cleared" : "Cleared", RunningColor),
            SessionStatus.CompletedWithMistake => (practice ? "Practice cleared with mistakes" : "Cleared with mistakes", MistakeColor),
            _ when run.Ended => ("Stopped", StyleColor(ImGuiCol.TextDisabled)),
            SessionStatus.RunningWithMistake => ("Running with mistakes", MistakeColor),
            _ => ("Running", RunningColor),
        };
    }

    private static bool IsFailed(SessionStatus status)
        => status is SessionStatus.Failed or SessionStatus.Frozen or SessionStatus.CompletedFailed;

    // A run still playing, as opposed to one frozen or finished and only left standing.
    private static bool RunLive(AnoMech.Core.Game.Game game)
        => game.Status is SessionStatus.Running or SessionStatus.RunningWithMistake or SessionStatus.Failed;

    // Sessions start from the inn, like any scenario.
#if DEBUG
    private static bool CanOpenMultiplayer => Core.Native.Interfaces.Natives.Zone.IsInInn() && !Plugin.Game.World.Map.IsInInstance;
#else
    private static bool CanOpenMultiplayer => false;
#endif

    private bool SoloSelected => _selectedScenario is { SupportsSolo: true } && _soloMode;

    private static Vector4 StyleColor(ImGuiCol color) => *ImGui.GetStyleColorVec4(color);

    private int HostWaymark => Plugin.Multiplayer.TryResolveScenario() == _selectedScenario ? Plugin.Multiplayer.Session.SelectedWaymark : -1;

    private void SelectWaymark(int index)
    {
        var zone = _selectedScenario!.Phase.Zone;
        _waymarkMemory[zone] = _selectedWaymark = index;
        if (Plugin.Game.World.Map.IsInInstance)
            Plugin.Game.World.PlaceWaymarks(zone.WaymarkPresets[index].Markers);
    }

    private static readonly string[] JapanRoles = ["自動", "MT", "ST", "H1", "H2", "D1", "D2", "D3", "D4"];
    internal static string SetRoleLabel(PartyRole role) => JapanRoles[(int)role + 1];

    private void SelectRegion(string group)
    {
        var target = scenarioRegions.Resolve(_selectedScenario!, group);
        if (target != _selectedScenario) SelectScenario(target);
        _selectedStratGroup = group;
        _stratGroupMemory[scenarioRegions.Primary(_selectedScenario!)] = group;
        ReconcileStrat();
        if (Plugin.Game.World.Map.IsInInstance && EffectiveWaymark >= 0)
            Plugin.Game.World.PlaceWaymarks(_selectedScenario!.Phase.Zone.WaymarkPresets[EffectiveWaymark].Markers);
    }

    // Grouped scenarios need a real strat in the active region.
    private bool HasStartableStrat()
    {
        if (_selectedScenario is not { } scenario) return false;
        if (StratGroups(scenario).Count == 0) return true;
        var strats = scenario.AiStrats;
        return _selectedStrat >= 0 && _selectedStrat < strats.Count
            && scenarioRegions.Region(scenario, strats[_selectedStrat]) == _selectedStratGroup;
    }

    private static bool GroupsContain(IReadOnlyList<string> groups, string? group)
    {
        if (group is null) return false;
        for (var i = 0; i < groups.Count; i++)
            if (groups[i] == group) return true;
        return false;
    }
}
