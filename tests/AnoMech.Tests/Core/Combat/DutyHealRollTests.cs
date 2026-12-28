using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

// The ledger's heals from the healer's own stats: each target's critical and spread, the shields their share of it, a
// regen's pulses from the stats it was cast with, Recitation's sure critical, and a bot's release listing what it settled.
public class DutyHealRollTests
{
    private const ushort Galvanize = 297, Catalyze = 1918, RecitationStatus = 1896;
    private const uint Recitation = 16542;
    private const byte CriticalHeal = 0x20;
    // A critical about one heal in two, at ×1.85.
    private static readonly CombatStats Even = new(CombatStats.SupportedLevel, 6_675, 420, CombatStatsSource.Synced);
    private static readonly CombatStats Plain = new(CombatStats.SupportedLevel, 420, 420, CombatStatsSource.Synced);
    private static readonly CombatStats Keen = new(CombatStats.SupportedLevel, 10_000, 420, CombatStatsSource.Synced);

    // A direct heal: its critical, then a 97-103% spread, each floored.
    internal static bool HealsTo(uint amount, uint baseAmount, bool critical, CombatStats stats)
        => Enumerable.Range(97, 7).Any(spread => (critical ? (long)baseAmount * stats.CriticalMultiplier / 1000 : baseAmount) * spread / 100 == amount);

    // A regen's pulse: the spread, then whichever critical the stats roll.
    internal static bool PulsesTo(uint amount, uint baseAmount, CombatStats stats)
        => Enumerable.Range(97, 7).Any(spread => new[] { false, true }.Any(critical =>
        {
            var healed = (long)baseAmount * spread / 100;
            return (critical ? healed * stats.CriticalMultiplier / 1000 : healed) == amount;
        }));

    internal static uint Amount(ActionEffectEntry heal) => (uint)(heal.Value | heal.Param3 << 16);

    // 0x14 where a refused main shield's gain would be.
    private static ActionEffectEntry Refused(ushort statusId) => new(0x14, 0, 0, 0, 0, 0, statusId);

    // The seat's job and stats, every other member gathered beside it and idle.
    private static DutyHarness Start(JobId job, PartyRole seat, CombatStats? stats)
    {
        var duty = new DutyHarness(seat, debugBot: false, job: (byte)job) { SelectedAi = null };
        duty.Fake.Zone.CombatStats = stats;
        duty.Start();
        var others = duty.Game.World.Party.AllMembers().Where(member => member is not SimPlayer).ToList();
        for (var i = 0; i < others.Count; i++)
            others[i].SetPosition(duty.Player.Position + new Vector3(MathF.Cos(i), 0f, MathF.Sin(i)));
        duty.Frame();
        return duty;
    }

    private static void Tick(DutyHarness duty, float seconds)
    {
        for (var i = 0; i < seconds / 0.5f; i++) duty.Combat.Tick(0.5f, runBots: false);
    }

    private static DutyAction ActionOf(JobId job, uint id) => DutyActions.Find(job, id)!;

    // A press as the local client makes it: the ledger, the client's own job handler, then the effect it shows. A
    // weaponskill skips the handler, whose gauges the fake client lacks.
    private static (PlayerAction Press, ActionEffectData? Shown) Press(DutyHarness duty, uint actionId, SimCharacter target, ushort sequence, bool handler = true)
    {
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)target.GameObjectId) { SourceSequence = sequence };
        duty.Fake.UserActions.Act(press);
        if (handler) new JobActionHandler().OnAction(ActionType.Action, actionId, (ulong)target.GameObjectId);
        ActionEffectHandler.Send(press, ComboRole.None);
        var effect = ((FakeBattleChara)duty.Fake.BattleCharas.LocalPlayer).LastLocalActionEffect;
        return (press, effect?.SourceSequence == sequence ? effect : null);
    }

    private static IReadOnlyList<ActionEffectEntry>? Entries(ActionEffectData? effect, SimCharacter member)
        => effect?.Targets?.SingleOrDefault(target => target.Id == member.GameObjectId).Effects;

    // The regen pulses the target's client was sent from one source.
    private static uint[] Pulses(DutyHarness duty, SimCharacter target, SimCharacter source)
        => duty.Fake.Timeline.Rows.Where(row => row["kind"] is "ac" or "ac_self" && row["id"] == "0x604" && row["actor"] == DutyHarness.Id(target)
                && Convert.ToUInt32(row["p"].Split(',')[2], 16) == source.GameObjectId.ObjectId)
            .Select(row => Convert.ToUInt32(row["p"].Split(',')[1], 16)).ToArray();

    // Every target of one Concitation rolls its own critical and spread: what it lists is what the ledger restored, the
    // critical in Param1 and nothing in Param0, and Galvanize takes 180% of it. One at full HP still lists the heal it
    // rolled, and is shielded by its share.
    [Test]
    public void EachTargetOfAPartyHealRollsItsOwnAndIsShieldedByItsShare()
    {
        using var duty = Start(JobId.Scholar, PartyRole.ShieldHealer, Even);
        var combat = duty.Combat;
        var party = duty.Game.World.Party.AllMembers().Where(combat.Tracks).ToList();
        foreach (var member in party.Where(member => member is not SimPlayer)) combat.SetHp(member, 1_000);
        var (_, shown) = Press(duty, DutyActions.Concitation, duty.Player, 1);

        Assert.Multiple(() =>
        {
            Assert.That(party.Count(member => Entries(shown, member) is not null), Is.EqualTo(8), "all within reach");
            foreach (var member in party)
            {
                if (Entries(shown, member) is not { Count: > 0 } entries) continue;
                var heal = entries[0];
                var amount = Amount(heal);
                var full = member is SimPlayer;
                Assert.That(entries, Is.EqualTo(new[] { ActionEffectEntry.Heal(amount) with { Param1 = heal.Param1 }, ActionEffectEntry.StatusGain(Galvanize) }));
                Assert.That(heal.Param1 is 0 or CriticalHeal, Is.True, "a critical in Param1");
                Assert.That(HealsTo(amount, 20_000, heal.Param1 == CriticalHeal, Even), Is.True, "one roll at the healer's stats");
                Assert.That(combat.Hp(member), Is.EqualTo(full ? combat.MaxHp(member) : 1_000 + amount), "the ledger restored what it lists");
                Assert.That(combat.Shield(member), Is.EqualTo(amount * 180 / 100), "Galvanize: 180% of the heal rolled");
            }
            Assert.That(party.Select(member => Entries(shown, member)?.FirstOrDefault().Param1).Distinct().Count(), Is.EqualTo(2),
                "not one roll shared by the party");
        });
    }

    // A critical Adloquium adds Catalyze and a critical Eukrasian Diagnosis Differential Diagnosis, each 180% of the heal,
    // listed after the heal's own shield; Eukrasian Prognosis II's 360% is the only shield either way. A recast's main
    // shield replaces the one held unless it is weaker than what is left of it, when 0x14 lists it refused; its critical
    // shield replaces the earlier one's either way. None adds to another.
    [TestCase(JobId.Scholar, DutyActions.Adloquium, 40_000u, Galvanize, 180u, Catalyze)]
    [TestCase(JobId.Sage, DutyActions.EukrasianDiagnosis, 40_000u, (ushort)2607, 180u, (ushort)2608)]
    [TestCase(JobId.Sage, DutyActions.EukrasianPrognosisII, 20_000u, (ushort)2609, 360u, (ushort)0)]
    public void ACriticalHealAddsItsSecondShieldAndARecastReplacesEach(JobId job, uint actionId, uint baseAmount, ushort shield, uint share, ushort criticalShield)
    {
        using var duty = Start(job, PartyRole.ShieldHealer, Even);
        var combat = duty.Combat;
        var target = actionId == DutyActions.EukrasianPrognosisII ? duty.Player : duty.Member(PartyRole.MainTank);
        var expected = new Dictionary<ushort, uint>();
        var (criticals, plain, refusals) = (0, 0, 0);
        for (ushort press = 1; press <= 10; press++)
        {
            var timer = target.FindStatus(shield)?.RemainingTime;
            combat.SetMp(duty.Player, 10_000);
            if (job == JobId.Sage) Press(duty, DutyActions.Eukrasia, duty.Player, (ushort)(100 + press));
            combat.SetHp(target, 1_000);
            var entries = Entries(Press(duty, actionId, target, press).Shown, target);
            Assert.That(entries, Is.Not.Null.And.Not.Empty, $"press {press}");
            var heal = entries![0];
            var critical = heal.Param1 == CriticalHeal;
            var amount = Amount(heal);
            var refused = expected.TryGetValue(shield, out var held) && amount * share / 100 < held;
            if (!refused) expected[shield] = amount * share / 100;
            if (critical && criticalShield != 0) expected[criticalShield] = amount * 180 / 100;
            var listed = new List<ActionEffectEntry> { refused ? Refused(shield) : ActionEffectEntry.StatusGain(shield) };
            if (critical && criticalShield != 0) listed.Add(ActionEffectEntry.StatusGain(criticalShield));
            Assert.Multiple(() =>
            {
                Assert.That(entries.Skip(1), Is.EqualTo(listed), $"press {press}: the heal's shield or its refusal, then the critical's");
                Assert.That(target.FindStatus(shield)!.RemainingTime, refused ? Is.EqualTo(timer) : Is.EqualTo(30f), $"press {press}: refreshed only when taken");
                Assert.That((heal.Type, heal.Param0), Is.EqualTo(((byte)0x04, (byte)0)));
                Assert.That(HealsTo(amount, baseAmount, critical, Even), Is.True, $"press {press}: one roll");
                Assert.That(combat.Hp(target), Is.EqualTo(1_000 + amount));
                Assert.That(combat.Shield(target), Is.EqualTo(expected.Values.Sum(v => (long)v)), $"press {press}: each shield replaced, none added up");
                if (criticalShield != 0) Assert.That(target.HasStatus(criticalShield), Is.EqualTo(expected.ContainsKey(criticalShield)));
            });
            if (critical) criticals++;
            else plain++;
            if (refused) refusals++;
            Tick(duty, 2.6f);
        }
        Assert.That((criticals > 1, plain > 0, refusals is > 0 and < 9), Is.EqualTo((true, true, true)),
            "critical and plain heals both rolled, a critical recast, and recasts both refused and taken");
    }

    // Recitation is the ledger's to grant, from an accepted press under its own recast, with the replays' one entry. Only
    // a heal it covers that the ledger accepts spends it, critical and free of MP; a refused one, or a heal it doesn't
    // cover, leaves it.
    [Test]
    public void RecitationIsGrantedByTheLedgerAndOnlyAnAcceptedHealItCoversSpendsIt()
    {
        using var duty = Start(JobId.Scholar, PartyRole.ShieldHealer, null);
        var combat = duty.Combat;
        var player = duty.Player;
        var tank = duty.Member(PartyRole.MainTank);
        var dead = duty.Member(PartyRole.OffTank);
        dead.Die(SimCharacterDeathExtensions.Environment, "test");
        combat.SetMp(player, 10_000);

        var (_, granted) = Press(duty, Recitation, player, 1);
        Assert.Multiple(() =>
        {
            Assert.That(player.HasStatus(RecitationStatus), Is.True);
            Assert.That(Entries(granted, player), Is.EqualTo(new[] { new ActionEffectEntry(0x0E, 0, 0, 0, 0, 0, RecitationStatus) }));
            Assert.That(combat.Recasting(player, Recitation), Is.True);
        });

        var (refused, _) = Press(duty, DutyActions.Adloquium, dead, 2);
        Assert.Multiple(() =>
        {
            Assert.That(refused.Heals, Is.Null, "the dead can't be healed");
            Assert.That(player.HasStatus(RecitationStatus), Is.True, "a refused heal spends nothing");
            Assert.That(combat.Mp(player), Is.EqualTo(10_000u));
        });

        var (succor, _) = Press(duty, DutyActions.Succor, player, 3);
        Assert.Multiple(() =>
        {
            Assert.That(succor.Heals, Is.Not.Null);
            Assert.That(player.HasStatus(RecitationStatus), Is.True, "Succor isn't one it covers");
            Assert.That(combat.Mp(player), Is.EqualTo(9_000u));
        });

        Tick(duty, 2.6f);
        combat.SetMp(player, 0);
        combat.SetHp(tank, 1_000);
        Assert.That(combat.Validate(player, ActionOf(JobId.Scholar, DutyActions.Adloquium), (ulong)tank.GameObjectId),
            Is.EqualTo(DutyActionRefusal.None), "the MP gate lets it through at 0 MP");
        var entries = Entries(Press(duty, DutyActions.Adloquium, tank, 4).Shown, tank);
        Assert.That(entries, Is.Not.Null.And.Not.Empty);
        Assert.Multiple(() =>
        {
            Assert.That(entries![0].Param1, Is.EqualTo(CriticalHeal), "sure to be critical");
            Assert.That(HealsTo(Amount(entries[0]), 40_000, critical: true, CombatStats.Baseline), Is.True);
            Assert.That(entries.Skip(1), Is.EqualTo(new[] { ActionEffectEntry.StatusGain(Galvanize), ActionEffectEntry.StatusGain(Catalyze) }));
            Assert.That(player.HasStatus(RecitationStatus), Is.False, "spent");
            Assert.That(combat.Mp(player), Is.EqualTo(0u), "free");
        });

        Tick(duty, 2.6f);
        Assert.That(combat.Validate(player, ActionOf(JobId.Scholar, DutyActions.Adloquium), (ulong)tank.GameObjectId),
            Is.EqualTo(DutyActionRefusal.NotEnoughMana), "without it, 0 MP is refused");
        combat.SetMp(player, 9_000);
        Press(duty, DutyActions.Adloquium, tank, 5);
        Press(duty, Recitation, player, 6);
        Assert.Multiple(() =>
        {
            Assert.That(combat.Mp(player), Is.EqualTo(8_000u), "the next costs its MP again");
            Assert.That(player.HasStatus(RecitationStatus), Is.False, "nothing granted under its recast");
        });
    }

    // A main shield (Galvanize here) is refused while the one held has more left than the new one's share of its heal: the
    // heal still lands, the held shield keeps its amount and timer, and 0x14 lists the refusal where the gain would be.
    // Once absorbing leaves it less than that, the same weaker shield takes its place.
    [Test]
    public void AWeakerMainShieldIsRefusedUntilTheHeldOneHasLessLeft()
    {
        using var duty = Start(JobId.Scholar, PartyRole.ShieldHealer, Plain);
        var combat = duty.Combat;
        var tank = duty.Member(PartyRole.MainTank);
        var adloquium = Press(duty, DutyActions.Adloquium, tank, 1).Press.Heals!.Single();
        Assert.That(adloquium.Critical, Is.False, "seeded: no Catalyze");
        var held = adloquium.Amount * 180 / 100;
        Tick(duty, 2.6f);
        var timer = tank.FindStatus(Galvanize)!.RemainingTime;
        combat.SetHp(tank, 1_000);
        var (press, shown) = Press(duty, DutyActions.Concitation, tank, 2);
        var weaker = press.Heals!.Single(heal => heal.Target.EntityId == tank.EntityId);
        Assert.Multiple(() =>
        {
            Assert.That(weaker.Amount * 180 / 100, Is.LessThan(held));
            Assert.That(combat.Hp(tank), Is.EqualTo(1_000 + weaker.Amount), "healed all the same");
            Assert.That(Entries(shown, tank)!.Skip(1), Is.EqualTo(new[] { Refused(Galvanize) }));
            Assert.That(combat.Shield(tank), Is.EqualTo(held));
            Assert.That(tank.FindStatus(Galvanize)!.RemainingTime, Is.EqualTo(timer), "not refreshed");
            Assert.That(Entries(shown, duty.Player)!.Skip(1), Is.EqualTo(new[] { ActionEffectEntry.StatusGain(Galvanize) }), "granted where none was held");
        });

        combat.Commit(tank, held - 10_000);
        Tick(duty, 2.6f);
        var (takeover, taken) = Press(duty, DutyActions.Concitation, tank, 3);
        var share = takeover.Heals!.Single(heal => heal.Target.EntityId == tank.EntityId).Amount * 180 / 100;
        Assert.Multiple(() =>
        {
            Assert.That(share, Is.GreaterThan(10_000u).And.LessThan(held));
            Assert.That(Entries(taken, tank)!.Skip(1), Is.EqualTo(new[] { ActionEffectEntry.StatusGain(Galvanize) }));
            Assert.That(combat.Shield(tank), Is.EqualTo(share), "its whole share, nothing kept of the old one");
            Assert.That(tank.FindStatus(Galvanize)!.RemainingTime, Is.EqualTo(30f), "refreshed");
        });
    }

    // Catalyze, a critical's own shield, is none of the main shields: a refused Galvanize leaves it as it was, and with the
    // Galvanize cleared, a Galvanize weaker than that Catalyze is taken. A cleared main shield holds nothing back.
    [Test]
    public void ACriticalsOwnShieldStaysApartFromTheMainShields()
    {
        using var duty = Start(JobId.Scholar, PartyRole.ShieldHealer, Plain);
        var combat = duty.Combat;
        var tank = duty.Member(PartyRole.MainTank);
        Press(duty, Recitation, duty.Player, 1);
        var adloquium = Press(duty, DutyActions.Adloquium, tank, 2).Press.Heals!.Single();
        var layer = adloquium.Amount * 180 / 100;
        Tick(duty, 2.6f);
        var timers = (tank.FindStatus(Galvanize)!.RemainingTime, tank.FindStatus(Catalyze)!.RemainingTime);
        var (_, refused) = Press(duty, DutyActions.Concitation, tank, 3);
        Assert.Multiple(() =>
        {
            Assert.That(adloquium.Critical, Is.True);
            Assert.That(Entries(refused, tank)!.Skip(1), Is.EqualTo(new[] { Refused(Galvanize) }));
            Assert.That(combat.Shield(tank), Is.EqualTo(2 * layer));
            Assert.That((tank.FindStatus(Galvanize)!.RemainingTime, tank.FindStatus(Catalyze)!.RemainingTime), Is.EqualTo(timers));
        });

        tank.RemoveStatus(Galvanize);
        Tick(duty, 2.6f);
        var (press, shown) = Press(duty, DutyActions.Concitation, tank, 4);
        var share = press.Heals!.Single(heal => heal.Target.EntityId == tank.EntityId).Amount * 180 / 100;
        Assert.Multiple(() =>
        {
            Assert.That(share, Is.LessThan(layer), "weaker than the Catalyze still held");
            Assert.That(Entries(shown, tank)!.Skip(1), Is.EqualTo(new[] { ActionEffectEntry.StatusGain(Galvanize) }));
            Assert.That(combat.Shield(tank), Is.EqualTo(share + layer));
            Assert.That(tank.FindStatus(Catalyze)!.RemainingTime, Is.LessThanOrEqualTo(timers.Item2), "Catalyze as it was");
        });
    }

    // Galvanize and the Sage's two Eukrasian shields are one kind: a target holds one of them. A bot Scholar's Concitation,
    // weaker than a Eukrasian Diagnosis held, is refused there and its release lists so; once the Diagnosis has less left,
    // a Eukrasian Prognosis II takes its place, and that of each Galvanize it outweighs.
    [Test]
    public void GalvanizeAndTheEukrasianShieldsAreOneKind()
    {
        const ushort diagnosisShield = 2607, prognosisShield = 2609;
        using var duty = Start(JobId.Sage, PartyRole.RegenHealer, Plain);
        var combat = duty.Combat;
        var tank = duty.Member(PartyRole.MainTank);
        var scholar = duty.Member(PartyRole.ShieldHealer);
        var party = duty.Game.World.Party.AllMembers().Where(combat.Tracks).ToList();
        Press(duty, DutyActions.Eukrasia, duty.Player, 1);
        var diagnosis = Press(duty, DutyActions.EukrasianDiagnosis, tank, 2).Press.Heals!.Single();
        Assert.That(diagnosis.Critical, Is.False, "seeded: no Differential Diagnosis");
        var held = diagnosis.Amount * 180 / 100;
        var timer = tank.FindStatus(diagnosisShield)!.RemainingTime;

        combat.SetHp(tank, 1_000);
        Assert.That(combat.BotUse(scholar, ActionOf(JobId.Scholar, DutyActions.Concitation), scholar), Is.EqualTo(DutyActionRefusal.None));
        Tick(duty, 2.5f);
        var (_, _, release) = duty.Fake.BattleCharas.ActionEffects.Single(e => e.Caster == scholar.EntityId && e.Effect.ActionId == DutyActions.Concitation);
        var listed = Entries(release, tank)!;
        Assert.Multiple(() =>
        {
            Assert.That(combat.Hp(tank), Is.EqualTo(1_000 + Amount(listed[0])), "healed all the same");
            Assert.That(listed.Skip(1), Is.EqualTo(new[] { Refused(Galvanize) }));
            Assert.That((tank.HasStatus(diagnosisShield), tank.HasStatus(Galvanize), combat.Shield(tank)), Is.EqualTo((true, false, held)));
            Assert.That(tank.FindStatus(diagnosisShield)!.RemainingTime, Is.LessThanOrEqualTo(timer), "not refreshed");
            Assert.That(party.Where(member => member != tank).All(member => member.HasStatus(Galvanize)), Is.True, "granted where none was held");
        });

        combat.Commit(tank, held - 10_000);
        var galvanized = party.ToDictionary(member => member, member => member == tank ? 10_000u : combat.Shield(member));
        Tick(duty, 0.5f);
        Press(duty, DutyActions.Eukrasia, duty.Player, 3);
        var (prognosis, shown) = Press(duty, DutyActions.EukrasianPrognosisII, duty.Player, 4);
        Assert.That(prognosis.Heals, Has.Count.EqualTo(party.Count));
        Assert.Multiple(() =>
        {
            foreach (var heal in prognosis.Heals!)
            {
                var member = party.Single(m => m.EntityId == heal.Target.EntityId);
                var share = heal.Amount * 360 / 100;
                Assert.That(share, Is.GreaterThan(galvanized[member]));
                Assert.That(Entries(shown, member)!.Skip(1), Is.EqualTo(new[] { ActionEffectEntry.StatusGain(prognosisShield) }));
                Assert.That((member.HasStatus(prognosisShield), member.HasStatus(diagnosisShield), member.HasStatus(Galvanize), combat.Shield(member)),
                    Is.EqualTo((true, false, false, share)), "the one main shield left");
            }
        });
    }

    // A heal Recitation covers that only the client settles, as Indomitability, still spends it on the ledger, which the
    // client's own handler now leaves it to.
    [Test]
    public void AHealTheLedgerDoesNotSettleStillSpendsRecitation()
    {
        const uint indomitability = 3583;
        using var duty = Start(JobId.Scholar, PartyRole.ShieldHealer, null);
        Press(duty, Recitation, duty.Player, 1);
        Assert.That(duty.Player.HasStatus(RecitationStatus), Is.True);
        Press(duty, indomitability, duty.Player, 2, handler: false);
        Assert.That(duty.Player.HasStatus(RecitationStatus), Is.False);
    }

    // A regen pulses from its caster's stats as it was cast, each pulse a roll of its own; the caster's recast takes them
    // afresh, and another caster's regen on the same target keeps its own beside it.
    [Test]
    public void ARegenPulsesFromTheStatsItWasCastWithUntilItsCasterRecastsIt()
    {
        using var duty = Start(JobId.WhiteMage, PartyRole.ShieldHealer, Plain);
        var combat = duty.Combat;
        var player = duty.Player;
        var bot = duty.Member(PartyRole.RegenHealer);
        combat.SetHp(player, 1_000);
        Press(duty, DutyActions.Regen, player, 1);
        Assert.That(combat.BotUse(bot, ActionOf(JobId.WhiteMage, DutyActions.Regen), player), Is.EqualTo(DutyActionRefusal.None));
        duty.Game.World.Party.SetCombatStats(new Dictionary<PartyRole, CombatStats?> { [PartyRole.ShieldHealer] = Keen });
        Tick(duty, 9f);
        var placed = Pulses(duty, player, player);
        combat.SetHp(player, 1_000);
        Press(duty, DutyActions.Regen, player, 2);
        Tick(duty, 9f);
        combat.SetHp(player, 1_000);
        Tick(duty, 9f);
        var recast = Pulses(duty, player, player).Skip(placed.Length).ToArray();
        var beside = Pulses(duty, player, bot);
        Assert.Multiple(() =>
        {
            Assert.That(placed, Has.Length.GreaterThanOrEqualTo(2));
            Assert.That(placed.Select(pulse => PulsesTo(pulse, 18_750, Plain)), Is.All.True, "the stats it was cast with");
            Assert.That(recast, Has.Length.EqualTo(6));
            Assert.That(recast.Select(pulse => PulsesTo(pulse, 18_750, Keen)), Is.All.True, "the recast's");
            Assert.That(recast.Any(pulse => !PulsesTo(pulse, 18_750, Plain)), Is.True, "a critical only the new stats roll");
            Assert.That(placed.Concat(recast).Distinct().Count(), Is.GreaterThan(2), "each pulse a roll of its own");
            Assert.That(beside, Has.Length.EqualTo(6), "the other caster's, beside it");
            Assert.That(beside.Select(pulse => PulsesTo(pulse, 18_750, CombatStats.Baseline)), Is.All.True);
        });
    }

    // A pulse at full HP heals nothing and still rolls: the pulses after it are those of a target low throughout, and the
    // ledger takes each one.
    [Test]
    public void APulseAtFullHpStillRollsAndTheLedgerTakesEachPulse()
    {
        (uint[] Later, uint Healed) Run(bool fullFirst)
        {
            using var duty = Start(JobId.WhiteMage, PartyRole.RegenHealer, Even);
            var combat = duty.Combat;
            if (!fullFirst) combat.SetHp(duty.Player, 1_000);
            Press(duty, DutyActions.Regen, duty.Player, 1);
            Tick(duty, 6f);
            var early = Pulses(duty, duty.Player, duty.Player).Length;
            combat.SetHp(duty.Player, 1_000);
            Tick(duty, 12f);
            return (Pulses(duty, duty.Player, duty.Player).Skip(early).ToArray(), combat.Hp(duty.Player)!.Value - 1_000);
        }

        var low = Run(fullFirst: false);
        var full = Run(fullFirst: true);
        Assert.Multiple(() =>
        {
            Assert.That(low.Later, Has.Length.EqualTo(4));
            Assert.That(full.Later, Is.EqualTo(low.Later));
            Assert.That(low.Healed, Is.EqualTo(low.Later.Sum(pulse => (long)pulse)));
            Assert.That(low.Later.Select(pulse => PulsesTo(pulse, 18_750, Even)), Is.All.True);
        });
    }

    // A bot's party heal lists on each target the heal, critical and shield the ledger settled, and confirms each.
    [Test]
    public void ABotsPartyHealListsWhatTheLedgerSettledOnEachTarget()
    {
        using var duty = Start(JobId.WhiteMage, PartyRole.RegenHealer, null);
        var combat = duty.Combat;
        var scholar = duty.Member(PartyRole.ShieldHealer);
        var party = duty.Game.World.Party.AllMembers().Where(combat.Tracks).ToList();
        foreach (var member in party) combat.SetHp(member, 1_000);
        Assert.That(combat.BotUse(scholar, ActionOf(JobId.Scholar, DutyActions.Concitation), scholar), Is.EqualTo(DutyActionRefusal.None));
        Tick(duty, 2.5f);

        var (_, sequence, release) = duty.Fake.BattleCharas.ActionEffects
            .Single(e => e.Caster == scholar.EntityId && e.Effect.ActionId == DutyActions.Concitation);
        var targets = release.Targets ?? [];
        var results = duty.Fake.BattleCharas.EffectResults.Where(result => result.Sequence == sequence).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(targets.Select(target => target.Id), Is.EquivalentTo(party.Select(member => member.GameObjectId)));
            for (var i = 0; i < targets.Count; i++)
            {
                var member = party.Single(m => m.GameObjectId == targets[i].Id);
                if (targets[i].Effects is not { Count: 2 } entries)
                {
                    Assert.Fail($"{((ISimPartyMember)member).Role}: no heal and shield listed");
                    continue;
                }
                var amount = Amount(entries[0]);
                Assert.That((entries[0].Type, entries[0].Param0), Is.EqualTo(((byte)0x04, (byte)0)));
                Assert.That(HealsTo(amount, 20_000, entries[0].Param1 == CriticalHeal, CombatStats.Baseline), Is.True);
                Assert.That(entries[1], Is.EqualTo(ActionEffectEntry.StatusGain(Galvanize)));
                Assert.That(combat.Hp(member), Is.EqualTo(1_000 + amount), $"{((ISimPartyMember)member).Role}: listed as the ledger settled it");
                Assert.That(combat.Shield(member), Is.EqualTo(amount * 180 / 100));
                Assert.That(results.Any(result => result.Character == member.EntityId && result.TargetIndex == i && result.Health == member.Proxy!.Health),
                    Is.True, $"{((ISimPartyMember)member).Role}: its result confirmed");
            }
        });
    }

    // Heals draw from their own stream: a bot's heals between a seat's hits leave the hits, and the mechanics' stream, as
    // with none.
    [Test]
    public void HealsLeaveTheHitsAndTheMechanicsStreamsAlone()
    {
        (List<(uint, byte)> Hits, int Mechanics) Play(bool heals)
        {
            using var duty = Start(JobId.Samurai, PartyRole.MeleeDpsA, Even);
            var combat = duty.Combat;
            var boss = combat.Boss!;
            var scholar = duty.Member(PartyRole.ShieldHealer);
            duty.Player.SetPosition(boss.Position + 2f * Vector3.UnitZ);
            scholar.SetPosition(boss.Position + 2f * Vector3.UnitZ + Vector3.UnitX);
            duty.Frame();
            var hits = new List<(uint, byte)>();
            for (ushort i = 1; i <= 3; i++)
            {
                if (heals)
                {
                    foreach (var member in duty.Game.World.Party.AllMembers().Where(combat.Tracks)) combat.SetHp(member, 1_000);
                    Assert.That(combat.BotUse(scholar, ActionOf(JobId.Scholar, DutyActions.Concitation), scholar), Is.EqualTo(DutyActionRefusal.None));
                }
                Tick(duty, 2.5f);
                var press = Press(duty, 7480, boss, i, handler: false).Press;
                hits.Add(press.DamageHits is [var hit] ? (hit.Amount, hit.HitFlags) : (0u, (byte)0));
            }
            return (hits, duty.Game.World.Rng.Next(int.MaxValue));
        }

        var with = Play(heals: true);
        var without = Play(heals: false);
        Assert.Multiple(() =>
        {
            Assert.That(without.Hits.All(hit => hit.Item1 > 0), Is.True);
            Assert.That(with.Hits, Is.EqualTo(without.Hits));
            Assert.That(with.Mechanics, Is.EqualTo(without.Mechanics));
        });
    }
}
