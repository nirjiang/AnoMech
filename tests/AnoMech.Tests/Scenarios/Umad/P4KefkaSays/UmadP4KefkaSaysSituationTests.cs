using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Umad.P4KefkaSays;

namespace AnoMech.Tests;

public class UmadP4KefkaSaysSituationTests
{
    private const int YanStrat = 2;

    [TearDown]
    public void ReleaseSeats() => PerRole.ForceSeats = false;

    // Every truth and order of the two element/gaze sets and the two Chaos casts, against every Neo
    // Exdeath direction. The other rolls cycle at their own strides, so all of their values, the eight
    // player seats and each seat's eight debuff pairs come up as well.
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(YanStrat)]
    public void EverySituationClears(int strat)
    {
        var failures = new List<string>();
        for (var i = 0; i < 512; i++)
        {
            var n = i;
            var player = (PartyRole)(n / 8 % 8);
            var run = ScenarioRun.Execute(typeof(UmadP4KefkaSaysScenario), strat, 1000 + n, new ScenarioRunOptions
            {
                PlayerRole = player,
                WriteArtifactsOnFailure = false,
                Overrides = o => Situation((UmadP4KefkaSaysStateOverrides)o, n, player),
            });
            if (!run.Passed) failures.Add($"situation {n}: {run}");
        }
        Assert.That(failures, Is.Empty, () => $"{failures.Count}/512 failed:{Environment.NewLine}{string.Join(Environment.NewLine, failures.Take(5))}");
    }

    private static void Situation(UmadP4KefkaSaysStateOverrides o, int n, PartyRole player)
    {
        bool Bit(int value, int bit) => (value >> bit & 1) != 0;
        o.NeoExdeathDirection = Direction.All[n % 8];
        o.ExdeathCast1Real = Bit(n, 3);
        o.ExdeathCast2 = Bit(n, 4) ? ExdeathCast2Mode.Real : ExdeathCast2Mode.Fake;
        o.Wave1First = Bit(n, 5);
        o.InfernoFirst = Bit(n, 6);
        o.ChaosCast1Real = Bit(n, 7);
        o.ChaosCast2Real = Bit(n, 8);
        var other = n * 37 % 512;
        o.ExdeathCast3Real = Bit(other, 0);
        o.ExdeathCast4Real = Bit(other, 1);
        o.Antilight0White = Bit(other, 2);
        o.Debuffs[player] = (GrandCrossDebuffs)(n * 5 / 8 % 8);
        o.FloodDebuffs[player] = (FloodDebuffs)(n / 3 % 4);
        for (var k = 0; k < 5; k++)
        {
            var layout = n / 5 + n * (k + 1);
            o.BlizzardOffset[k] = layout & 1;
            o.LightningOffset[k] = layout >> 1 & 1;
            o.LightningOrientation[k] = Bit(layout, 2) ? 1f : -1f;
            o.BlizzardReal[k] = Bit(other, 3 + k % 3);
            o.LightningReal[k] = Bit(other, 6 + k % 3);
        }
    }

    [Test]
    public void ARequestedSeatGetsItsDebuffs([Values] GrandCrossDebuffs debuffs, [Values] FloodDebuffs flood)
    {
        foreach (var role in PerRole.All)
            for (var seed = 0; seed < 20; seed++)
            {
                var overrides = new UmadP4KefkaSaysStateOverrides();
                overrides.Debuffs[role] = debuffs;
                overrides.FloodDebuffs[role] = flood;
                var state = Roll(seed, overrides);
                AssertLegal(state);
                AssertHolds(state, role, debuffs);
                AssertHolds(state, role, flood);
            }
    }

    [Test]
    public void AFullGroupOfCompatibleRequestsIsHonoured()
    {
        for (var seed = 0; seed < 50; seed++)
        {
            var overrides = new UmadP4KefkaSaysStateOverrides();
            GrandCrossDebuffs[] debuffs =
                [GrandCrossDebuffs.WaterThenBomb, GrandCrossDebuffs.BombThenWater, GrandCrossDebuffs.ShriekThenLightning, GrandCrossDebuffs.LightningThenShriek];
            foreach (var role in PerRole.All)
            {
                overrides.Debuffs[role] = debuffs[(int)role % 4];
                overrides.FloodDebuffs[role] = (FloodDebuffs)((int)role % 4);
            }
            var state = Roll(seed, overrides);
            Assert.That(overrides.Validate().Problems, Is.Empty);
            AssertLegal(state);
            foreach (var role in PerRole.All)
            {
                AssertHolds(state, role, debuffs[(int)role % 4]);
                AssertHolds(state, role, (FloodDebuffs)((int)role % 4));
            }
        }
    }

    [Test]
    public void ConflictingRequestsAreNamedAndTheEarlierSeatWins([Values] GrandCrossDebuffs first, [Values] GrandCrossDebuffs second)
    {
        var overrides = new UmadP4KefkaSaysStateOverrides();
        overrides.Debuffs[PartyRole.MainTank] = first;
        overrides.Debuffs[PartyRole.ShieldHealer] = second;
        for (var seed = 0; seed < 20; seed++)
        {
            var state = Roll(seed, overrides);
            AssertLegal(state);
            AssertHolds(state, PartyRole.MainTank, first);
            if (!overrides.Validate().Any) AssertHolds(state, PartyRole.ShieldHealer, second);
        }
        Assert.That(overrides.Validate().Any, Is.EqualTo(first.FirstSlot() == second.FirstSlot() || first.SecondSlot() == second.SecondSlot()));
    }

    [Test]
    public void UnforcedRollsReachEverySituation()
    {
        var truths = new HashSet<string>();
        var mysteries = new HashSet<string>();
        var debuffs = new HashSet<string>();
        for (var seed = 0; seed < 4000; seed++)
        {
            var s = Roll(seed, new());
            AssertLegal(s);
            truths.Add($"{s.Wave1True}{s.Wave2True}{s.Wave1First}{s.InfernoMystery.IsTrue}{s.TsunamiMystery.IsTrue}{s.ChaosMysteries[0] == s.InfernoMystery}");
            for (var k = 0; k < 5; k++)
            {
                var m = s.Mystery[k];
                mysteries.Add($"{k}{m.Blizzard.Lockon}{m.Lightning.Lockon}{m.BlizzardOffset}{m.LightningOffset}{m.LightningOrientation}");
            }
            foreach (var role in PerRole.All)
                debuffs.Add($"{role}{Array.IndexOf(s.Wave1.List, role) % 4}{Array.IndexOf(s.Wave2.List, role) % 4}");
        }
        Assert.That(truths, Has.Count.EqualTo(64));
        Assert.That(mysteries, Has.Count.EqualTo(5 * 32));
        Assert.That(debuffs, Has.Count.EqualTo(8 * 8));
    }

    // Seen from Neo Exdeath as north: supports take the near half of the Flood and DPS the far half,
    // then the short elements stack the same way.
    [Test]
    public void YanTakesTheFloodAndShortElementsFromNeoExdeath([Values(0, 1, 2, 3, 4, 5, 6, 7)] int direction)
    {
        var checkedTimes = 0;
        var toNorth = new Direction(-Direction.All[direction].RadiansFromNorth);
        ScenarioRun.Execute(typeof(UmadP4KefkaSaysScenario), YanStrat, 7 + direction, new ScenarioRunOptions
        {
            StopAt = 72f,
            Overrides = o =>
            {
                UmadP4KefkaSaysScenarioTests.Pin((UmadP4KefkaSaysStateOverrides)o);
                ((UmadP4KefkaSaysStateOverrides)o).NeoExdeathDirection = Direction.All[direction];
            },
            Probe = p =>
            {
                if (p.Crossed(62.6f))
                {
                    checkedTimes++;
                    foreach (var role in PerRole.All)
                        Assert.That(Local(p, role).Z, role.IsDps() ? Is.InRange(6f, 10f) : Is.InRange(-10f, -6f), $"{role} at the Flood");
                }
                if (p.Crossed(71f))
                {
                    checkedTimes++;
                    foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank, PartyRole.ShieldHealer })
                        Assert.That(Vector3.Distance(Local(p, role), new Vector3(0, 0, -7)), Is.LessThan(1f), $"{role} in the support stack");
                    foreach (var role in new[] { PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.CasterDps })
                        Assert.That(Vector3.Distance(Local(p, role), new Vector3(0, 0, 7)), Is.LessThan(1f), $"{role} in the DPS stack");
                }
            },
        });
        Assert.That(checkedTimes, Is.EqualTo(2));

        Vector3 Local(ScenarioProbe p, PartyRole role) => toNorth.Apply(p.World.Party.Get(role)!.Position);
    }

    private static UmadP4KefkaSaysState Roll(int seed, UmadP4KefkaSaysStateOverrides overrides)
    {
        PerRole.ForceSeats = true;
        return new UmadP4KefkaSaysState(new Rng(seed), SimParty.Empty, overrides);
    }

    // The fight's own rules: the groups never mix, and Grand Cross 1's gaze and bomb holders take
    // Grand Cross 2's elements and the other way round.
    private static void AssertLegal(UmadP4KefkaSaysState s)
    {
        foreach (var wave in new[] { s.Wave1, s.Wave2, s.Wave3 })
        {
            Assert.That(wave.List, Is.EquivalentTo(PerRole.All));
            Assert.That(wave.List.Take(4).All(r => !r.IsDps()), Is.True);
        }
        foreach (var role in PerRole.All)
            Assert.That(Array.IndexOf(s.Wave1.List, role) % 4 < 2, Is.Not.EqualTo(Array.IndexOf(s.Wave2.List, role) % 4 < 2));
    }

    private static void AssertHolds(UmadP4KefkaSaysState s, PartyRole role, GrandCrossDebuffs debuffs)
    {
        Assert.That(Array.IndexOf(s.Wave1.List, role) % 4, Is.EqualTo(debuffs.FirstSlot()), $"{role} {debuffs}");
        Assert.That(Array.IndexOf(s.Wave2.List, role) % 4, Is.EqualTo(debuffs.SecondSlot()), $"{role} {debuffs}");
    }

    private static void AssertHolds(UmadP4KefkaSaysState s, PartyRole role, FloodDebuffs flood)
    {
        var slot = Array.IndexOf(s.Wave3.List, role);
        Assert.That(slot % 2 == 0, Is.EqualTo(flood.IsBeyondDeath()), $"{role} {flood}");
        Assert.That(s.Wounds[slot], Is.EqualTo(flood.IsWhiteWound()), $"{role} {flood}");
    }
}
