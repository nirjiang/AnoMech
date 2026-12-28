using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

// Chain Stratagem, the ledger's from an accepted press: 1221 under the Scholar on the one enemy it names within 25y, and
// 10 more points of critical hit rate on what anyone's hits and DoTs on that enemy roll.
public class DutyChainStratagemTests
{
    private const uint ArtOfWarII = 25866, Biolysis = 16540, BattleLitany = 3557;
    private const ushort Chain = 1221, ImpactImminent = 3882, BattleLitanyStatus = 786;
    private static readonly CombatStats Even = new(CombatStats.SupportedLevel, 6_675, 420, CombatStatsSource.Synced);

    // The seat's job and stats, 5y from the boss, every other member gathered beside it and idle.
    private static DutyHarness Start(JobId job, PartyRole seat, CombatStats? stats)
    {
        var duty = new DutyHarness(seat, debugBot: false, job: (byte)job) { SelectedAi = null };
        duty.Fake.Zone.CombatStats = stats;
        duty.Start();
        duty.Player.SetPosition(duty.Combat.Boss!.Position + 5f * Vector3.UnitZ);
        var others = duty.Game.World.Party.AllMembers().Where(member => member is not SimPlayer).ToList();
        for (var i = 0; i < others.Count; i++)
            others[i].SetPosition(duty.Player.Position + new Vector3(MathF.Cos(i), 0f, MathF.Sin(i)));
        return duty;
    }

    private static SimEnemy SpawnCrystal(DutyHarness duty, Vector3 position)
    {
        var crystal = duty.Game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.CrystalOfLight, BNpcNameId.CrystalOfLight,
            Targetable: true, Placement: new Placement(position, 0f)))!;
        duty.Combat.AddTarget(crystal, 100_000_000, invulnerable: false);
        return crystal;
    }

    // A press as the local client makes it: the ledger, the client's own job handler, then the effect it shows.
    private static (PlayerAction Press, ActionEffectData? Shown) Press(DutyHarness duty, uint actionId, SimCharacter target, ushort sequence, bool handler = true)
    {
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)target.GameObjectId) { SourceSequence = sequence };
        duty.Fake.UserActions.Act(press);
        if (handler) EnabledJobActionHandler.OnAction(ActionType.Action, actionId, (ulong)target.GameObjectId);
        ActionEffectHandler.Send(press, ComboRole.None);
        var effect = ((FakeBattleChara)duty.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect;
        return (press, effect?.SourceSequence == sequence ? effect : null);
    }

    // Another job's press, an enemy past 25y and a target that is no enemy add nothing and start no recast. The Scholar's press
    // on the boss puts 1221 on it for 20s, listed with the native replay's one entry and confirmed once by a Full result at
    // index 0 at its 798 ms, writing its slot under the Scholar; the client keeps its own Impact Imminent. The recast refuses
    // the next, which lists, adds and confirms nothing.
    [Test]
    public void ChainStratagemIsTheLedgersOnTheEnemyItNamesWithin25yAndItsRecastRefusesTheNext()
    {
        using var duty = Start(JobId.Scholar, PartyRole.ShieldHealer, null);
        var combat = duty.Combat;
        var player = duty.Player;
        var boss = combat.Boss!;
        var far = SpawnCrystal(duty, player.Position + 40f * Vector3.UnitX);
        var dragoon = duty.Game.World.Party.AllMembers().Single(member => member is not SimPlayer && DutyCombat.JobOf(member) == JobId.Dragoon);
        int Chains(SimEnemy enemy) => enemy.ActiveStatuses.Count(status => status.StatusId == Chain);
        List<(uint Character, uint Sequence, byte TargetIndex, byte Slot, StatusSlot Status, float At)> Confirmed()
            => duty.Fake.BattleCharas.FullStatuses.Where(full => full.Status.StatusId == Chain).ToList();
        void Tick(int tenths) { for (var i = 0; i < tenths; i++) combat.Tick(0.1f, runBots: false); }

        combat.OnSeatActed(dragoon, new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.ChainStratagem, (ulong)boss.GameObjectId));
        var refused = new[] { Press(duty, DutyActions.ChainStratagem, far, 1).Press, Press(duty, DutyActions.ChainStratagem, player, 2).Press };
        var refusedAdded = (Chains(boss), Chains(far), combat.Recasting(player, DutyActions.ChainStratagem));
        var (_, shown) = Press(duty, DutyActions.ChainStratagem, boss, 3);
        var status = boss.FindStatus(Chain, player.GameObjectId);
        var remaining = status?.RemainingTime;
        var release = duty.Fake.BattleCharas.ActionEffects.Last().Sequence;
        Tick(7);
        var early = Confirmed().Count;
        Tick(1);
        var confirmed = Confirmed();
        Tick(10);
        var again = Press(duty, DutyActions.ChainStratagem, boss, 4);
        Tick(20);
        Assert.Multiple(() =>
        {
            Assert.That(refused.Select(press => press.StatusGains), Is.All.Null, "another job, an enemy past 25y and no enemy list nothing");
            Assert.That(refusedAdded, Is.EqualTo((0, 0, false)), "add nothing and start no recast");
            Assert.That(status?.SourceObject, Is.EqualTo(player.GameObjectId));
            Assert.That(remaining, Is.EqualTo(20f));
            Assert.That(shown?.Targets?.Select(target => (target.Id, target.Effects)),
                Is.EqualTo(new[] { (boss.GameObjectId, (List<ActionEffectEntry>?)[ActionEffectEntry.StatusGain(Chain, 246)]) }));
            Assert.That(early, Is.Zero, "not before its 798 ms");
            Assert.That(confirmed.Select(full => (full.Character, full.Sequence, full.TargetIndex, (int)full.Slot, full.Status.Param, full.Status.SourceEntityId)),
                Is.EqualTo(new[] { (boss.EntityId, release, (byte)0, status!.Slot, (ushort)0, player.GameObjectId.ObjectId) }));
            Assert.That(player.HasStatus(ImpactImminent), Is.True, "the client keeps its own Impact Imminent");
            Assert.That(combat.Recasting(player, DutyActions.ChainStratagem), Is.True);
            Assert.That(again.Press.StatusGains, Is.Null, "the recast's refusal lists nothing");
            Assert.That(Chains(boss), Is.EqualTo(1), "and adds nothing");
            Assert.That(Confirmed(), Is.EqualTo(confirmed), "and confirms nothing");
        });
    }

    // Under the Scholar's Chain on the boss, its hits on the boss roll 10 points more critical, and 20 under a bot Dragoon's
    // Litany too; the crystal the same Art of War II hits, and its heals, roll as before. A Biolysis placed on the boss under
    // both ticks at that rate after they go. Copies of the hit stream at each rate draw in step, so each roll is checked against
    // the one its rate makes, and the rates are seen to differ.
    [Test]
    public void ChainRaisesTheCriticalRateOnlyOnItsEnemyAndADotKeepsItsPlacement()
    {
        using var duty = Start(JobId.Scholar, PartyRole.ShieldHealer, Even);
        var combat = duty.Combat;
        var player = duty.Player;
        var boss = combat.Boss!;
        var crystal = SpawnCrystal(duty, player.Position + 1.5f * Vector3.UnitX);
        var dragoon = duty.Game.World.Party.AllMembers().Single(member => member is not SimPlayer && DutyCombat.JobOf(member) == JobId.Dragoon);
        CombatStats[] sets = [Even, Even with { CriticalRateBonus = 100 }, Even with { CriticalRateBonus = 200 }];
        var root = duty.Game.World.Rng;
        var hits = sets.Select(_ => root.Fork("duty-hits")).ToArray();
        var heals = root.Fork("duty-heals");
        foreach (var entry in duty.Fake.BattleCharas.ActionEffects.SelectMany(e => e.Effect.Targets?.SelectMany(t => t.Effects ?? []) ?? []))
        {
            if (entry.Type == 3) foreach (var stream in hits) Even.Roll(1, 0, stream);
            if (entry.Type == 4) Even.RollHeal(1, false, heals);
        }
        var changed = new List<(string What, int Set)>();
        T Rolled<T>(string what, int set, Func<CombatStats, Rng, T> roll)
        {
            var rolled = sets.Select((stats, i) => roll(stats, hits[i])).ToList();
            if (!Equals(rolled[set], rolled[set == 0 ? 1 : 0])) changed.Add((what, set));
            return rolled[set];
        }
        var dot = DutyActions.FindDot(JobId.Scholar, Biolysis)!;
        var broil = DutyActions.Find(JobId.Scholar, DutyActions.BroilIV)!;
        var adloquium = DutyActions.Find(JobId.Scholar, DutyActions.Adloquium)!;
        var artOfWar = DutyActions.PlayerHit(Natives.Data.Action(ArtOfWarII)!);
        var (dotSet, ticks) = (0, 0);
        void Run(float seconds)
        {
            for (var i = 0; i < seconds / 0.5f; i++) combat.Tick(0.5f, runBots: false);
            var ticked = duty.Fake.Timeline.Rows.Where(row => row["kind"] == "ac" && row["id"] == "0x605" && row["actor"] == DutyHarness.Id(boss))
                .Select(row => Convert.ToUInt32(row["p"].Split(',')[1], 16)).Skip(ticks).ToList();
            Assert.That(ticked, Is.EqualTo(ticked.Select(_ => Rolled("tick", dotSet, (stats, rng) => stats.RollTick(dot.AmountPerTick, rng))).ToList()));
            ticks += ticked.Count;
        }
        void Hit(SimEnemy target, ushort sequence, int set)
        {
            var hit = Press(duty, DutyActions.BroilIV, target, sequence, handler: false).Press.DamageHits!.Single();
            Assert.That((hit.Amount, hit.HitFlags), Is.EqualTo(Rolled("Broil IV", set, (stats, rng) => stats.Roll(broil.Amount, 0, rng))));
        }

        Press(duty, DutyActions.ChainStratagem, boss, 1);
        Run(1f);
        var area = Press(duty, ArtOfWarII, player, 2, handler: false).Press.DamageHits!;
        Assert.That(area.Select(hit => hit.Target.EntityId), Is.EquivalentTo(new[] { boss.EntityId, crystal.EntityId }), "Art of War II hit both");
        foreach (var hit in area)
            Assert.That((hit.Amount, hit.HitFlags), Is.EqualTo(Rolled("Art of War II", hit.Target.EntityId == boss.EntityId ? 1 : 0,
                (stats, rng) => stats.Roll(artOfWar, 0, rng))));
        Run(2.5f);
        Hit(crystal, 3, set: 0);
        Run(2.5f);
        var healed = Press(duty, DutyActions.Adloquium, player, 4).Press.Heals!.Select(heal => (heal.Amount, heal.Critical)).ToList();
        Assert.That(healed, Is.EqualTo(healed.Select(_ => Even.RollHeal(adloquium.Amount, false, heals)).ToList()), "heals as before");
        Run(2.5f);
        combat.OnSeatActed(dragoon, new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, BattleLitany, (ulong)dragoon.GameObjectId));
        Hit(boss, 5, set: 2);
        Run(2.5f);
        Press(duty, Biolysis, boss, 6, handler: false);
        dotSet = 2;
        Run(3f);
        boss.RemoveStatus(Chain, player.GameObjectId);
        player.RemoveStatus(BattleLitanyStatus, dragoon.GameObjectId);
        Hit(boss, 7, set: 0);
        Run(15f);
        Assert.Multiple(() =>
        {
            Assert.That(changed, Is.SupersetOf(new[] { ("Art of War II", 1), ("Broil IV", 2), ("tick", 2) }),
                "each rate changed a roll it covers: the boss's share of the area hit, a hit under both, and the DoT's ticks past both");
            Assert.That(ticks, Is.GreaterThan(5), "Biolysis ticked under both and after they went");
        });
    }
}
