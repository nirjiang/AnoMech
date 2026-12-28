using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P4CrystallizeTime;
using AnoMech.Scenarios.Fru.P4DarklitDragonsong;
using AnoMech.Scenarios.Fru.P5CombatPreview;
using Dalamud.Bindings.ImGui;
using static AnoMech.Scenarios.Fru.FruConstants;
using Actions = AnoMech.Scenarios.Fru.P4UsurperAndOracle.FruP4UsurperAndOracleActions;

namespace AnoMech.Scenarios.Fru.P4UsurperAndOracle;

// P4 as one fight on one Usurper, one Oracle and one Fragment of Fate, with HP and resources carried
// through: Materialization, the Darklit Dragonsong JP scenario itself with its Akh Rhai and Akh Morn,
// Morn Afah, the Crystallize Time JP scenario itself with its Akh Morn, Morn Afah again and the
// enrage, each at its point of the one replay that reached P4. Its clock starts as both bosses spawn.
// It ends as both are brought down, before P5, and the numbers are uncalibrated.
public sealed class FruP4UsurperAndOracleScenario : IDutyScenario
{
    internal const float UsurperSelectableAt = 4.6f;
    internal const float MaterializationAt = 9.83f;
    // The replay's slot 46 show, and then the Fragment's spawn.
    internal const float FragmentFieldAt = 15.84f;
    internal const float FragmentSpawnAt = 16.13f;
    // Each JP scenario starts where its own first bar meets the replay's: Darklit Dragonsong's 16.1s
    // in at 33.70, Crystallize Time's 1s in at 90.19. That leaves the Oracle selectable at 30.20 for
    // the replay's 29.99, and the second Akh Morn at 153.19 for its 153.02.
    internal const float DarklitAt = 17.6f;
    internal const float FirstMornAfahAt = 78.65f;
    internal const float CrystallizeAt = 89.19f;
    internal const float SecondMornAfahAt = 161.15f;
    internal const float EnrageAt = 170.35f;
    // BossMod: lethal when the two are further apart than this as the bar ends.
    internal const float MornAfahHpGap = 0.05f;

    // Bots go to the boss with more HP left once the two are this far apart, and split before that.
    private const float SplitFireMargin = 0.01f;
    // After the last Akh Morn has landed, and in place before the stack does.
    private const float StackAfterMornAfahStarts = 0.9f;
    private const float StackedBeforeMornAfahEnds = 1f;
    private const float MornAfahSeconds = 6f;
    private static readonly Vector3 FragmentPosition = new(0, 0, -16);

    // The replay's max HP of each boss at spawn, over an UNVERIFIED divisor that brings it to this
    // prototype's units: chosen for what the prototype kits put out, not measured. It leaves the JP
    // strat's bots bringing both down between the second Morn Afah and the enrage.
    private const uint PrototypeHpDivisor = 68;
    private const uint UsurperHpFloor = 1;
    private const uint OracleHpFloorInTheDuty = 1;

    // UNVERIFIED, every value. Each boss has this much HP.
    internal static readonly DutyTuning Tuning = new()
    {
        BossMaxHp = 11_943_869 / PrototypeHpDivisor,
        HitOverrides = new Dictionary<uint, uint>
        {
            [Actions.Id.MornAfahHit] = 40_000,
        },
    };

    public string Name => "Usurper of Frost and Oracle of Darkness (JP; experimental)";
    public IPhase Phase => FruZone.P4;
    public IPhase StartingPhase => FruZone.P4Opening;
    public IReadOnlyList<IScenarioAi> AiStrats => darklit.AiStrats;
    internal FruPracticeResources Resources { get; } = new();
    public object SettingsOverrides => Resources;

    private readonly FruP4DarklitDragonsongJpScenario darklit = new();
    private readonly FruP4CrystallizeTimeJpScenario crystallize = new();
    private SimWorld world = null!;
    private int? selectedAi;
    private IScenario? active;
    private float activeStartedAt;
    private DutyCombat? combat;
    private SimEnemy? usurper, oracle, fragment;
    private bool cleared;
    // The Fragment's HP is the stage's own, and what shattered it is kept until both bosses are down.
    private uint fragmentHp = FragmentOfFateEvidence.MaxHp;
    private uint? shatteredBy;
    private bool failedOnFragment;
    // The full duty's P4, as retail's in the ten P5 pulls of eight 2026-09 to 11 replays: each boss
    // stops at 1 HP and stays selectable until the enrage is due. One already there then turns
    // unselectable; one still above it casts, and falls as a hit to 1 HP cuts its bar. The stage
    // ends as both have fallen.
    private bool holdsForTheEnrage;
    private bool enrageDue;
    // From an enrage's snapshot until its hit has been settled: nothing falls or hands over before.
    private bool enragePending;

    // For the cutscene after it: both bosses stay for their part, and how long it runs depends on
    // whether the Usurper fell last with her Absolute Zero cut.
    internal SimEnemy? Usurper => usurper;
    internal SimEnemy? Oracle => oracle;
    internal bool UsurperFellLastInHerEnrage { get; private set; }
    // In all ten replayed pulls each plays its own hide 48-136ms after turning unselectable.
    internal const float HideAfterFalling = 0.09f;
    private readonly List<(SimEnemy Boss, ushort Timeline, float At)> hidesDue = [];

    public bool VictoryReached => cleared;

    internal uint FragmentHp => fragmentHp;
    internal uint? FragmentShatteredBy => shatteredBy;
    // For the full duty, whose one strat here leaves the Somber Dance tank to a setting.
    internal object DarklitSettings => darklit.SettingsOverrides;
    internal void DrawDarklitSettings() => darklit.DrawSettingsWithSomberDanceTank();

    public void DrawSettings()
    {
        ImGui.TextWrapped("Experimental P4 stage, from Materialization through the enrage, cleared as both bosses are brought down. HP, damage, healing "
                          + "and actions are uncalibrated prototype values. Player attacks use the Action sheet for targeting. Healing and mitigation use a limited kit.");
        ImGui.Text("Darklit Dragonsong");
        darklit.DrawSettings();
        ImGui.Text("Crystallize Time");
        crystallize.DrawSettings();
        Resources.DrawSettings();
    }

    public void Run(SimWorld worldParam, int? selectedAiParam)
    {
        world = worldParam;
        OnRunEnded();
        var ledger = new DutyCombat(world, Tuning);
        Resources.Apply(world, ledger);
        holdsForTheEnrage = false;
        Start(ledger, selectedAiParam);
    }

    // On the ledger an earlier stage of the same fight hands on, already continued with this Tuning.
    internal void RunOn(DutyCombat carried, SimWorld worldParam, int? selectedAiParam)
    {
        world = worldParam;
        OnRunEnded();
        holdsForTheEnrage = true;
        Start(carried, selectedAiParam);
    }

    private void Start(DutyCombat ledger, int? selectedAiParam)
    {
        selectedAi = selectedAiParam;
        active = null;
        usurper = oracle = fragment = null;
        cleared = false;
        (fragmentHp, shatteredBy, failedOnFragment) = (FragmentOfFateEvidence.MaxHp, null, false);
        (enrageDue, enragePending, UsurperFellLastInHerEnrage) = (false, false, false);
        hidesDue.Clear();
        combat = ledger;
        world.Combat = combat;
        if (selectedAi is not null) MoveBotsBetweenMechanics();

        world.Events.Add(0f, SpawnBosses);
        world.Events.Add(UsurperSelectableAt, () => usurper?.SetTargetable(true));
        world.Events.Add(MaterializationAt, () => usurper?.Cast(Actions.Materialization));
        world.Events.Add(FragmentFieldAt, () => world.Map.AddEffect(MapEffect.FragmentOfFateShow, MapEffect.FragmentOfFate));
        world.Events.Add(FragmentSpawnAt, StartFragment);
        world.Events.Add(DarklitAt, StartDarklit);
        world.Events.Add(FirstMornAfahAt, MornAfah);
        world.Events.Add(CrystallizeAt, StartCrystallize);
        world.Events.Add(SecondMornAfahAt, MornAfah);
        world.Events.Add(EnrageAt, Enrage);
    }

    // The JP scenarios bring their own strats. UNVERIFIED where the party stands outside them.
    private void MoveBotsBetweenMechanics()
    {
        FruP5CombatPreviewAi.CloseOnBossAfterMechanics(world, 0f);
        var ai = new AiManager(world);
        foreach (var at in new[] { FirstMornAfahAt, SecondMornAfahAt })
            ai.Move(at + StackAfterMornAfahStarts, () => AiMove.Create(Enumerable.Repeat((Vector2?)Vector2.Zero, 8).ToArray()).NaturalOrder(),
                arrivalTime: at + MornAfahSeconds - StackedBeforeMornAfahEnds);
    }

    // As the Darklit Dragonsong JP scenario spawns them, but for the Usurper, who opens to attacks
    // later. UNVERIFIED: where she stands until that scenario places her.
    private void SpawnBosses()
    {
        usurper = world.SpawnEnemy(new EnemySpawnConfig(
            BNpcBaseId: BNpcBaseId.UsurperP4,
            NameId: BNpcNameId.Usurper,
            Level: Level,
            EnemyList: EnemyListMode.Always,
            Placement: new Placement(Vector3.Zero, 0f),
            InitialModeAttributeFlags: 0xFC,
            LayoutId: LayoutId.UsurperP4));
        oracle = world.SpawnEnemy(new EnemySpawnConfig(
            BNpcBaseId: BNpcBaseId.OracleP4,
            NameId: BNpcNameId.Oracle,
            Level: Level,
            EnemyList: EnemyListMode.OnlyWhenVisible,
            Visibility: SpawnVisibility.HiddenUntilShown,
            Placement: new Placement(new Vector3(3.54f, 0, 0), MathF.PI / 4),
            LayoutId: LayoutId.OracleP4,
            Appearance: Appearance.Oracle));
        if (usurper is null || oracle is null)
        {
            world.Fail("The Usurper and the Oracle did not both spawn");
            return;
        }
        // Each has HP of its own. The Usurper stays at the damage floor until the Oracle falls too.
        combat?.BindBoss(usurper, hpFloor: UsurperHpFloor);
        combat?.AddTarget(oracle, Tuning.BossMaxHp, hpFloor: holdsForTheEnrage ? OracleHpFloorInTheDuty : 0);
    }

    // Its chip damage is the replay's own timeline and nothing else: a hit it survives that the area
    // geometry also reports is not settled a second time. UNVERIFIED: that a pull with other dodges
    // takes the same.
    // The part scenarios cast its second and third Edge of Oblivions, so the replay's first and fourth
    // are the stage's, on its clock from the spawn. It goes on casting once shattered, as those two do:
    // nothing here says what retail shows.
    private void StartFragment()
    {
        SpawnFragment();
        foreach (var (seconds, _, damage) in FragmentOfFateEvidence.Hits) world.Events.Add(seconds, () => HitFragment(damage));
        foreach (var edge in new[] { FragmentOfFateEvidence.FirstEdgeOfOblivionAfterSpawn, FragmentOfFateEvidence.FourthEdgeOfOblivionAfterSpawn })
            world.Events.Add(edge, () =>
            {
                if (combat is not { Closed: false } || cleared) return;
                fragment?.Cast(FruActions.EdgeOfOblivion);
                fragment?.CastFromHelper(FruActions.EdgeOfOblivionAnimation);
            });
    }

    private void HitFragment(uint damage)
    {
        if (combat is not { Closed: false } || shatteredBy is not null) return;
        fragmentHp -= Math.Min(fragmentHp, damage);
        ShowFragmentHp();
    }

    private void ShowFragmentHp()
    {
        if (fragment?.Proxy is { Exists: true } chara)
            fragment.ShowVitals((uint)Math.Ceiling((double)fragmentHp / FragmentOfFateEvidence.MaxHp * chara.MaxHealth), chara.Mana, 0);
    }

    // Shattered: no HP and no longer selectable, and it stays on the field, as the part scenarios still
    // cast from it. UNVERIFIED: what retail shows.
    private void ShatterFragment(uint actionId)
    {
        shatteredBy = actionId;
        fragmentHp = 0;
        fragment?.SetTargetable(false);
        ShowFragmentHp();
        DiagnosticLog.Warn($"[FRU P4] {Natives.Data.ActionName(actionId)} hit the Fragment of Fate and shattered it.");
    }

    // Whether the Fragment is there to carry on to P5: spawned, alive and not shattered.
    private bool FragmentStands => shatteredBy is null && fragmentHp > 0 && fragment is { IsActive: true, Dead: false };

    // The stage owns the Fragment: a hit on it that the prototype list doesn't name shatters it, which
    // ends nothing until both bosses are down, and the part scenarios are not told it was hit.
    private ActionResolved WithoutTheFragment(ActionResolved resolved)
    {
        if (fragment is null || !resolved.NpcHits.Contains(fragment)) return resolved;
        if (shatteredBy is null && !FragmentOfFateEvidence.Survived.Contains(resolved.Action.ActionId)) ShatterFragment(resolved.Action.ActionId);
        return resolved with { NpcHits = resolved.NpcHits.Where(npc => !ReferenceEquals(npc, fragment)).ToList() };
    }

    private void SpawnFragment() => fragment = world.SpawnEnemy(new EnemySpawnConfig(
        BNpcBaseId: BNpcBaseId.FragmentOfFate,
        NameId: BNpcNameId.FragmentOfFate,
        Level: Level,
        Targetable: true,
        EnemyList: EnemyListMode.Never,
        Placement: new Placement(FragmentPosition, 0f),
        DisplayFlags: 0x40003,
        LayoutId: LayoutId.FragmentOfFate,
        IsHostile: false,
        Statuses: [new(StatusId.Incurable)]));

    private void StartDarklit()
    {
        (darklit.ExistingUsurper, darklit.ExistingOracle, darklit.ExistingFragment) = (usurper, oracle, fragment);
        Start(darklit, selectedAi);
    }

    private void StartCrystallize()
    {
        (crystallize.ExistingUsurper, crystallize.ExistingOracle, crystallize.ExistingFragment) = (usurper, oracle, fragment);
        Start(crystallize, selectedAi is null ? null : 0);
    }

    private void Start(IScenario mechanic, int? mechanicAi)
    {
        activeStartedAt = world.Events.Elapsed;
        active = mechanic;
        mechanic.Run(world, mechanicAi);
    }

    private void MornAfah()
    {
        usurper?.Cast(Actions.MornAfah);
        if (oracle is { Dead: false }) oracle.Cast(Actions.Id.MornAfahOracle, animationLock: Actions.MornAfah.Cast.AnimationLock);
        world.Events.Add(Natives.Data.Action(Actions.Id.MornAfahUsurper)?.CastSeconds ?? MornAfahSeconds, () =>
        {
            if (combat is { Closed: false } running) ResolveMornAfah(running);
        });
    }

    // On the Usurper's tank: the MT, or the ST once the MT is down.
    private void ResolveMornAfah(DutyCombat running)
    {
        if (new[] { PartyRole.MainTank, PartyRole.OffTank }.Select(world.Party.Get).FirstOrDefault(m => m is not null && m.IsAlive()) is not { } tank) return;
        if (MathF.Abs(UsurperFraction(running) - OracleFraction(running)) <= MornAfahHpGap)
        {
            usurper?.CastFromHelper(Actions.MornAfahHit, tank);
            return;
        }
        usurper?.CastFromHelper(Actions.MornAfahUnbalanced, tank);
        world.Events.Add(Actions.MornAfahUnbalanced.Timing.DamageDelay + 1f, () =>
        {
            // Godmode spares everyone, and nothing else ends the run from here.
            if (world.Party.IsAlive) world.ReportMistake($"Morn Afah went off with the Usurper's and the Oracle's HP more than {MornAfahHpGap:P0} apart");
        });
    }

    private static float UsurperFraction(DutyCombat running) => (float)running.BossHp / running.Tuning.BossMaxHp;

    private float OracleFraction(DutyCombat running)
        => oracle is not null && running.TargetHp(oracle) is { } hp ? (float)hp / running.Tuning.BossMaxHp : 0f;

    private void Enrage()
    {
        if (holdsForTheEnrage)
        {
            EnrageInTheDuty();
            return;
        }
        usurper?.Cast(Actions.AbsoluteZero);
        if (oracle is { Dead: false }) oracle.Cast(Actions.Id.MemorysEnd, animationLock: Actions.AbsoluteZero.Cast.AnimationLock);
    }

    // One already at 1 HP casts nothing: BothFallenAtTheEnrage takes it down.
    private void EnrageInTheDuty()
    {
        enrageDue = true;
        if (combat is not { } running) return;
        if (running.BossHp > UsurperHpFloor) usurper?.Cast(Actions.AbsoluteZero);
        if (oracle is not null && running.TargetHp(oracle) > OracleHpFloorInTheDuty) oracle.Cast(Actions.MemorysEnd);
    }

    private bool BothFallenAtTheEnrage(DutyCombat running)
    {
        if (!enrageDue || enragePending || usurper is null || oracle is null) return false;
        var oracleWasDown = !oracle.Targetable;
        if (oracle.Targetable && running.TargetHp(oracle) <= OracleHpFloorInTheDuty)
        {
            Fall(oracle, CastCancelReason.SelfCancelled);
            Hide(oracle, TimelineId.OracleHide);
        }
        if (usurper.Targetable && running.BossHp <= UsurperHpFloor)
        {
            UsurperFellLastInHerEnrage = oracleWasDown && usurper.Casting.IsCasting && usurper.Casting.ActionId == Actions.Id.AbsoluteZero;
            Fall(usurper, CastCancelReason.Cancelled);
            Hide(usurper, TimelineId.UsurperHide);
        }
        return !usurper.Targetable && !oracle.Targetable;
    }

    // Kept until played, so the hand-over's cleared queue doesn't take one still due.
    private void Hide(SimEnemy boss, ushort timeline)
    {
        var due = (boss, timeline, world.Events.Elapsed + HideAfterFalling);
        hidesDue.Add(due);
        world.Events.Add(HideAfterFalling, () => PlayHide(due));
    }

    private void PlayHide((SimEnemy Boss, ushort Timeline, float At) due)
    {
        if (hidesDue.Remove(due)) due.Boss.PlayActionTimeline(due.Timeline);
    }

    // The replays' cancel log messages: 537 on the Usurper's bar, 538 on the Oracle's.
    private static void Fall(SimEnemy boss, CastCancelReason reason)
    {
        boss.CancelCast(reason);
        boss.SetTargetable(false);
    }

    private bool BothDown(DutyCombat running)
    {
        if (running.BossHp > UsurperHpFloor) return false;
        // UNVERIFIED: what retail does with one brought down while the other stands.
        if (usurper is { Targetable: true }) usurper.SetTargetable(false);
        return oracle is not null && running.TargetHp(oracle) == 0;
    }

    private void FailIfEnrageSpared()
    {
        enragePending = false;
        // Godmode spares everyone, and nothing else ends the run from here.
        if (world.Party.IsAlive) world.Fail("Enrage reached with the party alive");
    }

    // Each light party on its Akh Morn boss, until one boss is ahead of the other.
    private void SplitFire(DutyCombat running)
    {
        if (usurper is null || oracle is null) return;
        var usurperAhead = UsurperFraction(running) - OracleFraction(running);
        foreach (var member in world.Party.AllMembers())
        {
            if (member is not ISimPartyMember slot) continue;
            var onUsurper = MathF.Abs(usurperAhead) > SplitFireMargin ? usurperAhead > 0f : WithMainTank(slot.Role);
            running.SetFocus(member, onUsurper ? usurper : oracle);
        }
    }

    private static bool WithMainTank(PartyRole role)
        => role is PartyRole.MainTank or PartyRole.RegenHealer or PartyRole.MeleeDpsA or PartyRole.PhysRangedDps;

    public void Tick(float delta, float elapsed)
    {
        if (combat is not { Closed: false } running) return;
        active?.Tick(delta, world.Events.Elapsed - activeStartedAt);
        SplitFire(running);
        running.Tick(delta);
        if (!(holdsForTheEnrage ? BothFallenAtTheEnrage(running) : BothDown(running))) return;
        // Read every tick, so a Fragment lost after the clear but before the hand-over still fails, once.
        cleared = FragmentStands;
        if (cleared || failedOnFragment) return;
        // UNVERIFIED how retail shows it: without a Fragment standing, the fight is lost as the bosses fall.
        failedOnFragment = true;
        world.Fail(shatteredBy is { } by
            ? $"{Natives.Data.ActionName(by)} hit the Fragment of Fate and shattered it, so the fight is lost as the bosses fall"
            : "The Fragment of Fate was not standing as the bosses fell");
    }

    public void OnActionResolved(ActionResolved resolved)
    {
        if (combat is not { Closed: false }) return;
        resolved = WithoutTheFragment(resolved);
        if (resolved.Action == Actions.AbsoluteZero || resolved.Action == Actions.MemorysEnd)
        {
            // Both bars can end together; the run fails once.
            if (!enragePending) world.Events.Add(Actions.AbsoluteZero.Timing.DamageDelay + 1f, FailIfEnrageSpared);
            enragePending = true;
        }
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
        ClearTheField();
        OnRunEnded();
    }

    // The Oracle's own defeat already takes her away.
    private void ClearTheField(bool phaseChange = false)
    {
        foreach (var enemy in world.Children.OfType<SimEnemy>().ToList())
        {
            if (phaseChange) enemy.CancelForPhaseChange();
            else enemy.CancelCast(CastCancelReason.Cancelled);
        }
        foreach (var tether in world.Children.OfType<SimTether>().ToList()) tether.Despawn();
        foreach (var puddle in world.Children.OfType<SimEventObject>().ToList()) puddle.Despawn();
        foreach (var member in world.Party.AllMembers()) member.StopMoving();
        if (!phaseChange)
        {
            usurper?.FadeOut();
            return;
        }
        // The next stage brings its own actors. Both bosses stay for the cutscene, which takes them away.
        foreach (var enemy in world.Children.OfType<SimEnemy>().Where(enemy => !ReferenceEquals(enemy, usurper) && !ReferenceEquals(enemy, oracle)).ToList())
            enemy.Despawn();
    }

    // For a fight that goes on past this stage: as both bosses are brought down, the stage's own
    // teardown and every event still queued go, and the ledger is handed on open.
    internal DutyCombat? HandOver()
    {
        if (!cleared || !FragmentStands || combat is not { } carried) return null;
        world.Events.ClearPending();
        foreach (var due in hidesDue) world.Events.Add(due.At - world.Events.Elapsed, () => PlayHide(due));
        ClearTheField(phaseChange: true);
        combat = null;
        return carried;
    }

    public void OnRunEnded()
    {
        combat?.Dispose();
        if (world is not null && ReferenceEquals(world.Combat, combat)) world.Combat = null;
    }
}
