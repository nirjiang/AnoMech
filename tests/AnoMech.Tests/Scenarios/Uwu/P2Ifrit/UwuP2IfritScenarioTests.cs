using System.Linq;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios;
using AnoMech.Windows;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Uwu.P2Ifrit;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Uwu.UwuConstants;

namespace AnoMech.Tests;

public class UwuP2IfritScenarioTests
{
    [Test]
    public void RadiantPlumesShowTheirOmensDuringTheOpener()
    {
        var plumesCasting = 0;
        ScenarioRun.Execute(typeof(UwuP2IfritScenario), 0, 1234, new ScenarioRunOptions
        {
            StopAt = 7f,
            WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (!probe.Crossed(6f)) return;
                plumesCasting = probe.World.Children.OfType<SimEnemy>()
                    .Count(e => e.IsCasting && e.CastActionId == ActionId.RadiantPlumePuddle);
            },
        });

        Assert.That(plumesCasting, Is.GreaterThan(0));
    }

    // The bots take it under knockback immunity; the player, off the AI, takes the push.
    [Test]
    public void VulcanBurstThrowsWhoeverHasNoKnockbackImmunityFifteenYalms()
    {
        Vector3 playerBefore = default, playerAfter = default, botBefore = default, botAfter = default;
        ScenarioRun.Execute(typeof(UwuP2IfritScenario), 0, 1234, new ScenarioRunOptions
        {
            PlayerRole = CasterDps,
            StopAt = 25.5f,
            WriteArtifactsOnFailure = false,
            Takeovers = [new Takeover(22f, Vector2.Zero)],
            Probe = probe =>
            {
                if (probe.Crossed(23.5f)) (playerBefore, botBefore) = (probe.Member(CasterDps)!.Position, probe.Member(PhysRangedDps)!.Position);
                if (probe.Crossed(25.4f)) (playerAfter, botAfter) = (probe.Member(CasterDps)!.Position, probe.Member(PhysRangedDps)!.Position);
            },
        });
        Assert.That(Vector3.Distance(playerAfter, playerBefore), Is.EqualTo(15f).Within(0.5f));
        Assert.That(Vector3.Distance(botAfter, botBefore), Is.LessThan(1f));
    }

    [TestCase(0)]
    [TestCase(1)]
    public void IncinerateTargetsOneTankPerTriple(int strat)
    {
        var checkedHits = 0;
        var run = ScenarioRun.Execute(typeof(UwuP2IfritScenario), strat, 11, new ScenarioRunOptions
        {
            StopAt = 149f,
            WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (!probe.Crossed(148f)) return;
                foreach (var cast in ((FakeBattleCharas)Natives.BattleCharas).ActionEffects.Where(e => e.Effect.ActionId == ActionId.Incinerate))
                {
                    var tank = strat == 1 && checkedHits >= 3 ? OffTank : MainTank;
                    Assert.That(cast.Effect.Targets!.Single().Id, Is.EqualTo(probe.Member(tank)!.GameObjectId));
                    checkedHits++;
                }
            },
        });
        Assert.That(run.Passed, Is.True, () => run.ToString());
        Assert.That(checkedHits, Is.EqualTo(6));
    }

    [Test]
    public void ReverseZNailsAndCyclonesFollowTheSameOrder()
    {
        var branches = new HashSet<(float, int)>();
        for (var seed = 0; seed < 192; seed++)
        {
            float[] checkNails = [50f, 62f, 65.8f, 69.2f];
            float[] checkDashes = [123.7f, 125.1f, 126.5f, 127.9f];
            var checkedNails = 0;
            var checkedDashes = 0;
            var run = ScenarioRun.Execute(typeof(UwuP2IfritScenario), 1, seed, new ScenarioRunOptions
            {
                WriteArtifactsOnFailure = false,
                Probe = probe =>
                {
                    if (probe.Game.ActiveScenario is not UwuP2IfritScenario { LastState: { } state }) return;
                    if (checkedNails < 4 && probe.Crossed(checkNails[checkedNails]))
                    {
                        branches.Add((state.NailBearing, state.AwakenedDash));
                        var expected = new[] { 270f, 135f, 0f, 45f }
                            .Select(b => UwuP2IfritState.Normalize(b + state.NailBearing - 270f)).ToArray();
                        Assert.That(state.NailKillBearings, Is.EqualTo(expected));
                        var nails = probe.World.Children.OfType<SimEnemy>()
                            .Where(n => n.SpawnConfig.BNpcBaseId == BNpcBaseId.InfernalNail && n.IsActive).ToList();
                        Assert.That(nails, Has.Count.EqualTo(4 - checkedNails));
                        var current = nails.Single(n => n.Targetable);
                        Assert.That(current.Position, Is.EqualTo(UwuP2IfritState.NailSpot(expected[checkedNails])));
                        Assert.That(current.Proxy!.Health, Is.InRange(1u, current.Proxy.MaxHealth - 1));
                        Assert.That(nails.Except([current]).All(n => n.Proxy!.Health == n.Proxy.MaxHealth), Is.True);
                        foreach (var role in new[] { MeleeDpsA, MeleeDpsB, OffTank })
                            Assert.That(Vector3.Distance(probe.Member(role)!.Position, current.Position), Is.LessThan(5f));
                        checkedNails++;
                    }
                    if (checkedDashes < 4 && probe.Crossed(checkDashes[checkedDashes]))
                    {
                        var dash = probe.World.Children.OfType<SimEnemy>()
                            .Where(e => e.IsCasting && e.CastActionId == ActionId.CrimsonCyclone).MinBy(e => e.CastProgress)!;
                        var bearing = state.NailKillBearings[checkedDashes];
                        Assert.That(dash.Position, Is.EqualTo(UwuP2IfritState.EdgeSpot(bearing)));
                        if (bearing % 90f != 0)
                        {
                            Assert.That(Math.Abs(dash.Position.X), Is.EqualTo(13.7f).Within(0.01f));
                            Assert.That(Math.Abs(dash.Position.Z), Is.EqualTo(13.7f).Within(0.01f));
                        }
                        checkedDashes++;
                    }
                },
            });
            Assert.That(run.Passed, Is.True, () => run.ToString());
            Assert.That(checkedNails, Is.EqualTo(4));
            Assert.That(checkedDashes, Is.EqualTo(4));
            Assert.That(run.Elapsed, Is.GreaterThanOrEqualTo(168f));
        }
        Assert.That(branches, Has.Count.EqualTo(32));
    }

    [TestCase(typeof(UwuP2IfritScenario), "Ifrit Complete", "Zeal / The Balance")]
    [TestCase(typeof(AnoMech.Scenarios.Uwu.PrimalRoulette.PrimalRouletteScenario), "Primal Roulette", "NAUR (party right)")]
    public void BothStrategiesAreAvailableInTheRegionMenu(Type type, string name, string western)
    {
        var catalog = ScenarioCatalog.Create();
        var entry = catalog.Scenarios.Single(s => s.GetType() == type);
        var menu = new ScenarioRegionMenu(catalog);
        Assert.That(entry.Name, Is.EqualTo(name));
        Assert.That(menu.Groups(entry), Is.EqualTo(new[] { "NA", "JP · PF" }));
        Assert.That(menu.DefaultRegion(entry), Is.EqualTo("NA"));
        Assert.That(menu.Resolve(entry, "JP · PF"), Is.SameAs(entry));
        Assert.That(entry.AiStrats.Select(ai => ai.Name), Is.EqualTo(new[] { western, "新みんとっと" }));
    }

    [Test]
    public void PracticeRecordsTheOpenerAndContinuesToNails()
    {
        var multiplayer = Plugin.Multiplayer;
        try
        {
            DalamudServices.Install(nameof(Plugin.Multiplayer), null!);
            CheckPracticeAfterHit();
        }
        finally
        {
            DalamudServices.Install(nameof(Plugin.Multiplayer), multiplayer);
        }
    }

    private static void CheckPracticeAfterHit()
    {
        var continued = false;
        var run = ScenarioRun.Execute(typeof(UwuP2IfritScenario), 1, 9, new ScenarioRunOptions
        {
            PlayerRole = MeleeDpsA,
            Configure = config => config.KeepGoingAfterHits = true,
            Takeovers = [new Takeover(6f, Vector2.Zero)],
            StopAt = 43f,
            WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (probe.Crossed(42f))
                    continued = probe.Game.PracticeIssues.Count > 0 && probe.Member(MeleeDpsA)!.IsAlive() &&
                        probe.World.Children.OfType<SimEnemy>().Any(e => e.SpawnConfig.BNpcBaseId == BNpcBaseId.InfernalNail);
            },
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(continued, Is.True);
    }
}
