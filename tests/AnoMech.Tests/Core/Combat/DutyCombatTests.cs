using System.Numerics;
using System.Reflection;
using System.Text.Json;
using AnoMech.Multiplayer;
using AnoMech.Localization;
using Dalamud.Game.Text;
using Dalamud.Plugin.Services;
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
using AnoMech.Scenarios.Fru.P1ToP2;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

public class DutyCombatTests
{
    [TestCase(24291u, (ushort)2607)] // Eukrasian Diagnosis
    [TestCase(37034u, (ushort)2609)] // Eukrasian Prognosis II
    public void APreparedSageHealConsumesEukrasiaThenHealsAndShields(uint actionId, ushort shieldStatus)
    {
        const uint eukrasia = 24290;
        const ushort eukrasiaStatus = 2606;
        using var duty = new DutyHarness(PartyRole.ShieldHealer, debugBot: false, job: (byte)JobId.Sage)
        {
            SelectedAi = null,
        };
        duty.Start();
        var tank = duty.Member(PartyRole.MainTank);
        var combat = duty.Combat;
        duty.Player.SetPosition(tank.Position + Vector3.UnitZ);
        duty.Frame();
        combat.SetHp(tank, 1_000);
        combat.SetMp(duty.Player, 8_000);
        var target = actionId == 24291 ? tank : duty.Player;

        duty.Press(actionId, target);
        Assert.That(combat.Hp(tank), Is.EqualTo(1_000u), "an adjusted action requires Eukrasia");
        Assert.That(combat.Mp(duty.Player), Is.EqualTo(8_000u));
        Assert.That(combat.Shield(tank), Is.Zero);

        duty.Press(eukrasia, duty.Player);
        var hasEukrasia = duty.Player.HasStatus(eukrasiaStatus);
        duty.RunFor(2.6f);
        duty.Press(actionId, target);
        var shield = combat.Shield(tank);
        var hp = combat.Hp(tank)!.Value;
        var mp = combat.Mp(duty.Player)!.Value;
        Assert.Multiple(() =>
        {
            Assert.That(hasEukrasia, Is.True);
            Assert.That(duty.Player.HasStatus(eukrasiaStatus), Is.False);
            Assert.That(tank.HasStatus(shieldStatus), Is.True);
            Assert.That(shield, Is.Positive);
            Assert.That(hp, Is.GreaterThan(1_000u));
            Assert.That(mp, Is.LessThan(8_000u));
        });

        duty.RunFor(2.6f);
        combat.SetHp(tank, 1_000);
        duty.Press(actionId, target);
        Assert.That(combat.Hp(tank), Is.EqualTo(1_000u), "a second adjusted action needs a new Eukrasia");
    }

    // Every Eukrasia in the 7.58 replays: one entry, on the caster.
    [Test]
    public void ALocalEukrasiaListsItsRetailEntryOnItsCaster()
    {
        using var duty = new DutyHarness(PartyRole.ShieldHealer, debugBot: false, job: (byte)JobId.Sage) { SelectedAi = null };
        duty.Start();
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.Eukrasia, (ulong)duty.Player.GameObjectId)
        {
            SourceSequence = 7,
            LocalEffectScheduled = true,
        };
        duty.Fake.UserActions.Act(press);
        new ActionEffectHandler().OnAction(press);

        var effect = ((FakeBattleChara)duty.Player.Proxy!).LastLocalActionEffect;
        Assert.Multiple(() =>
        {
            Assert.That(duty.Player.HasStatus(DutyActions.EukrasiaStatus), Is.True);
            Assert.That(effect?.Targets?.Select(t => t.Id), Is.EqualTo(new[] { duty.Player.GameObjectId }));
            Assert.That(effect?.Targets?[0].Effects, Is.EqualTo(new[] { new ActionEffectEntry(0x3E, 0, 0, 0, 0, 0x80, 262) }));
        });
    }

    private const uint MemberMaxHp = 200_000;
    private const uint Weaponskill = 1_000;

    private static DutyAction ActionOf(JobId job, uint id) => DutyActions.Find(job, id)!;

    // A press as duty.Press makes it, and the heal the ledger listed on the target.
    private static PlayerHeal HealOn(DutyHarness duty, uint actionId, SimCharacter target)
    {
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)target.GameObjectId);
        duty.Fake.UserActions.Act(press);
        return press.Heals!.Single(heal => heal.Target.EntityId == target.EntityId);
    }

    // Galvanize's 180% of an Adloquium's heal, and Catalyze's as much again on a critical.
    private static uint AdloquiumShield(PlayerHeal heal) => heal.Amount * 180 / 100 * (heal.Critical ? 2u : 1u);

    [Test]
    public void HitsAccumulateOnTheLedgerAndTheNativeBar()
    {
        using var duty = new DutyHarness();
        duty.Start();
        var member = duty.Member(PartyRole.MeleeDpsA);

        duty.Combat.Commit(member, 10_000);
        duty.Combat.Commit(member, 10_000);

        Assert.Multiple(() =>
        {
            Assert.That(duty.Combat.Hp(member), Is.EqualTo(MemberMaxHp - 20_000));
            Assert.That((float)member.Proxy!.Health / member.Proxy.MaxHealth, Is.EqualTo(0.9f).Within(0.001f));
        });
    }

    [Test]
    public void DamageIsNotTakenAtTheSnapshotAndAHealBeforeImpactCounts()
    {
        using var duty = new DutyHarness(PartyRole.RegenHealer, debugBot: false);
        duty.Start();
        var member = duty.Member(PartyRole.MeleeDpsA);
        member.SetPosition(new Vector3(12f, 0f, 0f));
        duty.Frame();
        Assert.That(member.IsAlive(), Is.True, "the spot has to be inside the arena");
        var combat = duty.Combat;
        combat.Commit(member, 40_000);
        var before = combat.Hp(member)!.Value;

        combat.Boss!.CastFromHelper(FruActions.PandoraAutoAttack, member);
        Assert.That(combat.Hp(member), Is.EqualTo(before), "taken at the snapshot");

        duty.Press(DutyActions.CureII, member);
        Assert.That(combat.Hp(member), Is.EqualTo(MemberMaxHp));

        duty.RunFor(1f);
        Assert.That(combat.Hp(member), Is.EqualTo(MemberMaxHp - 8_000u));
    }

    [Test]
    public void ShieldsAbsorbNumericallyAndGoWhenSpent()
    {
        using var duty = new DutyHarness(PartyRole.ShieldHealer, debugBot: false);
        duty.Start();
        var member = duty.Member(PartyRole.MeleeDpsA);
        member.SetPosition(new Vector3(1f, 0f, 1f));
        duty.Frame();
        var combat = duty.Combat;
        var shield = AdloquiumShield(HealOn(duty, DutyActions.Adloquium, member));
        const ushort galvanize = 297;
        Assert.Multiple(() =>
        {
            Assert.That(combat.Shield(member), Is.EqualTo(shield));
            Assert.That(member.HasStatus(galvanize), Is.True);
        });

        combat.Commit(member, 10_000);
        Assert.Multiple(() =>
        {
            Assert.That(combat.Shield(member), Is.EqualTo(shield - 10_000));
            Assert.That(combat.Hp(member), Is.EqualTo(MemberMaxHp));
            Assert.That(member.HasStatus(galvanize), Is.True);
        });

        combat.Commit(member, shield - 10_000 + 20_000);
        Assert.Multiple(() =>
        {
            Assert.That(combat.Shield(member), Is.EqualTo(0u));
            Assert.That(combat.Hp(member), Is.EqualTo(MemberMaxHp - 20_000));
            Assert.That(member.HasStatus(galvanize), Is.False);
        });
    }

    [Test]
    public void RecastingTheSameShieldReplacesRatherThanStacks()
    {
        using var duty = new DutyHarness(PartyRole.ShieldHealer, debugBot: false);
        duty.Start();
        var member = duty.Member(PartyRole.MeleeDpsA);
        var combat = duty.Combat;
        var first = HealOn(duty, DutyActions.Adloquium, member);
        duty.RunUntil(() => combat.Cooldown(duty.Player, ActionOf(JobId.Scholar, DutyActions.Adloquium)) <= 0f, 5f, "the GCD");
        var second = HealOn(duty, DutyActions.Adloquium, member);
        var catalyze = second.Critical ? second.Amount * 180 / 100 : first.Critical ? first.Amount * 180 / 100 : 0u;
        // Galvanize: the second unless weaker than the first, which nothing absorbed.
        var galvanize = Math.Max(second.Amount * 180 / 100, first.Amount * 180 / 100);
        Assert.That(combat.Shield(member), Is.EqualTo(galvanize + catalyze), "each shield replaced or kept, none added to");
    }

    [Test]
    public void OverhealStopsAtMaxAndAHealCannotRaise()
    {
        using var duty = new DutyHarness(PartyRole.RegenHealer, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var healthy = duty.Member(PartyRole.MeleeDpsA);
        duty.Press(DutyActions.CureII, healthy);
        Assert.That(combat.Hp(healthy), Is.EqualTo(MemberMaxHp));

        var dead = duty.Member(PartyRole.MeleeDpsB);
        dead.Die(SimCharacterDeathExtensions.Environment, "test");
        var refusal = combat.Validate(duty.Player, ActionOf(JobId.WhiteMage, DutyActions.CureII), (ulong)dead.GameObjectId);
        Assert.Multiple(() =>
        {
            Assert.That(refusal, Is.EqualTo(DutyActionRefusal.TargetDead));
            Assert.That(combat.Hp(dead), Is.EqualTo(0u));
            Assert.That(dead.Dead, Is.True);
        });
    }

    [Test]
    public void DeadAliveAndUntrackedReadDifferently()
    {
        using var duty = new DutyHarness();
        duty.Start();
        var combat = duty.Combat;
        var member = duty.Member(PartyRole.MeleeDpsA);
        Assert.That(combat.Hp(member), Is.EqualTo(MemberMaxHp));
        member.Die(SimCharacterDeathExtensions.Environment, "test");
        Assert.Multiple(() =>
        {
            Assert.That(combat.Hp(member), Is.EqualTo(0u));
            Assert.That(combat.Hp(combat.Boss!), Is.Null);
        });
    }

    [Test]
    public void PercentageMitigationShrinksTheSnapshotAndBotsGetNoExemption()
    {
        using var duty = new DutyHarness();
        duty.Start();
        var combat = duty.Combat;
        var tank = duty.Member(PartyRole.OffTank);
        var plain = combat.SnapshotHit(tank, FruActions.PandoraAutoAttack, Severity.Normal, DamageKind.Physical);
        tank.AddStatus(1191, 20f);
        var mitigated = combat.SnapshotHit(tank, FruActions.PandoraAutoAttack, Severity.Normal, DamageKind.Physical);
        Assert.Multiple(() =>
        {
            Assert.That(plain, Is.EqualTo(8_000u));
            Assert.That(mitigated, Is.EqualTo(6_400u));
        });
    }

    // 7.58 17.39.50: a tank with 4162 and Holmgang took 450,586-528,245 from the second slap and kept 1 HP.
    [Test]
    public void HolmgangTakesTheSecondSlapInFullButKeepsOneHp()
    {
        using var duty = new DutyHarness(PartyRole.MainTank, debugBot: false, job: (byte)JobId.Warrior);
        duty.Start();
        duty.KillAllBots();
        var combat = duty.Combat;
        var tank = duty.Player;
        var full = combat.Hp(tank)!.Value;
        var taken = new List<uint>();
        foreach (var hp in new uint[] { full, 2_341 })
        {
            combat.SetHp(tank, hp);
            tank.AddStatus(StatusId.PhysicalVulnerabilityUpDispellable, 15f);
            tank.AddStatus(409, 10f);
            combat.Boss!.CastFromHelper(FruActions.QuadrupleSlapSecond, tank, at: tank.Placement());
            duty.RunFor(8f);
            taken.Add(hp - combat.Hp(tank)!.Value);
        }
        Assert.Multiple(() =>
        {
            Assert.That(taken, Is.EqualTo(new[] { 60_000u, 2_340u }));
            Assert.That(combat.Hp(tank), Is.EqualTo(1u));
            Assert.That(((FakeBattleChara)tank.Proxy!).LastEffectResult?.Health, Is.EqualTo(1u));
            Assert.That(tank.Dead, Is.False);
        });
    }

    // 7.58 FRU 11.14 22.39.41: each of three Superbolides took 233,156 of 233,156 HP to 116,578.
    [TestCase(300_000u, 150_000u)]
    [TestCase(100_000u, 100_000u)]
    public void SuperbolideCapsHpAndConfirmsIt(uint before, uint after)
    {
        using var duty = new DutyHarness(PartyRole.MainTank, debugBot: false, job: (byte)JobId.Gunbreaker);
        duty.Start();
        duty.KillAllBots();
        var combat = duty.Combat;
        var tank = duty.Player;
        combat.SetHp(tank, before);
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.Superbolide, (ulong)tank.GameObjectId)
            { LocalEffectScheduled = true };
        duty.Fake.UserActions.Act(press);
        new ActionEffectHandler().OnAction(press);
        var proxy = (FakeBattleChara)tank.Proxy!;
        Assert.Multiple(() =>
        {
            Assert.That(combat.Hp(tank), Is.EqualTo(after));
            Assert.That(proxy.LastLocalActionEffect?.Targets?.Single().Effects, Is.EqualTo(new[] { ActionEffectEntry.StatusGain(1836) }));
            Assert.That(proxy.LastEffectResult?.Health, Is.EqualTo(proxy.Health));
            Assert.That(tank.HasStatus(1836), Is.True);
            Assert.That(combat.Recasting(tank, DutyActions.Superbolide), Is.True);
        });
    }

    // 7.58 FRU 11.07 22.15.01: under Living Dead the slap that would kill gave Walking Dead at 1 HP; the
    // Dark Knight's weaponskills healed under it, and Undead Rebirth kept the time Walking Dead had left.
    [Test]
    public void LivingDeadBecomesWalkingDeadThenUndeadRebirthOrDeath()
    {
        using var duty = new DutyHarness(PartyRole.MainTank, debugBot: false, job: (byte)JobId.DarkKnight);
        duty.Start();
        duty.KillAllBots();
        var combat = duty.Combat;
        var tank = duty.Player;
        var boss = combat.Boss!;
        var max = combat.MaxHp(tank)!.Value;
        var livingDead = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.LivingDead, (ulong)tank.GameObjectId);
        duty.Fake.UserActions.Act(livingDead);
        var ordinary = combat.SnapshotHit(tank, FruActions.PandoraAutoAttack, Severity.Normal, DamageKind.Physical);
        combat.Commit(tank, ordinary);
        var afterOrdinary = combat.Hp(tank);
        combat.SetHp(tank, 2_341);
        tank.AddStatus(StatusId.PhysicalVulnerabilityUpDispellable, 15f);
        boss.CastFromHelper(FruActions.QuadrupleSlapSecond, tank, at: tank.Placement());
        duty.RunUntil(() => tank.HasStatus(Mitigation.WalkingDeadStatusId), 8f, "the lethal slap under Living Dead");
        var walking = (Hp: combat.Hp(tank), LivingDead: tank.HasStatus(Mitigation.LivingDeadStatusId));

        tank.SetPosition(boss.Position + 16f * Vector3.UnitZ);
        duty.Frame();
        var missed = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 3621, 0);
        duty.Fake.UserActions.Act(missed);
        Assert.That(missed.CasterHealthAfter, Is.Null, "Unleash with no hit cannot heal Walking Dead");

        tank.SetPosition(boss.Position + 2f * Vector3.UnitZ);
        duty.Frame();
        var heals = new List<PlayerAction>();
        var left = 0f;
        for (var i = 0; i < 4; i++)
        {
            left = tank.FindStatus(Mitigation.WalkingDeadStatusId)?.RemainingTime ?? 0f;
            heals.Add(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 3632, (ulong)boss.GameObjectId));
            duty.Fake.UserActions.Act(heals[^1]);
        }
        var rebirth = (Left: tank.FindStatus(Mitigation.UndeadRebirthStatusId)?.RemainingTime, Walking: tank.HasStatus(Mitigation.WalkingDeadStatusId));
        combat.SetHp(tank, 2_341);
        tank.AddStatus(StatusId.PhysicalVulnerabilityUp, 15f);
        boss.CastFromHelper(FruP1Actions.AutoAttackOnMarkedTank, tank, at: tank.Placement());
        duty.RunUntil(() => combat.Hp(tank) == 1, 3f, "the marked auto landing under Undead Rebirth");
        var underRebirth = combat.Hp(tank);

        tank.RemoveStatus(Mitigation.UndeadRebirthStatusId);
        combat.StartRecast(tank, DutyActions.LivingDead, 0f);
        duty.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.LivingDead, (ulong)tank.GameObjectId));
        combat.Commit(tank, 10 * max);
        ushort? killedBy = null;
        duty.Game.PartyMemberKilled += (role, _, _, statusId) => killedBy = role == PartyRole.MainTank ? statusId : killedBy;
        duty.RunUntil(() => killedBy is not null, 11f, "Walking Dead running out unhealed");
        Assert.Multiple(() =>
        {
            Assert.That(livingDead.CasterEntry, Is.EqualTo(ActionEffectEntry.StatusGain(Mitigation.LivingDeadStatusId)));
            Assert.That(ordinary, Is.EqualTo(8_000u));
            Assert.That(afterOrdinary, Is.EqualTo(max - 8_000));
            Assert.That(walking, Is.EqualTo((Hp: (uint?)1u, LivingDead: false)));
            Assert.That(heals.Select(h => (h.Heals, h.DamageHits![0].SourceHeal)), Is.All.EqualTo(((List<PlayerHeal>?)null, max / 100 * 30)));
            Assert.That(left, Is.GreaterThan(0f));
            Assert.That(rebirth, Is.EqualTo((Left: (float?)left, Walking: false)));
            Assert.That(underRebirth, Is.EqualTo(1u));
            Assert.That(killedBy, Is.EqualTo(Mitigation.WalkingDeadStatusId));
        });
    }

    // What Akh Morn's tank hit costs each of one to four standing in it (the tank first, then the others), through the real
    // action path. Two or three in it are under-stacked, which a non-tank does not survive.
    private static List<uint> AkhMornLosses(bool usurper, bool stageRound, int stackSize)
    {
        using var duty = new DutyHarness();
        duty.Start();
        var combat = duty.Combat;
        var tank = duty.Member(usurper ? PartyRole.MainTank : PartyRole.OffTank);
        var action = (usurper, stageRound) switch
        {
            (true, false) => FruActions.AkhMornUsurperHit,
            (true, true) => FruJpActions.AkhMornUsurperHitFirstRound,
            (false, false) => FruActions.AkhMornOracleHit,
            (false, true) => FruJpActions.AkhMornOracleHitSecondRound,
        };
        var stack = new[] { tank, duty.Member(PartyRole.MeleeDpsA), duty.Member(PartyRole.MeleeDpsB), duty.Member(PartyRole.PhysRangedDps) }.Take(stackSize).ToList();
        foreach (var member in duty.Game.World.Party.AllMembers())
            member.SetPosition(new Vector3(stack.Contains(member) ? 1f : -12f, 0f, 0f));
        duty.Frame();
        var before = stack.Select(member => combat.Hp(member)!.Value).ToList();

        combat.Boss!.CastFromHelper(action, tank, at: tank.Placement());
        duty.RunFor(1f);

        return stack.Select((member, i) => before[i] - combat.Hp(member)!.Value).ToList();
    }

    [TestCase(true, 26_081u)]
    [TestCase(false, 25_727u)]
    public void OnlyTheStageRoundsLoneTankTakesThePrototypeAmount(bool usurper, uint prototype)
    {
        Assert.Multiple(() =>
        {
            Assert.That(AkhMornLosses(usurper, stageRound: false, 1), Is.EqualTo(new[] { 60_000u }));
            Assert.That(AkhMornLosses(usurper, stageRound: true, 1), Is.EqualTo(new[] { prototype }));
        });
    }

    [Test]
    public void TwoToFourInTheStackTakeTheOriginalsHitInEitherRound([Values(true, false)] bool usurper, [Values(2, 3, 4)] int stackSize)
    {
        var original = AkhMornLosses(usurper, stageRound: false, stackSize);
        Assert.Multiple(() =>
        {
            Assert.That(AkhMornLosses(usurper, stageRound: true, stackSize), Is.EqualTo(original));
            Assert.That(original[0], Is.EqualTo(stackSize == 4 ? 12_000u : 60_000u));
        });
    }

    [Test]
    public void MechanicsStillKillAtFullHp()
    {
        using var duty = new DutyHarness();
        duty.Start();
        var combat = duty.Combat;
        var member = duty.Member(PartyRole.MeleeDpsA);
        member.SetPosition(new Vector3(12f, 0f, 0f));
        duty.Frame();
        Assert.That(member.IsAlive(), Is.True, "the spot has to be inside the arena");
        Assert.That(combat.Hp(member), Is.EqualTo(MemberMaxHp));
        var lethal = new EnemyAction(ActionId.PandoraAutoAttack) { Effects = [Damage(Severity.Lethal)], Timing = new() { DamageDelay = 0.5f } };
        var castAt = duty.Game.World.Events.Elapsed;

        combat.Boss!.CastFromHelper(lethal, member);
        Assert.That(member.Dead, Is.False, "the verdict lands at impact, not the snapshot");
        duty.RunFor(1f);

        var death = duty.Deaths.Single(d => d.Role == PartyRole.MeleeDpsA);
        Assert.Multiple(() =>
        {
            Assert.That(member.Dead, Is.True);
            Assert.That(death.ActionId, Is.EqualTo(ActionId.PandoraAutoAttack));
            Assert.That(death.Time - castAt, Is.EqualTo(0.5f).Within(0.05f));
        });
    }

    [Test]
    public void ACorpseKeepsZeroThroughShieldExpiryAndManaTicks()
    {
        using var duty = new DutyHarness(PartyRole.ShieldHealer, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var member = duty.Member(PartyRole.MeleeDpsA);
        var shield = AdloquiumShield(HealOn(duty, DutyActions.Adloquium, member));
        combat.SetMp(member, 1_000);
        Assert.That(combat.Shield(member), Is.EqualTo(shield));

        member.Die(SimCharacterDeathExtensions.Environment, "test");
        duty.RunFor(4f);

        var cure = duty.Combat.Validate(duty.Player, ActionOf(JobId.Scholar, DutyActions.Adloquium), (ulong)member.GameObjectId);
        Assert.Multiple(() =>
        {
            Assert.That(member.Dead, Is.True);
            Assert.That(combat.Hp(member), Is.EqualTo(0u));
            Assert.That(member.Proxy!.Health, Is.EqualTo(0u));
            Assert.That(member.Proxy.Mana, Is.EqualTo(0u));
            Assert.That(DutyHarness.ShownShield(member), Is.EqualTo(0));
            Assert.That(cure, Is.EqualTo(DutyActionRefusal.TargetDead));
        });
    }

    [Test]
    public void TheShieldOverlayFollowsTheLedgerThroughLaterStatusChanges()
    {
        using var duty = new DutyHarness(PartyRole.ShieldHealer, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var member = duty.Member(PartyRole.MeleeDpsA);
        const ushort galvanize = 297;
        const ushort divineVeil = 1362;

        var shield = AdloquiumShield(HealOn(duty, DutyActions.Adloquium, member));
        static byte Shown(uint amount) => (byte)(100 * amount / MemberMaxHp);
        Assert.That(DutyHarness.ShownShield(member), Is.EqualTo(Shown(shield)), "its share of 200k");

        member.AddStatus(1191, 10f);
        duty.Frame();
        Assert.That(DutyHarness.ShownShield(member), Is.EqualTo(Shown(shield)), "a later status flush");

        member.AddStatus(divineVeil, 10f);
        duty.Frame();
        Assert.That(DutyHarness.ShownShield(member), Is.EqualTo(Shown(shield)), "the practice table's shield isn't on the ledger");

        combat.Commit(member, 10_000);
        duty.Frame();
        Assert.That(DutyHarness.ShownShield(member), Is.EqualTo(Shown(shield - 10_000)), "after absorbing");

        member.RemoveStatus(galvanize);
        member.RemoveStatus(1918);
        duty.Frame();
        Assert.Multiple(() =>
        {
            Assert.That(combat.Shield(member), Is.EqualTo(0u));
            Assert.That(DutyHarness.ShownShield(member), Is.EqualTo(0), "after it expired");
        });

        duty.Game.Reset();
        duty.Frame();
        Assert.That(DutyHarness.ShownShield(member), Is.EqualTo(0), "at the run's end");

        member.AddStatus(divineVeil, 10f);
        duty.Frame();
        Assert.That(DutyHarness.ShownShield(member), Is.EqualTo(10), "the practice table's own value again");
    }

    [Test]
    public void AMonkPressOfLeapingOpoOrBootshineLands()
    {
        using var duty = new DutyHarness(PartyRole.MeleeDpsB, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var boss = combat.Boss!;
        var opo = ActionOf(JobId.Monk, DutyActions.LeapingOpo);
        duty.Player.SetPosition(new Vector3(2f, 0f, 0f));
        duty.Frame();

        var before = combat.BossHp;
        duty.Press(DutyActions.LeapingOpo, boss);
        AssertHit(before - combat.BossHp, "Leaping Opo");

        before = combat.BossHp;
        duty.Press(DutyActions.LeapingOpo, boss);
        Assert.That(combat.BossHp, Is.EqualTo(before), "on the GCD");

        duty.RunUntil(() => combat.Cooldown(duty.Player, opo) <= 0f, 5f, "the GCD");
        before = combat.BossHp;
        duty.Press(DutyActions.Bootshine, boss);
        AssertHit(before - combat.BossHp, "Bootshine");
    }

    [Test]
    public void AnotherJobsPressOfLeapingOpoDoesNothing()
    {
        using var duty = new DutyHarness(PartyRole.MeleeDpsA, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var boss = combat.Boss!;
        duty.Player.SetPosition(new Vector3(2f, 0f, 0f));
        duty.Frame();

        var before = combat.BossHp;
        duty.Press(DutyActions.LeapingOpo, boss);

        Assert.Multiple(() =>
        {
            Assert.That(combat.BossHp, Is.EqualTo(before));
            Assert.That(combat.Validate(duty.Player, ActionOf(JobId.Monk, DutyActions.LeapingOpo), (ulong)boss.GameObjectId), Is.EqualTo(DutyActionRefusal.WrongJob));
        });
    }

    [Test]
    public void AMonkBotAttacksWithLeapingOpo()
    {
        using var duty = new DutyHarness(PartyRole.CasterDps, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var monk = duty.Member(PartyRole.MeleeDpsB);
        monk.SetPosition(new Vector3(2f, 0f, 0f));
        duty.RunUntil(() => duty.AbilityCount(DutyActions.LeapingOpo) > 0, 4f, "the bot's Leaping Opo");

        var row = duty.AbilityRows(DutyActions.LeapingOpo).First();
        Assert.Multiple(() =>
        {
            Assert.That(row["actor"], Is.EqualTo(DutyHarness.Id(monk)));
            Assert.That(row["target"], Is.EqualTo(DutyHarness.Id(combat.Boss!)));
            Assert.That(duty.AbilityCount(DutyActions.Bootshine), Is.EqualTo(0));
        });
    }

    [Test]
    public void ABotAttackAimsAtTheBoss()
    {
        using var duty = new DutyHarness(PartyRole.RegenHealer, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var mage = duty.Member(PartyRole.CasterDps);
        duty.RunUntil(() => duty.AbilityCount(DutyActions.Fire) > 0, 6f, "the bot's Fire");

        var row = duty.AbilityRows(DutyActions.Fire).First();
        Assert.Multiple(() =>
        {
            Assert.That(row["actor"], Is.EqualTo(DutyHarness.Id(mage)));
            Assert.That(row["target"], Is.EqualTo(DutyHarness.Id(combat.Boss!)));
            Assert.That(row["targets"], Is.EqualTo(DutyHarness.Id(combat.Boss!)));
        });
    }

    [Test]
    public void ABotHealAimsAtItsFriendAndNotItself()
    {
        using var duty = new DutyHarness(PartyRole.CasterDps, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var hurt = duty.Member(PartyRole.MeleeDpsA);
        combat.Commit(hurt, 60_000);
        IEnumerable<Dictionary<string, string>> Heals() => duty.AbilityRows(DutyActions.CureII).Concat(duty.AbilityRows(DutyActions.Adloquium));
        duty.RunUntil(() => Heals().Any(), 8f, "a heal");

        var row = Heals().First();
        Assert.Multiple(() =>
        {
            Assert.That(row["target"], Is.EqualTo(DutyHarness.Id(hurt)));
            Assert.That(row["actor"], Is.Not.EqualTo(DutyHarness.Id(hurt)));
            Assert.That(row["targets"], Is.EqualTo(DutyHarness.Id(hurt)));
        });
    }

    [Test]
    public void APartyHealAnimatesOnItsCasterAndListsWhoItReached()
    {
        using var duty = new DutyHarness(PartyRole.CasterDps, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        SimCharacter[] hurt = [duty.Member(PartyRole.MeleeDpsA), duty.Member(PartyRole.MeleeDpsB), duty.Member(PartyRole.PhysRangedDps)];
        foreach (var member in hurt) combat.Commit(member, 50_000);
        IEnumerable<Dictionary<string, string>> Heals() => duty.AbilityRows(DutyActions.Medica).Concat(duty.AbilityRows(DutyActions.Succor));
        duty.RunUntil(() => Heals().Any(), 8f, "a party heal");

        var row = Heals().First();
        Assert.Multiple(() =>
        {
            Assert.That(row["target"], Is.EqualTo(row["actor"]));
            foreach (var member in hurt)
                Assert.That(row["targets"].Split(' '), Does.Contain(DutyHarness.Id(member)));
        });
    }

    [Test]
    public void ABotMitigationAimsAtItselfAndAppliesOnce()
    {
        using var duty = new DutyHarness(PartyRole.CasterDps, debugBot: false);
        duty.Start();
        var tank = duty.Member(PartyRole.OffTank);
        duty.Combat.Commit(tank, 60_000);
        duty.RunUntil(() => duty.AbilityCount(DutyActions.Rampart) > 0, 2f, "the bot's Rampart");

        var row = duty.AbilityRows(DutyActions.Rampart).Single();
        Assert.Multiple(() =>
        {
            Assert.That(row["target"], Is.EqualTo(DutyHarness.Id(tank)));
            Assert.That(tank.ActiveStatusSnapshot.Count(s => s.StatusId == 1191), Is.EqualTo(1));
        });
    }

    [Test]
    public void AManualMitigationAppliesOnceWithTheModuleOff()
    {
        using var duty = new DutyHarness(PartyRole.OffTank, debugBot: false);
        duty.Start();
        var rampart = ActionOf(JobId.Paladin, DutyActions.Rampart);
        Assert.That(duty.Fake.UserActions.Enabled, Is.False);

        duty.Press(DutyActions.Rampart, duty.Player);
        duty.Press(DutyActions.Rampart, duty.Player);

        Assert.Multiple(() =>
        {
            Assert.That(duty.Player.ActiveStatusSnapshot.Count(s => s.StatusId == 1191), Is.EqualTo(1));
            Assert.That(duty.Combat.Cooldown(duty.Player, rampart), Is.EqualTo(rampart.Recast));
            Assert.That(duty.Fake.UserActions.Enabled, Is.False, "never turned on for the player");
        });
    }

    [Test]
    public void AManualMitigationIsLeftToJobActionHandlerWithTheModuleOn()
    {
        using var duty = new DutyHarness(PartyRole.OffTank, debugBot: false);
        duty.Start();
        duty.Fake.UserActions.Enabled = true;
        var rampart = ActionOf(JobId.Paladin, DutyActions.Rampart);

        duty.Press(DutyActions.Rampart, duty.Player);

        Assert.Multiple(() =>
        {
            Assert.That(duty.Player.HasStatus(1191), Is.False, "the handler's to apply, and the fake has none");
            Assert.That(duty.Combat.Cooldown(duty.Player, rampart), Is.EqualTo(rampart.Recast));
        });
    }

    [Test]
    public void TheCommonValidatorRefusesAnotherJobsAction()
    {
        using var duty = new DutyHarness(PartyRole.PhysRangedDps, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var boss = combat.Boss!;
        var healer = duty.Member(PartyRole.RegenHealer);
        var mana = combat.Mp(healer);

        Assert.Multiple(() =>
        {
            Assert.That(combat.Validate(duty.Player, ActionOf(JobId.BlackMage, DutyActions.Fire), (ulong)boss.GameObjectId), Is.EqualTo(DutyActionRefusal.WrongJob));
            Assert.That(combat.BotUse(healer, ActionOf(JobId.BlackMage, DutyActions.Fire), boss), Is.EqualTo(DutyActionRefusal.WrongJob));
            Assert.That(combat.Mp(healer), Is.EqualTo(mana));
        });
    }

    [Test]
    public void AnUntargetableBossTakesNoPress()
    {
        using var duty = new DutyHarness(PartyRole.PhysRangedDps, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var boss = combat.Boss!;
        var before = combat.BossHp;
        boss.SetTargetable(false);

        duty.Press(DutyActions.BurstShot, boss);

        Assert.Multiple(() =>
        {
            Assert.That(combat.Validate(duty.Player, ActionOf(JobId.Bard, DutyActions.BurstShot), (ulong)boss.GameObjectId), Is.EqualTo(DutyActionRefusal.Untargetable));
            Assert.That(combat.BossHp, Is.EqualTo(before));
        });
    }

    [Test]
    public void ADespawnedBossTakesNoPress()
    {
        using var duty = new DutyHarness(PartyRole.PhysRangedDps, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var boss = combat.Boss!;
        var id = (ulong)boss.GameObjectId;
        var before = combat.BossHp;
        boss.Despawn();

        Assert.Multiple(() =>
        {
            Assert.That(combat.Validate(duty.Player, ActionOf(JobId.Bard, DutyActions.BurstShot), id), Is.EqualTo(DutyActionRefusal.NoTarget));
            Assert.That(combat.BossHp, Is.EqualTo(before));
        });
    }

    [Test]
    public void AHealNeedsAFriend()
    {
        using var duty = new DutyHarness(PartyRole.RegenHealer, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var cure = ActionOf(JobId.WhiteMage, DutyActions.CureII);
        Assert.Multiple(() =>
        {
            Assert.That(combat.Validate(duty.Player, cure, (ulong)combat.Boss!.GameObjectId), Is.EqualTo(DutyActionRefusal.NoTarget));
            Assert.That(combat.Validate(duty.Player, cure, 0), Is.EqualTo(DutyActionRefusal.NoTarget));
        });
    }

    [Test]
    public void TheSameSeedReplaysTheSameLedger()
    {
        static List<uint?> Play()
        {
            using var duty = new DutyHarness();
            duty.Start(seed: 99);
            duty.RunFor(20f);
            return [duty.Combat.BossHp, .. PerRole.All.Select(role => duty.Combat.Hp(duty.Member(role))), .. PerRole.All.Select(role => duty.Combat.Mp(duty.Member(role)))];
        }

        var baseline = Play();
        var replay = Play();
        Assert.That(replay, Is.EqualTo(baseline));
    }

    [Test]
    public void TheMechanicVerdictReadsVulnsAndTankBustersAndSpendsNothing()
    {
        using var duty = new DutyHarness();
        duty.Start();
        var melee = duty.Member(PartyRole.MeleeDpsA);
        var tank = duty.Member(PartyRole.MainTank);
        var party = duty.Game.World.Party;
        var vuln = VulnerableTo(StatusId.MagicVulnerabilityUp);
        Assert.Multiple(() =>
        {
            Assert.That(DamageCheck.MechanicCause(melee, VulnSpec.None, Severity.Normal, DamageKind.Magic, party), Is.Null);
            Assert.That(DamageCheck.MechanicCause(melee, VulnSpec.None, Severity.TankBuster, DamageKind.Magic, party), Is.EqualTo("tank buster"));
            Assert.That(DamageCheck.MechanicCause(tank, VulnSpec.None, Severity.TankBuster, DamageKind.Magic, party), Is.Null);
            Assert.That(DamageCheck.MechanicCause(melee, VulnSpec.None, Severity.Lethal, DamageKind.Magic, party), Is.EqualTo(""));
        });
        melee.AddStatus(StatusId.MagicVulnerabilityUp, 10f);
        Assert.That(DamageCheck.MechanicCause(melee, vuln, Severity.Normal, DamageKind.Magic, party), Is.EqualTo("had vuln up debuff"));
    }

    [Test]
    public void AVulnThatNeedsMitigationStillDecidesAHumansNumericHit()
    {
        using var duty = new DutyHarness(debugBot: false);
        duty.Start();
        duty.Fake.UserActions.Enabled = true;
        var party = duty.Game.World.Party;
        var vuln = VulnerableTo(StatusId.MagicVulnerabilityUp, requiredMitigation: 0.30f);
        duty.Player.AddStatus(StatusId.MagicVulnerabilityUp, 10f);
        var bot = duty.Member(PartyRole.MeleeDpsA);
        bot.AddStatus(StatusId.MagicVulnerabilityUp, 10f);
        Assert.Multiple(() =>
        {
            Assert.That(DamageCheck.MechanicCause(duty.Player, vuln, Severity.Normal, DamageKind.Magic, party), Is.EqualTo("not enough mitigation for a hit with vuln up"));
            Assert.That(DamageCheck.MechanicCause(bot, vuln, Severity.Normal, DamageKind.Magic, party), Is.Null, "a bot always passes");
        });
    }

    [Test]
    public void ALongFrameGrantsEveryManaTickItCovered()
    {
        using var duty = new DutyHarness();
        duty.Start();
        var member = duty.Member(PartyRole.MeleeDpsA);
        duty.Combat.SetMp(member, 0);

        duty.Combat.Tick(2f * duty.Combat.Tuning.MpTickSeconds + 0.5f);

        Assert.That(duty.Combat.Mp(member), Is.EqualTo(2 * duty.Combat.Tuning.MpPerTick));
    }

    [Test]
    public void KeepGoingRestoresBothKindsOfDamageAndTracksTheRun()
    {
        using var duty = new DutyHarness(debugBot: false);
        var practice = new PracticeLoop(duty.Game);
        Assert.That(Plugin.Config.KeepGoingAfterHits, Is.False);
        duty.Start();
        duty.Combat.DealBossDamage(duty.Combat.BossHp);
        duty.Frame();
        Assert.That(practice.Streak, Is.EqualTo(1));
        Plugin.Config.KeepGoingAfterHits = true;
        duty.Game.StartScenario(duty.Params(11));
        duty.Frame();
        var combat = duty.Combat;
        var bot = duty.Member(PartyRole.MeleeDpsA);
        practice.AutoRestart = true;
        duty.Player.SetPosition(new Vector3(3f, 0f, -4f));
        combat.Commit(duty.Player, uint.MaxValue);
        combat.DieIfAtZero(duty.Player, FruActions.PandoraAutoAttack);
        combat.Commit(bot, uint.MaxValue);
        combat.DieOfStatusIfAtZero(bot, 810);
        Assert.That(combat.Hp(duty.Player), Is.EqualTo(combat.MaxHp(duty.Player)));
        Assert.That(combat.Hp(bot), Is.EqualTo(combat.MaxHp(bot)));
        Assert.That(duty.Deaths, Is.Empty);
        Assert.That(practice.Streak, Is.Zero);
        Assert.That(practice.AutoRestart, Is.True);
        var issues = duty.Game.PracticeIssues;
        Assert.That(issues.Select(i => i.IsPlayer), Is.EqualTo(new[] { true, false }));
        Assert.That(issues[0].Target, Is.EqualTo("You"));
        Assert.That(issues[0].Role, Is.EqualTo(duty.Player.Role.ToString()));
        Assert.That(issues[0].Position, Is.EqualTo("NE 5.0y (X 3.0, Z -4.0)"));
        Assert.That(issues[0].Description, Is.EqualTo($"You ({duty.Player.Role}): {issues[0].Reason} | {issues[0].Position}"));
        Assert.That(duty.Game.LastRun!.Issues[0], Is.SameAs(issues[0]));
        duty.Game.World.ReportMistake("missed mechanic");
        Assert.That(issues[2].Reason, Is.EqualTo("missed mechanic"));
        Assert.That(practice.AutoRestart, Is.False);
        duty.RunFor(6f);
        Assert.That(duty.Game.Status, Is.EqualTo(SessionStatus.RunningWithMistake));
        combat.DealBossDamage(combat.BossHp);
        duty.Frame();
        Assert.That(duty.Game.Status, Is.EqualTo(SessionStatus.CompletedWithMistake));
        Assert.That(issues, Has.Count.EqualTo(3));
        Assert.That(duty.Game.ShowPracticeIssues, Is.True);
        duty.Game.StartScenario(duty.Params(22));
        duty.Frame();
        Assert.That(duty.Game.PracticeIssues, Is.Empty);
    }

    private sealed class DisconnectedLobby : IDisposable
    {
        private readonly AnoMech.Multiplayer.MultiplayerManager previous = Plugin.Multiplayer;

        public DisconnectedLobby() => DalamudServices.Install(nameof(Plugin.Multiplayer), null!);

        public void Dispose() => DalamudServices.Install(nameof(Plugin.Multiplayer), previous);
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public void KeepGoingAdvancesTheSetOrRestartsAfterAHitOrFall(bool fall, bool inSet)
    {
        using var lobby = new DisconnectedLobby();
        using var duty = new DutyHarness(debugBot: false);
        var practice = new PracticeLoop(duty.Game);
        Plugin.Config.KeepGoingAfterHits = true;
        if (inSet)
        {
            duty.Game.ZoneIn(duty.Scenario.Phase.Zone, SessionMode.Local);
            duty.Frame();
            practice.StartSet([duty.Params(11), duty.Params(22)]);
            duty.Frame();
        }
        else
        {
            duty.Start(seed: 11);
            practice.AutoRestart = true;
        }

        var combat = duty.Combat;
        if (fall)
        {
            combat.SetHp(duty.Player, 1);
            duty.Player.SetPosition(new Vector3(3f, -6f, -4f));
            duty.Frame();
            Assert.That(duty.Player.Position, Is.EqualTo(Vector3.Zero));
            Assert.That(duty.Game.PracticeIssues.Single().Description, Does.Contain("Fell off the arena").And.Contain("NE 5.0y"));
        }
        else
        {
            combat.Commit(duty.Player, uint.MaxValue);
            combat.DieIfAtZero(duty.Player, FruActions.PandoraAutoAttack);
        }

        Assert.That(combat.Hp(duty.Player), Is.EqualTo(combat.MaxHp(duty.Player)));
        Assert.That(duty.Deaths, Is.Empty);
        Assert.That(duty.Game.PracticeIssues.Single().IsPlayer, Is.True);
        Assert.That(practice.InSet, Is.EqualTo(inSet));
        Assert.That(practice.AutoRestart, Is.EqualTo(!inSet));
        combat.DealBossDamage(combat.BossHp);
        duty.RunUntil(() => duty.Starts == 2, 1f, "the next practice run");
        Assert.That(duty.Game.LastRun!.Seed, Is.EqualTo(inSet ? 22 : 11));
        Assert.That(practice.SetIndex, Is.EqualTo(inSet ? 1 : 0));
        Assert.That(practice.Streak, Is.Zero);
    }

    [Test]
    public void PracticeIssuesReopenOnlyForNewMistakesAndSurviveStopUntilLeave()
    {
        using var duty = new DutyHarness();
        Plugin.Config.KeepGoingAfterHits = true;
        duty.Start();
        var game = duty.Game;
        Assert.That(game.ShowPracticeIssues, Is.False);
        game.Kill(duty.Player, "first");
        Assert.That(game.ShowPracticeIssues, Is.True);
        game.DismissPracticeIssues();
        duty.Frame();
        Assert.That(game.ShowPracticeIssues, Is.False);
        game.Kill(duty.Player, "second");
        Assert.That(game.ShowPracticeIssues, Is.True);
        Assert.That(game.PracticeIssues, Has.Count.EqualTo(2));
        game.DismissPracticeIssues();
        game.StartScenario(duty.Params(22));
        duty.Frame();
        Assert.That(game.ShowPracticeIssues, Is.False);
        game.Kill(duty.Player, "first");
        game.Reset();
        duty.Frame();
        Assert.That(game.ActiveScenario, Is.Null);
        Assert.That(game.ShowPracticeIssues, Is.True);
        game.LeaveNow();
        Assert.That(game.ShowPracticeIssues, Is.False);
    }

    [Test]
    public void CheckpointHitsAndFailureUseTheSamePracticeClock()
    {
        using var duty = new DutyHarness(typeof(FruP1ExplosionPractice));
        Plugin.Config.KeepGoingAfterHits = true;
        duty.Start();
        Assert.That(duty.Game.Events.Elapsed, Is.GreaterThan(10f));
        duty.Game.Kill(duty.Player, "first");
        duty.RunFor(0.5f);
        duty.Game.World.Fail("terminal");
        var issues = duty.Game.PracticeIssues;
        Assert.That(issues.Select(i => i.Time), Is.Ordered);
        Assert.That(issues.First().Time, Is.EqualTo(DutyHarness.FrameSeconds).Within(0.001f));
        Assert.That(issues.Last().Time - issues.First().Time, Is.EqualTo(0.5f).Within(DutyHarness.FrameSeconds));
    }

    [Test]
    public void KeepGoingReportsOncePerTargetPerResolve()
    {
        using var duty = new DutyHarness();
        Plugin.Config.KeepGoingAfterHits = true;
        duty.Start();
        var combat = duty.Combat;
        var hit = new EnemyAction(ActionId.PandoraAutoAttack)
        {
            Effects = [Damage(), Damage(Severity.Lethal), Damage(Severity.Lethal)],
            Timing = new() { DamageDelay = 0.1f },
        };
        foreach (var member in new[] { duty.Member(PartyRole.MeleeDpsA), duty.Player })
        {
            combat.SetHp(member, 1);
            combat.Boss!.CastFromHelper(hit, member);
            combat.Boss.CastFromHelper(hit, member);
        }
        duty.RunFor(0.5f);
        Assert.That(duty.Game.PracticeIssues, Has.Count.EqualTo(4));
        Assert.That(duty.Game.PracticeIssues.Count(i => i.IsPlayer), Is.EqualTo(2));
    }

    [Test]
    public void KeepGoingDoesNotCarrySoloIssuesThroughALobby()
    {
        using var duty = new DutyHarness();
        var relay = new TestRelay(11, _ => TestRelay.Perfect);
        using var manager = new AnoMech.Multiplayer.MultiplayerManager { RelayFactory = relay.Connect, Time = relay.Time };
        DalamudServices.Install(nameof(Plugin.Multiplayer), manager);
        Plugin.Config.KeepGoingAfterHits = true;
        duty.Start();
        duty.Game.Kill(duty.Player, "test");
        Assert.That(duty.Game.PracticeIssues, Has.Count.EqualTo(1));
        manager.JoinSession(TestRelay.Address, "TESTRM");
        Assert.That(duty.Game.KeepGoing, Is.False);
        Assert.That(duty.Game.PracticeIssues, Is.Empty);
        manager.LeaveSession();
        Assert.That(duty.Game.PracticeIssues, Is.Empty);
    }

    [TestCase(false, false, SessionMode.Local, false)]
    [TestCase(true, false, SessionMode.Local, true)]
    [TestCase(false, true, SessionMode.Local, true)]
    [TestCase(false, true, SessionMode.Host, false)]
    public void DutyLogsReflectEffectiveGodMode(bool godMode, bool keepGoing, SessionMode mode, bool protectedSeat)
    {
        using var lobby = new DisconnectedLobby();
        using var duty = new DutyHarness();
        duty.Game.GodMode = godMode;
        Plugin.Config.KeepGoingAfterHits = keepGoing;
        duty.Start(mode);
        var lines = ((TraceLog)(object)Plugin.Log).Lines;
        Assert.That(lines.Single(line => line.Contains("] start: ")), Does.Contain($" godmode={protectedSeat} "));
        Assert.That(duty.Game.Kill(duty.Player, "test"), Is.EqualTo(!protectedSeat));
        duty.Game.World.Fail("terminal");
        var result = lines.Single(line => line.Contains("] result at "));
        Assert.That(result, Does.Contain("failed: terminal"));
        Assert.That(result.Contains("godmode on: deaths were reported, not applied."), Is.EqualTo(protectedSeat));
    }

    public class CapturedChat : DalamudServices.NullService
    {
        public List<string> Messages { get; } = [];

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (args is [XivChatEntry entry, ..]) Messages.Add(entry.Message.TextValue);
            return base.Invoke(method, args);
        }
    }

    [Test]
    public void TranslatingADeathLeavesTheChatLogAndMultiplayerCauseIntact()
    {
        using var lobby = new DisconnectedLobby();
        using var duty = new DutyHarness();
        duty.Start();
        const string cause = "Fire (not enough mitigation)";
        string? sent = null;
        duty.Game.PartyMemberKilled += (_, reason, _, _) => sent = reason;
        var previous = Plugin.ChatGui;
        var chat = DispatchProxy.Create<IChatGui, CapturedChat>();
        DalamudServices.Install(nameof(Plugin.ChatGui), chat);
        try
        {
            Assert.That(duty.Game.Kill(duty.Player, cause), Is.True);
            var issue = duty.Game.LastRun!.Issues.Single();
            Assert.That(ZhTw.Text(issue.Reason), Is.EqualTo("Fire（減傷不足）"));
            Assert.That(issue.Target, Is.EqualTo("You"));
            Assert.That(issue.Role, Is.EqualTo(duty.Player.Role.ToString()));
            Assert.That(issue.Description, Is.EqualTo($"You died: {cause}"));
            Assert.That(((CapturedChat)(object)chat).Messages, Does.Contain($"[AnoMech] You died: {cause}"));
            Assert.That(sent, Is.EqualTo(cause));
            var wire = JsonSerializer.Serialize<MpMessage>(new RoleKilledMessage(duty.Player.Role, sent!));
            Assert.That(JsonSerializer.Deserialize<MpMessage>(wire), Is.EqualTo(new RoleKilledMessage(duty.Player.Role, cause)));
            Assert.That(JsonSerializer.Serialize(issue), Is.EqualTo(JsonSerializer.Serialize(new { issue.Time, issue.Description, issue.IsPlayer })));
            Assert.That(((TraceLog)(object)Plugin.Log).Lines.Any(line => line.Contains($" -- {cause}")), Is.True);
        }
        finally
        {
            DalamudServices.Install(nameof(Plugin.ChatGui), previous);
        }
    }

    [Test]
    public void EnablingKeepGoingAfterDeathDoesNotLabelTheWipeAsSpared()
    {
        using var lobby = new DisconnectedLobby();
        using var duty = new DutyHarness();
        duty.Start();
        Assert.That(duty.Game.Kill(duty.Player, "test"), Is.True);
        Plugin.Config.KeepGoingAfterHits = true;
        duty.Frame();
        var lines = ((TraceLog)(object)Plugin.Log).Lines;
        Assert.That(lines.Single(line => line.Contains("] result at ")), Does.Contain("wiped:").And.Not.Contain("godmode on"));
    }

    [Test]
    public void KeepGoingDoesNotProtectTheHost()
    {
        using var duty = new DutyHarness();
        Plugin.Config.KeepGoingAfterHits = true;
        duty.Start(SessionMode.Host);
        Assert.That(duty.Game.Kill(duty.Player, "test"), Is.True);
        Assert.That(duty.Game.PracticeIssues, Is.Empty);
    }

    [Test]
    public void ALethalNumericHitKillsAndGodmodeLeavesAWayBack()
    {
        using var duty = new DutyHarness();
        duty.Start();
        var combat = duty.Combat;
        var member = duty.Member(PartyRole.MeleeDpsA);
        var action = FruActions.PandoraAutoAttack;

        duty.Game.GodMode = true;
        combat.Commit(member, MemberMaxHp * 2);
        combat.DieIfAtZero(member, action);
        Assert.Multiple(() =>
        {
            Assert.That(member.Dead, Is.False);
            Assert.That(combat.Hp(member), Is.EqualTo(1u));
            Assert.That(member.Proxy!.Health, Is.GreaterThan(0u));
        });

        duty.Game.GodMode = false;
        combat.Commit(member, 1);
        combat.DieIfAtZero(member, action);
        Assert.Multiple(() =>
        {
            Assert.That(member.Dead, Is.True);
            Assert.That(member.Proxy!.Health, Is.EqualTo(0u));
        });
    }

    [Test]
    public void APressLandsOnceAndOnlyWhenResolved()
    {
        using var duty = new DutyHarness(PartyRole.PhysRangedDps, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var boss = combat.Boss!;
        var before = combat.BossHp;

        duty.Press(DutyActions.BurstShot, boss, PlayerActionStep.CastStarted);
        duty.Press(DutyActions.BurstShot, boss, PlayerActionStep.Interrupted);
        Assert.That(combat.BossHp, Is.EqualTo(before), "a step short of resolving");

        duty.Press(DutyActions.BurstShot, boss);
        var landed = combat.BossHp;
        AssertHit(before - landed, "Burst Shot");

        duty.Press(DutyActions.BurstShot, boss);
        Assert.That(combat.BossHp, Is.EqualTo(landed), "on its recast");
        Assert.That(duty.AbilityCount(DutyActions.BurstShot), Is.EqualTo(0), "the player's own client plays its animation");
    }

    [Test]
    public void APressNeedsAValidTargetAndRange()
    {
        using var duty = new DutyHarness(PartyRole.MeleeDpsA, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var boss = combat.Boss!;
        var thrust = ActionOf(JobId.Dragoon, DutyActions.TrueThrust);

        Assert.That(combat.Validate(duty.Player, thrust, (ulong)duty.Member(PartyRole.MainTank).GameObjectId), Is.EqualTo(DutyActionRefusal.NoTarget));

        duty.Player.SetPosition(new Vector3(0f, 0f, 15f));
        duty.Frame();
        Assert.That(combat.Validate(duty.Player, thrust, (ulong)boss.GameObjectId), Is.EqualTo(DutyActionRefusal.OutOfRange));
        var before = combat.BossHp;
        duty.Press(DutyActions.TrueThrust, boss);
        Assert.That(combat.BossHp, Is.EqualTo(before));
    }

    [Test]
    public void APressCostsItsManaAndIsRefusedWithoutIt()
    {
        using var duty = new DutyHarness(PartyRole.CasterDps, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var boss = combat.Boss!;
        var player = duty.Player;

        combat.SetMp(player, 100);
        var before = combat.BossHp;
        duty.Press(DutyActions.Fire, boss);
        Assert.Multiple(() =>
        {
            Assert.That(combat.BossHp, Is.EqualTo(before));
            Assert.That(combat.Mp(player), Is.EqualTo(100u));
        });

        combat.SetMp(player, 1_000);
        duty.Press(DutyActions.Fire, boss);
        Assert.Multiple(() =>
        {
            Assert.That(combat.BossHp, Is.EqualTo(before - Weaponskill));
            Assert.That(combat.Mp(player), Is.EqualTo(800u));
        });
    }

    [Test]
    public void APlayerCannotUseAnotherJobsListedAttack()
    {
        const byte samurai = (byte)JobId.Samurai;
        using var duty = new DutyHarness(PartyRole.MeleeDpsA, debugBot: false, job: samurai);
        duty.Start();
        var combat = duty.Combat;
        var before = combat.BossHp;
        duty.Press(DutyActions.TrueThrust, combat.Boss!);
        Assert.That(combat.BossHp, Is.EqualTo(before));
    }

    [Test]
    public void UnlistedSamuraiSkillsDefeatFatebreakerAfterTheBotsAreDown()
    {
        const uint gyofu = 36963, gekko = 7481;
        using var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.MeleeDpsA, debugBot: false, job: (byte)JobId.Samurai)
        {
            SelectedAi = null,
        };
        ((FruP1FatebreakerScenario)duty.Scenario).Overrides.BossMaxHp = 10_000;
        duty.Start();
        duty.KillAllBots();
        duty.Game.GodMode = true;
        var combat = duty.Combat;
        var boss = combat.Boss!;
        var before = combat.BossHp;
        var barBefore = boss.Proxy!.Health;
        Assert.That(before, Is.GreaterThan(Weaponskill));

        duty.Player.SetPosition(new Vector3(0f, 0f, 18f));
        duty.Frame();
        duty.Press(gyofu, boss);
        Assert.That(combat.BossHp, Is.EqualTo(before), "out of reach");

        duty.Player.SetPosition(new Vector3(0f, 0f, 2f));
        duty.Frame();
        duty.Press(gyofu, boss);
        Assert.Multiple(() =>
        {
            AssertHit(before - combat.BossHp, "Gyofu");
            Assert.That(boss.Proxy!.Health, Is.LessThan(barBefore));
        });
        for (var i = 0; i < 9 && !combat.BossDefeated; i++)
        {
            duty.RunFor(DutyActions.GcdSeconds);
            duty.Press(gekko, boss);
        }
        duty.Frame();
        Assert.Multiple(() =>
        {
            Assert.That(combat.BossHp, Is.Zero);
            Assert.That(boss.Dead, Is.True);
            Assert.That(combat.Closed, Is.True);
        });
    }

    [Test]
    public void EveryCombatJobAndClassDealsAndDisplaysDamage()
    {
        (JobId Job, uint ActionId)[] attacks =
        [
            (JobId.Gladiator, 9), (JobId.Pugilist, 53), (JobId.Marauder, 31), (JobId.Lancer, 75),
            (JobId.Archer, 97), (JobId.Conjurer, 119), (JobId.Thaumaturge, 141), (JobId.Arcanist, 163), (JobId.Rogue, 2240),
            (JobId.Paladin, 3539), (JobId.Monk, 74), (JobId.Warrior, 3549), (JobId.Dragoon, 25771),
            (JobId.Bard, 16495), (JobId.WhiteMage, 25859), (JobId.BlackMage, 3577), (JobId.Summoner, 3579),
            (JobId.Scholar, 25865), (JobId.Ninja, 2240), (JobId.Machinist, 16498), (JobId.DarkKnight, 3632),
            (JobId.Astrologian, 25871), (JobId.Samurai, 36963), (JobId.RedMage, 37004), (JobId.BlueMage, 11385),
            (JobId.Gunbreaker, 16137), (JobId.Dancer, 15989), (JobId.Reaper, 24373), (JobId.Sage, 24312),
            (JobId.Viper, 34606), (JobId.Pictomancer, 34650), (JobId.Beastmaster, 44879),
        ];
        Assert.That(attacks.Select(a => a.Job), Is.EquivalentTo(Enum.GetValues<JobId>().Where(job => job != JobId.Adventurer)));
        foreach (var (job, actionId) in attacks)
        {
            using var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.MeleeDpsA, debugBot: false, job: (byte)job)
            {
                SelectedAi = null,
            };
            duty.Start();
            var combat = duty.Combat;
            var boss = combat.Boss!;
            duty.Player.SetPosition(boss.Position + 2f * Vector3.UnitZ);
            duty.Frame();

            var before = combat.BossHp;
            var action = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)boss.GameObjectId)
            {
                SourceSequence = 37,
            };
            duty.Fake.UserActions.Act(action);
            ActionEffectHandler.Send(action, ComboRole.Starter);

            var packet = ((FakeBattleChara)duty.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect;
            var target = (FakeBattleChara)boss.Proxy!;
            var damage = packet?.Targets?.Single().Effects?.Single(e => e.Type == 3);
            Assert.Multiple(() =>
            {
                Assert.That(combat.BossHp, Is.EqualTo(before - damage?.Value), $"{job} skill {actionId}");
                Assert.That(packet?.SourceSequence, Is.EqualTo(37), job.ToString());
                Assert.That(packet?.Targets?.Single().Id, Is.EqualTo(boss.GameObjectId), job.ToString());
                Assert.That(damage is { } shown && CombatStatsTests.RollsTo(shown.Value, Weaponskill, shown.Param0, CombatStats.Baseline), Is.True,
                    $"{job}: one roll of the flags it shows");
                Assert.That(packet?.Targets?.Single().Effects?.Count(e => e.Type == 0x1B), Is.EqualTo(1), job.ToString());
                Assert.That(target.LastEffectResult?.TargetIndex, Is.Zero, job.ToString());
                Assert.That(target.LastEffectResult?.Health, Is.EqualTo(target.Health), job.ToString());
            });
        }
    }

    // The HP a hit took, one of the base's rolls at the player's baseline (CombatStats.Roll), whatever flags it rolled.
    private static void AssertHit(uint lost, string message, uint baseAmount = Weaponskill)
        => Assert.That(CombatStatsTests.HitsTo(lost, baseAmount, CombatStats.Baseline), Is.True, $"{message}: {lost} is one of {baseAmount}'s rolls");

    // 7.58 replays: every Midare Setsugekka hit is critical (0x20), every Inner Chaos hit critical and direct (0x60). At the
    // baseline's ×1.4 and no chance of a direct hit of its own, that is 1,400 or 1,750 before the ±5% spread.
    [TestCase(JobId.Samurai, 7487u, (byte)0x20, 1_400u)]
    [TestCase(JobId.Warrior, 16465u, (byte)0x60, 1_750u)]
    public void AGuaranteedCriticalOrDirectHitDealsMoreAndShowsItsFlags(JobId job, uint actionId, byte flags, uint amount)
    {
        using var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.MeleeDpsA, debugBot: false, job: (byte)job)
        {
            SelectedAi = null,
        };
        duty.Start();
        var combat = duty.Combat;
        var boss = combat.Boss!;
        duty.Player.SetPosition(boss.Position + 2f * Vector3.UnitZ);
        duty.Frame();
        var before = combat.BossHp;
        var action = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)boss.GameObjectId) { SourceSequence = 37 };
        duty.Fake.UserActions.Act(action);
        ActionEffectHandler.Send(action, ComboRole.None);
        var damage = ((FakeBattleChara)duty.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect?.Targets?.Single().Effects?.Single(e => e.Type == 3);
        Assert.Multiple(() =>
        {
            Assert.That(combat.BossHp, Is.EqualTo(before - damage?.Value));
            Assert.That(Enumerable.Range(95, 11).Select(spread => (ushort)(amount * spread / 100)), Does.Contain(damage?.Value));
            Assert.That(damage?.Param0, Is.EqualTo(flags));
        });
    }

    // Bootshine, Leaping Opo and Shadow of the Destroyer are critical only under the Opo-opo form bonus the ledger
    // holds from the presses it took: Opo-opo Form until another form replaces it, each of Perfect Balance's three
    // weaponskills, or Formless Fist until a weaponskill spends it.
    [Test]
    public void AMonksOpoOpoHitIsCriticalOnlyUnderTheFormBonusTheLedgerHolds()
    {
        const uint snapPunch = 56, perfectBalance = 69, formShift = 4262, shadowOfTheDestroyer = 25767;
        using var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.MeleeDpsA, debugBot: false, job: (byte)JobId.Monk)
        {
            SelectedAi = null,
        };
        duty.Start();
        duty.Game.GodMode = true;
        duty.KillAllBots();
        var combat = duty.Combat;
        var boss = combat.Boss!;
        duty.Player.SetPosition(boss.Position + 2f * Vector3.UnitZ);
        duty.Frame();
        var gcd = ActionOf(JobId.Monk, DutyActions.LeapingOpo);
        // The HP a press took and the flags it listed, each hit one roll of them.
        (uint Dealt, byte Flags) Hit(uint actionId, SimCharacter target)
        {
            duty.RunUntil(() => combat.Cooldown(duty.Player, gcd) <= 0f, 5f, "the GCD");
            var before = combat.BossHp;
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)target.GameObjectId);
            duty.Fake.UserActions.Act(press);
            var flags = press.DamageHits is [var only] ? only.HitFlags : (byte)0;
            Assert.That(before == combat.BossHp || CombatStatsTests.RollsTo(before - combat.BossHp, Weaponskill, flags, CombatStats.Baseline), Is.True);
            return (before - combat.BossHp, flags);
        }

        (uint Dealt, byte Flags)[] dealt =
        [
            Hit(DutyActions.Bootshine, boss), Hit(snapPunch, boss), Hit(DutyActions.Bootshine, boss), Hit(DutyActions.LeapingOpo, boss),
            Hit(perfectBalance, duty.Player), Hit(DutyActions.LeapingOpo, boss), Hit(DutyActions.LeapingOpo, boss), Hit(DutyActions.LeapingOpo, boss),
            Hit(DutyActions.LeapingOpo, boss), Hit(formShift, duty.Player), Hit(shadowOfTheDestroyer, duty.Player), Hit(shadowOfTheDestroyer, duty.Player),
        ];
        // The form bonus forces the critical; this seed's other hits roll none of the baseline's 5% of their own.
        const byte critical = ActionEffectEntry.CriticalHit;
        Assert.Multiple(() =>
        {
            Assert.That(dealt.Select(hit => hit.Dealt > 0), Is.EqualTo(new[] { true, true, true, true, false, true, true, true, true, false, true, true }));
            Assert.That(dealt.Select(hit => hit.Flags), Is.EqualTo(new byte[]
            {
                0, 0, critical, 0,
                0, critical, critical, critical,
                0, 0, critical, 0,
            }));
        });
    }

    // Reassembled makes the next weaponskill that releases critical and direct on every hit. A press with nothing to
    // aim at, another job's weaponskill, an ability, or Full Metal Field (critical and direct by itself) leaves it
    // for the next one.
    [Test]
    public void ReassembleCarriesToTheNextReleasedWeaponskillOnEveryHitPastFullMetalField()
    {
        const uint reassemble = 2876, doubleCheck = 36979, excavator = 36981;
        using var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.MeleeDpsA, debugBot: false, job: (byte)JobId.Machinist)
        {
            SelectedAi = null,
        };
        duty.Start();
        duty.Game.GodMode = true;
        duty.KillAllBots();
        var combat = duty.Combat;
        var boss = combat.Boss!;
        var near = boss.Position + 2f * Vector3.UnitZ;
        duty.Player.SetPosition(near);
        SimEnemy Crystal(Vector3 at)
        {
            var crystal = duty.Game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.CrystalOfLight, BNpcNameId.CrystalOfLight,
                Targetable: true, Placement: new Placement(at, 0f)))!;
            combat.AddTarget(crystal, 100_000);
            return crystal;
        }
        var aimed = Crystal(near + new Vector3(3f, 0f, 0f));
        var beside = Crystal(near + new Vector3(3f, 0f, 2f));
        duty.Frame();
        // What a press took from the two crystals and the flags it listed on them; every hit it listed, the boss's too, one
        // roll of its own flags.
        (uint[] Dealt, byte[] Flags) Dealt(uint actionId, ulong targetId, uint amount = 0)
        {
            uint[] before = [combat.TargetHp(aimed)!.Value, combat.TargetHp(beside)!.Value];
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, targetId);
            duty.Fake.UserActions.Act(press);
            var listed = press.DamageHits ?? [];
            Assert.That(listed.Select(hit => CombatStatsTests.RollsTo(hit.Amount, amount, hit.HitFlags, CombatStats.Baseline)), Is.All.True);
            byte FlagsOn(SimEnemy crystal) => listed.Find(hit => hit.Target.EntityId == crystal.EntityId).HitFlags;
            return ([before[0] - combat.TargetHp(aimed)!.Value, before[1] - combat.TargetHp(beside)!.Value], [FlagsOn(aimed), FlagsOn(beside)]);
        }

        duty.Press(reassemble, duty.Player);
        var at = (ulong)aimed.GameObjectId;
        const byte both = ActionEffectEntry.CriticalHit | ActionEffectEntry.DirectHit;
        var dealt = new[]
        {
            Dealt(excavator, 0), Dealt(DutyActions.Bootshine, at), Dealt(doubleCheck, at, Weaponskill / 2), Dealt(DutyActions.FullMetalField, at, Weaponskill),
            Dealt(excavator, at, Weaponskill), Dealt(excavator, at, Weaponskill),
        };

        Assert.Multiple(() =>
        {
            Assert.That(dealt.Take(2).Select(press => press.Dealt), Is.All.EqualTo(new uint[] { 0, 0 }), "nothing released");
            Assert.That(dealt.Skip(2).Select(press => press.Dealt), Is.All.All.GreaterThan(0u), "the rest hit both crystals");
            Assert.That(dealt.Select(press => press.Flags.All(f => (f & both) == both)), Is.EqualTo(new[] { false, false, false, true, true, false }),
                "critical and direct on every hit of Full Metal Field and the next weaponskill, and no further");
        });
    }

    // Life Surge makes the next weaponskill critical and heals its caster by the prototype's 18.91% of what that hit
    // dealt (of its rolled critical, or 1 of the 1 HP a target had left), up to max HP. The heal is on the hit's own
    // entry at source (Heal, Param4 0x80); the caster's EffectResult carries its HP and names the target and index.
    // The weaponskill's DoT ticks its own rolls and heals nothing.
    [TestCase(100_000u, 100_000u)]
    [TestCase(1u, 100_000u)]
    [TestCase(199_900u, 100_000u)]
    [TestCase(100_000u, 1u)]
    public void ALifeSurgedWeaponskillIsCriticalAndHealsItsCasterAtSourceButNotItsDot(uint casterHp, uint targetHp)
    {
        const uint lifeSurge = 83, chaoticSpring = 25772;
        const ushort lifeSurged = 116;
        DutyCombat.IsComboContinuation = _ => true;
        try
        {
            using var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.MeleeDpsA, debugBot: false, job: (byte)JobId.Dragoon)
            {
                SelectedAi = null,
            };
            duty.Start();
            duty.Game.GodMode = true;
            duty.KillAllBots();
            var combat = duty.Combat;
            var player = duty.Player;
            var near = combat.Boss!.Position + 2f * Vector3.UnitZ;
            player.SetPosition(near);
            var crystal = duty.Game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.CrystalOfLight, BNpcNameId.CrystalOfLight,
                Targetable: true, Placement: new Placement(near + Vector3.UnitX, 0f)))!;
            combat.AddTarget(crystal, targetHp);
            duty.Frame();
            combat.SetHp(player, casterHp);
            duty.Press(lifeSurge, player);
            var surged = player.HasStatus(lifeSurged);
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, chaoticSpring, (ulong)crystal.GameObjectId)
                { LocalEffectScheduled = true };
            duty.Fake.UserActions.Act(press);
            new ActionEffectHandler().OnAction(press);
            var proxy = (FakeBattleChara)player.Proxy!;
            var afterHit = (Caster: combat.Hp(player), Shown: proxy.Health, Target: combat.TargetHp(crystal) ?? 0u);
            duty.RunFor(7f);

            var target = proxy.LastLocalActionEffect?.Targets?.Single();
            var results = duty.Fake.BattleCharas.EffectResults;
            var atSource = results.Where(r => r.Character == proxy.EntityId && r.Entity != r.Character).ToList();
            var caster = atSource[0];
            var max = combat.MaxHp(player)!.Value;
            var dealt = targetHp - afterHit.Target;
            var heal = System.Math.Max(1u, (uint)System.Math.Round(dealt * 0.1891));
            var ticks = duty.Fake.Timeline.Rows.Where(row => row["kind"] == "ac" && row["id"] == "0x605" && row["actor"] == DutyHarness.Id(crystal))
                .Select(row => Convert.ToUInt32(row["p"].Split(',')[1], 16)).ToList();
            Assert.Multiple(() =>
            {
                Assert.That((surged, player.HasStatus(lifeSurged)), Is.EqualTo((true, false)), "granted, then spent");
                Assert.That(targetHp == 1 ? dealt == 1 : CombatStatsTests.RollsTo(dealt, Weaponskill, ActionEffectEntry.CriticalHit, CombatStats.Baseline), Is.True,
                    "a critical of its own roll");
                Assert.That(afterHit.Caster, Is.EqualTo(System.Math.Min(max, casterHp + heal)));
                Assert.That(target?.Id, Is.EqualTo(crystal.Proxy!.GameObjectId), "the heal is no target of its own");
                Assert.That(target?.Effects?.Take(2).Select(e => (e.Type, e.Param0, e.Param4, e.Value)),
                    Is.EqualTo(new[] { ((byte)0x03, (byte)0x20, (byte)0, (ushort)dealt), ((byte)0x04, (byte)0, (byte)0x80, (ushort)heal) }));
                Assert.That((caster.TargetIndex, caster.Entity, caster.Health), Is.EqualTo(((byte)0, crystal.Proxy!.EntityId, afterHit.Shown)));
                Assert.That(results.Where(r => r.Sequence == caster.Sequence && r.TargetIndex == 0).Select(r => (r.Character, r.Entity)),
                    Is.EquivalentTo(new[] { (proxy.EntityId, crystal.Proxy!.EntityId), (crystal.Proxy!.EntityId, crystal.Proxy!.EntityId) }));
                Assert.That(atSource, Has.Count.EqualTo(1), "the DoT heals nothing");
                Assert.That((ticks.Count > 0, ticks.All(tick => CombatStatsTests.TicksTo(tick, 150, CombatStats.Baseline)), afterHit.Target - (combat.TargetHp(crystal) ?? 0u)),
                    Is.EqualTo((targetHp > dealt, true, (uint)ticks.Sum(tick => (long)tick))), "ticks of 150's own rolls");
            });
        }
        finally
        {
            DutyCombat.IsComboContinuation = PlayerCombo.IsActiveContinuation;
        }
    }

    // A Life Surged True Thrust, the Dragoon's listed one or the Lancer's from its row, is critical and heals its caster
    // at source. On an enemy already held at an HP floor it still lists its whole critical, as the 7.58 replays' 1 HP
    // Oracle took 57,925, while the ledger keeps the floor and heals the least, 1. One that brings the enemy down to
    // its floor lists and heals by what it took. Null: the rolled critical, its share of it, what it leaves.
    [TestCase(JobId.Dragoon, false, 1u, 1u, null, 1u, 1u)]
    [TestCase(JobId.Lancer, false, 1u, 1u, null, 1u, 1u)]
    [TestCase(JobId.Dragoon, true, 1u, 1u, null, 1u, 1u)]
    [TestCase(JobId.Lancer, false, 101u, 1u, 100u, 19u, 1u)]
    [TestCase(JobId.Lancer, false, 100_000u, 0u, null, null, null)]
    public void ALifeSurgedTrueThrustIsCriticalAndHealsAtSourceDownToAnHpFloor(JobId job, bool onBoss, uint hp, uint floor, uint? shown, uint? heal, uint? left)
    {
        const uint lifeSurge = 83, trueThrust = 75;
        const ushort lifeSurged = 116;
        using var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.MeleeDpsA, debugBot: false, job: (byte)job)
        {
            SelectedAi = null,
        };
        duty.Start();
        duty.Game.GodMode = true;
        duty.KillAllBots();
        var combat = duty.Combat;
        var player = duty.Player;
        var boss = combat.Boss!;
        var near = boss.Position + 2f * Vector3.UnitZ;
        player.SetPosition(near);
        var target = boss;
        if (onBoss)
        {
            combat.BindBoss(boss, floor);
            combat.DealBossDamage(combat.BossHp - hp);
        }
        else
        {
            target = duty.Game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.CrystalOfLight, BNpcNameId.CrystalOfLight,
                Targetable: true, Placement: new Placement(near + Vector3.UnitX, 0f)))!;
            combat.AddTarget(target, hp, hpFloor: floor);
        }
        duty.Frame();
        combat.SetHp(player, 100_000);
        duty.Press(lifeSurge, player);
        var surged = player.HasStatus(lifeSurged);
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, trueThrust, (ulong)target.GameObjectId)
            { LocalEffectScheduled = true };
        duty.Fake.UserActions.Act(press);
        new ActionEffectHandler().OnAction(press);

        var listed = ((FakeBattleChara)player.Proxy!).LastLocalActionEffect?.Targets?.Single();
        var critical = listed!.Value.Effects![0].Value;
        var expectedShown = shown ?? critical;
        var expectedHeal = heal ?? System.Math.Max(1u, (uint)System.Math.Round(critical * 0.1891));
        Assert.Multiple(() =>
        {
            Assert.That((surged, player.HasStatus(lifeSurged)), Is.EqualTo((true, false)), "granted, then spent");
            Assert.That(shown is not null || CombatStatsTests.RollsTo(critical, Weaponskill, ActionEffectEntry.CriticalHit, CombatStats.Baseline), Is.True,
                "its whole critical, one of its rolls");
            Assert.That(onBoss ? combat.BossHp : combat.TargetHp(target), Is.EqualTo(left ?? hp - critical));
            Assert.That((combat.BossDefeated, target.Dead), Is.EqualTo((false, false)), "the floor holds");
            Assert.That(listed?.Id, Is.EqualTo(target.Proxy!.GameObjectId));
            Assert.That(listed?.Effects?.Take(2).Select(e => (e.Type, e.Param0, e.Param4, e.Value)),
                Is.EqualTo(new[] { ((byte)0x03, (byte)0x20, (byte)0, (ushort)expectedShown), ((byte)0x04, (byte)0, (byte)0x80, (ushort)expectedHeal) }));
            Assert.That(combat.Hp(player), Is.EqualTo(100_000u + expectedHeal));
        });
    }

    // Each healer's Esuna (7568) lists, on the ally it was aimed at, the one status there the sheet lets it dispel (0x10,
    // the status id, then its marker) and takes it off with a Full EffectResult that clears its slot about 1.11s later,
    // with no LoseEffect. A refresh of that status in place, a new one of the same id, or one that runs out while the
    // result waits is not what it listed and stays; with nothing to take it lists a zero 0x08 and sends no result.
    [TestCase(JobId.WhiteMage)]
    [TestCase(JobId.Scholar)]
    [TestCase(JobId.Astrologian)]
    [TestCase(JobId.Sage)]
    public void AnEsunaTakesOnlyTheApplicationItListedWithAFullResultAboutASecondLater(JobId job)
    {
        const ushort vuln = StatusId.PhysicalVulnerabilityUpDispellable, rampart = 1191;
        using var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.RegenHealer, debugBot: false, job: (byte)job)
        {
            SelectedAi = null,
        };
        duty.Start();
        duty.Game.GodMode = true;
        var combat = duty.Combat;
        var player = duty.Player;
        var tank = duty.Member(PartyRole.MainTank);
        foreach (var member in duty.Game.World.Party.AllMembers().Where(m => m is not SimPlayer && m != tank).ToList())
            member.Die(SimCharacterDeathExtensions.Environment, "test");
        player.SetPosition(tank.Position + 10f * Vector3.UnitX);
        duty.Frame();
        var esuna = DutyActions.Find(job, DutyActions.Esuna)!;
        var proxy = (FakeBattleChara)player.Proxy!;
        var cleared = duty.Fake.BattleCharas.EffectResults.Where(r => r.ClearedSlot is not null);
        int LoseEffects() => duty.Fake.Timeline.Rows.Count(row => row["kind"] == "ac" && row["id"] == "0x15");
        PlayerAction Esuna(bool released = true)
        {
            duty.RunUntil(() => combat.Cooldown(player, esuna) <= 0f, 3f, "the GCD");
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.Esuna, (ulong)tank.GameObjectId)
                { LocalEffectScheduled = true };
            duty.Fake.UserActions.Act(press);
            if (released) new ActionEffectHandler().OnAction(press);
            return press;
        }
        IEnumerable<(byte, byte, ushort)> Listed() => proxy.LastLocalActionEffect!.Value.Targets!.Single().Effects!.Select(e => (e.Type, e.Param4, e.Value));

        tank.AddStatus(rampart, 60f);
        var held = tank.AddStatus(vuln, 15f)!;
        var mp = combat.Mp(player);
        var losesBefore = LoseEffects();
        var taking = Esuna();
        var spent = mp - combat.Mp(player);
        var effect = proxy.LastLocalActionEffect!.Value;
        var listed = (effect.AnimationTarget == tank.GameObjectId, effect.Targets!.Single().Id == tank.GameObjectId, Listed().ToArray());
        var pressedAt = duty.Game.World.Events.Elapsed;
        duty.RunFor(1.05f);
        var waiting = (tank.HasStatus(vuln), cleared.Count());
        duty.RunUntil(() => !tank.HasStatus(vuln), 0.2f, "Esuna's result");
        var tookAfter = duty.Game.World.Events.Elapsed - pressedAt;
        var result = cleared.ToArray();
        var health = tank.Proxy!.Health;
        var losesAfter = LoseEffects();

        var refreshed = tank.AddStatus(vuln, 15f)!;
        Esuna();
        duty.RunFor(0.5f);
        var inPlace = ReferenceEquals(tank.AddStatus(vuln, 15f), refreshed);
        duty.RunFor(1f);
        var keptRefreshed = tank.FindStatus(vuln) == refreshed;

        Esuna();
        duty.RunFor(0.5f);
        tank.RemoveStatus(vuln);
        var renewed = tank.AddStatus(vuln, 15f)!;
        duty.RunFor(1f);
        var keptRenewed = tank.FindStatus(vuln) == renewed;

        tank.RemoveStatus(vuln);
        tank.AddStatus(vuln, 1f);
        Esuna();
        duty.RunFor(1.5f);
        var expired = tank.HasStatus(vuln);

        var unsentHeld = tank.AddStatus(vuln, 15f)!;
        var unsent = Esuna(released: false);
        duty.RunFor(1.5f);
        var keptUnsent = (unsent.Dispel?.StatusId, unsent.Dispel?.Sequence, tank.FindStatus(vuln) == unsentHeld);
        tank.RemoveStatus(vuln);

        var nothing = Esuna();
        var listedNothing = Listed().ToArray();
        duty.RunFor(1.5f);

        (byte, byte, ushort) marker = (0x1B, 0x80, (ushort)DutyActions.Esuna);
        Assert.Multiple(() =>
        {
            Assert.That(spent, Is.EqualTo(400u));
            Assert.That(listed, Is.EqualTo((true, true, new[] { ((byte)0x10, (byte)0, (ushort)vuln), marker })),
                "aimed at and listed on the ally, never its caster");
            Assert.That(effect.AnimationLock, Is.EqualTo(0.6f));
            Assert.That(waiting, Is.EqualTo((true, 0)), "nothing comes off before the result");
            Assert.That(tookAfter, Is.InRange(1.1f, 1.13f));
            Assert.That(result, Is.EqualTo(new[] { (tank.EntityId, taking.Dispel!.Sequence, (byte)0, health, tank.EntityId, (byte?)held.Slot) }),
                "the release's own sequence, index 0, the slot it held");
            Assert.That(taking.Dispel.Sequence, Is.Not.Zero);
            Assert.That(losesAfter, Is.EqualTo(losesBefore), "no LoseEffect beside the Full result");
            Assert.That((inPlace, keptRefreshed, keptRenewed, expired), Is.EqualTo((true, true, true, false)));
            Assert.That(keptUnsent, Is.EqualTo(((ushort?)vuln, (uint?)0u, true)), "accepted but never released: nothing comes off");
            Assert.That(nothing.Dispel?.StatusId, Is.Zero);
            Assert.That(listedNothing, Is.EqualTo(new[] { ((byte)0x08, (byte)0, (ushort)0), marker }));
            Assert.That(cleared.Count(), Is.EqualTo(1), "only the first Esuna took anything");
            Assert.That(tank.HasStatus(rampart), Is.True, "not a status the sheet lets it dispel");
        });
    }

    // The client's own statuses follow the JobActions rows the ledger holds: Full Metal Field leaves Reassembled for
    // the next weaponskill, and a new Monk form replaces the old one.
    [Test]
    public void TheClientsJobActionsKeepReassembledPastFullMetalFieldAndOneMonkForm()
    {
        using var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.MeleeDpsA, debugBot: false, job: (byte)JobId.Machinist)
        {
            SelectedAi = null,
        };
        duty.Start();
        var player = duty.Player;
        var rng = new System.Random(0);
        duty.Fake.UserActions.Enabled = true;
        bool[] Use(uint actionId, params ushort[] statusIds)
        {
            JobActions.ClearStatuses(player, actionId);
            JobActions.ApplyEffects(player, actionId, (ulong)player.GameObjectId, rng);
            return statusIds.Select(player.HasStatus).ToArray();
        }

        Use(2876);
        Assert.Multiple(() =>
        {
            Assert.That(Use(DutyActions.FullMetalField, 851), Is.EqualTo(new[] { true }), "Full Metal Field leaves Reassembled");
            Assert.That(Use(56, 851, 107, 108, 109), Is.EqualTo(new[] { false, true, false, false }), "the next weaponskill spends it; Snap Punch: Opo-opo");
            Assert.That(Use(DutyActions.Bootshine, 107, 108, 109), Is.EqualTo(new[] { false, true, false }), "Bootshine: Raptor alone");
            Assert.That(Use(54, 107, 108, 109), Is.EqualTo(new[] { false, false, true }), "True Strike: Coeurl alone");
        });
    }

    // Reassembled runs on its own clock, as the client's does, through the frame of the Fatebreaker's defeat that
    // hands the ledger to the Usurper: one past its 5s leaves the next weaponskill plain, a shorter one keeps it.
    [TestCase(5.5f, false)]
    [TestCase(2f, true)]
    public void ReassembledRunsOutOnItsOwnClockAcrossTheFatebreakersDefeat(float defeatFrameSeconds, bool held)
    {
        const uint reassemble = 2876, excavator = 36981;
        using var duty = new DutyHarness(typeof(FruP1ToP2Scenario), PartyRole.MeleeDpsA, debugBot: false, job: (byte)JobId.Machinist)
        {
            SelectedAi = null,
        };
        duty.Start();
        duty.Game.GodMode = true;
        duty.KillAllBots();
        var combat = duty.Combat;
        var player = duty.Player;
        duty.Press(reassemble, player);
        combat.DealBossDamage(combat.BossHp);
        duty.Fake.Frame(defeatFrameSeconds, duty.Game.Tick);
        Assert.That(combat.BossDefeated, Is.False, "handed on to the Usurper");

        var crystal = duty.Game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.CrystalOfLight, BNpcNameId.CrystalOfLight,
            Targetable: true, Placement: new Placement(player.Position + 3f * Vector3.UnitX, 0f)))!;
        combat.AddTarget(crystal, 100_000);
        duty.Frame();
        var before = combat.TargetHp(crystal)!.Value;
        var shown = player.HasStatus(851);
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, excavator, (ulong)crystal.GameObjectId);
        duty.Fake.UserActions.Act(press);
        // Reassembled forces both flags; at the baseline a direct hit comes from nothing else.
        const byte both = ActionEffectEntry.CriticalHit | ActionEffectEntry.DirectHit;
        var hit = press.DamageHits!.Single(hit => hit.Target.EntityId == crystal.EntityId);
        Assert.Multiple(() =>
        {
            Assert.That(shown, Is.EqualTo(held), "the client's own Reassembled");
            Assert.That(before - combat.TargetHp(crystal)!.Value, Is.EqualTo(hit.Amount));
            Assert.That(CombatStatsTests.RollsTo(hit.Amount, Weaponskill, hit.HitFlags, CombatStats.Baseline), Is.True);
            Assert.That((hit.HitFlags & both) == both, Is.EqualTo(held));
        });
    }

    // An Esuna released before the Fatebreaker falls takes its status on its own clock through the frame that hands the
    // ledger on, however long: once, with its release's Full EffectResult, before the Usurper stage has begun.
    [Test]
    public void AnEsunaReleasedBeforeTheFatebreakersDefeatTakesItsStatusThroughALongHandOverFrame()
    {
        const ushort vuln = StatusId.PhysicalVulnerabilityUpDispellable;
        using var duty = new DutyHarness(typeof(FruP1ToP2Scenario), PartyRole.RegenHealer, debugBot: false, job: (byte)JobId.WhiteMage)
        {
            SelectedAi = null,
        };
        duty.Start();
        duty.Game.GodMode = true;
        duty.KillAllBots();
        var combat = duty.Combat;
        var player = duty.Player;
        var held = player.AddStatus(vuln, 30f)!;
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.Esuna, (ulong)player.GameObjectId)
            { LocalEffectScheduled = true };
        duty.Fake.UserActions.Act(press);
        new ActionEffectHandler().OnAction(press);
        duty.RunFor(0.5f);
        var waiting = player.HasStatus(vuln);
        combat.DealBossDamage(combat.BossHp);
        duty.Fake.Frame(2f, duty.Game.Tick);
        var handedOn = !combat.BossDefeated;
        var taken = !player.HasStatus(vuln);
        duty.RunFor(1f);
        Assert.Multiple(() =>
        {
            Assert.That((waiting, handedOn, taken), Is.EqualTo((true, true, true)));
            Assert.That(duty.Fake.BattleCharas.EffectResults.Where(r => r.ClearedSlot is not null),
                Is.EqualTo(new[] { (player.EntityId, press.Dispel!.Sequence, (byte)0, player.Proxy!.Health, player.EntityId, (byte?)held.Slot) }));
            Assert.That(press.Dispel.Sequence, Is.Not.Zero);
        });
    }

    [TestCase(JobId.Samurai, AutoAttackHandler.AttackActionId, 2f, true)]
    [TestCase(JobId.Samurai, AutoAttackHandler.AttackActionId, 18f, false)]
    [TestCase(JobId.Bard, AutoAttackHandler.ShotActionId, 18f, true)]
    public void AnAutoAttackSwingDealsItsDamageInReachAndShowsItOnItsOnePacket(JobId job, uint actionId, float distance, bool lands)
    {
        using var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.MeleeDpsA, debugBot: false, job: (byte)job)
        {
            SelectedAi = null,
        };
        duty.Start();
        duty.KillAllBots();
        var combat = duty.Combat;
        var boss = combat.Boss!;
        duty.Player.SetPosition(boss.Position + distance * Vector3.UnitZ);
        duty.Frame();

        var before = combat.BossHp;
        var swing = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)boss.GameObjectId);
        duty.Fake.UserActions.Act(swing);
        AutoAttackHandler.Swing(swing, boss.GameObjectId, 2);

        var packet = ((FakeBattleChara)duty.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect;
        var target = (FakeBattleChara)boss.Proxy!;
        var effects = packet?.Targets?.Single().Effects;
        Assert.Multiple(() =>
        {
            Assert.That(combat.BossHp, Is.EqualTo(lands ? before - effects?.Single(e => e.Type == 3).Value : before));
            Assert.That(duty.AbilityCount(actionId), Is.EqualTo(1), "one swing, one packet");
            Assert.That(packet?.ActionId, Is.EqualTo(actionId));
            Assert.That(packet?.AnimationLock, Is.EqualTo(AutoAttackHandler.SwingLock));
            Assert.That(packet?.AnimationVariation, Is.EqualTo(2));
            Assert.That(packet?.SourceSequence, Is.Zero);
            Assert.That(packet?.Targets?.Single().Id, Is.EqualTo(boss.GameObjectId));
            if (lands)
            {
                var damage = effects!.Single(e => e.Type == 3);
                Assert.That(CombatStatsTests.RollsTo(damage.Value, DutyActions.AutoAttackHit, damage.Param0, CombatStats.Baseline), Is.True, "one roll of its flags");
                Assert.That(target.LastEffectResult?.Health, Is.EqualTo(target.Health));
            }
            else Assert.That(effects, Is.Null, "a swing that dealt nothing is still only its animation");
        });
    }

    [Test]
    public void AnAutoAttacksKillingSwingIsReportedBeforeTheDeath()
    {
        using var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.MeleeDpsA, debugBot: false, job: (byte)JobId.Reaper)
        {
            SelectedAi = null,
        };
        duty.Start();
        duty.KillAllBots();
        duty.Player.SetPosition(new Vector3(12f, 0f, 0f));
        var crystal = SpawnCrystal(duty, new(13f, 0f, 0f), hp: 60);
        var sealedVeil = SpawnCrystal(duty, new(12f, 0f, 1f), invulnerable: true);
        duty.Frame();

        var bossHp = duty.Combat.BossHp;
        var swing = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, AutoAttackHandler.AttackActionId, (ulong)crystal.GameObjectId);
        duty.Fake.UserActions.Act(swing);
        Assert.That(crystal.Dead, Is.False, "the action effect goes out before the death");
        AutoAttackHandler.Swing(swing, crystal.GameObjectId, 0);
        var packet = ((FakeBattleChara)duty.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect;
        var result = ((FakeBattleChara)crystal.Proxy!).LastEffectResult;
        duty.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, AutoAttackHandler.AttackActionId, (ulong)sealedVeil.GameObjectId));
        duty.Frame();

        Assert.Multiple(() =>
        {
            Assert.That(crystal.Dead, Is.True);
            Assert.That(packet?.Targets?.Single().Effects?.Single(e => e.Type == 3).Value, Is.EqualTo(60));
            Assert.That(result?.Health, Is.Zero);
            Assert.That(duty.Combat.TargetHp(sealedVeil), Is.EqualTo(1_000u));
            Assert.That(duty.Combat.BossHp, Is.EqualTo(bossHp));
        });
    }

    [Test]
    public void PlayerAreaAttacksKillOnlyVulnerableCrystalsInTheirShape()
    {
        const uint spinningScythe = 24376;
        using var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.MeleeDpsA, debugBot: false, job: (byte)JobId.Reaper)
        {
            SelectedAi = null,
        };
        duty.Start();
        duty.KillAllBots();
        duty.Player.SetPosition(new Vector3(12f, 0f, 0f));
        var near = SpawnCrystal(duty, new(13f, 0f, 0f));
        var second = SpawnCrystal(duty, new(14f, 0f, 0f), hp: 350);
        var sealedVeil = SpawnCrystal(duty, new(12f, 0f, 1f), invulnerable: true);
        var far = SpawnCrystal(duty, new(-12f, 0f, 0f));
        duty.Frame();

        var bossHp = duty.Combat.BossHp;
        var action = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, spinningScythe, 0) { SourceSequence = 40 };
        duty.Fake.UserActions.Act(action);
        Assert.That(near.Dead, Is.False, "the action effect goes out before the death");
        ActionEffectHandler.Send(action, ComboRole.None);
        var packet = ((FakeBattleChara)duty.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect;
        var nearResult = ((FakeBattleChara)near.Proxy!).LastEffectResult;
        var secondResult = ((FakeBattleChara)second.Proxy!).LastEffectResult;
        duty.Frame();

        Assert.Multiple(() =>
        {
            Assert.That(near.Dead, Is.True);
            Assert.That(second.Dead, Is.True);
            Assert.That(duty.Combat.TargetHp(near), Is.Zero);
            Assert.That(packet?.Targets?.Select(t => t.Effects!.Single(e => e.Type == 3).Value), Is.EqualTo(new ushort[] { 1_000, 350 }));
            Assert.That(nearResult?.Health, Is.Zero);
            Assert.That(secondResult?.Health, Is.Zero);
            Assert.That(secondResult?.Sequence, Is.EqualTo(nearResult?.Sequence));
            Assert.That(secondResult?.TargetIndex, Is.EqualTo(1));
            Assert.That(((FakeBattleChara)sealedVeil.Proxy!).LastEffectResult, Is.Null);
            Assert.That(duty.Combat.TargetHp(sealedVeil), Is.EqualTo(1_000u));
            Assert.That(duty.Combat.TargetHp(far), Is.EqualTo(1_000u));
            Assert.That(duty.Combat.BossHp, Is.EqualTo(bossHp));
        });
    }

    [Test]
    public void GroundSkillsUseTheResolvedLocationAndNeverLandWhenInterrupted()
    {
        const uint bombToss = 11396;
        using var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.CasterDps, debugBot: false, job: (byte)JobId.BlueMage)
        {
            SelectedAi = null,
        };
        duty.Start();
        duty.KillAllBots();
        duty.Player.SetPosition(Vector3.Zero);
        var crystal = SpawnCrystal(duty, new(14f, 0f, 0f));
        duty.Frame();

        var point = duty.Game.World.Coordinates.ToGlobal(crystal.Position);
        var action = new PlayerAction(PlayerActionStep.Interrupted, ActionType.Action, bombToss, 0, GroundTarget: point);
        duty.Fake.UserActions.Act(action);
        duty.Fake.UserActions.Act(action with { Step = PlayerActionStep.Resolved, GroundTarget = null });
        Assert.That(duty.Combat.TargetHp(crystal), Is.EqualTo(1_000u));

        duty.Fake.UserActions.Act(action with { Step = PlayerActionStep.Resolved });
        Assert.That(crystal.Dead, Is.True);
    }

    private static SimEnemy SpawnCrystal(DutyHarness duty, Vector3 position, bool invulnerable = false, uint hp = 1_000)
    {
        var crystal = duty.Game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.CrystalOfLight, BNpcNameId.CrystalOfLight,
            Targetable: true, Placement: new Placement(position, 0f)))!;
        duty.Combat.AddTarget(crystal, hp, invulnerable);
        return crystal;
    }

    [TestCase(PartyRole.PhysRangedDps, DutyActions.BurstShot)]
    [TestCase(PartyRole.CasterDps, DutyActions.Fire)]
    public void ABotsKillingHitShowsItsDamageAndConfirmationBeforeTheDeath(PartyRole role, uint actionId)
    {
        using var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.RegenHealer, debugBot: false)
        {
            SelectedAi = null,
        };
        duty.Start();
        var bot = duty.Member(role);
        var crystal = SpawnCrystal(duty, bot.Position + new Vector3(2f, 0f, 0f), hp: 60);
        duty.Frame();
        duty.Combat.SetFocus(bot, crystal);
        IEnumerable<Dictionary<string, string>> Hits() => duty.AbilityRows(actionId).Where(row => row["target"] == DutyHarness.Id(crystal));
        // The ledger alone, so nothing deferred to the world's events has run yet.
        for (var t = 0f; !Hits().Any(); t += DutyHarness.FrameSeconds)
        {
            if (t > 6f) Assert.Fail("Gave up waiting for the bot's hit on the crystal.");
            duty.Combat.Tick(DutyHarness.FrameSeconds);
        }
        var result = ((FakeBattleChara)crystal.Proxy!).LastEffectResult;
        Assert.That(crystal.Dead, Is.False, "the action effect and its confirmation go out before the death");
        duty.Frame();

        Assert.Multiple(() =>
        {
            Assert.That(Hits().Count(), Is.EqualTo(1));
            Assert.That(Hits().Single()["damage_type"], Is.Not.Empty);
            Assert.That(result?.Health, Is.Zero);
            Assert.That(result is { } confirmed ? duty.Fake.BattleCharas.TakeEffect(confirmed.Sequence) : null, Is.EqualTo((bot.EntityId, actionId)));
            Assert.That(duty.Combat.TargetHp(crystal), Is.Zero);
            Assert.That(crystal.Dead, Is.True);
        });
    }

    [Test]
    public void BotDamageIsNamedActionsNotAPassiveTick()
    {
        using var duty = new DutyHarness(PartyRole.CasterDps, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        duty.RunFor(8f);

        var lost = combat.Tuning.BossMaxHp - combat.BossHp;
        // Each bot release's damage entry, as it showed it: one roll of its flags at the baseline.
        var shown = DutyActions.All.Where(a => a.Kind == DutyActionKind.Damage).SelectMany(a => duty.AbilityRows(a.ActionId))
            .SelectMany(row => row["damage"].Split('/', StringSplitOptions.RemoveEmptyEntries))
            .Select(entry => (Value: uint.Parse(entry.Split(':')[0]), Flags: Convert.ToByte(entry.Split(':')[1], 16))).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(lost, Is.GreaterThan(0u));
            Assert.That(shown.Select(hit => CombatStatsTests.RollsTo(hit.Value, Weaponskill, hit.Flags, CombatStats.Baseline)), Is.All.True);
            Assert.That(lost, Is.EqualTo(shown.Sum(hit => (long)hit.Value)));
        });
    }

    [Test]
    public void AHumanIsNeverPressedFor()
    {
        using var duty = new DutyHarness(PartyRole.PhysRangedDps, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var shot = ActionOf(JobId.Bard, DutyActions.BurstShot);
        duty.RunFor(6f);
        Assert.Multiple(() =>
        {
            Assert.That(combat.Cooldown(duty.Player, shot), Is.EqualTo(0f));
            Assert.That(duty.AbilityCount(DutyActions.BurstShot), Is.EqualTo(0));
        });
    }

    [Test]
    public void MovingLosesAHardCastAndItsCostButNotTheGcd()
    {
        using var duty = new DutyHarness(PartyRole.RegenHealer, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var mage = duty.Member(PartyRole.CasterDps);
        var fire = ActionOf(JobId.BlackMage, DutyActions.Fire);
        duty.RunUntil(() => combat.IsCasting(mage), 5f, "the bot's cast");
        var mana = combat.Mp(mage);

        mage.SetPosition(mage.Position + new Vector3(3f, 0f, 0f));
        combat.Tick(DutyHarness.FrameSeconds);

        Assert.Multiple(() =>
        {
            Assert.That(combat.IsCasting(mage), Is.False);
            Assert.That(combat.Mp(mage), Is.EqualTo(mana));
            Assert.That(combat.Cooldown(mage, fire), Is.EqualTo(0f));
        });
    }

    [Test]
    public void AFinishedHardCastCostsAndLands()
    {
        using var duty = new DutyHarness(PartyRole.RegenHealer, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var mage = duty.Member(PartyRole.CasterDps);
        var mana = combat.Mp(mage)!.Value;
        duty.RunUntil(() => combat.Mp(mage) < mana, 6f, "the cast to land");
        Assert.That(duty.AbilityCount(DutyActions.Fire), Is.GreaterThan(0));
    }

    [Test]
    public void NothingLandsOnceTheCombatHasClosed()
    {
        using var duty = new DutyHarness();
        duty.Start();
        var combat = duty.Combat;
        var member = duty.Member(PartyRole.MeleeDpsA);
        combat.DealBossDamage(combat.BossHp);
        duty.Frame();

        combat.Commit(member, 50_000);

        Assert.Multiple(() =>
        {
            Assert.That(combat.Closed, Is.True);
            Assert.That(combat.BossDefeated, Is.True);
            Assert.That(combat.Hp(member), Is.EqualTo(MemberMaxHp));
        });
    }

    [Test]
    public void NoActionLandsOnceTheBossHasFallen()
    {
        using var duty = new DutyHarness(PartyRole.RegenHealer, debugBot: false);
        duty.Start();
        var combat = duty.Combat;
        var member = duty.Member(PartyRole.MeleeDpsA);
        combat.Commit(member, 40_000);
        combat.DealBossDamage(combat.BossHp);

        duty.Press(DutyActions.CureII, member);

        Assert.Multiple(() =>
        {
            Assert.That(combat.ActionsOver, Is.True);
            Assert.That(combat.Closed, Is.False);
            Assert.That(combat.Hp(member), Is.EqualTo(MemberMaxHp - 40_000));
        });
    }
}
