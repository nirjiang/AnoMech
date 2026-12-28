using System.Text.Json;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru.P1ToP5;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

public class CombatStatsTests
{
    // Whether a hit of this base amount with these flags at these stats rolls to this: one of CombatStats.Roll's eleven
    // spreads. For a run whose bots also draw from the hit stream, where no replay lines up.
    internal static bool RollsTo(uint amount, uint baseAmount, byte flags, CombatStats stats)
        => Enumerable.Range(95, 11).Any(spread => Scaled(baseAmount, flags, stats) * spread / 100 == amount);

    // RollsTo with whatever flags the stats can roll: a hit whose flags the test doesn't see.
    internal static bool HitsTo(uint amount, uint baseAmount, CombatStats stats)
        => Rollable(stats).Any(flags => RollsTo(amount, baseAmount, flags, stats));

    // A DoT tick's: the spread first, then the flags the stats can roll (CombatStats.RollTick).
    internal static bool TicksTo(uint amount, uint baseAmount, CombatStats stats)
        => Enumerable.Range(95, 11).Any(spread => Rollable(stats).Any(flags => Scaled(baseAmount * spread / 100, flags, stats) == amount));

    private static IEnumerable<byte> Rollable(CombatStats stats)
        => new byte[] { 0, ActionEffectEntry.CriticalHit, ActionEffectEntry.DirectHit, ActionEffectEntry.CriticalHit | ActionEffectEntry.DirectHit }
            .Where(flags => ((flags & ActionEffectEntry.CriticalHit) == 0 ? stats.CriticalRate < 1000 : stats.CriticalRate > 0)
                && ((flags & ActionEffectEntry.DirectHit) == 0 ? stats.DirectHitChance < 1000 : stats.DirectHitChance > 0));

    private static long Scaled(long amount, byte flags, CombatStats stats)
    {
        if ((flags & ActionEffectEntry.CriticalHit) != 0) amount = amount * stats.CriticalMultiplier / 1000;
        if ((flags & ActionEffectEntry.DirectHit) != 0) amount = amount * 125 / 100;
        return amount;
    }

    // An item above the sync loses its materia but keeps its HQ bonus, up to the sync's cap; one within it counts both;
    // food adds its share of the total, at most its max. How the game itself reads an item's HQ bonus and stacked
    // materia is native (InventoryItem.GetParameterValue) and isn't checked here.
    [Test]
    public void SyncedStatsCapGearAboveTheSyncWithoutItsMateriaThenAddFood()
    {
        CombatStats.GearStat[] gear =
        [
            // Within the sync: HQ, 200 + 20, with two critical hit materia of 54.
            new(WithMateria: 328, WithoutMateria: 220, SyncCap: 250, AboveSync: false),
            // Above it: HQ, 300 + 30, over the cap even without its materia.
            new(WithMateria: 438, WithoutMateria: 330, SyncCap: 306, AboveSync: true),
            // Above it: HQ, 200 + 20, under the cap once its 54 is gone.
            new(WithMateria: 274, WithoutMateria: 220, SyncCap: 306, AboveSync: true),
            new(WithMateria: 0, WithoutMateria: 0, SyncCap: 306, AboveSync: true),
        ];
        Assert.Multiple(() =>
        {
            // 420 + 328 + 306 + 220 = 1,274.
            Assert.That(CombatStats.SyncedStat(CombatStats.LevelBase, gear, null), Is.EqualTo(1_274));
            // 10% is 127, past the meal's 100.
            Assert.That(CombatStats.SyncedStat(CombatStats.LevelBase, gear, new(10, 100, Relative: true)), Is.EqualTo(1_374));
            // 3% is 38.22, rounded down.
            Assert.That(CombatStats.SyncedStat(CombatStats.LevelBase, gear, new(3, 100, Relative: true)), Is.EqualTo(1_312));
            Assert.That(CombatStats.SyncedStat(CombatStats.LevelBase, gear, new(25, 25, Relative: false)), Is.EqualTo(1_299));
        });
    }

    [TestCase(100, 420, 420, CombatStatsSource.PlayerState, true)]
    [TestCase(100, 10_000, 3_100, CombatStatsSource.Synced, true)]
    [TestCase(100, 2_000, 2_000, CombatStatsSource.Baseline, false)]
    [TestCase(100, 2_000, 2_000, (CombatStatsSource)9, false)]
    [TestCase(90, 2_000, 2_000, CombatStatsSource.Synced, false)]
    [TestCase(100, 419, 2_000, CombatStatsSource.Synced, false)]
    [TestCase(100, 2_000, 10_001, CombatStatsSource.Synced, false)]
    [TestCase(100, int.MinValue, int.MaxValue, CombatStatsSource.PlayerState, false)]
    public void OnlyAPlayersOwnSnapshotAtTheSupportedLevelWithinBoundsIsUsable(int level, int criticalHit, int directHit, CombatStatsSource source, bool usable)
        => Assert.That(new CombatStats((byte)level, criticalHit, directHit, source).Usable, Is.EqualTo(usable));

    internal static readonly OutputStats Output = new(5_111, 380, 270, 350, 2_503, 146, 146, 2_640);

    // Output stats come only from the client's own attributes and stay within bounds; one that doesn't leaves the rates usable.
    [TestCase(CombatStatsSource.PlayerState, 0, true)]
    [TestCase(CombatStatsSource.Synced, 0, false)]
    [TestCase(CombatStatsSource.PlayerState, 1, false)]
    [TestCase(CombatStatsSource.PlayerState, 2, false)]
    [TestCase(CombatStatsSource.PlayerState, 3, false)]
    [TestCase(CombatStatsSource.PlayerState, 4, false)]
    [TestCase(CombatStatsSource.PlayerState, 5, true)]
    public void OutputStatsAreUsableOnlyFromTheClientsOwnAttributesWithinBounds(CombatStatsSource source, int broken, bool usable)
    {
        var output = broken switch
        {
            1 => Output with { Determination = 419 },
            2 => Output with { PhysicalDamage = -1 },
            3 => Output with { DelayMs = 0 },
            4 => Output with { PhysicalDamage = 0, MagicDamage = 0 },
            5 => Output with { MagicDamage = 0 },
            _ => Output,
        };
        var stats = new CombatStats(CombatStats.SupportedLevel, 2_000, 1_500, source, output);
        Assert.That((stats.OutputUsable, stats.Usable), Is.EqualTo((usable, true)));
    }

    // The RDM a native smoke read in the inn: 3,426 critical hit is 26.6% and ×1.616, 1,986 direct hit 30.9%; the level's
    // base is 5%, ×1.4 and none; past the divisor's reach a rate stops at certain.
    [TestCase(3_426, 1_986, 266, 1_616, 309)]
    [TestCase(420, 420, 50, 1_400, 0)]
    [TestCase(10_000, 10_000, 739, 2_089, 1_000)]
    public void RatesAndTheCriticalMultiplierFollowLevel100sTier(int criticalHit, int directHit, int criticalRate, int multiplier, int directRate)
    {
        var stats = new CombatStats(CombatStats.SupportedLevel, criticalHit, directHit, CombatStatsSource.Synced);
        Assert.That((stats.CriticalRate, stats.CriticalMultiplier, stats.DirectHitChance), Is.EqualTo((criticalRate, multiplier, directRate)));
    }

    // A hit floors at each step, critical, then direct, then the spread; a DoT tick takes the spread first. Forced flags
    // still take all three draws.
    [Test]
    public void AHitFloorsEachStepInOrderAndATickTakesTheSpreadFirst()
    {
        var stats = new CombatStats(CombatStats.SupportedLevel, 3_426, 1_986, CombatStatsSource.Synced);
        const byte both = ActionEffectEntry.CriticalHit | ActionEffectEntry.DirectHit;
        var draws = new Rng(7);
        _ = (draws.Next(1000), draws.Next(1000));
        var spread = 95 + draws.Next(11);
        var rng = new Rng(7);
        var hit = stats.Roll(1_001, both, rng);

        var tickDraws = new Rng(8);
        var (critical, direct, tickSpread) = (tickDraws.Next(1000) < 266, tickDraws.Next(1000) < 309, 95 + tickDraws.Next(11));
        long tick = 1_001 * tickSpread / 100;
        if (critical) tick = tick * 1_616 / 1_000;
        if (direct) tick = tick * 125 / 100;
        Assert.Multiple(() =>
        {
            // 1,001 × 1.616 = 1,617; × 1.25 = 2,021; then the spread.
            Assert.That(hit, Is.EqualTo(((uint)(2_021 * spread / 100), both)));
            Assert.That(rng.Next(1000), Is.EqualTo(draws.Next(1000)), "the forced hit drew its three");
            Assert.That(stats.RollTick(1_001, new Rng(8)), Is.EqualTo((uint)tick));
        });
    }

    // A heal floors its critical, then a 97-103% spread; a regen's pulse takes the spread first. A forced critical still
    // takes both draws, and neither draws a direct hit.
    [Test]
    public void AHealFloorsItsCriticalThenItsSpreadAndAPulseTakesTheSpreadFirst()
    {
        var stats = new CombatStats(CombatStats.SupportedLevel, 3_426, 1_986, CombatStatsSource.Synced);
        var draws = new Rng(7);
        _ = draws.Next(1000);
        var spread = 97 + draws.Next(7);
        var rng = new Rng(7);
        var heal = stats.RollHeal(1_001, forced: true, rng);

        var pulseDraws = new Rng(8);
        var (critical, pulseSpread) = (pulseDraws.Next(1000) < 266, 97 + pulseDraws.Next(7));
        long pulse = 1_001 * pulseSpread / 100;
        if (critical) pulse = pulse * 1_616 / 1_000;
        Assert.Multiple(() =>
        {
            // 1,001 × 1.616 = 1,617; then the spread.
            Assert.That(heal, Is.EqualTo(((uint)(1_617 * spread / 100), true)));
            Assert.That(rng.Next(1000), Is.EqualTo(draws.Next(1000)), "the forced critical drew its two");
            Assert.That(stats.RollHealTick(1_001, new Rng(8)), Is.EqualTo((uint)pulse));
        });
    }

    // An Entered from a build without the field reads as no snapshot, and an undefined source as an unusable one; stats from
    // a build without output stats read as having none.
    [Test]
    public void AnEnteredFromAnOlderBuildCarriesNoStats()
    {
        var peer = Guid.NewGuid();
        var stats = new CombatStats(CombatStats.SupportedLevel, 2_000, 1_500, CombatStatsSource.Synced);
        var withOutput = new CombatStats(CombatStats.SupportedLevel, 2_000, 1_500, CombatStatsSource.PlayerState, Output);
        var old = JsonSerializer.Deserialize<MpMessage>($"{{\"t\":\"entered\",\"PeerId\":\"{peer}\",\"RunId\":4}}");
        var odd = JsonSerializer.Deserialize<MpMessage>(
            $"{{\"t\":\"entered\",\"PeerId\":\"{peer}\",\"RunId\":4,\"Stats\":{{\"Level\":100,\"CriticalHit\":2000,\"DirectHitRate\":1500,\"Source\":9}}}}");
        var older = JsonSerializer.Deserialize<MpMessage>(
            $"{{\"t\":\"entered\",\"PeerId\":\"{peer}\",\"RunId\":4,\"Stats\":{{\"Level\":100,\"CriticalHit\":2000,\"DirectHitRate\":1500,\"Source\":2}}}}");
        var sent = JsonSerializer.Deserialize<MpMessage>(JsonSerializer.Serialize<MpMessage>(new EnteredMessage(peer, 4, stats)));
        var sentOutput = JsonSerializer.Deserialize<MpMessage>(JsonSerializer.Serialize<MpMessage>(new EnteredMessage(peer, 4, withOutput)));
        Assert.Multiple(() =>
        {
            Assert.That(old, Is.EqualTo(new EnteredMessage(peer, 4)));
            Assert.That(odd, Is.TypeOf<EnteredMessage>().And.Property(nameof(EnteredMessage.Stats)).Property(nameof(CombatStats.Usable)).False);
            Assert.That(older, Is.EqualTo(new EnteredMessage(peer, 4, stats)));
            Assert.That(sent, Is.EqualTo(new EnteredMessage(peer, 4, stats)));
            Assert.That(sentOutput, Is.EqualTo(new EnteredMessage(peer, 4, withOutput)));
            Assert.That(JsonSerializer.Serialize(withOutput), Does.Not.Contain(nameof(CombatStats.OutputUsable)), "the host works it out");
        });
    }

    // As each run starts, the local player's seat takes what its sync gives, read then, and every AI seat the
    // baseline; one it can't use leaves the seat at the baseline too. The run log says which.
    [Test]
    public void TheLocalSeatTakesItsOwnStatsAsEachRunStarts()
    {
        using var duty = new DutyHarness(typeof(FruP1ToP5Scenario), PartyRole.MeleeDpsA, debugBot: false) { SelectedAi = null };
        List<string> Lines() => ((TraceLog)(object)Plugin.Log).Lines.Where(line => line.Contains("[SimParty] MeleeDpsA damage stats: ")).ToList();
        List<string> OutputLines() => ((TraceLog)(object)Plugin.Log).Lines.Where(line => line.Contains("[SimParty] MeleeDpsA output stats: ")).ToList();
        var first = new CombatStats(CombatStats.SupportedLevel, 2_514, 1_380, CombatStatsSource.PlayerState, Output);
        duty.Fake.Zone.CombatStats = first;
        duty.Start();
        var party = duty.Game.World.Party;
        Assert.Multiple(() =>
        {
            Assert.That(party.CombatStatsOf(duty.Player), Is.EqualTo(first));
            Assert.That(party.AllMembers().OfType<SimPartyNpc>().Select(party.CombatStatsOf).ToList(), Has.Count.EqualTo(7).And.All.EqualTo(CombatStats.Baseline));
            Assert.That(Lines(), Is.EqualTo(new[] { $"[SimParty] MeleeDpsA damage stats: {first}." }).Using<string, string>((line, end) => line.EndsWith(end)));
            Assert.That(OutputLines(), Is.EqualTo(new[] { $"output stats: {Output} (PlayerState)." }).Using<string, string>((line, end) => line.EndsWith(end)));
        });

        // Output stats on a synced read are dropped on their own, the rates kept, and the first run's aren't carried over.
        var second = new CombatStats(CombatStats.SupportedLevel, 1_900, 2_250, CombatStatsSource.Synced, Output);
        duty.Fake.Zone.CombatStats = second;
        duty.Game.GodMode = false;
        duty.Player.Die(SimCharacterDeathExtensions.Environment, "test");
        duty.RunUntil(() => duty.Starts == 2, 10f, "the wipe's restart");
        Assert.Multiple(() =>
        {
            Assert.That(party.CombatStatsOf(duty.Player), Is.EqualTo(second with { Output = null }), "the restart read it again");
            Assert.That(OutputLines()[^1], Does.EndWith($"output stats: none (rejected {Output} (Synced))."));
        });

        var synced = second with { Level = 90 };
        duty.Fake.Zone.CombatStats = synced;
        duty.Player.Die(SimCharacterDeathExtensions.Environment, "test");
        duty.RunUntil(() => duty.Starts == 3, 10f, "the second restart");
        Assert.Multiple(() =>
        {
            Assert.That(party.CombatStatsOf(duty.Player), Is.EqualTo(CombatStats.Baseline));
            Assert.That(Lines()[^1], Does.EndWith($"damage stats: {CombatStats.Baseline} (rejected {synced})."));
        });
        duty.Game.LeaveNow();
        Assert.That(party.CombatStatsOf(duty.Player), Is.EqualTo(CombatStats.Baseline), "none left once the run ended");
    }

    // The whole duty's stages share its run's ledger and party, so its one snapshot holds from P1 to Pandora.
    [Test]
    public void TheWholeDutyKeepsTheRunsStatsThroughEveryStage()
    {
        var own = new CombatStats(CombatStats.SupportedLevel, 2_514, 1_380, CombatStatsSource.Synced);
        var seen = new List<(uint Boss, CombatStats Stats)>();
        var run = ScenarioRun.Execute(typeof(FruP1ToP5Scenario), 0, 11, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.CasterDps,
            Configure = _ => ((FakeZoneControl)Natives.Zone).CombatStats = own,
            Probe = p =>
            {
                if (p.World.Combat?.Boss is not { } boss || p.World.Party.Player is not { } player) return;
                var now = (boss.BNpcBaseId, p.World.Party.CombatStatsOf(player));
                if (seen.Count == 0 || seen[^1] != now) seen.Add(now);
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(seen, Is.EqualTo(new[] { BNpcBaseId.Fatebreaker, BNpcBaseId.UsurperP2, BNpcBaseId.OracleP3, BNpcBaseId.UsurperP4, BNpcBaseId.Pandora }
            .Select(boss => (boss, own))));
    }
}
