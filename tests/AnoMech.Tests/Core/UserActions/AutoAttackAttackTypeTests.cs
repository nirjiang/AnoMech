using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Fru.P1Fatebreaker;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

// The damage type an auto-attack's one ActionEffect entry carries, which follows the job's weapon.
public class AutoAttackAttackTypeTests
{
    // Read off the 7.58 replays' player swings: job, the entry's attack type (low nibble of Param1).
    [TestCase(JobId.Paladin, 1)]
    [TestCase(JobId.Warrior, 1)]
    [TestCase(JobId.Dragoon, 2)]
    [TestCase(JobId.Bard, 2)]
    [TestCase(JobId.WhiteMage, 3)]
    [TestCase(JobId.Summoner, 3)]
    [TestCase(JobId.Scholar, 3)]
    [TestCase(JobId.Ninja, 1)]
    [TestCase(JobId.Machinist, 2)]
    [TestCase(JobId.DarkKnight, 1)]
    [TestCase(JobId.Astrologian, 1)]
    [TestCase(JobId.Samurai, 1)]
    [TestCase(JobId.RedMage, 2)]
    [TestCase(JobId.Dancer, 2)]
    [TestCase(JobId.Reaper, 1)]
    [TestCase(JobId.Sage, 3)]
    [TestCase(JobId.Viper, 1)]
    [TestCase(JobId.Pictomancer, 3)]
    public void AJobsSwingCarriesTheTypeItsWeaponWasSeenToDeal(JobId job, int expected)
    {
        using var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.MeleeDpsA, debugBot: false, job: (byte)job)
        {
            SelectedAi = null,
        };
        duty.Start();
        duty.KillAllBots();
        var combat = duty.Combat;
        var boss = combat.Boss!;
        duty.Player.SetPosition(boss.Position + 2f * Vector3.UnitZ);
        duty.Frame();

        var before = combat.BossHp;
        var actionId = job is JobId.Bard or JobId.Machinist ? AutoAttackHandler.ShotActionId : AutoAttackHandler.AttackActionId;
        var swing = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)boss.GameObjectId);
        duty.Fake.UserActions.Act(swing);
        AutoAttackHandler.Swing(swing, boss.GameObjectId, 0);

        var packet = ((FakeBattleChara)duty.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect;
        var damage = packet?.Targets?.Single().Effects?.Single(e => e.Type == 3);
        Assert.Multiple(() =>
        {
            Assert.That(damage?.Param1 & 0x0F, Is.EqualTo(expected), "the attack type");
            Assert.That(damage is { } hit && CombatStatsTests.RollsTo(hit.Value, DutyActions.AutoAttackHit, hit.Param0, CombatStats.Baseline), Is.True, "one roll of its flags");
            Assert.That(combat.BossHp, Is.EqualTo(before - damage?.Value));
            Assert.That(duty.AbilityCount(actionId), Is.EqualTo(1), "one swing, one packet");
            Assert.That(((FakeBattleChara)boss.Proxy!).LastEffectResult?.Health, Is.EqualTo(((FakeBattleChara)boss.Proxy!).Health), "and its one EffectResult");
        });
    }

    // Dancer's chakram is Attack, action 7, and still piercing.
    [Test]
    public void ADancersChakramKeepsAttackAndPiercing()
    {
        using var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.PhysRangedDps, debugBot: false, job: (byte)JobId.Dancer)
        {
            SelectedAi = null,
        };
        duty.Start();
        duty.KillAllBots();
        var boss = duty.Combat.Boss!;
        duty.Player.SetPosition(boss.Position + 10f * Vector3.UnitZ);
        duty.Frame();

        var swing = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, AutoAttackHandler.AttackActionId, (ulong)boss.GameObjectId);
        duty.Fake.UserActions.Act(swing);
        AutoAttackHandler.Swing(swing, boss.GameObjectId, 1);

        var packet = ((FakeBattleChara)duty.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect;
        Assert.Multiple(() =>
        {
            Assert.That(packet?.ActionId, Is.EqualTo(AutoAttackHandler.AttackActionId));
            Assert.That(packet?.Targets?.Single().Effects?.Single(e => e.Type == 3).Param1 & 0x0F, Is.EqualTo(2));
        });
    }

    // The Fragment of Fate is spawned friendly, and an ice-style crystal with HP of its own is not.
    [Test]
    public void AnAllyTheDutySpawnedIsNotSwungAtAndAHostileWithHpIs()
    {
        using var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.MeleeDpsA, debugBot: false, job: (byte)JobId.Samurai)
        {
            SelectedAi = null,
        };
        duty.Start();
        duty.KillAllBots();
        var world = duty.Game.World;
        var ally = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.FragmentOfFate, BNpcNameId.FragmentOfFate,
            Targetable: true, Placement: new Placement(new Vector3(8f, 0f, 0f), 0f), IsHostile: false))!;
        var crystal = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.CrystalOfLight, BNpcNameId.CrystalOfLight,
            Targetable: true, Placement: new Placement(new Vector3(-8f, 0f, 0f), 0f)))!;
        duty.Combat.AddTarget(crystal, 1_000);
        duty.Frame();

        Assert.Multiple(() =>
        {
            Assert.That(AutoAttackHandler.CanBeSwungAt(ally), Is.False);
            Assert.That(AutoAttackHandler.CanBeSwungAt(crystal), Is.True);
            Assert.That(AutoAttackHandler.CanBeSwungAt(duty.Combat.Boss!), Is.True);
        });
    }

    // What no replay showed is by weapon family, and a job with no family falls to slashing.
    [TestCase(JobId.Monk, 3)]
    [TestCase(JobId.BlackMage, 3)]
    [TestCase(JobId.Gunbreaker, 1)]
    [TestCase(JobId.Lancer, 2)]
    [TestCase(JobId.Adventurer, 1)]
    public void AJobNoReplayShowedTakesItsWeaponFamilysTypeOrSlashing(JobId job, int expected)
        => Assert.That(AutoAttackHandler.AttackTypeOf(job), Is.EqualTo((byte)expected));
}
