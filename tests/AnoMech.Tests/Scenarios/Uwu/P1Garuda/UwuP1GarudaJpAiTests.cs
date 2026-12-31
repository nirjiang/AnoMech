using System.Numerics;
using System.Reflection;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Uwu.P1Garuda;
using AnoMech.Windows;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Uwu.UwuConstants;

namespace AnoMech.Tests.Scenarios.Uwu;

public class UwuP1GarudaJpAiTests
{
    private const int Na = 0;
    private const int Jp = 1;

    private static readonly float[] Bearings = [0f, 90f, 180f, 270f];

    private static IEnumerable<TestCaseData> SisterPairs() =>
        from strat in new[] { Na, Jp }
        from suparna in Bearings
        from chirada in Bearings
        where suparna != chirada
        select new TestCaseData(strat, suparna, chirada);

    [Test]
    public void MenuOffersNaThenJp()
    {
        var catalog = ScenarioCatalog.Create();
        var entry = catalog.Scenarios.Single(s => s is UwuP1GarudaScenario);
        var menu = new ScenarioRegionMenu(catalog);
        Assert.That(entry.Name, Is.EqualTo("Garuda Complete"));
        Assert.That(menu.Groups(entry), Is.EqualTo(new[] { "NA", "JP · PF" }));
        Assert.That(menu.DefaultRegion(entry), Is.EqualTo("NA"));
        Assert.That(entry.AiStrats.Select(s => s.Name), Is.EqualTo(new[] { "Zeal / The Balance", "新みんとっと" }));
    }

    [TestCase(Na)]
    [TestCase(Jp)]
    public void ClearsEverySeedFromEverySeat(int strat)
    {
        Assert.Multiple(() =>
        {
            for (var seed = 0; seed < 32; seed++)
            {
                var run = ScenarioRun.Execute(typeof(UwuP1GarudaScenario), strat, seed, new ScenarioRunOptions
                {
                    PlayerRole = (PartyRole)(seed % 8),
                    UserActionsEnabled = seed / 8 % 2 == 0,
                });
                Assert.That(run.Passed, run.ToString);
            }
        });
    }

    [TestCaseSource(nameof(SisterPairs))]
    public void ClearsEverySisterPair(int strat, float suparna, float chirada)
    {
        var run = ScenarioRun.Execute(typeof(UwuP1GarudaScenario), strat, 5, new ScenarioRunOptions
        {
            Overrides = o =>
            {
                var forced = (UwuP1GarudaStateOverrides)o;
                forced.SuparnaSongBearing = suparna;
                forced.ChiradaSongBearing = chirada;
            },
            Probe = p =>
            {
                if (strat != Jp || !p.Crossed(99.15f)) return;
                var first = new[] { 90f, 0f, 180f, 270f }.First(b => b == suparna || b == chirada);
                var second = first == suparna ? chirada : suparna;
                AssertTowards(p.Member(MainTank)!.Position, first);
                AssertTowards(p.Member(OffTank)!.Position, second);
            },
        });
        Assert.That(run.Passed, run.ToString);
    }

    private static void AssertTowards(Vector3 position, float bearing) =>
        Assert.That(Vector3.Distance(Vector3.Normalize(position), UwuP1GarudaState.AtBearing(bearing, 1f)), Is.LessThan(0.2f));

    [Test]
    public void LowPressureIsClearedInTheGuidesOrder()
    {
        var stacks = new Dictionary<float, int[]>();
        var run = ScenarioRun.Execute(typeof(UwuP1GarudaScenario), Jp, 11, new ScenarioRunOptions
        {
            Probe = p =>
            {
                foreach (var at in new[] { 46f, 48f, 52f, 57f, 60f, 62.5f, 65.5f, 125.4f, 125.9f })
                    if (p.Crossed(at))
                        stacks[at] = Stacks(p);
            },
        });
        Assert.That(run.Passed, run.ToString);
        Assert.Multiple(() =>
        {
            Assert.That(stacks[46f], Is.EqualTo(new[] { 0, 2, 0, 0, 0, 0, 0, 0 }));
            Assert.That(stacks[48f], Is.EqualTo(new[] { 0, 0, 0, 0, 0, 0, 0, 0 }));
            Assert.That(stacks[52f], Is.EqualTo(new[] { 1, 0, 0, 0, 1, 1, 0, 0 }));
            Assert.That(stacks[57f], Is.EqualTo(new[] { 2, 1, 1, 1, 2, 2, 1, 1 }));
            Assert.That(stacks[60f], Is.EqualTo(new[] { 2, 1, 1, 1, 2, 2, 1, 1 }));
            Assert.That(stacks[62.5f], Is.EqualTo(new[] { 2, 1, 1, 1, 0, 2, 1, 1 }));
            Assert.That(stacks[65.5f], Is.EqualTo(new[] { 2, 1, 1, 1, 0, 0, 1, 1 }));
            Assert.That(stacks[125.4f], Is.EqualTo(new[] { 2, 1, 1, 1, 0, 0, 1, 1 }));
            Assert.That(stacks[125.9f], Is.EqualTo(new[] { 0, 1, 1, 1, 0, 0, 1, 0 }));
        });
    }

    [TestCase(null)]
    [TestCase(64.4f)]
    [TestCase(65.5f)]
    public void EachCleanserWaitsForTheOneBefore(float? lateMeleeDpsAEntersAt)
    {
        var cleansed = new List<(PartyRole Role, int Stacks, float At)>();
        var held = new int[8];
        var run = ScenarioRun.Execute(typeof(UwuP1GarudaScenario), Jp, 7, new ScenarioRunOptions
        {
            PlayerRole = MeleeDpsA,
            Takeovers = lateMeleeDpsAEntersAt == null ? [] : [new(57.5f, null)],
            StopAt = 67f,
            Probe = p =>
            {
                if (lateMeleeDpsAEntersAt is { } at && p.Crossed(at)) p.Member(MeleeDpsA)!.SetPosition(new Vector3(4f, 0f, 0.8f));
                foreach (var role in Enum.GetValues<PartyRole>())
                {
                    var now = (int)(p.Member(role)!.FindStatus(StatusId.ThermalLow)?.Stacks ?? 0);
                    if (now == 0 && held[(int)role] > 0) cleansed.Add((role, held[(int)role], p.Time));
                    held[(int)role] = now;
                }
            },
        });
        Assert.That(run.Passed, run.ToString);
        Assert.Multiple(() =>
        {
            Assert.That(cleansed, Has.Count.EqualTo(8));
            Assert.That((cleansed[0].Role, cleansed[0].Stacks), Is.EqualTo((OffTank, 2)));
            Assert.That(cleansed.Skip(1).Take(5).Select(c => (c.Role, c.Stacks)), Is.EquivalentTo(new[]
            {
                (OffTank, 1), (RegenHealer, 1), (ShieldHealer, 1), (PhysRangedDps, 1), (CasterDps, 1),
            }));
            Assert.That(cleansed.Skip(6).Select(c => (c.Role, c.Stacks)).ToArray(), Is.EqualTo(new[] { (MeleeDpsA, 2), (MeleeDpsB, 2) }));
            Assert.That(cleansed[0].At, Is.InRange(46f, 48.6f));
            Assert.That(cleansed.Skip(1).Take(5).Select(c => c.At), Is.All.InRange(51f, 54.3f));
            if (lateMeleeDpsAEntersAt == null)
            {
                Assert.That(cleansed[6].At, Is.InRange(60.4f, 62.6f));
                Assert.That(cleansed[7].At, Is.InRange(63f, 65.4f));
            }
            Assert.That(held, Is.EqualTo(new[] { 2, 1, 1, 1, 0, 0, 1, 1 }));
        });
    }

    // A death freezes the run five seconds later.
    [TestCase(false, 66.4f, 2)]
    [TestCase(true, 64.5f, 0)]
    public void MeleeDpsBStaysOutWhileMeleeDpsAIsAliveWithLowPressure(bool meleeDpsADies, float at, int stacksLeft)
    {
        int? stacks = null;
        var run = ScenarioRun.Execute(typeof(UwuP1GarudaScenario), Jp, 7, new ScenarioRunOptions
        {
            PlayerRole = MeleeDpsA, Takeovers = [new(57.5f, null)], StopAt = 66.5f, WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                if (meleeDpsADies && p.Crossed(60f)) p.Member(MeleeDpsA)!.Die(SimCharacterDeathExtensions.Environment, "test");
                if (p.Crossed(at)) stacks = Stacks(p)[(int)MeleeDpsB];
            },
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(stacks, Is.EqualTo(stacksLeft));
        Assert.That(run.Deaths.Select(d => d.Role), Is.EqualTo(meleeDpsADies ? new[] { MeleeDpsA } : []));
    }

    [Test]
    public void FiveEnterTheBubbleOnlyAfterTheFirstFriction([Values] PartyRole seat, [Values(0, 11, 23)] int seed)
    {
        PartyRole[] five = [OffTank, RegenHealer, ShieldHealer, PhysRangedDps, CasterDps];
        var entered = new HashSet<PartyRole>();
        var run = ScenarioRun.Execute(typeof(UwuP1GarudaScenario), Jp, seed, new ScenarioRunOptions
        {
            PlayerRole = seat, StopAt = 58f,
            Probe = p =>
            {
                if (p.Time < 48.7f || p.Time > 57f) return;
                var bubble = p.World.Children.OfType<SimEventObject>().Single(e => e.EObjRowId == EObjId.SuperCycloneBubble).Position;
                var inside = Enum.GetValues<PartyRole>().Where(r => Vector3.Distance(p.Member(r)!.Position, bubble) <= UwuP1GarudaState.BubbleRadius).ToList();
                if (p.Time < 50.9f) Assert.That(inside, Is.Empty);
                Assert.That(inside, Is.SubsetOf(five));
                entered.UnionWith(inside);
                if (p.Crossed(50.8f)) Assert.That(Stacks(p), Is.EqualTo(new[] { 1, 1, 1, 1, 1, 1, 1, 1 }));
                if (p.Crossed(52f)) Assert.That(Stacks(p), Is.EqualTo(new[] { 1, 0, 0, 0, 1, 1, 0, 0 }));
                if (p.Time > 54.7f) Assert.That(inside, Is.Empty);
                if (p.Crossed(56.9f)) Assert.That(Stacks(p), Is.EqualTo(new[] { 2, 1, 1, 1, 2, 2, 1, 1 }));
            },
        });
        Assert.That(run.Passed, run.ToString);
        Assert.That(entered, Is.EquivalentTo(five));
    }

    private static int[] Stacks(ScenarioProbe probe) =>
        Enum.GetValues<PartyRole>().Select(r => (int)(probe.Member(r)!.FindStatus(StatusId.ThermalLow)?.Stacks ?? 0)).ToArray();

    [Test]
    public void SpinyPlumeDiesEastOfCentreClearOfTheParty()
    {
        var run = ScenarioRun.Execute(typeof(UwuP1GarudaScenario), Jp, 11, new ScenarioRunOptions
        {
            StopAt = 44f,
            Probe = p =>
            {
                if (p.Crossed(43.1f)) Assert.That(SpinyPlume(p.World).Dead, Is.False);
                if (p.Crossed(43.3f)) Assert.That(SpinyPlume(p.World).Dead, Is.True);
                if (!p.Crossed(38.2f) && !p.Crossed(43.1f)) return;
                Assert.That(Vector3.Distance(SpinyPlume(p.World).Position, new Vector3(8.6f, 0f, 0f)), Is.LessThan(0.1f));
            },
        });
        Assert.That(run.Passed, run.ToString);
    }

    // The bubble used to spawn four seconds after it began cleansing, in a state suspected of keeping it invisible.
    [TestCase(Na)]
    [TestCase(Jp)]
    public void BubbleAppearsTheMomentItStartsCleansing(int strat)
    {
        var diedAt = Vector3.Zero;
        float? appeared = null, cleansed = null;
        var run = ScenarioRun.Execute(typeof(UwuP1GarudaScenario), strat, 3, new ScenarioRunOptions
        {
            PlayerRole = OffTank, Takeovers = [new(42f, null)], StopAt = 48f,
            Probe = p =>
            {
                if (p.Crossed(43.1f)) diedAt = SpinyPlume(p.World).Position;
                if (p.Crossed(43.2f)) p.Member(OffTank)!.SetPosition(diedAt);
                if (p.Time > 43.2f && cleansed == null && !p.Member(OffTank)!.HasStatus(StatusId.ThermalLow)) cleansed = p.Time;
                if (appeared != null || p.World.Children.OfType<SimEventObject>().FirstOrDefault(e => e.EObjRowId == EObjId.SuperCycloneBubble) is not { } bubble) return;
                appeared = p.Time;
                Assert.That(Vector3.Distance(bubble.Position, diedAt), Is.LessThan(0.2f));
                Assert.That(bubble.SpawnConfig.TimelineState, Is.Zero);
                Assert.That(bubble.SpawnConfig.TargetableStatus, Is.EqualTo(5));
                Assert.That(bubble.SpawnConfig.Arg2, Is.EqualTo(0x00500003));
                Assert.That((uint)bubble.SpawnConfig.EventId, Is.EqualTo(DirectorEventId));
            },
        });
        Assert.That(run.Passed, run.ToString);
        Assert.That(appeared, Is.EqualTo(43.45f).Within(0.05f));
        Assert.That(cleansed, Is.EqualTo(appeared).Within(2 * ScenarioRun.FrameSeconds));
    }

    [TestCase(Na)]
    [TestCase(Jp)]
    public void MesohighCleansesASecondLaterAndWakesHerAfterThat(int strat)
    {
        float? highAt = null, wokenAt = null;
        var run = ScenarioRun.Execute(typeof(UwuP1GarudaScenario), strat, 3, new ScenarioRunOptions
        {
            StopAt = 127f,
            Probe = p =>
            {
                if (highAt == null && Enum.GetValues<PartyRole>().Any(r => p.Member(r)!.HasStatus(StatusId.ThermalHigh))) highAt = p.Time;
                if (wokenAt == null && p.World.Children.OfType<SimEnemy>().Any(e => e.HasStatus(StatusId.Woken))) wokenAt = p.Time;
            },
        });
        Assert.That(run.Passed, run.ToString);
        Assert.That(highAt, Is.EqualTo(125.64f).Within(0.1f));
        Assert.That(wokenAt, Is.EqualTo(126.24f).Within(0.1f));
    }

    [TestCase(Na, OffTank, CasterDps)]
    [TestCase(Jp, CasterDps, MainTank)]
    public void OverlappingMesohighsKillBothHolders(int strat, PartyRole west, PartyRole east)
    {
        (Vector3 West, Vector3 East) held = default;
        var restored = false;
        var woken = false;
        var run = ScenarioRun.Execute(typeof(UwuP1GarudaScenario), strat, 7, new ScenarioRunOptions
        {
            StopAt = 127f, WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                woken |= p.World.Children.OfType<SimEnemy>().Any(e => e.HasStatus(StatusId.Woken));
                if (p.Crossed(124.61f))
                {
                    held = (p.Member(west)!.Position, p.Member(east)!.Position);
                    p.Member(west)!.SetPosition(new Vector3(-1.2f, 0f, -4f));
                    p.Member(east)!.SetPosition(new Vector3(1.2f, 0f, -4f));
                }
                if (!p.Crossed(124.66f)) return;
                p.Member(west)!.SetPosition(held.West);
                p.Member(east)!.SetPosition(held.East);
                restored = true;
            },
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(restored);
        Assert.That(run.Elapsed, Is.GreaterThanOrEqualTo(127f));
        Assert.That(run.Deaths.Select(d => (d.Role, d.ActionId)), Is.EquivalentTo(new[] { (west, (uint?)ActionId.Mesohigh), (east, (uint?)ActionId.Mesohigh) }));
        Assert.That(woken, Is.False);
    }

    [Test]
    public void NoSpinyPlumeLeavesNoBubble()
    {
        var bubbles = 0;
        var run = ScenarioRun.Execute(typeof(UwuP1GarudaScenario), Jp, 3, new ScenarioRunOptions
        {
            StopAt = 45f, WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                if (p.Crossed(40f))
                {
                    SpinyPlume(p.World).Despawn();
                    typeof(UwuP1GarudaScenario).GetField("spiny", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .SetValue(p.Game.Catalog.Scenarios.Single(s => s is UwuP1GarudaScenario), null);
                }
                bubbles += p.World.Children.OfType<SimEventObject>().Count(e => e.EObjRowId == EObjId.SuperCycloneBubble);
            },
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.Elapsed, Is.GreaterThanOrEqualTo(45f));
        Assert.That(bubbles, Is.Zero);
    }

    [TestCase(Na)]
    [TestCase(Jp)]
    public void CastsAndEffectsReachActorsThatArriveLate(int strat)
    {
        FakeBattleCharas client = null!;
        var run = ScenarioRun.Execute(typeof(UwuP1GarudaScenario), strat, 11, new ScenarioRunOptions
        {
            Overrides = _ =>
            {
                client = (FakeBattleCharas)Natives.BattleCharas;
                client.PacketSpawnFrames = (5, 5);
            },
            Probe = p =>
            {
                if (p.Crossed(13.6f)) Assert.That(Casting(p.World, ActionId.GreatWhirlwind), Is.EqualTo(1));
                if (p.Crossed(87.6f)) Assert.That(VisibleSisters(p.World), Is.Zero);
                if (p.Crossed(87.8f)) Assert.That(VisibleSisters(p.World), Is.EqualTo(2));
                if (p.Crossed(92.1f)) Assert.That(VisibleSisters(p.World), Is.EqualTo(2));
                if (p.Crossed(96.8f)) Assert.That(Casting(p.World, ActionId.EyeOfTheStorm), Is.EqualTo(1));
                if (p.Crossed(102.5f)) Assert.That(Casting(p.World, ActionId.GreatWhirlwind), Is.EqualTo(2));
            },
        });
        Assert.That(run.Passed, run.ToString);
        Assert.That(client.ActionEffects.Count(e => e.Effect.ActionId == ActionId.SuperCycloneAwaken), Is.EqualTo(4));
        if (strat == Jp) Assert.That(client.ActionEffects.Count(e => e.Effect.ActionId == ActionId.SuperCyclone), Is.EqualTo(6));
    }

    private static int Casting(SimWorld world, uint actionId) =>
        world.Children.OfType<SimEnemy>().Count(e => e.IsCasting && e.CastActionId == actionId);

    private static int VisibleSisters(SimWorld world) =>
        world.Children.OfType<SimEnemy>().Count(e => e.BNpcBaseId == BNpcBaseId.SuparnaChirada && e.Proxy?.IsDrawObjectVisible == true);

    private static SimEnemy SpinyPlume(SimWorld world) =>
        world.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.SpinyPlume);

    [TestCase(Na, -6.8f, 6.2f)]
    [TestCase(Jp, 8.6f, 0f)]
    public void StandingOnTheSpinyPlumeFails(int strat, float x, float z)
    {
        var run = ScenarioRun.Execute(typeof(UwuP1GarudaScenario), strat, 3, new ScenarioRunOptions
        {
            PlayerRole = MeleeDpsA, Takeovers = [new(37f, new Vector2(x, z))], StopAt = 42f, WriteArtifactsOnFailure = false,
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.Deaths.Any(d => d.Role == MeleeDpsA && d.ActionId == ActionId.Gigastorm), run.ToString);
    }

    [Test]
    public void MainTankWhoDodgedSlipstreamDoesNotDragItsCone()
    {
        var run = ScenarioRun.Execute(typeof(UwuP1GarudaScenario), Jp, 3, new ScenarioRunOptions
        {
            PlayerRole = MainTank, Takeovers = [new(5.6f, new Vector2(0f, 4f))], StopAt = 8f, WriteArtifactsOnFailure = false,
        });
        Assert.That(run.Passed, run.ToString);
    }

    [TestCase(7f, 3f, true)]
    [TestCase(7f, -3f, true)]
    [TestCase(2f, 6f, true)]
    [TestCase(1f, 6f, false)]
    [TestCase(-3f, 3f, false)]
    public void OffAxisDpsNearerThanTheTankTakesTheOpeningSong(float ahead, float aside, bool hit)
    {
        var run = ScenarioRun.Execute(typeof(UwuP1GarudaScenario), Jp, 3, new ScenarioRunOptions
        {
            PlayerRole = MeleeDpsA, Takeovers = [new(8.5f, null)], StopAt = 11f, WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                if (p.Crossed(10.2f)) p.Member(MeleeDpsA)!.SetPosition(new Vector3(ahead, 0f, -0.7f + aside));
            },
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.Deaths.Any(d => d.Role == MeleeDpsA && d.ActionId == ActionId.MistralSongBoss), Is.EqualTo(hit), run.ToString);
    }

    // Suparna sings from the west; the off tank takes her at the ring, 9.7y out.
    [TestCase(7f, 3f, true)]
    [TestCase(7f, 6f, false)]
    [TestCase(12f, 3f, false)]
    public void OffAxisDpsNearerThanTheTankTakesASistersSong(float ahead, float aside, bool hit)
    {
        var run = ScenarioRun.Execute(typeof(UwuP1GarudaScenario), Jp, 3, new ScenarioRunOptions
        {
            PlayerRole = MeleeDpsA, Takeovers = [new(98f, null)], StopAt = 100f, WriteArtifactsOnFailure = false,
            Overrides = o =>
            {
                var forced = (UwuP1GarudaStateOverrides)o;
                forced.SuparnaSongBearing = 270f;
                forced.ChiradaSongBearing = 90f;
                forced.SistersSongTargets = [RegenHealer, ShieldHealer];
            },
            Probe = p =>
            {
                if (p.Crossed(99.1f)) p.Member(MeleeDpsA)!.SetPosition(new Vector3(-UwuP1GarudaState.SongSpotRadius + ahead, 0f, aside));
                if (p.Crossed(99.3f)) p.Member(MeleeDpsA)!.SetPosition(Vector3.Zero);
            },
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.Deaths.Any(d => d.Role == MeleeDpsA && d.ActionId == ActionId.MistralSongSuparnaChirada), Is.EqualTo(hit), run.ToString);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OneTankInFrontOfBothSistersFails(bool both)
    {
        var run = ScenarioRun.Execute(typeof(UwuP1GarudaScenario), Jp, 3, new ScenarioRunOptions
        {
            PlayerRole = MainTank, Takeovers = [new(98f, null)], StopAt = 100f, WriteArtifactsOnFailure = false,
            Overrides = o =>
            {
                var forced = (UwuP1GarudaStateOverrides)o;
                forced.SuparnaSongBearing = 0f;
                forced.ChiradaSongBearing = 270f;
            },
            Probe = p =>
            {
                if (!p.Crossed(99.1f)) return;
                if (both) p.Member(OffTank)!.SetPosition(new Vector3(6f, 0f, 6f));
                p.Member(MainTank)!.SetPosition(both ? new Vector3(-5f, 0f, -5f) : new Vector3(0f, 0f, -9.8f));
            },
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.Deaths.Any(d => d.Role == MainTank && d.ActionId == ActionId.MistralSongSuparnaChirada), Is.EqualTo(both), run.ToString);
    }

    [TestCase(Na)]
    [TestCase(Jp)]
    public void EachSistersSongLeavesAWhirlwindUnderItsTank(int strat)
    {
        var tanks = Array.Empty<Vector3>();
        var run = ScenarioRun.Execute(typeof(UwuP1GarudaScenario), strat, 3, new ScenarioRunOptions
        {
            StopAt = 102.6f,
            Probe = p =>
            {
                if (p.Crossed(99.2f)) tanks = [p.Member(MainTank)!.Position, p.Member(OffTank)!.Position];
                if (!p.Crossed(102.5f)) return;
                var casting = p.World.Children.OfType<SimEnemy>().Where(e => e.IsCasting && e.Casting.ActionId == ActionId.GreatWhirlwind).ToList();
                Assert.That(casting, Has.Count.EqualTo(2));
                foreach (var tank in tanks)
                    Assert.That(casting.Min(c => Vector3.Distance(c.Position, tank)), Is.LessThan(0.5f));
            },
        });
        Assert.That(run.Passed, run.ToString);
    }
}
