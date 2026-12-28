using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru.P3Oracle;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

public class FruP3OracleScenarioTests
{
    private static int Count(SimTimeline timeline, string kind, uint id)
        => timeline.Rows.Count(row => row["kind"] == kind && row["id"] == id.ToString());

    [TestCase(0, 11)]
    [TestCase(1, 22)]
    public void TheJpStratClearsTheWholePhaseOnOneOracle(int strat, int seed)
    {
        SimTimeline? timeline = null;
        var run = ScenarioRun.Execute(typeof(FruP3OracleScenario), strat, seed, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.CasterDps,
            Probe = _ => timeline ??= ((FakeBattleCharas)Natives.BattleCharas).Timeline,
        });
        Assert.That(run.Passed, Is.True, run.ToString);

        var order = timeline!.Rows.Where(row => row["kind"] == "ability").Select(row => row["id"]).ToList();
        uint[] expected =
        [
            ActionId.HellsJudgment, ActionId.UltimateRelativity, ActionId.ShellCrusher, ActionId.BlackHalo,
            ActionId.Apocalypse, ActionId.DarkestDance, ActionId.MemorysEnd, ActionId.MemorysEndHit,
        ];
        var firsts = expected.Select(id => order.IndexOf(id.ToString())).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(firsts, Has.None.EqualTo(-1), "an action never went out");
            Assert.That(firsts, Is.Ordered, "out of order");
            Assert.That(Count(timeline, "spawn", BNpcBaseId.OracleP3), Is.EqualTo(1));
            Assert.That(Count(timeline, "spawn", BNpcBaseId.SorrowsHourglassP3), Is.EqualTo(8));
            Assert.That(Count(timeline, "ability", ActionId.ShockwavePulsar), Is.EqualTo(2));
            Assert.That(Count(timeline, "ability", ActionId.ShellCrusher), Is.EqualTo(1));
            Assert.That(Count(timeline, "ability", ActionId.MemorysEndEnrage), Is.Zero);
        });
    }

    // No one attacks or heals: the bots are down and the human presses nothing.
    private static DutyHarness StartAlone()
    {
        var duty = new DutyHarness(typeof(FruP3OracleScenario), PartyRole.CasterDps, debugBot: false) { SelectedAi = null };
        duty.Start();
        duty.KillAllBots();
        duty.Game.GodMode = true;
        return duty;
    }

    [Test]
    public void HellsJudgmentLeavesOneHp()
    {
        using var duty = StartAlone();
        duty.RunTo(FruP3OracleScenario.HellsJudgmentAt + 6f);
        Assert.Multiple(() =>
        {
            Assert.That(duty.AbilityCount(ActionId.HellsJudgment), Is.EqualTo(1));
            Assert.That(duty.Combat.Hp(duty.Player), Is.EqualTo(1u));
            Assert.That(duty.Player.Dead, Is.False);
            Assert.That(duty.Combat.Boss?.BNpcBaseId, Is.EqualTo(BNpcBaseId.OracleP3));
        });
    }

    [Test]
    public void HellsJudgmentSetsExactHpWithoutConsumingAnExistingShield()
    {
        using var duty = new DutyHarness(typeof(FruP3OracleScenario), PartyRole.ShieldHealer, debugBot: false) { SelectedAi = null };
        duty.Start();
        duty.KillAllBots();
        duty.Game.GodMode = true;
        duty.Fake.BattleCharas.Player.MaxHealth = 250_000;
        duty.RunTo(FruP3OracleScenario.HellsJudgmentAt - 2f);

        duty.Combat.SetHp(duty.Player, 10_000);
        duty.Press(DutyActions.Adloquium, duty.Player);
        var shield = duty.Combat.Shield(duty.Player);
        var hp = duty.Combat.Hp(duty.Player);
        Assert.That(shield, Is.Positive);

        duty.RunUntil(() => duty.AbilityCount(ActionId.HellsJudgment) == 1, 8f, "Hell's Judgment release");
        Assert.That(duty.Combat.Hp(duty.Player), Is.EqualTo(hp), "the release doesn't set HP before the effect confirmation");
        Assert.That(duty.AbilityRows(ActionId.HellsJudgment).Single()["targets"], Is.EqualTo(DutyHarness.Id(duty.Player)), "dead seats are skipped");
        duty.Combat.SetHp(duty.Player, hp!.Value + 10_000);
        Assert.That(duty.Combat.Hp(duty.Player), Is.GreaterThan(hp.Value), "an intervening heal can temporarily raise HP");
        duty.RunTo(FruP3OracleScenario.HellsJudgmentAt + 6.5f);

        var result = ((FakeBattleChara)duty.Player.Proxy!).LastEffectResult;
        Assert.Multiple(() =>
        {
            Assert.That(duty.Combat.Hp(duty.Player), Is.EqualTo(1u));
            Assert.That(result?.Health, Is.EqualTo(1u));
            Assert.That(duty.Player.Proxy!.Health, Is.EqualTo(1u));
            Assert.That(duty.Combat.Shield(duty.Player), Is.EqualTo(shield));
            Assert.That(duty.Player.HasStatus(297), Is.True, "Galvanize remains active");
        });
    }

    private static readonly uint TwentyPercent = FruP3OracleScenario.Tuning.BossMaxHp * FruP3OracleScenario.MemorysEndHpPercent / 100;

    [TestCase(-1)]
    [TestCase(0)]
    [TestCase(1)]
    public void MemorysEndEndsARunThatLeavesTheOracleAtTwentyPercentOrAboveAndSparesOneBelow(int fromTwentyPercent)
    {
        using var duty = StartAlone();
        duty.RunTo(FruP3OracleScenario.MemorysEndAt - 1f);
        // Hell's Judgment left the one player at 1 HP, and nobody heals: the hit would otherwise be the
        // death "You died: Memory's End" this run reports under godmode.
        duty.Combat.SetHp(duty.Player, uint.MaxValue);
        duty.Combat.DealBossDamage(duty.Combat.BossHp - (uint)(TwentyPercent + fromTwentyPercent));
        duty.RunFor(17f);
        var below = fromTwentyPercent < 0;
        Assert.Multiple(() =>
        {
            Assert.That(duty.AbilityCount(ActionId.MemorysEndEnrage), Is.EqualTo(below ? 0 : 1));
            Assert.That(duty.AbilityCount(ActionId.MemorysEndHit), Is.EqualTo(below ? 1 : 0));
            Assert.That(duty.Game.LastRun?.Issues.Any(issue => issue.Description.Contains("Memory's End")) ?? false, Is.Not.EqualTo(below));
            Assert.That(Cleared(duty), Is.EqualTo(below));
            Assert.That(duty.Starts, Is.EqualTo(1));
        });
    }

    private static bool Cleared(DutyHarness duty) => ((IDutyScenario)duty.Scenario).VictoryReached;

    [Test]
    public void MemorysEndClearsOnlyAsTheOracleLeavesAndNeverByAKill()
    {
        using var duty = StartAlone();
        duty.RunTo(FruP3OracleScenario.MemorysEndAt - 1f);
        duty.Combat.DealBossDamage(duty.Combat.BossHp);
        Assert.That(duty.Combat.BossHp, Is.EqualTo(1u));
        duty.RunFor(2f);
        Assert.That(Cleared(duty), Is.False, "no early kill");
        duty.RunUntil(() => duty.AbilityCount(ActionId.MemorysEndHit) == 1, 15f, "Memory's End's hit");
        Assert.That(Cleared(duty), Is.False, "she is still on the field");
        duty.RunFor(FruP3OracleScenario.OracleLeavesAfter + 0.5f);
        Assert.Multiple(() =>
        {
            Assert.That(duty.AbilityCount(ActionId.MemorysEndEnrage), Is.Zero);
            Assert.That(Cleared(duty), Is.True);
            Assert.That(duty.Starts, Is.EqualTo(1));
        });
    }
}
