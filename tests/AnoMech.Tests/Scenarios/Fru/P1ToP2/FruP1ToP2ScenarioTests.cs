using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P1Fatebreaker;
using AnoMech.Scenarios.Fru.P1ToP2;
using AnoMech.Scenarios.Fru.P2Usurper;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

// With no strat running: the party stands where it spawned, and the Fatebreaker falls when a test says.
public class FruP1ToP2ScenarioTests
{
    private const string Cause = "test";

    private static DutyHarness Start(bool godMode, PartyRole role = PartyRole.CasterDps)
    {
        var duty = new DutyHarness(typeof(FruP1ToP2Scenario), role, debugBot: false) { SelectedAi = null };
        duty.Game.GodMode = godMode;
        duty.Start();
        return duty;
    }

    private static int Spawned(DutyHarness duty, uint baseId)
        => duty.Fake.Timeline.Rows.Count(row => row["kind"] == "spawn" && row["id"] == baseId.ToString());

    [Test]
    public void TheFatebreakersDefeatHandsTheSameLedgerToOneUsurperAndDropsWhatP1HadQueued()
    {
        using var duty = Start(godMode: true, PartyRole.MainTank);
        duty.RunFor(5f);
        var combat = duty.Combat;
        var player = duty.Player;
        combat.SetMp(player, 1_000);
        combat.Commit(player, 40_000);
        var hp = combat.Hp(player);
        var mitigation = DutyActions.Of(DutyCombat.JobOf(player)!.Value).First(a => a.Kind == DutyActionKind.SelfMitigation);
        Assert.That(combat.BotUse(player, mitigation, player), Is.EqualTo(DutyActionRefusal.None));
        var cooldown = combat.Cooldown(player, mitigation);

        var defeatedAt = duty.Now();
        combat.DealBossDamage(combat.BossHp);
        duty.RunFor(2f);
        Assert.Multiple(() =>
        {
            Assert.That(duty.Combat, Is.SameAs(combat));
            Assert.That(combat.Closed, Is.False);
            Assert.That(combat.BossDefeated, Is.False);
            Assert.That(combat.Boss?.BNpcBaseId, Is.EqualTo(BNpcBaseId.UsurperP2));
            Assert.That(combat.BossHp, Is.EqualTo(FruP2UsurperScenario.Tuning.BossMaxHp));
            Assert.That(combat.Hp(player), Is.EqualTo(hp), "no free heal");
            Assert.That(combat.Mp(player), Is.GreaterThanOrEqualTo(1_000u).And.LessThan(combat.Tuning.MaxMp), "no free MP");
            Assert.That(combat.Cooldown(player, mitigation), Is.EqualTo(cooldown - 2f).Within(0.1f));
            Assert.That(duty.Now(), Is.EqualTo(defeatedAt + 2f).Within(0.1f), "the run clock continues through the handover");
        });

        duty.RunFor(28f);
        Assert.Multiple(() =>
        {
            Assert.That(Spawned(duty, BNpcBaseId.UsurperP2), Is.EqualTo(1));
            Assert.That(duty.AbilityCount(ActionId.QuadrupleSlapFirst), Is.EqualTo(1));
            Assert.That(duty.AbilityCount(ActionId.CyclonicBreakFirst), Is.Zero, "P1's queue went with it");
            Assert.That(duty.AbilityCount(ActionId.PowderMarkTrail), Is.Zero);
            Assert.That(duty.Starts, Is.EqualTo(1));
            Assert.That(duty.Game.Status, Is.Not.EqualTo(SessionStatus.Succeeded), "the Fatebreaker's defeat is not the clear");
        });
    }

    [Test]
    public void ProvokeKeepsItsRemainingCooldownWhenTheUsurperSpawns()
    {
        using var duty = Start(godMode: true, PartyRole.OffTank);
        duty.RunFor(2f);
        duty.PlaceAll(0f, 5f);
        var combat = duty.Combat;
        duty.Press(FruP1Enmity.ProvokeActionId, combat.Boss!);
        Assert.That(combat.Recasting(duty.Player, FruP1Enmity.ProvokeActionId), Is.True);

        combat.DealBossDamage(combat.BossHp);
        duty.RunFor(2f);
        Assert.That(combat.Boss?.BNpcBaseId, Is.EqualTo(BNpcBaseId.UsurperP2));
        Assert.That(combat.Recasting(duty.Player, FruP1Enmity.ProvokeActionId), Is.True);
        duty.Press(FruP1Enmity.ProvokeActionId, combat.Boss!);

        duty.RunUntil(() => duty.AbilityCount(ActionId.QuadrupleSlapFirst) == 1, 20f, "the first Slap");
        Assert.That(duty.AbilityRows(ActionId.QuadrupleSlapFirst).Single()["targets"],
            Is.EqualTo(DutyHarness.Id(duty.Member(PartyRole.MainTank))));
    }

    [Test]
    public void TheJpStratClearsBothStagesInOneRun()
    {
        SimTimeline? timeline = null;
        var run = ScenarioRun.Execute(typeof(FruP1ToP2Scenario), 0, 11, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.CasterDps,
            Probe = _ => timeline ??= ((FakeBattleCharas)Natives.BattleCharas).Timeline,
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(timeline!.Rows.Count(row => row["kind"] == "spawn" && row["id"] == BNpcBaseId.IceVeil.ToString()), Is.EqualTo(1));
    }

    [Test]
    public void AHelperWaitingToReleaseIsFreedWithoutItsP1HitLanding()
    {
        using var duty = Start(godMode: true);
        duty.RunFor(2f);
        var helper = duty.Game.World.Children.OfType<SimEnemy>().First(enemy => enemy.SpawnConfig.Visibility == SpawnVisibility.InvisibleHelper);
        helper.Cast(new EnemyAction(ActionId.AbsoluteZeroHit)
        {
            Cast = new() { CastSecondsOverride = 0.15f },
            Timing = new() { DamageDelay = 0.4f },
            Effects = [EnemyActionEffects.Damage()],
        }, duty.Player);
        duty.RunFor(0.2f);
        Assert.That(helper.BusyFor, Is.EqualTo(float.PositiveInfinity));
        Assert.That(duty.AbilityCount(ActionId.AbsoluteZeroHit), Is.Zero);
        var hp = duty.Combat.Hp(duty.Player);

        duty.Combat.DealBossDamage(duty.Combat.BossHp);
        duty.RunFor(1f);
        Assert.Multiple(() =>
        {
            Assert.That(helper.BusyFor, Is.LessThan(float.PositiveInfinity));
            Assert.That(duty.AbilityCount(ActionId.AbsoluteZeroHit), Is.Zero);
            Assert.That(duty.Combat.Hp(duty.Player), Is.EqualTo(hp));
            Assert.That(Spawned(duty, BNpcBaseId.UsurperP2), Is.EqualTo(1));
        });
    }

    [Test]
    public void AWipeRestartsInP1AndAReportedFailureKeepsALaterKillFromMovingOn()
    {
        using var duty = Start(godMode: false);
        duty.RunFor(2f);
        duty.Player.Die(SimCharacterDeathExtensions.Environment, Cause);
        duty.Frame();
        duty.Game.GodMode = true;
        duty.RunFor(1f);
        Assert.Multiple(() =>
        {
            Assert.That(duty.Starts, Is.EqualTo(2));
            Assert.That(duty.Combat.Boss?.BNpcBaseId, Is.EqualTo(BNpcBaseId.Fatebreaker));
            Assert.That(Spawned(duty, BNpcBaseId.UsurperP2), Is.Zero);
        });

        // As the enrage reports itself under godmode.
        duty.Game.World.Fail("Enrage reached with the party alive");
        duty.Combat.DealBossDamage(duty.Combat.BossHp);
        duty.RunFor(3f);
        Assert.Multiple(() =>
        {
            Assert.That(duty.Combat.BossDefeated, Is.True);
            Assert.That(Spawned(duty, BNpcBaseId.UsurperP2), Is.Zero);
            Assert.That(duty.Starts, Is.EqualTo(2));
        });
    }

    [Test]
    public void ARestartFromTheUsurperStageBeginsAgainInP1WithoutItsEvents()
    {
        using var duty = Start(godMode: false);
        duty.RunFor(2f);
        var first = duty.Combat;
        first.DealBossDamage(first.BossHp);
        duty.RunFor(2f);
        Assert.That(first.Boss?.BNpcBaseId, Is.EqualTo(BNpcBaseId.UsurperP2));

        duty.Player.Die(SimCharacterDeathExtensions.Environment, Cause);
        duty.Frame();
        duty.Game.GodMode = true;
        duty.RunFor(20f);
        Assert.Multiple(() =>
        {
            Assert.That(duty.Starts, Is.EqualTo(2));
            Assert.That(first.Closed, Is.True);
            Assert.That(duty.Combat, Is.Not.SameAs(first));
            Assert.That(duty.Combat.Boss?.BNpcBaseId, Is.EqualTo(BNpcBaseId.Fatebreaker));
            Assert.That(duty.Combat.BossHp, Is.LessThanOrEqualTo(FruP1FatebreakerScenario.DefaultTuning.BossMaxHp));
            Assert.That(duty.Combat.Tuning.BossMaxHp, Is.EqualTo(FruP1FatebreakerScenario.DefaultTuning.BossMaxHp));
            Assert.That(Spawned(duty, BNpcBaseId.UsurperP2), Is.EqualTo(1));
            Assert.That(duty.AbilityCount(ActionId.QuadrupleSlapFirst), Is.Zero, "the first run's Usurper stage left nothing queued");
        });
    }
}
