using System.Reflection;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Fru.P3UltimateRelativity;
using AnoMech.Scenarios.Fru.P4CrystallizeTime;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

public class FruReturnTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    // The Return runs out before the rewind; only a death since it was saved costs the rewind.
    [Test]
    public void AReturnRewindsItsHolderUnlessTheyDiedAfterItWasSaved(
        [Values(typeof(FruP3UltimateRelativityScenario), typeof(FruP3UltimateRelativityJpScenario),
            typeof(FruP4CrystallizeTimeScenario), typeof(FruP4CrystallizeTimeJpScenario))] Type scenario,
        [Values] bool diedAndRaised)
    {
        using var duty = new DutyHarness(scenario, PartyRole.CasterDps, debugBot: false) { SelectedAi = null };
        duty.Start(SessionMode.Local, 11);
        var save = scenario.GetMethod("SaveReturns", Private)!;
        if (save.GetParameters().Length == 0) save.Invoke(duty.Scenario, []);
        else foreach (var early in new[] { true, false }) save.Invoke(duty.Scenario, [early]);
        var player = duty.Player;
        Assert.That(player.HasStatus(StatusId.Return), Is.True);

        player.RemoveStatus(StatusId.Return);
        if (diedAndRaised)
        {
            Assert.That(duty.Game.Kill(player, "test"), Is.True);
            player.MarkAlive();
        }
        var warpsBefore = OwnWarps(duty).Count();
        scenario.GetMethod("Rewind", Private)!.Invoke(duty.Scenario, []);

        Assert.That(OwnWarps(duty).Skip(warpsBefore).Count(row => row["p"].Split(',')[2] == $"0x{0x10000 | TimelineId.Rewind:X}"),
            Is.EqualTo(diedAndRaised ? 0 : 1));
    }

    private static IEnumerable<Dictionary<string, string>> OwnWarps(DutyHarness duty)
        => duty.Fake.Timeline.Rows.Where(row => row["kind"] == "ac_self" && row["id"] == "0xF1");
}
