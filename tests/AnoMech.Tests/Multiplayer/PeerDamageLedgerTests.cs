using System.Globalization;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Multiplayer;
using AnoMech.Scenarios;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

// A peer's presses against the host's combat ledger, on a run whose host holds one: what lands is
// settled from the host's own copy of the seat, shown once to everyone else with its damage and to
// the presser as the answer to its own request, and a press the ledger refuses lands nothing.
public class PeerDamageLedgerTests
{
    private static readonly PlayerSeat Host = new(PartyRole.MeleeDpsA, BotControlled: false);
    private const PartyRole MonkSeat = PartyRole.MeleeDpsB, CasterSeat = PartyRole.CasterDps;
    private static readonly PlayerSeat[] Peers = [new(MonkSeat, BotControlled: false), new(CasterSeat, BotControlled: false)];
    private const uint EnemyHp = 1_000_000, Weaponskill = 1_000, Swing = DutyActions.AutoAttackHit;
    private const double Install = 1, Step = 0.1f;

    private static DutyCombat? combat;
    private static SimEnemy? enemy;
    private static ActionEffectData? answered;
    // The host's id for the enemy, which it loses once it is gone.
    private static uint enemyId;

    // The ledger on the host, standing in for a duty scenario's own, ticked as that one is; the enemy
    // beside the monk's seat, or far from it.
    private static Action<TestClient> InstallLedger(float distance, uint enemyHp) => host =>
    {
        var world = host.Game.World;
        enemy = world.Children.OfType<SimEnemy>().First(e => e.IsActive);
        enemyId = enemy.EntityId;
        enemy.SetTargetable(true);
        enemy.SetPosition(world.Party.Get(MonkSeat)!.Position + new Vector3(distance, 0f, 0f));
        combat = new DutyCombat(world, new DutyTuning { BossMaxHp = 10_000_000 });
        world.Combat = combat;
        combat.AddTarget(enemy, enemyHp);
        for (var t = Step; t < 8; t += Step) world.Events.Add((float)t, () => combat.Tick((float)Step, runBots: false));
    };

    // A press, with the request sequence its client gave it; a swing has none.
    private static (double At, int Client, Action<TestClient> Input) Press(double at, int client, uint actionId)
        => (at, client, c =>
        {
            var target = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive);
            c.Fake.UserActions.Act(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)target.GameObjectId)
            {
                SourceSequence = AutoAttackHandler.IsAutoAttack(actionId) ? null : RequestOf(at),
            });
        });

    private static ushort RequestOf(double at) => (ushort)(100 + (int)(at * 10));

    private static MultiplayerRun Play(float distance, uint enemyHp = EnemyHp, params (double At, int Client, Action<TestClient> Input)[] presses)
    {
        var scenario = ScenarioCatalog.Create().Scenarios.First(s => s.SupportsMultiplayer).GetType();
        var run = MultiplayerRun.Play(scenario, 0, 1, Host, Peers, immortal: true,
            inputs: presses.Prepend((Install, 0, InstallLedger(distance, enemyHp))));
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero, "presses the fight ended before");
        return run;
    }

    private static List<GamePacket> SentByHost(TestClient host)
        => host.StreamSent.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets).ToList();

    // What the host sent for the monk's actions: its effects, and the confirmations that name them by sequence.
    private static (List<EffectPacket> Effects, List<EffectResultPacket> Results) SentForMonk(TestClient host)
    {
        var packets = SentByHost(host).Where(p => p.ShownBy == MonkSeat).ToList();
        return (packets.OfType<EffectPacket>().ToList(), packets.OfType<EffectResultPacket>().ToList());
    }

    private static int Damaging(List<EffectPacket> effects) => effects.Count(e => e.Targets?.Any(t => t.Effects is { Count: > 0 }) == true);

    // What a client showed the seat doing, by action: all of it, and the part that carried damage.
    private static (int Shown, int Damaged) Showed(TestClient client, PartyRole seat, uint actionId)
    {
        var rows = client.Fake.Timeline.Rows
            .Where(r => r["kind"] == "ability" && r["id"] == actionId.ToString(CultureInfo.InvariantCulture)
                        && client.NameAt(uint.Parse(r["actor"], NumberStyles.HexNumber), double.Parse(r["t"], CultureInfo.InvariantCulture)) == seat.ToString())
            .ToList();
        return (rows.Count, rows.Count(r => r["damage_type"].Length > 0));
    }

    private static uint EnemyHealth(TestClient client)
        => client.Fake.BattleCharas.Find(client.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive).EntityId)!.Health;

    [Test]
    public void ASeatsHitsAndSwingsAreSettledByTheHostsLedgerAndShownOnce()
    {
        var run = Play(1f, EnemyHp,
            Press(1.5, 1, DutyActions.Bootshine),
            Press(2.0, 1, DutyActions.Bootshine),
            Press(3.0, 1, AutoAttackHandler.AttackActionId),
            Press(3.4, 1, AutoAttackHandler.AttackActionId),
            Press(4.5, 1, DutyActions.Bootshine),
            (4.9, 1, c => answered = ((FakeBattleChara)c.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect));

        var dealt = SentForMonk(run.Host).Effects.SelectMany(e => (e.Targets ?? []).SelectMany(t => t.Effects ?? []).Where(x => x.Type == 0x03)
            .Select(x => (e.ActionId, x.Value, x.Param0))).ToList();
        Assert.That(dealt.Select(hit => hit.ActionId), Is.EqualTo(new[] { DutyActions.Bootshine, AutoAttackHandler.AttackActionId, DutyActions.Bootshine }),
            "the hit, the swing and the next hit once the GCD was up; not the press on the GCD nor the swing too soon after");
        Assert.That(dealt.Select(hit => CombatStatsTests.RollsTo(hit.Value, hit.ActionId == DutyActions.Bootshine ? Weaponskill : Swing, hit.Param0, CombatStats.Baseline)),
            Is.All.True, "each one roll of its flags at the seat's baseline");
        Assert.That(EnemyHp - combat!.TargetHp(enemy!), Is.EqualTo(dealt.Sum(hit => (long)hit.Value)), "the host's ledger took what it sent");
        // The others see the action with its damage; the presser, whose client played its own, only that damage's effect.
        foreach (var client in new[] { run.Host, run.Peers[1] })
        {
            Assert.That(Showed(client, MonkSeat, DutyActions.Bootshine), Is.EqualTo((3, 2)), $"{client.Name}'s Bootshine");
            Assert.That(Showed(client, MonkSeat, AutoAttackHandler.AttackActionId), Is.EqualTo((2, 1)), $"{client.Name}'s swing");
        }
        var owner = run.Peers[0];
        Assert.That(Showed(owner, MonkSeat, DutyActions.Bootshine), Is.EqualTo((2, 2)), "the presser's Bootshine, the two that landed");
        Assert.That(Showed(owner, MonkSeat, AutoAttackHandler.AttackActionId), Is.EqualTo((1, 1)), "the presser's swing, the one that landed");
        Assert.That((answered?.ActionId, answered?.SourceSequence, answered?.AnimationLock), Is.EqualTo((DutyActions.Bootshine, RequestOf(4.5), 0f)),
            "the effect the presser took for its last landed press answers that press's request, without a lock of its own");

        var (effects, results) = SentForMonk(run.Host);
        var damaging = effects.Where(e => e.Targets?.Any(t => t.Effects is { Count: > 0 }) == true).Select(e => e.Sequence).ToList();
        Assert.That(damaging, Has.Count.EqualTo(3), "the effects that carried damage");
        Assert.That(results.Select(r => r.Sequence), Is.EqualTo(damaging), "each confirmation names its own effect, once");
        Assert.That(results.Select(r => r.TargetIndex), Is.All.Zero);
        var swingDamage = effects.Where(e => e.ActionId == AutoAttackHandler.AttackActionId)
            .SelectMany(e => e.Targets ?? []).SelectMany(t => t.Effects ?? []).Single();
        Assert.That(swingDamage.Param1, Is.EqualTo(0x73), "the host sends the monk's blunt swing");
        Assert.That(SentByHost(run.Host).Count(p => p.ReleasedToSeat), Is.EqualTo(6), "only the landed effects and their confirmations go to the presser");

        var hostHealth = EnemyHealth(run.Host);
        Assert.That(EnemyHealth(owner), Is.EqualTo(hostHealth), "the presser's copy of the enemy");
        Assert.That(EnemyHealth(run.Peers[1]), Is.EqualTo(hostHealth), "a bystander's copy of the enemy");
    }

    [Test]
    public void APressTheLedgerRefusesLandsNothing()
    {
        var run = Play(60f, EnemyHp,
            Press(1.5, 1, DutyActions.Bootshine),
            Press(3.0, 1, AutoAttackHandler.AttackActionId),
            Press(1.5, 2, DutyActions.Bootshine));

        Assert.That(combat!.TargetHp(enemy!), Is.EqualTo(EnemyHp), "out of reach, and another job's action");
        foreach (var client in new[] { run.Host, run.Peers[0], run.Peers[1] })
        {
            Assert.That(Showed(client, MonkSeat, DutyActions.Bootshine).Damaged, Is.Zero, $"{client.Name}'s Bootshine");
            Assert.That(Showed(client, MonkSeat, AutoAttackHandler.AttackActionId).Damaged, Is.Zero, $"{client.Name}'s swing");
        }
        var (effects, results) = SentForMonk(run.Host);
        Assert.That(Damaging(effects), Is.Zero);
        Assert.That(results, Is.Empty);
        Assert.That(SentByHost(run.Host).Where(p => p.ReleasedToSeat), Is.Empty);
    }

    [Test]
    public void AKillingHitShowsItsEffectAndConfirmationBeforeTheDeath()
    {
        var run = Play(1f, Weaponskill + Weaponskill / 2,
            Press(1.5, 1, DutyActions.Bootshine),
            Press(4.5, 1, DutyActions.Bootshine));

        Assert.That(combat!.TargetHp(enemy!), Is.Zero, "the second hit finished it");
        var packets = SentByHost(run.Host);
        var killing = packets.FindLastIndex(p => p is EffectPacket { ShownBy: MonkSeat } e && e.Targets?.Any(t => t.Effects is { Count: > 0 }) == true);
        var confirmed = packets.FindIndex(killing, p => p is EffectResultPacket { ShownBy: MonkSeat });
        // The enemy's mode going to dead, or its death animation: from the first hit on, the first of them.
        var first = packets.FindIndex(p => p is EffectPacket { ShownBy: MonkSeat });
        var died = packets.FindIndex(first, p => p is ControlPacket { Category: 0x02 or 0x0E } c && c.Actor == enemyId);
        Assert.That(killing, Is.GreaterThanOrEqualTo(0));
        Assert.That(confirmed, Is.GreaterThan(killing), "its confirmation follows its effect");
        Assert.That(died, Is.GreaterThan(confirmed), "the death follows both");
    }
}
