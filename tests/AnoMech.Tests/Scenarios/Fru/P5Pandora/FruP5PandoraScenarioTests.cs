using System.Globalization;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using FFXIVClientStructs.FFXIV.Client.Game;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.P1ToP5;
using AnoMech.Scenarios.Fru.P5ParadiseRegained;
using AnoMech.Scenarios.Fru.P5Pandora;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

public class FruP5PandoraScenarioTests
{
    private const float ParadiseLostLandsAt = FruP5PandoraScenario.ParadiseLostAt + FruP5PandoraScenario.ParadiseLostSeconds;
    private const float PandorasBoxLandsAt = FruP5PandoraScenario.PandorasBoxAt + FruP5PandoraScenario.PandorasBoxSeconds;

    // No one attacks: the bots are down and the human presses nothing.
    [Test]
    public void EveryRoundPlaysOnOnePandoraUpToParadiseLost()
    {
        using var duty = new DutyHarness(typeof(FruP5PandoraScenario), PartyRole.CasterDps, debugBot: false);
        duty.Start();
        duty.KillAllBots();
        duty.Game.GodMode = true;
        duty.RunFor(ParadiseLostLandsAt + 2f);

        static float At(Dictionary<string, string> row) => float.Parse(row["t"], CultureInfo.InvariantCulture);

        Assert.Multiple(() =>
        {
            Assert.That(duty.AbilityCount(ActionId.FulgentBlade), Is.EqualTo(3));
            Assert.That(duty.AbilityCount(ActionId.ParadiseRegained), Is.EqualTo(2));
            Assert.That(duty.AbilityCount(ActionId.PolarizingStrikes), Is.EqualTo(2));
            Assert.That(duty.AbilityCount(FruP5PandoraScenario.PandorasBoxId), Is.EqualTo(1));
            Assert.That(duty.AbilityCount(FruP5PandoraScenario.ParadiseLostId), Is.EqualTo(1));
            Assert.That(duty.AbilityCount(FruP5PandoraScenario.ParadiseLostHitId), Is.EqualTo(1));
            // Cactbot records the third Fulgent Blade and final hit 214.7s and 271.7s after targetability.
            Assert.That(At(duty.AbilityRows(ActionId.FulgentBlade).Last()), Is.EqualTo(214.7f).Within(0.7f));
            Assert.That(At(duty.AbilityRows(FruP5PandoraScenario.ParadiseLostHitId).Single()), Is.EqualTo(271.7f).Within(0.7f));
            Assert.That(duty.Fake.Timeline.Rows.Count(row => row["kind"] == "spawn" && row["id"] == BNpcBaseId.Pandora.ToString()), Is.EqualTo(1));
            Assert.That(duty.Game.LastRun!.Issues.Any(issue => issue.Description.Contains("Paradise Lost")), Is.True);
            Assert.That(duty.Game.Status, Is.Not.EqualTo(SessionStatus.Succeeded));
            Assert.That(duty.Starts, Is.EqualTo(1));
        });
    }

    // The P1 to P5 fight's cutscene before Pandora is that scenario's own: the stage on its own has none.
    [Test]
    public void PandoraOnItsOwnArrivesAtOnce()
    {
        using var duty = new DutyHarness(typeof(FruP5PandoraScenario), PartyRole.CasterDps);
        duty.Start();
        duty.RunFor(1f);

        Assert.Multiple(() =>
        {
            Assert.That(duty.Combat.Boss?.BNpcBaseId, Is.EqualTo(BNpcBaseId.Pandora));
            Assert.That(duty.Fake.Timeline.Rows.Count(row => row["kind"] == "spawn" && row["id"] == BNpcBaseId.Pandora.ToString()), Is.EqualTo(1));
        });
    }

    [Test]
    public void ChoosingStartingLimitBreakInP5DisablesTheBoxRefill()
    {
        using var duty = new DutyHarness(typeof(FruP5PandoraScenario), PartyRole.MainTank, debugBot: false) { SelectedAi = null };
        var stage = (FruP5PandoraScenario)duty.Scenario;
        stage.Resources.StartingLimitBreakBars = 0.5f;
        stage.Resources.StartingHpPercent = 80;
        // Not finite: the resources skip it, and the run's start line can't put the settings in JSON.
        stage.Resources.RampartRemainingSeconds = float.NaN;
        duty.Game.GodMode = true;
        duty.Start();
        Assert.That(duty.Combat.Hp(duty.Player), Is.EqualTo(duty.Combat.MaxHp(duty.Player) * 80 / 100));
        Assert.That(duty.Game.World.Party.LimitBreak.Units, Is.EqualTo(5_000));
        Assert.That(duty.Player.HasStatus(1191), Is.False);
        Assert.That(((TraceLog)(object)Plugin.Log).Lines.Where(line => line.Contains("] start: ")).ToList(),
            Has.Count.EqualTo(1).And.All.EndsWith(" settings=unserializable"));

        duty.RunTo(FruP5PandoraScenario.PandorasBoxAt + 0.5f);
        Assert.That(duty.Fake.Timeline.Rows.Any(row => row["kind"] == "cast" && row["id"] == FruP5PandoraScenario.PandorasBoxId.ToString()), Is.True);
        Assert.That(duty.Game.World.Party.LimitBreak.FilledBars, Is.LessThan(3));

        // No limit break: godmode spares the party, and the Box earns nothing.
        duty.RunTo(PandorasBoxLandsAt + 1f);
        Assert.That(duty.AbilityCount(FruP5PandoraScenario.PandorasBoxId), Is.EqualTo(1));
        Assert.That(GaugeWrites(duty).Where(write => write.P[3] != 0), Is.Empty);
    }

    // The player's own 0x1F9 writes: bars, units, units per bar, reason, the trailing zeros the row drops put back.
    private static List<(float At, uint[] P)> GaugeWrites(DutyHarness duty) => duty.Fake.Timeline.Rows
        .Where(row => row["kind"] == "ac_self" && row["id"] == "0x1F9")
        .Select(row => (float.Parse(row["t"], CultureInfo.InvariantCulture), row["p"].Split(',').Select(p => Convert.ToUInt32(p, 16)).Concat(new uint[8]).Take(8).ToArray()))
        .ToList();

    [TestCase(typeof(FruP5PandoraScenario), 11)]
    [TestCase(typeof(FruP5PandoraScenario), 22)]
    [TestCase(typeof(FruP1ToP5Scenario), 11)]
    [TestCase(typeof(FruP1ToP5Scenario), 22)]
    public void BotsClearDuringParadiseLost(Type scenario, int seed)
    {
        using var duty = new DutyHarness(scenario);
        duty.Start(seed: seed);
        var combat = duty.Combat;
        duty.RunUntil(() => combat.Boss?.BNpcBaseId == BNpcBaseId.Pandora, 950f, "Pandora");
        var pandora = combat.Boss!;
        var start = duty.Now();
        duty.RunUntil(() => pandora.CastActionId == ActionId.ParadiseLost, FruP5PandoraScenario.ParadiseLostAt + 1f, "Paradise Lost");
        var duration = pandora.CastTotalSeconds;
        duty.RunUntil(() => duty.Game.Status == SessionStatus.Succeeded, duration, "clear during the cast");
        uint[] expected = [ActionId.FulgentBlade, ActionId.ParadiseRegained, ActionId.PandorasBox,
            ActionId.FulgentBlade, ActionId.ParadiseRegained, ActionId.FulgentBlade, ActionId.ParadiseLost];
        var casts = duty.Fake.Timeline.Rows.Where(row => row["kind"] == "cast" && expected.Contains(uint.Parse(row["id"]))).ToList();
        Assert.That(casts.Select(row => row["id"]), Is.EqualTo(expected.Select(id => id.ToString())));
        var cast = At(casts.Last());
        var result = ((TraceLog)(object)Plugin.Log).Lines.Single(line => line.Contains("] result at "));
        var kill = float.Parse(result.Split("at t=")[1].Split(':')[0], CultureInfo.InvariantCulture);
        Assert.That(cast - start, Is.EqualTo(FruP5PandoraScenario.ParadiseLostAt).Within(2 * DutyHarness.FrameSeconds));
        Assert.That(kill, Is.InRange(cast - 0.005f, cast + duration));
        var enrage = At(duty.Fake.Timeline.Rows.Single(row => row["kind"] == "cast" && row["id"] == ActionId.ParadiseLostHit.ToString()))
            + Natives.Data.Action(ActionId.ParadiseLostHit)!.CastSeconds;
        Assert.That(enrage - kill, Is.GreaterThanOrEqualTo(15f));
        Assert.That(duty.Starts, Is.EqualTo(1));
    }

    [Test]
    public void LethalDamageLeavesOneHpUntilParadiseLost()
    {
        using var duty = new DutyHarness(typeof(FruP5PandoraScenario), PartyRole.CasterDps);
        duty.Start();
        var combat = duty.Combat;
        combat.DealBossDamage(combat.BossHp);
        duty.RunTo(FruP5PandoraScenario.ParadiseLostAt - 0.1f);
        Assert.That(combat.BossHp, Is.EqualTo(1));
        Assert.That(duty.Game.Status, Is.EqualTo(SessionStatus.Running));
        duty.RunUntil(() => combat.Boss?.CastActionId == ActionId.ParadiseLost, 1f, "Paradise Lost");
        var pandora = combat.Boss!;
        combat.DealBossDamage(1);
        duty.Frame();
        Assert.That(duty.Game.Status, Is.EqualTo(SessionStatus.Succeeded));
        Assert.That(duty.Game.World.Combat, Is.Null);
        Assert.That(pandora.Dead, Is.True);
        duty.RunFor(FruP5PandoraScenario.ParadiseLostSeconds + 2f);
        Assert.That(duty.AbilityCount(FruP5PandoraScenario.ParadiseLostId), Is.Zero);
        Assert.That(duty.AbilityCount(FruP5PandoraScenario.ParadiseLostHitId), Is.Zero);
    }

    [Test]
    public void KeepGoingLetsAnIdlePlayerReachParadiseLost()
    {
        using var duty = new DutyHarness(typeof(FruP5PandoraScenario), PartyRole.CasterDps, debugBot: false);
        Plugin.Config.KeepGoingAfterHits = true;
        duty.Start(seed: 11);
        duty.RunFor(ParadiseLostLandsAt + 8f);
        Assert.That(duty.Starts, Is.EqualTo(1));
        Assert.That(duty.Deaths, Is.Empty);
        Assert.That(duty.AbilityCount(ActionId.FulgentBlade), Is.EqualTo(3));
        Assert.That(duty.AbilityCount(ActionId.ParadiseRegained), Is.EqualTo(2));
        Assert.That(duty.AbilityCount(ActionId.PandorasBox), Is.EqualTo(1));
        Assert.That(duty.Game.PracticeIssues.Any(i => i.IsPlayer), Is.True);
        Assert.That(duty.Fake.Timeline.Rows.Any(r => r["kind"] == "cast" && r["id"] == ActionId.ParadiseLost.ToString()), Is.True);
        if (duty.AbilityCount(ActionId.ParadiseLostHit) > 0)
        {
            Assert.That(duty.Game.Status, Is.EqualTo(SessionStatus.Frozen));
            Assert.That(duty.Game.LastRun!.Issues.Last().Description, Does.Contain("Paradise Lost"));
        }
        else Assert.That(duty.Game.Status, Is.EqualTo(SessionStatus.CompletedWithMistake));
    }

    [Test]
    public void KeepGoingStillEndsOnAnUncoveredBoxCheckpoint()
    {
        using var duty = StartBoxCheckpoint(PartyRole.MainTank, debugBot: false, ai: null);
        Plugin.Config.KeepGoingAfterHits = true;
        duty.RunFor(CheckpointBoxLandsAt + 10f);
        Assert.That(duty.Game.Status, Is.EqualTo(SessionStatus.Frozen));
        Assert.That(duty.Game.PracticeIssues.Last().Description, Does.Contain("Pandora's Box"));
    }

    [Test]
    public void KeepGoingStillEndsOnParadiseLost()
    {
        using var duty = new DutyHarness(typeof(FruP5PandoraScenario), debugBot: false);
        duty.Start();
        duty.Combat.AllowBotRaises = false;
        duty.KillAllBots();
        Plugin.Config.KeepGoingAfterHits = true;
        duty.RunFor(ParadiseLostLandsAt + 8f);
        Assert.That(duty.AbilityCount(ActionId.ParadiseLostHit), Is.EqualTo(1));
        Assert.That(duty.Game.Status, Is.EqualTo(SessionStatus.Frozen));
        Assert.That(duty.Game.PracticeIssues.Last().Description, Does.Contain("Paradise Lost"));
    }

    public enum ParadiseLostFall { BeforeTheHitsSnapshot, InTheLastFrameBeforeTheHit, AfterTheHit }

    // Her bar lists each seat standing at its snapshot with the marker alone; the helper's hit takes
    // those standing at its own, one raised between the two included. Her fall before the hit goes
    // out clears the run with no hit and no deaths: before its snapshot with one 0.5s frame then
    // crossing both its snapshot and its ActionEffect, or in the last frame before it, after its
    // snapshot. Once the hit is out it lands, and her fall after it clears nothing (the sim's call: no
    // replayed pull fell between the two).
    [TestCase(ParadiseLostFall.BeforeTheHitsSnapshot)]
    [TestCase(ParadiseLostFall.InTheLastFrameBeforeTheHit)]
    [TestCase(ParadiseLostFall.AfterTheHit)]
    public void ParadiseLostTakesTheSeatsStandingAtEachSnapshotAndAFallClearsOnlyBeforeTheHitGoesOut(ParadiseLostFall fall)
    {
        var SettledOn = $"[action {FruP5PandoraScenario.ParadiseLostHitId}]";
        List<string> Lines() => ((TraceLog)(object)Plugin.Log).Lines.ToList();
        List<string> Ends() => Lines().Where(line => line.Contains("] end at ")).ToList();
        float LoggedAt(string text) => float.Parse(Lines().Single(line => line.Contains(text)).Split("at t=")[1].Split(' ', ':')[0], CultureInfo.InvariantCulture);
        using var duty = new DutyHarness(typeof(FruP5PandoraScenario), PartyRole.CasterDps, debugBot: false);
        duty.Start();
        duty.Game.GodMode = true;
        var combat = duty.Combat;
        var raised = duty.Member(PartyRole.MeleeDpsA);
        var healer = duty.Member(PartyRole.RegenHealer);
        // The bots' damage leaves her at 1 HP until the test brings her down.
        duty.Frame();
        var pandora = combat.Boss!;
        combat.BindBoss(pandora, hpFloor: 1);
        // The bar's start drops her floor; queued after it at the same run time, this puts it back before the frame's damage.
        var events = duty.Game.World.Events;
        events.FromRunStart(() =>
        {
            events.Add(FruP5PandoraScenario.ParadiseLostAt, () => combat.BindBoss(pandora, hpFloor: 1));
            return 0;
        });
        void Fell()
        {
            combat.BindBoss(pandora);
            combat.DealBossDamage(combat.BossHp);
        }
        duty.RunTo(FruP5PandoraScenario.ParadiseLostAt - 1f);
        combat.AllowBotRaises = false;
        duty.Game.GodMode = false;
        Assert.That(duty.Game.Kill((ISimPartyMember)raised, "test"), Is.True);
        duty.Game.GodMode = true;
        // A raise the bar's snapshot comes before, accepted only after the bar.
        var raise = DutyActions.Find(JobId.WhiteMage, DutyActions.Raise)!;
        duty.RunTo(FruP5PandoraScenario.ParadiseLostAt + 5f);
        combat.CancelAllCasts();
        combat.Tick(combat.Cooldown(healer, raise), runBots: false);
        combat.SetMp(healer, combat.Tuning.MaxMp);
        Assert.That(combat.BotUse(healer, raise, raised), Is.EqualTo(DutyActionRefusal.None));
        duty.RunUntil(() => duty.AbilityCount(FruP5PandoraScenario.ParadiseLostId) == 1, 15f, "her bar");
        var bar = duty.AbilityRows(FruP5PandoraScenario.ParadiseLostId).Single();
        Assert.Multiple(() =>
        {
            Assert.That(bar["target"], Is.EqualTo(bar["actor"]), "animates on Pandora");
            Assert.That(float.Parse(bar["anim_lock"], CultureInfo.InvariantCulture), Is.EqualTo(13.80f).Within(0.001f));
            Assert.That(bar["targets"].Split(' '), Has.Length.EqualTo(7).And.No.Contains(DutyHarness.Id(raised)));
            Assert.That(bar["damage_type"], Is.Empty);
            Assert.That(duty.AbilityCount(FruP5PandoraScenario.ParadiseLostHitId), Is.Zero);
        });

        if (fall != ParadiseLostFall.AfterTheHit)
        {
            var releaseAt = float.Parse(duty.Fake.Timeline.Rows.Single(row => row["kind"] == "cast" && row["id"] == FruP5PandoraScenario.ParadiseLostHitId.ToString())["t"],
                CultureInfo.InvariantCulture) + Natives.Data.Action(FruP5PandoraScenario.ParadiseLostHitId)!.CastSeconds;
            duty.Game.GodMode = false;
            if (fall == ParadiseLostFall.BeforeTheHitsSnapshot)
            {
                duty.RunUntil(() => duty.Now() >= releaseAt - 0.45f, 12f, "short of the hit's snapshot");
                Assert.That(duty.Now() + 0.5f, Is.GreaterThan(releaseAt));
                Assert.That(duty.Now(), Is.LessThan(releaseAt - CastSpec.ActionEffectOffset));
                Fell();
                duty.Fake.Frame(0.5f, duty.Game.Tick);
            }
            else
            {
                duty.RunUntil(() => duty.Now() + DutyHarness.FrameSeconds >= releaseAt, 12f, "the last frame before the hit goes out");
                Assert.That(duty.AbilityCount(FruP5PandoraScenario.ParadiseLostHitId), Is.Zero);
                Fell();
                duty.Frame();
            }
            duty.RunFor(FruP5PandoraScenario.ParadiseLostSeconds);
            Assert.Multiple(() =>
            {
                Assert.That(duty.Game.Status, Is.EqualTo(SessionStatus.Succeeded).Or.EqualTo(SessionStatus.CompletedWithMistake));
                Assert.That(duty.Starts, Is.EqualTo(1));
                Assert.That(duty.AbilityCount(FruP5PandoraScenario.ParadiseLostHitId), Is.Zero, "the hit never went out");
                Assert.That(duty.Deaths.Where(death => death.ActionId == FruP5PandoraScenario.ParadiseLostHitId), Is.Empty, "nor its damage");
                Assert.That(duty.Fake.Timeline.Rows.Where(row => row["kind"] == "impact" && row["id"] == FruP5PandoraScenario.ParadiseLostId.ToString()), Is.Empty);
                Assert.That(Lines().Where(line => line.Contains("Paradise Lost's hit") || line.Contains(SettledOn)), Is.Empty, "neither out nor settled");
                Assert.That(Lines().Where(line => line.Contains("] result at ")).ToList(), Has.Count.EqualTo(1).And.All.Contains(": cleared"));
            });
            // The clear empties the events clock; the end left after it still reads on from the result.
            duty.Game.LeaveNow();
            duty.Dispose();
            Assert.Multiple(() =>
            {
                Assert.That(Ends(), Has.Count.EqualTo(1).And.All.Contains("(left): cleared"), "no run left for the unload");
                Assert.That(LoggedAt("] end at "), Is.GreaterThanOrEqualTo(LoggedAt("] result at ") + FruP5PandoraScenario.ParadiseLostSeconds - 1f));
            });
            return;
        }

        duty.RunUntil(() => combat.OfferFor(raised) is not null, 5f, "the raise offered");
        Assert.That(combat.AnswerRaise(raised, combat.OfferFor(raised)!.Value.Id, accept: true), Is.True);
        duty.Game.GodMode = false;
        duty.RunUntil(() => duty.AbilityCount(FruP5PandoraScenario.ParadiseLostHitId) == 1, 12f, "the helper's hit");
        Fell();
        duty.Frame();
        Assert.That(duty.Game.Status, Is.Not.AnyOf(SessionStatus.Succeeded, SessionStatus.CompletedWithMistake), "no clear once the hit is out");
        duty.RunFor(3f);
        var hit = duty.AbilityRows(FruP5PandoraScenario.ParadiseLostHitId).Single();
        Assert.Multiple(() =>
        {
            Assert.That(hit["target"], Is.EqualTo(hit["actor"]), "animates on its helper");
            Assert.That(float.Parse(hit["anim_lock"], CultureInfo.InvariantCulture), Is.EqualTo(12.60f).Within(0.001f));
            Assert.That(hit["targets"].Split(' '), Has.Length.EqualTo(8).And.Contains(DutyHarness.Id(raised)));
            Assert.That(hit["damage_type"], Is.EqualTo("0x0"), "typeless");
            Assert.That(duty.Deaths.Count(death => death.ActionId == FruP5PandoraScenario.ParadiseLostHitId), Is.EqualTo(8));
            Assert.That(duty.Game.Status, Is.Not.AnyOf(SessionStatus.Succeeded, SessionStatus.CompletedWithMistake));
            Assert.That(duty.Starts, Is.EqualTo(2), "the wipe restarts the stage");
        });
        // Out, then settled on all eight at its DamageDelay after her fall, then the wipe's result.
        var lines = Lines();
        var settled = lines.Where(line => line.Contains(SettledOn)).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(lines.Count(line => line.Contains("Paradise Lost's hit")), Is.EqualTo(1));
            Assert.That(settled, Has.Count.EqualTo(8).And.None.Contains("godmode"));
            Assert.That(lines.FindIndex(line => line.Contains("Paradise Lost's hit")), Is.LessThan(lines.FindIndex(line => line.Contains(SettledOn))));
            Assert.That(lines.Where(line => line.Contains("] result at ")).ToList(), Has.Count.EqualTo(1).And.All.Contains("wiped: you died, restarting"));
            Assert.That(lines.FindIndex(line => line.Contains("] result at ")), Is.GreaterThan(lines.FindLastIndex(line => line.Contains(SettledOn))));
        });
        // Unloading mid-run ends the restarted run once, before its teardown.
        duty.Dispose();
        Assert.That(Ends(), Is.EqualTo(new[] { "(the wipe's restart): wiped: you died, restarting.", "(the plugin unloaded): no result." })
            .Using<string, string>((line, end) => line.EndsWith(end)));
    }

    [Test]
    public void TheMainTanksLimitBreakCarriesThePartyThroughPandorasBox()
    {
        using var duty = new DutyHarness(typeof(FruP5PandoraScenario), PartyRole.CasterDps);
        duty.Fake.UserActions.Enabled = true;
        duty.Start();
        HoldPandoraAtOneHp(duty);
        duty.RunFor(PandorasBoxLandsAt + 3f);

        Assert.Multiple(() =>
        {
            Assert.That(duty.AbilityCount(FruP5PandoraScenario.PandorasBoxId), Is.EqualTo(1));
            Assert.That(BoxImpacts(duty), Has.Count.EqualTo(1), "its HP was confirmed");
            Assert.That(duty.Deaths.Where(death => death.ActionId == FruP5PandoraScenario.PandorasBoxId), Is.Empty);
            Assert.That(duty.Game.World.Party.LimitBreak.FilledBars, Is.EqualTo(0), "the gauge is spent");
            Assert.That(duty.Starts, Is.EqualTo(1));
        });
    }

    [Test]
    public void TheOffTanksLimitBreakCoversForAMainTankWhoIsDown()
    {
        using var duty = new DutyHarness(typeof(FruP5PandoraScenario), PartyRole.CasterDps);
        duty.Fake.UserActions.Enabled = true;
        duty.Start();
        HoldPandoraAtOneHp(duty);
        duty.Combat.AllowBotRaises = false;
        duty.RunFor(FruP5PandoraScenario.PandorasBoxAt - 3f);
        duty.Member(PartyRole.MainTank).Die(SimCharacterDeathExtensions.Environment, "test");
        duty.RunFor(PandorasBoxLandsAt + 3f - (FruP5PandoraScenario.PandorasBoxAt - 3f));

        Assert.Multiple(() =>
        {
            Assert.That(BoxImpacts(duty), Has.Count.EqualTo(1), "its HP was confirmed");
            Assert.That(duty.Deaths.Where(death => death.ActionId == FruP5PandoraScenario.PandorasBoxId), Is.Empty);
            Assert.That(duty.Game.World.Party.LimitBreak.FilledBars, Is.EqualTo(0), "the gauge is spent");
        });
    }

    // The ledger receives the press from Acted. The fake also drives the cast and action-effect
    // presentation normally called by UserActions.
    private static uint TankLimitBreak3(PartyRole seat)
        => LimitBreakHandler.ActionId(PartyPresets.Standard[(int)seat].ClassJob, 3);

    private static void Press(DutyHarness duty, uint actionId, PlayerActionStep step, float castSeconds)
    {
        var action = new PlayerAction(step, ActionType.Action, actionId, (ulong)duty.Player.GameObjectId, castSeconds);
        duty.Fake.UserActions.Act(action);
        IUserActionHandler limitBreak = new LimitBreakHandler();
        switch (step)
        {
            case PlayerActionStep.CastStarted:
                limitBreak.OnCastStart(action.ActionType, actionId);
                break;
            case PlayerActionStep.Interrupted:
                limitBreak.OnCastInterrupted(action.ActionType, actionId);
                break;
            default:
                limitBreak.OnAction(action);
                ActionEffectHandler.Send(action, ComboRole.None);
                break;
        }
    }

    private static bool Protected(SimCharacter member)
        => member.ActiveStatusSnapshot.Any(status => status.StatusId is 196 or 863 or 864 or 1931);

    private static float At(Dictionary<string, string> row) => float.Parse(row["t"], CultureInfo.InvariantCulture);

    // The fake client's first party EffectResult for the Box's ActionEffect.
    private static List<Dictionary<string, string>> BoxImpacts(DutyHarness duty)
        => duty.Fake.Timeline.Rows.Where(row => row["kind"] == "impact" && row["id"] == FruP5PandoraScenario.PandorasBoxId.ToString()).ToList();

    // The latest retail Box confirmation still arrives after this, past the old-HP status list.
    private const float BoxOldHpAfterEffect = 2.234f;

    // The bots' damage leaves her at 1 HP: a fall between the Box's snapshot and its HP would clear the run first.
    private static void HoldPandoraAtOneHp(DutyHarness duty)
    {
        duty.Frame();
        duty.Combat.BindBoss(duty.Combat.Boss!, hpFloor: 1);
    }

    // A human main tank with the gauge full, the statuses of the party's limit break on their own
    // client's press, and the godmode safety net off only as the Box lands.
    private static DutyHarness StartAsMainTank()
    {
        var duty = new DutyHarness(typeof(FruP5PandoraScenario), PartyRole.MainTank, debugBot: false);
        duty.Fake.UserActions.Enabled = true;
        duty.Game.GodMode = true;
        duty.Start();
        return duty;
    }

    // oneFrameCrossesTheRelease: at 30x, one frame runs the Box's snapshot and its ActionEffect 0.3s later, and
    // a later one its HP confirmation, due 2.785s after the first frame's end.
    [TestCase(false)]
    [TestCase(true)]
    public void ATankLimitBreakTheHumanPressesThroughTheModuleCarriesTheWholePartyThroughPandorasBox(bool oneFrameCrossesTheRelease)
    {
        using var duty = StartAsMainTank();
        var id = TankLimitBreak3(PartyRole.MainTank);
        var cast = Natives.Data.Action(id)!.CastSeconds;
        duty.RunTo(PandorasBoxLandsAt - 4f - cast);
        Press(duty, id, PlayerActionStep.CastStarted, cast);
        duty.RunFor(cast);
        Press(duty, id, PlayerActionStep.Resolved, cast);
        var party = duty.Game.World.Party.ActiveMembers().ToList();
        duty.RunTo(PandorasBoxLandsAt - 1f);
        duty.Game.GodMode = false;
        var results = duty.Fake.BattleCharas.EffectResults;
        int confirmingFrom, confirmingTo;
        if (oneFrameCrossesTheRelease)
        {
            duty.RunTo(PandorasBoxLandsAt - 0.4f);
            Assert.That(duty.AbilityCount(FruP5PandoraScenario.PandorasBoxId), Is.Zero);
            duty.Game.EventTimeScale = 30f;
            duty.Frame();
            duty.Game.EventTimeScale = 1f;
            Assert.That(duty.AbilityCount(FruP5PandoraScenario.PandorasBoxId), Is.EqualTo(1));
            duty.RunFor(2.4f);
            Assert.That(BoxImpacts(duty), Is.Empty);
            confirmingFrom = results.Count;
            duty.Game.EventTimeScale = 30f;
            duty.Frame();
            duty.Game.EventTimeScale = 1f;
            confirmingTo = results.Count;
            Assert.That(BoxImpacts(duty), Has.Count.EqualTo(1), "the long frame confirmed it");
        }
        else
        {
            // The gains go out with the ActionEffect; the HP holds past the old-HP status list and is
            // confirmed 2.485s after the ActionEffect.
            duty.RunUntil(() => duty.AbilityCount(FruP5PandoraScenario.PandorasBoxId) == 1, 1.5f, "the Box's ActionEffect");
            var effectAt = At(duty.AbilityRows(FruP5PandoraScenario.PandorasBoxId).Single());
            var hp = party.ToDictionary(member => member, member => duty.Combat.Hp(member));
            duty.RunTo(effectAt + BoxOldHpAfterEffect);
            Assert.Multiple(() =>
            {
                Assert.That(BoxImpacts(duty), Is.Empty, "no HP confirmation yet");
                Assert.That(party.Where(member => duty.Combat.Hp(member) < hp[member]), Is.Empty, "the old HP stands");
                Assert.That(GaugeWrites(duty).Count(write => write.P[3] == 3), Is.EqualTo(8), "the gains did not wait for the HP");
            });
            confirmingFrom = results.Count;
            duty.RunUntil(() => BoxImpacts(duty).Count > 0, 0.5f, "the Box's HP confirmation");
            confirmingTo = results.Count;
            Assert.Multiple(() =>
            {
                Assert.That(At(BoxImpacts(duty).Single()) - effectAt,
                    Is.EqualTo(FruP5PandoraScenario.BoxConfirmsAfterEffect).Within(DutyHarness.FrameSeconds + 0.001f));
                Assert.That(party.Where(member => duty.Combat.Hp(member) >= hp[member]), Is.Empty, "the hit is in");
            });
        }
        duty.RunTo(PandorasBoxLandsAt + 3f);
        // The confirming frame's Box results: one per seat on the ActionEffect's sequence, never again.
        var confirmed = results.Skip(confirmingFrom).Take(confirmingTo - confirmingFrom).GroupBy(result => result.Sequence)
            .Where(group => group.Select(result => result.TargetIndex).Distinct().Count() == 8).ToList();
        Assert.That(confirmed, Has.Count.EqualTo(1), "one eight-seat confirmation");
        Assert.That(results.Where(result => result.Sequence == confirmed[0].Key).Select(result => (int)result.TargetIndex),
            Is.EquivalentTo(Enumerable.Range(0, 8)), "each seat's confirmed once");
        // Just before the Box's ActionEffect, one +300 with reason 3 for each of the eight it found covered,
        // over the one passive tick 3s after the limit break spent the gauge.
        var writes = GaugeWrites(duty);
        var box = writes.Where(write => write.P[3] == 3).ToList();
        Assert.That(box, Has.Count.EqualTo(8), "the Box charged its eight covered seats");
        var before = writes.Last(write => write.P[3] == 0 && write.At <= box[0].At).P[1];
        var spent = writes.Last(write => write.P[1] == 0 && write.At < box[0].At).At;
        var rows = duty.Fake.Timeline.Rows.ToList();
        var effect = rows.FindIndex(row => row["kind"] == "ability" && row["id"] == FruP5PandoraScenario.PandorasBoxId.ToString());

        Assert.Multiple(() =>
        {
            Assert.That(box.Select(write => write.P[1]), Is.EqualTo(Enumerable.Range(1, 8).Select(i => before + 300u * (uint)i)));
            Assert.That(box.Select(write => (write.P[0], write.P[2])), Is.All.EqualTo((3u, 10_000u)));
            Assert.That(box.Select(write => write.At),
                Is.All.EqualTo(float.Parse(duty.AbilityRows(FruP5PandoraScenario.PandorasBoxId).Single()["t"], CultureInfo.InvariantCulture)));
            Assert.That(writes.Where(write => write.P[3] is not (0 or 3)), Is.Empty);
            Assert.That(before, Is.EqualTo(220), "one passive tick since the limit break spent it: 520 to 2,620, as replayed");
            Assert.That(writes.First(write => write.At > spent).At - spent, Is.EqualTo(3f).Within(0.05f), "the passive interval restarts at the spend");
            Assert.That(rows.Skip(effect - 8).Take(8).Select(row => (row["kind"], row["id"], row.GetValueOrDefault("p", "").Split(',').ElementAtOrDefault(3))),
                Is.All.EqualTo(("ac_self", "0x1F9", "0x3")), "the eight writes go out right before the ActionEffect");
            Assert.That(id, Is.Not.Zero);
            Assert.That(party, Has.Count.EqualTo(8));
            Assert.That(party.Where(member => !Protected(member)), Is.Empty, "the whole party holds a limit break status");
            Assert.That(duty.Game.World.Party.LimitBreak.FilledBars, Is.EqualTo(0), "the gauge is spent");
            Assert.That(duty.AbilityCount(FruP5PandoraScenario.PandorasBoxId), Is.EqualTo(1));
            Assert.That(duty.Deaths.Where(death => death.ActionId == FruP5PandoraScenario.PandorasBoxId), Is.Empty);
        });
    }

    public enum BoxFall { BeforeItGoesOut, OutUncovered, OutCovered }

    // Her fall in the last frame before the Box goes out, after its snapshot, clears with no hit. Once it is
    // out (the sim's call: no replayed pull fell then), a fall waits for its HP and deaths: uncovered, they
    // wipe the party first; under the tank's limit break, the HP is in before the clear.
    [TestCase(BoxFall.BeforeItGoesOut)]
    [TestCase(BoxFall.OutUncovered)]
    [TestCase(BoxFall.OutCovered)]
    public void AFallAfterTheBoxGoesOutWaitsForItsHpAndDeaths(BoxFall fall)
    {
        using var duty = StartAsMainTank();
        if (fall == BoxFall.OutCovered)
        {
            var id = TankLimitBreak3(PartyRole.MainTank);
            var cast = Natives.Data.Action(id)!.CastSeconds;
            duty.RunTo(PandorasBoxLandsAt - 4f - cast);
            Press(duty, id, PlayerActionStep.CastStarted, cast);
            duty.RunFor(cast);
            Press(duty, id, PlayerActionStep.Resolved, cast);
        }
        duty.RunTo(PandorasBoxLandsAt - 1f);
        duty.Game.GodMode = false;
        var combat = duty.Combat;
        // Force a fall to isolate the Box's pending HP confirmation from the normal HP floor.
        combat.BindBoss(combat.Boss!);
        var party = duty.Game.World.Party.ActiveMembers().ToList();
        List<string> Results() => ((TraceLog)(object)Plugin.Log).Lines.Where(line => line.Contains("] result at ")).ToList();
        if (fall == BoxFall.BeforeItGoesOut)
        {
            duty.RunUntil(() => duty.Now() + DutyHarness.FrameSeconds >= PandorasBoxLandsAt, 2f, "the last frame before the Box goes out");
            Assert.That(duty.AbilityCount(FruP5PandoraScenario.PandorasBoxId), Is.Zero);
            combat.DealBossDamage(combat.BossHp);
            duty.Frame();
            duty.RunFor(4f);
            Assert.Multiple(() =>
            {
                Assert.That(duty.Game.Status, Is.EqualTo(SessionStatus.Succeeded).Or.EqualTo(SessionStatus.CompletedWithMistake));
                Assert.That(duty.AbilityCount(FruP5PandoraScenario.PandorasBoxId), Is.Zero, "it never went out");
                Assert.That(BoxImpacts(duty), Is.Empty);
                Assert.That(duty.Deaths.Where(death => death.ActionId == FruP5PandoraScenario.PandorasBoxId), Is.Empty);
                Assert.That(duty.Starts, Is.EqualTo(1));
            });
            return;
        }

        duty.RunUntil(() => duty.AbilityCount(FruP5PandoraScenario.PandorasBoxId) == 1, 1.5f, "the Box's ActionEffect");
        var effectAt = At(duty.AbilityRows(FruP5PandoraScenario.PandorasBoxId).Single());
        var shown = party.ToDictionary(member => member, member => member.Proxy!.Health);
        duty.RunTo(effectAt + 1f);
        combat.DealBossDamage(combat.BossHp);
        duty.Frame();
        Assert.Multiple(() =>
        {
            Assert.That(combat.BossDefeated, Is.True);
            Assert.That(duty.Game.Status, Is.Not.AnyOf(SessionStatus.Succeeded, SessionStatus.CompletedWithMistake), "no clear while the Box is out");
            Assert.That(Results(), Is.Empty);
            Assert.That(BoxImpacts(duty), Is.Empty);
        });
        duty.RunFor(3f);
        Assert.That(At(BoxImpacts(duty).Single()) - effectAt,
            Is.EqualTo(FruP5PandoraScenario.BoxConfirmsAfterEffect).Within(DutyHarness.FrameSeconds + 0.001f), "its HP came in on time");
        if (fall == BoxFall.OutUncovered)
        {
            Assert.Multiple(() =>
            {
                Assert.That(duty.Deaths.Where(death => death.ActionId == FruP5PandoraScenario.PandorasBoxId).Select(death => death.Role),
                    Is.EquivalentTo(party.Select(member => ((ISimPartyMember)member).Role)));
                Assert.That(duty.Starts, Is.EqualTo(2), "the wipe restarts the stage");
                Assert.That(Results(), Has.Count.EqualTo(1).And.All.Contains("wiped: you died, restarting"));
            });
            return;
        }
        Assert.Multiple(() =>
        {
            Assert.That(duty.Game.Status, Is.EqualTo(SessionStatus.Succeeded).Or.EqualTo(SessionStatus.CompletedWithMistake));
            Assert.That(duty.Deaths.Where(death => death.ActionId == FruP5PandoraScenario.PandorasBoxId), Is.Empty);
            Assert.That(party.Where(member => member.Proxy!.Health >= shown[member]), Is.Empty, "each seat's HP came down");
            Assert.That(Results(), Has.Count.EqualTo(1).And.All.Contains(": cleared"));
            Assert.That(float.Parse(Results().Single().Split("at t=")[1].Split(':')[0], CultureInfo.InvariantCulture),
                Is.EqualTo(At(BoxImpacts(duty).Single())).Within(DutyHarness.FrameSeconds + 0.001f), "cleared as its HP came in");
            Assert.That(duty.Starts, Is.EqualTo(1));
        });
    }

    [Test]
    public void ACancelledTankLimitBreakKeepsTheGaugeAndGivesNothing()
    {
        using var duty = StartAsMainTank();
        var id = TankLimitBreak3(PartyRole.MainTank);
        var cast = Natives.Data.Action(id)!.CastSeconds;
        duty.RunTo(PandorasBoxLandsAt - 4f - cast);
        Press(duty, id, PlayerActionStep.CastStarted, cast);
        duty.RunFor(cast / 2f);
        Press(duty, id, PlayerActionStep.Interrupted, cast);
        duty.RunTo(PandorasBoxLandsAt - 1f);
        var gauge = duty.Game.World.Party.LimitBreak.FilledBars;
        var covered = duty.Game.World.Party.ActiveMembers().Where(Protected).ToList();
        duty.Game.GodMode = false;
        duty.RunFor(4f);

        Assert.Multiple(() =>
        {
            Assert.That(gauge, Is.EqualTo(3), "a cast that never resolved costs nothing");
            Assert.That(covered, Is.Empty);
            Assert.That(duty.Deaths.Where(death => death.ActionId == FruP5PandoraScenario.PandorasBoxId), Is.Not.Empty);
        });
    }

    [Test]
    public void TheLedgerSettlesATankLimitBreakWithoutThePresentationHandlers()
    {
        using var duty = StartAsMainTank();
        var id = TankLimitBreak3(PartyRole.MainTank);
        duty.RunTo(FruP5PandoraScenario.PandorasBoxAt + 1f);
        duty.Press(id, duty.Player);

        Assert.Multiple(() =>
        {
            Assert.That(duty.Game.World.Party.ActiveMembers().Where(member => !Protected(member)), Is.Empty);
            Assert.That(duty.Game.World.Party.LimitBreak.FilledBars, Is.Zero);
        });
    }

    [Test]
    public void ABotNeverPressesForAHumanTank()
    {
        using var duty = new DutyHarness(typeof(FruP5PandoraScenario), PartyRole.MainTank, debugBot: false);
        duty.Fake.UserActions.Enabled = true;
        duty.Game.GodMode = true;
        duty.Start();
        duty.RunFor(PandorasBoxLandsAt - 2f);

        Assert.That(duty.Game.World.Party.LimitBreak.FilledBars, Is.EqualTo(3), "the human presses their own");
    }

    [Test]
    public void ThePolarizingStrikesOfTheSecondRoundFollowItsThirdTowerSooner()
    {
        using var duty = new DutyHarness(typeof(FruP5PandoraScenario), PartyRole.CasterDps, debugBot: false);
        duty.Start();
        duty.KillAllBots();
        duty.Game.GodMode = true;
        duty.RunFor(FruP5PandoraScenario.FulgentAt[2] + 12f);

        static float At(Dictionary<string, string> row) => float.Parse(row["t"], CultureInfo.InvariantCulture);
        var strikes = duty.AbilityRows(ActionId.PolarizingStrikes).Select(At).ToList();
        var paths = duty.AbilityRows(ActionId.PolarizingPaths).Select(At).ToList();
        var thirdTower = FruP5PandoraScenario.ParadiseAt.Select(at => at + FruP5ParadiseRegainedState.TowerHitAt(2)).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(strikes, Has.Count.EqualTo(2));
            Assert.That(strikes[1], Is.GreaterThan(thirdTower[1]));
            Assert.That(strikes[0] - thirdTower[0] - (strikes[1] - thirdTower[1]), Is.EqualTo(FruP5PandoraScenario.SecondPolarizingEarlier).Within(0.05f));
            Assert.That(paths, Has.Count.EqualTo(6));
            Assert.That(paths[2], Is.LessThan(At(duty.AbilityRows(FruP5PandoraScenario.PandorasBoxId).Single())));
            Assert.That(paths[5], Is.LessThan(At(duty.AbilityRows(ActionId.FulgentBlade).ElementAt(2))));
        });
    }

    private const float CheckpointBoxLandsAt = FruP5PandoraScenario.BoxCheckpointAt + FruP5PandoraScenario.PandorasBoxSeconds;

    [Test]
    public void DepletingPandorasHpDoesNotSkipTheBoxCheckpoint()
    {
        using var duty = StartBoxCheckpoint(PartyRole.MainTank, debugBot: false, ai: null);
        var pandora = duty.Combat.Boss!;
        duty.Combat.DealBossDamage(uint.MaxValue);
        duty.Frame();
        Assert.That(duty.Game.Status, Is.EqualTo(SessionStatus.Running));
        Assert.That(pandora.Dead, Is.False);
        Assert.That(duty.Combat.BossHp, Is.EqualTo(1));
        duty.RunUntil(() => duty.Game.LastRun?.Issues.Any(issue => issue.Description.Contains("Pandora's Box")) == true,
            CheckpointBoxLandsAt + 3f, "the Box still decides the result");
        Assert.That(duty.Game.Status, Is.Not.EqualTo(SessionStatus.Succeeded));
    }

    private static DutyHarness StartBoxCheckpoint(PartyRole seat, bool debugBot = true, int? ai = 0, Action<FruPracticeResources>? resources = null)
    {
        var duty = new DutyHarness(typeof(FruP5PandorasBoxPracticeScenario), seat, debugBot) { SelectedAi = ai };
        resources?.Invoke(((FruP5PandorasBoxPracticeScenario)duty.Scenario).Resources);
        duty.Fake.UserActions.Enabled = true;
        duty.Start();
        return duty;
    }

    // The run's clock stops with its result, so it is waited on rather than a time.
    private static void RunToTheResult(DutyHarness duty)
        => duty.RunUntil(() => duty.Game.LastRun is { } run && (run.Status == SessionStatus.Succeeded || run.Issues.Count > 0),
            CheckpointBoxLandsAt + 3f, "the checkpoint's result");

    private static void AssertTheCheckpointEndedOnTheBox(DutyHarness duty, SimEnemy pandora)
    {
        Assert.That(((IDutyScenario)duty.Scenario).IsCheckpointPractice, Is.True);
        Assert.That(duty.Starts, Is.EqualTo(1), "it ends rather than restarting");
        Assert.That(duty.AbilityCount(FruP5PandoraScenario.PandorasBoxId), Is.EqualTo(1));
        Assert.That(duty.Enemies(BNpcBaseId.Pandora).Single(), Is.SameAs(pandora));
        Assert.That(pandora.Dead, Is.False, "the checkpoint is not a kill");
        Assert.That(duty.Fake.Timeline.Rows.Where(row => row["kind"] == "cast")
            .Select(row => row["id"]).Intersect(new[] { ActionId.FulgentBlade.ToString(), ActionId.ParadiseRegained.ToString() }), Is.Empty);
    }

    [Test]
    public void TheBoxCheckpointClearsAsTheBotTanksLimitBreakCoversTheParty()
    {
        using var duty = StartBoxCheckpoint(PartyRole.CasterDps);
        duty.RunTo(FruP5PandoraScenario.BoxCheckpointAt + 0.5f);
        var pandora = duty.Enemies(BNpcBaseId.Pandora).Single();
        Assert.That(duty.Game.World.Party.LimitBreak.FilledBars, Is.EqualTo(3), "the stage's refill at the Box");
        RunToTheResult(duty);

        Assert.Multiple(() =>
        {
            AssertTheCheckpointEndedOnTheBox(duty, pandora);
            Assert.That(duty.Deaths, Is.Empty);
            Assert.That(duty.Game.World.Party.LimitBreak.FilledBars, Is.Zero, "the gauge is spent");
            Assert.That(duty.Game.LastRun?.Status, Is.EqualTo(SessionStatus.Succeeded));
        });
    }

    [Test]
    public void TheBoxCheckpointClearsOnTheHumanTanksOwnLimitBreak()
    {
        using var duty = StartBoxCheckpoint(PartyRole.MainTank, debugBot: false);
        duty.Game.GodMode = true;
        var id = TankLimitBreak3(PartyRole.MainTank);
        var cast = Natives.Data.Action(id)!.CastSeconds;
        duty.RunTo(CheckpointBoxLandsAt - 4f - cast);
        var pandora = duty.Enemies(BNpcBaseId.Pandora).Single();
        Assert.That(duty.Game.World.Party.LimitBreak.FilledBars, Is.EqualTo(3), "no bot pressed it for the human");
        Press(duty, id, PlayerActionStep.CastStarted, cast);
        duty.RunFor(cast);
        Press(duty, id, PlayerActionStep.Resolved, cast);
        duty.RunTo(CheckpointBoxLandsAt - 1f);
        duty.Game.GodMode = false;
        RunToTheResult(duty);

        Assert.Multiple(() =>
        {
            AssertTheCheckpointEndedOnTheBox(duty, pandora);
            Assert.That(duty.Deaths.Where(death => death.ActionId == FruP5PandoraScenario.PandorasBoxId), Is.Empty);
            Assert.That(duty.Game.LastRun?.Status, Is.EqualTo(SessionStatus.Succeeded));
            Assert.That(float.Parse(((TraceLog)(object)Plugin.Log).Lines.Single(line => line.Contains("] result at ")).Split("at t=")[1].Split(':')[0],
                    CultureInfo.InvariantCulture) - At(BoxImpacts(duty).Single()),
                Is.EqualTo(1f).Within(DutyHarness.FrameSeconds + 0.001f), "cleared a second after the HP confirmation");
        });
    }

    // A starting gauge replaces the refill, so one bar leaves no tank limit break 3 for the Box.
    // Godmode spares the party, and the uncovered hit still fails the checkpoint.
    [TestCase(null, false)]
    [TestCase(null, true)]
    [TestCase(1f, false)]
    public void TheBoxCheckpointFailsWithoutATankLimitBreak(float? startingBars, bool godMode)
    {
        using var duty = StartBoxCheckpoint(PartyRole.CasterDps, ai: startingBars is null ? null : 0,
            resources: resources => resources.StartingLimitBreakBars = startingBars);
        duty.Game.GodMode = godMode;
        duty.RunTo(FruP5PandoraScenario.BoxCheckpointAt + 0.5f);
        var pandora = duty.Enemies(BNpcBaseId.Pandora).Single();
        Assert.That(duty.Game.World.Party.LimitBreak.FilledBars, startingBars is null ? Is.EqualTo(3) : Is.EqualTo(1));
        RunToTheResult(duty);

        Assert.Multiple(() =>
        {
            AssertTheCheckpointEndedOnTheBox(duty, pandora);
            Assert.That(duty.Game.LastRun!.Issues.Any(issue => issue.Description.Contains("Pandora's Box")), Is.True);
            Assert.That(duty.Game.Status, Is.Not.EqualTo(SessionStatus.Succeeded));
        });
    }

    [Test]
    public void TheBoxCheckpointChecksTankLimitBreakEvenWithGeneralMitigationChecksOff()
    {
        using var duty = StartBoxCheckpoint(PartyRole.CasterDps, ai: null);
        Plugin.Config.EnableTankMitigation = false;
        RunToTheResult(duty);
        Assert.That(duty.Game.LastRun!.Issues.Any(issue => issue.Description.Contains("Pandora's Box")), Is.True);
        Assert.That(duty.Game.Status, Is.Not.EqualTo(SessionStatus.Succeeded));
    }

    [Test]
    public void PandorasBoxKillsAPartyWithNoTankLimitBreak()
    {
        using var duty = new DutyHarness(typeof(FruP5PandoraScenario), PartyRole.CasterDps) { SelectedAi = null };
        duty.Fake.UserActions.Enabled = true;
        duty.Game.GodMode = true;
        duty.Start();
        HoldPandoraAtOneHp(duty);
        duty.RunFor(PandorasBoxLandsAt - 1f);
        duty.Game.GodMode = false;
        duty.RunFor(4f);

        Assert.That(duty.Deaths.Where(death => death.ActionId == FruP5PandoraScenario.PandorasBoxId), Is.Not.Empty);
    }
}
