using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Fru.P1Fatebreaker;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

public class DutyLimitBreakTests
{
    [TestCase(1, 200u, 8_000u)]
    [TestCase(2, 201u, 18_000u)]
    [TestCase(3, 4242u, 30_000u)]
    public void MeleeLimitBreakSettlesOnceAndUsesTheLimitBreakDamageType(int bars, uint id, uint damage)
    {
        using var duty = Start(JobId.Dragoon, PartyRole.MeleeDpsA, bars);
        var boss = duty.Combat.Boss!;
        var hp = duty.Combat.BossHp;

        Release(duty, id, boss, PlayerActionStep.CastStarted);
        Release(duty, id, boss, PlayerActionStep.Interrupted);
        Assert.Multiple(() =>
        {
            Assert.That(duty.Combat.BossHp, Is.EqualTo(hp));
            Assert.That(duty.Game.World.Party.LimitBreak.FilledBars, Is.EqualTo(bars));
        });

        Release(duty, id, boss);
        var packet = ((FakeBattleChara)duty.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect;
        var hit = packet?.Targets?.Single().Effects?.Single(e => e.Type == 3);
        Assert.Multiple(() =>
        {
            Assert.That(duty.Game.World.Party.LimitBreak.FilledBars, Is.Zero);
            Assert.That(duty.Combat.BossHp, Is.EqualTo(hp - damage));
            Assert.That(hit?.Param1, Is.EqualTo(0x78));
            Assert.That(hit?.Value, Is.EqualTo(damage));
            Assert.That(packet?.SourceSequence, Is.EqualTo(81));
            Assert.That(((FakeBattleChara)boss.Proxy!).LastEffectResult?.Health, Is.EqualTo(boss.Proxy!.Health));
        });

        Release(duty, id, boss);
        Assert.That(duty.Combat.BossHp, Is.EqualTo(hp - damage), "another resolved press has no gauge");
    }

    [TestCase(2, 4242u, 2f, "insufficient bars")]
    [TestCase(3, 202u, 2f, "another job's LB3")]
    [TestCase(3, 4242u, 40f, "out of range")]
    public void RejectedMeleeLimitBreakKeepsTheGauge(int bars, uint id, float distance, string reason)
    {
        using var duty = Start(JobId.Dragoon, PartyRole.MeleeDpsA, bars);
        var boss = duty.Combat.Boss!;
        duty.Player.SetPosition(boss.Position + distance * Vector3.UnitZ);
        duty.Player.Tick(DutyHarness.FrameSeconds);
        var hp = duty.Combat.BossHp;
        Release(duty, id, boss);
        Assert.Multiple(() =>
        {
            Assert.That(duty.Game.World.Party.LimitBreak.FilledBars, Is.EqualTo(bars), reason);
            Assert.That(duty.Combat.BossHp, Is.EqualTo(hp), reason);
        });
    }

    [Test]
    public void RangedLimitBreakHitsTheAimedLine()
    {
        using var duty = Start(JobId.Bard, PartyRole.PhysRangedDps, 3);
        var boss = duty.Combat.Boss!;
        var hp = duty.Combat.BossHp;
        var inLine = SpawnCrystal(duty, boss.Position - 3f * Vector3.UnitZ);
        var beside = SpawnCrystal(duty, boss.Position + 12f * Vector3.UnitX);

        Release(duty, 4244, boss);

        Assert.Multiple(() =>
        {
            Assert.That(duty.Combat.BossHp, Is.EqualTo(hp - 18_000));
            Assert.That(duty.Combat.TargetHp(inLine), Is.EqualTo(2_000));
            Assert.That(duty.Combat.TargetHp(beside), Is.EqualTo(20_000));
            Assert.That(duty.Game.World.Party.LimitBreak.FilledBars, Is.Zero);
        });
    }

    [Test]
    public void CasterLimitBreakUsesAValidGroundAimAndCanMiss()
    {
        using var duty = Start(JobId.BlackMage, PartyRole.CasterDps, 2);
        var world = duty.Game.World;
        var boss = duty.Combat.Boss!;
        var hp = duty.Combat.BossHp;

        Release(duty, 204, duty.Player);
        Release(duty, 204, duty.Player, ground: world.Coordinates.ToGlobal(boss.Position + 40f * Vector3.UnitX));
        Assert.That(world.Party.LimitBreak.FilledBars, Is.EqualTo(2));

        var impact = world.Coordinates.ToGlobal(boss.Position);
        Release(duty, 204, duty.Player, ground: impact);
        var packet = ((FakeBattleChara)duty.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect;
        Assert.Multiple(() =>
        {
            Assert.That(packet?.Position, Is.EqualTo(impact));
            Assert.That(packet?.AnimationTarget, Is.Null);
            Assert.That(duty.Combat.BossHp, Is.EqualTo(hp - 11_000));
            Assert.That(world.Party.LimitBreak.FilledBars, Is.Zero);
        });

        world.Party.LimitBreak.Set(1f);
        Release(duty, 203, duty.Player, ground: world.Coordinates.ToGlobal(boss.Position + 20f * Vector3.UnitX));
        Assert.Multiple(() =>
        {
            Assert.That(duty.Combat.BossHp, Is.EqualTo(hp - 11_000));
            Assert.That(world.Party.LimitBreak.FilledBars, Is.Zero, "an in range circle that hits nothing still spends");
        });
    }

    [TestCase(1, (ushort)194, 0.8f)]
    [TestCase(2, (ushort)195, 0.6f)]
    public void TankLimitBreakReducesPartyDamageAtItsOwnLevel(int bars, ushort status, float damageTaken)
    {
        using var duty = Start(JobId.Paladin, PartyRole.MainTank, bars);
        var ally = duty.Member(PartyRole.RegenHealer);
        ally.SetPosition(duty.Player.Position);
        duty.Frame();
        Release(duty, LimitBreakHandler.ActionId((uint)JobId.Paladin, bars), duty.Player);
        Assert.That(ally.HasStatus(status), Is.True);
        Assert.That(Mitigation.TakenFraction(ally.ActiveStatusSnapshot.Select(s => s.StatusId), DamageKind.Magic),
            Is.EqualTo(damageTaken).Within(0.0001f));
        Assert.That(duty.Game.World.Party.LimitBreak.FilledBars, Is.Zero);
    }

    [TestCase(1, 25u)]
    [TestCase(2, 60u)]
    [TestCase(3, 100u)]
    public void HealerLimitBreakHealsInRangeAndOnlyLevelThreeRevives(int bars, uint percent)
    {
        using var duty = Start(JobId.WhiteMage, PartyRole.RegenHealer, bars);
        var party = duty.Game.World.Party;
        var ally = party.Get(PartyRole.MainTank)!;
        var fallen = party.Get(PartyRole.OffTank)!;
        var distant = party.Get(PartyRole.CasterDps)!;
        ally.SetPosition(duty.Player.Position);
        fallen.SetPosition(duty.Player.Position);
        duty.Frame();
        distant.SetPosition(duty.Player.Position + 90f * Vector3.UnitX);
        Assert.That(Vector3.Distance(distant.Position, duty.Player.Position), Is.GreaterThan(50f));
        duty.Combat.SetHp(ally, 1);
        duty.Combat.SetMp(ally, 50);
        duty.Combat.SetHp(distant, 1);
        duty.Combat.SetMp(fallen, 0);
        Assert.That(duty.Game.Kill((ISimPartyMember)fallen, "test KO"), Is.True);
        var id = LimitBreakHandler.ActionId((uint)JobId.WhiteMage, bars);

        Release(duty, id, duty.Player, PlayerActionStep.CastStarted);
        Release(duty, id, duty.Player, PlayerActionStep.Interrupted);
        Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(bars));
        Assert.That(fallen.Dead, Is.True);
        Release(duty, id, duty.Player);
        Assert.That(party.LimitBreak.FilledBars, Is.Zero);
        Assert.That(fallen.Dead, Is.True, "the raise follows the effect rather than the cast release");
        duty.Combat.Tick(1.25f, runBots: false);

        var maxHp = duty.Combat.MaxHp(ally)!.Value;
        Assert.Multiple(() =>
        {
            Assert.That(party.LimitBreak.FilledBars, Is.Zero);
            Assert.That(duty.Combat.Hp(ally), Is.EqualTo(Math.Min(maxHp, 1 + maxHp * percent / 100)));
            Assert.That(duty.Combat.Mp(ally), Is.EqualTo(50));
            Assert.That(duty.Combat.Hp(distant), Is.EqualTo(1));
            Assert.That(fallen.Dead, Is.EqualTo(bars < 3));
            Assert.That(duty.Combat.Hp(fallen), Is.EqualTo(bars == 3 ? duty.Combat.MaxHp(fallen) : 0));
            Assert.That(duty.Combat.Mp(fallen), Is.EqualTo(bars == 3 ? duty.Combat.Tuning.MaxMp : 0));
        });
    }

    [Test]
    public void AnExpiredRaiseCannotBeAcceptedAndPreservesTheNextOffer()
    {
        using var duty = Start(JobId.WhiteMage, PartyRole.RegenHealer, 0);
        var ally = duty.Member(PartyRole.OffTank);
        ally.SetPosition(duty.Player.Position);
        Assert.That(duty.Game.Kill((ISimPartyMember)ally, "test KO"), Is.True);
        Release(duty, DutyActions.Raise, ally);
        var expired = duty.Combat.OfferFor(ally)!.Value;
        ally.Tick(60.1f);
        Assert.That(duty.Combat.AnswerRaise(ally, expired.Id, accept: true), Is.False);
        Assert.That(ally.Dead, Is.True);
        duty.Combat.Tick(2.5f, runBots: false);
        Release(duty, DutyActions.Raise, ally);
        var pending = duty.Combat.OfferFor(ally)!.Value;
        Assert.That(duty.Combat.AnswerRaise(ally, expired.Id, accept: true), Is.False);
        Assert.That(duty.Combat.AnswerRaise(ally, pending.Id, accept: true), Is.True);
        Assert.That(ally.HasStatus(43), Is.True);
        Assert.That(duty.Game.Kill((ISimPartyMember)ally, "test repeated KO"), Is.True);
        duty.Combat.Tick(2.5f, runBots: false);
        Release(duty, DutyActions.Raise, ally);
        Assert.That(duty.Combat.AnswerRaise(ally, duty.Combat.OfferFor(ally)!.Value.Id, accept: true), Is.True);
        Assert.That(ally.HasStatus(44), Is.True);
    }

    [Test]
    public void RegenTicksInTheLedgerAndDoesNotSurviveTheTargetsDeath()
    {
        using var duty = Start(JobId.WhiteMage, PartyRole.RegenHealer, 0);
        var ally = duty.Member(PartyRole.OffTank);
        ally.SetPosition(duty.Player.Position);
        duty.Combat.SetHp(ally, 10_000);
        Release(duty, DutyActions.Regen, ally);
        Assert.That(duty.Combat.Hp(ally), Is.EqualTo(10_000));
        Assert.That(ally.FindStatus(158, duty.Player.GameObjectId), Is.Not.Null);
        duty.Combat.Tick(3f, runBots: false);
        var pulse = duty.Combat.Hp(ally)!.Value - 10_000;
        Assert.Multiple(() =>
        {
            Assert.That(DutyHealRollTests.PulsesTo(pulse, 18_750, CombatStats.Baseline), Is.True, "one pulse, rolled");
            Assert.That(duty.Fake.Timeline.Rows.Where(row => row["kind"] == "ac" && row["id"] == "0x604" && row["actor"] == DutyHarness.Id(ally))
                .Select(row => Convert.ToUInt32(row["p"].Split(',')[1], 16)), Is.EqualTo(new[] { pulse }), "shown as the ledger took it");
        });
        Assert.That(duty.Game.Kill((ISimPartyMember)ally, "test KO"), Is.True);
        Release(duty, DutyActions.Raise, ally);
        Assert.That(duty.Combat.AnswerRaise(ally, duty.Combat.OfferFor(ally)!.Value.Id, accept: true), Is.True);
        duty.Combat.Tick(3f, runBots: false);
        Assert.That(duty.Combat.Hp(ally), Is.EqualTo(duty.Combat.MaxHp(ally) / 5));
    }

    private static DutyHarness Start(JobId job, PartyRole role, int bars)
    {
        var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), role, debugBot: false, job: (byte)job) { SelectedAi = null };
        duty.Start();
        duty.Player.SetPosition(duty.Combat.Boss!.Position + 3f * Vector3.UnitZ);
        duty.Frame();
        duty.Game.World.Party.LimitBreak.Set(bars);
        return duty;
    }

    private static void Release(DutyHarness duty, uint id, SimCharacter target,
        PlayerActionStep step = PlayerActionStep.Resolved, Vector3? ground = null)
    {
        var action = new PlayerAction(step, ActionType.Action, id, (ulong)target.GameObjectId, GroundTarget: ground) { SourceSequence = 81 };
        IUserActionHandler limitBreak = new LimitBreakHandler();
        duty.Fake.UserActions.Act(action);
        if (step == PlayerActionStep.CastStarted) limitBreak.OnCastStart(action.ActionType, id);
        if (step != PlayerActionStep.Resolved) return;
        limitBreak.OnAction(action);
        ActionEffectHandler.Send(action, ComboRole.None);
    }

    private static SimEnemy SpawnCrystal(DutyHarness duty, Vector3 position)
    {
        var enemy = duty.Game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.CrystalOfLight, BNpcNameId.CrystalOfLight,
            Targetable: true, Placement: new Placement(position, 0f)))!;
        duty.Combat.AddTarget(enemy, 20_000);
        return enemy;
    }
}
