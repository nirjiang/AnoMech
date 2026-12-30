using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Uwu;
using AnoMech.Scenarios.Uwu.P3Titan;
using AnoMech.Scenarios.Uwu.P3TitanGaols;
using AnoMech.Windows;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Uwu.UwuConstants;
using static AnoMech.Tests.NegativeRun;

namespace AnoMech.Tests;

public class UwuP3TitanScenarioTests
{
    [Test]
    public void EveryRoleClears([Values] PartyRole role, [Values] bool userActions)
    {
        var seeds = TestContext.Parameters.Get("SunnySeeds", 6);
        var failures = Enumerable.Range((int)role * 1000 + (userActions ? 500 : 0), seeds)
            .Select(seed => ScenarioRun.Execute(typeof(UwuP3TitanScenario), 0, seed, new ScenarioRunOptions
            {
                PlayerRole = role, UserActionsEnabled = userActions, WriteArtifactsOnFailure = false,
            }))
            .Where(run => !run.Passed)
            .ToList();
        Assert.That(failures, Is.Empty, () => string.Join(Environment.NewLine, failures));
    }

    // The player walks the strat's path off the AI, pressing nothing.
    [Test]
    public void HumanFollowingTheStratClears([Values] PartyRole role, [Values] bool userActions)
    {
        var path = new List<Vector3>();
        var options = new ScenarioRunOptions { PlayerRole = role, UserActionsEnabled = userActions, WriteArtifactsOnFailure = false };
        var walked = ScenarioRun.Execute(typeof(UwuP3TitanScenario), 0, 3,
            options with { Probe = p => path.Add(p.World.Party.Player!.Position) });
        Assert.That(walked.Passed, walked.ToString);

        var frame = 0;
        var human = ScenarioRun.Execute(typeof(UwuP3TitanScenario), 0, 3, options with
        {
            Takeovers = [new(0f, null)],
            Probe = p => { if (frame < path.Count) p.World.Party.Player!.SetPosition(path[frame++]); },
        });
        Assert.That(human.Passed, human.ToString);
        Assert.That(human.Elapsed, Is.EqualTo(walked.Elapsed).Within(0.1f));
    }

    [Test]
    public void ListsUnderTheJapaneseRegionWithItsMarkers()
    {
        var catalog = ScenarioCatalog.Create();
        var entry = catalog.Scenarios.Single(s => s is UwuP3TitanScenario);
        var menu = new ScenarioRegionMenu(catalog);
        Assert.That(entry.Name, Is.EqualTo("Titan Complete"));
        Assert.That(entry.Phase, Is.SameAs(UwuZone.Titan));
        Assert.That(menu.Groups(entry), Is.EqualTo(new[] { "JP · PF" }));
        Assert.That(menu.DefaultRegion(entry), Is.EqualTo("JP · PF"));
        Assert.That(entry.AiStrats.Single().Name, Is.EqualTo("新みんとっと"));
        Assert.That(entry.SupportsMultiplayer, Is.False);
    }

    [Test]
    public void SecondWeightSettlesTheGaolsAndTheFourAreRaisedForLandslide()
    {
        var run = ScenarioRun.Execute(typeof(UwuP3TitanScenario), 0, 1, new ScenarioRunOptions
        {
            PlayerRole = MeleeDpsA, StopAt = 60f,
            Probe = p =>
            {
                if (p.Crossed(29f)) Assert.That(Down(p), Is.Empty);
                if (p.Crossed(30.4f)) Assert.That(Down(p), Is.EquivalentTo(UwuP3TitanState.Sacrifices));
                if (p.Crossed(50.9f)) Assert.That(Down(p), Is.EquivalentTo(UwuP3TitanState.Sacrifices));
                if (p.Crossed(52f))
                    Assert.That(PerRole.All.Where(r => p.Member(r)!.HasStatus(StatusId.Fetters)),
                        Is.EquivalentTo(new[] { CasterDps, RegenHealer, ShieldHealer }));
                if (!p.Crossed(58f)) return;
                Assert.That(Down(p), Is.Empty);
                Assert.That(PerRole.All.Where(r => p.Member(r)!.HasStatus(StatusId.Weakness)), Is.EquivalentTo(UwuP3TitanState.Sacrifices));
            },
        });
        Assert.That(run.Passed, run.ToString);
    }

    private static readonly PartyRole[] AllButMt = AllBut(MainTank);

    private static void Watch(int seed, Action<ScenarioProbe> probe)
    {
        var run = ScenarioRun.Execute(typeof(UwuP3TitanScenario), 0, seed, new ScenarioRunOptions { Probe = probe });
        Assert.That(run.Passed, run.ToString);
    }

    private static Vector2 At(ScenarioProbe p, PartyRole role) => Flat(p.Member(role)!.Position);

    private static Vector2 Flat(Vector3 v) => new(v.X, v.Z);

    private static SimEnemy TitanIn(ScenarioProbe p) => p.World.Children.OfType<SimEnemy>().First(e => e.BNpcBaseId == BNpcBaseId.Titan);

    private static void AssertNear(ScenarioProbe p, IEnumerable<PartyRole> roles, Vector3 spot, float within = 0.8f)
    {
        foreach (var role in roles)
            Assert.That(Vector2.Distance(At(p, role), Flat(spot)), Is.LessThan(within), $"{role} at t={p.Time:F1}");
    }

    [Test]
    public void OpeningWeightsTurnAroundTitanWithTheMainTankNorth([Range(0, 3)] int seed) => Watch(seed, p =>
    {
        if (p.Crossed(23.4f))
        {
            AssertNear(p, [MainTank], new(0, 0, -5));
            AssertNear(p, AllButMt, new(0, 0, 6.7f));
        }
        if (p.Crossed(26.4f))
        {
            AssertNear(p, [MainTank], new(5, 0, 0));
            AssertNear(p, AllButMt, new(-6.7f, 0, 0));
        }
        if (p.Crossed(29f))
        {
            AssertNear(p, [MainTank], new(0, 0, -5));
            AssertNear(p, [CasterDps, RegenHealer, ShieldHealer], new(0, 0, 6.7f));
            AssertNear(p, UwuP3TitanState.Sacrifices, new(-6.7f, 0, 0));
        }
    });

    [Test]
    public void MainTankBaitsBothGaolLandslidesFromTheFallenBombsSide([Range(0, 3)] int seed) => Watch(seed, p =>
    {
        float ForwardOnThatSide(out float towardsTitan)
        {
            var gaols = State(p).Gaols;
            var x = gaols.FromJumpFrame(Vector2.UnitX);
            var z = gaols.FromJumpFrame(new Vector2(0, gaols.SafeSide));
            towardsTitan = Vector2.Dot(At(p, MainTank), x);
            return Vector2.Dot(At(p, MainTank), z);
        }
        if (p.Crossed(51.9f)) Assert.That(ForwardOnThatSide(out _), Is.GreaterThan(11));
        if (!p.Crossed(54f)) return;
        Assert.That(ForwardOnThatSide(out var forward), Is.GreaterThan(12));
        Assert.That(forward, Is.GreaterThan(3));
    });

    [Test]
    public void RaisedWalkToTitansLeft([Range(0, 5)] int seed) => Watch(seed, p =>
    {
        if (p.Crossed(51.05f)) AssertNear(p, UwuP3TitanState.Sacrifices, State(p).RaiseSpot);
        if (!p.Crossed(60f)) return;
        var left = State(p).Gaols.FromJumpFrame(new Vector2(12, -5.8f));
        AssertNear(p, UwuP3TitanState.Sacrifices, new(left.X, 0, left.Y));
    });

    [Test]
    public void PartyCrossesThroughTitanBetweenTheAwakenedWeights([Range(0, 3)] int seed)
    {
        var closest = float.MaxValue;
        Watch(seed, p =>
        {
            if (p.Time is > 69.2f and < 71.7f)
                closest = MathF.Min(closest, Vector2.Distance(At(p, MeleeDpsA), Flat(TitanIn(p).Position)));
        });
        Assert.That(closest, Is.LessThan(3), "inside his 4.55y hitbox");
    }

    [Test]
    public void TitanIsPulledWithTheTank([Range(0, 3)] int seed) => Watch(seed, p =>
    {
        float Radius() => TitanIn(p).Position.Length();
        float Gap(PartyRole tank) => Vector2.Distance(At(p, tank), Flat(TitanIn(p).Position));
        if (p.Crossed(82.7f)) Assert.That(Radius(), Is.LessThan(1.5f), "in the middle for the jump");
        if (p.Crossed(97f)) Assert.That(Radius(), Is.InRange(8f, 10f), "pulled in, clear of the gaol in the middle");
        if (p.Crossed(121.5f)) Assert.That(Gap(OffTank), Is.LessThan(5.5f));
        if (p.Crossed(125.5f)) Assert.That(Gap(MainTank), Is.LessThan(5.5f));
        if (p.Crossed(131.69f)) Assert.That(Gap(MainTank), Is.LessThan(6.5f));
        if (p.Crossed(145.9f)) Assert.That(Gap(MainTank), Is.LessThan(5.5f));
    });

    [Test]
    public void TitanFollowsAHumanMainTank()
    {
        var run = ScenarioRun.Execute(typeof(UwuP3TitanScenario), 0, 1, new ScenarioRunOptions
        {
            PlayerRole = MainTank, Takeovers = [new(91f, new(-2, -2))], StopAt = 98f, WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                if (p.Crossed(97f)) Assert.That(Vector2.Distance(At(p, MainTank), Flat(TitanIn(p).Position)), Is.LessThan(5.5f));
            },
        });
        Assert.That(run.Passed, run.ToString);
    }

    [Test]
    public void AfterTheSecondBustersEveryoneGathersThenSplitsAroundTheRim([Range(0, 3)] int seed) => Watch(seed, p =>
    {
        Vector3 Rim(float clockwise) => AtBearing(State(p).SecondJumpBearing + clockwise, 11.3f);
        if (p.Crossed(121.5f)) AssertNear(p, [OffTank], Rim(180));
        if (p.Crossed(125.5f)) AssertNear(p, PerRole.All, Rim(180));
        if (p.Crossed(128.5f))
        {
            AssertNear(p, [MainTank], Rim(180 - 41));
            AssertNear(p, AllButMt, Rim(180 + 38));
        }
        if (p.Crossed(131.6f))
        {
            AssertNear(p, [MainTank], Rim(180 - 82));
            AssertNear(p, AllButMt, Rim(180 + 75));
        }
        if (p.Crossed(133.8f)) AssertNear(p, AllButMt, p.Member(MeleeDpsA)!.Position, 1);
    });

    [Test]
    public void LastWeightsGoMiddleRimMiddle([Range(0, 3)] int seed) => Watch(seed, p =>
    {
        if (p.Crossed(148f) || p.Crossed(154f)) AssertNear(p, PerRole.All, Vector3.Zero);
        if (p.Crossed(151f))
            foreach (var role in PerRole.All) Assert.That(At(p, role).Length(), Is.GreaterThan(10));
    });

    [Test]
    public void RaisedSteppingIntoTheSludgeDies()
        => Titan(OffTank)
            .FreezeAt(57.9f)
            .At(58f, PutPlayer(s => new(s.Gaols.GaolSpot(1).X, 0, s.Gaols.GaolSpot(1).Y)))
            .ShouldKill(TheEnvironment, OffTank);

    [Test]
    public void NotGoingAroundWithThePartyDiesToTheThirdWeights()
        => Titan(MeleeDpsA)
            .FreezeAt(125.7f)
            .ShouldKill(ActionId.WeightOfTheLand, MeleeDpsA);

    private static IEnumerable<PartyRole> Down(ScenarioProbe p) => PerRole.All.Where(r => p.Member(r)!.Dead);

    private static NegativeRun<UwuP3TitanScenario> Titan(PartyRole player) => Negative<UwuP3TitanScenario>(player);

    private static UwuP3TitanState State(ScenarioProbe p) => ((UwuP3TitanScenario)p.Game.ActiveScenario!).LastState;

    private static Action<ScenarioProbe> PutPlayer(Func<UwuP3TitanState, Vector3> spot)
        => p => p.World.Party.Player!.SetPosition(spot(State(p)));

    [Test]
    public void StandingUnderTitansLandingDies()
        => Titan(MeleeDpsA)
            .TeleportAt(4f, to: new(0, -5))
            .ShouldKill(ActionId.GeocrushLanding, MeleeDpsA);

    [TestCase(18f, ActionId.RockBuster)]
    [TestCase(21f, ActionId.MountainBuster)]
    public void StandingBesideTheMainTankDiesToTheBuster(float at, uint buster)
        => Titan(MeleeDpsA)
            .TeleportAt(at, to: new(0, -5))
            .ShouldKill(buster, MeleeDpsA);

    [TestCase(MeleeDpsA)]
    [TestCase(RegenHealer)]
    public void StayingInTheFirstWeightDies(PartyRole player)
        => Titan(player)
            .FreezeAt(23.6f)
            .At(23.4f, p => p.Member(player)!.SetPosition(p.Member(MeleeDpsB)!.Position))
            .Seed(1)
            .ShouldKill(ActionId.WeightOfTheLand, player);

    [TestCase(RegenHealer)]
    [TestCase(ShieldHealer)]
    [TestCase(CasterDps)]
    public void GaolTargetStayingInTheSecondWeightDies(PartyRole player)
        => Titan(player)
            .FreezeAt(26.6f)
            .ShouldKill(ActionId.WeightOfTheLand, player);

    [TestCase(OffTank)]
    [TestCase(MeleeDpsA)]
    [TestCase(MeleeDpsB)]
    [TestCase(PhysRangedDps)]
    public void DodgingTheSecondWeightFailsTheSacrifice(PartyRole player)
        => Titan(player)
            .TeleportAt(27f, to: new(0, 8))
            .ShouldFail();

    [Test]
    public void StayingInTheWeightAfterTheGaolsDies()
        => Titan(RegenHealer)
            .FreezeAt(69.1f)
            .At(69.2f, PutPlayer(s => new(s.Puddles[^1].At.X, 0, s.Puddles[^1].At.Y)))
            .ShouldKill(ActionId.WeightOfTheLand, RegenHealer);

    [TestCase(74.81f)]
    [TestCase(76.7f)]
    public void StayingForAnAwakenedLandslideFalls(float at)
        => Titan(MeleeDpsA)
            .FreezeAt(at)
            .ShouldKill(TheEnvironment, MeleeDpsA);

    [Test]
    public void StayingInTheMiddleDiesToTheSecondJump()
        => Titan(MeleeDpsA)
            .TeleportAt(84f, to: Vector2.Zero)
            .At(87f, PutPlayer(s => AtBearing(s.SecondJumpBearing, 8f)))
            .ShouldKill(ActionId.GeocrushJump, MeleeDpsA);

    [Test]
    public void StandingOffTheSecondShrunkenFloorFalls()
        => Titan(MeleeDpsA)
            .FreezeAt(84f)
            .At(88f, PutPlayer(s => AtBearing(s.SecondJumpBearing + 180f, 14f)))
            .ShouldKill(TheEnvironment, MeleeDpsA);

    [TestCase(117f, ActionId.RockBuster)]
    [TestCase(121f, ActionId.MountainBuster)]
    public void StandingBesideTheOffTankDiesToTheBuster(float at, uint buster)
        => Titan(MeleeDpsA)
            .FreezeAt(at)
            .At(at + 0.1f, p => p.Member(MeleeDpsA)!.SetPosition(p.Member(OffTank)!.Position))
            .ShouldKill(buster, MeleeDpsA);

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void StandingOnACentralBombDies(int bomb)
        => Titan(MeleeDpsA)
            .FreezeAt(126f + 2f * bomb)
            .At(126.1f + 2f * bomb, PutPlayer(s => s.CentralBombs[bomb]))
            .ShouldKill(ActionId.Bury, MeleeDpsA);

    [Test]
    public void StandingInACentralBurstDies()
        => Titan(MeleeDpsA)
            .FreezeAt(131f)
            .At(131.5f, PutPlayer(s => s.CentralBombs[0]))
            .ShouldKill(ActionId.Burst, MeleeDpsA);

    [Test]
    public void StayingInTheLastWeightsDies()
        => Titan(RegenHealer)
            .FreezeAt(148.2f)
            .ShouldKill(ActionId.WeightOfTheLand, RegenHealer);

    private static Vector3 AtBearing(float bearing, float radius)
        => UwuP3TitanGaolsState.AtBearing(bearing, radius);
}
