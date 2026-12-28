using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

// Arcane Circle and Starry Muse, the ledger's from an accepted press as Battle Litany is: 2599 and 3685 on the living members
// within reach, and 3% and 5% more on what they deal, a DoT keeping what it was placed with.
public class DutyPartyDamageBuffTests
{
    private const uint Dia = 16532;
    private const ushort ArcaneCircle = 2599, StarryMuse = 3685, BloodsownCircle = 2601, Starstruck = 3681, SearingLight = 2703, RubysGlimmer = 3873;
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
        if (handler) new JobActionHandler().OnAction(ActionType.Action, actionId, (ulong)target.GameObjectId);
        ActionEffectHandler.Send(press, ComboRole.None);
        var effect = ((FakeBattleChara)duty.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect;
        return (press, effect?.SourceSequence == sequence ? effect : null);
    }

    // The Reaper's or Pictomancer's press: its status under its source, for 20s, on itself and each living member within 30y,
    // each listed with the replays' one entry and confirmed once by a Full result at its index, writing its slot; the client
    // adds none of it but keeps its own statuses from the press. Another job's press of it adds nothing, and the recast refuses
    // the next, which lists, adds and confirms nothing. Starry Muse also needs the Landscape the seat painted: unpainted, it is
    // refused with no recast; each accepted one spends it, and one the recast refuses does not.
    [TestCase(JobId.Reaper, PartyRole.MeleeDpsB, DutyActions.ArcaneCircle, ArcaneCircle, (byte)3, BloodsownCircle)]
    [TestCase(JobId.Pictomancer, PartyRole.CasterDps, DutyActions.StarryMuse, StarryMuse, (byte)5, Starstruck)]
    [TestCase(JobId.Summoner, PartyRole.CasterDps, DutyActions.SearingLight, SearingLight, (byte)5, RubysGlimmer)]
    public void APartyDamageBuffIsTheLedgersOnTheLivingMembersWithin30yAndItsRecastRefusesTheNext(JobId job, PartyRole seat, uint actionId,
        ushort statusId, byte entryParam, ushort ownStatusId)
    {
        using var duty = Start(job, seat, null);
        var player = duty.Player;
        var members = duty.Game.World.Party.AllMembers().ToList();
        var others = members.Where(member => member is not SimPlayer).ToList();
        var far = others[0];
        far.SetPosition(player.Position + 31f * Vector3.UnitX);
        var fallen = others[1];
        fallen.Die(SimCharacterDeathExtensions.Environment, "test");
        var dragoon = others.Single(member => DutyCombat.JobOf(member) == JobId.Dragoon);
        int Held(SimCharacter member) => member.ActiveStatuses.Count(status => status.StatusId == statusId);
        List<(uint Character, uint Sequence, byte TargetIndex, byte Slot, StatusSlot Status, float At)> Confirmed()
            => duty.Fake.BattleCharas.FullStatuses.Where(full => full.Status.StatusId == statusId).ToList();
        void Run() { for (var i = 0; i < 20; i++) duty.Combat.Tick(0.1f, runBots: false); }
        void PastRecast() { for (var i = 0; i < 1210; i++) duty.Combat.Tick(0.1f, runBots: false); }
        var landscape = job == JobId.Pictomancer;

        duty.Combat.OnSeatActed(dragoon, new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)dragoon.GameObjectId));
        var otherJob = members.Select(Held).ToList();
        var unpainted = landscape ? Press(duty, actionId, player, 10).Press : null;
        var unpaintedRecast = duty.Combat.Recasting(player, actionId);
        if (landscape) Press(duty, DutyActions.StarrySkyMotifActionId, player, 11);
        var (_, shown) = Press(duty, actionId, player, 1);
        var reached = members.Except([far, fallen]).ToList();
        var granted = members.Where(member => member.FindStatus(statusId, player.GameObjectId) is { RemainingTime: 20f }).ToList();
        var listed = shown?.Targets?.Select(target => (target.Id, target.Effects)).ToList();
        var release = duty.Fake.BattleCharas.ActionEffects.Last().Sequence;
        var slots = reached.ToDictionary(member => member, member => member.FindStatus(statusId, player.GameObjectId)?.Slot ?? -1);
        Run();
        var confirmed = Confirmed();
        var held = members.Select(Held).ToList();
        if (landscape) Press(duty, DutyActions.StarrySkyMotifActionId, player, 12);
        var refused = Press(duty, actionId, player, 2).Shown;
        Run();
        var heldAfterRefusal = members.Select(Held).ToList();
        var confirmedAfterRefusal = Confirmed();
        var recasting = duty.Combat.Recasting(player, actionId);
        PastRecast();
        var next = Press(duty, actionId, player, 3).Press;
        PastRecast();
        var spent = landscape ? Press(duty, actionId, player, 4).Press : null;
        Assert.Multiple(() =>
        {
            Assert.That((unpainted?.StatusGains, unpaintedRecast), Is.EqualTo(((List<PlayerStatusGain>?)null, false)), "unpainted: refused, no recast");
            Assert.That(otherJob, Is.All.Zero, "the Dragoon's press of it adds nothing");
            Assert.That(granted, Is.EquivalentTo(reached));
            Assert.That(player.HasStatus(statusId), Is.False, "nothing of the client's own");
            Assert.That(player.HasStatus(ownStatusId), Is.True, "the client keeps the press's own status");
            Assert.That(listed?.Select(target => target.Id), Is.EquivalentTo(reached.Select(member => member.GameObjectId)));
            Assert.That(listed?.Select(target => target.Effects), Is.All.EqualTo(new[] { ActionEffectEntry.StatusGain(statusId, entryParam) }));
            Assert.That(confirmed.Select(full => (full.Character, full.Sequence, full.TargetIndex, (int)full.Slot, full.Status.Param, full.Status.SourceEntityId)),
                Is.EquivalentTo(reached.Select(member => (member.EntityId, release, (byte)listed!.FindIndex(target => target.Id == member.GameObjectId),
                    slots[member], (ushort)0, player.GameObjectId.ObjectId))),
                "one Full result for each member, on itself, by the release's sequence and its index, writing its slot");
            Assert.That(recasting, Is.True);
            Assert.That(refused?.Targets?.SelectMany(target => target.Effects ?? []), Is.Empty, "the recast's refusal lists nothing");
            Assert.That(heldAfterRefusal, Is.EqualTo(held), "and adds nothing");
            Assert.That(confirmedAfterRefusal, Is.EqualTo(confirmed), "and confirms nothing");
            Assert.That(next.StatusGains, Has.Count.EqualTo(reached.Count), "past its recast the next is accepted, the refused one having spent no canvas");
            Assert.That((spent?.StatusGains, landscape && duty.Combat.Recasting(player, actionId)), Is.EqualTo(((List<PlayerStatusGain>?)null, false)),
                "the accepted one spent it: with none painted since, the next is refused");
        });
    }

    // The local ledger's Starry Muse: the press grants none of its own statuses (3690, 3689, 3688, 3681) when the ledger
    // refuses it, and each once on the press it accepts, as the client's handlers dispatch it.
    [Test]
    public void ALocalStarryMuseGrantsItsOwnStatusesOnlyWhenTheLedgerAcceptsIt()
    {
        ushort[] own = [3690, 3689, 3688, 3681];
        using var duty = Start(JobId.Pictomancer, PartyRole.CasterDps, null);
        var player = duty.Player;
        int Held(ushort statusId) => player.ActiveStatuses.Count(status => status.StatusId == statusId);
        void Dispatched(uint actionId, ushort sequence)
        {
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)player.GameObjectId) { SourceSequence = sequence };
            duty.Fake.UserActions.Act(press);
            ((IUserActionHandler)new JobActionHandler()).OnAction(press);
        }

        Dispatched(DutyActions.StarryMuse, 1);
        var refused = own.Select(Held).ToList();
        Dispatched(DutyActions.StarrySkyMotifActionId, 2);
        Dispatched(DutyActions.StarryMuse, 3);
        Assert.Multiple(() =>
        {
            Assert.That(refused, Is.All.Zero, "refused: none of its own");
            Assert.That(own.Select(Held), Is.All.EqualTo(1), "accepted: each once");
            Assert.That(player.HasStatus(StarryMuse), Is.False, "3685 stays the ledger's");
        });
    }

    // A Landscape the Pictomancer paints while the boss lies defeated stays on the ledger the next boss continues, whose Starry
    // Muse spends it; no Starry Muse is settled between them.
    [Test]
    public void ALandscapePaintedBetweenBossesStaysOnTheLedgerTheNextBossContinues()
    {
        using var duty = Start(JobId.Pictomancer, PartyRole.CasterDps, null);
        var combat = duty.Combat;
        var player = duty.Player;
        void PastRecast() { for (var i = 0; i < 1210; i++) combat.Tick(0.1f, runBots: false); }

        combat.DealBossDamage(uint.MaxValue);
        var defeated = combat.BossDefeated;
        Press(duty, DutyActions.StarrySkyMotifActionId, player, 1);
        var betweenBosses = Press(duty, DutyActions.StarryMuse, player, 2).Press;
        combat.ContinueWith(combat.Tuning);
        var accepted = Press(duty, DutyActions.StarryMuse, player, 3).Press;
        PastRecast();
        var spent = Press(duty, DutyActions.StarryMuse, player, 4).Press;
        Assert.Multiple(() =>
        {
            Assert.That(defeated, Is.True);
            Assert.That(betweenBosses.StatusGains, Is.Null, "no Starry Muse is settled between bosses");
            Assert.That(accepted.StatusGains, Is.Not.Empty, "the next boss's Starry Muse spends the canvas painted between them");
            Assert.That(spent.StatusGains, Is.Null, "and it is spent");
        });
    }

    // The White Mage's hits, swing and Dia ticks deal 3% more under 2599, 5% under 3685, and both in turn under the two, however
    // many sources hold each; its heals and regen pulses roll as before. A Dia placed under both ticks with both after they go.
    // Four copies of the hit stream, one for each set of buffs, draw in step, so each roll is checked against the one its set
    // makes, and the sets are seen to differ.
    [Test]
    public void ArcaneCircleAndStarryMuseRaiseTheHoldersDamageAndADotKeepsItsPlacementsWhileHealsRollAsBefore()
    {
        using var duty = Start(JobId.WhiteMage, PartyRole.RegenHealer, Even);
        var combat = duty.Combat;
        var player = duty.Player;
        var boss = combat.Boss!;
        var others = duty.Game.World.Party.AllMembers().Where(member => member is not SimPlayer).ToList();
        CombatStats[] sets = [Even, Even with { DamageBonuses = [3] }, Even with { DamageBonuses = [5] }, Even with { DamageBonuses = [3, 5] }];
        var root = duty.Game.World.Rng;
        var hits = sets.Select(_ => root.Fork("duty-hits")).ToArray();
        var heals = root.Fork("duty-heals");
        foreach (var entry in duty.Fake.BattleCharas.ActionEffects.SelectMany(e => e.Effect.Targets?.SelectMany(t => t.Effects ?? []) ?? []))
        {
            if (entry.Type == 3) foreach (var stream in hits) Even.Roll(1, 0, stream);
            if (entry.Type == 4) Even.RollHeal(1, false, heals);
        }
        var distinct = new List<string>();
        T Rolled<T>(string what, int set, Func<CombatStats, Rng, T> roll)
        {
            var rolled = sets.Select((stats, i) => roll(stats, hits[i])).ToList();
            if (rolled.Distinct().Count() == sets.Length) distinct.Add(what);
            return rolled[set];
        }
        var dot = DutyActions.FindDot(JobId.WhiteMage, Dia)!;
        var medica = DutyActions.Find(JobId.WhiteMage, DutyActions.MedicaII)!;
        var glare = DutyActions.Find(JobId.WhiteMage, DutyActions.GlareIII)!;
        var diaHit = DutyActions.PlayerHit(Natives.Data.Action(Dia)!);
        var (dotSet, ticks, pulses) = (0, 0, 0);
        void Run(float seconds)
        {
            foreach (var member in duty.Game.World.Party.AllMembers()) combat.SetHp(member, 1);
            for (var i = 0; i < seconds / 0.5f; i++) combat.Tick(0.5f, runBots: false);
            var ticked = duty.Fake.Timeline.Rows.Where(row => row["kind"] == "ac" && row["id"] == "0x605" && row["actor"] == DutyHarness.Id(boss))
                .Select(row => Convert.ToUInt32(row["p"].Split(',')[1], 16)).Skip(ticks).ToList();
            var pulsed = duty.Fake.Timeline.Rows.Where(row => row["kind"] is "ac" or "ac_self" && row["id"] == "0x604"
                    && Convert.ToUInt32(row["p"].Split(',')[2], 16) == player.GameObjectId.ObjectId)
                .Select(row => Convert.ToUInt32(row["p"].Split(',')[1], 16)).Skip(pulses).ToList();
            Assert.That(ticked, Is.EqualTo(ticked.Select(_ => Rolled("tick", dotSet, (stats, rng) => stats.RollTick(dot.AmountPerTick, rng))).ToList()));
            Assert.That(pulsed, Is.EqualTo(pulsed.Select(_ => Even.RollHealTick(medica.HotAmount, heals)).ToList()), "pulses as before");
            (ticks, pulses) = (ticks + ticked.Count, pulses + pulsed.Count);
        }
        void Hit(uint actionId, uint amount, ushort sequence, int set)
        {
            var hit = Press(duty, actionId, boss, sequence, handler: false).Press.DamageHits!.Single();
            Assert.That((hit.Amount, hit.HitFlags), Is.EqualTo(Rolled($"{actionId}", set, (stats, rng) => stats.Roll(amount, 0, rng))));
        }
        void Heal(ushort sequence)
        {
            var healed = Press(duty, DutyActions.MedicaII, player, sequence).Press.Heals!.Select(heal => (heal.Amount, heal.Critical)).ToList();
            Assert.That(healed, Is.Not.Empty);
            Assert.That(healed, Is.EqualTo(healed.Select(_ => Even.RollHeal(medica.Amount, false, heals)).ToList()), "heals as before");
        }

        Hit(DutyActions.GlareIII, glare.Amount, 1, set: 0);
        Run(2.5f);
        player.AddStatusParam(ArcaneCircle, 0, 20f, others[0].GameObjectId);
        Hit(DutyActions.GlareIII, glare.Amount, 2, set: 1);
        Run(2.5f);
        player.RemoveStatus(ArcaneCircle, others[0].GameObjectId);
        player.AddStatusParam(StarryMuse, 0, 20f, others[1].GameObjectId);
        Hit(DutyActions.GlareIII, glare.Amount, 3, set: 2);
        Run(2.5f);
        player.AddStatusParam(ArcaneCircle, 0, 20f, others[0].GameObjectId);
        player.AddStatusParam(ArcaneCircle, 0, 20f, others[2].GameObjectId);
        player.AddStatusParam(StarryMuse, 0, 20f, others[3].GameObjectId);
        Hit(DutyActions.GlareIII, glare.Amount, 4, set: 3);
        Hit(AutoAttackHandler.AttackActionId, DutyActions.AutoAttackHit, 5, set: 3);
        Run(2.5f);
        Heal(6);
        Run(2.5f);
        Hit(Dia, diaHit, 7, set: 3);
        dotSet = 3;
        Run(6f);
        foreach (var statusId in new[] { ArcaneCircle, StarryMuse })
            foreach (var source in others.Take(4))
                player.RemoveStatus(statusId, source.GameObjectId);
        Hit(DutyActions.GlareIII, glare.Amount, 8, set: 0);
        Run(9f);
        Assert.Multiple(() =>
        {
            Assert.That(player.ActiveStatuses.Where(status => status.StatusId is ArcaneCircle or StarryMuse), Is.Empty);
            Assert.That(distinct, Does.Contain($"{DutyActions.GlareIII}").And.Contain($"{AutoAttackHandler.AttackActionId}").And.Contain("tick"),
                "a hit, a swing and a tick each roll apart under no buff, 3%, 5% and both");
            Assert.That(ticks, Is.GreaterThan(2), "Dia ticked before and after the buffs went");
            Assert.That(pulses, Is.GreaterThan(0));
        });
    }

    // Searing Light's 2703 raises the White Mage's hits, swing and Dia ticks 5% once however many sources hold it, and after
    // Arcane Circle's and Starry Muse's in turn. Streams for a doubled 2703 and for the other two without it draw in step
    // as decoys, so a buff counted twice or left out is caught.
    [Test]
    public void SearingLightRaisesTheHoldersDamageOnceAfterTheOtherTwoAndADotKeepsItsPlacement()
    {
        using var duty = Start(JobId.WhiteMage, PartyRole.RegenHealer, Even);
        var combat = duty.Combat;
        var player = duty.Player;
        var boss = combat.Boss!;
        var others = duty.Game.World.Party.AllMembers().Where(member => member is not SimPlayer).ToList();
        CombatStats[] sets = [Even, Even with { DamageBonuses = [5] }, Even with { DamageBonuses = [5, 5] },
            Even with { DamageBonuses = [3, 5] }, Even with { DamageBonuses = [3, 5, 5] }];
        var root = duty.Game.World.Rng;
        var hits = sets.Select(_ => root.Fork("duty-hits")).ToArray();
        foreach (var entry in duty.Fake.BattleCharas.ActionEffects.SelectMany(e => e.Effect.Targets?.SelectMany(t => t.Effects ?? []) ?? []))
            if (entry.Type == 3) foreach (var stream in hits) Even.Roll(1, 0, stream);
        var unlike = new List<(int Set, int Decoy)>();
        T Rolled<T>(int set, int decoy, Func<CombatStats, Rng, T> roll)
        {
            var rolled = sets.Select((stats, i) => roll(stats, hits[i])).ToList();
            if (!Equals(rolled[set], rolled[decoy])) unlike.Add((set, decoy));
            return rolled[set];
        }
        var dot = DutyActions.FindDot(JobId.WhiteMage, Dia)!;
        var glare = DutyActions.Find(JobId.WhiteMage, DutyActions.GlareIII)!;
        var diaHit = DutyActions.PlayerHit(Natives.Data.Action(Dia)!);
        var (dotSet, ticks) = ((Set: 0, Decoy: 0), 0);
        void Run(float seconds)
        {
            for (var i = 0; i < seconds / 0.5f; i++) combat.Tick(0.5f, runBots: false);
            var ticked = duty.Fake.Timeline.Rows.Where(row => row["kind"] == "ac" && row["id"] == "0x605" && row["actor"] == DutyHarness.Id(boss))
                .Select(row => Convert.ToUInt32(row["p"].Split(',')[1], 16)).Skip(ticks).ToList();
            Assert.That(ticked, Is.EqualTo(ticked.Select(_ => Rolled(dotSet.Set, dotSet.Decoy, (stats, rng) => stats.RollTick(dot.AmountPerTick, rng))).ToList()));
            ticks += ticked.Count;
        }
        void Hit(uint actionId, uint amount, ushort sequence, int set, int decoy)
        {
            var hit = Press(duty, actionId, boss, sequence, handler: false).Press.DamageHits!.Single();
            Assert.That((hit.Amount, hit.HitFlags), Is.EqualTo(Rolled(set, decoy, (stats, rng) => stats.Roll(amount, 0, rng))));
        }

        player.AddStatusParam(SearingLight, 0, 20f, others[0].GameObjectId);
        player.AddStatusParam(SearingLight, 0, 20f, others[1].GameObjectId);
        Hit(DutyActions.GlareIII, glare.Amount, 1, set: 1, decoy: 2);
        Run(2.5f);
        player.AddStatusParam(ArcaneCircle, 0, 20f, others[2].GameObjectId);
        player.AddStatusParam(StarryMuse, 0, 20f, others[3].GameObjectId);
        Hit(DutyActions.GlareIII, glare.Amount, 2, set: 4, decoy: 3);
        Hit(AutoAttackHandler.AttackActionId, DutyActions.AutoAttackHit, 3, set: 4, decoy: 3);
        Run(2.5f);
        Hit(Dia, diaHit, 4, set: 4, decoy: 3);
        dotSet = (4, 3);
        Run(3.5f);
        foreach (var (statusId, source) in new[] { (SearingLight, 0), (SearingLight, 1), (ArcaneCircle, 2), (StarryMuse, 3) })
            player.RemoveStatus(statusId, others[source].GameObjectId);
        Run(6f);
        Assert.Multiple(() =>
        {
            Assert.That(unlike, Does.Contain((1, 2)), "two sources' 2703 counted once");
            Assert.That(unlike.Where(pair => pair == (4, 3)).Count(), Is.GreaterThan(3), "2703 kept with the other two on hits, swing and ticks");
            Assert.That(ticks, Is.GreaterThan(2), "Dia ticked under the buffs and after they went");
        });
    }
}
