using System.Globalization;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.UserActions;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.P1Fatebreaker;
using AnoMech.Scenarios.Fru.P1ToP5;
using AnoMech.Scenarios.Fru.P2Usurper;
using AnoMech.Scenarios.Fru.P3Oracle;
using AnoMech.Scenarios.Fru.P4DarklitDragonsong;
using AnoMech.Scenarios.Fru.P4UsurperAndOracle;
using AnoMech.Scenarios.Fru.P5Pandora;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

public class FruP1ToP5ScenarioTests
{
    private static int Count(SimTimeline timeline, string kind, uint id)
        => timeline.Rows.Count(row => row["kind"] == kind && row["id"] == id.ToString());

    // Each stage's entry and hand-over, in the order the duty reaches them.
    private static readonly string[] StageLines =
    [
        "[Fru] P1: the Fatebreaker fell", "[Fru] P2: the Usurper stage starts", "[Fru] P2: the Ice Veil fell",
        "[Fru] P3: Memory's End reads the Oracle", "[Fru] P3: the Oracle left after Memory's End", "[Fru] P4: both bosses brought down",
        "[Fru] P5: the Pandora stage starts",
    ];

    private static IReadOnlyList<string> PluginLogLines => ((TraceLog)(object)Plugin.Log).Lines;

    [TestCase(0)]
    [TestCase(1)]
    public void TheJpStratClearsAllFiveStagesOnOneLedger(int strat)
    {
        SimTimeline? timeline = null;
        var ledgers = new List<DutyCombat>();
        var bosses = new List<uint>();
        var run = ScenarioRun.Execute(typeof(FruP1ToP5Scenario), strat, 11, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.CasterDps,
            Probe = p =>
            {
                timeline ??= ((FakeBattleCharas)Natives.BattleCharas).Timeline;
                if (p.World.Combat is not { } combat) return;
                if (!ledgers.Contains(combat)) ledgers.Add(combat);
                if (combat.Boss is { } boss && bosses.LastOrDefault() != boss.BNpcBaseId) bosses.Add(boss.BNpcBaseId);
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.Multiple(() =>
        {
            Assert.That(ledgers, Has.Count.EqualTo(1));
            Assert.That(bosses, Is.EqualTo(new[] { BNpcBaseId.Fatebreaker, BNpcBaseId.UsurperP2, BNpcBaseId.OracleP3, BNpcBaseId.UsurperP4, BNpcBaseId.Pandora }));
            foreach (var once in new[] { BNpcBaseId.Fatebreaker, BNpcBaseId.UsurperP2, BNpcBaseId.IceVeil, BNpcBaseId.OracleP3, BNpcBaseId.UsurperP4, BNpcBaseId.OracleP4, BNpcBaseId.Pandora })
                Assert.That(Count(timeline!, "spawn", once), Is.EqualTo(1), once.ToString());
            Assert.That(Count(timeline!, "ability", ActionId.MemorysEndHit), Is.EqualTo(1));
        });

        // The run's own log view: one start with what it rolled and ran on, each stage once in order, and
        // one clear, with Paradise Lost's hit never out.
        var scenario = new FruP1ToP5Scenario();
        var log = DiagnosticLog.Snapshot().ToList();
        var stages = StageLines.Select(stage => log.FindIndex(line => line.Contains(stage))).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(log.Where(line => line.Contains("] start: ")).ToList(), Has.Count.EqualTo(1).And.All.Contains(
                $"{scenario.Name} seed=11 mode=Local build={AnoMech.Multiplayer.PluginBuildInfo.Version}/{AnoMech.Multiplayer.PluginBuildInfo.Checksum}"
                + $" strat={scenario.AiStrats[strat].Name}").And.All.Contains("settings={"));
            Assert.That(StageLines.Select(stage => log.Count(line => line.Contains(stage))), Is.All.EqualTo(1));
            Assert.That(stages, Is.Ordered.And.All.GreaterThan(log.FindIndex(line => line.Contains("] start: "))));
            Assert.That(log[stages[3]], Does.Contain("below 20%, she leaves."));
            Assert.That(log.Where(line => line.Contains("] result at ")).ToList(),
                Has.Count.EqualTo(1).And.All.Contains(": cleared"));
            Assert.That(log.FindIndex(line => line.Contains("] result at ")), Is.GreaterThan(stages[^1]));
            Assert.That(log.Where(line => line.Contains("Paradise Lost's hit") || line.Contains($"[action {ActionId.ParadiseLostHit}]")), Is.Empty);
        });
    }

    [TestCase(0)]
    [TestCase(1)]
    public void BothApocalypseOptionsUseTheSameDefaultDarklitBaitAndOpening(int apocalypse)
    {
        using var duty = new DutyHarness(typeof(FruP1ToP5Scenario), PartyRole.OffTank) { SelectedAi = apocalypse };
        duty.Start(seed: 11);
        duty.RunUntil(() => duty.Combat.Boss?.BNpcBaseId == BNpcBaseId.UsurperP4, 700f, "P4");
        var opening = duty.Fake.Timeline.Rows.Last(row => row["kind"] == "map_effect_snapshot");
        Assert.That(opening["detail"]["states=".Length..].Split(',')[MapEffect.FragmentOfFate], Is.EqualTo("4"));
        var openingAt = duty.Now() + FruP4UsurperAndOracleScenario.DarklitAt;
        duty.RunTo(openingAt + 3f);

        var shiva = duty.Enemies(BNpcBaseId.UsurperP4).Single();
        var fragment = duty.Enemies(BNpcBaseId.FragmentOfFate).Single();
        Assert.That(shiva.Position.Z, Is.GreaterThan(0f));
        Assert.That(fragment.Position.Z, Is.LessThan(0f));

        duty.RunUntil(() => duty.AbilityCount(ActionId.SomberDanceNear) > 0, 47f, "both Somber Dance hits");
        foreach (var action in new[] { ActionId.SomberDanceFar, ActionId.SomberDanceNear })
            Assert.That(duty.AbilityRows(action).Single()["target"], Is.EqualTo(DutyHarness.Id(duty.Member(PartyRole.MainTank))));
    }

    // The same Apocalypse option each time: only the Darklit settings move the bait and the opening.
    [TestCase(PartyRole.OffTank, PartyRole.OffTank, true)]
    [TestCase(PartyRole.OffTank, PartyRole.MainTank, false)]
    [TestCase(PartyRole.CasterDps, PartyRole.OffTank, false)]
    public void TheDarklitSettingsPickTheSomberDanceTankAndShivasOpening(PartyRole seat, PartyRole somberTank, bool north)
    {
        using var duty = new DutyHarness(typeof(FruP1ToP5Scenario), seat) { SelectedAi = 0 };
        var settings = (FruP4DarklitDragonsongJpStateOverrides)duty.Scenario.SettingsOverrides!;
        (settings.SomberDanceTank, settings.UsurperNorth) = (somberTank, north);
        duty.Start(seed: 11);
        duty.RunUntil(() => duty.Combat.Boss?.BNpcBaseId == BNpcBaseId.UsurperP4, 700f, "P4");
        var shiva = duty.Enemies(BNpcBaseId.UsurperP4).Single();
        duty.RunTo(duty.Now() + FruP4UsurperAndOracleScenario.DarklitAt + 3f);
        Assert.Multiple(() =>
        {
            Assert.That(duty.Enemies(BNpcBaseId.UsurperP4).Single(), Is.SameAs(shiva));
            Assert.That(shiva.Position.Z, north ? Is.LessThan(0f) : Is.GreaterThan(0f));
        });

        duty.RunUntil(() => duty.AbilityCount(ActionId.SomberDanceNear) > 0, 47f, "both Somber Dance hits");
        var timeline = duty.Fake.Timeline;
        Assert.Multiple(() =>
        {
            foreach (var action in new[] { ActionId.SomberDanceFar, ActionId.SomberDanceNear })
                Assert.That(duty.AbilityRows(action).Single()["target"], Is.EqualTo(DutyHarness.Id(duty.Member(somberTank))), action.ToString());
            foreach (var once in new[] { BNpcBaseId.UsurperP4, BNpcBaseId.OracleP4, BNpcBaseId.FragmentOfFate })
                Assert.That(Count(timeline, "spawn", once), Is.EqualTo(1), once.ToString());
        });
    }

    [Test]
    public void DarklitLeavesTheHumanTankInControlOfTheBait()
    {
        using var duty = new DutyHarness(typeof(FruP1ToP5Scenario), PartyRole.OffTank) { SelectedAi = 0 };
        var settings = (FruP4DarklitDragonsongJpStateOverrides)duty.Scenario.SettingsOverrides!;
        settings.SomberDanceTank = PartyRole.OffTank;
        duty.Start(seed: 11);
        duty.RunUntil(() => duty.Combat.Boss?.BNpcBaseId == BNpcBaseId.UsurperP4, 700f, "P4");
        duty.Game.GodMode = true;
        DebugBotControl.Enabled = false;
        duty.Player.StopMoving();
        duty.RunTo(duty.Now() + FruP4UsurperAndOracleScenario.DarklitAt + 42.9f);
        var oracle = duty.Enemies(BNpcBaseId.OracleP4).Single();
        duty.Player.SetPosition(oracle.Position);
        duty.Frame();
        var standing = duty.Player.Position;

        duty.RunUntil(() => duty.AbilityCount(ActionId.SomberDanceFar) > 0, 4f, "the far Somber Dance hit");
        Assert.That(duty.Player.Position, Is.EqualTo(standing), "the AI cannot move a human bait to the far position");
        Assert.That(duty.AbilityRows(ActionId.SomberDanceFar).Single()["target"], Is.Not.EqualTo(DutyHarness.Id(duty.Player)));
    }

    [Test]
    public void TheDarklitSettingsReachThePeerAndTheLobbySummary()
    {
        var relay = new TestRelay(5, _ => TestRelay.Perfect);
        var hostDuty = new FruP1ToP5Scenario(supportsMultiplayer: true);
        var peerDuty = new FruP1ToP5Scenario(supportsMultiplayer: true);
        var hostSettings = (FruP4DarklitDragonsongJpStateOverrides)hostDuty.SettingsOverrides;
        var peerSettings = (FruP4DarklitDragonsongJpStateOverrides)peerDuty.SettingsOverrides;
        var host = new TestClient("Host", PartyRole.MainTank, 5, relay, true, 0, (0, 0), new ScenarioCatalog([hostDuty]));
        var peer = new TestClient("Peer", PartyRole.OffTank, 6, relay, false, 37, (2, 6), new ScenarioCatalog([peerDuty]));
        var frame = 0;
        void Until(Func<bool> ready, string failure)
        {
            var deadline = frame + 10 * 60;
            while (!ready() && frame < deadline)
            {
                relay.AdvanceTo(++frame / 60d);
                host.Frame(1f / 60f);
                peer.Frame(1f / 60f);
            }
            Assert.That(ready(), Is.True, failure);
        }

        host.Do(() =>
        {
            host.Multiplayer.HostSession(TestRelay.Address);
            host.Multiplayer.ClaimRole(host.Seat);
        });
        peer.Do(() => peer.Multiplayer.JoinSession(TestRelay.Address, host.Multiplayer.SessionCode!));
        Until(() => peer.Multiplayer.Session.Names.ContainsKey(peer.PeerId), "the peer joined");
        peer.Do(() => peer.Multiplayer.ClaimRole(peer.Seat));
        Until(() => host.Multiplayer.Session.ClaimedBy.ContainsKey(peer.Seat), "the off-tank claimed their seat");
        host.Do(() => host.Multiplayer.PublishSelectedScenario(new AnoMech.ScenarioSelection(hostDuty, 0, 0, 5, null)));
        Until(() => peer.Multiplayer.Session.ScenarioSettings.Contains("Somber dance tank: OT (player)"), "the default resolves to the human off-tank");
        Assert.That(peer.Multiplayer.Session.ScenarioSettings, Does.Contain("Shiva opening: South"));

        (hostSettings.SomberDanceTank, hostSettings.UsurperNorth) = (PartyRole.OffTank, null);
        host.Do(() =>
        {
            host.Multiplayer.PublishSelectedScenario(new AnoMech.ScenarioSelection(hostDuty, 0, 0, 5, null));
            host.Multiplayer.PublishScenarioSettings(hostDuty);
        });
        Until(() => peerSettings.SomberDanceTank == PartyRole.OffTank, "the host's Darklit settings arrived");
        Assert.Multiple(() =>
        {
            Assert.That(peerSettings.UsurperNorth, Is.Null, "random opening");
            Assert.That(peer.Multiplayer.Session.ScenarioSettings, Does.Contain("Somber dance tank: OT (player)"));
            Assert.That(peer.Multiplayer.Session.ScenarioSettings, Does.Contain("Shiva opening: Random"));
        });

        peer.Do(peer.Multiplayer.LeaveSession);
        Assert.Multiple(() =>
        {
            Assert.That(peerSettings.SomberDanceTank, Is.Null, "leaving restores the visitor's own");
            Assert.That(peerSettings.UsurperNorth, Is.False);
        });
    }

    [Test]
    public void EveryHandoffKeepsThePlayersResourcesAndSkipsTheFreshPullReset()
    {
        using var duty = new DutyHarness(typeof(FruP1ToP5Scenario), PartyRole.MainTank, debugBot: false) { SelectedAi = null };
        duty.Game.GodMode = true;
        duty.Start(seed: 11);
        var ledger = duty.Combat;
        var player = duty.Player;
        var gauge = duty.Game.World.Party.LimitBreak;
        var recast = DutyActions.Rampart;
        const ushort rampartStatus = 1191;
        const uint carriedHp = 63_000;
        const uint carriedMp = 1_000;
        const float carriedCooldown = 90f;

        void CheckHandoff(uint nextBoss, Action clear, float allowedSeconds)
        {
            ledger.SetHp(player, carriedHp);
            ledger.SetMp(player, carriedMp);
            ledger.StartRecast(player, recast, carriedCooldown);
            player.AddStatus(rampartStatus, 95f, overrideStacks: true);
            gauge.Set(1.4f);
            var enteredWith = gauge.Units;

            clear();
            duty.RunUntil(() => duty.Combat.Boss?.BNpcBaseId == nextBoss, allowedSeconds, $"the boss {nextBoss}");

            Assert.Multiple(() =>
            {
                Assert.That(duty.Combat, Is.SameAs(ledger));
                Assert.That(duty.Player, Is.SameAs(player));
                Assert.That(ledger.Hp(player), Is.EqualTo(carriedHp));
                Assert.That(ledger.Mp(player), Is.InRange(carriedMp, carriedMp + ledger.Tuning.MpPerTick * (uint)Math.Ceiling(allowedSeconds / ledger.Tuning.MpTickSeconds)));
                Assert.That(ledger.Recasting(player, recast), Is.True);
                Assert.That(gauge.Units, Is.InRange(enteredWith, enteredWith + 220u * (uint)Math.Ceiling(allowedSeconds / 3f)));
                Assert.That(player.HasStatus(rampartStatus), Is.True);
                Assert.That(duty.Fake.UserActions.ScenarioStarts, Is.EqualTo(1));
            });
        }

        CheckHandoff(BNpcBaseId.UsurperP2, () => ledger.DealBossDamage(ledger.BossHp), 1f);
        var p2At = duty.Now();
        duty.RunTo(p2At + 189f);
        ledger.DealBossDamage(ledger.BossHp - 1);
        duty.RunTo(p2At + FruP2UsurperState.CrystalsOpenAt + 0.25f);
        foreach (var light in duty.Enemies(BNpcBaseId.CrystalOfLight).ToList())
            ledger.DealDamage(light, uint.MaxValue);
        var veil = duty.Enemies(BNpcBaseId.IceVeil).Single();
        duty.RunUntil(() => !veil.HasStatus(StatusId.Invincibility), 1f, "the Ice Veil opened");
        CheckHandoff(BNpcBaseId.OracleP3, () => ledger.DealDamage(veil, uint.MaxValue), FruP3OracleScenario.OracleArrivesAt + 1f);

        ledger.DealBossDamage(ledger.BossHp - 1);
        duty.RunUntil(() => duty.AbilityCount(ActionId.MemorysEndHit) == 1, 200f, "Memory's End success");
        duty.RunFor(1.5f);
        CheckHandoff(BNpcBaseId.UsurperP4, () => { }, 4f);
        var p4At = duty.Now();

        // Both at 1 HP a second before the enrage is due, where the stage ends. With no strat to keep
        // its baits off the Fragment of Fate, which must stand for the hand-over, it is set out of reach.
        duty.RunUntil(() => duty.Enemies(BNpcBaseId.FragmentOfFate).Any(), FruP4UsurperAndOracleScenario.FragmentSpawnAt + 1f, "the Fragment");
        duty.Enemies(BNpcBaseId.FragmentOfFate).Single().SetPosition(new System.Numerics.Vector3(0, 0, -500));
        duty.RunTo(p4At + FruP4UsurperAndOracleScenario.EnrageAt - 1f);
        CheckHandoff(BNpcBaseId.Pandora, () =>
        {
            ledger.DealDamage(duty.Enemies(BNpcBaseId.OracleP4).Single(), uint.MaxValue);
            ledger.DealBossDamage(ledger.BossHp);
        }, FruP1ToP5Scenario.CutsceneSeconds + 2f);
    }

    // Seeds whose 7:1 Akh Morn once killed the tank who took it alone: the first round's MT (Darklit) and the
    // second round's ST (Crystallize Time), each with the seed's own player seat.
    [TestCase(0, 22)]
    [TestCase(1, 22)]
    [TestCase(1, 1296434785)]
    [TestCase(1, 1402828997)]
    [TestCase(1, 1906426555)]
    public void TheSeedsWhoseLoneAkhMornTankOnceDiedClearTheWholeDuty(int strat, int seed)
    {
        var finished = false;
        var run = ScenarioRun.Execute(typeof(FruP1ToP5Scenario), strat, seed, new ScenarioRunOptions
        {
            Probe = probe => finished = probe.Game.Status == AnoMech.Core.Game.SessionStatus.Succeeded,
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(finished, Is.True, "Pandora must be defeated");
    }

    // Both P4 bosses at 1 HP just before the enrage is due, and on to where they fall and hand over:
    // the cutscene, which the test then plays through from that fall.
    private static (DutyHarness Duty, DutyCombat Ledger, float FellAt) StartInTheCutscene(PartyRole seat = PartyRole.CasterDps, Action<DutyHarness, DutyCombat>? beforeHandover = null)
    {
        var duty = new DutyHarness(typeof(FruP1ToP5Scenario), seat);
        duty.Start(seed: 11);
        var ledger = duty.Combat;
        duty.RunUntil(() => ledger.Boss?.BNpcBaseId == BNpcBaseId.UsurperP4, 700f, "P4");
        duty.Game.GodMode = true;
        duty.RunTo(duty.Now() + FruP4UsurperAndOracleScenario.EnrageAt - 0.5f);
        beforeHandover?.Invoke(duty, ledger);
        ledger.DealBossDamage(FruP4UsurperAndOracleScenario.Tuning.BossMaxHp);
        ledger.DealDamage(duty.Enemies(BNpcBaseId.OracleP4).Single(), FruP4UsurperAndOracleScenario.Tuning.BossMaxHp);
        duty.RunUntil(() => ledger.Boss is null, 1f, "the hand-over as the enrage is due");
        return (duty, ledger, duty.Now());
    }

    [Test]
    public void AHostDeathDoesNotPreventTheSurvivingPartyFromContinuingToP2()
    {
        using var duty = new DutyHarness(typeof(FruP1ToP5Scenario), PartyRole.MeleeDpsA, debugBot: false)
        {
            SelectedAi = null,
        };
        duty.Start(SessionMode.Host, seed: 11);
        var ledger = duty.Combat;
        var firstBoss = ledger.Boss!;
        duty.Player.Die(SimCharacterDeathExtensions.Environment, "the host fell");
        Assert.That(ledger.DealDamage(firstBoss, ledger.BossHp), Is.Positive);

        duty.RunUntil(() => ledger.Boss?.BNpcBaseId == BNpcBaseId.UsurperP2, 3f, "P2 with the host still dead");
        Assert.Multiple(() =>
        {
            Assert.That(duty.Combat, Is.SameAs(ledger));
            Assert.That(duty.Player.Dead, Is.True);
            Assert.That(duty.RestartRequests, Is.Zero);
        });
    }

    // 7.58's 40232: each target index's Full EffectResult after the effect.
    internal static readonly float[] DownForTheCountConfirms = [0.536f, 0.582f, 0.628f, 0.671f, 0.714f, 0.755f, 0.803f, 0.850f];

    private static IEnumerable<float> PandoraSpawns(DutyHarness duty)
        => duty.Fake.Timeline.Rows.Where(row => row["kind"] == "spawn" && row["id"] == BNpcBaseId.Pandora.ToString())
            .Select(row => float.Parse(row["t"], CultureInfo.InvariantCulture));

    // The P4 to P5 cutscene as the 2026-09 to 11 replays play it: both P4 bosses hide, are set west
    // and east and show again, Pandora comes in unselectable, the Usurper's 40231, then a helper's 40232
    // locking the party with Down for the Count until just before the same Pandora turns selectable,
    // while the stage, its weather and its music change on their own marks, and both bosses leave just
    // after. It keeps the party's ledger and resources and clears the field of the stage's leftovers. The clock, MP regeneration and recasts go on, and no bot heals,
    // mitigates or spends the limit break.
    [Test]
    public void ThePandoraStageTakesOverTheLedgerAfterTheCutsceneAsBothP4BossesFall()
    {
        var (duty, ledger, fellAt) = StartInTheCutscene(PartyRole.OffTank, (harness, combat) =>
        {
            var healer = harness.Member(PartyRole.RegenHealer);
            var tank = harness.Member(PartyRole.MainTank);
            var cure = DutyActions.Find(JobId.WhiteMage, DutyActions.CureII)!;
            combat.CancelAllCasts();
            combat.Tick(combat.Cooldown(healer, cure), runBots: false);
            combat.SetMp(healer, combat.Tuning.MaxMp);
            combat.SetHp(tank, 1_000);
            combat.StartRecast(harness.Player, DutyActions.Rampart, 30f);
            Assert.That(combat.BotUse(healer, cure, tank), Is.EqualTo(DutyActionRefusal.None));
            Assert.That(combat.IsCasting(healer), Is.True);
        });
        using var running = duty;
        Plugin.Config.SuppressBgm = false;
        var player = duty.Player;
        var hurt = duty.Member(PartyRole.MainTank);
        var usurper = duty.Enemies(BNpcBaseId.UsurperP4).Single();
        var oracle = duty.Enemies(BNpcBaseId.OracleP4).Single();
        var bossIds = new[] { usurper, oracle }.ToDictionary(boss => boss, DutyHarness.Id);
        var rampart = DutyActions.All.First(action => action.ActionId == DutyActions.Rampart
                                                       && action.Job == (JobId)PartyPresets.Standard[(int)PartyRole.OffTank].ClassJob);
        ledger.SetMp(player, 1_000);
        ledger.SetHp(hurt, 1_000);
        duty.Game.World.Party.LimitBreak.Set(1f);
        var recast = ledger.Cooldown(player, rampart);
        var hp = ledger.Hp(player);
        var darklit = duty.AbilityCount(ActionId.DarklitDragonsongOracle);
        uint[] botKit = [DutyActions.CureII, DutyActions.Medica, DutyActions.Adloquium, DutyActions.Succor, DutyActions.Rampart];
        var botCasts = botKit.Sum(duty.AbilityCount);
        // The mana server tick carries its phase into the cutscene. Observe at least one full interval.
        var observation = ledger.Tuning.MpTickSeconds + DutyHarness.FrameSeconds;
        duty.RunFor(observation);

        Assert.Multiple(() =>
        {
            Assert.That(recast, Is.GreaterThan(3f), "a Rampart recast runs into the cutscene");
            Assert.That(duty.Combat, Is.SameAs(ledger));
            Assert.That(ledger.Closed, Is.False);
            Assert.That(ledger.Boss, Is.Null, "nobody to fight in the cutscene");
            Assert.That(ledger.IsCasting(duty.Member(PartyRole.RegenHealer)), Is.False, "the cutscene interrupted the pending heal");
            Assert.That(ledger.Tuning.BossMaxHp, Is.EqualTo(FruP5PandoraScenario.Tuning.BossMaxHp));
            Assert.That(ledger.Hp(player), Is.EqualTo(hp), "no free heal");
            Assert.That(ledger.Cooldown(player, rampart), Is.EqualTo(recast - observation - DutyHarness.FrameSeconds).Within(0.3f), "recasts run on");
            Assert.That(ledger.Mp(player), Is.GreaterThan(1_000u).And.LessThan(ledger.Tuning.MaxMp), "regenerating, not refreshed");
            Assert.That(duty.Now(), Is.EqualTo(fellAt + observation + DutyHarness.FrameSeconds).Within(0.1f), "the run clock goes on through the handover");
            Assert.That(new[] { usurper.Targetable, oracle.Targetable }, Is.EqualTo(new[] { false, false }), "both stay for their part");
            Assert.That(duty.Game.World.Children.OfType<SimTether>(), Is.Empty);
            Assert.That(duty.Game.World.Children.OfType<SimEventObject>(), Is.Empty);
            Assert.That(PandoraSpawns(duty), Is.Empty);
            Assert.That(duty.Starts, Is.EqualTo(1));
        });

        // 40232's helper 15y south of the centre draws each straight in to the touch of hitboxes: the
        // player by its client from the entry alone, a bot by the sim.
        duty.RunTo(fellAt + FruP1ToP5Scenario.CutsceneSeconds - FruP1ToP5Scenario.PartyDownBefore - 0.1f);
        var from = FruP1ToP5Scenario.PartyDownFrom;
        var members = duty.Game.World.Party.AllMembers().ToList();
        var standing = members.ToDictionary(member => member, member => member.Position);
        duty.RunFor(3f);
        var helper = duty.Game.World.Children.OfType<SimEnemy>()
            .Single(enemy => enemy.BNpcBaseId == FruZone.Instance.DutyInitData.HelperPool.BNpcBaseId && Vector3.Distance(enemy.Position, from) < 0.01f);
        var cast = duty.AbilityRows(FruP1ToP5Scenario.PartyDownId).Single();
        var castAt = float.Parse(cast["t"], CultureInfo.InvariantCulture);
        var drawnFrom = duty.Fake.Timeline.Rows
            .Where(row => row["kind"] == "move" && row["detail"].Contains(nameof(ActorMoveFlags.Knockback)))
            .Select(row => float.Parse(row["t"], CultureInfo.InvariantCulture))
            .First(t => t >= castAt);
        static float Apart(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));
        Assert.Multiple(() =>
        {
            Assert.That(new Vector2(float.Parse(cast["x"], CultureInfo.InvariantCulture), float.Parse(cast["z"], CultureInfo.InvariantCulture)),
                Is.EqualTo(new Vector2(FruZone.Instance.Origin.X + from.X, FruZone.Instance.Origin.Z + from.Z)));
            Assert.That(Apart(standing[player], from), Is.GreaterThan(player.HitboxRadius + helper.HitboxRadius + 1f), "the player starts out of reach");
            Assert.That(drawnFrom - castAt, Is.EqualTo(0.44f).Within(0.05f), "a bot's draw-in starts 0.44s after the effect");
            foreach (var member in members)
            {
                var reach = member.HitboxRadius + helper.HitboxRadius;
                var start = standing[member];
                var along = new Vector2(start.X - from.X, start.Z - from.Z);
                var expected = Apart(start, from) > reach ? from + new Vector3(along.X, 0f, along.Y) / along.Length() * reach : start;
                Assert.That(Apart(member.Position, expected), Is.LessThan(0.05f), $"{(member as ISimPartyMember)?.Role}");
            }
        });
        // Down for the Count shows in each status list with the effect, at its own param from the helper; each
        // target's Full EffectResult then writes the same slot, once, by its index in the effect.
        var gains = duty.Fake.BattleCharas.FullStatuses.Where(full => full.Status.StatusId == FruP1ToP5Scenario.DownForTheCount).ToList();
        var shown = duty.Fake.Timeline.Rows.Where(row => row["kind"] == "status_gain" && row["id"] == FruP1ToP5Scenario.DownForTheCount.ToString())
            .ToDictionary(row => uint.Parse(row["actor"], NumberStyles.HexNumber));
        var helperId = helper.GameObjectId.ObjectId;
        Assert.Multiple(() =>
        {
            Assert.That(gains.Select(full => (int)full.TargetIndex), Is.EquivalentTo(Enumerable.Range(0, 8)));
            Assert.That(gains.Select(full => full.Sequence).Distinct().Count(), Is.EqualTo(1));
            Assert.That(gains.Select(full => full.Character), Is.EquivalentTo(members.Select(member => member.GameObjectId.ObjectId)));
            foreach (var full in gains)
            {
                var member = members.Single(m => m.GameObjectId.ObjectId == full.Character);
                var role = (member as ISimPartyMember)?.Role;
                Assert.That(full.Status, Is.EqualTo(new StatusSlot(FruP1ToP5Scenario.DownForTheCount, FruP1ToP5Scenario.DownForTheCountParam, 0f, helperId)), $"{role}");
                Assert.That(full.Slot, Is.EqualTo(member.FindStatus(FruP1ToP5Scenario.DownForTheCount)!.Slot), $"{role}: the slot its list shows");
                Assert.That(full.At - castAt, Is.EqualTo(DownForTheCountConfirms[full.TargetIndex]).Within(DutyHarness.FrameSeconds + 0.001f), $"{role}");
                Assert.That(float.Parse(shown[full.Character]["t"], CultureInfo.InvariantCulture), Is.EqualTo(castAt).Within(0.001f),
                    $"{role}: listed with the effect, before its confirmation");
                Assert.That(shown[full.Character]["detail"], Does.Contain($"param={FruP1ToP5Scenario.DownForTheCountParam}"), $"{role}");
                Assert.That(shown[full.Character]["target"], Is.EqualTo(helperId.ToString("X8")), $"{role}");
            }
        });

        duty.RunTo(fellAt + FruP1ToP5Scenario.CutsceneSeconds - 0.5f);
        Assert.Multiple(() =>
        {
            Assert.That(ledger.Boss, Is.Null, "Pandora is not in yet");
            Assert.That(ledger.Hp(hurt), Is.EqualTo(1_000u), "no bot healed the one left hurt");
            Assert.That(botKit.Sum(duty.AbilityCount), Is.EqualTo(botCasts), "no bot cast its heals, shields or mitigation");
            Assert.That(ledger.Cooldown(player, rampart), Is.Zero, "the recast ran out");
            Assert.That(ledger.Mp(player), Is.GreaterThan(1_000u).And.LessThan(ledger.Tuning.MaxMp));
            Assert.That(duty.Game.World.Party.LimitBreak.FilledBars, Is.EqualTo(1), "the limit break neither spent nor refilled");
        });
        var pandora = duty.Enemies(BNpcBaseId.Pandora).Single();
        var healer = duty.Member(PartyRole.RegenHealer);
        var cure = DutyActions.Find(JobId.WhiteMage, DutyActions.CureII)!;
        Assert.Multiple(() =>
        {
            Assert.That(PandoraSpawns(duty).Single(),
                Is.EqualTo(fellAt + FruP1ToP5Scenario.CutsceneSeconds - FruP1ToP5Scenario.PandoraArrivesBefore).Within(0.2f));
            Assert.That(pandora.Targetable, Is.False);
            Assert.That(duty.Enemies(BNpcBaseId.UsurperP4).Concat(duty.Enemies(BNpcBaseId.OracleP4)), Is.EqualTo(new[] { usurper, oracle }),
                "both stay until Pandora is selectable");
            Assert.That(duty.AbilityCount(FruP1ToP5Scenario.UsurperLeavesId), Is.EqualTo(1));
            Assert.That(duty.AbilityCount(FruP1ToP5Scenario.PartyDownId), Is.EqualTo(1));
            Assert.That(duty.Game.World.Party.AllMembers().Where(member => !member.HasStatus(FruP1ToP5Scenario.DownForTheCount)), Is.Empty);
            Assert.That(ledger.Validate(healer, cure, (ulong)hurt.GameObjectId), Is.EqualTo(DutyActionRefusal.ActionsLocked));
        });

        duty.RunTo(fellAt + FruP1ToP5Scenario.CutsceneSeconds + 2f);
        Assert.Multiple(() =>
        {
            Assert.That(duty.Combat, Is.SameAs(ledger));
            Assert.That(ledger.Boss, Is.SameAs(pandora));
            Assert.That(pandora.Targetable, Is.True);
            Assert.That(PandoraSpawns(duty).Count(), Is.EqualTo(1));
            Assert.That(duty.Enemies(BNpcBaseId.UsurperP4).Concat(duty.Enemies(BNpcBaseId.OracleP4)), Is.Empty, "both gone once she is");
            Assert.That(duty.Game.World.Party.AllMembers().Where(member => member.HasStatus(FruP1ToP5Scenario.DownForTheCount)), Is.Empty);
            Assert.That(duty.AbilityCount(ActionId.DarklitDragonsongOracle), Is.EqualTo(darklit), "P4's queue went with it");
            Assert.That(duty.Fake.Timeline.Rows.Where(row => row["kind"] is "ac" or "ac_self" && row["id"] == "0x15" && row["p"].StartsWith("0x968,")).Select(row => (row["actor"], row["p"])),
                Is.EquivalentTo(members.Select(member => (member.GameObjectId.ObjectId.ToString("X8"), "0x968,0xEC7,0xE0000000"))),
                "each loses it at its own param, from no one");
        });

        float Due(float before) => fellAt + FruP1ToP5Scenario.CutsceneSeconds - before;
        IEnumerable<float> Since(string kind, string id = "", string detail = "") => duty.Fake.Timeline.Rows
            .Where(row => row["kind"] == kind && (id == "" || row["id"] == id) && row["detail"].Contains(detail))
            .Select(row => float.Parse(row["t"], CultureInfo.InvariantCulture))
            .Where(t => t > fellAt);
        Assert.Multiple(() =>
        {
            Assert.That(Since("map_effect", "46", "flags=0x80004").Single(), Is.EqualTo(Due(FruP1ToP5Scenario.FragmentGoesBefore)).Within(0.1f));
            Assert.That(Since("bgm", FruP1ToP5Scenario.Silence.ToString()).Single(), Is.EqualTo(Due(FruP1ToP5Scenario.SilenceBefore)).Within(0.1f));
            Assert.That(Since("map_effect", "40", "flags=0x80004").Single(), Is.EqualTo(Due(FruP1ToP5Scenario.PandorasStageBefore)).Within(0.1f));
            Assert.That(Since("map_effect", "41", "flags=0x40004").Single(), Is.EqualTo(Due(FruP1ToP5Scenario.PandorasStageBefore)).Within(0.1f));
            Assert.That(Since("map_effect", "47", "flags=0x20001").Single(), Is.EqualTo(Due(FruP1ToP5Scenario.PandorasStageBefore)).Within(0.1f));
            Assert.That(Since("weather", WeatherId.Pandora.ToString(), "transition=0.0").Single(), Is.EqualTo(Due(FruP1ToP5Scenario.PandorasStageBefore)).Within(0.1f));
            Assert.That(Since("weather"), Has.Exactly(1).Items);
            Assert.That(Since("bgm", BgmId.Pandora.ToString()).Single(), Is.EqualTo(Due(FruP1ToP5Scenario.PandorasMusicBefore)).Within(0.1f));
            Assert.That(Since("bgm"), Has.Exactly(2).Items);
            Assert.That(Since("map_effect_snapshot"), Is.Empty, "nothing resets the stage");
        });

        // Each the same actor throughout: unselectable then its hide, its place and its show in that
        // order, and one leaving with no fade first. 40231 lists the Usurper alone, with its marker.
        var leaves = duty.AbilityRows(FruP1ToP5Scenario.UsurperLeavesId).Single();
        foreach (var (boss, hide, show, placed) in new[]
                 {
                     (usurper, TimelineId.UsurperHide, ActionTimelineId.WarpEnd, FruP1ToP5Scenario.UsurperPlaced),
                     (oracle, TimelineId.OracleHide, TimelineId.OracleShow, FruP1ToP5Scenario.OraclePlaced),
                 })
        {
            var rows = duty.Fake.Timeline.Rows.Where(row => row["actor"] == bossIds[boss] && float.Parse(row["t"], CultureInfo.InvariantCulture) >= fellAt - 0.01f
                                                             && (row["kind"] is "set_pos" or "despawn" or "spawn" || row["kind"] == "ac" && row["id"] is "0x36" or "0x197")).ToList();
            string Step(Dictionary<string, string> row) => row["kind"] == "ac" ? $"ac {row["id"]} {row["p"]}" : row["kind"];
            float At(int i) => float.Parse(rows[i]["t"], CultureInfo.InvariantCulture);
            var world = FruZone.Instance.Origin + placed.Position;
            Assert.Multiple(() =>
            {
                Assert.That(rows.Select(Step).ToList(), Is.EqualTo(new[] { "ac 0x36 ", $"ac 0x197 0x{hide:X}", "set_pos", $"ac 0x197 0x{show:X}", "despawn" }),
                    boss.DisplayName);
                Assert.That(At(1) - At(0), Is.EqualTo(FruP4UsurperAndOracleScenario.HideAfterFalling).Within(0.02f));
                Assert.That(At(2), Is.EqualTo(Due(FruP1ToP5Scenario.BossesPlacedBefore)).Within(0.05f));
                Assert.That(new[] { rows[2]["x"], rows[2]["y"], rows[2]["z"], rows[2]["rot"] }.Select(v => float.Parse(v, CultureInfo.InvariantCulture)),
                    Is.EqualTo(new[] { world.X, world.Y, world.Z, 0f }).Within(0.01f));
                Assert.That(At(3), Is.EqualTo(Due(FruP1ToP5Scenario.BossesShowBefore)).Within(0.05f));
                Assert.That(At(4), Is.EqualTo(Due(-FruP1ToP5Scenario.BossesLeaveAfter)).Within(0.05f));
            });
        }
        Assert.Multiple(() =>
        {
            Assert.That(leaves["actor"], Is.EqualTo(bossIds[usurper]));
            Assert.That(new[] { leaves["target"], leaves["targets"] }, Is.All.EqualTo(bossIds[usurper]));
            Assert.That(float.Parse(leaves["anim_lock"], CultureInfo.InvariantCulture), Is.EqualTo(1.1f).Within(0.001f));
            Assert.That(Count(duty.Fake.Timeline, "spawn", BNpcBaseId.UsurperP4) + Count(duty.Fake.Timeline, "spawn", BNpcBaseId.OracleP4), Is.EqualTo(2));
        });
    }

    // An enrage already snapshotted lands: bringing the Usurper down after it neither hands over nor
    // takes its hit away.
    [Test]
    public void TheEnrageLandsWhenTheUsurperFallsAfterItsSnapshot()
    {
        using var duty = new DutyHarness(typeof(FruP1ToP5Scenario), PartyRole.CasterDps);
        duty.Start(seed: 11);
        var ledger = duty.Combat;
        duty.RunUntil(() => ledger.Boss?.BNpcBaseId == BNpcBaseId.UsurperP4, 700f, "P4");
        // No bot damage, so the Usurper is still above her floor as the enrage is due.
        duty.KillAllBots();
        duty.Game.GodMode = true;
        duty.RunTo(duty.Now() + FruP4UsurperAndOracleScenario.EnrageAt - 1f);
        ledger.DealDamage(duty.Enemies(BNpcBaseId.OracleP4).Single(), uint.MaxValue);
        duty.RunUntil(() => duty.AbilityCount(FruP4UsurperAndOracleActions.Id.AbsoluteZero) == 1, 15f, "the Usurper's Absolute Zero");
        duty.Game.GodMode = false;
        ledger.DealBossDamage(ledger.BossHp);
        duty.RunFor(3f);

        Assert.Multiple(() =>
        {
            Assert.That(duty.Deaths.Where(death => death.ActionId == FruP4UsurperAndOracleActions.Id.AbsoluteZero).Select(death => death.Role),
                Is.EqualTo(new[] { PartyRole.CasterDps }));
            Assert.That(ledger.Closed, Is.True);
            Assert.That(PandoraSpawns(duty), Is.Empty);
        });
    }

    // One long frame across the cutscene's end: both P4 bosses still leave only after Pandora turns
    // selectable, by the P5 stage's start.
    [Test]
    public void ALongFrameAcrossTheCutscenesEndTakesTheBossesAwayOnlyAfterPandoraIsSelectable()
    {
        var (duty, _, fellAt) = StartInTheCutscene();
        using var running = duty;
        var ids = duty.Enemies(BNpcBaseId.UsurperP4).Concat(duty.Enemies(BNpcBaseId.OracleP4)).Select(DutyHarness.Id).ToList();
        duty.RunTo(fellAt + FruP1ToP5Scenario.CutsceneSeconds - 0.1f);
        duty.Fake.Frame(0.5f, duty.Game.Tick);
        duty.RunFor(1f);
        var pandora = DutyHarness.Id(duty.Enemies(BNpcBaseId.Pandora).Single());
        float At(Dictionary<string, string> row) => float.Parse(row["t"], CultureInfo.InvariantCulture);
        var selectable = duty.Fake.Timeline.Rows.Where(row => row["actor"] == pandora && row["kind"] == "ac" && row["id"] == "0x36" && row["p"] == "0x1")
            .Select(At).First(t => t > fellAt + FruP1ToP5Scenario.CutsceneSeconds - 1f);
        var leaving = duty.Fake.Timeline.Rows.Where(row => row["kind"] == "despawn" && ids.Contains(row["actor"])).Select(At).Where(t => t > fellAt).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(duty.Enemies(BNpcBaseId.UsurperP4).Concat(duty.Enemies(BNpcBaseId.OracleP4)), Is.Empty);
            Assert.That(leaving, Has.Count.EqualTo(2).And.All.EqualTo(selectable + FruP1ToP5Scenario.BossesLeaveAfter).Within(0.02f));
        });
    }

    [Test]
    public void ARestartInTheCutsceneBringsNoPandoraFromTheOldRun()
    {
        var (duty, ledger, _) = StartInTheCutscene();
        using var running = duty;
        duty.RunFor(10f);
        duty.Game.GodMode = false;
        duty.Player.Die(SimCharacterDeathExtensions.Environment, "test");
        duty.Frame();
        duty.Game.GodMode = true;
        // The restart starts the run clock over.
        duty.RunFor(FruP1ToP5Scenario.CutsceneSeconds);

        Assert.Multiple(() =>
        {
            Assert.That(duty.Starts, Is.EqualTo(2));
            Assert.That(ledger.Closed, Is.True);
            Assert.That(duty.Combat, Is.Not.SameAs(ledger));
            Assert.That(PandoraSpawns(duty).Count(), Is.EqualTo(1), "the old run's alone");
            Assert.That(duty.Enemies(BNpcBaseId.Pandora), Is.Empty);
            Assert.That(duty.Enemies(BNpcBaseId.UsurperP4).Concat(duty.Enemies(BNpcBaseId.OracleP4)), Is.Empty, "no P4 boss stays or comes back");
            Assert.That(Count(duty.Fake.Timeline, "spawn", BNpcBaseId.UsurperP4) + Count(duty.Fake.Timeline, "spawn", BNpcBaseId.OracleP4), Is.EqualTo(2));
            Assert.That(duty.Game.World.Party.AllMembers().Where(member => member.HasStatus(FruP1ToP5Scenario.DownForTheCount)), Is.Empty);
        });
    }

    [Test]
    public void LeavingInTheCutsceneClosesTheLedgerAndBringsNoPandora()
    {
        var (duty, ledger, _) = StartInTheCutscene();
        using var running = duty;
        duty.RunFor(1f);
        duty.Game.LeaveNow();
        duty.RunFor(FruP1ToP5Scenario.CutsceneSeconds);
        var lines = PluginLogLines;
        Assert.Multiple(() =>
        {
            Assert.That(lines.Count(line => line.Contains("[Fru] P4: both bosses brought down")), Is.EqualTo(1));
            Assert.That(lines.Where(line => line.Contains("[Fru] P5:") || line.Contains("] result at ")), Is.Empty);
            Assert.That(lines.Where(line => line.Contains("] end at ")).ToList(), Has.Count.EqualTo(1).And.All.Contains("(left): no result."));
        });

        Assert.Multiple(() =>
        {
            Assert.That(ledger.Closed, Is.True);
            Assert.That(duty.Game.World.Combat, Is.Null);
            Assert.That(PandoraSpawns(duty), Is.Empty);
            Assert.That(duty.Enemies(BNpcBaseId.UsurperP4).Concat(duty.Enemies(BNpcBaseId.OracleP4)), Is.Empty, "no P4 boss stays or comes back");
        });
    }

    public enum DownForTheCountEnd { Removed, Refreshed, Restarted, Left }

    // 40232's Full EffectResult confirms only the status it was due for: one taken off or refreshed before it
    // comes gets none, and none comes once the run restarts or is left.
    [TestCase(DownForTheCountEnd.Removed)]
    [TestCase(DownForTheCountEnd.Refreshed)]
    [TestCase(DownForTheCountEnd.Restarted)]
    [TestCase(DownForTheCountEnd.Left)]
    public void DownForTheCountIsConfirmedOnlyWhileItsStatusStays(DownForTheCountEnd end)
    {
        var (duty, _, fellAt) = StartInTheCutscene();
        using var running = duty;
        duty.RunTo(fellAt + FruP1ToP5Scenario.CutsceneSeconds - FruP1ToP5Scenario.PartyDownBefore - 0.1f);
        duty.RunUntil(() => duty.AbilityCount(FruP1ToP5Scenario.PartyDownId) == 1, 0.5f, "40232's effect");
        var members = duty.Game.World.Party.AllMembers().ToList();
        var tank = duty.Member(PartyRole.MainTank);
        Assert.That(tank.FindStatus(FruP1ToP5Scenario.DownForTheCount)?.Stacks, Is.EqualTo(FruP1ToP5Scenario.DownForTheCountParam));
        switch (end)
        {
            case DownForTheCountEnd.Removed: tank.RemoveStatus(FruP1ToP5Scenario.DownForTheCount); break;
            case DownForTheCountEnd.Refreshed: tank.AddStatus(FruP1ToP5Scenario.DownForTheCount); break;
            case DownForTheCountEnd.Restarted:
                duty.Game.GodMode = false;
                duty.Player.Die(SimCharacterDeathExtensions.Environment, "test");
                break;
            case DownForTheCountEnd.Left: duty.Game.LeaveNow(); break;
        }
        duty.RunFor(1.5f);
        var confirmed = duty.Fake.BattleCharas.FullStatuses.Where(full => full.Status.StatusId == FruP1ToP5Scenario.DownForTheCount).Select(full => full.Character);
        Assert.Multiple(() =>
        {
            Assert.That(confirmed, end is DownForTheCountEnd.Removed or DownForTheCountEnd.Refreshed
                ? Is.EquivalentTo(members.Where(member => member != tank).Select(member => member.GameObjectId.ObjectId))
                : Is.Empty);
            if (end == DownForTheCountEnd.Refreshed)
                Assert.That(tank.FindStatus(FruP1ToP5Scenario.DownForTheCount)?.Stacks, Is.EqualTo(FruP1ToP5Scenario.DownForTheCountParam), "a refresh keeps its param");
            if (end == DownForTheCountEnd.Restarted) Assert.That(duty.Starts, Is.EqualTo(2));
        });
    }

    // The bots play it to P4 on the strat; the human's seat goes with them.
    [Test]
    public void ARestartFromP4BeginsAgainInP1WithoutItsEvents()
    {
        using var duty = new DutyHarness(typeof(FruP1ToP5Scenario), PartyRole.CasterDps);
        duty.Start(seed: 11);
        var first = duty.Combat;
        duty.RunUntil(() => first.Boss?.BNpcBaseId == BNpcBaseId.UsurperP4, 700f, "P4");
        Assert.That(duty.Starts, Is.EqualTo(1));
        var oracleCasts = duty.AbilityCount(ActionId.DarklitDragonsongOracle);

        duty.Player.Die(SimCharacterDeathExtensions.Environment, "test");
        duty.Frame();
        duty.RunFor(40f);
        // The wipe's result goes out before the old run's end and teardown, and the new run starts after.
        var lines = PluginLogLines.ToList();
        var result = lines.FindIndex(line => line.Contains("] result at "));
        var end = lines.FindIndex(line => line.Contains("] end at "));
        Assert.Multiple(() =>
        {
            Assert.That(lines.Where(line => line.Contains("] result at ")).ToList(), Has.Count.EqualTo(1).And.All.Contains("wiped: you died, restarting"));
            Assert.That(lines.Where(line => line.Contains("] end at ")).ToList(), Has.Count.EqualTo(1).And.All.Contains("(the wipe's restart): wiped: you died, restarting."));
            Assert.That(lines.Count(line => line.Contains("] start: ")), Is.EqualTo(2));
            Assert.That(new[] { lines.FindIndex(line => line.Contains("[Fru] P3: the Oracle left")), result, end, lines.FindLastIndex(line => line.Contains("] start: ")) },
                Is.Ordered.Ascending.And.All.GreaterThan(lines.FindIndex(line => line.Contains("] start: "))));
            Assert.That(lines.Count(line => line.Contains("[Fru] P3: the Oracle left")), Is.EqualTo(1));
        });
        Assert.Multiple(() =>
        {
            Assert.That(duty.Starts, Is.EqualTo(2));
            Assert.That(first.Closed, Is.True);
            Assert.That(duty.Combat, Is.Not.SameAs(first));
            Assert.That(duty.Combat.Boss?.BNpcBaseId, Is.EqualTo(BNpcBaseId.Fatebreaker));
            Assert.That(duty.Combat.Tuning.BossMaxHp, Is.EqualTo(FruP1FatebreakerScenario.DefaultTuning.BossMaxHp));
            Assert.That(duty.Enemies(BNpcBaseId.UsurperP4).Concat(duty.Enemies(BNpcBaseId.OracleP4)), Is.Empty);
            Assert.That(duty.AbilityCount(ActionId.DarklitDragonsongOracle), Is.EqualTo(oracleCasts), "the first run's P4 left nothing queued");
        });
    }
}
