using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Tests;

// Closed Position, Ending and Devilment, the ledger's from accepted presses: a Dancer's partner, their parting, and 20 more
// points of critical and direct hit rates on the Dancer and that partner.
public class DutyDancePartnerTests
{
    private const uint Dia = 16532;
    private const ushort ClosedPosition = 1823, DancePartner = 1824, Devilment = 1825, FlourishingStarfall = 2700;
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

    // Another job's press, the Dancer itself, an enemy and a member past 30y are no partner, and an Ending with none parts
    // nothing: no status, no recast. Its press on a member puts 1823 on the Dancer and 1824 on the member, both under it and
    // held, listing 1824 alone on the partner, confirmed once by a Full result at index 0 at 584 ms; it can't take another
    // partner. Its Devilment gives 1825 under it to itself and its partner, to no bystander, the client keeping only its own
    // Flourishing Starfall, listed on the Dancer with Param0 20 and confirmed at 580 ms. Its Ending takes 1823 and 1824,
    // listing 0x10 1823 on the Dancer, and its next Devilment, its recast cleared and its own 1825 gone, no longer reaches
    // the former partner.
    [Test]
    public void ClosedPositionPartnersOneOtherLivingMemberWithin30yUntilEndingAndDevilmentReachesThemBoth()
    {
        using var duty = Start(JobId.Dancer, PartyRole.PhysRangedDps, null);
        var combat = duty.Combat;
        var player = duty.Player;
        var party = duty.Game.World.Party;
        var (partner, bystander, far, dragoon) = (party.Get(PartyRole.RegenHealer)!, party.Get(PartyRole.ShieldHealer)!,
            party.Get(PartyRole.MainTank)!, party.Get(PartyRole.MeleeDpsA)!);
        far.SetPosition(player.Position + 40f * Vector3.UnitX);
        int Held(SimCharacter member, ushort statusId) => member.ActiveStatuses.Count(status => status.StatusId == statusId);
        int Partnered() => party.AllMembers().Sum(member => Held(member, ClosedPosition) + Held(member, DancePartner));
        List<(uint Character, uint Sequence, byte TargetIndex, int Slot, ushort Param, uint Source)> Confirmed(ushort statusId)
            => duty.Fake.BattleCharas.FullStatuses.Where(full => full.Status.StatusId == statusId)
                .Select(full => (full.Character, full.Sequence, full.TargetIndex, (int)full.Slot, full.Status.Param, full.Status.SourceEntityId)).ToList();
        IEnumerable<(GameObjectId, IReadOnlyList<ActionEffectEntry>?)>? Listed(ActionEffectData? shown) => shown?.Targets?.Select(target => (target.Id, target.Effects));
        uint Released() => duty.Fake.BattleCharas.ActionEffects.Last().Sequence;
        void Tick(int tenths) { for (var i = 0; i < tenths; i++) combat.Tick(0.1f, runBots: false); }

        combat.OnSeatActed(dragoon, new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.ClosedPosition, (ulong)partner.GameObjectId));
        var refused = new[] { Press(duty, DutyActions.ClosedPosition, player, 1).Press, Press(duty, DutyActions.ClosedPosition, combat.Boss!, 2).Press,
            Press(duty, DutyActions.ClosedPosition, far, 3).Press, Press(duty, DutyActions.EndingActionId, player, 4).Press };
        var refusedAdded = (Partnered(), combat.Recasting(player, DutyActions.ClosedPosition));
        var (_, paired) = Press(duty, DutyActions.ClosedPosition, partner, 5);
        var pairing = Released();
        var (closed, partnered) = (player.FindStatus(ClosedPosition, player.GameObjectId), partner.FindStatus(DancePartner, player.GameObjectId));
        Tick(5);
        var early = Confirmed(DancePartner).Count;
        Tick(1);
        var confirmed = Confirmed(DancePartner);
        var another = Press(duty, DutyActions.ClosedPosition, bystander, 6).Press;
        var (_, devil) = Press(duty, DutyActions.Devilment, player, 7);
        var devilRelease = Released();
        Tick(5);
        var devilEarly = Confirmed(Devilment).Count;
        Tick(1);
        var devilConfirmed = Confirmed(Devilment);
        var devilHeld = (Held(player, Devilment), Held(partner, Devilment), Held(bystander, Devilment), Held(player, FlourishingStarfall));
        var partnerDevilment = partner.FindStatus(Devilment, player.GameObjectId);
        var partnerApplications = partnerDevilment?.Applications;
        var (_, ended) = Press(duty, DutyActions.EndingActionId, player, 8);
        var endedHeld = Partnered();
        player.RemoveStatus(Devilment, player.GameObjectId);
        combat.StartRecast(player, DutyActions.Devilment, 0f);
        Press(duty, DutyActions.Devilment, player, 9);
        Tick(10);
        Assert.Multiple(() =>
        {
            Assert.That(refused.Select(press => (press.StatusGains, press.CasterEntry)), Is.All.EqualTo(((List<PlayerStatusGain>?)null, (ActionEffectEntry?)null)),
                "another job, the Dancer, an enemy, a member past 30y and an Ending with no partner list nothing");
            Assert.That(refusedAdded, Is.EqualTo((0, false)), "add nothing and start no recast");
            Assert.That(Listed(paired), Is.EqualTo(new[] { (partner.GameObjectId, (List<ActionEffectEntry>?)[ActionEffectEntry.StatusGain(DancePartner)]) }));
            Assert.That((closed?.SourceObject, closed?.RemainingTime, partnered?.SourceObject, partnered?.RemainingTime),
                Is.EqualTo(((GameObjectId?)player.GameObjectId, (float?)0f, (GameObjectId?)player.GameObjectId, (float?)0f)), "both under the Dancer, held");
            Assert.That(early, Is.Zero, "not before its 584 ms");
            Assert.That(confirmed, Is.EqualTo(new[] { (partner.EntityId, pairing, (byte)0, partnered!.Slot, (ushort)0, player.GameObjectId.ObjectId) }));
            Assert.That((another.StatusGains, Held(bystander, DancePartner)), Is.EqualTo(((List<PlayerStatusGain>?)null, 0)), "no second partner");
            Assert.That(Listed(devil), Is.EqualTo(new[] { (player.GameObjectId, (List<ActionEffectEntry>?)[ActionEffectEntry.StatusGain(Devilment, 20)]) }));
            Assert.That(devilHeld, Is.EqualTo((1, 1, 0, 1)), "1825 once on the Dancer and its partner, none on a bystander, the client's own 2700 kept");
            Assert.That(partnerDevilment?.SourceObject, Is.EqualTo(player.GameObjectId));
            Assert.That(devilEarly, Is.Zero, "not before its 580 ms");
            Assert.That(devilConfirmed.Select(full => (full.Character, full.Sequence, full.TargetIndex, full.Source)),
                Is.EqualTo(new[] { (player.EntityId, devilRelease, (byte)0, player.GameObjectId.ObjectId) }), "on the Dancer alone");
            Assert.That(Listed(ended), Is.EqualTo(new[] { (player.GameObjectId, (List<ActionEffectEntry>?)[ActionEffectEntry.StatusLoss(ClosedPosition)]) }));
            Assert.That(endedHeld, Is.Zero, "Ending takes 1823 and 1824");
            Assert.That(partner.FindStatus(Devilment, player.GameObjectId)?.Applications, Is.EqualTo(partnerApplications), "the next Devilment misses the former partner");
            Assert.That(Held(player, Devilment), Is.EqualTo(1));
        });
    }

    // A partner that falls keeps the 1824 the Dancer's Closed Position gave it, the same one, not given again, while its 1825,
    // a 1824 under another source the ledger never gave, and every other status end. A Devilment while it lies dead reaches
    // the Dancer alone. Raised, it is the same partner: the next Devilment reaches it, and the Dancer's Ending takes the pair.
    [Test]
    public void APartnerThatFallsKeepsItsPairThroughTheRaiseButNotItsDevilment()
    {
        using var duty = Start(JobId.Dancer, PartyRole.PhysRangedDps, null);
        var combat = duty.Combat;
        var player = duty.Player;
        var party = duty.Game.World.Party;
        var (partner, scholar) = (party.Get(PartyRole.OffTank)!, party.Get(PartyRole.ShieldHealer)!);
        int Held(SimCharacter member, ushort statusId) => member.ActiveStatuses.Count(status => status.StatusId == statusId);
        void Devil(ushort sequence)
        {
            player.RemoveStatus(Devilment, player.GameObjectId);
            combat.StartRecast(player, DutyActions.Devilment, 0f);
            Press(duty, DutyActions.Devilment, player, sequence);
        }

        Press(duty, DutyActions.ClosedPosition, partner, 1);
        var pair = (player.FindStatus(ClosedPosition, player.GameObjectId)!, partner.FindStatus(DancePartner, player.GameObjectId)!);
        var applications = (pair.Item1.Applications, pair.Item2.Applications);
        Press(duty, DutyActions.Devilment, player, 2);
        partner.AddStatusParam(DancePartner, 0, 0f, scholar.GameObjectId);
        var before = (Held(partner, Devilment), Held(partner, DancePartner));
        Assert.That(duty.Game.Kill((ISimPartyMember)partner, "test KO"), Is.True);
        var fallen = (partner.FindStatus(DancePartner, player.GameObjectId), partner.ActiveStatuses.Select(status => status.StatusId).ToList());
        Devil(3);
        var whileDead = Held(partner, Devilment);
        combat.Tick(2.5f, runBots: false);
        combat.OnSeatActed(scholar, new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, DutyActions.Resurrection, (ulong)partner.GameObjectId));
        var raised = combat.AnswerRaise(partner, combat.OfferFor(partner)!.Value.Id, accept: true);
        var afterRaise = partner.FindStatus(DancePartner, player.GameObjectId);
        Devil(4);
        var devilAfterRaise = partner.FindStatus(Devilment, player.GameObjectId);
        Press(duty, DutyActions.EndingActionId, player, 5);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.EqualTo((1, 2)), "1825 and both 1824s before the fall");
            Assert.That(fallen.Item1, Is.SameAs(pair.Item2), "the same 1824 under the Dancer");
            Assert.That(fallen.Item2, Is.EqualTo(new[] { DancePartner }), "its 1825, the other 1824 and the rest end");
            Assert.That(whileDead, Is.Zero, "a Devilment while it lies dead reaches the Dancer alone");
            Assert.That(Held(player, Devilment), Is.EqualTo(1));
            Assert.That((raised, partner.Dead), Is.EqualTo((true, false)));
            Assert.That(afterRaise, Is.SameAs(pair.Item2), "raised, the same partner");
            Assert.That((pair.Item1.Applications, pair.Item2.Applications), Is.EqualTo(applications), "neither given again");
            Assert.That(devilAfterRaise?.IsActive, Is.True, "the next Devilment reaches it");
            Assert.That((pair.Item1.IsActive, pair.Item2.IsActive, Held(player, ClosedPosition), Held(partner, DancePartner)), Is.EqualTo((false, false, 0, 0)),
                "the Dancer's Ending takes the pair");
        });
    }

    // Under 1825 the White Mage's hits, swing and Dia ticks roll 20 more points of critical hit and of direct hit rate, once
    // however many sources hold it; its heals and Medica II's regen roll the critical points alone, which a heal never
    // pairs with a direct hit. What a DoT or regen was placed with stays after 1825 goes. Streams for a doubled 1825 and for
    // the critical points alone draw in step as decoys.
    [Test]
    public void DevilmentRaisesBothRatesOnDamageAndOnlyTheCriticalRateOnHealsOnceHoweverManyHoldIt()
    {
        using var duty = Start(JobId.WhiteMage, PartyRole.RegenHealer, Even);
        var combat = duty.Combat;
        var player = duty.Player;
        var boss = combat.Boss!;
        var others = duty.Game.World.Party.AllMembers().Where(member => member is not SimPlayer).ToList();
        CombatStats[] sets = [Even, Even with { CriticalRateBonus = 200, DirectHitRateBonus = 200 },
            Even with { CriticalRateBonus = 400, DirectHitRateBonus = 400 }, Even with { CriticalRateBonus = 200 }];
        var root = duty.Game.World.Rng;
        var hits = sets.Select(_ => root.Fork("duty-hits")).ToArray();
        var heals = sets.Select(_ => root.Fork("duty-heals")).ToArray();
        foreach (var entry in duty.Fake.BattleCharas.ActionEffects.SelectMany(e => e.Effect.Targets?.SelectMany(t => t.Effects ?? []) ?? []))
        {
            if (entry.Type == 3) foreach (var stream in hits) Even.Roll(1, 0, stream);
            if (entry.Type == 4) foreach (var stream in heals) Even.RollHeal(1, false, stream);
        }
        var differs = new HashSet<(string What, int Set)>();
        T Rolled<T>(string what, Rng[] streams, int set, Func<CombatStats, Rng, T> roll)
        {
            var rolled = sets.Select((stats, i) => roll(stats, streams[i])).ToList();
            for (var i = 0; i < sets.Length; i++)
                if (!Equals(rolled[i], rolled[set])) differs.Add((what, i));
            return rolled[set];
        }
        var dot = DutyActions.FindDot(JobId.WhiteMage, Dia)!;
        var medica = DutyActions.Find(JobId.WhiteMage, DutyActions.MedicaII)!;
        var glare = DutyActions.Find(JobId.WhiteMage, DutyActions.GlareIII)!;
        var diaHit = DutyActions.PlayerHit(Natives.Data.Action(Dia)!);
        var (dotSet, hotSet, ticks, pulses) = (0, 0, 0, 0);
        void Run(float seconds)
        {
            foreach (var member in duty.Game.World.Party.AllMembers()) combat.SetHp(member, 1);
            for (var i = 0; i < seconds / 0.5f; i++) combat.Tick(0.5f, runBots: false);
            var ticked = duty.Fake.Timeline.Rows.Where(row => row["kind"] == "ac" && row["id"] == "0x605" && row["actor"] == DutyHarness.Id(boss))
                .Select(row => Convert.ToUInt32(row["p"].Split(',')[1], 16)).Skip(ticks).ToList();
            var pulsed = duty.Fake.Timeline.Rows.Where(row => row["kind"] is "ac" or "ac_self" && row["id"] == "0x604"
                    && Convert.ToUInt32(row["p"].Split(',')[2], 16) == player.GameObjectId.ObjectId)
                .Select(row => Convert.ToUInt32(row["p"].Split(',')[1], 16)).Skip(pulses).ToList();
            Assert.That(ticked, Is.EqualTo(ticked.Select(_ => Rolled("tick", hits, dotSet, (stats, rng) => stats.RollTick(dot.AmountPerTick, rng))).ToList()));
            Assert.That(pulsed, Is.EqualTo(pulsed.Select(_ => Rolled("pulse", heals, hotSet, (stats, rng) => stats.RollHealTick(medica.HotAmount, rng))).ToList()));
            (ticks, pulses) = (ticks + ticked.Count, pulses + pulsed.Count);
        }
        void Hit(uint actionId, uint amount, ushort sequence, int set)
        {
            var hit = Press(duty, actionId, boss, sequence, handler: false).Press.DamageHits!.Single();
            Assert.That((hit.Amount, hit.HitFlags), Is.EqualTo(Rolled("hit", hits, set, (stats, rng) => stats.Roll(amount, 0, rng))));
        }

        player.AddStatusParam(Devilment, 0, 20f, others[0].GameObjectId);
        player.AddStatusParam(Devilment, 0, 20f, others[1].GameObjectId);
        Hit(DutyActions.GlareIII, glare.Amount, 1, set: 1);
        Hit(AutoAttackHandler.AttackActionId, DutyActions.AutoAttackHit, 2, set: 1);
        Run(2.5f);
        Hit(DutyActions.GlareIII, glare.Amount, 3, set: 1);
        Run(2.5f);
        var healed = Press(duty, DutyActions.MedicaII, player, 4).Press.Heals!.Select(heal => (heal.Amount, heal.Critical)).ToList();
        hotSet = 1;
        Assert.That(healed, Is.EqualTo(healed.Select(_ => Rolled("heal", heals, 1, (stats, rng) => stats.RollHeal(medica.Amount, false, rng))).ToList()));
        Run(2.5f);
        Hit(Dia, diaHit, 5, set: 1);
        dotSet = 1;
        Run(3.5f);
        player.RemoveStatus(Devilment, others[0].GameObjectId);
        player.RemoveStatus(Devilment, others[1].GameObjectId);
        Hit(DutyActions.GlareIII, glare.Amount, 6, set: 0);
        Run(9f);
        Assert.Multiple(() =>
        {
            Assert.That(differs, Is.SupersetOf(new[] { ("hit", 2), ("hit", 3), ("tick", 3), ("heal", 2), ("pulse", 0) }),
                "1825 counted once on hits and heals, its direct hit points on hits and ticks, and its critical points on regen pulses");
            Assert.That(differs.Where(roll => roll.What is "heal" or "pulse" && roll.Set == 3), Is.Empty,
                "a heal and a pulse roll as with the critical points alone");
            Assert.That(Math.Min(ticks, pulses), Is.GreaterThan(2), "Dia and the regen ticked under 1825 and after it went");
        });
    }
}
