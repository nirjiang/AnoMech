using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.P4UsurperAndOracle;
using static AnoMech.Scenarios.Fru.FruConstants;
using Stage = AnoMech.Scenarios.Fru.P4UsurperAndOracle.FruP4UsurperAndOracleScenario;

namespace AnoMech.Tests;

// The Fragment of Fate on the whole P4 stage, against the 7.58 replay's hits on it.
public class FruP4FragmentOfFateTests
{
    private const float AfterBothHaveSpawned = 14f;

    private static DutyHarness WithTheJpStrat(PartyRole seat = PartyRole.CasterDps, bool debugBot = true, JobId? job = null)
    {
        var duty = new DutyHarness(typeof(Stage), seat, debugBot, job is { } j ? (byte)j : null);
        duty.Start();
        return duty;
    }

    private static uint ShownHp(SimEnemy fragment)
    {
        var chara = (FakeBattleChara)fragment.Proxy!;
        return (uint)Math.Ceiling((double)chara.Health / chara.MaxHealth * FragmentOfFateEvidence.MaxHp);
    }

    [Test]
    public void TheReplaysHitsTakeItDownToWhatThePullLeftItAndItStaysUp()
    {
        Assert.That(FragmentOfFateEvidence.MaxHp - FragmentOfFateEvidence.Hits.Sum(hit => hit.Damage), Is.EqualTo(FragmentOfFateEvidence.HpAfterReplay));
        using var duty = WithTheJpStrat();
        var stage = (Stage)duty.Scenario;
        duty.RunTo(Stage.FragmentSpawnAt + 25f);
        Assert.That(stage.FragmentHp, Is.EqualTo(FragmentOfFateEvidence.MaxHp - 16_118), "Darklit Dragonsong's hit at 23.8s");

        duty.RunTo(Stage.FragmentSpawnAt + 44f);
        Assert.That(stage.FragmentHp, Is.EqualTo(FragmentOfFateEvidence.MaxHp - 2 * 16_118), "and Hallowed Wings at 43.2s");

        duty.RunTo(Stage.FragmentSpawnAt + 134f);
        var fragment = duty.Enemies(BNpcBaseId.FragmentOfFate).Single();
        Assert.Multiple(() =>
        {
            Assert.That(stage.FragmentHp, Is.EqualTo(FragmentOfFateEvidence.HpAfterReplay));
            Assert.That(stage.FragmentShatteredBy, Is.Null);
            Assert.That(fragment.Dead, Is.False);
            Assert.That(ShownHp(fragment), Is.EqualTo(FragmentOfFateEvidence.HpAfterReplay).Within(1), "on its own bar");
        });
    }

    [Test]
    public void ASurvivedHitTheAreaAlsoReportsIsNotSettledASecondTime()
    {
        using var duty = WithTheJpStrat();
        var stage = (Stage)duty.Scenario;
        duty.RunTo(Stage.FragmentSpawnAt + 1f);
        var fragment = duty.Enemies(BNpcBaseId.FragmentOfFate).Single();
        var oracle = duty.Enemies(BNpcBaseId.OracleP4).Single();

        ((IScenario)stage).OnActionResolved(new ActionResolved(new EnemyAction(ActionId.Maelstrom), oracle, oracle.Placement(), [], [fragment], [], 0f));

        Assert.Multiple(() =>
        {
            Assert.That(stage.FragmentHp, Is.EqualTo(FragmentOfFateEvidence.MaxHp));
            Assert.That(stage.FragmentShatteredBy, Is.Null);
        });
    }

    [Test]
    public void ASpiritTakerBaitedOntoItShattersItAndNothingEndsUntilBothBossesAreDown()
    {
        using var duty = WithTheJpStrat();
        var stage = (Stage)duty.Scenario;
        duty.RunTo(Stage.DarklitAt + AfterBothHaveSpawned);
        duty.Game.GodMode = true;
        var fragment = duty.Enemies(BNpcBaseId.FragmentOfFate).Single();
        var oracle = duty.Enemies(BNpcBaseId.OracleP4).Single();
        var baited = duty.Member(PartyRole.MeleeDpsA);
        baited.SetPosition(fragment.Position + 2f * Vector3.UnitX);
        duty.Frame();
        oracle.Cast(FruActions.SpiritTaker, baited);
        duty.RunFor(2f);

        Assert.Multiple(() =>
        {
            Assert.That(stage.FragmentShatteredBy, Is.EqualTo(ActionId.SpiritTaker));
            Assert.That(stage.FragmentHp, Is.Zero);
            Assert.That(ShownHp(fragment), Is.Zero, "on its own bar");
            Assert.That(fragment.Targetable, Is.False);
            Assert.That(fragment.Dead, Is.False, "the part scenarios still cast from it");
            Assert.That(duty.Game.LastRun?.Issues ?? [], Is.Empty, "practice goes on");
            Assert.That(duty.Game.Status, Is.Not.EqualTo(SessionStatus.Failed));
        });

        duty.Combat.DealBossDamage(Stage.Tuning.BossMaxHp);
        duty.Combat.DealDamage(oracle, Stage.Tuning.BossMaxHp);
        duty.RunFor(1f);
        Assert.Multiple(() =>
        {
            Assert.That(duty.Game.LastRun!.Issues.Any(issue => issue.Description.Contains("Fragment of Fate")), Is.True);
            Assert.That(((IDutyScenario)stage).VictoryReached, Is.False, "not on to P5");
            Assert.That(stage.HandOver(), Is.Null);
            Assert.That(duty.Game.Status, Is.Not.EqualTo(SessionStatus.Succeeded));
        });
    }

    [Test]
    public void ASpiritTakerBaitedAwayFromItLeavesItWholeAndTheBossesFallToP5()
    {
        using var duty = WithTheJpStrat();
        var stage = (Stage)duty.Scenario;
        duty.RunTo(Stage.DarklitAt + AfterBothHaveSpawned);
        duty.Game.GodMode = true;
        var fragment = duty.Enemies(BNpcBaseId.FragmentOfFate).Single();
        var oracle = duty.Enemies(BNpcBaseId.OracleP4).Single();
        duty.Member(PartyRole.MeleeDpsB).SetPosition(fragment.Position + 2f * Vector3.UnitX);
        var baited = duty.Member(PartyRole.MeleeDpsA);
        baited.SetPosition(new Vector3(12f, 0f, 8f));
        duty.Frame();
        oracle.Cast(FruActions.SpiritTaker, baited);
        duty.RunFor(2f);
        Assert.That(stage.FragmentShatteredBy, Is.Null, "someone beside it is not who it was baited on");

        duty.Combat.DealBossDamage(Stage.Tuning.BossMaxHp);
        duty.Combat.DealDamage(oracle, Stage.Tuning.BossMaxHp);
        duty.RunFor(1f);
        Assert.Multiple(() =>
        {
            Assert.That(duty.Game.Status, Is.EqualTo(SessionStatus.Succeeded));
            Assert.That(stage.HandOver(), Is.Not.Null);
        });
    }

    [Test]
    public void AShatterIsJudgedWhateverPartIsRunning()
    {
        using var duty = WithTheJpStrat();
        var stage = (Stage)duty.Scenario;
        duty.RunTo(Stage.FragmentSpawnAt + 1f);
        Assert.That(duty.Game.World.Combat, Is.Not.Null);
        var fragment = duty.Enemies(BNpcBaseId.FragmentOfFate).Single();
        var oracle = duty.Enemies(BNpcBaseId.OracleP4).Single();

        // Before Darklit Dragonsong starts there is no part running to pass it on to.
        ((IScenario)stage).OnActionResolved(new ActionResolved(FruActions.SpiritTaker, oracle, oracle.Placement(), [], [fragment], [], 0f));

        Assert.Multiple(() =>
        {
            Assert.That(stage.FragmentShatteredBy, Is.EqualTo(ActionId.SpiritTaker));
            Assert.That(stage.FragmentHp, Is.Zero);
            Assert.That(fragment.Targetable, Is.False);
        });
    }

    [Test]
    public void BothBossesDownWithoutAStandingFragmentIsNoClear()
    {
        using var duty = WithTheJpStrat();
        var stage = (Stage)duty.Scenario;
        duty.RunTo(Stage.DarklitAt + AfterBothHaveSpawned);
        duty.Game.GodMode = true;
        duty.Enemies(BNpcBaseId.FragmentOfFate).Single().Despawn();
        var oracle = duty.Enemies(BNpcBaseId.OracleP4).Single();
        duty.Combat.DealBossDamage(Stage.Tuning.BossMaxHp);
        duty.Combat.DealDamage(oracle, Stage.Tuning.BossMaxHp);
        duty.RunFor(1f);

        Assert.Multiple(() =>
        {
            Assert.That(duty.Game.LastRun!.Issues.Any(issue => issue.Description.Contains("not standing")), Is.True);
            Assert.That(((IDutyScenario)stage).VictoryReached, Is.False);
            Assert.That(stage.HandOver(), Is.Null);
            Assert.That(duty.Game.Status, Is.Not.EqualTo(SessionStatus.Succeeded));
        });
    }

    [Test]
    public void BothBossesDownBeforeTheFragmentHasSpawnedIsNoClear()
    {
        using var duty = WithTheJpStrat();
        var stage = (Stage)duty.Scenario;
        duty.RunTo(1f);
        duty.Game.GodMode = true;
        duty.Combat.DealBossDamage(Stage.Tuning.BossMaxHp);
        duty.Combat.DealDamage(duty.Enemies(BNpcBaseId.OracleP4).Single(), Stage.Tuning.BossMaxHp);
        duty.RunFor(1f);

        Assert.Multiple(() =>
        {
            Assert.That(duty.Enemies(BNpcBaseId.FragmentOfFate), Is.Empty);
            Assert.That(((IDutyScenario)stage).VictoryReached, Is.False);
            Assert.That(duty.Game.Status, Is.Not.EqualTo(SessionStatus.Succeeded));
        });
    }

    [Test]
    public void ItCastsItsFourthEdgeOfOblivionOnTheReplaysClockAndTheFirstThreeAreNotRepeated()
    {
        using var duty = WithTheJpStrat();
        var stage = (Stage)duty.Scenario;
        duty.RunTo(Stage.FragmentSpawnAt + 150f);
        var fragment = duty.Enemies(BNpcBaseId.FragmentOfFate).Single();
        List<float> Times(string kind) => duty.Fake.Timeline.Rows
            .Where(row => row["kind"] == kind && row["id"] == ActionId.EdgeOfOblivion.ToString() && row["actor"] == DutyHarness.Id(fragment))
            .Select(row => float.Parse(row["t"], System.Globalization.CultureInfo.InvariantCulture) - Stage.FragmentSpawnAt)
            .ToList();
        var casts = Times("cast");
        var effects = Times("ability");

        Assert.Multiple(() =>
        {
            Assert.That(casts, Has.Count.EqualTo(4));
            Assert.That(casts[3], Is.EqualTo(FragmentOfFateEvidence.FourthEdgeOfOblivionAfterSpawn).Within(0.05f));
            Assert.That(effects, Has.Count.EqualTo(4), "each of the four went off");
            Assert.That(effects[3] - casts[3], Is.EqualTo(4.96f).Within(0.4f), "the replay's cast bar to its ActionEffect");
            Assert.That(stage.FragmentShatteredBy, Is.Null, "its own Edge never shatters it");
            Assert.That(stage.FragmentHp, Is.EqualTo(FragmentOfFateEvidence.HpAfterReplay));
            Assert.That(fragment.Dead, Is.False);
        });
    }

    [Test]
    public void NoEdgeOfOblivionComesOnceTheStageHasClearedAndTheFieldIsGone()
    {
        using var duty = WithTheJpStrat();
        var stage = (Stage)duty.Scenario;
        duty.RunTo(Stage.DarklitAt + AfterBothHaveSpawned);
        duty.Game.GodMode = true;
        var oracle = duty.Enemies(BNpcBaseId.OracleP4).Single();
        duty.Combat.DealBossDamage(Stage.Tuning.BossMaxHp);
        duty.Combat.DealDamage(oracle, Stage.Tuning.BossMaxHp);
        duty.RunFor(0.5f);
        Assert.That(stage.HandOver(), Is.Not.Null);
        var edges = duty.Fake.Timeline.Rows.Count(row => row["id"] == ActionId.EdgeOfOblivion.ToString());
        var hp = stage.FragmentHp;

        duty.RunTo(Stage.FragmentSpawnAt + 150f);

        Assert.Multiple(() =>
        {
            Assert.That(duty.Enemies(BNpcBaseId.FragmentOfFate), Is.Empty, "gone with the stage");
            Assert.That(stage.FragmentHp, Is.EqualTo(hp), "no old chip hit runs");
            Assert.That(duty.Fake.Timeline.Rows.Count(row => row["id"] == ActionId.EdgeOfOblivion.ToString()), Is.EqualTo(edges), "nor the fourth Edge");
        });
    }

    [Test]
    public void AFragmentLostAfterTheClearButBeforeTheHandOverStillFailsAndIsNotHandedOn()
    {
        using var duty = WithTheJpStrat();
        var stage = (Stage)duty.Scenario;
        duty.RunTo(Stage.DarklitAt + AfterBothHaveSpawned);
        duty.Game.GodMode = true;
        var fragment = duty.Enemies(BNpcBaseId.FragmentOfFate).Single();
        var oracle = duty.Enemies(BNpcBaseId.OracleP4).Single();
        duty.Combat.DealBossDamage(Stage.Tuning.BossMaxHp);
        duty.Combat.DealDamage(oracle, Stage.Tuning.BossMaxHp);
        ((IScenario)stage).Tick(DutyHarness.FrameSeconds, duty.Game.World.Events.Elapsed);
        Assert.That(((IDutyScenario)stage).VictoryReached, Is.True);

        fragment.Despawn();
        ((IScenario)stage).Tick(DutyHarness.FrameSeconds, duty.Game.World.Events.Elapsed);

        Assert.Multiple(() =>
        {
            Assert.That(((IDutyScenario)stage).VictoryReached, Is.False);
            Assert.That(stage.HandOver(), Is.Null);
            Assert.That(duty.Game.LastRun!.Issues.Any(issue => issue.Description.Contains("not standing")), Is.True, "the failure is shown");
        });
    }

    [Test]
    public void APlayerAttackNeverReachesIt()
    {
        using var duty = WithTheJpStrat(PartyRole.CasterDps, debugBot: false, JobId.BlackMage);
        var stage = (Stage)duty.Scenario;
        duty.RunTo(Stage.FragmentSpawnAt + 2f);
        var fragment = duty.Enemies(BNpcBaseId.FragmentOfFate).Single();
        duty.Player.SetPosition(fragment.Position + 5f * Vector3.UnitX);
        duty.Frame();
        var usurperHp = duty.Combat.BossHp;
        var fragmentHp = stage.FragmentHp;

        duty.Press(DutyActions.Fire, fragment);

        Assert.Multiple(() =>
        {
            Assert.That(stage.FragmentHp, Is.EqualTo(fragmentHp));
            Assert.That(duty.Combat.BossHp, Is.EqualTo(usurperHp));
            Assert.That(duty.Combat.TargetHp(fragment), Is.Null, "it is nobody's target");
        });

        // The same cast from the same spot, on the Usurper, does land.
        duty.Press(DutyActions.Fire, duty.Combat.Boss!);
        Assert.That(duty.Combat.BossHp, Is.LessThan(usurperHp));
    }
}
