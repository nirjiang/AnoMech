using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

// Battle Litany, the ledger's from a Dragoon's accepted press: 786 on the living members within its reach, and 10 points
// of critical rate on what they roll, a DoT or regen keeping the rate it was placed with.
public class DutyBattleLitanyTests
{
    private const uint BattleLitany = 3557, Dia = 16532;
    private const ushort Litany = 786;
    // A critical about one roll in two.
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

    // The Dragoon's press: 786 under its source, for 20s, on itself and each living member within 30y, each listed with
    // the replays' one entry; not on one past its reach or a fallen one, and its own client adds none. Each listed member
    // still holding it alive gets one Full EffectResult on itself, by the release's sequence and its index, writing its
    // slot; one that dies or loses it first gets none. Its recast refuses the next press, which lists, adds and confirms nothing.
    [Test]
    public void BattleLitanyIsTheLedgersOnTheLivingMembersWithin30yAndItsRecastRefusesTheNext()
    {
        using var duty = Start(JobId.Dragoon, PartyRole.MeleeDpsB, null);
        var player = duty.Player;
        var members = duty.Game.World.Party.AllMembers().ToList();
        var others = members.Where(member => member is not SimPlayer).ToList();
        var far = others[0];
        far.SetPosition(player.Position + 31f * Vector3.UnitX);
        var fallen = others[1];
        fallen.Die(SimCharacterDeathExtensions.Environment, "test");
        int Held(SimCharacter member) => member.ActiveStatuses.Count(status => status.StatusId == Litany);

        var (_, shown) = Press(duty, BattleLitany, player, 1);
        var reached = members.Except([far, fallen]).ToList();
        var granted = members.Where(member => member.FindStatus(Litany, player.GameObjectId) is { RemainingTime: 20f }).ToList();
        var listed = shown?.Targets?.Select(target => (target.Id, target.Effects)).ToList();
        var release = duty.Fake.BattleCharas.ActionEffects.Last().Sequence;
        var slots = reached.ToDictionary(member => member, member => member.FindStatus(Litany, player.GameObjectId)?.Slot ?? -1);
        var (dies, loses) = (reached.First(member => member is not SimPlayer), reached.Last(member => member is not SimPlayer));
        dies.Die(SimCharacterDeathExtensions.Environment, "test");
        loses.RemoveStatus(Litany, player.GameObjectId);
        void Run() { for (var i = 0; i < 20; i++) duty.Combat.Tick(0.1f, runBots: false); }
        Run();
        var confirmed = duty.Fake.BattleCharas.FullStatuses.Where(full => full.Status.StatusId == Litany).ToList();
        var held = members.Select(Held).ToList();
        var refused = Press(duty, BattleLitany, player, 2).Shown;
        Run();
        var kept = reached.Except([dies, loses]).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(granted, Is.EquivalentTo(reached));
            Assert.That(confirmed.Select(full => (full.Character, full.Sequence, full.TargetIndex, (int)full.Slot, full.Status.StatusId, full.Status.Param,
                    full.Status.SourceEntityId)),
                Is.EquivalentTo(kept.Select(member => (member.EntityId, release, (byte)listed!.FindIndex(target => target.Id == member.GameObjectId),
                    slots[member], Litany, (ushort)0, player.GameObjectId.ObjectId))),
                "one Full result for each member still holding it, on itself, by the release's sequence and its index, writing its slot");
            Assert.That(confirmed.Select(full => full.Status.RemainingTime), Is.All.InRange(18f, 20f), "the ledger's remaining time");
            Assert.That(slots.Values, Is.All.GreaterThanOrEqualTo(0));
            Assert.That(player.HasStatus(Litany), Is.False, "nothing of the client's own");
            Assert.That(listed?.Select(target => target.Id), Is.EquivalentTo(reached.Select(member => member.GameObjectId)));
            Assert.That(listed?.Select(target => target.Effects), Is.All.EqualTo(new[] { ActionEffectEntry.StatusGain(Litany, 10) }));
            Assert.That(duty.Combat.Recasting(player, BattleLitany), Is.True);
            Assert.That(refused?.Targets?.SelectMany(target => target.Effects ?? []), Is.Empty, "the recast's refusal lists nothing");
            Assert.That(members.Select(Held), Is.EqualTo(held), "and adds nothing");
            Assert.That(duty.Fake.BattleCharas.FullStatuses.Where(full => full.Status.StatusId == Litany), Is.EqualTo(confirmed), "and confirms nothing");
        });
    }

    // Under a bot Dragoon's Litany the White Mage's hits and heals roll at its rate; the Dia and Medica II it placed
    // before tick at the rate they were placed with until their recast. Two copies of each ledger stream, one rolled at
    // the seat's own stats and one with the buff, draw in step, so each roll is checked against the one its stats make.
    [Test]
    public void ALitanysHoldersRollAtItsRateAndADotOrRegenAtItsPlacementsUntilItsRecast()
    {
        using var duty = Start(JobId.WhiteMage, PartyRole.RegenHealer, Even);
        var combat = duty.Combat;
        var player = duty.Player;
        var boss = combat.Boss!;
        var party = duty.Game.World.Party.AllMembers().ToList();
        var dragoon = party.Single(member => member is not SimPlayer && DutyCombat.JobOf(member) == JobId.Dragoon);
        var lit = Even with { CriticalRateBonus = 100 };
        var root = duty.Game.World.Rng;
        (Rng Even, Rng Lit) hits = (root.Fork("duty-hits"), root.Fork("duty-hits")), heals = (root.Fork("duty-heals"), root.Fork("duty-heals"));
        // Past what the bots rolled in the harness's first frame: one roll for each hit or heal their effects list.
        foreach (var entry in duty.Fake.BattleCharas.ActionEffects.SelectMany(e => e.Effect.Targets?.SelectMany(t => t.Effects ?? []) ?? []))
        {
            if (entry.Type == 3) (_, _) = (Even.Roll(1, 0, hits.Even), Even.Roll(1, 0, hits.Lit));
            if (entry.Type == 4) (_, _) = (Even.RollHeal(1, false, heals.Even), Even.RollHeal(1, false, heals.Lit));
        }
        var changed = new List<(string What, bool AtLit)>();
        T Rolled<T>(string what, bool atLit, (Rng Even, Rng Lit) streams, Func<CombatStats, Rng, T> roll)
        {
            var (even, buffed) = (roll(Even, streams.Even), roll(lit, streams.Lit));
            if (!Equals(even, buffed)) changed.Add((what, atLit));
            return atLit ? buffed : even;
        }
        var dot = DutyActions.FindDot(JobId.WhiteMage, Dia)!;
        var medica = DutyActions.Find(JobId.WhiteMage, DutyActions.MedicaII)!;
        var glare = DutyActions.Find(JobId.WhiteMage, DutyActions.GlareIII)!;
        var diaHit = DutyActions.PlayerHit(Natives.Data.Action(Dia)!);
        var (dotLit, hotLit, ticks, pulses) = (false, false, 0, 0);
        void Run(float seconds)
        {
            foreach (var member in party) combat.SetHp(member, 1);
            for (var i = 0; i < seconds / 0.5f; i++) combat.Tick(0.5f, runBots: false);
            var ticked = duty.Fake.Timeline.Rows.Where(row => row["kind"] == "ac" && row["id"] == "0x605" && row["actor"] == DutyHarness.Id(boss))
                .Select(row => Convert.ToUInt32(row["p"].Split(',')[1], 16)).Skip(ticks).ToList();
            var pulsed = duty.Fake.Timeline.Rows.Where(row => row["kind"] is "ac" or "ac_self" && row["id"] == "0x604"
                    && Convert.ToUInt32(row["p"].Split(',')[2], 16) == player.GameObjectId.ObjectId)
                .Select(row => Convert.ToUInt32(row["p"].Split(',')[1], 16)).Skip(pulses).ToList();
            Assert.That(ticked, Is.EqualTo(ticked.Select(_ => Rolled("tick", dotLit, hits, (stats, rng) => stats.RollTick(dot.AmountPerTick, rng))).ToList()));
            Assert.That(pulsed, Is.EqualTo(pulsed.Select(_ => Rolled("pulse", hotLit, heals, (stats, rng) => stats.RollHealTick(medica.HotAmount, rng))).ToList()));
            (ticks, pulses) = (ticks + ticked.Count, pulses + pulsed.Count);
        }
        void Hit(uint actionId, uint amount, ushort sequence, bool atLit)
        {
            var hit = Press(duty, actionId, boss, sequence, handler: false).Press.DamageHits!.Single();
            Assert.That((hit.Amount, hit.HitFlags), Is.EqualTo(Rolled($"{actionId}", atLit, hits, (stats, rng) => stats.Roll(amount, 0, rng))));
        }
        void Heal(ushort sequence, bool atLit)
        {
            var healed = Press(duty, DutyActions.MedicaII, player, sequence).Press.Heals!.Select(heal => (heal.Amount, heal.Critical)).ToList();
            Assert.That(healed, Has.Count.EqualTo(party.Count));
            Assert.That(healed, Is.EqualTo(healed.Select(_ => Rolled("Medica II", atLit, heals, (stats, rng) => stats.RollHeal(medica.Amount, false, rng))).ToList()));
        }

        Hit(Dia, diaHit, 1, atLit: false);
        Heal(2, atLit: false);
        combat.OnSeatActed(dragoon, new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, BattleLitany, (ulong)dragoon.GameObjectId));
        Assert.That(player.FindStatus(Litany, dragoon.GameObjectId), Is.Not.Null, "the White Mage holds the bot Dragoon's");
        Run(9f);
        Hit(DutyActions.GlareIII, glare.Amount, 3, atLit: true);
        Run(3f);
        Heal(4, atLit: true);
        hotLit = true;
        Hit(Dia, diaHit, 5, atLit: true);
        dotLit = true;
        Run(6f);
        Assert.Multiple(() =>
        {
            Assert.That(changed.Where(roll => roll.AtLit).Select(roll => roll.What), Is.Not.Empty, "the buff changed a roll it covers");
            Assert.That(changed.Where(roll => !roll.AtLit && roll.What is "tick" or "pulse").Select(roll => roll.What), Is.Not.Empty,
                "a tick placed before it kept its rate where the buff's would have rolled otherwise");
            Assert.That(player.FindStatus(Litany, dragoon.GameObjectId), Is.Not.Null, "all within its 20s");
        });
    }
}
