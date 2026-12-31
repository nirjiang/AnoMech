using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Text;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Multiplayer;
using AnoMech.Scenarios;

namespace AnoMech.Core.Game;

public enum SessionMode
{
    // Single player.
    Local,
    // Runs the scenario for a multiplayer lobby.
    Host,
    // Sets the same stage but never runs or ticks the scenario's own logic; the host's packets
    // drive the run.
    Peer,
}

// One scenario run inside an InstanceSession, from Start to the reset, restart or leave that Ends
// it. Owns everything a restart has to redo: seating the party, the scenario's spawns and
// timeline, the run's death/mistake bookkeeping and its music.
public sealed class ScenarioSession
{
    // How long Events has to stay empty before it counts as "reached the end cleanly". Covers a
    // death whose failure check trails a few frames behind the scenario's own last scheduled
    // action.
    private const float MechanicResultSettleSeconds = 1f;
    private const float MistakeMarkCooldownSeconds = 1f;

    // Bardam's Mettle's Success/Failure marks (Checkmark/X): unnamed actions whose AnimationEnd
    // gimmick timeline plays the mark on the target. Every player in the party gets the run's.
    public const uint MechanicSuccessActionId = 9450;
    public const uint MechanicFailureActionId = 9451;

    // The dungeon's invisible helper, which casts both marks at each player.
    public const uint MarkHelperBNpcBase = 0x18D6;
    private const float FreezeDelaySeconds = 5f;
    private static readonly EnemySpawnConfig MarkHelper = new(BNpcBaseId: MarkHelperBNpcBase, Level: 1,
        EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.InvisibleHelper);

    private readonly SimWorld world;
    private readonly InstanceSession instance;
    private readonly RunScenarioParams run;
    private readonly IReadOnlyList<PartySlot?> roster;

    private float elapsed;
    // The events clock a clear empties, so the run's log times keep counting on past it.
    private float clockBeforeVictory;
    private float RunClock => clockBeforeVictory + world.Events.Elapsed;
    // The run's clock at its end line, before teardown empties it; a later host result reads this.
    private float? endedClock;
    private float? finishedElapsed;
    private bool resultReported;
    private bool firstDeathShown;
    private bool dutyDeathApplied;
    private bool freezeScheduled;
    // Godmode deaths never set deathOccurred, so this is the only mistake signal spanning both modes.
    private float? lastMistakeElapsed;
    // With mechanicFailed, the source of truth for "did this run fail": a queue running dry says
    // nothing about either.
    private bool deathOccurred;
    private bool mechanicFailed;
    private SessionStatus? hostResult;
    private readonly List<RunIssue> issues = [];
    private SimEnemy? markHelper;

    public IScenario Scenario => run.Scenario;
    public SessionMode Mode { get; }

    // What this run's Start actually rolled from.
    public int Seed { get; private set; }

    // This process's count of started runs, naming a run's lines in the log; a multiplayer run's own id
    // is logged beside it.
    private static int runsStarted;
    public int RunNumber { get; private set; }
    // Null until Start has rolled the seed.
    public DateTime? StartedAt { get; private set; }
    // The run's one result and when it came; null for a run that ended without one.
    public string? Result { get; private set; }
    public DateTime? ResultAt { get; private set; }

    private IDutyScenario? Duty => run.Scenario as IDutyScenario;
    private bool restartRequested;
    private bool restartConsumed;

    // Set once the post-first-death freeze timer fires; Game stops ticking the sim while true.
    public bool Paused { get; private set; }

    // Deaths (godmode's too) and failed mechanics, in the order they happened.
    public IReadOnlyList<RunIssue> Issues => issues;
    public bool Ended { get; private set; }

    private bool HasFailed => deathOccurred || mechanicFailed;

    public SessionStatus Status => hostResult ?? (
        Paused ? SessionStatus.Frozen
        : HasFailed ? (resultReported ? SessionStatus.CompletedFailed : SessionStatus.Failed)
        : resultReported ? (lastMistakeElapsed is null ? SessionStatus.Succeeded : SessionStatus.CompletedWithMistake)
        : lastMistakeElapsed is null ? SessionStatus.Running
        : SessionStatus.RunningWithMistake);

    internal void ApplyHostResult(SessionStatus status)
    {
        if (Mode != SessionMode.Peer || Duty is null) return;
        hostResult = status;
        SetResult($"the host's {status}");
    }

    // Raised once, when the timeline ran dry and stayed so with the run not failed. clean: no
    // mistake marked either.
    public event Action<bool>? Finished;
    public event Action<string>? MechanicFailed;

    private ScenarioSession(SimWorld world, InstanceSession instance, RunScenarioParams run, IReadOnlyList<PartySlot?> roster)
    {
        this.world = world;
        this.instance = instance;
        this.run = run;
        this.roster = roster;
        Mode = instance.Mode;
    }

    // Null, with why, when the run can't start in `instance`. Touches nothing, so a refused restart
    // leaves the current run playing.
    public static ScenarioSession? Create(SimWorld world, InstanceSession instance, RunScenarioParams run, out string? refusal)
    {
        refusal = Refusal(instance, run, out var roster);
        if (refusal is null) return new ScenarioSession(world, instance, run, roster!);
        Plugin.Log.Warning($"ScenarioSession: refusing to start {run.Scenario.Name} -- {refusal}.");
        return null;
    }

    private static string? Refusal(InstanceSession instance, RunScenarioParams run, out IReadOnlyList<PartySlot?>? roster)
    {
        roster = null;
        var scenario = run.Scenario;
        if (!instance.IsLoaded || instance.Zone != scenario.Phase.Zone) return $"not in {scenario.Phase.Zone.Name}";
        // A deferred start may land in a state the click didn't see.
        if (Natives.Zone.StartBlockedReason(out _) is { } blocked) return blocked;

        // Per-player settings the fight can't produce together. Empty for a peer and for solo,
        // so only a host's own setup is refused here; this is the funnel every entry point
        // (both windows, /ano start) passes through.
        if (scenario.SettingsConflicts is { Count: > 0 } conflicts)
        {
            foreach (var conflict in conflicts)
                Plugin.Log.Warning($"ScenarioSession: {scenario.Name} settings conflict -- {conflict}");
            return "impossible scenario settings";
        }

        var player = Natives.BattleCharas.LocalPlayer;
        if (!player.Exists) return "no local player";

        roster = run.Party.Roster(player.ClassJob);
        if (instance.Mode != SessionMode.Peer && roster.Any(slot => slot is null))
        {
            if (!scenario.SupportsSolo) return $"{scenario.Name} does not support Solo mode";
            if (run.SelectedAi is not null) return "a strat needs a full party";
        }
        return null;
    }

    public void Start()
    {
#if DEBUG
        // Here rather than in scenario.Run (which peers skip).
        DiagnosticLog.Clear();
#endif
        // The run's clock starts at 0, as EventScheduler.FromRunStart's offsets assume: a stay's
        // first run follows no End to have cleared it.
        world.Events.Clear();
        var phase = Scenario.Phase;
        var zone = phase.Zone;
        world.PlaceWaymarks(ResolveWaymarks(zone, run.SelectedWaymark));
        // Before ApplyParty: the spawn ring draws from the run's party-spawn stream.
        var seed = run.Seed ?? Random.Shared.Next();
        Seed = seed;
        world.Reseed(seed);
        world.Failed += OnMechanicFailed;
        RunNumber = ++runsStarted;
        StartedAt = DateTime.Now;
        if (Duty is null) Plugin.Log.Info($"Game: {Scenario.Name} seed {seed}");
        else DiagnosticLog.Info($"[Run #{RunNumber}] start: {Scenario.Name} seed={seed} mode={Mode} build={PluginBuildInfo.Version}/{PluginBuildInfo.Checksum} {RunSettings()}");
        world.ApplyParty(roster);
        instance.ApplyPhase(Scenario.StartingPhase);
        Natives.Director.Commence();
        // zone.Run also creates the arena boundary PlacePlayer's out-of-arena check reads, so that
        // check no-ops for a peer.
        if (Mode != SessionMode.Peer)
        {
            // Log-and-rethrow, so the exception reaches our own log too.
            world.SimEvents.Listener = Scenario;
            world.SpawnHelperPool(zone.DutyInitData.HelperPool);
            try
            {
                zone.Run(world);
                phase.Run(world);
                Scenario.Run(world, run.SelectedAi);
            }
            catch (Exception e)
            {
                DiagnosticLog.Warn($"[ScenarioSession.Start] zone/phase/scenario.Run threw -- scenario load aborted here: {e}");
                Duty?.OnRunEnded();
                throw;
            }
            if (Plugin.Config.EnableMechanicResultMarks) markHelper = world.SpawnEnemy(MarkHelper);
        }
        // Both host and peer: RunInstanceEvents carries no RNG/AI/damage-check dependency.
        Scenario.RunInstanceEvents(world);
        instance.PlacePlayer();
        Natives.UserActions.OnScenarioStart();
        StartMusic();
        Plugin.ChatGui.Print(new XivChatEntry { Type = XivChatType.SystemMessage, Message = $"[AnoMech] Starting: {Scenario.FullName()}{(Mode == SessionMode.Local ? " (Solo)" : "")}" });
    }

    public void Tick(float deltaSeconds)
    {
        if (Mode == SessionMode.Peer) return;
        elapsed += deltaSeconds;
        Scenario.Tick(deltaSeconds, elapsed);
        if (Duty is { } duty) UpdateDutyResult(duty);
        else UpdateMechanicResult(deltaSeconds);
    }

    // Runs after the frame's events, world tick and hooks, so nothing here is iterating and the
    // frame's deaths have all landed. The restart rule has no exception for a boss that fell the same
    // frame.
    private void UpdateDutyResult(IDutyScenario duty)
    {
        if (resultReported || restartRequested || restartConsumed || mechanicFailed) return;
        if (instance.IsLoaded && DutyRestartPolicy.ShouldRestart(Mode, world.Party))
        {
            restartRequested = true;
            SetResult(Mode == SessionMode.Local ? "wiped: you died, restarting" : "wiped: the whole party is down, restarting");
            return;
        }
        if (duty.VictoryReached)
        {
            resultReported = true;
            var clean = lastMistakeElapsed is null;
            SetResult(clean ? "cleared" : "cleared with mistakes");
            clockBeforeVictory = world.Events.Elapsed;
            world.Events.Clear();
            duty.OnVictory();
            if (clean) PlayMark(MechanicSuccessActionId);
            Finished?.Invoke(clean);
        }
    }

    // True once per run. The caller, at the end of its tick, owns acting on it.
    internal bool TakeRestartRequest()
    {
        var requested = restartRequested;
        restartRequested = false;
        if (requested) restartConsumed = true;
        return requested;
    }

    // The restart didn't happen: a stopped run says so, instead of playing on a wiped party or retrying.
    internal void MarkRestartFailed(string reason)
    {
        if (Duty is not null) DiagnosticLog.Warn($"[Run #{RunNumber}] restart failed: {reason}");
        Duty?.OnRunEnded();
        mechanicFailed = true;
        issues.Add(new RunIssue(elapsed, $"Restart failed: {reason}"));
        Paused = true;
        PrintFailureSummary();
    }

    // Infers a clean run from Events running dry and staying empty, rather than needing each
    // scenario to report its own completion.
    private void UpdateMechanicResult(float deltaSeconds)
    {
        if (resultReported) return;
        if (!world.Events.IsEmpty)
        {
            finishedElapsed = null;
            return;
        }
        finishedElapsed = (finishedElapsed ?? 0f) + deltaSeconds;
        if (finishedElapsed < MechanicResultSettleSeconds) return;
        resultReported = true;
        if (HasFailed)
        {
            PrintFailureSummary();
            return;
        }
        var clean = lastMistakeElapsed is null;
        if (clean) PlayMark(MechanicSuccessActionId);
        Finished?.Invoke(clean);
    }

    // A death reported in this run, godmode or not: the first one's overlay, and the mistake mark.
    public void OnDeathReported(string describedTarget, string cause) => OnDeathReported(describedTarget, cause, null);

    internal void OnDeathReported(string describedTarget, string cause, ISimPartyMember? member)
    {
        issues.Add(new RunIssue(elapsed, $"{describedTarget} died: {cause}")
        {
            Target = describedTarget,
            Role = member?.Role.ToString(),
            Reason = cause,
        });
        if (!firstDeathShown)
        {
            firstDeathShown = true;
            Plugin.ToastGui.ShowError($"{describedTarget} died: {cause}");
        }
        MarkMistake();
    }

    internal List<RunIssue> PracticeIssues { get; } = [];

    internal void ReportPracticeIssue(string reason, SimCharacter? target, System.Numerics.Vector3? position = null, string? cause = null)
    {
        var member = target as ISimPartyMember;
        var explanation = cause ?? reason;
        string? location = null;
        if (target is not null)
        {
            var p = position ?? target.Position;
            var distance = MathF.Sqrt(p.X * p.X + p.Z * p.Z);
            var sector = (int)MathF.Round(MathF.Atan2(p.X, -p.Z) * 4f / MathF.PI);
            var direction = distance < 0.05f ? "Center" : Directions[(sector + 8) % 8];
            location = $"{direction} {distance:F1}y (X {p.X:F1}, Z {p.Z:F1})";
            reason += $" | {location}";
        }
        var issue = new RunIssue(elapsed, reason)
        {
            IsPlayer = target is SimPlayer,
            Target = member == null ? (target as SimEnemy)?.DisplayName : Game.DescribeName(member),
            Role = member?.Role.ToString(),
            Reason = explanation,
            Position = location,
        };
        issues.Add(issue);
        PracticeIssues.Add(issue);
        DiagnosticLog.Info($"[Practice] t={issue.Time:F2} {reason}");
        MarkMistake();
        if (target is not ISimPartyMember) MechanicFailed?.Invoke(reason);
    }

    private static readonly string[] Directions = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];

    private void OnMechanicFailed(string reason, bool freeze)
    {
        mechanicFailed = true;
        var issue = new RunIssue(elapsed, reason);
        issues.Add(issue);
        if (Plugin.Game.KeepGoing) PracticeIssues.Add(issue);
        SetResult($"failed: {reason}");
        DiagnosticLog.Warn($"[ScenarioSession] Mechanic failed at t={elapsed:F2}: {reason}");
        Plugin.ChatGui.Print(new XivChatEntry { Type = XivChatType.SystemMessage, Message = $"[AnoMech] Mechanic failed: {reason}" });
        MarkMistake();
        MechanicFailed?.Invoke(reason);
        // In a duty run a known failure is a mechanic's own action, so one reported here is not part
        // of the fight: stop on it rather than invent a wipe or a restart.
        if (freeze || Duty is not null) ScheduleFreeze();
    }

    private void MarkMistake()
    {
        if (lastMistakeElapsed is { } last && elapsed - last <= MistakeMarkCooldownSeconds) return;
        lastMistakeElapsed = elapsed;
        PlayMark(MechanicFailureActionId);
    }

    private void PrintFailureSummary()
    {
        var lines = string.Join("; ", issues.Select(i => $"{i.Description} ({i.Time:F1}s)"));
        Plugin.ChatGui.Print(new XivChatEntry { Type = XivChatType.SystemMessage, Message = $"[AnoMech] Run failed: {lines}" });
    }

    private void PlayMark(uint actionId)
    {
        if (Plugin.Config.EnableMechanicResultMarks && markHelper is { IsActive: true } helper)
            foreach (var player in world.Party.Players()) helper.Cast(actionId, player, animationLock: 0f);
    }

    // A death that took a member down; the first one freezes the run 5s later.
    public void OnKilled()
    {
        if (Duty is not null)
        {
            dutyDeathApplied = true;
            return;
        }
        deathOccurred = true;
        ScheduleFreeze();
    }

    private void ScheduleFreeze()
    {
        if (freezeScheduled) return;
        freezeScheduled = true;
#if DEBUG
        AnoMech.Windows.DamageDebugWindow.Instance?.Freeze();
#endif
        world.Events.Add(FreezeDelaySeconds, () =>
        {
            Paused = true;
            PrintFailureSummary();
        });
    }

    public void End(string endedBy)
    {
        LogEnd(endedBy);
        Duty?.OnRunEnded();
        Ended = true;
        world.Failed -= OnMechanicFailed;
        world.Events.Clear();
        world.Despawn();
#if DEBUG
        AnoMech.Windows.DamageDebugWindow.Instance?.ResetFreeze();
#endif
    }

    // A duty run's end line goes before its teardown, saying what ended it and the result it had.
    internal void LogEnd(string endedBy)
    {
        if (endedClock is not null) return;
        endedClock = RunClock;
        if (Duty is not null) DiagnosticLog.Info($"[Run #{RunNumber}] end at t={endedClock:F2} ({endedBy}): {Result ?? "no result"}.");
    }

    private static bool GodModeActive => Plugin.Game is { GodMode: true } or { KeepGoing: true };

    // A duty run's result goes to the log once, as it is reached, ahead of any teardown it causes.
    private void SetResult(string result)
    {
        if (Result is not null) return;
        Result = result;
        ResultAt = DateTime.Now;
        if (Duty is not null)
            DiagnosticLog.Info($"[Run #{RunNumber}] result at t={endedClock ?? RunClock:F2}"
                               + (endedClock is null ? "" : " (after the run ended, at its last known time)")
                               + $": {result}; {issues.Count} issue(s)"
                               + (GodModeActive && !dutyDeathApplied ? "; godmode on: deaths were reported, not applied." : "."));
    }

    // What a duty run's acceptance depends on beside its seed; a peer runs the host's strat and settings.
    private string RunSettings()
    {
        var waymarks = Scenario.Phase.Zone.WaymarkPresets;
        var waymark = waymarks[run.SelectedWaymark >= 0 && run.SelectedWaymark < waymarks.Count ? run.SelectedWaymark : 0].Name;
        if (Mode == SessionMode.Peer) return $"waymark={waymark} strat/settings=the host's";
        var strat = run.SelectedAi is { } ai && ai >= 0 && ai < Scenario.AiStrats.Count ? Scenario.AiStrats[ai].Name : "none";
        var settings = Scenario.SettingsOverrides is { } overrides ? ScenarioSettingsSync.Serialize(overrides) ?? "unserializable" : "none";
        return $"strat={strat} waymark={waymark} godmode={GodModeActive} tankMitigation={Mitigation.Required} settings={settings}";
    }

    private void StartMusic()
    {
        var phase = Scenario.Phase;
        DiagnosticLog.Info($"[Bgm] Suppress scenario BGM: {(Plugin.Config.SuppressBgm ? "on" : "off")}.");
        if (!Plugin.Config.SuppressBgm && phase.Bgm != 0)
            world.PlayBgm(phase.Bgm, Scenario.BgmSecondsAtStart);
    }

    // The selected preset, or [0] as the default.
    private static IReadOnlyList<Waymark> ResolveWaymarks(IZone zone, int selectedWaymark)
    {
        var presets = zone.WaymarkPresets;
        if (selectedWaymark >= 0 && selectedWaymark < presets.Count)
            return presets[selectedWaymark].Markers;
        return presets[0].Markers;
    }
}

public sealed record RunIssue(float Time, string Description)
{
    public bool IsPlayer { get; init; }
    internal string? Target { get; init; }
    internal string? Role { get; init; }
    internal string? Position { get; init; }
    internal string Reason { get => field ?? Description; init; }
}
