using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P1ToP2;
using AnoMech.Scenarios.Fru.P1ToP3;
using AnoMech.Scenarios.Fru.P4CrystallizeTime;
using AnoMech.Scenarios.Fru.P4DarklitDragonsong;
using AnoMech.Scenarios.Fru.P4UsurperAndOracle;
using AnoMech.Scenarios.Fru.P5Pandora;
using Dalamud.Bindings.ImGui;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;

namespace AnoMech.Scenarios.Fru.P1ToP5;

// The whole duty as one fight on one ledger: the P1 to P3 fight itself up to the Oracle's leaving,
// then the P4 stage itself up to both bosses' defeat, then the Pandora stage itself, each on the HP,
// MP, shields and cooldowns the party has left. Nothing but a stage's own clear moves it on: a wipe
// restarts it in P1, and an enrage or any reported failure ends it there. UNVERIFIED: the time between
// one stage's clear and the next one's start, from P3 on.
public sealed class FruP1ToP5Scenario : IDutyScenario
{
    public string Name => "Fatebreaker to Pandora (JP; experimental)";
    public IPhase Phase => FruZone.P1;
    public bool SupportsMultiplayer { get; }

    public FruP1ToP5Scenario() : this(false) { }

    internal FruP1ToP5Scenario(bool supportsMultiplayer) => SupportsMultiplayer = supportsMultiplayer;
    public IReadOnlyList<IScenarioAi> AiStrats => earlier.AiStrats;

    private readonly FruP1ToP3Scenario earlier = new();
    private readonly FruP4UsurperAndOracleScenario usurperAndOracle = new();
    private readonly FruP5PandoraScenario pandora = new();
    private SimWorld world = null!;
    private int? selectedAi;
    private IDutyScenario stage = null!;
    private bool failed;
    // The ten P5 pulls of eight 2026-09 to 11 replays (one 7.58): Pandora turns selectable 77.01-77.08s
    // after the last P4 boss falls, or 75.99-76.06s when the Usurper falls last with her Absolute Zero
    // cut. The ledger goes on ticking through it.
    internal const float CutsceneSeconds = 77f;
    internal const float CutsceneAfterUsurperInHerEnrageSeconds = 76f;
    // Counted back from Pandora turning selectable: she comes in unselectable 73.27-73.66s before, the
    // Usurper's 40231 is 68.27-68.38s before, a helper's 40232 puts Down for the Count on the party
    // 67.38-67.45s before, and it comes off 0.22-0.23s before.
    internal const float PandoraArrivesBefore = 73.47f;
    internal const float UsurperLeavesBefore = 68.32f;
    internal const float PartyDownBefore = 67.42f;
    internal const float PartyUpBefore = 0.22f;
    internal const uint UsurperLeavesId = FruConstants.ActionId.CutsceneUsurperLeaves;
    internal const uint PartyDownId = FruConstants.ActionId.CutsceneDownForTheCount;
    internal const ushort DownForTheCount = 2408;
    // Both ActionEffects' animation lock.
    private const float CutsceneActionLock = 1.1f;
    // Its one effect target is the Usurper herself, with the marker alone.
    private static readonly EnemyAction UsurperLeaves = new(UsurperLeavesId)
    {
        Cast = new() { AnimationLock = CutsceneActionLock, IncludeCasterInEffectTargets = true },
    };
    // Both P4 bosses, still unselectable, are set 5.5y west and east of the centre facing 0 rad
    // 73.71-73.80s before, then show 73.49-73.58s before: the Usurper by WarpEnd, the Oracle by her own.
    internal const float BossesPlacedBefore = 73.75f;
    internal const float BossesShowBefore = 73.53f;
    internal static readonly Placement UsurperPlaced = new(new Vector3(-5.5f, 0f, 0f), 0f);
    internal static readonly Placement OraclePlaced = new(new Vector3(5.5f, 0f, 0f), 0f);
    // The 7.58 replay's DeleteActor takes both 0.175s after Pandora turns selectable (the other nine
    // pulls -0.14 to +0.23s); when their models fade isn't sampled.
    internal const float BossesLeaveAfter = 0.175f;
    // The stage's own changes, counted back the same way: the Fragment's scenery goes 64.26-64.35s
    // before, the music to silence (track 1) 51.24-51.34s before, the Oracle's stage to Pandora's with
    // its weather 44.22-44.33s before, and Pandora's music starts 11.71-11.81s before.
    internal const float FragmentGoesBefore = 64.30f;
    internal const float SilenceBefore = 51.29f;
    internal const float PandorasStageBefore = 44.26f;
    internal const float PandorasMusicBefore = 11.75f;
    internal const ushort Silence = FruConstants.BgmId.Silence;
    private const uint SceneryHide = 0x00080004;
    private const uint OracleFloorGoes = 0x00040004;
    private const uint PandoraArenaShow = 0x00020001;

    // Its helper is set 15y south of the centre first, and each takes Attract row 57 with the lock.
    // A bot's draw-in starts with the first 0x08 ActorMove seen 0.44s after the effect (7.58). The
    // status list shows the status with the effect; each target's Full EffectResult then confirms it by
    // its index in the effect, as 7.58's did (which seat holds which index isn't known).
    private static readonly EnemyAction PartyDown = new(PartyDownId)
    {
        Cast = new() { AnimationLock = CutsceneActionLock },
        Timing = new() { DamageDelay = 0.44f, StatusConfirmDelays = [0.536f, 0.582f, 0.628f, 0.671f, 0.714f, 0.755f, 0.803f, 0.850f] },
        Effects = [new DownForTheCountGain(), Attract(PartyDownAttract)],
    };
    // The status's own param, which retail sends in place of a stack count; its gain entry's Param2 is
    // the low byte.
    internal const ushort DownForTheCountParam = 0x0EC7;

    private sealed class DownForTheCountGain : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            foreach (var target in hits)
                if (!ctx.IsKilled(target) && target.IsAlive())
                    ctx.AddStatus(target, DownForTheCount, stacks: DownForTheCountParam, entryParam2: DownForTheCountParam & 0xFF, confirmByFull: true);
        }
    }
    internal const uint PartyDownAttract = 57;
    internal static readonly Vector3 PartyDownFrom = new(0f, 0f, 15f);

    private DutyCombat? waitingLedger;
    private float cutsceneLeft;
    private SimEnemy? arrivedPandora;

    public bool VictoryReached => stage == pandora && pandora.VictoryReached;

    public void DrawSettings()
    {
        ImGui.TextWrapped("Experimental P1 to P5 as one fight: each stage follows the last on the same HP, MP and cooldowns, and it ends with "
                          + "Pandora. Timelines, positions, HP and damage are uncalibrated prototype values.");
        foreach (var line in FruP4CrystallizeTimeJpAi.AssignmentPolicy) ImGui.TextWrapped(line);
        ImGui.Text("P4 Darklit Dragonsong");
        usurperAndOracle.DrawDarklitSettings();
    }

    public object SettingsOverrides => usurperAndOracle.DarklitSettings;

    internal IEnumerable<string> DarklitLobbySummary(IReadOnlyDictionary<PartyRole, System.Guid> claimedBy, IReadOnlySet<System.Guid> debugBots)
    {
        var settings = (FruP4DarklitDragonsongJpStateOverrides)SettingsOverrides;
        yield return settings.UsurperNorth switch
        {
            true => "Shiva opening: North",
            false => "Shiva opening: South",
            null => "Shiva opening: Random",
        };
        bool IsHuman(PartyRole role) => claimedBy.TryGetValue(role, out var peer) && !debugBots.Contains(peer);
        var tank = settings.SomberDanceTank ?? (IsHuman(PartyRole.MainTank) ? PartyRole.OffTank : PartyRole.MainTank);
        yield return $"Somber dance tank: {SettingsGrid.RoleLabel(tank)} ({(IsHuman(tank) ? "player" : "AI")})";
    }

    public void Run(SimWorld worldParam, int? selectedAiParam)
    {
        world = worldParam;
        OnRunEnded();
        selectedAi = selectedAiParam;
        stage = earlier;
        failed = false;
        cutsceneLeft = 0f;
        arrivedPandora = null;
        world.Failed += OnFailed;
        earlier.Run(world, selectedAi);
    }

    public void Tick(float delta, float elapsed)
    {
        stage.Tick(delta, elapsed);
        if (failed || DutyRestartPolicy.ShouldRestart(world.Mode, world.Party)) return;
        if (stage == earlier && earlier.HandOver() is { } toP4)
        {
            stage = usurperAndOracle;
            DiagnosticLog.Info("[Fru] P3: the Oracle left after Memory's End; the P4 stage starts.");
            toP4.ContinueWith(FruP4UsurperAndOracleScenario.Tuning);
            FruP1ToP2Scenario.SetTheStage(world, FruZone.P4Opening);
            usurperAndOracle.RunOn(toP4, world, StageAi);
        }
        else if (stage == usurperAndOracle && usurperAndOracle.HandOver() is { } toP5)
        {
            toP5.CancelAllCasts();
            var oracleHp = usurperAndOracle.Oracle is { } oracle ? toP5.TargetHp(oracle) : null;
            toP5.ContinueWith(FruP5PandoraScenario.Tuning);
            waitingLedger = toP5;
            cutsceneLeft = usurperAndOracle.UsurperFellLastInHerEnrage ? CutsceneAfterUsurperInHerEnrageSeconds : CutsceneSeconds;
            DiagnosticLog.Info($"[Fru] P4: both bosses brought down (the Usurper at {toP5.BossHp} HP, the Oracle at {oracleHp?.ToString() ?? "?"} HP"
                               + $"{(usurperAndOracle.UsurperFellLastInHerEnrage ? ", the Usurper last, in her Absolute Zero" : "")}); the cutscene runs {cutsceneLeft:F0}s.");
            PlayTheCutscene(usurperAndOracle.Usurper, usurperAndOracle.Oracle, cutsceneLeft);
        }
        else if (waitingLedger is { } waiting)
        {
            waiting.Tick(delta, runBots: false);
            if ((cutsceneLeft -= delta) > 0f) return;
            waitingLedger = null;
            stage = pandora;
            DiagnosticLog.Info("[Fru] P5: the Pandora stage starts.");
            pandora.RunOn(waiting, world, StageAi, arrivedPandora);
            arrivedPandora = null;
            // After the stage's own first event, which makes her selectable.
            var (usurper, oracle) = (usurperAndOracle.Usurper, usurperAndOracle.Oracle);
            world.Events.Add(BossesLeaveAfter, () =>
            {
                usurper?.Despawn();
                oracle?.Despawn();
            });
        }
    }

    // On the run's queue, which a restart or leaving clears. Bots stay idle throughout, so only the
    // party's own presses meet the lock.
    private void PlayTheCutscene(SimEnemy? usurper, SimEnemy? oracle, float seconds)
    {
        world.Events.Add(seconds - BossesPlacedBefore, () =>
        {
            usurper?.SetPosition(UsurperPlaced);
            oracle?.SetPosition(OraclePlaced);
        });
        world.Events.Add(seconds - BossesShowBefore, () =>
        {
            usurper?.PlayActionTimeline(ActionTimelineId.WarpEnd);
            oracle?.PlayActionTimeline(FruConstants.TimelineId.OracleShow);
        });
        world.Events.Add(seconds - PandoraArrivesBefore, () =>
        {
            // The P4 stage's handover takes the zone's helpers with its own actors.
            world.SpawnHelperPool(FruZone.Instance.DutyInitData.HelperPool);
            arrivedPandora = FruP5PandoraScenario.Spawn(world, targetable: false);
        });
        world.Events.Add(seconds - FragmentGoesBefore, () => world.Map.AddEffect(SceneryHide, FruConstants.MapEffect.FragmentOfFate));
        world.Events.Add(seconds - SilenceBefore, () => world.ChangeScenarioBgm(Silence));
        world.Events.Add(seconds - PandorasStageBefore, () =>
        {
            world.Map.AddEffect(SceneryHide, FruConstants.MapEffect.OracleStage);
            world.Map.AddEffect(OracleFloorGoes, FruConstants.MapEffect.OracleFloor);
            world.Map.AddEffect(PandoraArenaShow, FruConstants.MapEffect.PandoraArena);
            world.Map.SetWeather(FruConstants.WeatherId.Pandora, 0f);
        });
        world.Events.Add(seconds - PandorasMusicBefore, () => world.ChangeScenarioBgm(FruZone.P5.Bgm));
        world.Events.Add(seconds - UsurperLeavesBefore, () => usurper?.Cast(UsurperLeaves, usurper));
        world.Events.Add(seconds - PartyDownBefore, () => arrivedPandora?.CastFromHelper(PartyDown, at: new Placement(PartyDownFrom, arrivedPandora.Rotation)));
        world.Events.Add(seconds - PartyUpBefore, () =>
        {
            foreach (var member in world.Party.AllMembers()) member.RemoveStatus(DownForTheCount);
        });
    }

    // This fight's own choice is the Apocalypse strat's: the later stages have one strat each here.
    private int? StageAi => selectedAi is null ? null : 0;

    private void OnFailed(string reason, bool freeze) => failed = true;

    public void OnActionResolved(ActionResolved resolved) => stage.OnActionResolved(resolved);
    public void OnStatusAdded(StatusAdded added) => stage.OnStatusAdded(added);
    public void OnStatusLost(StatusLost lost) => stage.OnStatusLost(lost);
    public void OnTetherEnded(TetherEnded ended) => stage.OnTetherEnded(ended);

    public void OnVictory()
    {
        pandora.OnVictory();
        OnRunEnded();
    }

    public void OnRunEnded()
    {
        if (world is null) return;
        world.Failed -= OnFailed;
        if (waitingLedger is { } waiting)
        {
            waiting.Dispose();
            if (ReferenceEquals(world.Combat, waiting)) world.Combat = null;
            waitingLedger = null;
        }
        arrivedPandora = null;
        earlier.OnRunEnded();
        usurperAndOracle.OnRunEnded();
        pandora.OnRunEnded();
    }
}
