using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.P1Fatebreaker;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

// Driven by direct Tick calls in exact binary steps, so the pulses fall on whole seconds and nothing
// else moves HP.
public class DutyPlayerDotTests
{
    private const uint SaltedEarth = 3639;
    private const ushort SaltedEarthStatus = 749;
    private const uint Slipstream = 25837;
    private const ushort SlipstreamStatus = 2706;
    private const uint Wildfire = 2878;
    private const float Step = 0.5f;
    private const uint SaltedTick = 170;
    private const uint SlipstreamTick = 100;
    private const uint CircleOfScorn = 23;
    private const ushort CircleOfScornStatus = 248;
    private const uint CircleOfScornTick = 100;
    private const uint Dia = 16532;
    private const ushort DiaStatus = 1871;
    private const uint DiaTick = 280;
    private const uint Biolysis = 16540;
    private const ushort BiolysisStatus = 1895;
    private const uint BiolysisTick = 280;
    private const uint ChaoticSpring = 25772;
    private const uint Weaponskill = 1_000;

    private static DutyHarness Start(JobId job)
    {
        var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.MeleeDpsA, debugBot: false, job: (byte)job)
        {
            SelectedAi = null,
        };
        duty.Start();
        duty.KillAllBots();
        duty.Player.SetPosition(duty.Combat.Boss!.Position + 2f * Vector3.UnitZ);
        duty.Frame();
        return duty;
    }

    private static void Run(DutyHarness duty, float seconds)
    {
        for (var i = 0; i < seconds / Step; i++) duty.Combat.Tick(Step);
    }

    // The world ticks statuses before the ledger each frame: the holder's one, then the combat.
    private static void RunAsTheWorldDoes(DutyHarness duty, float seconds, SimCharacter holder, ushort statusId)
    {
        for (var i = 0; i < seconds / Step; i++)
        {
            holder.FindStatus(statusId, duty.Player.GameObjectId)?.Tick(Step);
            duty.Combat.Tick(Step);
        }
    }

    private static IEnumerable<string> Ticks(DutyHarness duty, SimCharacter target)
        => duty.Fake.Timeline.Rows.Where(row => row["kind"] == "ac" && row["id"] == "0x605" && row["actor"] == DutyHarness.Id(target))
            .Select(row => row["p"]);

    // The 0x605 p4 of the 7.58 replays: 5 for a ground DoT, 0xFFFFFFFF for a direct one.
    private const uint Ground = 5;
    private const uint Direct = 0xFFFFFFFF;

    // p1 names the status on a ground DoT and Wildfire's burst (861) only; a direct DoT's is 0.
    private static string Tick(DutyHarness duty, ushort statusId, uint amount, uint p4 = Direct)
        => SimTimeline.Params(p4 == Ground || statusId == 861 ? statusId : 0u, amount, duty.Player.GameObjectId.ObjectId, p4);

    // What each 0x605 on the target dealt, in order.
    private static uint[] Dealt(DutyHarness duty, SimCharacter target)
        => Ticks(duty, target).Select(p => Convert.ToUInt32(p.Split(',')[1], 16)).ToArray();

    // The target's ticks in Tick's shape, each with what it rolled.
    private static IEnumerable<string> Shaped(DutyHarness duty, SimCharacter target, ushort statusId, uint p4 = Direct)
        => Dealt(duty, target).Select(amount => Tick(duty, statusId, amount, p4));

    // What the target's ticks took in all, each one of baseTick's rolls at the player's baseline (CombatStats.RollTick).
    private static uint Took(DutyHarness duty, SimCharacter target, uint baseTick, int count)
    {
        var dealt = Dealt(duty, target);
        Assert.That(dealt, NUnit.Framework.Has.Length.EqualTo(count).And.All.Matches<uint>(amount => CombatStatsTests.TicksTo(amount, baseTick, CombatStats.Baseline)),
            "each tick one of its rolls");
        return (uint)dealt.Sum(amount => (long)amount);
    }

    // A direct hit's loss, one of the base's rolls at the player's baseline.
    private static uint Hit(uint lost, uint baseAmount = Weaponskill)
    {
        Assert.That(CombatStatsTests.HitsTo(lost, baseAmount, CombatStats.Baseline), Is.True, $"{lost} is one of {baseAmount}'s rolls");
        return lost;
    }

    // The player's own copy: a DoT's status carries who applied it.
    private static bool Has(DutyHarness duty, SimCharacter holder, ushort statusId)
        => holder.FindStatus(statusId, duty.Player.GameObjectId) != null;

    private static SimEnemy SpawnCrystal(DutyHarness duty, Vector3 position, bool invulnerable = false, uint hp = 1_000)
    {
        var crystal = duty.Game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.CrystalOfLight, BNpcNameId.CrystalOfLight,
            Targetable: true, Placement: new Placement(position, 0f)))!;
        duty.Combat.AddTarget(crystal, hp, invulnerable);
        return crystal;
    }

    [Test]
    public void SaltedEarthTicksEveryThreeSecondsToItsEndAndShowsEachTick()
    {
        using var duty = Start(JobId.DarkKnight);
        var combat = duty.Combat;
        var boss = combat.Boss!;
        var before = combat.BossHp;
        duty.Press(SaltedEarth, duty.Player);
        Assert.That(Has(duty, duty.Player, SaltedEarthStatus), Is.True, "the caster's own status is the DoT");

        Run(duty, 2.5f);
        Assert.That(combat.BossHp, Is.EqualTo(before));
        Run(duty, 0.5f);
        Assert.That(combat.BossHp, Is.EqualTo(before - Took(duty, boss, SaltedTick, 1)));
        Run(duty, 3f);
        Assert.That(combat.BossHp, Is.EqualTo(before - Took(duty, boss, SaltedTick, 2)));

        Run(duty, 9f);
        Assert.Multiple(() =>
        {
            Assert.That(combat.BossHp, Is.EqualTo(before - Took(duty, boss, SaltedTick, 5)), "15s of it, the last pulse on the expiry");
            Assert.That(Ticks(duty, boss), Is.EqualTo(Shaped(duty, boss, SaltedEarthStatus, Ground)));
        });
        Run(duty, 6f);
        Assert.That(combat.BossHp, Is.EqualTo(before - Took(duty, boss, SaltedTick, 5)), "nothing past the end");
    }

    [Test]
    public void OnlyEnemiesInTheCircleTakeATick()
    {
        using var duty = Start(JobId.DarkKnight);
        var combat = duty.Combat;
        var boss = combat.Boss!;
        var near = SpawnCrystal(duty, duty.Player.Position + new Vector3(3f, 0f, 0f));
        var far = SpawnCrystal(duty, duty.Player.Position + new Vector3(12f, 0f, 0f));
        var before = combat.BossHp;
        duty.Press(SaltedEarth, duty.Player);
        Run(duty, 3f);
        duty.Player.SetPosition(boss.Position + 20f * Vector3.UnitZ);
        Run(duty, 3f);

        Assert.Multiple(() =>
        {
            Assert.That(combat.TargetHp(near), Is.EqualTo(1_000u - Took(duty, near, SaltedTick, 2)), "it stays where it was placed");
            Assert.That(combat.TargetHp(far), Is.EqualTo(1_000u));
            Assert.That(Ticks(duty, far), Is.Empty);
            Assert.That(combat.BossHp, Is.EqualTo(before - Took(duty, boss, SaltedTick, 2)));
        });
    }

    [Test]
    public void SlipstreamLandsAtTheEnemyItWasAimedAtAndStaysThere()
    {
        using var duty = Start(JobId.Summoner);
        var combat = duty.Combat;
        var boss = combat.Boss!;
        duty.Player.SetPosition(boss.Position + 12f * Vector3.UnitZ);
        duty.Frame();
        duty.Press(Slipstream, boss);
        Assert.That(Has(duty, duty.Player, SlipstreamStatus), Is.True);

        var placed = combat.BossHp;
        boss.SetPosition(boss.Position + 30f * Vector3.UnitX);
        Run(duty, 3f);
        Assert.That(combat.BossHp, Is.EqualTo(placed), "the puddle stayed behind");

        boss.SetPosition(boss.Position - 30f * Vector3.UnitX);
        Run(duty, 3f);
        Assert.Multiple(() =>
        {
            Assert.That(combat.BossHp, Is.EqualTo(placed - Took(duty, boss, SlipstreamTick, 1)));
            Assert.That(Ticks(duty, boss), Is.EqualTo(Shaped(duty, boss, SlipstreamStatus, Ground)));
        });
    }

    [Test]
    public void ASlipstreamOutOfReachPlacesNothing()
    {
        using var duty = Start(JobId.Summoner);
        var combat = duty.Combat;
        duty.Player.SetPosition(combat.Boss!.Position + 40f * Vector3.UnitZ);
        duty.Frame();
        var before = combat.BossHp;
        duty.Press(Slipstream, combat.Boss!);
        Run(duty, 6f);

        Assert.Multiple(() =>
        {
            Assert.That(Has(duty, duty.Player, SlipstreamStatus), Is.False);
            Assert.That(combat.BossHp, Is.EqualTo(before));
        });
    }

    [Test]
    public void ARecastReplacesTheDotOnTheClockItAlreadyRuns()
    {
        using var duty = Start(JobId.DarkKnight);
        var combat = duty.Combat;
        var before = combat.BossHp;
        duty.Press(SaltedEarth, duty.Player);
        Run(duty, 1f);
        duty.Press(SaltedEarth, duty.Player);
        Run(duty, 2f);

        var boss = combat.Boss!;
        Assert.That(combat.BossHp, Is.EqualTo(before - Took(duty, boss, SaltedTick, 1)), "one DoT, still on its first pulse");
        Run(duty, 3f);
        Assert.That(combat.BossHp, Is.EqualTo(before - Took(duty, boss, SaltedTick, 2)), "never doubled");
        Run(duty, 3.5f + 12f);
        Assert.That(combat.BossHp, Is.EqualTo(before - Took(duty, boss, SaltedTick, 5)), "the recast's 15s ran to 16s: pulses 3 to 15, none at 18");
    }

    [Test]
    public void TheDotEndsWithTheCastersStatus()
    {
        using var duty = Start(JobId.DarkKnight);
        var combat = duty.Combat;
        var before = combat.BossHp;
        duty.Press(SaltedEarth, duty.Player);
        Run(duty, 3f);
        duty.Player.RemoveStatus(SaltedEarthStatus, duty.Player.GameObjectId);
        Run(duty, 9f);

        Assert.That(combat.BossHp, Is.EqualTo(before - Took(duty, combat.Boss!, SaltedTick, 1)));
    }

    [Test]
    public void AnInvulnerableTargetTakesNoTickAndAKillingTickShowsOnlyWhatWasDealt()
    {
        using var duty = Start(JobId.DarkKnight);
        var combat = duty.Combat;
        var sealedVeil = SpawnCrystal(duty, duty.Player.Position + new Vector3(2f, 0f, 0f), invulnerable: true);
        var weak = SpawnCrystal(duty, duty.Player.Position + new Vector3(0f, 0f, 2f), hp: 60);
        duty.Press(SaltedEarth, duty.Player);
        Run(duty, 3f);
        duty.Frame();

        Assert.Multiple(() =>
        {
            Assert.That(combat.TargetHp(sealedVeil), Is.EqualTo(1_000u));
            Assert.That(Ticks(duty, sealedVeil), Is.Empty);
            Assert.That(weak.Dead, Is.True);
            Assert.That(Ticks(duty, weak), Is.EqualTo(new[] { Tick(duty, SaltedEarthStatus, 60, Ground) }));
        });
        combat.MakeVulnerable(sealedVeil);
        Run(duty, 3f);
        Assert.That(combat.TargetHp(sealedVeil), Is.EqualTo(1_000u - Took(duty, sealedVeil, SaltedTick, 1)), "once it can be hit it takes the next pulse");
    }

    [Test]
    public void TheNextBossStartsWithNoDotAndTheCastersStatusIsGone()
    {
        using var duty = Start(JobId.DarkKnight);
        var combat = duty.Combat;
        duty.Press(SaltedEarth, duty.Player);
        Run(duty, 3f);
        combat.ContinueWith(combat.Tuning);
        var crystal = SpawnCrystal(duty, duty.Player.Position + new Vector3(2f, 0f, 0f));
        Run(duty, 6f);

        Assert.Multiple(() =>
        {
            Assert.That(Has(duty, duty.Player, SaltedEarthStatus), Is.False);
            Assert.That(combat.TargetHp(crystal), Is.EqualTo(1_000u));
        });
    }

    [Test]
    public void AStatusThatRanOutBeforeTheLedgerTickedStillGetsTheLastPulse()
    {
        using var duty = Start(JobId.DarkKnight);
        var combat = duty.Combat;
        var before = combat.BossHp;
        duty.Press(SaltedEarth, duty.Player);
        RunAsTheWorldDoes(duty, 15f, duty.Player, SaltedEarthStatus);

        Assert.Multiple(() =>
        {
            Assert.That(Has(duty, duty.Player, SaltedEarthStatus), Is.False, "the world already ended it");
            Assert.That(combat.BossHp, Is.EqualTo(before - Took(duty, combat.Boss!, SaltedTick, 5)));
        });
    }

    [Test]
    public void ALongFrameAcrossTheEndTicksNothingPastIt()
    {
        using var duty = Start(JobId.DarkKnight);
        var combat = duty.Combat;
        var before = combat.BossHp;
        duty.Press(SaltedEarth, duty.Player);
        combat.Tick(20f);

        Assert.Multiple(() =>
        {
            Assert.That(combat.BossHp, Is.EqualTo(before - Took(duty, combat.Boss!, SaltedTick, 5)), "pulses 3 to 15, not the one at 18");
        });
        combat.Tick(20f);
        Assert.That(combat.BossHp, Is.EqualTo(before - Took(duty, combat.Boss!, SaltedTick, 5)));
    }

    [Test]
    public void TwoDotsPlacedAtDifferentTimesShareTheClockAndEndOnTheirOwn()
    {
        using var duty = Start(JobId.Paladin);
        var combat = duty.Combat;
        duty.Player.SetPosition(new Vector3(-12f, 0f, 0f));
        var first = SpawnCrystal(duty, new(-9f, 0f, 0f), hp: 100_000);
        var second = SpawnCrystal(duty, new(9f, 0f, 0f), hp: 100_000);
        duty.Frame();

        duty.Press(CircleOfScorn, duty.Player);
        var firstHp = combat.TargetHp(first)!.Value;
        Run(duty, 4f);
        duty.Player.SetPosition(new Vector3(12f, 0f, 0f));
        duty.Frame();
        duty.Press(CircleOfScorn, duty.Player);
        var secondHp = combat.TargetHp(second)!.Value;
        Assert.That(combat.TargetHp(first), Is.EqualTo(firstHp - Took(duty, first, CircleOfScornTick, 1)), "the first one's pulse at 3s");

        combat.Tick(16f);
        Assert.Multiple(() =>
        {
            Assert.That(combat.TargetHp(first), Is.EqualTo(firstHp - Took(duty, first, CircleOfScornTick, 5)), "placed at 0: pulses 3 to 15");
            Assert.That(combat.TargetHp(second), Is.EqualTo(secondHp - Took(duty, second, CircleOfScornTick, 5)), "placed at 4: pulses 6 to 18");
        });
    }

    [Test]
    public void ADirectDotKeepsItsOwnHitAndTicksOnItsTargetFromTheStatus()
    {
        using var duty = Start(JobId.WhiteMage);
        var combat = duty.Combat;
        var boss = combat.Boss!;
        var before = combat.BossHp;
        duty.Press(Dia, boss);
        var hit = Hit(before - combat.BossHp);
        Assert.That(Has(duty, boss, DiaStatus), Is.True);

        RunAsTheWorldDoes(duty, 30f, boss, DiaStatus);
        Assert.Multiple(() =>
        {
            Assert.That(combat.BossHp, Is.EqualTo(before - hit - Took(duty, boss, DiaTick, 10)), "30s of it");
            Assert.That(Ticks(duty, boss), Is.EqualTo(Shaped(duty, boss, DiaStatus)));
        });
    }

    [Test]
    public void APureDotHasNoHitOfItsOwnAndARecastReplacesItOnTheSameClock()
    {
        using var duty = Start(JobId.Scholar);
        var combat = duty.Combat;
        var boss = combat.Boss!;
        var before = combat.BossHp;
        duty.Press(Biolysis, boss);
        Assert.That(combat.BossHp, Is.EqualTo(before), "no damage on the cast");
        Run(duty, 1f);
        duty.Press(Biolysis, boss);
        Run(duty, 2f);
        Assert.That(combat.BossHp, Is.EqualTo(before - Took(duty, boss, BiolysisTick, 1)));
        Run(duty, 3f);
        Assert.That(combat.BossHp, Is.EqualTo(before - Took(duty, boss, BiolysisTick, 2)), "never doubled");
        Run(duty, 28f);
        Assert.That(combat.BossHp, Is.EqualTo(before - Took(duty, boss, BiolysisTick, 10)), "the recast's 30s ran to 31s: pulses 3 to 30");
    }

    [Test]
    public void AnImmuneTargetTakesNoDotAndIsNotMarked()
    {
        using var duty = Start(JobId.Scholar);
        var combat = duty.Combat;
        var sealedVeil = SpawnCrystal(duty, duty.Player.Position + new Vector3(2f, 0f, 0f), invulnerable: true);
        duty.Press(Biolysis, sealedVeil);
        Run(duty, 6f);

        Assert.Multiple(() =>
        {
            Assert.That(Has(duty, sealedVeil, BiolysisStatus), Is.False);
            Assert.That(combat.TargetHp(sealedVeil), Is.EqualTo(1_000u));
            Assert.That(Ticks(duty, sealedVeil), Is.Empty);
        });
    }

    [Test]
    public void ADotOnAnEnemyThatFallsStopsWithIt()
    {
        using var duty = Start(JobId.Scholar);
        var combat = duty.Combat;
        var crystal = SpawnCrystal(duty, duty.Player.Position + new Vector3(2f, 0f, 0f), hp: 100_000);
        duty.Press(Biolysis, crystal);
        Run(duty, 3f);
        var ticked = Ticks(duty, crystal).Count();
        combat.DealDamage(crystal, 1_000_000);
        duty.Frame();
        Run(duty, 9f);

        Assert.Multiple(() =>
        {
            Assert.That(ticked, Is.EqualTo(1));
            Assert.That(crystal.Dead, Is.True);
            Assert.That(Ticks(duty, crystal).Count(), Is.EqualTo(1), "nothing on the dead");
        });
    }

    [Test]
    public void ADotOnTheTargetEndsWithTheNextBossAndTheStatusGoes()
    {
        using var duty = Start(JobId.WhiteMage);
        var combat = duty.Combat;
        var boss = combat.Boss!;
        duty.Press(Dia, boss);
        combat.ContinueWith(combat.Tuning);

        Assert.That(Has(duty, boss, DiaStatus), Is.False);
    }

    [Test]
    public void ALostStatusEndsADotOnATarget()
    {
        using var duty = Start(JobId.WhiteMage);
        var combat = duty.Combat;
        var boss = combat.Boss!;
        duty.Press(Dia, boss);
        Run(duty, 3f);
        var before = combat.BossHp;
        boss.RemoveStatus(DiaStatus, duty.Player.GameObjectId);
        Run(duty, 9f);

        Assert.That(combat.BossHp, Is.EqualTo(before));
    }

    [Test]
    public void ACircleDotMarksOnlyWhatIsInsideItAndKeepsTheDirectHit()
    {
        using var duty = Start(JobId.Paladin);
        var combat = duty.Combat;
        var inside = SpawnCrystal(duty, duty.Player.Position + new Vector3(3f, 0f, 0f), hp: 100_000);
        var outside = SpawnCrystal(duty, duty.Player.Position + new Vector3(12f, 0f, 0f), hp: 100_000);
        var invulnerable = SpawnCrystal(duty, duty.Player.Position + new Vector3(0f, 0f, 3f), invulnerable: true);
        duty.Frame();
        duty.Press(CircleOfScorn, duty.Player);

        Assert.Multiple(() =>
        {
            Assert.That(Has(duty, inside, CircleOfScornStatus), Is.True);
            Assert.That(Has(duty, outside, CircleOfScornStatus), Is.False);
            Assert.That(Has(duty, invulnerable, CircleOfScornStatus), Is.False);
            Assert.That(Hit(100_000u - combat.TargetHp(inside)!.Value, DutyActions.PlayerHit(Natives.Data.Action(CircleOfScorn)!)), Is.GreaterThan(0u), "its own hit");
            Assert.That(combat.TargetHp(outside), Is.EqualTo(100_000u));
        });
    }

    [TestCase(false, 0)]
    [TestCase(true, 8)]
    public void AComboDotNeedsItsComboAndKeepsItsOwnHit(bool inCombo, int ticks)
    {
        DutyCombat.IsComboContinuation = _ => inCombo;
        try
        {
            using var duty = Start(JobId.Dragoon);
            var combat = duty.Combat;
            var boss = combat.Boss!;
            var before = combat.BossHp;
            duty.Press(ChaoticSpring, boss);
            var hit = Hit(before - combat.BossHp);
            RunAsTheWorldDoes(duty, 30f, boss, 2719);

            Assert.That(combat.BossHp, Is.EqualTo(before - hit - Took(duty, boss, 150u, ticks)), "24s of it, with or without the combo");
        }
        finally
        {
            DutyCombat.IsComboContinuation = PlayerCombo.IsActiveContinuation;
        }
    }

    [Test]
    public void BlizzardInCyansSelfStatusIsNoDot()
    {
        Assert.That(DutyActions.FindDot(JobId.Pictomancer, 34653), Is.Null);
    }

    [TestCase(JobId.Bard, 7406u, (ushort)1200)]
    [TestCase(JobId.Bard, 7407u, (ushort)1201)]
    [TestCase(JobId.Gunbreaker, 16153u, (ushort)1837)]
    [TestCase(JobId.Gunbreaker, 16159u, (ushort)1838)]
    [TestCase(JobId.Ninja, 2270u, (ushort)501)]
    public void ACatalogedDotNamesRowsTheSheetsHave(JobId job, uint actionId, ushort statusId)
    {
        using var duty = Start(job);
        var dot = DutyActions.FindDot(job, actionId);
        Assert.Multiple(() =>
        {
            Assert.That(dot?.StatusId, Is.EqualTo(statusId));
            Assert.That(Natives.Data.Action(actionId), Is.Not.Null);
            Assert.That(Natives.Data.Status(statusId), Is.Not.Null);
        });
    }

    [Test]
    public void BothOfABardsBitesRunAtOnceOnTheirOwnClockAndKeepTheirOwnHit()
    {
        using var duty = Start(JobId.Bard);
        var combat = duty.Combat;
        var boss = combat.Boss!;
        var before = combat.BossHp;
        duty.Press(7406, boss);
        var caustic = Hit(before - combat.BossHp);
        duty.Press(7407, boss);
        var storm = Hit(before - caustic - combat.BossHp);
        Assert.Multiple(() =>
        {
            Assert.That(Has(duty, boss, 1200), Is.True);
            Assert.That(Has(duty, boss, 1201), Is.True);
        });

        Run(duty, 3f);
        // One tick of each, in the order placed.
        var ticks = Dealt(duty, boss);
        Assert.Multiple(() =>
        {
            Assert.That(ticks.Select((amount, i) => CombatStatsTests.TicksTo(amount, i == 0 ? 70u : 80u, CombatStats.Baseline)), Is.EqualTo(new[] { true, true }));
            Assert.That(combat.BossHp, Is.EqualTo(before - caustic - storm - ticks.Sum(amount => (long)amount)));
            Assert.That(Ticks(duty, boss), Is.EqualTo(new[] { Tick(duty, 1200, ticks[0]), Tick(duty, 1201, ticks[1]) }));
        });
    }

    // A second source stands in for a remote player: any character the ledger is handed. A direct DoT
    // outlives its caster, so a downed bot does, and no bot is left to hit the boss itself.
    private static (DutyHarness Duty, SimCharacter Other, PlayerDot Dia) WithTwoSourcesOnTheBoss()
    {
        var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.MeleeDpsA, debugBot: false, job: (byte)JobId.WhiteMage)
        {
            SelectedAi = null,
        };
        duty.Start();
        var other = duty.Member(PartyRole.MeleeDpsB);
        duty.KillAllBots();
        duty.Player.SetPosition(duty.Combat.Boss!.Position + 2f * Vector3.UnitZ);
        duty.Frame();
        return (duty, other, DutyActions.FindDot(JobId.WhiteMage, Dia)!);
    }

    [Test]
    public void TwoSourcesDotsOfOneIdOnOneHolderStayApartAndEachTicksWithItsOwnSource()
    {
        var (duty, other, dia) = WithTwoSourcesOnTheBoss();
        using var _ = duty;
        var combat = duty.Combat;
        var boss = combat.Boss!;
        var before = combat.BossHp;
        combat.Place(duty.Player, dia, boss, default);
        combat.Place(other, dia, boss, default);

        Run(duty, 3f);

        Assert.Multiple(() =>
        {
            Assert.That(boss.FindStatus(DiaStatus, duty.Player.GameObjectId), Is.Not.Null);
            Assert.That(boss.FindStatus(DiaStatus, other.GameObjectId), Is.Not.Null);
            var ticks = Dealt(duty, boss);
            Assert.That(combat.BossHp, Is.EqualTo(before - Took(duty, boss, DiaTick, 2)));
            Assert.That(Ticks(duty, boss), Is.EqualTo(new[]
            {
                SimTimeline.Params(0u, ticks[0], duty.Player.GameObjectId.ObjectId, Direct),
                SimTimeline.Params(0u, ticks[1], other.GameObjectId.ObjectId, Direct),
            }));
        });
    }

    [Test]
    public void LosingOneSourcesStatusEndsOnlyItsDotAndARecastRefreshesItsOwnInPlace()
    {
        var (duty, other, dia) = WithTwoSourcesOnTheBoss();
        using var _ = duty;
        var combat = duty.Combat;
        var boss = combat.Boss!;
        combat.Place(duty.Player, dia, boss, default);
        combat.Place(other, dia, boss, default);
        var mine = boss.FindStatus(DiaStatus, duty.Player.GameObjectId);

        Run(duty, 1f);
        combat.Place(duty.Player, dia, boss, default);
        Assert.That(boss.FindStatus(DiaStatus, duty.Player.GameObjectId), Is.SameAs(mine), "refreshed where it was");

        boss.RemoveStatus(DiaStatus, other.GameObjectId);
        var before = combat.BossHp;
        Run(duty, 2f);

        Assert.Multiple(() =>
        {
            Assert.That(combat.BossHp, Is.EqualTo(before - Took(duty, boss, DiaTick, 1)), "only the one source's remained");
            Assert.That(boss.FindStatus(DiaStatus, duty.Player.GameObjectId), Is.Not.Null);
            Assert.That(Ticks(duty, boss), Is.EqualTo(Shaped(duty, boss, DiaStatus)), "only the one source's tick");
        });
    }

    [Test]
    public void TheNextBossClearsOnlyTheLedgersOwnStatusesByTheirHandles()
    {
        var (duty, other, dia) = WithTwoSourcesOnTheBoss();
        using var _ = duty;
        var combat = duty.Combat;
        var boss = combat.Boss!;
        combat.Place(duty.Player, dia, boss, default);
        combat.Place(other, dia, boss, default);
        // A same-id status nobody here applied: not the ledger's to remove.
        boss.AddStatus(DiaStatus, 30f);

        combat.ContinueWith(combat.Tuning);

        Assert.Multiple(() =>
        {
            Assert.That(boss.FindStatus(DiaStatus, duty.Player.GameObjectId), Is.Null);
            Assert.That(boss.FindStatus(DiaStatus, other.GameObjectId), Is.Null);
            Assert.That(boss.FindStatus(DiaStatus), Is.Not.Null);
        });
    }

    [Test]
    public void TheEndOfTheRunClearsItsDotsFromThePlayerWhoOutlivesIt()
    {
        using var duty = Start(JobId.DarkKnight);
        duty.Press(SaltedEarth, duty.Player);
        Assert.That(Has(duty, duty.Player, SaltedEarthStatus), Is.True);

        duty.Combat.Dispose();

        Assert.That(Has(duty, duty.Player, SaltedEarthStatus), Is.False);
    }

    [Test]
    public void NothingIsPlacedOnAHolderTheHitBeforeItKilled()
    {
        using var duty = Start(JobId.WhiteMage);
        var combat = duty.Combat;
        var crystal = SpawnCrystal(duty, duty.Player.Position + new Vector3(2f, 0f, 0f), hp: 100);
        combat.DealDamage(crystal, 1_000);
        duty.Frame();

        combat.Place(duty.Player, DutyActions.FindDot(JobId.WhiteMage, Dia)!, crystal, default);
        Run(duty, 6f);

        Assert.Multiple(() =>
        {
            Assert.That(crystal.Dead, Is.True);
            Assert.That(Has(duty, crystal, DiaStatus), Is.False);
            Assert.That(Ticks(duty, crystal), Is.Empty);
        });
    }

    // A local press carries its source sequence, so the defeat it caused only shows after its effect.
    [TestCase(false)]
    [TestCase(true)]
    public void ALocalDiaThatEmptiesItsTargetsHpPlacesNoDotBeforeTheDefeatShows(bool onBoss)
    {
        using var duty = Start(JobId.WhiteMage);
        var combat = duty.Combat;
        SimEnemy target;
        if (onBoss)
        {
            target = combat.Boss!;
            combat.DealBossDamage(combat.BossHp - 100);
        }
        else target = SpawnCrystal(duty, duty.Player.Position + new Vector3(2f, 0f, 0f), hp: 100);
        duty.Frame();

        duty.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, Dia, (ulong)target.GameObjectId) { SourceSequence = 41 });

        Assert.Multiple(() =>
        {
            Assert.That(onBoss ? combat.BossHp : combat.TargetHp(target), Is.Zero);
            Assert.That(target.Dead, Is.False, "its defeat waits for the action's effect");
            Assert.That(Has(duty, target, DiaStatus), Is.False);
        });
    }

    private const uint IronJaws = 3560;
    private const uint CausticBite = 7406;
    private const uint Stormbite = 7407;
    private const ushort CausticBiteStatus = 1200;
    private const ushort StormbiteStatus = 1201;

    [Test]
    public void IronJawsWithNoBiteOnItsTargetAddsNoneAndKeepsItsOwnHit()
    {
        using var duty = Start(JobId.Bard);
        var combat = duty.Combat;
        var boss = combat.Boss!;
        var before = combat.BossHp;
        duty.Press(IronJaws, boss);
        Run(duty, 6f);

        Assert.Multiple(() =>
        {
            Assert.That(Has(duty, boss, CausticBiteStatus), Is.False);
            Assert.That(Has(duty, boss, StormbiteStatus), Is.False);
            Assert.That(Hit(before - combat.BossHp), Is.GreaterThan(0u));
            Assert.That(Ticks(duty, boss), Is.Empty);
        });
    }

    [Test]
    public void IronJawsRefreshesOnlyItsCastersOwnBitesWhereTheyAre()
    {
        using var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.MeleeDpsA, debugBot: false, job: (byte)JobId.Bard)
        {
            SelectedAi = null,
        };
        duty.Start();
        var other = duty.Member(PartyRole.MeleeDpsB);
        duty.KillAllBots();
        var combat = duty.Combat;
        var boss = combat.Boss!;
        duty.Player.SetPosition(boss.Position + 2f * Vector3.UnitZ);
        duty.Frame();
        duty.Press(CausticBite, boss);
        duty.Press(Stormbite, boss);
        combat.Place(other, DutyActions.FindDot(JobId.Bard, CausticBite)!, boss, default);
        var caustic = boss.FindStatus(CausticBiteStatus, duty.Player.GameObjectId)!;
        var storm = boss.FindStatus(StormbiteStatus, duty.Player.GameObjectId)!;
        var theirs = boss.FindStatus(CausticBiteStatus, other.GameObjectId)!;
        foreach (var status in new[] { caustic, storm, theirs }) status.Tick(10f);

        duty.Press(IronJaws, boss);

        Assert.Multiple(() =>
        {
            Assert.That(boss.FindStatus(CausticBiteStatus, duty.Player.GameObjectId), Is.SameAs(caustic));
            Assert.That(boss.FindStatus(StormbiteStatus, duty.Player.GameObjectId), Is.SameAs(storm));
            Assert.That(caustic.RemainingTime, Is.EqualTo(45f));
            Assert.That(storm.RemainingTime, Is.EqualTo(45f));
            Assert.That(theirs.RemainingTime, Is.EqualTo(35f), "another source's bite is not the caster's to renew");
        });
    }

    // What the client was last sent of the player's own status on the holder.
    private static float Shown(DutyHarness duty, SimCharacter holder, ushort statusId)
        => duty.Fake.BattleCharas.Find(holder.EntityId)!.Statuses[(statusId, duty.Player.GameObjectId.ObjectId)].RemainingTime;

    [Test]
    public void ARecastsRefreshSendsTheStatusListSoTheClientsTimerRestarts()
    {
        using var duty = Start(JobId.Scholar);
        var boss = duty.Combat.Boss!;
        duty.Press(Biolysis, boss);
        duty.Frame();
        var status = boss.FindStatus(BiolysisStatus, duty.Player.GameObjectId);
        RunAsTheWorldDoes(duty, 10f, boss, BiolysisStatus);
        duty.Frame();
        Assert.That(Shown(duty, boss, BiolysisStatus), Is.LessThan(21f), "the pulses sent the list as it ran down");

        duty.Press(Biolysis, boss);
        duty.Frame();

        Assert.Multiple(() =>
        {
            Assert.That(boss.FindStatus(BiolysisStatus, duty.Player.GameObjectId), Is.SameAs(status));
            Assert.That(Shown(duty, boss, BiolysisStatus), Is.GreaterThan(29f));
        });
    }

    [Test]
    public void BanefulImpactionMarksEnemiesAroundItsTargetWithoutAnInitialHit()
    {
        using var duty = Start(JobId.Scholar);
        const uint actionId = 37012;
        const ushort statusId = 3883;
        var combat = duty.Combat;
        var boss = combat.Boss!;
        duty.Player.SetPosition(boss.Position - 15f * Vector3.UnitZ);
        var nearby = SpawnCrystal(duty, boss.Position + 3f * Vector3.UnitZ);
        var besideCaster = SpawnCrystal(duty, duty.Player.Position + Vector3.UnitX);
        duty.Frame();
        var before = combat.BossHp;
        duty.Press(actionId, boss);

        Assert.Multiple(() =>
        {
            Assert.That(combat.BossHp, Is.EqualTo(before));
            Assert.That(Has(duty, boss, statusId), Is.True);
            Assert.That(Has(duty, nearby, statusId), Is.True);
            Assert.That(Has(duty, besideCaster, statusId), Is.False);
        });

        Run(duty, 3f);
        Assert.Multiple(() =>
        {
            Assert.That(combat.BossHp, Is.EqualTo(before - Took(duty, boss, 470u, 1)));
            Assert.That(combat.TargetHp(nearby), Is.EqualTo(1_000u - Took(duty, nearby, 470u, 1)));
            Assert.That(Ticks(duty, nearby), Is.EqualTo(Shaped(duty, nearby, statusId)));
            Assert.That(Ticks(duty, besideCaster), Is.Empty);
        });
    }

    [Test]
    public void EukrasianDyskrasiaReplacesOnlyTheCastersDosis()
    {
        using var duty = Start(JobId.Sage);
        var boss = duty.Combat.Boss!;
        var other = duty.Member(PartyRole.MeleeDpsB);
        var dosis = DutyActions.FindDot(JobId.Sage, 24314)!;
        duty.Combat.Place(other, dosis, boss, default);
        duty.Press(DutyActions.Eukrasia, duty.Player);
        duty.Press(24314, boss);
        Run(duty, 1f);
        duty.Press(DutyActions.Eukrasia, duty.Player);
        duty.Press(37032, duty.Player);

        Assert.That(Has(duty, boss, 3897), Is.True);
        Assert.That(Has(duty, boss, 2616), Is.False);
        Assert.That(boss.FindStatus(2616, other.GameObjectId), Is.Not.Null);
        Run(duty, 1f);
        duty.Press(DutyActions.Eukrasia, duty.Player);
        duty.Press(24314, boss);
        Assert.That(Has(duty, boss, 3897), Is.False);
        Assert.That(Has(duty, boss, 2616), Is.True);
    }

    [Test]
    public void AnEukrasianDotNeedsEukrasiaAndSpendsItOnlyWhenPlaced()
    {
        using var duty = Start(JobId.Sage);
        var boss = duty.Combat.Boss!;
        duty.Press(24314, boss);
        Assert.That(Has(duty, boss, 2616), Is.False, "no Eukrasia, no DoT");

        duty.Press(DutyActions.Eukrasia, duty.Player);
        duty.Press(24314, duty.Player);
        Assert.That(duty.Player.HasStatus(DutyActions.EukrasiaStatus), Is.True, "a press aimed at no enemy spends nothing");

        duty.Press(24314, boss);
        Assert.Multiple(() =>
        {
            Assert.That(Has(duty, boss, 2616), Is.True);
            Assert.That(duty.Player.HasStatus(DutyActions.EukrasiaStatus), Is.False);
        });
    }

    [Test]
    public void BioblasterAppliesItsDotOnlyInTheAimedCone()
    {
        using var duty = Start(JobId.Machinist);
        var combat = duty.Combat;
        var boss = combat.Boss!;
        duty.Player.SetRotation(0f);
        var inCone = SpawnCrystal(duty, boss.Position - 3f * Vector3.UnitZ, hp: 10_000);
        var behind = SpawnCrystal(duty, duty.Player.Position + 4f * Vector3.UnitZ, hp: 10_000);
        duty.Frame();
        duty.Press(16499, boss);
        var hp = combat.BossHp;
        Assert.That(Has(duty, boss, 1866), Is.True);
        Assert.That(Has(duty, inCone, 1866), Is.True);
        Assert.That(Has(duty, behind, 1866), Is.False);

        Run(duty, 3f);
        Assert.That(combat.BossHp, Is.EqualTo(hp - Took(duty, boss, 170u, 1)));
        Assert.That(Ticks(duty, inCone), Is.EqualTo(Shaped(duty, inCone, 1866)));
        Assert.That(Took(duty, inCone, 170u, 1), Is.GreaterThan(0u));
        Assert.That(Ticks(duty, behind), Is.Empty);
    }

    [TestCase(2270u)]
    [TestCase(18880u)]
    public void EitherDotonActionPlacesTheSameGroundDamage(uint actionId)
    {
        using var duty = Start(JobId.Ninja);
        var boss = duty.Combat.Boss!;
        duty.Press(actionId, duty.Player);
        Assert.That(Has(duty, duty.Player, 501), Is.True);
        Run(duty, 3f);
        Assert.That(Ticks(duty, boss), Is.EqualTo(Shaped(duty, boss, 501, Ground)));
        Assert.That(Took(duty, boss, 270u, 1), Is.GreaterThan(0u));
    }

    [Test]
    public void WildfireBurstsOnceAfterTenSecondsAndCapsAtSixLandedWeaponskills()
    {
        using var duty = Start(JobId.Machinist);
        var combat = duty.Combat;
        var boss = combat.Boss!;
        duty.Press(Wildfire, boss);
        Assert.That(Has(duty, boss, 861), Is.True);

        for (var i = 0; i < 8; i++)
        {
            duty.Press(7410, boss); // Heated Split Shot
            Run(duty, 1f);
        }

        var beforeBurst = combat.BossHp;
        Run(duty, 2.5f);
        Assert.That(combat.BossHp, Is.EqualTo(beforeBurst));
        Assert.That(Ticks(duty, boss), Is.Empty);
        Run(duty, 0.5f);
        duty.Press(16766, boss); // Detonator after expiry
        Run(duty, 2f);

        Assert.That(combat.BossHp, Is.EqualTo(beforeBurst - 4_800u));
        Assert.That(Ticks(duty, boss), Is.EqualTo(new[] { Tick(duty, 861, 4_800u) }));
        Assert.That(Has(duty, boss, 861), Is.False);
    }

    [Test]
    public void DetonatorCountsOnlyLandedWeaponskillsOnTheMarkedEnemy()
    {
        using var duty = Start(JobId.Machinist);
        var combat = duty.Combat;
        var boss = combat.Boss!;
        var other = SpawnCrystal(duty, duty.Player.Position + 3f * Vector3.UnitX, hp: 10_000);
        duty.Frame();
        duty.Press(Wildfire, boss);
        duty.Press(7410, other);
        duty.Press(AutoAttackHandler.AttackActionId, boss);
        duty.Press(7410, boss);
        var beforeBurst = combat.BossHp;
        duty.Press(16766, other);
        Assert.That(combat.BossHp, Is.EqualTo(beforeBurst - 800u));
        Assert.That(Hit(10_000u - combat.TargetHp(other)!.Value), Is.GreaterThan(0u), "the one weaponskill on it, not its burst");
        Run(duty, 12f);
        Assert.That(Ticks(duty, boss), Is.EqualTo(new[] { Tick(duty, 861, 800u) }));
        Assert.That(Ticks(duty, other), Is.Empty);
    }

    [Test]
    public void TransitionClearsWildfireWithoutTransferringItsDamage()
    {
        using var duty = Start(JobId.Machinist);
        var combat = duty.Combat;
        var boss = combat.Boss!;
        duty.Press(Wildfire, boss);
        duty.Press(7410, boss);
        combat.ContinueWith(combat.Tuning);
        combat.BindBoss(boss);
        Run(duty, 12f);
        Assert.That(Has(duty, boss, 861), Is.False);
        Assert.That(combat.BossHp, Is.EqualTo(combat.Tuning.BossMaxHp));
        Assert.That(Ticks(duty, boss), Is.Empty);
    }

    // A Living Shadow's hits belong to the stage it was summoned in: the stage's change drops the four still to come, and the
    // press again within its recast brings none back.
    [Test]
    public void TransitionClearsLivingShadowWithoutTransferringItsHits()
    {
        using var duty = Start(JobId.DarkKnight);
        var combat = duty.Combat;
        var boss = combat.Boss!;
        string[] Shadow() => duty.Fake.Timeline.Rows.Where(row => row["kind"] == "ability" && row["id"] is "17904" or "25881" or "17908" or "17909" or "36933")
            .Select(row => row["id"]).ToArray();
        var before = combat.BossHp;
        duty.Press(16472, duty.Player);
        Run(duty, 7f);
        Assert.That(Shadow(), Is.EqualTo(new[] { "17904" }));
        Assert.That(Hit(before - combat.BossHp, Weaponskill / 2), Is.GreaterThan(0u), "its first hit alone");
        combat.ContinueWith(combat.Tuning);
        combat.BindBoss(boss);
        duty.Press(16472, duty.Player);
        Run(duty, 20f);
        Assert.That(combat.BossHp, Is.EqualTo(combat.Tuning.BossMaxHp));
        Assert.That(Shadow(), Is.EqualTo(new[] { "17904" }));
    }

    // An owner's fall ends its Living Shadow though it stands again before the ledger next ticks. A fatal hit godmode
    // refuses is no fall, and the shadow goes on.
    [TestCase(false)]
    [TestCase(true)]
    public void AnOwnersFallEndsItsLivingShadowThoughItStandsAgainBeforeTheNextTick(bool godMode)
    {
        using var duty = Start(JobId.DarkKnight);
        string[] Shadow() => duty.Fake.Timeline.Rows.Where(row => row["kind"] == "ability" && row["id"] is "17904" or "25881" or "17908" or "17909" or "36933")
            .Select(row => row["id"]).ToArray();
        duty.Press(16472, duty.Player);
        Run(duty, 7f);
        duty.Game.GodMode = godMode;
        Assert.That(duty.Game.Kill(duty.Player, "test"), Is.EqualTo(!godMode));
        duty.Player.MarkAlive();
        Run(duty, 12f);
        Assert.That(Shadow(), Is.EqualTo(godMode ? new[] { "17904", "25881", "17908", "17909", "36933" } : new[] { "17904" }));
    }

    // Bunshin's five stacks are the ledger's: each landed Spinning Edge spends one and queues one clone hit, a sixth finds none,
    // and Bunshin again within its recast adds none. Phantom Kamaitachi's one hit spends its Ready and no stack; out of reach, it
    // queues none and keeps both.
    [Test]
    public void BunshinCopiesAtMostFiveWeaponskillsAndPhantomKamaitachiSpendsNoStack()
    {
        using var duty = Start(JobId.Ninja);
        var boss = duty.Combat.Boss!;
        int Copies(string id) => duty.Fake.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == id && row["damage_type"] != "");
        duty.Press(16493, duty.Player);
        Assert.That(duty.Player.FindStatus(1954)?.Stacks, Is.EqualTo((ushort?)5));
        var near = duty.Player.Position;
        duty.Player.SetPosition(boss.Position + 30f * Vector3.UnitZ);
        duty.Press(25774, boss);
        Run(duty, 1f);
        Assert.That((Copies("25775"), duty.Player.FindStatus(1954)?.Stacks, duty.Player.HasStatus(2723)), Is.EqualTo((0, (ushort?)5, true)));
        duty.Player.SetPosition(near);
        duty.Press(25774, boss);
        Run(duty, 1f);
        Assert.That((Copies("25775"), duty.Player.FindStatus(1954)?.Stacks, duty.Player.HasStatus(2723)), Is.EqualTo((1, (ushort?)5, false)));
        for (var i = 0; i < 6; i++)
        {
            if (i == 3) duty.Press(16493, duty.Player);
            duty.Press(2240, boss);
            Run(duty, 1f);
        }
        Assert.That((Copies("17413"), duty.Player.HasStatus(1954)), Is.EqualTo((5, false)));
    }

    // A Summoner's commands deal nothing of their own; its pets' hits are the ledger's. Enkindle with no demi out goes nowhere,
    // nor does an elemental summon before a demi readies its Arcanum, nor the demi's swings before the owner's first damaging
    // hit; it then follows the owner's latest one, the crystal's and then the boss's. Each demi readies each element once, in
    // any order, spent only on a hit queued. Inferno, Earthen Fury and Akh Morn hit the circle about their aim, the boss last,
    // and nothing past 5y. The stage's end takes the swing still to come; a fall and rise in one update outlives the demi.
    // Only a summon the ledger took changes the gauge (JobActionHandler.AwaitsTheLedger), and none once the duty's ledger ended.
    [Test]
    public void ASummonersPetsHitForItsCommandsAndTheDemiFollowsItsLatestHit()
    {
        using var duty = Start(JobId.Summoner);
        var boss = duty.Combat.Boss!;
        SimEnemy Spawn(float x)
        {
            var enemy = duty.Game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.CrystalOfLight, BNpcNameId.CrystalOfLight,
                Targetable: true, Placement: new Placement(boss.Position + x * Vector3.UnitX, 0f)))!;
            duty.Combat.AddTarget(enemy, 100_000);
            return enemy;
        }
        var (beside, past) = (Spawn(3f), Spawn(8f));
        duty.Frame();
        string Name(object id) => id.Equals(boss.Proxy!.GameObjectId) ? "boss" : id.Equals(beside.Proxy!.GameObjectId) ? "beside" : "other";
        string[] Struck(uint actionId) => duty.Fake.BattleCharas.ActionEffects.Where(e => e.Effect.ActionId == actionId)
            .Select(e => string.Join(" ", (e.Effect.Targets ?? []).Select(t => Name(t.Id)))).ToArray();
        bool Waits(uint actionId, SimCharacter target)
        {
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)target.GameObjectId);
            duty.Fake.UserActions.Act(press);
            return JobActionHandler.AwaitsTheLedger(press);
        }
        var hp = (duty.Combat.BossHp, duty.Combat.TargetHp(beside));
        duty.Press(7429, boss);
        duty.Press(25838, boss);
        Assert.That((duty.Combat.BossHp, duty.Combat.TargetHp(beside)), Is.EqualTo(hp), "neither command deals anything of its own");
        Run(duty, 2.5f);
        Assert.That((Struck(7449), Struck(25852)), Is.EqualTo((Array.Empty<string>(), Array.Empty<string>())), "no demi to enkindle, nor Arcanum");

        var settled = duty.Combat.BossHp;
        Assert.That(Waits(7427, boss), Is.False, "the summon taken changes the gauge");
        Assert.That(duty.Combat.BossHp, Is.EqualTo(settled), "the summon deals nothing of its own");
        Assert.That(new[] { Waits(25838, boss), Waits(25838, boss), Waits(25839, duty.Player) }, Is.EqualTo(new[] { false, true, true }),
            "only the Ifrit taken changes the gauge");
        Run(duty, 4f);
        Assert.That(Struck(7428), Is.Empty, "no swing before the owner's first damaging hit");
        Assert.That((Struck(25852), Struck(25853)), Is.EqualTo((new[] { "beside boss" }, Array.Empty<string>())), "Ifrit's Arcanum once; Titan's kept");
        Assert.That(duty.Combat.TargetHp(past), Is.EqualTo((uint?)100_000));
        duty.Press(25839, boss);
        duty.Press(3579, beside);
        Run(duty, 3f);
        Assert.That((Struck(7428), Struck(25853)), Is.EqualTo((new[] { "beside" }, new[] { "beside boss" })));
        duty.Press(3579, boss);
        Run(duty, 3.2f);
        Assert.That(Struck(7428), Is.EqualTo(new[] { "beside", "boss" }));
        duty.Press(7429, boss);
        Run(duty, 2f);
        Assert.That(Struck(7449), Is.EqualTo(new[] { "beside boss" }));
        duty.Combat.ContinueWith(duty.Combat.Tuning);
        duty.Combat.BindBoss(boss);
        Run(duty, 4f);
        Assert.That(Struck(7428), Is.EqualTo(new[] { "beside", "boss" }), "the stage's end took the fourth swing");

        Run(duty, 60f);
        duty.Press(7427, boss);
        Assert.That(duty.Game.Kill(duty.Player, "test"), Is.True);
        duty.Player.MarkAlive();
        duty.Press(7429, boss);
        duty.Press(25838, boss);
        Run(duty, 2.5f);
        Assert.That((Struck(7449).Length, Struck(25852).Length), Is.EqualTo((1, 2)), "the fall outlived the demi, not the Arcanum it readied");

        var ledger = duty.Combat;
        ledger.Dispose();
        duty.Game.World.Combat = null;
        Assert.That(Waits(25839, boss), Is.True, "with the duty's ledger ended, no summon changes the gauge");
        duty.Game.World.Combat = ledger;
    }
}
