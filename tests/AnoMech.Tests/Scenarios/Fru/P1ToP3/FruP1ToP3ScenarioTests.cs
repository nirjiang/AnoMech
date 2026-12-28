using System.Globalization;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P1Fatebreaker;
using AnoMech.Scenarios.Fru.P1ToP3;
using AnoMech.Scenarios.Fru.P2Usurper;
using AnoMech.Scenarios.Fru.P3Oracle;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

// With no strat running: the party stands where it spawned, and each boss and crystal falls when a test says.
public class FruP1ToP3ScenarioTests
{
    private const string Cause = "test";

    private static int Spawned(DutyHarness duty, uint baseId)
        => duty.Fake.Timeline.Rows.Count(row => row["kind"] == "spawn" && row["id"] == baseId.ToString());

    // Under godmode to the Ice Veil's fall, and one frame on: the handover.
    private static DutyHarness StartAtTheIceVeilsFall()
    {
        var duty = new DutyHarness(typeof(FruP1ToP3Scenario), PartyRole.CasterDps, debugBot: false) { SelectedAi = null };
        duty.Game.GodMode = true;
        duty.Start();
        duty.RunFor(2f);
        var combat = duty.Combat;
        combat.DealBossDamage(combat.BossHp);
        duty.RunUntil(() => combat.Boss?.BNpcBaseId == BNpcBaseId.UsurperP2, 5f, "the Usurper");
        var usurperAt = duty.Now();
        duty.RunTo(usurperAt + 189f);
        combat.DealBossDamage(combat.BossHp);
        duty.RunTo(usurperAt + FruP2UsurperState.CrystalsOpenAt + 0.5f);
        foreach (var light in duty.Enemies(BNpcBaseId.CrystalOfLight).ToList())
            combat.DealDamage(light, FruP2UsurperScenario.LightCrystalHp);
        duty.RunFor(0.5f);
        combat.DealDamage(duty.Enemies(BNpcBaseId.IceVeil).Single(), FruP2UsurperScenario.IceVeilHp);
        duty.Frame();
        duty.Frame();
        return duty;
    }

    [Test]
    public void TheOracleOpensToAttacksJustBeforeHellsJudgmentAfterTheIceVeilFalls()
    {
        using var duty = StartAtTheIceVeilsFall();
        var fellAt = duty.Now() - 2 * DutyHarness.FrameSeconds;
        duty.RunUntil(() => duty.Enemies(BNpcBaseId.OracleP3).Any(), 28f, "the P3 Oracle");
        var oracle = duty.Enemies(BNpcBaseId.OracleP3).Single();
        var actor = DutyHarness.Id(oracle);
        duty.Player.SetPosition(oracle.Position + Vector3.UnitZ);
        duty.RunTo(fellAt + 26f);

        var combat = duty.Combat;
        var attack = DutyActions.Of(DutyCombat.JobOf(duty.Player)!.Value).First(a => a.Kind == DutyActionKind.Damage);
        var attackAt26 = combat.Validate(duty.Player, attack, (ulong)oracle.GameObjectId);
        duty.RunTo(fellAt + 27.9f);
        var timeline = duty.Fake.Timeline.Rows;
        static float Time(Dictionary<string, string> row) => float.Parse(row["t"], CultureInfo.InvariantCulture);
        var open = timeline.First(row => Time(row) >= fellAt && row["kind"] == "ac" && row["actor"] == actor
            && row["id"] == "0x36" && row["p"] == "0x1");
        var cast = timeline.Single(row => row["kind"] == "cast" && row["actor"] == actor && row["id"] == ActionId.HellsJudgment.ToString());
        Assert.Multiple(() =>
        {
            Assert.That(attackAt26, Is.EqualTo(DutyActionRefusal.Untargetable));
            Assert.That(Time(open) - fellAt, Is.InRange(27.5f, 27.75f));
            Assert.That(Time(cast) - fellAt, Is.InRange(27.57f, 27.84f));
            Assert.That(Time(cast) - Time(open), Is.InRange(0.049f, 0.178f));
            Assert.That(Spawned(duty, BNpcBaseId.OracleP3), Is.EqualTo(1));
            Assert.That(oracle.Targetable, Is.True);
        });
    }

    [Test]
    public void TheIceVeilsFallHandsTheSameLedgerToOneOracleAndDropsWhatP2HadQueued()
    {
        using var duty = StartAtTheIceVeilsFall();
        var combat = duty.Combat;
        var player = duty.Player;
        combat.SetMp(player, 1_000);
        var hp = combat.Hp(player);
        var fellAt = duty.Now();
        var blizzards = duty.AbilityCount(ActionId.SinboundBlizzard);
        var storms = duty.AbilityCount(ActionId.HiemalStormHit);

        duty.RunFor(FruP3OracleScenario.OracleArrivesAt + 1f);
        Assert.Multiple(() =>
        {
            Assert.That(duty.Combat, Is.SameAs(combat));
            Assert.That(combat.Closed, Is.False);
            Assert.That(combat.Boss?.BNpcBaseId, Is.EqualTo(BNpcBaseId.OracleP3));
            Assert.That(combat.Tuning.BossMaxHp, Is.EqualTo(FruP3OracleScenario.Tuning.BossMaxHp));
            Assert.That(combat.BossHp, Is.LessThanOrEqualTo(FruP3OracleScenario.Tuning.BossMaxHp).And.GreaterThan(FruP3OracleScenario.Tuning.BossMaxHp * 9 / 10));
            Assert.That(combat.Hp(player), Is.EqualTo(hp), "no free heal");
            Assert.That(combat.Mp(player), Is.GreaterThanOrEqualTo(1_000u).And.LessThan(combat.Tuning.MaxMp), "no free MP");
            Assert.That(duty.Now(), Is.EqualTo(fellAt + FruP3OracleScenario.OracleArrivesAt + 1f).Within(0.1f), "the run clock continues through the handover");
            Assert.That(duty.Enemies(BNpcBaseId.UsurperP2).Concat(duty.Enemies(BNpcBaseId.CrystalOfDarkness)).Concat(duty.Enemies(BNpcBaseId.IceVeil)), Is.Empty);
        });

        duty.RunFor(FruP3OracleScenario.RelativityAt - FruP3OracleScenario.OracleArrivesAt + 20f);
        Assert.Multiple(() =>
        {
            Assert.That(Spawned(duty, BNpcBaseId.OracleP3), Is.EqualTo(1));
            Assert.That(Spawned(duty, BNpcBaseId.UsurperP2), Is.EqualTo(1));
            Assert.That(duty.AbilityCount(ActionId.HellsJudgment), Is.EqualTo(1));
            Assert.That(duty.AbilityCount(ActionId.UltimateRelativity), Is.EqualTo(1));
            Assert.That(duty.AbilityCount(ActionId.SinboundBlizzard), Is.EqualTo(blizzards), "P2's queue went with it");
            Assert.That(duty.AbilityCount(ActionId.HiemalStormHit), Is.EqualTo(storms));
            Assert.That(duty.AbilityCount(ActionId.EndlessIceAge), Is.Zero);
            Assert.That(duty.Starts, Is.EqualTo(1));
            Assert.That(duty.Game.Status, Is.Not.EqualTo(SessionStatus.Succeeded), "the Ice Veil's fall is not the clear");
        });
    }

    [Test]
    public void ARestartFromTheOracleStageBeginsAgainInP1WithoutItsEvents()
    {
        using var duty = StartAtTheIceVeilsFall();
        var first = duty.Combat;
        duty.RunFor(FruP3OracleScenario.OracleArrivesAt + 1f);
        Assert.That(first.Boss?.BNpcBaseId, Is.EqualTo(BNpcBaseId.OracleP3));

        duty.Game.GodMode = false;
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
            Assert.That(duty.Combat.Tuning.BossMaxHp, Is.EqualTo(FruP1FatebreakerScenario.DefaultTuning.BossMaxHp));
            Assert.That(Spawned(duty, BNpcBaseId.OracleP3), Is.EqualTo(1));
            Assert.That(duty.AbilityCount(ActionId.HellsJudgment), Is.Zero, "the first run's Oracle stage left nothing queued");
        });
    }

    [Test]
    public void AnEnrageInP2EndsItThere()
    {
        using var duty = new DutyHarness(typeof(FruP1ToP3Scenario), PartyRole.CasterDps, debugBot: false) { SelectedAi = null };
        duty.Game.GodMode = true;
        duty.Start();
        duty.RunFor(2f);
        var combat = duty.Combat;
        combat.DealBossDamage(combat.BossHp);
        duty.RunUntil(() => combat.Boss?.BNpcBaseId == BNpcBaseId.UsurperP2, 5f, "the Usurper");
        // As Absolute Zero's enrage reports itself under godmode.
        duty.RunTo(duty.Now() + 195f);
        Assert.Multiple(() =>
        {
            Assert.That(duty.Game.LastRun!.Issues.Any(issue => issue.Description.Contains("Absolute Zero")), Is.True);
            Assert.That(Spawned(duty, BNpcBaseId.OracleP3), Is.Zero);
            Assert.That(duty.Starts, Is.EqualTo(1));
        });
    }

    [TestCase(0)]
    [TestCase(1)]
    public void TheJpStratClearsAllThreeStagesInOneRun(int strat)
    {
        SimTimeline? timeline = null;
        var run = ScenarioRun.Execute(typeof(FruP1ToP3Scenario), strat, 11, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.CasterDps,
            Probe = _ => timeline ??= ((FakeBattleCharas)Natives.BattleCharas).Timeline,
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.Multiple(() =>
        {
            Assert.That(timeline!.Rows.Count(row => row["kind"] == "spawn" && row["id"] == BNpcBaseId.IceVeil.ToString()), Is.EqualTo(1));
            Assert.That(timeline.Rows.Count(row => row["kind"] == "spawn" && row["id"] == BNpcBaseId.OracleP3.ToString()), Is.EqualTo(1));
            Assert.That(timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == ActionId.MemorysEndHit.ToString()), Is.EqualTo(1));
        });
    }
}
