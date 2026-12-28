using System.Globalization;
using AnoMech.Scenarios;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P4UsurperAndOracle;
using static AnoMech.Scenarios.Fru.FruConstants;
using Actions = AnoMech.Scenarios.Fru.P4UsurperAndOracle.FruP4UsurperAndOracleActions;
using Stage = AnoMech.Scenarios.Fru.P4UsurperAndOracle.FruP4UsurperAndOracleScenario;

namespace AnoMech.Tests;

public class FruP4UsurperAndOracleScenarioTests
{
    private static int Count(SimTimeline timeline, string kind, uint id)
        => timeline.Rows.Count(row => row["kind"] == kind && row["id"] == id.ToString());

    [Test]
    public void TheP4StageStartsWithTheSelectedResources()
    {
        using var duty = new DutyHarness(typeof(Stage), debugBot: false) { SelectedAi = null };
        var resources = ((Stage)duty.Scenario).Resources;
        resources.StartingHpPercent = 50;
        resources.StartingMpPercent = 40;
        resources.StartingLimitBreakBars = 1;
        duty.Start();

        Assert.Multiple(() =>
        {
            Assert.That(duty.Combat.Hp(duty.Player), Is.EqualTo(duty.Combat.MaxHp(duty.Player) / 2));
            Assert.That(duty.Combat.Mp(duty.Player), Is.EqualTo(duty.Combat.Tuning.MaxMp * 40 / 100));
            Assert.That(duty.Game.World.Party.LimitBreak.Units, Is.EqualTo(10_000));
        });
    }

    [Test]
    public void TheFirstFragmentAppearsAfterMaterializationAndBeforeItsFirstEdge()
    {
        using var duty = new DutyHarness(typeof(Stage), debugBot: false) { SelectedAi = null };
        duty.Game.GodMode = true;
        duty.Start(seed: 11);
        duty.RunTo(34f);
        var rows = duty.Fake.Timeline.Rows;
        var materialization = duty.AbilityRows(Actions.Id.Materialization).Single();
        var fragment = rows.Single(row => row["kind"] == "spawn" && row["id"] == BNpcBaseId.FragmentOfFate.ToString());
        var firstEdge = rows.First(row => row["kind"] == "cast" && row["id"] == ActionId.EdgeOfOblivion.ToString()
            && row["actor"] == fragment["actor"]);
        static float Time(Dictionary<string, string> row) => float.Parse(row["t"], CultureInfo.InvariantCulture);
        var fragmentEffect = rows.FirstOrDefault(row => row["kind"] == "map_effect"
            && row["id"] == MapEffect.FragmentOfFate.ToString() && row["detail"].EndsWith("flags=0x20001", StringComparison.Ordinal));
        var opening = rows.Last(row => row["kind"] == "map_effect_snapshot" && Time(row) < Time(materialization));
        var fragmentOpeningState = opening["detail"]["states=".Length..].Split(',')[MapEffect.FragmentOfFate];

        Assert.Multiple(() =>
        {
            Assert.That(fragmentOpeningState, Is.EqualTo("4"));
            Assert.That(Time(fragment) - Time(materialization), Is.EqualTo(3.352f).Within(0.12f));
            Assert.That(Time(firstEdge) - Time(fragment), Is.EqualTo(7.903f).Within(0.12f));
            Assert.That(fragmentEffect, Is.Not.Null);
            if (fragmentEffect is not null)
                Assert.That(Time(fragment) - Time(fragmentEffect), Is.EqualTo(0.291f).Within(0.12f));
        });
    }

    [TestCase(11, 0)]
    [TestCase(22, 1)]
    [TestCase(33, 0)]
    public void TheJpStratClearsTheWholePhaseOnOneUsurperOneOracleAndOneFragment(int seed, int ai)
    {
        SimTimeline? timeline = null;
        var run = ScenarioRun.Execute(typeof(Stage), ai, seed, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.CasterDps,
            Probe = _ => timeline ??= ((FakeBattleCharas)Natives.BattleCharas).Timeline,
        });
        Assert.That(run.Passed, Is.True, run.ToString);

        var order = timeline!.Rows.Where(row => row["kind"] == "ability").Select(row => row["id"]).ToList();
        uint[] expected =
        [
            Actions.Id.Materialization, ActionId.AkhRhai, ActionId.DarklitDragonsong, ActionId.AkhMornUsurperHit, Actions.Id.MornAfahHit,
            ActionId.CrystallizeTimeOracle, ActionId.Quietus,
        ];
        var firsts = expected.Select(id => order.IndexOf(id.ToString())).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(firsts, Has.None.EqualTo(-1), "an action never went out");
            Assert.That(firsts, Is.Ordered, "out of order");
            Assert.That(Count(timeline, "ability", ActionId.AkhMornOracle), Is.EqualTo(2));
            Assert.That(Count(timeline, "ability", Actions.Id.MornAfahUsurper), Is.EqualTo(2));
            Assert.That(Count(timeline, "ability", Actions.Id.MornAfahHit), Is.EqualTo(2));
            Assert.That(Count(timeline, "ability", Actions.Id.AbsoluteZero), Is.Zero, "both fell before the enrage");
            Assert.That(Count(timeline, "spawn", BNpcBaseId.UsurperP4), Is.EqualTo(1));
            Assert.That(Count(timeline, "spawn", BNpcBaseId.OracleP4), Is.EqualTo(1));
            Assert.That(Count(timeline, "spawn", BNpcBaseId.FragmentOfFate), Is.EqualTo(1));
            Assert.That(Count(timeline, "spawn", BNpcBaseId.VisionOfGaia), Is.EqualTo(1));
        });
    }

    // The JP strat plays every seat, so nothing but what a test does itself goes wrong.
    private static DutyHarness WithTheJpStrat()
    {
        var duty = new DutyHarness(typeof(Stage));
        duty.Start();
        return duty;
    }

    [Test]
    public void EachBossHasItsOwnHpAndTheStageClearsOnlyOnceBothAreDown()
    {
        using var duty = WithTheJpStrat();
        duty.RunTo(Stage.UsurperSelectableAt + 3f);
        var oracle = duty.Enemies(BNpcBaseId.OracleP4).Single();
        var max = Stage.Tuning.BossMaxHp;
        Assert.Multiple(() =>
        {
            Assert.That(duty.Combat.BossHp, Is.LessThan(max), "the bots are on the Usurper");
            Assert.That(duty.Combat.TargetHp(oracle), Is.EqualTo(max));
            Assert.That(oracle.Targetable, Is.False);
        });

        duty.RunTo(Stage.DarklitAt + 14f);
        Assert.That(oracle.Targetable, Is.True);
        duty.Combat.DealBossDamage(max);
        duty.RunFor(0.5f);
        Assert.Multiple(() =>
        {
            Assert.That(duty.Combat.BossHp, Is.EqualTo(1u));
            Assert.That(duty.Combat.Boss!.Targetable, Is.False, "the Usurper takes no more at the floor");
            Assert.That(duty.Combat.TargetHp(oracle), Is.GreaterThan(0u));
            Assert.That(((IDutyScenario)duty.Scenario).VictoryReached, Is.False);
            Assert.That(duty.Game.Status, Is.Not.EqualTo(SessionStatus.Succeeded));
        });

        duty.Combat.DealDamage(oracle, max);
        duty.RunFor(0.5f);
        Assert.That(oracle.Dead, Is.True);
        Assert.That(duty.Game.Status, Is.EqualTo(SessionStatus.Succeeded));
    }

    [Test]
    public void KeepGoingContinuesToCrystallizeTimeAfterUnbalancedMornAfah()
    {
        using var duty = WithTheJpStrat();
        Plugin.Config.KeepGoingAfterHits = true;
        duty.RunTo(Stage.FirstMornAfahAt + 5.5f);
        duty.Combat.DealBossDamage((uint)(Stage.Tuning.BossMaxHp * (Stage.MornAfahHpGap + 0.03f)));
        duty.RunTo(Stage.SecondMornAfahAt);
        Assert.That(duty.Game.PracticeIssues.Any(issue => issue.Description.Contains("Morn Afah went off")), Is.True);
        Assert.That(duty.AbilityCount(ActionId.CrystallizeTimeOracle), Is.EqualTo(1));
        Assert.That(duty.Game.Status, Is.EqualTo(SessionStatus.RunningWithMistake));
    }

    [Test]
    public void MornAfahEndsARunWhoseBossesAreMoreThanFivePercentApart()
    {
        using var duty = WithTheJpStrat();
        // Too late in the bar for the bots to level the two again.
        duty.RunTo(Stage.FirstMornAfahAt + 5.5f);
        duty.Game.GodMode = true;
        duty.Combat.DealBossDamage((uint)(Stage.Tuning.BossMaxHp * (Stage.MornAfahHpGap + 0.03f)));
        duty.RunTo(Stage.FirstMornAfahAt + 10f);
        Assert.Multiple(() =>
        {
            Assert.That(duty.AbilityCount(Actions.Id.MornAfahHit), Is.EqualTo(1));
            Assert.That(duty.Game.LastRun!.Issues.Any(issue => issue.Description.Contains("Morn Afah went off")), Is.True);
            Assert.That(duty.Game.Status, Is.Not.EqualTo(SessionStatus.Succeeded).And.Not.EqualTo(SessionStatus.CompletedWithMistake));
        });
    }

    // The bots go down once the last mechanic is over, with both bosses still standing.
    [Test]
    public void TheEnrageEndsARunThatLeavesTheBossesStanding()
    {
        using var duty = WithTheJpStrat();
        duty.RunTo(Stage.SecondMornAfahAt + 7.5f);
        Assert.That(duty.AbilityCount(Actions.Id.MornAfahHit), Is.EqualTo(2), "bosses level with each other pass both checks");
        duty.KillAllBots();
        duty.Game.GodMode = true;
        duty.RunTo(Stage.EnrageAt);
        // As the enrage lands; the god-moded player's rolled hits after it may yet fell the Oracle.
        var standing = !duty.Enemies(BNpcBaseId.OracleP4).Single().Dead;
        duty.RunTo(Stage.EnrageAt + 13f);
        Assert.Multiple(() =>
        {
            Assert.That(standing, Is.True);
            Assert.That(duty.AbilityCount(Actions.Id.AbsoluteZero), Is.EqualTo(1));
            Assert.That(duty.Game.LastRun!.Issues.Any(issue => issue.Description.Contains("Enrage")), Is.True);
            Assert.That(duty.Game.Status, Is.Not.EqualTo(SessionStatus.Succeeded).And.Not.EqualTo(SessionStatus.CompletedWithMistake));
        });
    }

    [Test]
    public void TheLedgerIsHandedOnOpenOnceBothAreDown()
    {
        using var duty = WithTheJpStrat();
        var stage = (Stage)duty.Scenario;
        var ledger = duty.Combat;
        Assert.That(stage.HandOver(), Is.Null);
        duty.RunTo(Stage.DarklitAt + 14f);
        ledger.DealBossDamage(Stage.Tuning.BossMaxHp);
        ledger.DealDamage(duty.Enemies(BNpcBaseId.OracleP4).Single(), Stage.Tuning.BossMaxHp);
        ((IScenario)stage).Tick(DutyHarness.FrameSeconds, duty.Game.World.Events.Elapsed);
        Assert.Multiple(() =>
        {
            Assert.That(stage.HandOver(), Is.SameAs(ledger));
            Assert.That(ledger.Closed, Is.False);
            Assert.That(duty.Game.World.Combat, Is.SameAs(ledger));
        });
    }
}
