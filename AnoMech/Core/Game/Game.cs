using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using Dalamud.Game.Text;

namespace AnoMech.Core.Game;

// High-level orchestrator: owns the World, holds the scenario catalog, and routes UI calls to
// the current InstanceSession (the zone stay) and ScenarioSession (the run inside it).
public sealed class Game : IDisposable
{
    public EventScheduler Events { get; } = new();
    public SimWorld World { get; }  
    public ScenarioCatalog Catalog { get; }
    public float EventTimeScale { get; set; } = 1f;
    public bool GodMode { get; set; }
    internal bool KeepGoing => run is { Mode: SessionMode.Local } && Plugin.Config.KeepGoingAfterHits && Plugin.Multiplayer?.InSession != true;
    internal IReadOnlyList<RunIssue> PracticeIssues => Plugin.Config.KeepGoingAfterHits && Plugin.Multiplayer?.InSession != true
        ? LastRun?.PracticeIssues ?? [] : [];
    private RunIssue? dismissedIssue;
    internal bool ShowPracticeIssues => PracticeIssues is { Count: > 0 } issues && !ReferenceEquals(issues[^1], dismissedIssue);
    internal void DismissPracticeIssues() => dismissedIssue = LastRun?.PracticeIssues.LastOrDefault();
    internal event Action? PracticeHit;
    
    public SimPlayer? Player => World.Party.Player;
    public IZone? Zone => instance?.Zone;
    public SessionMode? Mode => instance?.Mode;
    public IScenario? ActiveScenario => run?.Scenario;
    public bool Paused => run?.Paused ?? false;
    public SessionStatus Status => run?.Status ?? (instance is null ? SessionStatus.Offline : SessionStatus.InZone);
    // The current run, else the one that ended last, so its result outlives a Stop.
    public ScenarioSession? LastRun => run ?? endedRun;
    
    // bool: a local run, not a multiplayer one.
    public event Action<RunScenarioParams, bool>? RunStarted;
    public event Action<bool>? RunFinished;
    public event Action<string>? MechanicFailed;
    // statusId names the status that killed, for a death no action dealt (DieOfStatus).
    public event Action<PartyRole, string, uint?, ushort?>? PartyMemberKilled;
    // Back in the inn: a Leave, or the native zone going away under the stay.
    public event Action? InstanceExited;

    private InstanceSession? instance;
    private ScenarioSession? run;
    private ScenarioSession? endedRun;

    // The running duty's params, and the seed the user asked for: EnterAndStart fixes a drawn seed
    // into its params, which must not turn a random run into a fixed one on restart.
    private RunScenarioParams? activeParams;
    private int? seedIntent;
    private (RunScenarioParams Entered, int? Intent)? enteredSeed;
    // Moves whenever a run starts or ends or the stay does, so a start deferred past that can tell.
    private int runGeneration;

    // A host's party wiped in a duty run. The multiplayer manager resets all clients before it starts a fresh run.
    public event Action? DutyRestartRequested;

    public Game() : this(ScenarioCatalog.Create()) { }

    internal Game(ScenarioCatalog catalog)
    {
        Catalog = catalog;
        World = new SimWorld(Events);
    }


    public void ZoneIn(IZone zone, SessionMode mode, Action<string?>? resolved = null)
        => Deferred(() => ZoneInNow(zone, mode), resolved);

    public void StartScenario(RunScenarioParams p, Action<string?>? resolved = null)
        => Deferred(() => StartScenarioNow(p), resolved);

    private static readonly TimeSpan ZoneInStartDelay = TimeSpan.FromSeconds(2);

    // Zones in first unless already staying in the run's zone in `mode`; a stay entered in another
    // mode refuses the run rather than playing it there. A fresh zone-in prepares the run at once
    // and waits ZoneInStartDelay before it starts.
    public void EnterAndStart(RunScenarioParams p, SessionMode mode, Action<string?>? resolved = null, Func<bool>? stillWanted = null)
    {
        void StartIfWanted() => Deferred(() => stillWanted?.Invoke() == false ? "cancelled" : StartScenarioNow(p), resolved);
        var zone = p.Scenario.Phase.Zone;
        if (Zone == zone && Mode == mode)
        {
            StartIfWanted();
            return;
        }
        var intent = p.Seed;
        var generation = runGeneration;
        p = p with { Seed = p.Seed ?? Random.Shared.Next() };
        enteredSeed = (p, intent);
        ZoneIn(zone, mode, refusal =>
        {
            if (refusal != null)
            {
                resolved?.Invoke(refusal);
                return;
            }
            if (stillWanted?.Invoke() == false) return;
            PrepareRunNow(p);
            Plugin.Framework.RunOnTick(() => Deferred(
                () => stillWanted?.Invoke() == false ? "cancelled"
                    : p.Scenario is IDutyScenario && generation != runGeneration ? "the run this start was for has moved on" : StartScenarioNow(p),
                resolved), ZoneInStartDelay);
        });
    }

    // The stage a run starts on, set before it: the phase applied and the party seated, so the
    // doppels are standing by the time the run talks to them. p.Seed must be set, and passed to
    // the StartScenario that follows: the run reseeds to the stream the party was seated from, and
    // its bots keep their ring spots.
    public void PrepareRun(RunScenarioParams p, Action<string?>? resolved = null)
        => Deferred(() =>
        {
            if (instance is null || instance.Zone != p.Scenario.Phase.Zone) return $"not in {p.Scenario.Phase.Zone.Name}";
            PrepareRunNow(p);
            return null;
        }, resolved);

    private void PrepareRunNow(RunScenarioParams p)
    {
        instance?.ApplyPhase(p.Scenario.StartingPhase);
        var player = Natives.BattleCharas.LocalPlayer;
        if (!player.Exists) return;
        World.Reseed(p.Seed!.Value);
        World.SeatParty(p.Party.Roster(player.ClassJob));
    }

    public void Reset() => Reset(null);

    internal void Reset(Action? resolved) => Plugin.Framework.Run(() =>
    {
        if (ActiveScenario is not null)
            instance?.ReturnPlayerIfOutsideArena();
        EndRun("reset");
        resolved?.Invoke();
    });

    public void Leave()
    {
        // Leaving always finalizes its own log segment.
        DiagnosticLog.RotateNow();
        Plugin.Framework.Run(LeaveNow);
    }

    // Framework thread only.
    public void LeaveNow()
    {
        EndRun("left");
        ExitInstance();
    }


    // Null once in the zone, else why not.
    private string? ZoneInNow(IZone zone, SessionMode mode)
    {
        if (instance is not null)
        {
            Plugin.Log.Warning($"Game: refusing to enter {zone.Name} -- already in {instance.Zone.Name}.");
            return $"already in {instance.Zone.Name}";
        }
        instance = InstanceSession.Enter(World, zone, mode, out var refusal);
        if (instance is not null) World.Mode = instance.Mode;
        if (refusal is not null) Plugin.Log.Warning($"InstanceSession: not entering {zone.Name} -- {refusal}.");
        return refusal;
    }

    // Null once the run is up, else why it was refused.
    private string? StartScenarioNow(RunScenarioParams p, string endedBy = "a new start")
    {
        if (instance is null)
        {
            Plugin.Log.Warning($"Game: refusing to start {p.Scenario.Name} -- not in a zone.");
            return "not in a zone";
        }
        if (ScenarioSession.Create(World, instance, p, out var refusal) is not { } next) return refusal;

        EndRun(endedBy);
        runGeneration++;
        activeParams = p;
        seedIntent = enteredSeed is { } entered && ReferenceEquals(entered.Entered, p) ? entered.Intent : p.Seed;
        run = next;
        run.Finished += OnRunFinished;
        run.MechanicFailed += OnMechanicFailed;
        run.Start();
        // Once Start has seated the run's party.
        World.Party.SetCombatStats(p.CombatStats ?? LocalCombatStats());
        RunStarted?.Invoke(p, instance.Mode == SessionMode.Local);
        return null;
    }
    
    // The local player's, read as its run starts.
    private Dictionary<PartyRole, CombatStats?> LocalCombatStats() => World.Party.Player is { } player
        ? new() { [player.Role] = Natives.Zone.SyncedCombatStats() }
        : [];

    private void EndRun(string endedBy)
    {
        World.Party.ClearCombatStats();
        // Even with no run yet: a Reset during a start's delay calls that start off.
        runGeneration++;
        if (run is { } ending)
        {
            run = null;
            endedRun = ending;
            ending.Finished -= OnRunFinished;
            ending.MechanicFailed -= OnMechanicFailed;
            ending.End(endedBy);
        }
    }

    private void ExitInstance()
    {
        if (instance is null) return;
        runGeneration++;
        DismissPracticeIssues();
        instance.Exit();
        instance = null;
        World.Mode = SessionMode.Local;
        InstanceExited?.Invoke();
    }
    
    public void Tick(float deltaSeconds)
    {
        // The native zone can go away under a live stay.
        if (instance is { IsLoaded: false })
        {
            Plugin.Log.Warning($"Game: {instance.Zone.Name} is no longer loaded; ending the stay.");
            EndRun("the zone went away");
            ExitInstance();
        }
        instance?.Tick(deltaSeconds);
        if (instance is not null && instance.CatchFall(out var fall) && run is not null && Player is { } player)
        {
            if (KeepGoing && !player.Dead) Spare(player, "Fell off the arena", fall);
            else player.Die(SimCharacterDeathExtensions.Environment, "Fell off the arena");
        }
        if (Paused) return;
        Events.Tick(deltaSeconds * EventTimeScale);
        World.Tick(deltaSeconds * EventTimeScale);
        run?.Tick(deltaSeconds * EventTimeScale);
        if (run is { } wiped && wiped.TakeRestartRequest()) RestartDuty(wiped);
    }

    // At the end of the tick, with no event, world or hook iteration above it to re-enter.
    private void RestartDuty(ScenarioSession wiped)
    {
        if (wiped.Mode != SessionMode.Local)
        {
            DutyRestartRequested?.Invoke();
            return;
        }
        if (activeParams is not { } p)
        {
            wiped.MarkRestartFailed("nothing to restart");
            return;
        }
        try
        {
            if (StartScenarioNow(p with { Seed = seedIntent, CombatStats = null }, "the wipe's restart") is { } refusal) wiped.MarkRestartFailed(refusal);
        }
        catch (Exception e)
        {
            DiagnosticLog.Warn($"[Game] Duty restart threw: {e}");
            (run ?? wiped).MarkRestartFailed($"{e.GetType().Name} while loading");
        }
    }

    private void Spare(SimCharacter target, string cause, System.Numerics.Vector3 position)
    {
        var member = (ISimPartyMember)target;
        run!.ReportPracticeIssue($"{DescribeName(member)} ({member.Role}): {cause}", target, position, cause);
        if (World.Combat is { } combat && combat.MaxHp(target) is { } max) combat.SetHp(target, max);
        PracticeHit?.Invoke();
    }

    // Reports the death even in godmode, so the user learns what would have killed them; only the
    // actual kill is skipped. Returns false if nothing died (already dead or godmode), so callers
    // gate their own on-death logic on it.
    public bool Kill(ISimPartyMember target, string cause, uint? actionId = null, ushort? statusId = null)
    {
        if (target == null) return false;
        if (target.Dead) return false;

        if (KeepGoing && target is SimCharacter spared)
        {
            Spare(spared, cause, spared.Position);
            return false;
        }

        // The action whose hit landed, so a settled enrage reads apart from its bar or its release.
        DiagnosticLog.Warn(
            $"[Game] Kill: {target.Role} died at ({(target as IPositioned)?.Position.X:F1},{(target as IPositioned)?.Position.Z:F1}) -- {cause}"
            + (actionId is { } id ? $" [action {id}]" : "") + (GodMode ? " (godmode: not applied)" : ""));
        Plugin.ChatGui.Print(new XivChatEntry { Type = XivChatType.SystemMessage, Message = $"[AnoMech] {DescribeName(target)} died: {cause}" });
        run?.OnDeathReported(DescribeName(target), cause, target);

        if (GodMode)
        {
            // TODO: don't kill player but indicate damage was fatal
            return false;
        }
        if (target is SimCharacter character) World.Combat?.OnMemberKilled(character);
        target.OnKilled(byEnvironment: actionId == SimCharacterDeathExtensions.Environment);
        PartyMemberKilled?.Invoke(target.Role, cause, actionId, statusId);
        run?.OnKilled();
        return true;
    }


    // Synchronous: Plugin.Dispose runs on the framework thread during unload, and a
    // Framework.Run wrapper would never fire.
    public void Dispose()
    {
        run?.LogEnd("the plugin unloaded");
        (run?.Scenario as IDutyScenario)?.OnRunEnded();
        runGeneration++;
        run = null;
        Events.Clear();
        instance?.Dispose();
        instance = null;
        World.Dispose();
    }
    
    private void OnRunFinished(bool clean) => RunFinished?.Invoke(clean);
    private void OnMechanicFailed(string reason) => MechanicFailed?.Invoke(reason);
    

    internal static string DescribeName(ISimPartyMember target) => target switch
    {
        SimPlayer => "You",
        SimPartyNpc pm => pm.DisplayName,
        SimNetworkPuppet pm => pm.DisplayName,
        _ => "Character",
    };
    
    // `resolved` runs in the same deferred callback, with why it was refused, or null once done;
    // an exception counts as a refusal.
    private static void Deferred(Func<string?> action, Action<string?>? resolved)
    {
        Plugin.Framework.Run(() =>
        {
            string? refusal;
            try
            {
                refusal = action();
            }
            catch (Exception e)
            {
                resolved?.Invoke($"the scenario threw {e.GetType().Name} while loading");
                throw;
            }
            resolved?.Invoke(refusal);
        });
    }
}

// A null Seed draws a fresh one on every start
// A null SelectedAi runs no strat: solo, or a peer
// CombatStats: each played seat's damage stats, as a host gathered them; null for the local player's own.
public sealed record RunScenarioParams(IScenario Scenario, IPartyProvider Party, int? SelectedAi, int SelectedWaymark, int? Seed = null,
    IReadOnlyDictionary<PartyRole, CombatStats?>? CombatStats = null);
