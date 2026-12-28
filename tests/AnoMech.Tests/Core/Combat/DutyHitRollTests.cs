using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.P1Fatebreaker;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

// The host's critical, direct and spread rolls on the hits its ledger lands, from the seat's own stats.
public class DutyHitRollTests
{
    private const uint Weaponskill = 1_000;
    private const uint Yukikaze = 7480, Midare = 7487, Higanbana = 7489;
    private const uint HiganbanaTick = 170;
    private static readonly CombatStats Rdm = new(CombatStats.SupportedLevel, 3_426, 1_986, CombatStatsSource.Synced);

    private static DutyHarness Start(JobId job, CombatStats? stats)
    {
        var duty = new DutyHarness(typeof(FruP1FatebreakerScenario), PartyRole.MeleeDpsA, debugBot: false, job: (byte)job)
        {
            SelectedAi = null,
        };
        duty.Fake.Zone.CombatStats = stats;
        duty.Start();
        duty.KillAllBots();
        duty.Player.SetPosition(duty.Combat.Boss!.Position + 2f * Vector3.UnitZ);
        duty.Frame();
        return duty;
    }

    private static void Run(DutyHarness duty, float seconds)
    {
        for (var i = 0; i < seconds / 0.5f; i++) duty.Combat.Tick(0.5f);
    }

    private static uint[] Ticks(DutyHarness duty, SimCharacter target)
        => duty.Fake.Timeline.Rows.Where(row => row["kind"] == "ac" && row["id"] == "0x605" && row["actor"] == DutyHarness.Id(target))
            .Select(row => Convert.ToUInt32(row["p"].Split(',')[1], 16)).ToArray();

    // A press as the local client sends it, its effect shown: what the ledger took, listed and the wire carried.
    private static (uint Lost, PlayerDamageHit? Listed, ActionEffectEntry? Shown) Press(DutyHarness duty, uint actionId, ulong targetId, ushort sequence)
    {
        var before = duty.Combat.BossHp;
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, targetId) { SourceSequence = sequence };
        duty.Fake.UserActions.Act(press);
        ActionEffectHandler.Send(press, ComboRole.None);
        var effect = ((FakeBattleChara)duty.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect;
        var shown = effect?.SourceSequence == sequence ? effect?.Targets?.SelectMany(t => t.Effects ?? []).Where(e => e.Type == 3).Cast<ActionEffectEntry?>().SingleOrDefault() : null;
        return (before - duty.Combat.BossHp, press.DamageHits is [var only] ? only : null, shown);
    }

    private sealed record Rolled(List<(uint Lost, byte Flags)> Hits, uint[] Ticks, int Mechanics, int Actions);

    // A direct hit, an auto-attack, a forced critical and a DoT's ticks at the RDM's stats. extras: a refused press and
    // a limit break between them, neither of which rolls; hits: false presses none of them.
    private static Rolled Play(bool hits, bool extras)
    {
        using var duty = Start(JobId.Samurai, Rdm);
        var boss = duty.Combat.Boss!;
        var at = (ulong)boss.GameObjectId;
        var landed = new List<(uint, byte)>();
        void Check((uint Lost, PlayerDamageHit? Listed, ActionEffectEntry? Shown) hit, uint baseAmount, byte forced, string what)
        {
            Assert.Multiple(() =>
            {
                Assert.That(hit.Listed, Is.Not.Null, what);
                Assert.That((hit.Shown?.Value, hit.Shown?.Param0), Is.EqualTo(((ushort?)hit.Listed?.Amount, hit.Listed?.HitFlags)), $"{what}: the wire carries the ledger's hit");
                Assert.That(hit.Lost, Is.EqualTo(hit.Listed?.Amount), $"{what}: taken once");
                Assert.That((hit.Listed?.HitFlags & forced) == forced && CombatStatsTests.RollsTo(hit.Lost, baseAmount, hit.Listed?.HitFlags ?? 0, Rdm), Is.True,
                    $"{what}: one roll of its flags at its seat's stats");
            });
            landed.Add((hit.Lost, hit.Listed?.HitFlags ?? 0));
        }
        void Extras(ushort sequence)
        {
            if (!extras) return;
            Assert.That(Press(duty, Yukikaze, 0, sequence).Lost, Is.Zero, "no target, refused");
            duty.Game.World.Party.LimitBreak.Set(1f);
            var limitBreak = Press(duty, LimitBreakHandler.ActionId((uint)JobId.Samurai, 1), at, (ushort)(sequence + 1));
            Assert.That((limitBreak.Lost, limitBreak.Shown?.Param0), Is.EqualTo((8_000u, (byte?)0)), "a limit break's own fixed amount, no flags");
        }

        if (hits)
        {
            Extras(10);
            Check(Press(duty, Yukikaze, at, 20), Weaponskill, 0, "Yukikaze");
            Extras(30);
            var swing = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, AutoAttackHandler.AttackActionId, at);
            var before = duty.Combat.BossHp;
            duty.Fake.UserActions.Act(swing);
            AutoAttackHandler.Swing(swing, boss.GameObjectId, 0);
            var swung = ((FakeBattleChara)duty.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect?.Targets?.Single().Effects?.Single(e => e.Type == 3);
            Check((before - duty.Combat.BossHp, swing.DamageHits?.Single(), swung), DutyActions.AutoAttackHit, 0, "the swing");
            Extras(40);
            Check(Press(duty, Midare, at, 50), Weaponskill, ActionEffectEntry.CriticalHit, "Midare Setsugekka");
            Check(Press(duty, Higanbana, at, 60), Weaponskill, 0, "Higanbana's own hit");
            Extras(70);
            var placed = duty.Combat.BossHp;
            Run(duty, 6f);
            var ticks = Ticks(duty, boss);
            Assert.That(ticks.Select(tick => CombatStatsTests.TicksTo(tick, HiganbanaTick, Rdm)), Is.EqualTo(new[] { true, true }), "two ticks, each a roll of its own");
            Assert.That(duty.Combat.BossHp, Is.EqualTo(placed - ticks.Sum(tick => (long)tick)));
        }
        else Run(duty, 6f);
        return new Rolled(landed, Ticks(duty, boss), duty.Game.World.Rng.Next(int.MaxValue), duty.Game.World.Stream("duty-actions").Next(int.MaxValue));
    }

    // The same seed rolls the same hits; a refused press and a limit break draw nothing from them, and no hit draws from
    // the mechanics' or the actions' streams.
    [Test]
    public void TheSameSeedRollsTheSameHitsWhichOnlyLandedOrdinaryHitsDraw()
    {
        var plain = Play(hits: true, extras: false);
        var withExtras = Play(hits: true, extras: true);
        var none = Play(hits: false, extras: false);
        Assert.Multiple(() =>
        {
            Assert.That(plain.Hits, Has.Count.EqualTo(4));
            Assert.That(withExtras.Hits, Is.EqualTo(plain.Hits));
            Assert.That(withExtras.Ticks, Is.EqualTo(plain.Ticks));
            Assert.That((plain.Mechanics, plain.Actions), Is.EqualTo((none.Mechanics, none.Actions)), "the other streams as with no hit at all");
        });
    }

    // Every target of one area hit rolls its own critical and direct hit; an immune one lists 0 with the flags it rolled.
    [Test]
    public void EachTargetOfAnAreaHitRollsItsOwnFlagsAndAnImmuneOneKeepsThem()
    {
        const uint spinningScythe = 24376;
        var keen = new CombatStats(CombatStats.SupportedLevel, 10_000, 2_000, CombatStatsSource.Synced);
        using var duty = Start(JobId.Reaper, keen);
        var combat = duty.Combat;
        duty.Player.SetPosition(new Vector3(12f, 0f, 0f));
        var crystals = Enumerable.Range(0, 6).Select(i =>
        {
            var crystal = duty.Game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.CrystalOfLight, BNpcNameId.CrystalOfLight, Targetable: true,
                Placement: new Placement(new Vector3(12f, 0f, 0f) + 2f * new Vector3(MathF.Cos(i), 0f, MathF.Sin(i)), 0f)))!;
            combat.AddTarget(crystal, 100_000, invulnerable: i == 0, showImmuneHits: i == 0);
            return crystal;
        }).ToList();
        duty.Frame();
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, spinningScythe, 0) { SourceSequence = 5 };
        duty.Fake.UserActions.Act(press);
        ActionEffectHandler.Send(press, ComboRole.None);

        var listed = press.DamageHits!;
        var immune = listed.Single(hit => hit.Target.EntityId == crystals[0].EntityId);
        var shownImmune = ((FakeBattleChara)duty.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect?.Targets?
            .Single(t => t.Id == crystals[0].Proxy!.GameObjectId).Effects?.Single(e => e.Type == 3);
        var weaponskill = DutyActions.PlayerHit(Natives.Data.Action(spinningScythe)!);
        Assert.Multiple(() =>
        {
            Assert.That(listed.Select(hit => hit.Target.EntityId), Is.EquivalentTo(crystals.Select(c => c.EntityId)));
            Assert.That(listed.Where(hit => hit.Amount > 0).Select(hit => CombatStatsTests.RollsTo(hit.Amount, weaponskill, hit.HitFlags, keen)), Is.All.True);
            Assert.That(listed.Select(hit => hit.HitFlags).Distinct().Count(), Is.GreaterThan(1), "not one roll shared by the area");
            Assert.That(crystals.Skip(1).Select(c => 100_000 - combat.TargetHp(c)!.Value),
                Is.EqualTo(crystals.Skip(1).Select(c => listed.Single(hit => hit.Target.EntityId == c.EntityId).Amount)));
            Assert.That((immune.Amount, combat.TargetHp(crystals[0])), Is.EqualTo((0u, (uint?)100_000)), "the immune one takes nothing");
            Assert.That(immune.HitFlags, Is.Not.Zero, "this seed's roll on it");
            Assert.That((shownImmune?.Value, shownImmune?.Param0), Is.EqualTo(((ushort?)0, (byte?)immune.HitFlags)), "and lists it");
            Assert.That(((FakeBattleChara)crystals[0].Proxy!).LastEffectResult, Is.Not.Null, "with its HP confirmed");
        });
    }

    // A DoT ticks from its source's stats as it was placed; a recast by the same source takes them afresh. The two sets
    // of rolls here don't meet: 161-178 or 225-249 at the first, 201-222 or 420-463 at the second.
    [Test]
    public void ADotTicksFromTheStatsItWasPlacedWithUntilItsSourceRecastsIt()
    {
        var plain = new CombatStats(CombatStats.SupportedLevel, 420, 420, CombatStatsSource.Synced);
        var keen = new CombatStats(CombatStats.SupportedLevel, 10_000, 10_000, CombatStatsSource.Synced);
        using var duty = Start(JobId.Samurai, plain);
        var boss = duty.Combat.Boss!;
        var at = (ulong)boss.GameObjectId;
        Press(duty, Higanbana, at, 1);
        duty.Game.World.Party.SetCombatStats(new Dictionary<PartyRole, CombatStats?> { [PartyRole.MeleeDpsA] = keen });
        Run(duty, 6f);
        var placed = Ticks(duty, boss);
        var recast = Press(duty, Higanbana, at, 2);
        Run(duty, 6f);
        var refreshed = Ticks(duty, boss).Skip(placed.Length).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(placed.Select(tick => (CombatStatsTests.TicksTo(tick, HiganbanaTick, plain), CombatStatsTests.TicksTo(tick, HiganbanaTick, keen))),
                Is.EqualTo(new[] { (true, false), (true, false) }), "the stats it was placed with");
            Assert.That(CombatStatsTests.RollsTo(recast.Lost, Weaponskill, recast.Listed?.HitFlags ?? 0, keen), Is.True, "the recast's own hit, at the new stats");
            Assert.That(refreshed.Select(tick => (CombatStatsTests.TicksTo(tick, HiganbanaTick, plain), CombatStatsTests.TicksTo(tick, HiganbanaTick, keen))),
                Is.EqualTo(new[] { (false, true), (false, true) }), "the recast's");
        });
    }

    // A swing rolls its own and spends nothing the next weaponskill holds.
    [TestCase(JobId.Dragoon, (ushort)116)]
    [TestCase(JobId.Monk, (ushort)2513)]
    public void AnAutoAttackRollsItsOwnAndLeavesTheHeldCritical(JobId job, ushort held)
    {
        using var duty = Start(job, null);
        var boss = duty.Combat.Boss!;
        duty.Player.AddStatusParam(held, 0, 30f);
        var before = duty.Combat.BossHp;
        var swing = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, AutoAttackHandler.AttackActionId, (ulong)boss.GameObjectId);
        duty.Fake.UserActions.Act(swing);
        var hit = swing.DamageHits!.Single();
        Assert.Multiple(() =>
        {
            Assert.That(duty.Player.HasStatus(held), Is.True, "still held");
            Assert.That(hit.HitFlags & ActionEffectEntry.CriticalHit, Is.Zero, "this seed's swing rolled no critical, and none was forced");
            Assert.That(before - duty.Combat.BossHp, Is.EqualTo(hit.Amount));
            Assert.That(CombatStatsTests.RollsTo(hit.Amount, DutyActions.AutoAttackHit, hit.HitFlags, CombatStats.Baseline), Is.True);
        });
    }
}
