using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Scenarios;

namespace AnoMech.NativeUi;

internal sealed record MenuItem(IScenario Scenario, string Label, bool Japan, string? Description = null);

internal sealed record MenuGroup(string? Name, IReadOnlyList<MenuItem> Items);

internal sealed record MenuZone(string Name, IReadOnlyList<MenuGroup> Groups);

// One frame's worth of what the panel shows. Compared by value to decide on a redraw, so the lists
// must stay the same instances until their content changes.
internal sealed record PracticeViewState
{
    public required string Version { get; init; }
    public required IReadOnlyList<MenuZone> Zones { get; init; }
    public string? MenuLock { get; init; }
    public bool InSession { get; init; }
    public MenuItem? Selected { get; init; }
    public string ZoneName { get; init; } = "";
    public string Title { get; init; } = "";
    public string Status { get; init; } = "";
    public Vector4 StatusColor { get; init; }
    public string? Description { get; init; }
    // Everything that went wrong in the run the status is about.
    public IReadOnlyList<RunIssue> RunIssues { get; init; } = [];
    public int RunIssueCount { get; init; }
    public int Streak { get; init; }
    public IReadOnlyList<string> Roles { get; init; } = [];
    public int Role { get; init; }
    public string? RoleLock { get; init; }
    public IReadOnlyList<string> Strats { get; init; } = [];
    public int Strat { get; init; }
    public string? StratLock { get; init; }
    public IReadOnlyList<string> Waymarks { get; init; } = [];
    public int Waymark { get; init; }
    public string? WaymarkLock { get; init; }
    public bool GodMode { get; init; }
    public int IssueCount { get; init; }
    public bool AutoRestart { get; init; }
    public string? OptionsLock { get; init; }
    public string? AutoRestartLock { get; init; }
    public bool HasSolo { get; init; }
    public bool Solo { get; init; }
    public string? SoloLock { get; init; }
    public string? SetProgress { get; init; }
    public bool CanStopSet { get; init; }
    public string? SetMessage { get; init; }
    public bool HasMultiplayer { get; init; }
    // Null where the scenario takes no seed, empty for a fresh roll each run.
    public string? Seed { get; init; }
    public string? SeedLock { get; init; }
    public string LastSeed { get; init; } = "";
    public bool CanReuseSeed { get; init; }
    public string? LastResult { get; init; }
    public string StartLabel { get; init; } = "";
    public string? StartLock { get; init; }
    public string? StopLabel { get; init; }
#if DEBUG
    public bool BotControls { get; init; }
    public string? BotControlsLock { get; init; }
    public int Speed { get; init; } = 1;
    public string? SpeedLock { get; init; }
#endif
    public bool CanClose { get; init; } = true;
    public bool CanCollapse { get; init; } = true;
    public bool RunActive { get; init; }
    public bool RunSettled { get; init; }
    public bool AutoCollapse { get; init; }
}

internal interface IPracticeView
{
    // Whether the mistake list is on screen.
    bool IssuesOpen { get; set; }
    bool CustomSetOpen { get; set; }
    bool PartyOpen { get; set; }
    bool MultiplayerOpen { get; set; }
    // The raise the player can still answer.
    long? RaiseOffer { get; }
    // In a stay the practice window is the way out, so it can't be closed.
    bool StaysOpen { get; }
    // Runs every frame, whichever windows are open.
    void Follow();
    PracticeViewState Read();
    IScenario? SelectedScenario { get; }
    string ScenarioTitle { get; }
    // Describes the selected scenario's settings through SettingsUi.
    void DrawScenarioSettings();
    void DrawCustomSet();
    void DrawParty();
    void DrawMultiplayer();
    void DrawRaiseOffer();
    void Select(MenuItem item);
    void SelectRole(int index);
    void SelectStrat(int index);
    void SelectWaymark(int index);
    void SetGodMode(bool on);
    void ToggleIssues();
    void SetAutoRestart(bool on);
    void SetSolo(bool on);
    void StopSet();
    void SetSeed(string text);
    void PasteSeed();
    void ClearSeed();
    void ReuseSeed();
    void CopySeed();
    void OpenSettings();
    void ToggleScenarioSettings();
    void ToggleCustomSet();
    void ToggleMultiplayer();
#if DEBUG
    void SetBotControls(bool on);
    void SetSpeed(int speed);
    void ToggleDebugTools();
#endif
    void Start();
    // Stop or Leave, whichever StopLabel names.
    void StopOrLeave();
}
