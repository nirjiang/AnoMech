using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Fru.P5CombatPreview;
using AnoMech.Scenarios.Fru.P5FulgentBlade;
using AnoMech.Scenarios.Fru.P5ParadiseRegained;
using Dalamud.Bindings.ImGui;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Scenarios.Fru.P5Pandora;

// P5 as one fight on one Pandora, with HP and resources carried through: Fulgent Blade, Paradise
// Regained with its Polarizing Strikes, Pandora's Box, both again, a third Fulgent Blade and Paradise
// Lost. Each round is the JP scenario itself, a new one started at its point of BossMod's timeline.
// It ends as Pandora falls or Paradise Lost goes off, and the numbers are uncalibrated.
public sealed class FruP5PandoraScenario : IDutyScenario
{
    // From Pandora becoming targetable. Each mechanic starts where its own clock puts its first
    // cast on BossMod's.
    // The third Fulgent Blade and enrage follow the second Polarizing round on its shifted clock.
    internal static readonly float[] FulgentAt = [3.8f, 116.95f, 212.95f - SecondPolarizingEarlier];
    internal static readonly float[] ParadiseAt = [41.2f, 158.55f];
    // BossMod at 6e410ef8: Polarizing Strikes follows the third tower by about 7.6s in the first round
    // and 2.3s in the second. The scenario's own clock is the first's.
    internal const float SecondPolarizingEarlier = 5.3f;
    internal const float PandorasBoxAt = 100.25f;
    internal const float PandorasBoxSeconds = 12f;
    internal const float ParadiseLostAt = 255.85f - SecondPolarizingEarlier;
    internal const float ParadiseLostSeconds = 21.5f;
    // The checkpoint's lead before the bar, to take Pandora in; the bar itself is the limit break's window.
    internal const float BoxCheckpointAt = 5f;
    // After the Box's damage is in, a party still standing has cleared the checkpoint.
    private const float BoxCheckpointSettleSeconds = 1f;

    // FruConstants.ActionId's.
    internal const uint PandorasBoxId = ActionId.PandorasBox;
    internal const uint ParadiseLostId = ActionId.ParadiseLost;
    internal const uint ParadiseLostHitId = ActionId.ParadiseLostHit;
    private const ushort LastBastion = 196;
    private const ushort LandWaker = 863;
    private const ushort DarkForce = 864;
    private const ushort GunmetalSoul = 1931;
    private static readonly ushort[] BoxProtections = [LastBastion, LandWaker, DarkForce, GunmetalSoul];
    // Every replayed Box, each under a tank limit break 3 covering all eight: one +300 with reason 3
    // per seat, sent just before its ActionEffect. Partial cover and other jobs' limit breaks aren't sampled.
    private const uint BoxLimitBreakGain = 300;
    private const uint BoxLimitBreakReason = 3;
    // From the Box's ActionEffect to its HP confirmation: the median of the 80 replayed confirmations
    // (2.283-2.669s), one time for all eight seats rather than each seat's own. Not sampled: no or a
    // warrior's limit break, partial cover.
    internal const float BoxConfirmsAfterEffect = 2.485f;

    // The animation lock of all ten replayed Boxes. Its delay counts from the snapshot, the
    // ActionEffectOffset ahead of its ActionEffect; the gauge's gains still go out with the ActionEffect.
    private static readonly EnemyAction PandorasBoxNeedingLimitBreak = new(PandorasBoxId)
    {
        Cast = new() { AnimationLock = 6.10f },
        Timing = new() { DamageDelay = CastSpec.ActionEffectOffset + BoxConfirmsAfterEffect },
        Effects = [Damage(ProtectedBy(LastBastion).ProtectedBy(LandWaker).ProtectedBy(DarkForce).ProtectedBy(GunmetalSoul), Severity.Lethal),
            new CoveredLimitBreakGain()],
    };

    // With mitigation off no limit break lands, and the hit checks nothing.
    private static readonly EnemyAction PandorasBoxUnchecked = PandorasBoxNeedingLimitBreak with
    {
        Effects = [Damage(Severity.Harmless), new CoveredLimitBreakGain()],
    };

    // After the Box's Damage, at its snapshot: each seat it left alive under a limit break, its priced hit
    // short of the HP and shield it holds, earns one gain. A godmode-spared or uncovered seat earns nothing.
    private sealed class CoveredLimitBreakGain : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            if (ctx.Combat is not { } combat) return;
            var covered = hits.Count(member => !member.Dead && !ctx.IsKilled(member)
                && BoxProtections.Any(id => member.FindStatus(id) != null)
                && combat.Hp(member) is { } hp
                && ctx.NumericHits.Where(hit => hit.Who == member).Sum(hit => (long)hit.Amount) < (long)hp + combat.Shield(member));
            if (covered == 0) return;
            ctx.BeforeRelease(() =>
            {
                if (combat.Closed) return;
                for (var i = 0; i < covered; i++) ctx.Party.LimitBreak.Gain(BoxLimitBreakGain, BoxLimitBreakReason);
            });
        }
    }

    // In all ten replays her own bar lists each seat standing at its snapshot with the marker alone,
    // and the helper's, in three, a typeless lethal hit on each seat standing at its own. Each
    // animates on its caster, with the replays' locks.
    private static readonly EnemyAction ParadiseLostBar = new(ParadiseLostId)
    {
        Cast = new() { AnimationLock = 13.80f },
        Effects = [Mark()],
    };

    private static readonly EnemyAction ParadiseLostHit = new(ParadiseLostHitId)
    {
        Cast = new() { AnimationLock = 12.60f },
        Effects = [Damage(Severity.Lethal, kindOverride: DamageKind.Typeless)],
        DeathExplanation = "Pandora outlived Paradise Lost",
    };

    // The sim's call, as no replayed pull fell between the two: her fall before the helper's hit goes
    // out, before or after its snapshot, drops it and its damage; once it has gone out its damage
    // stands, and her fall after it clears nothing.
    private sealed class OnRelease(Action run) : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits) => ctx.BeforeRelease(run);
    }

    // UNVERIFIED, every value. Pandora's Box is its amount before the tank limit break's 80%.
    internal static readonly DutyTuning Tuning = FruP5CombatPreviewScenario.Tuning with
    {
        BossMaxHp = 650_000,
        HitOverrides = new Dictionary<uint, uint>(FruP5CombatPreviewScenario.Tuning.HitOverrides)
        {
            [PandorasBoxId] = 300_000,
        },
    };

    public string Name => "Pandora (JP; experimental)";
    public IPhase Phase => FruZone.P5;
    public IReadOnlyList<IScenarioAi> AiStrats => [new FruP5PandoraJpAi()];
    internal FruPracticeResources Resources { get; } = new();
    public object SettingsOverrides => Resources;

    private SimWorld world = null!;
    private int? selectedAi;
    private FruP5ParadiseRegainedJpScenario? paradise;
    private IScenario? active;
    private float activeStartedAt;
    private DutyCombat? combat;
    private SimEnemy? pandora;
    // The full duty's cutscene brings her in unselectable, and this stage takes her on.
    private SimEnemy? arrivedPandora;
    private bool refillAtBox;
    private bool boxCheckpoint, boxCleared, boxFailed;
    private List<SimCharacter>? standingAtBox;
    private bool paradiseLostOut;
    // From the Box's ActionEffect going out until its HP and deaths, due at its DamageDelay, are in.
    private bool boxOut;

    public bool VictoryReached => boxCheckpoint ? boxCleared : combat is { BossDefeated: true } && !paradiseLostOut && !boxOut;

    public void DrawSettings()
    {
        ImGui.TextWrapped("Experimental P5 stage, from Pandora's first Fulgent Blade through Pandora's Box to Paradise Lost.");
        Resources.DrawSettings(offersBoxRefill: true);
    }

    public void Run(SimWorld worldParam, int? selectedAiParam)
    {
        world = worldParam;
        OnRunEnded();
        refillAtBox = Resources.StartingLimitBreakBars is null;
        arrivedPandora = null;
        var ledger = new DutyCombat(world, Tuning);
        Resources.Apply(world, ledger);
        Start(ledger, selectedAiParam);
    }

    internal void RunBoxCheckpoint(SimWorld worldParam, int? selectedAiParam, FruPracticeResources resources)
    {
        world = worldParam;
        OnRunEnded();
        refillAtBox = resources.StartingLimitBreakBars is null;
        arrivedPandora = null;
        var ledger = new DutyCombat(world, Tuning);
        resources.Apply(world, ledger);
        Start(ledger, selectedAiParam, boxCheckpointParam: true);
    }

    // On the ledger an earlier stage of the same fight hands on, already continued with this Tuning.
    internal void RunOn(DutyCombat carried, SimWorld worldParam, int? selectedAiParam, SimEnemy? arrived = null)
    {
        world = worldParam;
        OnRunEnded();
        refillAtBox = false;
        arrivedPandora = arrived;
        Start(carried, selectedAiParam);
    }

    private void Start(DutyCombat ledger, int? selectedAiParam, bool boxCheckpointParam = false)
    {
        selectedAi = selectedAiParam;
        paradise = null;
        active = null;
        pandora = null;
        (boxCheckpoint, boxCleared, boxFailed, standingAtBox) = (boxCheckpointParam, false, false, null);
        paradiseLostOut = false;
        boxOut = false;
        combat = ledger;
        world.Combat = combat;
        if (boxCheckpoint)
        {
            world.Events.Add(0f, SpawnPandora);
            if (selectedAi is not null) FruP5PandoraJpAi.RunBoxCheckpoint(world, BoxCheckpointAt);
            world.Events.Add(BoxCheckpointAt, PandorasBox);
            return;
        }
        if (selectedAi is not null) FruP5PandoraJpAi.Run(world);

        world.Events.Add(0f, SpawnPandora);
        foreach (var at in FulgentAt) world.Events.Add(at, StartFulgent);
        world.Events.Add(ParadiseAt[0], () => StartParadise(0f));
        world.Events.Add(ParadiseAt[1], () => StartParadise(SecondPolarizingEarlier));
        world.Events.Add(PandorasBoxAt, PandorasBox);
        world.Events.Add(ParadiseLostAt, ParadiseLost);
        world.Events.Add(ParadiseLostAt + ParadiseLostSeconds + 1f, FailIfParadiseLostSpared);
    }

    private void SpawnPandora()
    {
        if (arrivedPandora is { IsActive: true } arrived)
        {
            arrived.SetTargetable(true);
            pandora = arrived;
        }
        else pandora = Spawn(world, targetable: true);
        // Held at 1 HP until Paradise Lost's cast starts.
        if (pandora is not null) combat?.BindBoss(pandora, hpFloor: 1);
        else world.Fail("Pandora did not spawn");
    }

    internal static SimEnemy? Spawn(SimWorld world, bool targetable) => world.SpawnEnemy(new EnemySpawnConfig(
        BNpcBaseId: BNpcBaseId.Pandora,
        NameId: BNpcNameId.Pandora,
        Level: Level,
        Targetable: targetable,
        EnemyList: EnemyListMode.Always,
        Placement: new Placement(Vector3.Zero, MathF.PI),
        LayoutId: LayoutId.PandoraP5));

    // Each round is a mechanic of its own on the Pandora already here: nothing of the last one carries.
    private void StartFulgent() => Start(new FruP5FulgentBladeJpScenario { ExistingPandora = pandora });

    // Facing is the one thing Fulgent Blade leaves on her that Paradise Regained doesn't set itself.
    private void StartParadise(float polarizingEarlier)
    {
        pandora?.KeepFacing(null);
        pandora?.SetRotation(MathF.PI);
        paradise = new FruP5ParadiseRegainedJpScenario { ExistingPandora = pandora };
        ((FruP5ParadiseRegainedStateOverrides)paradise.SettingsOverrides).PolarizingEarlier = polarizingEarlier;
        Start(paradise);
    }

    private void Start(IScenario mechanic)
    {
        activeStartedAt = world.Events.Elapsed;
        active = mechanic;
        mechanic.Run(world, selectedAi is null ? null : 0);
    }

    // The phase drill supplies a full gauge so players can practice the timing.
    private void PandorasBox()
    {
        if (refillAtBox) world.Party.LimitBreak.Set(3f);
        var box = boxCheckpoint || Mitigation.Required ? PandorasBoxNeedingLimitBreak : PandorasBoxUnchecked;
        // The sim's call, as no replayed pull fell after a Box went out: her fall then waits for its HP and
        // deaths, and a wipe they make comes first. A fall before it goes out drops it and clears.
        pandora?.Cast(box with
        {
            Effects = [.. box.Effects, new OnRelease(() => boxOut = true)],
            DropUnreleasedIf = () => combat is { BossDefeated: true },
        });
    }

    // Her own bar is the visual; the helper's is the one that lands.
    private void ParadiseLost()
    {
        if (pandora is not null) combat?.BindBoss(pandora);
        pandora?.KeepFacing(null);
        pandora?.Cast(ParadiseLostBar);
        pandora?.CastFromHelper(ParadiseLostHit with
        {
            Effects = [.. ParadiseLostHit.Effects, new OnRelease(() =>
            {
                paradiseLostOut = true;
                // Gone out, not landed: its deaths, at its DamageDelay, are the Kill lines naming it.
                DiagnosticLog.Info($"[Fru] P5: Paradise Lost's hit ({ParadiseLostHitId}) went out.");
            })],
            DropUnreleasedIf = () => combat is { BossDefeated: true },
        });
    }

    private void FailIfParadiseLostSpared()
    {
        // Godmode spares everyone, and nothing else ends the run from here.
        if (world.Party.IsAlive) world.Fail("Paradise Lost went off with Pandora standing");
    }

    // The checkpoint ends on the Box: a death to it fails it before the frame's restart check, a hit
    // no limit break covered fails it once the damage is in even if godmode spared them, and a party
    // still standing then clears it.
    private void SettleBoxCheckpoint(ActionResolved resolved)
    {
        standingAtBox = world.Party.AllMembers().Where(member => !member.Dead).ToList();
        world.Events.Add(resolved.Action.Timing.DamageDelay + BoxCheckpointSettleSeconds, () =>
        {
            if (boxFailed) return;
            if (resolved.Killed.Count > 0) FailBoxCheckpoint();
            else boxCleared = true;
        });
    }

    private void FailBoxCheckpoint()
    {
        boxFailed = true;
        world.Fail("Pandora's Box landed without a tank limit break covering the party");
    }

    public void Tick(float delta, float elapsed)
    {
        if (combat is not { Closed: false } running) return;
        active?.Tick(delta, world.Events.Elapsed - activeStartedAt);
        running.Tick(delta);
        if (!boxFailed && standingAtBox?.Any(member => member.Dead) == true) FailBoxCheckpoint();
    }

    public void OnActionResolved(ActionResolved resolved)
    {
        if (combat is not { Closed: false }) return;
        // Queued after the handler's own HP, confirmation and deaths due at the same time, so those land first.
        if (resolved.Action.ActionId == PandorasBoxId) world.Events.Add(resolved.Action.Timing.DamageDelay, () => boxOut = false);
        if (boxCheckpoint && resolved.Action.ActionId == PandorasBoxId) SettleBoxCheckpoint(resolved);
        else active?.OnActionResolved(resolved);
    }

    public void OnStatusAdded(StatusAdded added)
    {
        if (combat is { Closed: false }) active?.OnStatusAdded(added);
    }

    public void OnStatusLost(StatusLost lost)
    {
        if (combat is { Closed: false }) active?.OnStatusLost(lost);
    }

    public void OnTetherEnded(TetherEnded ended)
    {
        if (combat is { Closed: false }) active?.OnTetherEnded(ended);
    }

    public void OnVictory()
    {
        foreach (var enemy in world.Children.OfType<SimEnemy>().ToList()) enemy.CancelCast(CastCancelReason.Cancelled);
        foreach (var tether in world.Children.OfType<SimTether>().ToList()) tether.Despawn();
        foreach (var seam in world.Children.OfType<SimEventObject>().ToList()) seam.Despawn();
        foreach (var member in world.Party.AllMembers()) member.StopMoving();
        // A cleared checkpoint leaves her standing.
        if (combat is { BossDefeated: true }) pandora?.Defeat();
        OnRunEnded();
    }

    public void OnRunEnded()
    {
        paradise?.HideLiveTowers();
        combat?.Dispose();
        if (world is not null && ReferenceEquals(world.Combat, combat)) world.Combat = null;
    }
}
