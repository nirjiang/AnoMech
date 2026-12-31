using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Uwu.P2Ifrit;
using AnoMech.Scenarios.Uwu.PrimalRoulette;
using static AnoMech.Scenarios.Uwu.UwuConstants;

namespace AnoMech.Tests;

public class UwuIfritVisibilityTests
{
    [TestCase(0)]
    [TestCase(1)]
    public void IfritShowsEachDasherBeforeItsCastEvenWithDelayedSpawns(int strat)
    {
        var run = ScenarioRun.Execute(typeof(UwuP2IfritScenario), strat, 11, new ScenarioRunOptions
        {
            Overrides = _ => ((FakeBattleCharas)Natives.BattleCharas).PacketSpawnFrames = (5, 5),
            WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (probe.Crossed(2.95f)) CheckEdge(probe, 1, 0, visible: false);
                if (probe.Crossed(3.15f)) CheckEdge(probe, 1, 0);
                if (probe.Crossed(6f)) CheckEdge(probe, 1, 1);
                if (probe.Crossed(11f)) CheckEdge(probe, 0, 0);
                if (probe.Crossed(73.4f) || probe.Crossed(133f))
                {
                    var boss = probe.World.Children.OfType<SimEnemy>()
                        .Single(e => e.IsActive && e.SpawnConfig.BNpcBaseId == BNpcBaseId.Ifrit);
                    Assert.That(boss.Position.Length(), Is.LessThan(0.01f));
                    Assert.That(boss.Proxy!.IsDrawObjectVisible, Is.True);
                    Assert.That(boss.Targetable, Is.False);
                }
                if (probe.Crossed(94.7f)) CheckEdge(probe, 2, 0, visible: false);
                if (probe.Crossed(94.95f)) CheckEdge(probe, 2, 0);
                if (probe.Crossed(97.5f)) CheckEdge(probe, 2, 2);
                if (probe.Crossed(101.2f)) CheckEdge(probe, 0, 0);
                if (probe.Crossed(121.2f)) CheckEdge(probe, 4, 0, visible: false);
                if (probe.Crossed(121.5f))
                {
                    var clones = CheckEdge(probe, 4, 0);
                    Assert.That(clones.Count(c => c.HasStatus(StatusId.Woken)), Is.EqualTo(1));
                }
                if (probe.Crossed(124f)) CheckEdge(probe, 4, 1);
                if (probe.Crossed(128f)) CheckEdge(probe, 3, 2);
                if (probe.Crossed(129.1f)) CheckEdge(probe, 2, 1);
                if (probe.Crossed(130.5f)) CheckEdge(probe, 1, 0);
                if (probe.Crossed(132f)) CheckEdge(probe, 0, 0);
            },
        });
        Assert.That(run.Passed, Is.True, () => run.ToString());
        Assert.That(run.Elapsed, Is.GreaterThanOrEqualTo(168f));
    }

    [TestCase(0)]
    [TestCase(1)]
    public void RouletteShowsBothDashersAndRemovesThemAfterTheCast(int order)
    {
        var start = PrimalRouletteState.SegmentStarts[order];
        var run = ScenarioRun.Execute(typeof(PrimalRouletteScenario), 1, 11, new ScenarioRunOptions
        {
            Overrides = o =>
            {
                ((PrimalRouletteStateOverrides)o).Order = order;
                ((FakeBattleCharas)Natives.BattleCharas).PacketSpawnFrames = (5, 5);
            },
            WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (probe.Crossed(start + 5f)) CheckEdge(probe, 2, 0);
                if (probe.Crossed(start + 7f)) CheckEdge(probe, 2, 2);
                if (probe.Crossed(start + 13.6f)) CheckEdge(probe, 0, 0);
            },
        });
        Assert.That(run.Passed, Is.True, () => run.ToString());
    }

    private static SimEnemy[] CheckEdge(ScenarioProbe probe, int expected, int casting, bool visible = true)
    {
        var actors = probe.World.Children.OfType<SimEnemy>()
            .Where(e => e.IsActive && e.SpawnConfig.BNpcBaseId == BNpcBaseId.Ifrit && e.Position.Length() > 19f).ToArray();
        Assert.That(actors, Has.Length.EqualTo(expected));
        Assert.That(actors.All(e => e.Proxy?.IsDrawObjectVisible == visible), Is.True, $"Unexpected Ifrit visibility at {probe.Time:F2}");
        Assert.That(actors.Count(e => e.IsCasting && e.CastActionId == ActionId.CrimsonCyclone), Is.EqualTo(casting));
        return actors;
    }
}
