using System.Globalization;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Fru.P1Fatebreaker;
using AnoMech.Scenarios.Fru.P2Usurper;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

public class FruP2UsurperScenarioTests
{
    private static List<Dictionary<string, string>> Abilities(SimTimeline timeline)
        => timeline.Rows.Where(row => row["kind"] == "ability").ToList();

    private static int Count(IEnumerable<Dictionary<string, string>> rows, uint actionId)
        => rows.Count(row => row["id"] == actionId.ToString());

    // The rim slots Mirror, Mirror's mirrors were switched to `flags` in.
    private static List<string> MirrorSlots(SimTimeline timeline, uint flags)
        => timeline.Rows.Where(row => row["kind"] == "map_effect" && row["detail"].EndsWith($"flags=0x{flags:X}")
                                      && byte.Parse(row["id"]) - MapEffect.FirstMirror is >= 0 and < 8)
            .Select(row => row["id"]).ToList();

    [TestCase(11)]
    [TestCase(22)]
    [TestCase(33)]
    [TestCase(44)]
    [TestCase(55)]
    public void TheJpStratClearsTheWholePhaseOnOneUsurper(int seed)
    {
        SimTimeline? timeline = null;
        var run = ScenarioRun.Execute(typeof(FruP2UsurperScenario), 0, seed, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.CasterDps,
            Probe = _ => timeline ??= ((FakeBattleCharas)Natives.BattleCharas).Timeline,
        });
        Assert.That(run.Passed, Is.True, run.ToString);

        var abilities = Abilities(timeline!);
        var order = abilities.Select(row => row["id"]).ToList();
        uint[] expected =
        [
            ActionId.QuadrupleSlapFirst, ActionId.QuadrupleSlapSecond, ActionId.DiamondDust, ActionId.HallowedRay,
            ActionId.ReflectedScytheKick, ActionId.ReflectedScytheKickCast, ActionId.LightRampant, ActionId.AbsoluteZero,
        ];
        var firsts = expected.Select(id => order.IndexOf(id.ToString())).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(firsts, Has.None.EqualTo(-1), "an action never went out");
            Assert.That(firsts, Is.Ordered, "out of order");
            Assert.That(Count(abilities, ActionId.ReflectedScytheKickCast), Is.EqualTo(2));
            Assert.That(timeline!.Rows.Count(row => row["kind"] == "spawn" && row["id"] == BNpcBaseId.UsurperP2.ToString()), Is.EqualTo(1));
            var white = MirrorSlots(timeline, MapEffect.WhiteMirrorShow);
            var reds = MirrorSlots(timeline, MapEffect.RedMirrorShow);
            Assert.That(white, Has.Count.EqualTo(1), "the white mirror is drawn once");
            Assert.That(reds, Has.Count.EqualTo(2).And.Not.Contains(white.FirstOrDefault()), "two red mirrors beside it");
            Assert.That((byte.Parse(reds[1]) - byte.Parse(reds[0]) + 8) % 8, Is.AnyOf(2, 6), "the red mirrors a quarter turn apart");
            Assert.That(MirrorSlots(timeline, MapEffect.MirrorHide), Is.EquivalentTo(white.Concat(reds)), "every mirror is taken away");
            Assert.That(Spawned(timeline, BNpcBaseId.CrystalOfLight), Is.EqualTo(4));
            Assert.That(Spawned(timeline, BNpcBaseId.CrystalOfDarkness), Is.EqualTo(4));
            Assert.That(Spawned(timeline, BNpcBaseId.IceVeil), Is.EqualTo(1));
            Assert.That(Count(abilities, ActionId.SinboundBlizzard), Is.GreaterThan(0), "the crystals attack");
            Assert.That(Count(abilities, ActionId.EndlessIceAge), Is.Zero, "the Ice Veil fell before its cast ended");
        });
    }

    [TestCase(null, false)]
    [TestCase(10.4f, true)]
    [TestCase(15.5f, true)]
    [TestCase(17f, false)]
    public void TheSecondSlapLocksItsTargetWhenTheCastStarts(float? provokeAt, bool swaps)
    {
        using var duty = new DutyHarness(typeof(FruP2UsurperScenario), PartyRole.OffTank, debugBot: false);
        duty.Start();
        duty.PlaceAll(0f, 5f);
        var mainTank = duty.Member(PartyRole.MainTank);
        var offTank = duty.Player;
        var boss = duty.Combat.Boss!;

        if (provokeAt is { } time)
        {
            duty.RunTo(time);
            duty.Press(FruP1Enmity.ProvokeActionId, boss);
        }
        duty.RunTo(20.5f);

        var first = duty.AbilityRows(ActionId.QuadrupleSlapFirst).Single();
        var second = duty.AbilityRows(ActionId.QuadrupleSlapSecond).Single();
        var secondCast = duty.Fake.Timeline.Rows.Single(row => row["kind"] == "cast" && row["id"] == ActionId.QuadrupleSlapSecond.ToString());
        var expected = swaps ? offTank : mainTank;
        Assert.Multiple(() =>
        {
            Assert.That(first["targets"], Is.EqualTo(DutyHarness.Id(mainTank)));
            Assert.That(secondCast["target"], Is.EqualTo(DutyHarness.Id(expected)));
            Assert.That(second["targets"], Is.EqualTo(DutyHarness.Id(expected)));
            Assert.That(duty.AbilityCount(FruP1Enmity.ProvokeActionId), Is.Zero, "the player's own client animates their press");
            if (swaps)
            {
                var impact = duty.Fake.Timeline.Rows.Single(row => row["kind"] == "impact" && row["id"] == ActionId.QuadrupleSlapSecond.ToString());
                var impactDelay = float.Parse(impact["t"], CultureInfo.InvariantCulture) - float.Parse(second["t"], CultureInfo.InvariantCulture);
                Assert.That(impact["target"], Is.EqualTo(DutyHarness.Id(offTank)));
                Assert.That(impactDelay, Is.InRange(0.704f, 0.862f));
                Assert.That(duty.Combat.Hp(offTank), Is.LessThan(duty.Combat.MaxHp(offTank)!.Value));
            }
        });
    }

    [Test]
    public void TheAiOffTankUsesProvokeBetweenTheTwoRecordedSlapWindows()
    {
        using var duty = new DutyHarness(typeof(FruP2UsurperScenario), PartyRole.MainTank, debugBot: false);
        duty.Start();
        duty.PlaceAll(0f, 5f);
        duty.RunTo(20.5f);

        Dictionary<string, string> Row(string kind, uint id) => duty.Fake.Timeline.Rows.Single(row => row["kind"] == kind && row["id"] == id.ToString());
        static float Time(Dictionary<string, string> row) => float.Parse(row["t"], CultureInfo.InvariantCulture);
        var firstCast = Row("cast", ActionId.QuadrupleSlapFirst);
        var first = Row("ability", ActionId.QuadrupleSlapFirst);
        var firstImpact = Row("impact", ActionId.QuadrupleSlapFirst);
        var provoke = Row("ability", FruP1Enmity.ProvokeActionId);
        var secondCast = Row("cast", ActionId.QuadrupleSlapSecond);
        var second = Row("ability", ActionId.QuadrupleSlapSecond);
        var offTank = duty.Member(PartyRole.OffTank);
        Assert.Multiple(() =>
        {
            Assert.That(Time(first) - Time(firstCast), Is.InRange(4.885f, 5.053f));
            Assert.That(Time(firstImpact) - Time(first), Is.InRange(0.694f, 0.884f));
            Assert.That(Time(second) - Time(secondCast), Is.InRange(2.383f, 2.557f));
            Assert.That(Time(provoke), Is.GreaterThan(Time(first)).And.LessThan(Time(secondCast)));
            Assert.That(provoke["actor"], Is.EqualTo(DutyHarness.Id(offTank)));
            Assert.That(second["targets"], Is.EqualTo(DutyHarness.Id(offTank)));
            Assert.That(duty.Combat.Hp(offTank), Is.LessThan(duty.Combat.MaxHp(offTank)!.Value));
        });
    }

    [Test]
    public void HallowedRayUsesTheRecordedUsurperMarkerAndCastPackets()
    {
        using var duty = new DutyHarness(typeof(FruP2UsurperScenario));
        duty.Start(seed: 11);
        duty.RunTo(85f);

        var actor = DutyHarness.Id(duty.Combat.Boss!);
        var rows = duty.Fake.Timeline.Rows;
        var marker = rows.Single(row => (row["kind"] is "ac" or "ac_self") && row["id"] == "0x22"
            && row["p"].StartsWith($"0x{LockonId.HallowedRay:X},", StringComparison.Ordinal));
        var cast = rows.Single(row => row["kind"] == "cast" && row["id"] == ActionId.HallowedRayCast.ToString());
        var barRelease = duty.AbilityRows(ActionId.HallowedRayCast).Single();
        var markedId = Convert.ToUInt32(marker["p"].Split(',')[1], 16).ToString("X8");
        static float Time(Dictionary<string, string> row) => float.Parse(row["t"], CultureInfo.InvariantCulture);

        Assert.Multiple(() =>
        {
            Assert.That(marker["actor"], Is.EqualTo(actor));
            Assert.That(duty.Game.World.Party.AllMembers().Select(DutyHarness.Id), Does.Contain(markedId));
            Assert.That(Time(cast) - Time(marker), Is.InRange(0f, 0.155f));
            Assert.That(cast["actor"], Is.EqualTo(actor));
            Assert.That(cast["target"], Is.EqualTo(actor));
            Assert.That(cast["detail"], Does.StartWith("cast=4.70s"));
            Assert.That(Time(barRelease) - Time(cast), Is.InRange(4.925f, 5.072f));
            Assert.That(barRelease["actor"], Is.EqualTo(actor));
            Assert.That(barRelease["target"], Is.EqualTo(actor));
            Assert.That(barRelease["targets"], Is.EqualTo(actor));
            Assert.That(barRelease["anim_lock"], Is.EqualTo("0.40"));
        });
    }

    [Test]
    public void HallowedRayBeamUsesTheBossForAnimationAndReportsItsPlayerHits()
    {
        using var duty = new DutyHarness(typeof(FruP2UsurperScenario));
        duty.Start(seed: 11);
        duty.RunTo(85f);

        var actor = DutyHarness.Id(duty.Combat.Boss!);
        var barRelease = duty.AbilityRows(ActionId.HallowedRayCast).Single();
        var beam = duty.AbilityRows(ActionId.HallowedRay).Single();
        var impact = duty.Fake.Timeline.Rows.Single(row => row["kind"] == "impact" && row["id"] == ActionId.HallowedRay.ToString());
        static float Time(Dictionary<string, string> row) => float.Parse(row["t"], CultureInfo.InvariantCulture);
        var party = duty.Game.World.Party.AllMembers().Select(DutyHarness.Id);

        Assert.Multiple(() =>
        {
            Assert.That(beam["actor"], Is.EqualTo(actor));
            Assert.That(beam["target"], Is.EqualTo(actor));
            Assert.That(beam["targets"].Split(' '), Is.EquivalentTo(party));
            Assert.That(beam["anim_lock"], Is.EqualTo("3.10"));
            Assert.That(beam["damage_type"], Is.EqualTo("0x75"));
            Assert.That(Time(beam) - Time(barRelease), Is.InRange(0.402f, 0.723f));
            Assert.That(Time(impact) - Time(beam), Is.InRange(0.827f, 1.197f));
        });
    }

    private static int Spawned(SimTimeline timeline, uint baseId)
        => timeline.Rows.Count(row => row["kind"] == "spawn" && row["id"] == baseId.ToString());

    [Test]
    public void EachCrystalIsATargetWithItsOwnHpAndTheIceVeilTakesNothingWhileACrystalOfLightStands()
    {
        var observed = false;
        var run = ScenarioRun.Execute(typeof(FruP2UsurperScenario), 0, 3, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.CasterDps,
            StopAt = FruP2UsurperState.CrystalsOpenAt + 1f,
            Probe = p =>
            {
                if (!p.Crossed(FruP2UsurperState.CrystalsOpenAt + 0.2f)) return;
                var combat = p.World.Combat!;
                var enemies = p.World.Children.OfType<SimEnemy>().ToList();
                var lights = enemies.Where(e => e.BNpcBaseId == BNpcBaseId.CrystalOfLight).ToList();
                var dark = enemies.First(e => e.BNpcBaseId == BNpcBaseId.CrystalOfDarkness);
                var veil = enemies.Single(e => e.BNpcBaseId == BNpcBaseId.IceVeil);
                var caster = p.Member(PartyRole.CasterDps)!;
                var attack = DutyActions.Of(DutyCombat.JobOf(caster)!.Value).First(a => a.Kind == DutyActionKind.Damage);
                var (first, second) = (combat.TargetHp(lights[0])!.Value, combat.TargetHp(lights[1])!.Value);
                combat.DealDamage(lights[0], 1_000);
                combat.DealDamage(veil, 1_000);
                Assert.Multiple(() =>
                {
                    Assert.That(lights, Has.Count.EqualTo(4));
                    Assert.That(combat.TargetHp(lights[0]), Is.EqualTo(first - 1_000));
                    Assert.That(combat.TargetHp(lights[1]), Is.EqualTo(second));
                    Assert.That(combat.TargetHp(dark), Is.EqualTo(FruP2UsurperScenario.DarkCrystalHp));
                    Assert.That(combat.TargetHp(veil), Is.EqualTo(FruP2UsurperScenario.IceVeilHp));
                    Assert.That(veil.HasStatus(StatusId.Invincibility), Is.True);
                    Assert.That(combat.Validate(caster, attack, (ulong)veil.GameObjectId), Is.EqualTo(DutyActionRefusal.Invulnerable));
                    Assert.That(combat.Validate(caster, attack, (ulong)lights[1].GameObjectId), Is.AnyOf(DutyActionRefusal.None, DutyActionRefusal.OnCooldown));
                    Assert.That(combat.Validate(caster, attack, (ulong)dark.GameObjectId), Is.AnyOf(DutyActionRefusal.None, DutyActionRefusal.OnCooldown));
                    Assert.That(combat.Validate(caster, attack, (ulong)combat.Boss!.GameObjectId), Is.EqualTo(DutyActionRefusal.Untargetable));
                });
                observed = true;
            },
        });
        Assert.That(run.Failure, Is.Null, run.ToString);
        Assert.That(observed, Is.True);
    }

    private static DutyHarness StartAtTheCrystals(JobId job, PartyRole seat)
    {
        var duty = new DutyHarness(typeof(FruP2UsurperScenario), seat, debugBot: false, job: (byte)job) { SelectedAi = null };
        duty.Game.GodMode = true;
        duty.Start();
        duty.RunTo(189f);
        duty.Combat.DealBossDamage(duty.Combat.BossHp);
        duty.RunTo(FruP2UsurperState.CrystalsOpenAt + 0.25f);
        return duty;
    }

    [Test]
    public void IceVeilCheckpointStartsWithTheChosenResourcesAndClearsOnTheVeil()
    {
        using var duty = new DutyHarness(typeof(FruP2CrystalPracticeScenario), PartyRole.MainTank, debugBot: false, job: (byte)JobId.Paladin)
        {
            SelectedAi = null,
        };
        var checkpoint = (FruP2CrystalPracticeScenario)duty.Scenario;
        checkpoint.Resources.StartingHpPercent = 45;
        checkpoint.Resources.StartingMpPercent = 30;
        checkpoint.Resources.StartingLimitBreakBars = 1.7f;
        checkpoint.Resources.StartingJobResourcesPercent = 45;
        checkpoint.Resources.RampartCooldownSeconds = 30;
        checkpoint.Resources.RampartRemainingSeconds = 12;
        duty.Game.GodMode = true;
        duty.Start();
        var ledger = duty.Combat;
        var rampart = DutyActions.Find(JobId.Paladin, DutyActions.Rampart)!;
        Assert.Multiple(() =>
        {
            Assert.That(ledger.Hp(duty.Player), Is.EqualTo(ledger.MaxHp(duty.Player) * 45 / 100));
            Assert.That(ledger.Mp(duty.Player), Is.EqualTo(ledger.Tuning.MaxMp * 30 / 100));
            Assert.That(ledger.Cooldown(duty.Player, rampart), Is.InRange(29.9f, 30f));
            Assert.That(duty.Fake.UserActions.AdjustedRecast, Is.EqualTo((DutyActions.Rampart, 30f, 1)));
            Assert.That(duty.Fake.UserActions.PracticeResources, Is.EqualTo((45f, 1)));
            Assert.That(duty.Player.HasStatus(1191), Is.True);
            Assert.That(duty.Game.World.Party.LimitBreak.Units, Is.EqualTo(17_000));
            Assert.That(duty.Game.ActiveScenario, Is.SameAs(checkpoint));
            Assert.That(checkpoint.IsCheckpointPractice, Is.True);
            Assert.That(duty.Enemies(BNpcBaseId.UsurperP2), Is.Empty);
        });

        duty.RunUntil(() => duty.Enemies(BNpcBaseId.IceVeil).Any(enemy => enemy.Targetable), 5f, "the checkpoint's Ice Veil opened to attacks");
        var veil = duty.Enemies(BNpcBaseId.IceVeil).Single();
        Assert.That(veil.HasStatus(StatusId.Invincibility), Is.True);
        foreach (var light in duty.Enemies(BNpcBaseId.CrystalOfLight).ToList()) ledger.DealDamage(light, uint.MaxValue);
        duty.RunUntil(() => !veil.HasStatus(StatusId.Invincibility), 1f, "the Ice Veil lost immunity");
        ledger.DealDamage(veil, uint.MaxValue);
        duty.RunUntil(() => duty.Game.LastRun?.Status == SessionStatus.Succeeded, 2f, "the Ice Veil checkpoint cleared");
        Assert.That(duty.Enemies(BNpcBaseId.OracleP3), Is.Empty);
    }

    [Test]
    public void IceVeilCheckpointReportsFailureWhenEndlessIceAgeFinishes()
    {
        using var duty = new DutyHarness(typeof(FruP2CrystalPracticeScenario), debugBot: false) { SelectedAi = null };
        duty.Game.GodMode = true;
        duty.Start();
        duty.RunUntil(() => duty.Game.LastRun?.Issues.Any(issue => issue.Description.Contains("Endless Ice Age")) == true,
            50f, "Endless Ice Age ended the checkpoint");

        Assert.That(duty.Game.LastRun?.Status, Is.Not.EqualTo(SessionStatus.Succeeded));
        Assert.That(duty.Enemies(BNpcBaseId.OracleP3), Is.Empty);
    }

    [TestCase(JobId.WhiteMage, 25859u, 0x75)]
    [TestCase(JobId.Reaper, AutoAttackHandler.AttackActionId, 0x71)]
    public void AnAttackOnTheSealedIceVeilReportsZeroAndDealsDamageAfterItOpens(JobId job, uint actionId, int packedAttackType)
    {
        using var duty = StartAtTheCrystals(job, job == JobId.WhiteMage ? PartyRole.RegenHealer : PartyRole.MeleeDpsA);
        var veil = duty.Enemies(BNpcBaseId.IceVeil).Single();
        var proxy = (FakeBattleChara)veil.Proxy!;
        var local = (FakeBattleChara)duty.Fake.BattleCharas.LocalPlayer;
        var startingHp = proxy.Health;
        duty.Player.SetPosition(veil.Position + 2f * Vector3.UnitZ);
        duty.Frame();

        void Hit(ushort sequence)
        {
            var swing = AutoAttackHandler.IsAutoAttack(actionId);
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)veil.GameObjectId)
            {
                SourceSequence = swing ? null : sequence,
                LocalEffectScheduled = true,
            };
            duty.Fake.UserActions.Act(press);
            if (swing) AutoAttackHandler.Swing(press, veil.GameObjectId, 0);
            else ActionEffectHandler.Send(press, ComboRole.None);
        }

        Assert.That(veil.HasStatus(StatusId.Invincibility), Is.True);
        Hit(79);
        var immuneEffect = local.LastLocalActionEffect?.Targets?.Single(t => t.Id == veil.GameObjectId);
        if (DutyActions.Find(job, actionId) is { } action)
        {
            var cooldown = duty.Combat.Cooldown(duty.Player, action);
            Assert.That(cooldown, Is.Positive);
            duty.RunFor(cooldown + 0.1f);
        }
        var immuneHp = duty.Combat.TargetHp(veil)!.Value;
        var immuneShownHp = proxy.Health;
        var immuneResult = proxy.LastEffectResult;

        foreach (var light in duty.Enemies(BNpcBaseId.CrystalOfLight).ToList())
            duty.Combat.DealDamage(light, FruP2UsurperScenario.LightCrystalHp);
        duty.RunUntil(() => !veil.HasStatus(StatusId.Invincibility), 1f, "the Ice Veil opened");
        Hit(80);
        var openEffect = local.LastLocalActionEffect?.Targets?.Single(t => t.Id == veil.GameObjectId);

        Assert.Multiple(() =>
        {
            Assert.That(immuneEffect?.Effects ?? [], Does.Contain(new ActionEffectEntry(0x03, 0, (byte)packedAttackType, 0, 0, 0, 0)));
            Assert.That(immuneHp, Is.EqualTo(FruP2UsurperScenario.IceVeilHp));
            Assert.That(immuneShownHp, Is.EqualTo(startingHp));
            Assert.That(immuneResult?.TargetIndex, Is.Zero);
            Assert.That(immuneResult?.Health, Is.EqualTo(startingHp));
            Assert.That(openEffect?.Effects?.Single(e => e.Type == 0x03).Value, Is.Positive);
            Assert.That(duty.Combat.TargetHp(veil), Is.LessThan(immuneHp));
        });
    }

    [Test]
    public void OutOfRangeOrUntargetableVeilDoesNotReportAnImmuneHit()
    {
        using var duty = StartAtTheCrystals(JobId.Reaper, PartyRole.MeleeDpsA);
        var veil = duty.Enemies(BNpcBaseId.IceVeil).Single();
        var proxy = (FakeBattleChara)veil.Proxy!;
        var swing = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, AutoAttackHandler.AttackActionId,
            (ulong)veil.GameObjectId) { LocalEffectScheduled = true };

        duty.Player.SetPosition(veil.Position + 15f * Vector3.UnitZ);
        duty.Frame();
        duty.Fake.UserActions.Act(swing);
        Assert.That(swing.DamageHits, Is.Null, "out of swing range");

        duty.Player.SetPosition(veil.Position + Vector3.UnitZ);
        veil.SetTargetable(false);
        duty.Frame();
        duty.Fake.UserActions.Act(swing);
        Assert.That(swing.DamageHits, Is.Null, "untargetable even when in range");
        Assert.That(proxy.LastEffectResult, Is.Null);
    }

    [Test]
    public void APlayersAreaAttackReportsBothTheImmuneVeilAndTheDamagedLightCrystal()
    {
        const uint finishingMove = 36984;
        using var duty = StartAtTheCrystals(JobId.Dancer, PartyRole.PhysRangedDps);
        var veil = duty.Enemies(BNpcBaseId.IceVeil).Single();
        var lights = duty.Enemies(BNpcBaseId.CrystalOfLight).ToList();
        var light = lights[0];
        // Isolate the hit list from other crystal confirms so the two indices can be checked.
        foreach (var dark in duty.Enemies(BNpcBaseId.CrystalOfDarkness).ToList())
            duty.Combat.DealDamage(dark, FruP2UsurperScenario.DarkCrystalHp);
        foreach (var outside in lights.Skip(1))
            outside.SetTargetable(false);
        duty.Player.SetPosition(Vector3.Lerp(veil.Position, light.Position, 0.5f));
        duty.Frame();

        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, finishingMove, (ulong)duty.Player.GameObjectId)
        {
            SourceSequence = 81,
            LocalEffectScheduled = true,
        };
        duty.Fake.UserActions.Act(press);
        ActionEffectHandler.Send(press, ComboRole.None);
        var packet = ((FakeBattleChara)duty.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect;
        var targets = packet?.Targets?.ToList() ?? [];
        var veilIndex = targets.FindIndex(t => t.Id == veil.GameObjectId);
        var lightIndex = targets.FindIndex(t => t.Id == light.GameObjectId);
        var lightResultAtRelease = ((FakeBattleChara)light.Proxy!).LastEffectResult;
        duty.RunFor(2f);
        var veilResult = ((FakeBattleChara)veil.Proxy!).LastEffectResult;
        var lightResult = lightResultAtRelease ?? ((FakeBattleChara)light.Proxy!).LastEffectResult;

        Assert.Multiple(() =>
        {
            Assert.That(veilIndex, Is.GreaterThanOrEqualTo(0), "the immune target is still listed");
            if (veilIndex >= 0)
                Assert.That(targets[veilIndex].Effects?.Single(e => e.Type == 0x03).Value, Is.Zero);
            Assert.That(lightIndex, Is.GreaterThanOrEqualTo(0));
            if (lightIndex >= 0)
                Assert.That(targets[lightIndex].Effects?.Single(e => e.Type == 0x03).Value, Is.Positive);
            Assert.That(duty.Combat.TargetHp(veil), Is.EqualTo(FruP2UsurperScenario.IceVeilHp));
            Assert.That(duty.Combat.TargetHp(light), Is.LessThan(FruP2UsurperScenario.LightCrystalHp));
            Assert.That(veilResult?.Sequence, Is.EqualTo(lightResult?.Sequence));
            Assert.That(veilResult?.TargetIndex, Is.EqualTo(veilIndex));
            Assert.That(lightResult?.TargetIndex, Is.EqualTo(lightIndex));
        });
    }

    // No one attacks: the bots are down and the human presses nothing.
    [Test]
    public void EndlessIceAgeEndsARunThatLeavesTheIceVeilStanding()
    {
        using var duty = new DutyHarness(typeof(FruP2UsurperScenario), PartyRole.CasterDps, debugBot: false) { SelectedAi = null };
        duty.Game.GodMode = true;
        duty.Start();
        duty.RunTo(189f);
        duty.Combat.DealBossDamage(duty.Combat.BossHp);
        Assert.That(duty.Combat.BossHp, Is.EqualTo(1u));
        Assert.That(duty.Game.Status, Is.Not.EqualTo(SessionStatus.Succeeded));
        duty.RunTo(FruP2UsurperState.SwellingFrostAt + 2f);
        Assert.That(duty.Player.HasStatus(StatusId.SwellingFrostFreeze), Is.True);
        duty.Game.GodMode = false;
        duty.KillAllBots();
        duty.Game.GodMode = true;
        duty.RunTo(FruP2UsurperState.EndlessIceAgeAt + FruP2UsurperState.EndlessIceAgeSeconds + 2f);
        var veil = duty.Enemies(BNpcBaseId.IceVeil).Single();
        Assert.Multiple(() =>
        {
            Assert.That(veil.Dead, Is.False);
            Assert.That(duty.Combat.TargetHp(veil), Is.EqualTo(FruP2UsurperScenario.IceVeilHp), "Icecrusher does nothing to an invulnerable veil");
            Assert.That(duty.AbilityCount(ActionId.EndlessIceAge), Is.EqualTo(1));
            Assert.That(duty.Game.LastRun!.Issues.Any(issue => issue.Description.Contains("Endless Ice Age")), Is.True);
            Assert.That(duty.Game.Status, Is.Not.EqualTo(SessionStatus.Succeeded).And.Not.EqualTo(SessionStatus.CompletedWithMistake));
            Assert.That(duty.Starts, Is.EqualTo(1));
        });
    }

    // The player stands among their group where they and a bot are in each other's cones: the bots
    // move so no cone takes in anyone but its bait.
    [TestCase(7)]
    [TestCase(8)]
    public void BotsMoveOffConesAPlayerOutOfPlaceWouldShareWithThem(int seed)
    {
        var takeovers = new List<Takeover>();
        var run = ScenarioRun.Execute(typeof(FruP2UsurperScenario), 0, seed, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.MeleeDpsA,
            Takeovers = takeovers,
            // The player stays where they were put.
            StopAt = FruP2UsurperState.FirstConesAt + 2f,
            Probe = p =>
            {
                if (!p.Crossed(FruP2UsurperState.FirstConesAt - 2.5f)) return;
                // 55° round the Usurper from her outward line, where MeleeDpsB's own spot is 45°.
                var boss = p.World.Combat!.Boss!.Position;
                var outward = Vector3.Normalize(boss);
                var right = new Vector3(-outward.Z, 0, outward.X);
                var angle = 55f * MathF.PI / 180f;
                var spot = boss + (outward * MathF.Cos(angle) + right * MathF.Sin(angle)) * 2.5f;
                takeovers.Add(new Takeover(FruP2UsurperState.FirstConesAt - 2f, new Vector2(spot.X, spot.Z)));
            },
        });
        Assert.That(takeovers, Has.Count.EqualTo(1));
        Assert.That(run.Passed, Is.True, run.ToString);
    }

    [Test]
    public void TheLedgerAndUsurperCarryIntoLightRampant()
    {
        DutyCombat? before = null;
        SimEnemy? usurper = null;
        var checkedAfter = false;
        var run = ScenarioRun.Execute(typeof(FruP2UsurperScenario), 0, 5, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.CasterDps,
            Probe = p =>
            {
                if (p.Crossed(20f))
                {
                    before = p.World.Combat;
                    usurper = before!.Boss;
                }
                if (p.Crossed(FruP2UsurperState.LightRampantAt + 20f))
                {
                    Assert.That(p.World.Combat, Is.SameAs(before));
                    Assert.That(p.World.Combat!.Boss, Is.SameAs(usurper));
                    Assert.That(p.World.Children.OfType<SimEnemy>().Count(e => e.BNpcBaseId == BNpcBaseId.UsurperP2), Is.EqualTo(1));
                    checkedAfter = true;
                }
            },
        });
        Assert.That(run.Failure, Is.Null, run.ToString);
        Assert.That(checkedAfter, Is.True);
    }
}
