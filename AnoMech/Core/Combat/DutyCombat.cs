using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace AnoMech.Core.Combat;

internal enum DutyActionRefusal
{
    None,
    Closed,
    CasterDead,
    ActionsLocked,
    NoTarget,
    TargetDead,
    OutOfRange,
    OnCooldown,
    NotEnoughMana,
    AlreadyCasting,
    WrongJob,
    TargetAlive,
    AlreadyOfferedRaise,
    Untargetable,
    Invulnerable,
    MissingStatus,
}

internal readonly record struct RaiseOffer(long Id, PartyRole Caster);

// One run's authoritative HP, MP, shields and cooldowns, for a scenario that opted in through
// SimWorld.Combat. What an action hits is still the enemy action's own area and effects: this only
// says what a survivable hit costs. In multiplayer only the host runs this ledger.
internal sealed class DutyCombat : IDisposable
{
    // Network and frame slack on a press the client itself already allowed.
    private const float CooldownTolerance = 0.1f;
    private const float MovedDistance = 0.1f;
    private const float ShieldDisplayScale = 100f;
    private const float ReleaseAnimationLock = 0.6f;
    private const float HealerLimitBreakRaiseDelay = 1.2f;
    // The 7.58 Pulse of Life EffectResult carries 6.0f for status 418 on each revived seat.
    private const float LimitBreakProtectionSeconds = 6f;
    private const float RaiseProtectionSeconds = 5f;
    private const ushort Transcendent = 418;
    private const ushort RaiseOffered = 148;
    private const ushort Weakness = 43;
    private const ushort BrinkOfDeath = 44;
    private const float RaiseOfferSeconds = 60f;
    private const float BotRaiseAcceptanceSeconds = 2f;
    private const float WeaknessSeconds = 100f;
    // The 7.58 replays: Walking Dead's gain carries 1500, Living Dead's Cure potency, for a fresh 10s.
    private const int WalkingDeadParam = 1500;
    private const float WalkingDeadSeconds = 10f;
    // UNVERIFIED prototype: non-critical Walking Dead heals in the 7.58 replays were 64-81k of ~233k max HP.
    private const uint WalkingDeadHealPercent = 30;
    // UNVERIFIED prototype: 51 single-target Life Surge weaponskills in one 7.58 replay healed 18.9089-18.9123% of the
    // damage shown. Not a formula: two earlier hits did not fit, and no replay had an area weaponskill under it.
    private const double LifeSurgeHealRatio = 0.1891;
    // The 7.58 replays' 14 Esuna Full EffectResults came 1,073-1,152 ms after its ActionEffect, about 1.11s at the median.
    private const float EsunaResultDelay = 1.11f;

    private readonly SimWorld world;
    // Handed to the JobActions and ActionTargets paths; the run's own stream, so a seed replays them.
    private readonly Random actionRng;
    // The players' and bots' critical, direct and spread rolls, apart from the mechanics' and the actions' streams.
    private readonly Rng hitRng;
    // Their heals' and regens' critical and spread rolls, apart from the hits'.
    private readonly Rng healRng;
    private readonly Dictionary<SimCharacter, Vitals> vitals = [];
    private readonly Dictionary<SimCharacter, PendingCast> casts = [];
    private readonly Dictionary<SimCharacter, (uint Step, float At)> dragoonCombos = [];
    private readonly Dictionary<SimCharacter, float> pendingRaises = [];
    private readonly Dictionary<SimCharacter, PendingRaiseOffer> raiseOffers = [];
    private readonly HashSet<SimCharacter> diedWithWeakness = [];
    private readonly Dictionary<SimCharacter, Vector3> lastPositions = [];
    private readonly HashSet<SimCharacter> moving = [];
    // Enemies with HP of their own beside the boss's, in the order bots take them.
    private readonly List<Add> adds = [];
    private readonly Dictionary<SimCharacter, SimEnemy> focus = [];
    private readonly List<PlacedDot> dots = [];
    private readonly List<HealingOverTime> healingOverTime = [];
    private readonly Dictionary<SimCharacter, Wildfire> wildfires = [];
    private readonly Dictionary<SimCharacter, LivingShadow> shadows = [];
    private readonly List<PendingClone> clones = [];
    private readonly Dictionary<SimCharacter, Demi> demis = [];
    private readonly Dictionary<SimCharacter, List<uint>> arcana = [];
    private readonly Dictionary<SimCharacter, (SimStatus Status, uint Healed)> walkingDead = [];
    private readonly List<PendingDispel> dispels = [];
    private readonly List<PendingGain> gainResults = [];
    private readonly DutyBotRotation bots;
    private float mpTick;
    private float limitBreakClock;
    private float dotClock;
    private float healingClock;
    private uint bossHp;
    private uint bossHpFloor;
    private bool subscribed;

    public DutyTuning Tuning { get; private set; }
    public SimEnemy? Boss { get; private set; }
    public uint BossHp => bossHp;
    internal event Action<SimCharacter, PlayerAction>? SeatActed;

    // The run is over, by a reported clear or its end: nothing further lands.
    public bool Closed { get; private set; }

    // No more actions from here. Hits already due this frame still land, as the session judges the
    // frame's deaths before it believes the kill.
    public bool BossDefeated { get; private set; }

    public bool ActionsOver => Closed || BossDefeated;
    internal bool AllowBotRaises { get; set; } = true;

    public static JobId? JobOf(SimCharacter member) => member switch
    {
        SimPartyNpc bot => (JobId)bot.ClassJob,
        SimNetworkPuppet puppet => (JobId)puppet.ClassJob,
        SimPlayer => (JobId)Natives.BattleCharas.LocalPlayer.ClassJob,
        _ => null,
    };

    public DutyCombat(SimWorld world, DutyTuning tuning)
    {
        this.world = world;
        actionRng = new Random(world.Stream("duty-actions").Seed);
        hitRng = world.Stream("duty-hits");
        healRng = world.Stream("duty-heals");
        Tuning = tuning;
        bossHp = tuning.BossMaxHp;
        bots = new DutyBotRotation(this, world.Party);
        foreach (var member in world.Party.AllMembers())
            if (member is ISimPartyMember slot)
                vitals[member] = new Vitals(tuning.MaxHp(slot.Role), tuning.MaxMp);
        Natives.UserActions.Acted += OnPlayerActed;
        world.Party.LimitBreak.Spent += RestartLimitBreakInterval;
        subscribed = true;
        if (vitals.Count >= 4) world.Party.LimitBreak.Set(0f);
        foreach (var member in vitals.Keys) Show(member);
    }

    public void BindBoss(SimEnemy boss, uint hpFloor = 0)
    {
        Boss = boss;
        bossHpFloor = hpFloor;
        ShowBoss();
    }

    // The same fight's next boss, on the ledger the party already holds: only the boss's HP and the
    // hit amounts are new.
    public void ContinueWith(DutyTuning tuning)
    {
        if (Closed) return;
        Tuning = tuning;
        Boss = null;
        bossHp = tuning.BossMaxHp;
        bossHpFloor = 0;
        BossDefeated = false;
        adds.Clear();
        focus.Clear();
        ClearDots();
        ClearWildfire();
        shadows.Clear();
        clones.Clear();
        demis.Clear();
    }

    // Each DoT's own status goes by its handle, whoever else holds the same id on the same holder.
    private void ClearDots()
    {
        foreach (var dot in dots)
            if (dot.Holder.IsActive) dot.Status.Despawn();
        dots.Clear();
    }

    // An enemy with HP of its own, whose fall ends nothing. Immune hits can report zero damage. One
    // with an HP floor never falls by damage.
    public void AddTarget(SimEnemy enemy, uint maxHp, bool invulnerable = false, bool showImmuneHits = false, uint hpFloor = 0)
    {
        var add = new Add(enemy, maxHp) { Invulnerable = invulnerable, ShowImmuneHits = showImmuneHits, HpFloor = hpFloor };
        adds.Add(add);
        ShowAdd(add);
    }

    public void MakeVulnerable(SimEnemy enemy)
    {
        if (FindAdd(enemy) is { } add) add.Invulnerable = false;
    }

    public uint? TargetHp(SimEnemy enemy) => FindAdd(enemy)?.Hp;

    // The enemy a bot tries first, ahead of the boss and the rest in the order they were added.
    public void SetFocus(SimCharacter member, SimEnemy enemy) => focus[member] = enemy;

    public IEnumerable<SimEnemy> TargetsFor(SimCharacter member)
        => focus.TryGetValue(member, out var first) ? Targets.Prepend(first) : Targets;

    private IEnumerable<SimEnemy> Targets => Boss is { } boss ? adds.Select(a => a.Enemy).Prepend(boss) : adds.Select(a => a.Enemy);

    private Add? FindAdd(SimEnemy enemy) => adds.Find(a => ReferenceEquals(a.Enemy, enemy));

    private SimEnemy? TargetById(ulong targetId) => targetId is 0 or 0xE0000000 ? null
        : Targets.FirstOrDefault(e => e.IsActive && ((ulong)e.GameObjectId == targetId || e.EntityId == targetId));

    public void Dispose()
    {
        Closed = true;
        CancelAllCasts();
        pendingRaises.Clear();
        foreach (var offer in raiseOffers.Values) offer.Status.Despawn();
        raiseOffers.Clear();
        diedWithWeakness.Clear();
        ClearDots();
        foreach (var healing in healingOverTime) healing.Status.Despawn();
        healingOverTime.Clear();
        ClearWildfire();
        shadows.Clear();
        clones.Clear();
        demis.Clear();
        arcana.Clear();
        walkingDead.Clear();
        dispels.Clear();
        gainResults.Clear();
        chains.Clear();
        partners.Clear();
        if (!subscribed) return;
        subscribed = false;
        Natives.UserActions.Acted -= OnPlayerActed;
        world.Party.LimitBreak.Spent -= RestartLimitBreakInterval;
    }

    // Null for what the ledger doesn't track. A dead member has no HP whichever path killed it.
    public uint? Hp(SimCharacter member) => vitals.TryGetValue(member, out var v) ? (member.Dead ? 0u : v.Hp) : null;
    public uint? MaxHp(SimCharacter member) => vitals.TryGetValue(member, out var v) ? v.MaxHp : null;
    public uint? Mp(SimCharacter member) => vitals.TryGetValue(member, out var v) ? v.Mp : null;
    public uint Shield(SimCharacter member) => vitals.TryGetValue(member, out var v) ? v.ShieldTotal : 0u;
    public bool Tracks(SimCharacter member) => vitals.ContainsKey(member);
    public bool IsCasting(SimCharacter member) => casts.ContainsKey(member);
    public bool IsMoving(SimCharacter member) => moving.Contains(member);
    public float Cooldown(SimCharacter member, DutyAction action)
        => vitals.TryGetValue(member, out var v) ? CooldownOf(v, action) : 0f;

    // The recast of an action DutyActions doesn't cover, kept here so it carries into the fight's next stage.
    internal bool Recasting(SimCharacter member, uint actionId)
        => vitals.TryGetValue(member, out var v) && v.Cooldowns.GetValueOrDefault(actionId) > 0f;

    internal void StartRecast(SimCharacter member, uint actionId, float seconds)
    {
        if (vitals.TryGetValue(member, out var v)) v.Cooldowns[actionId] = seconds;
    }

    // For a hit that sets HP outright, whatever shields the member holds.
    public void SetHp(SimCharacter member, uint hp)
    {
        if (Closed || member.Dead || !vitals.TryGetValue(member, out var v)) return;
        v.Hp = Math.Min(hp, v.MaxHp);
        Show(member);
    }

    public void SetMp(SimCharacter member, uint mp)
    {
        if (!vitals.TryGetValue(member, out var v)) return;
        v.Mp = Math.Min(mp, v.MaxMp);
        Show(member);
    }

    // The amount a survivable hit lands for, percentage mitigation taken at the snapshot. A shield
    // absorbs later, at Commit, from what it holds by then.
    public uint SnapshotHit(SimCharacter target, EnemyAction action, Severity severity, DamageKind kind)
    {
        if (kind is DamageKind.Physical or DamageKind.Magic && target.HasStatus(Transcendent)) return 0;
        var taken = Mitigation.TakenFraction(target.ActiveStatusSnapshot.Select(s => s.StatusId), kind);
        return (uint)MathF.Round(Tuning.HitAmount(action.ActionId, severity) * taken);
    }

    // Holmgang held as the HP drops, direct hit or pulse, stops it at 1 HP. UNVERIFIED: whether retail
    // reads it here or at the snapshot; the 7.58 replays only show it held through both. Living Dead turns
    // the hit that would take the last HP into Walking Dead at 1 HP, at that hit's EffectResult in the replays.
    public void Commit(SimCharacter target, uint amount)
    {
        if (Closed || target.Dead || !vitals.TryGetValue(target, out var v)) return;
        var damage = Absorb(target, v, amount);
        if (v.Hp > 0 && damage >= v.Hp && target.HasStatus(Mitigation.LivingDeadStatusId))
        {
            target.RemoveStatus(Mitigation.LivingDeadStatusId);
            walkingDead[target] = (target.AddStatusParam(Mitigation.WalkingDeadStatusId, WalkingDeadParam, WalkingDeadSeconds), 0u);
        }
        var floor = target.HasStatus(Mitigation.HolmgangStatusId) || target.HasStatus(Mitigation.WalkingDeadStatusId)
            || target.HasStatus(Mitigation.UndeadRebirthStatusId) ? Math.Min(v.Hp, 1u) : 0u;
        v.Hp -= Math.Min(v.Hp - floor, damage);
        Show(target);
    }

    // Walking Dead becomes Undead Rebirth for the time it has left once heals total max HP. UNVERIFIED:
    // whether retail counts overheal; this counts each heal as the ledger restores or shows it.
    private void CountWalkingDeadHeal(SimCharacter member, uint amount)
    {
        if (!walkingDead.TryGetValue(member, out var state) || !state.Status.IsActive) return;
        var healed = state.Healed + amount;
        if (healed < vitals[member].MaxHp)
        {
            walkingDead[member] = (state.Status, healed);
            return;
        }
        walkingDead.Remove(member);
        var remaining = state.Status.RemainingTime;
        state.Status.Despawn();
        member.AddStatusParam(Mitigation.UndeadRebirthStatusId, 0, remaining);
    }

    // Walking Dead that runs out short of its heals is a death; one lost with time left (a death, the
    // run's end) is not.
    private void TickWalkingDead()
    {
        foreach (var (member, state) in walkingDead.ToArray())
        {
            if (state.Status.IsActive) continue;
            walkingDead.Remove(member);
            if (state.Status.RemainingTime > 0f || member.Dead) continue;
            vitals[member].Hp = 0;
            DieOfStatusIfAtZero(member, Mitigation.WalkingDeadStatusId);
        }
    }

    // Each weaponskill or spell a Dark Knight under Walking Dead lands. Retail lists the heal at source on
    // the action's first target (index 0).
    private void HealWalkingDead(SimCharacter player, PlayerAction acted)
    {
        var amount = vitals[player].MaxHp / 100 * WalkingDeadHealPercent;
        HealAtSource(player, acted, 0, amount);
        CountWalkingDeadHeal(player, amount);
    }

    // Life Surge's weaponskill heals its caster by a share of the HP its first damaging hit took, at least 1: the
    // 7.58 replays' hit on a 1 HP Oracle healed 1.
    private void AbsorbLifeSurge(SimCharacter player, PlayerAction acted)
    {
        if (!LifeSurges(player, acted.ActionId) || acted.DamageHits?.FindIndex(hit => hit.Amount > 0) is not (>= 0 and var hit)) return;
        var taken = acted.DamageHits![hit].Lost ?? acted.DamageHits[hit].Amount;
        HealAtSource(player, acted, hit, Math.Max(1u, (uint)Math.Round(taken * LifeSurgeHealRatio)));
    }

    private static bool LifeSurges(SimCharacter player, uint actionId) => Holds(player, LifeSurged) && Natives.Data.Action(actionId)?.ActionCategory == 3;

    // A heal of the caster listed on the hit it came from (Param4 0x80), whose result confirms the caster's HP.
    private void HealAtSource(SimCharacter player, PlayerAction acted, int hit, uint amount)
    {
        var v = vitals[player];
        v.Hp = Math.Min(v.MaxHp, v.Hp + amount);
        Show(player);
        if (player.Proxy is not { Exists: true } chara) return;
        acted.DamageHits![hit] = acted.DamageHits[hit] with { SourceHeal = amount };
        acted.CasterHealthAfter = chara.Health;
    }

    // At the same time as the Commit that took the member to 0, after the client saw the hit.
    public void DieIfAtZero(SimCharacter target, EnemyAction action)
    {
        if (Closed || target.Dead || !vitals.TryGetValue(target, out var v) || v.Hp != 0) return;
        if (target.Die(action.ActionId, action.DeathExplanation)) return;
        // Keep the full heal from practice mode, or leave a godmode survivor at 1 HP.
        if (v.Hp != 0) return;
        v.Hp = 1;
        Show(target);
    }

    // DieIfAtZero for damage no action dealt.
    public void DieOfStatusIfAtZero(SimCharacter target, ushort statusId)
    {
        if (Closed || target.Dead || !vitals.TryGetValue(target, out var v) || v.Hp != 0) return;
        if (target.DieOfStatus(statusId) || v.Hp != 0) return;
        v.Hp = 1;
        Show(target);
    }

    public void DealBossDamage(uint amount) => DealBossDamage(amount, deferPresentation: false);

    private void DealBossDamage(uint amount, bool deferPresentation)
    {
        if (ActionsOver || Boss is not { } boss || boss.Dead) return;
        bossHp = Math.Max(bossHpFloor, bossHp - Math.Min(bossHp, amount));
        if (deferPresentation) world.Events.Add(0f, ShowBoss);
        else ShowBoss();
        if (bossHp > 0) return;
        BossDefeated = true;
        CancelAllCasts();
    }

    // The boss, or an enemy AddTarget brought in, which goes down as its own HP runs out.
    public uint DealDamage(SimEnemy target, uint amount) => DealDamage(target, amount, deferPresentation: false);

    private uint DealDamage(SimEnemy target, uint amount, bool deferPresentation)
    {
        if (ReferenceEquals(target, Boss))
        {
            var before = bossHp;
            DealBossDamage(amount, deferPresentation);
            return before - bossHp;
        }
        if (ActionsOver || !target.IsActive || target.Dead || FindAdd(target) is not { Invulnerable: false } add) return 0;
        var dealt = Math.Min(add.Hp - add.HpFloor, amount);
        if (dealt == 0) return 0;
        add.Hp -= dealt;
        if (deferPresentation) world.Events.Add(0f, () => ShowAddAndDefeat(add));
        else ShowAddAndDefeat(add);
        return dealt;
    }

    internal void CancelAllCasts()
    {
        foreach (var (member, cast) in casts.ToList()) CancelCast(member, cast);
    }

    // runBots off: the clocks, mana and shields run, but no bot acts.
    public void Tick(float deltaSeconds, bool runBots = true)
    {
        // A defeated boss's ledger waits for the next one, and a released Esuna still takes its status on time.
        if (ActionsOver)
        {
            TickDispels(deltaSeconds);
            TickGainResults(deltaSeconds);
            return;
        }
        foreach (var (member, v) in vitals)
        {
            foreach (var key in v.Cooldowns.Keys.ToList())
                v.Cooldowns[key] = MathF.Max(0f, v.Cooldowns[key] - deltaSeconds);
            ExpireShields(member, v);
            TrackMovement(member);
        }
        TickMana(deltaSeconds);
        TickHealingOverTime(deltaSeconds);
        TickDispels(deltaSeconds);
        TickGainResults(deltaSeconds);
        TickWalkingDead();
        TickLimitBreak(deltaSeconds);
        TickRaises(deltaSeconds);
        TickCasts(deltaSeconds);
        TickDots(deltaSeconds);
        TickWildfire(deltaSeconds);
        TickShadows(deltaSeconds);
        TickClones(deltaSeconds);
        TickDemis(deltaSeconds);
        TickRaiseOffers(runBots);
        if (runBots) bots.Tick();
    }

    // Slack for a pulse on a DoT's last instant, where the frame sums differ in their last bits.
    private const float DotEpsilon = 0.001f;

    // 7.58 ground ticks carry the status and p4 = 5. Ordinary direct ticks carry p1 = 0 and
    // p4 = 0xFFFFFFFF. Replays show a combined direct tick per target, with uncertain p3 attribution.
    private const uint GroundDotP4 = 5;
    private const uint DirectDotP4 = 0xFFFFFFFF;

    // The combo state is the game client's own, so a test stands in for it.
    internal static Func<uint, bool> IsComboContinuation { get; set; } = PlayerCombo.IsActiveContinuation;

    // One clock for every DoT, as the server ticks them together. Each pulse is judged at its own time
    // in the frame against what each DoT has left from the frame's start: a long frame ticks none past
    // its end, and one ending exactly on a pulse still gets it.
    private void TickDots(float deltaSeconds)
    {
        dots.RemoveAll(Cancelled);
        if (dots.Count == 0) return;
        var offset = DutyActions.DotIntervalSeconds - dotClock;
        dotClock += deltaSeconds;
        var pulses = (int)(dotClock / DutyActions.DotIntervalSeconds);
        dotClock -= pulses * DutyActions.DotIntervalSeconds;
        for (var i = 0; i < pulses && !ActionsOver; i++, offset += DutyActions.DotIntervalSeconds) PulseDots(offset);
        foreach (var dot in dots) dot.Remaining -= deltaSeconds;
        dots.RemoveAll(dot => dot.Remaining <= DotEpsilon);
    }

    // The world ticks statuses before this ledger, so a status that simply ran out is the clock
    // catching up and not a cancel; only one lost with time left is, or a holder that is gone.
    private static bool Cancelled(PlacedDot dot)
        => dot.Status is { IsActive: false, RemainingTime: > 0f }
           || (dot.Enemy is { } enemy ? !enemy.IsActive || enemy.Dead : !dot.Source.IsAlive());

    private void PulseDots(float offset)
    {
        var hits = new List<(PlacedDot Dot, SimEnemy Enemy)>();
        foreach (var dot in dots)
        {
            if (dot.Remaining + DotEpsilon < offset) continue;
            foreach (var enemy in DotHits(dot)) hits.Add((dot, enemy));
        }
        // The boss's defeat closes combat, so it goes last, as for a press.
        foreach (var (dot, enemy) in hits.OrderBy(hit => ReferenceEquals(hit.Enemy, Boss)))
        {
            var dealt = DealDamage(enemy, dot.Stats.RollTick(dot.Def.AmountPerTick, hitRng), deferPresentation: true);
            var ground = dot.Enemy is null;
            if (dealt > 0) enemy.ActorControl.DamageOverTime(ground ? dot.Def.StatusId : (ushort)0, dealt, dot.Source.GameObjectId, ground ? GroundDotP4 : DirectDotP4);
        }
    }

    private const uint WildfireAction = 2878;
    private const uint DetonatorAction = 16766;
    private const ushort WildfireStatus = 861;
    private const float WildfireDuration = 10f;
    // The 7.58 replay presents the burst 10.526–10.637s after the press.
    private const float WildfirePresentationDelay = 0.58f;
    // Prototype scaling at 240 potency per landed weaponskill.
    private const uint WildfireDamagePerHit = 800;

    private void ApplyWildfire(SimCharacter player, PlayerAction action)
    {
        if (wildfires.ContainsKey(player) || Natives.Data.Action(WildfireAction) is not { } row
            || TargetById(action.TargetId) is not { } target || DamageTargetRefusal(target) != DutyActionRefusal.None
            || Depleted(target) || !InRange(player, target, row.Range + player.HitboxRadius)) return;
        var status = target.AddStatusParam(WildfireStatus, 0, WildfireDuration, player.GameObjectId);
        wildfires.Add(player, new Wildfire(target, status));
    }

    private void TickWildfire(float delta)
    {
        foreach (var (source, charge) in wildfires.ToArray())
        {
            if (ActionsOver || !charge.Target.IsActive || charge.Target.Dead || Depleted(charge.Target)
                || (!charge.Status.IsActive && charge.Status.RemainingTime > 0f))
            {
                ClearWildfire(source);
                continue;
            }
            charge.Remaining -= delta;
            if (charge.Remaining <= -WildfirePresentationDelay) DetonateWildfire(source);
        }
    }

    private void ClearWildfire()
    {
        foreach (var source in wildfires.Keys.ToArray()) ClearWildfire(source);
    }

    private void ClearWildfire(SimCharacter source)
    {
        if (wildfires.Remove(source, out var charge) && charge.Target.IsActive) charge.Status.Despawn();
    }

    private void DetonateWildfire(SimCharacter source)
    {
        if (!wildfires.TryGetValue(source, out var charge)) return;
        ClearWildfire(source);
        if (charge.Hits == 0 || DamageTargetRefusal(charge.Target) != DutyActionRefusal.None) return;
        var damage = DealDamage(charge.Target, charge.Hits * WildfireDamagePerHit, deferPresentation: true);
        if (damage > 0) charge.Target.ActorControl.DamageOverTime(WildfireStatus, damage, source.GameObjectId, DirectDotP4);
    }

    private const uint LivingShadowAction = 16472;
    private const float LivingShadowRecast = 120f;
    // The 7.58 replays' 51 shadows hit with these five in this order, each the median seconds after its owner's press.
    private static readonly uint[] ShadowActionIds = [17904, 25881, 17908, 17909, 36933];
    private static readonly float[] ShadowHitSeconds = [6.90f, 11.25f, 13.42f, 15.62f, 17.79f];

    // No seat presses these; a peer plays them only as the host's effect (PacketReplay).
    internal static bool IsPetHit(JobId job, uint actionId) => job switch
    {
        JobId.DarkKnight => ShadowActionIds.Contains(actionId),
        JobId.Ninja => CloneHits.ContainsValue(actionId),
        JobId.Summoner => DemiKinds.Any(kind => kind.Hit == actionId || kind.EnkindleHit == actionId)
            || ElementalHits.Values.Any(element => element.Hit == actionId),
        _ => false,
    };

    // UNVERIFIED prototype: the shadow is no actor of its own. It takes the press's enemy, or else the boss, and hits it alone at
    // the ledger's weaponskill or ability amount from the owner's stats, as the owner's effect without an animation, confirmed
    // under its sequence. No replay showed an owner's fall during a shadow; here the fall ends it.
    private void SummonShadow(SimCharacter player, PlayerAction acted)
    {
        if (Recasting(player, LivingShadowAction)) return;
        StartRecast(player, LivingShadowAction, LivingShadowRecast);
        if ((TargetById(acted.TargetId) ?? Boss) is { } target) shadows[player] = new LivingShadow(target, player.Deaths);
    }

    private void TickShadows(float delta)
    {
        foreach (var (owner, shadow) in shadows.ToArray())
        {
            shadow.Elapsed += delta;
            // A fall since the summon ends it, whether or not the owner stands again.
            var standing = owner.IsAlive() && owner.Deaths == shadow.Deaths;
            while (!ActionsOver && standing && shadow.Next < ShadowActionIds.Length && shadow.Elapsed >= ShadowHitSeconds[shadow.Next])
                StrikeShadow(owner, shadow.Target, ShadowActionIds[shadow.Next++]);
            if (shadow.Next == ShadowActionIds.Length || !standing || !shadow.Target.IsActive || shadow.Target.Dead) shadows.Remove(owner);
        }
    }

    // area: every enemy in the action's circle about the aim, as ResolvePlayerDamage's, the boss last so its fall stops none.
    private void StrikeShadow(SimCharacter owner, SimEnemy target, uint actionId, bool area = false)
    {
        if (DamageTargetRefusal(target) != DutyActionRefusal.None || Natives.Data.Action(actionId) is not { } row) return;
        IEnumerable<SimEnemy> struck = area
            ? new AoeQuery(actionId, target.Placement()).Run(new CharacterFind<SimEnemy>(
                Targets.Where(enemy => DamageTargetRefusal(enemy) == DutyActionRefusal.None).ToList())).OrderBy(enemy => ReferenceEquals(enemy, Boss))
            : [target];
        var hits = new List<PlayerDamageHit>();
        foreach (var enemy in struck)
        {
            var (amount, flags) = Roll(owner, enemy, DutyActions.PlayerHit(row), 0);
            HitEnemy(enemy, amount, null, hits, flags);
        }
        hits.RemoveAll(hit => !Natives.BattleCharas.IsInCharacterManager(hit.Target.EntityId));
        if (hits.Count == 0) return;
        var sequence = owner.Casting.NativeActionEffect(actionId, 0f, 0, 0, ActionType.Action, 0, position: target.Position,
            animationTargetId: target.GameObjectId, targets: [.. hits.Select(hit => new ActionEffectTarget(hit.Target.GameObjectId,
                [ActionEffectEntry.Damage(hit.Amount, UserActions.ActionEffectHandler.AttackTypeOf(row), hit.HitFlags)]))]);
        if (sequence == 0) return;
        for (var i = 0; i < hits.Count; i++) hits[i].Target.ReceiveEffectResult(sequence, (byte)i, hits[i].HealthAfter);
    }

    private const uint BunshinAction = 16493;
    private const uint PhantomKamaitachiAction = 25774;
    private const float BunshinRecast = 90f;
    private const ushort BunshinStatus = 1954;
    private const ushort PhantomKamaitachiReady = 2723;
    // The 7.58 replays' clone hits on the boss, each its owner's weaponskill copied a median 75-82 ms after it, and Phantom
    // Kamaitachi's own 77 ms after the press, which in 2 of 14 also hit the boss beside it, in the same effect: its 5y circle
    // about the aim. The area weaponskills' and Forked Raiju's never showed; they spend a stack alone.
    private static readonly Dictionary<uint, uint> CloneHits = new()
    {
        [2240] = 17413, [2242] = 17414, [2255] = 17415, [3563] = 17417, [2247] = 17418, [25778] = 25879,
        [PhantomKamaitachiAction] = 25775,
    };
    private const float CloneDelay = 0.08f;

    // UNVERIFIED prototype, as for the Living Shadow: the clone is no actor of its own and hits the press's enemy alone, but for
    // Phantom Kamaitachi's circle; its falloff off the aim is unknown, so each takes the whole amount. A
    // weaponskill that landed while Bunshin holds a stack queues one, which UpdateHeld then spends once for the release; Phantom
    // Kamaitachi's needs its Ready and its target in reach, and deals nothing of its own.
    private bool QueueClone(SimCharacter player, PlayerAction acted, bool released)
    {
        if (!CloneHits.TryGetValue(acted.ActionId, out var hit) || TargetById(acted.TargetId) is not { } target) return false;
        if (acted.ActionId == PhantomKamaitachiAction
                ? !Holds(player, PhantomKamaitachiReady) || DamageTargetRefusal(target) != DutyActionRefusal.None
                  || Natives.Data.Action(acted.ActionId) is not { } row || !InRange(player, target, row.Range + player.HitboxRadius)
                : !Holds(player, BunshinStatus) || !released || acted.DamageHits is not { Count: > 0 }) return false;
        clones.Add(new PendingClone(player, target, hit, player.Deaths, area: acted.ActionId == PhantomKamaitachiAction));
        return true;
    }

    private void TickClones(float delta)
    {
        foreach (var clone in clones.ToArray())
        {
            clone.Remaining -= delta;
            if (clone.Remaining > 0f) continue;
            clones.Remove(clone);
            if (!ActionsOver && clone.Owner.IsAlive() && clone.Owner.Deaths == clone.Deaths)
                StrikeShadow(clone.Owner, clone.Target, clone.ActionId, clone.Area);
        }
    }

    // UNVERIFIED prototypes, as the clone's: a Summoner's pets are no actors of their own, and each hit goes out under the owner's
    // seat. None of the nine commands below dealt damage of its own in the 7.58 replays. A demi swings at the enemy the owner's
    // latest damaging hit landed on, a median 3.19/3.61/3.53 s after its summon and then about 3.1 s apart, mostly four in its
    // 15 s. Enkindle's one hit came a median 1.61/0.14/1.27 s after its press (0.07-1.65 s seen), and an elemental summon's
    // 2.08-2.11 s after.
    private const float DemiSeconds = 15f;
    private const float DemiRecast = 60f;
    private sealed record DemiKind(uint Summon, uint Hit, float First, float Gap, uint Enkindle, uint EnkindleHit, float EnkindleDelay);
    private static readonly DemiKind[] DemiKinds =
    [
        new(7427, 7428, 3.188f, 3.141f, 7429, 7449, 1.608f),     // Bahamut: Wyrmwave, Akh Morn
        new(25831, 16519, 3.613f, 3.157f, 16516, 16518, 0.143f), // Phoenix: Scarlet Flame, Revelation
        new(36992, 36993, 3.526f, 3.121f, 36998, 36999, 1.274f), // Solar Bahamut: Luxwave, Exodus
    ];
    private static readonly Dictionary<uint, (uint Hit, float Delay)> ElementalHits = new()
    {
        [25838] = (25852, 2.098f), [25839] = (25853, 2.081f), [25840] = (25854, 2.114f), // Inferno, Earthen Fury, Aerial Blast
    };

    // A demi or elemental summon, whose gauge change waits for the ledger to take it (JobActionHandler.AwaitsTheLedger).
    internal static bool AwaitsAcceptance(uint actionId) => DemiKinds.Any(kind => kind.Summon == actionId) || ElementalHits.ContainsKey(actionId);

    // True for each of the nine commands, which the generic damage never takes. Enkindle needs its own demi out, not yet
    // enkindled and summoned since the owner's last fall; an elemental summon, one of the three Arcanum the seat's last accepted
    // demi readied, spent only on a hit queued. Both need an enemy in reach, and hit the action's circle about it.
    private bool SummonerCommand(SimCharacter player, PlayerAction acted)
    {
        if (DemiKinds.FirstOrDefault(kind => kind.Summon == acted.ActionId) is { } summoned)
        {
            // The three share one recast.
            if (Recasting(player, DemiKinds[0].Summon)) return true;
            StartRecast(player, DemiKinds[0].Summon, DemiRecast);
            demis[player] = new Demi(summoned, player.Deaths);
            arcana[player] = [.. ElementalHits.Keys];
            acted.Accepted = true;
            return true;
        }
        var enkindled = DemiKinds.FirstOrDefault(kind => kind.Enkindle == acted.ActionId);
        if (enkindled is null && !ElementalHits.ContainsKey(acted.ActionId)) return false;
        if (TargetById(acted.TargetId) is not { } target || DamageTargetRefusal(target) != DutyActionRefusal.None
            || Natives.Data.Action(acted.ActionId) is not { } row || !InRange(player, target, row.Range + player.HitboxRadius)) return true;
        if (enkindled is null)
        {
            if (arcana.GetValueOrDefault(player)?.Remove(acted.ActionId) != true) return true;
            var (hit, delay) = ElementalHits[acted.ActionId];
            clones.Add(new PendingClone(player, target, hit, player.Deaths, delay, area: true));
            acted.Accepted = true;
        }
        else if (demis.TryGetValue(player, out var demi) && demi.Kind == enkindled && !demi.Enkindled && demi.Deaths == player.Deaths)
        {
            demi.Enkindled = true;
            clones.Add(new PendingClone(player, target, enkindled.EnkindleHit, player.Deaths, enkindled.EnkindleDelay, area: true));
        }
        return true;
    }

    // The owner's latest hit that dealt damage, on its aim first, names its demi's enemy.
    private void AimDemi(SimCharacter player, PlayerAction acted)
    {
        if (!demis.TryGetValue(player, out var demi)) return;
        var aim = TargetById(acted.TargetId)?.Proxy;
        if (acted.DamageHits?.Where(hit => hit.Amount > 0).OrderBy(hit => !ReferenceEquals(hit.Target, aim)).FirstOrDefault() is not { } landed) return;
        demi.Target = Targets.FirstOrDefault(enemy => ReferenceEquals(enemy.Proxy, landed.Target)) ?? demi.Target;
    }

    private void TickDemis(float delta)
    {
        foreach (var (owner, demi) in demis.ToArray())
        {
            demi.Elapsed += delta;
            // A fall since the summon ends it, as the Living Shadow's.
            var standing = owner.IsAlive() && owner.Deaths == demi.Deaths;
            while (!ActionsOver && standing && demi.Next < DemiSeconds && demi.Elapsed >= demi.Next)
            {
                // Before the owner's first damaging hit, nothing to swing at.
                if (demi.Target is { } target) StrikeShadow(owner, target, demi.Kind.Hit);
                demi.Next += demi.Kind.Gap;
            }
            if (!standing || demi.Elapsed >= DemiSeconds) demis.Remove(owner);
        }
    }

    private IEnumerable<SimEnemy> DotHits(PlacedDot dot)
    {
        if (dot.Enemy is { } enemy) return DamageTargetRefusal(enemy) == DutyActionRefusal.None ? [enemy] : [];
        var damageable = Targets.Where(e => DamageTargetRefusal(e) == DutyActionRefusal.None).ToList();
        return new AoeQuery(dot.Def.ActionId, dot.Origin, castTypeOverride: CastType.Circle).Run(new CharacterFind<SimEnemy>(damageable));
    }

    // What an action's DoT lands on is fixed as it was placed. A recast by the same source on the same
    // holder replaces it on the clock already running. False when the action had nothing to aim at.
    private bool PlaceDot(SimCharacter player, JobId job, PlayerDot def, PlayerAction acted)
    {
        if (Natives.Data.Action(def.ActionId) is not { } row) return false;
        var aimed = TargetById(acted.TargetId) is { Targetable: true, Dead: false } target
            && InRange(player, target, DutyActions.PlayerRange(job, row) + player.HitboxRadius) ? target : null;
        switch (def.Shape)
        {
            case DotShape.SelfGround:
                Place(player, def, null, player.Placement());
                return true;
            case DotShape.TargetGround when aimed != null:
                Place(player, def, null, aimed.Placement());
                return true;
            case DotShape.Target when aimed != null && DamageTargetRefusal(aimed) == DutyActionRefusal.None:
                Place(player, def, aimed, default);
                return true;
            case DotShape.TargetCircle when aimed != null:
                PlaceAreaDot(player, def, aimed.Placement(), CastType.Circle, 0f);
                return true;
            case DotShape.SelfCircle:
                PlaceAreaDot(player, def, player.Placement(), CastType.Circle, player.HitboxRadius);
                return true;
            case DotShape.AimedCone when aimed != null:
                PlaceAreaDot(player, def, player.Placement().Face(aimed.Position), row.CastType, player.HitboxRadius);
                return true;
        }
        return false;
    }

    private void PlaceAreaDot(SimCharacter player, PlayerDot def, Placement origin, CastType shape, float casterHitbox)
    {
        var query = new AoeQuery(def.ActionId, origin, castTypeOverride: shape, casterHitboxRadius: casterHitbox);
        var damageable = Targets.Where(e => DamageTargetRefusal(e) == DutyActionRefusal.None).ToList();
        foreach (var enemy in query.Run(new CharacterFind<SimEnemy>(damageable))) Place(player, def, enemy, default);
    }

    // Only the caster's own DoTs still running on the enemy it was aimed at, each refreshed as a recast
    // would; nothing new is placed.
    private void RefreshDots(SimCharacter player, JobId job, PlayerAction acted)
    {
        var defs = DutyActions.RefreshedBy(job, acted.ActionId).ToList();
        if (defs.Count == 0 || Natives.Data.Action(acted.ActionId) is not { } row) return;
        if (TargetById(acted.TargetId) is not { Targetable: true, Dead: false } target || DamageTargetRefusal(target) != DutyActionRefusal.None
            || !InRange(player, target, DutyActions.PlayerRange(job, row) + player.HitboxRadius)) return;
        foreach (var def in defs)
            if (dots.Exists(dot => ReferenceEquals(dot.Source, player) && ReferenceEquals(dot.Holder, target) && dot.Def.StatusId == def.StatusId && dot.Status.IsActive))
                Place(player, def, target, default);
    }

    // The ledger's own HP: a local press's killing hit shows the defeat only after its effect.
    private bool Depleted(SimEnemy enemy) => ReferenceEquals(enemy, Boss) ? bossHp == 0 : FindAdd(enemy) is { Hp: 0 };

    // Standing at an HP floor above 0, which damage no longer takes it below.
    private bool AtHpFloor(SimEnemy enemy) => !ActionsOver && enemy.IsActive && !enemy.Dead && (ReferenceEquals(enemy, Boss)
        ? bossHpFloor > 0 && bossHp == bossHpFloor
        : FindAdd(enemy) is { Invulnerable: false, HpFloor: > 0 } add && add.Hp == add.HpFloor);

    // The status carries its source, so two sources' DoTs of one id on one holder stay apart. A recast by
    // the same source refreshes its status where it is. Nothing is added to a holder already down: the
    // hit that killed it came first.
    internal void Place(SimCharacter source, PlayerDot def, SimEnemy? enemy, Placement origin)
    {
        var holder = enemy ?? source;
        if (Closed || holder.Dead || !holder.IsActive || (enemy != null && Depleted(enemy))) return;
        if (dots.Count == 0) dotClock = 0f;
        var previous = dots.Find(dot => ReferenceEquals(dot.Source, source) && ReferenceEquals(dot.Holder, holder) && dot.Def.StatusId == def.StatusId);
        // Dosis III and Dyskrasia are mutually exclusive for the same source and target.
        var replacedId = def.StatusId switch { 2616 => 3897, 3897 => 2616, _ => 0 };
        if (replacedId != 0 && dots.Find(dot => ReferenceEquals(dot.Source, source) && ReferenceEquals(dot.Holder, holder)
            && dot.Def.StatusId == replacedId) is { } replaced)
        {
            dots.Remove(replaced);
            replaced.Status.Despawn();
        }
        if (previous != null) dots.Remove(previous);
        SimStatus status;
        if (previous?.Status is { IsActive: true } running)
        {
            running.Reapply(def.Seconds, 0);
            holder.StatusListChanged();
            status = running;
        }
        else status = holder.AddStatusParam(def.StatusId, 0, def.Seconds, source.GameObjectId);
        dots.Add(new PlacedDot(source, def, status, enemy, origin, StatsOf(source, enemy)));
    }

    private void TrackMovement(SimCharacter member)
    {
        var position = member.Position;
        if (lastPositions.TryGetValue(member, out var last) && Vector3.DistanceSquared(position, last) > 0f) moving.Add(member);
        else moving.Remove(member);
        lastPositions[member] = position;
    }

    private void TickMana(float deltaSeconds)
    {
        mpTick += deltaSeconds;
        if (mpTick < Tuning.MpTickSeconds) return;
        // Every tick a long frame covered, so regen doesn't depend on the frame rate.
        var ticks = (uint)(mpTick / Tuning.MpTickSeconds);
        mpTick -= ticks * Tuning.MpTickSeconds;
        foreach (var (member, v) in vitals)
        {
            if (member.Dead || v.Mp == v.MaxMp) continue;
            v.Mp = (uint)Math.Min(v.MaxMp, v.Mp + (long)Tuning.MpPerTick * ticks);
            Show(member);
        }
    }

    // Standard FRU party rate observed in the 7.58 replays. The cutscene has no bound boss.
    private void TickLimitBreak(float deltaSeconds)
    {
        if (vitals.Count < 4 || Boss is not { IsActive: true, Dead: false }) return;
        const float interval = 3f;
        limitBreakClock += deltaSeconds;
        var ticks = (uint)((limitBreakClock + 0.001f) / interval);
        if (ticks == 0) return;
        limitBreakClock -= ticks * interval;
        world.Party.LimitBreak.Gain(220 * ticks);
    }

    // The replays' first passive gain after any limit break comes 3s after its spend.
    private void RestartLimitBreakInterval() => limitBreakClock = 0f;

    private void ExpireShields(SimCharacter member, Vitals v)
    {
        foreach (var statusId in v.Shields.Keys.ToList())
        {
            if (member.HasStatus(statusId)) continue;
            v.Shields.Remove(statusId);
            Show(member);
        }
    }

    private uint Absorb(SimCharacter target, Vitals v, uint amount)
    {
        foreach (var statusId in v.Shields.Keys.ToList())
        {
            if (amount == 0) break;
            var absorbed = Math.Min(amount, v.Shields[statusId]);
            amount -= absorbed;
            v.Shields[statusId] -= absorbed;
            if (v.Shields[statusId] > 0) continue;
            v.Shields.Remove(statusId);
            target.RemoveStatus(statusId);
        }
        return amount;
    }

    private void OnPlayerActed(PlayerAction acted)
    {
        if (ActionsOver && !PaintsBetweenBosses(acted) || acted.Step != PlayerActionStep.Resolved || acted.ActionType != ActionType.Action) return;
        if (world.Party.Player is { } player) OnSeatActed(player, acted);
    }

    // A Pictomancer paints its Landscape between bosses too, and the next boss's Starry Muse needs it; nothing else settles then.
    private bool PaintsBetweenBosses(PlayerAction acted) => !Closed && acted.ActionId == DutyActions.StarrySkyMotifActionId;

    // The ledger decides which effects land for both the local player and every remote seat.
    internal void OnSeatActed(SimCharacter player, PlayerAction acted)
    {
        if (ActionsOver && !PaintsBetweenBosses(acted) || acted.Step != PlayerActionStep.Resolved || acted.ActionType != ActionType.Action
            || JobOf(player) is not { } job) return;
        if (!player.IsAlive() || player.ActionsLocked || !vitals.TryGetValue(player, out var seatVitals)) return;
        // The canvas a new run starts without, as the client's own gauge (ResetHandler); each accepted Starry Muse spends it.
        if (acted.ActionId == DutyActions.StarrySkyMotifActionId && job == JobId.Pictomancer) seatVitals.Landscape = true;
        if (ActionsOver) return;
        if (!AutoAttackHandler.IsAutoAttack(acted.ActionId)) player.RemoveStatus(Transcendent);
        var continuesDragoonCombo = job == JobId.Dragoon && UpdateDragoonCombo(player, acted);
        SeatActed?.Invoke(player, acted);
        if (acted.ActionId is DutyActions.Superbolide or DutyActions.LivingDead)
        {
            var bolide = acted.ActionId == DutyActions.Superbolide;
            if (job != (bolide ? JobId.Gunbreaker : JobId.DarkKnight) || Recasting(player, acted.ActionId)) return;
            StartRecast(player, acted.ActionId, bolide ? 360f : 300f);
            JobActions.ApplyAccepted(player, acted.ActionId, (ulong)player.GameObjectId, actionRng);
            // In 7.58 the effect sets a ceiling of half max HP, without consuming shields.
            var v = vitals[player];
            if (bolide) SetHp(player, Math.Min(v.Hp, Math.Max(1u, v.MaxHp / 2)));
            acted.CasterEntry = ActionEffectEntry.StatusGain(bolide ? DutyActions.SuperbolideStatus : Mitigation.LivingDeadStatusId);
            if (player.Proxy is { Exists: true } chara) acted.CasterHealthAfter = chara.Health;
            return;
        }
        // The 7.58 replays list Recitation's gain alone on its caster, then a Full EffectResult 589-632ms later. This
        // confirms it at once with a basic one and the caster's HP, as Living Dead's; that Full one's delay isn't modelled.
        if (acted.ActionId == DutyActions.Recitation)
        {
            if (job != JobId.Scholar || Recasting(player, acted.ActionId)) return;
            StartRecast(player, acted.ActionId, 60f);
            JobActions.ApplyAccepted(player, acted.ActionId, (ulong)player.GameObjectId, actionRng);
            acted.CasterEntry = ActionEffectEntry.StatusGain(DutyActions.RecitationStatus);
            if (player.Proxy is { Exists: true } chara) acted.CasterHealthAfter = chara.Health;
            return;
        }
        // The status list carries a party buff's status, under its caster as the source, and each listed member's Full EffectResult
        // later writes it to its slot (TickGainResults).
        if (PartyBuffs.FirstOrDefault(buff => buff.ActionId == acted.ActionId) is { } partyBuff)
        {
            var muse = acted.ActionId == DutyActions.StarryMuse;
            if (job != partyBuff.Job || Recasting(player, acted.ActionId) || muse && !seatVitals.Landscape) return;
            if (muse) seatVitals.Landscape = false;
            StartRecast(player, acted.ActionId, 120f);
            foreach (var member in ActionTargets.Friendly(new ActionContext(acted.ActionId, acted.TargetId, player, actionRng)).Where(vitals.ContainsKey))
            {
                var status = member.AddStatusParam(partyBuff.StatusId, 0, 20f, player.GameObjectId);
                if (member.Proxy is not { Exists: true } chara) continue;
                var gain = new PlayerStatusGain(chara, ActionEffectEntry.StatusGain(partyBuff.StatusId, partyBuff.EntryParam));
                acted.RecordStatusGain(gain);
                gainResults.Add(new PendingGain(member, status, status.Applications, gain, partyBuff));
            }
            return;
        }
        // Chain Stratagem's 1221 under its caster on the one enemy it names within 25y, which the status list carries and its Full
        // EffectResult later writes to its slot (TickGainResults), as for a party buff.
        if (acted.ActionId == DutyActions.ChainStratagem)
        {
            if (job != JobId.Scholar || Recasting(player, acted.ActionId) || TargetById(acted.TargetId) is not { } enemy
                || DamageTargetRefusal(enemy) != DutyActionRefusal.None || !InRange(player, enemy, ChainStratagemRange + player.HitboxRadius)) return;
            StartRecast(player, acted.ActionId, 120f);
            chains.RemoveAll(chain => !chain.Status.IsActive);
            var chained = enemy.AddStatusParam(DutyActions.ChainStratagemStatus, 0, 20f, player.GameObjectId);
            chains.Add((enemy, chained));
            if (enemy.Proxy is not { Exists: true } shownEnemy) return;
            var shownChain = new PlayerStatusGain(shownEnemy, ActionEffectEntry.StatusGain(ChainStratagemDebuff.StatusId, ChainStratagemDebuff.EntryParam));
            acted.RecordStatusGain(shownChain);
            gainResults.Add(new PendingGain(enemy, chained, chained.Applications, shownChain, ChainStratagemDebuff));
            return;
        }
        // Closed Position names one other living member within 30y as the Dancer's partner: 1823 on the Dancer and 1824 on the
        // partner, both under the Dancer and held through a death, as the 7.58 replays keep them on a holder that falls, until
        // its Ending or the run's end. The release lists the partner's 1824 alone at index 0 with its Full EffectResult; the
        // replays' caster-side 0x0F 1823 on that target varies in a Param1 not understood, so it and the second Full writing 1823
        // are left out, and the status list carries 1823.
        if (acted.ActionId == DutyActions.ClosedPosition)
        {
            if (job != JobId.Dancer || Recasting(player, acted.ActionId) || player.FindStatus(DutyActions.ClosedPositionStatus, player.GameObjectId) is not null
                || PartyTarget(acted.TargetId) is not { } partner || ReferenceEquals(partner, player) || !partner.IsAlive()
                || !InRange(player, partner, DancePartnerRange + player.HitboxRadius)) return;
            StartRecast(player, acted.ActionId, 30f);
            if (partners.Remove(player, out var former)) former.RemoveStatus(DutyActions.DancePartnerStatus, player.GameObjectId);
            partners[player] = partner;
            player.AddStatusParam(DutyActions.ClosedPositionStatus, 0, 0f, player.GameObjectId).KeptOnDeath = true;
            var partnered = partner.AddStatusParam(DutyActions.DancePartnerStatus, 0, 0f, player.GameObjectId);
            partnered.KeptOnDeath = true;
            if (partner.Proxy is not { Exists: true } shownPartner) return;
            var shownPartnered = new PlayerStatusGain(shownPartner, ActionEffectEntry.StatusGain(DancePartnerGain.StatusId, DancePartnerGain.EntryParam));
            acted.RecordStatusGain(shownPartnered);
            gainResults.Add(new PendingGain(partner, partnered, partnered.Applications, shownPartnered, DancePartnerGain));
            return;
        }
        // Ending parts the Dancer from its partner and takes both statuses. The release lists the Dancer's 0x10 1823 alone, as the
        // converted replay does; the status list takes 1824 off the partner, whose own entry no replay has shown.
        if (acted.ActionId == DutyActions.EndingActionId)
        {
            if (job != JobId.Dancer || player.FindStatus(DutyActions.ClosedPositionStatus, player.GameObjectId) is null
                || !partners.Remove(player, out var parted)) return;
            player.RemoveStatus(DutyActions.ClosedPositionStatus, player.GameObjectId);
            parted.RemoveStatus(DutyActions.DancePartnerStatus, player.GameObjectId);
            acted.CasterEntry = ActionEffectEntry.StatusLoss(DutyActions.ClosedPositionStatus);
            if (player.Proxy is { Exists: true } chara) acted.CasterHealthAfter = chara.Health;
            return;
        }
        // Devilment's 1825 under the Dancer on itself and on a living partner still holding its 1824, wherever that partner
        // stands. The release lists the Dancer's own with its Full EffectResult; the status list carries the partner's.
        if (acted.ActionId == DutyActions.Devilment)
        {
            if (job != JobId.Dancer || Recasting(player, acted.ActionId)) return;
            StartRecast(player, acted.ActionId, 120f);
            var devilment = player.AddStatusParam(DutyActions.DevilmentStatus, 0, 20f, player.GameObjectId);
            if (partners.GetValueOrDefault(player) is { } partner && partner.IsAlive()
                && partner.FindStatus(DutyActions.DancePartnerStatus, player.GameObjectId) is not null)
                partner.AddStatusParam(DutyActions.DevilmentStatus, 0, 20f, player.GameObjectId);
            if (player.Proxy is not { Exists: true } shownDancer) return;
            var shownDevilment = new PlayerStatusGain(shownDancer, ActionEffectEntry.StatusGain(DevilmentGain.StatusId, DevilmentGain.EntryParam));
            acted.RecordStatusGain(shownDevilment);
            gainResults.Add(new PendingGain(player, devilment, devilment.Applications, shownDevilment, DevilmentGain));
            return;
        }
        if (AutoAttackHandler.IsAutoAttack(acted.ActionId))
        {
            ResolveAutoAttack(player, job, acted);
            return;
        }
        if (DutyActions.Find(job, acted.ActionId) is { } action)
        {
            if (Validate(player, action, acted.TargetId, allowImmuneHit: true) == DutyActionRefusal.None)
            {
                ResolveValidated(player, action, acted.TargetId, acted.CastSeconds, acted, hitFlags: HeldHit(player, job, acted.ActionId));
                AbsorbLifeSurge(player, acted);
                UpdateHeld(player, job, acted.ActionId);
            }
            return;
        }
        if (Natives.Data.Action(acted.ActionId) is { } limitBreak && LimitBreakHandler.IsLimitBreak(acted.ActionId))
        {
            var level = world.Party.LimitBreak.FilledBars;
            if (LimitBreakHandler.ActionId((uint)job, level) != acted.ActionId) return;
            if (LimitBreakHandler.IsDamage(limitBreak))
            {
                if (!ResolvePlayerDamage(player, job, limitBreak, acted, DutyActions.LimitBreakHit(limitBreak, level))) return;
            }
            else if (job is JobId.Conjurer or JobId.WhiteMage or JobId.Scholar or JobId.Astrologian or JobId.Sage)
            {
                ResolveHealerLimitBreak(player, limitBreak.EffectRange, level);
            }
            else
            {
                JobActions.ApplyAccepted(player, acted.ActionId, (ulong)player.GameObjectId, actionRng);
            }

            LimitBreakHandler.Resolve(world.Party, player, acted.ActionId);
            return;
        }
        if (job == JobId.Machinist)
        {
            if (acted.ActionId == WildfireAction) { ApplyWildfire(player, acted); return; }
            if (acted.ActionId == DetonatorAction)
            {
                if (wildfires.TryGetValue(player, out var charge) && charge is { Remaining: > 0f, Status.IsActive: true }) DetonateWildfire(player);
                return;
            }
        }
        if (job == JobId.DarkKnight && acted.ActionId == LivingShadowAction) SummonShadow(player, acted);
        // Bunshin's stacks are the ledger's (UpdateHeld), once a recast.
        if (job == JobId.Ninja && acted.ActionId == BunshinAction)
        {
            if (Recasting(player, BunshinAction)) return;
            StartRecast(player, BunshinAction, BunshinRecast);
        }
        if (job == JobId.Summoner && SummonerCommand(player, acted)) return;
        var damage = DutyActions.PlayerDamage(job, acted.ActionId);
        var released = damage is not null && ResolvePlayerDamage(player, job, damage, acted);
        if (released && damage!.ActionCategory is 2 or 3 && acted.DamageHits is { Count: > 0 }
            && player.HasStatus(Mitigation.WalkingDeadStatusId)) HealWalkingDead(player, acted);
        if (released) AbsorbLifeSurge(player, acted);
        if (released && job == JobId.Summoner) AimDemi(player, acted);
        if (DutyActions.FindDot(job, acted.ActionId) is { } dot && (!dot.NeedsCombo || continuesDragoonCombo)
            && (dot.RequiredStatusId == 0 || player.HasStatus(dot.RequiredStatusId))
            && PlaceDot(player, job, dot, acted) && dot.RequiredStatusId != 0)
            player.RemoveStatus(dot.RequiredStatusId);
        RefreshDots(player, job, acted);
        // A Phantom Kamaitachi with no hit to queue keeps its Ready.
        if (job == JobId.Ninja && !QueueClone(player, acted, released) && acted.ActionId == PhantomKamaitachiAction) return;
        if (released || damage is null && Natives.Data.Action(acted.ActionId) is { IsPvP: false } row && row.UsableBy(job)
            && (row.ClassJobId == 0 || row.IsPlayerAction)) UpdateHeld(player, job, acted.ActionId);
    }

    private const ushort OpoOpoForm = 107, RaptorForm = 108, CoeurlForm = 109, PerfectBalance = 110, FormlessFist = 2513, Reassembled = 851, LifeSurged = 116;
    private const uint ShadowOfTheDestroyer = 25767;
    private static readonly ushort[] HeldStatuses = [OpoOpoForm, RaptorForm, CoeurlForm, PerfectBalance, FormlessFist, Reassembled, LifeSurged,
        BunshinStatus, PhantomKamaitachiReady];

    // What the statuses the ledger held before this press add to its hits. The Opo-opo form bonus (Opo-opo
    // Form, Perfect Balance or Formless Fist, see the 7.58 replays) makes these three critical; Reassembled
    // makes a Machinist's next weaponskill critical and direct, but not Full Metal Field, which is both already;
    // Life Surge makes the next weaponskill of a Dragoon, or the Lancer it comes from, critical (the job guide).
    private byte HeldHit(SimCharacter player, JobId job, uint actionId) => job switch
    {
        JobId.Monk when actionId is DutyActions.Bootshine or DutyActions.LeapingOpo or ShadowOfTheDestroyer
            && (Holds(player, OpoOpoForm) || Holds(player, PerfectBalance) || Holds(player, FormlessFist)) => ActionEffectEntry.CriticalHit,
        JobId.Machinist when actionId != DutyActions.FullMetalField && Holds(player, Reassembled)
            && Natives.Data.Action(actionId)?.ActionCategory == 3 => ActionEffectEntry.CriticalHit | ActionEffectEntry.DirectHit,
        JobId.Dragoon or JobId.Lancer when LifeSurges(player, actionId) => ActionEffectEntry.CriticalHit,
        _ => 0,
    };

    private static bool Holds(SimCharacter player, ushort statusId) => player.HasStatus(statusId);

    // In a duty the seat's client leaves these to the ledger (JobActionHandler), as it does Eukrasia.
    internal static bool SettlesStatus(ushort statusId) => statusId is DutyActions.EukrasiaStatus or DutyActions.RecitationStatus
        or DutyActions.BattleLitanyStatus or DutyActions.ArcaneCircleStatus or DutyActions.StarryMuseStatus or DutyActions.SearingLightStatus
        or DutyActions.DevilmentStatus || HeldStatuses.Contains(statusId);

    // The job guides' 30y, 20s and 120s recast for each. The 7.58 replays list 0x0E with Param0 10, 3 and 5 on each member
    // reached, the caster too, and each one's Full EffectResult later by its index: Battle Litany's 127 at medians of 625 ms at
    // index 0 to 1,568 ms at index 7, about 135 ms a step, Arcane Circle's alike, Starry Muse's from 577 ms, about 134 a step.
    // Searing Light's Param0 5 and medians of about 790 ms, then 135 a step, are from a converted replay, not a native one.
    private sealed record PartyBuff(uint ActionId, JobId Job, ushort StatusId, byte EntryParam, float ResultDelay, float ResultStep);

    private static readonly PartyBuff[] PartyBuffs =
    [
        new(DutyActions.BattleLitany, JobId.Dragoon, DutyActions.BattleLitanyStatus, 10, 0.625f, 0.135f),
        new(DutyActions.ArcaneCircle, JobId.Reaper, DutyActions.ArcaneCircleStatus, 3, 0.625f, 0.135f),
        new(DutyActions.StarryMuse, JobId.Pictomancer, DutyActions.StarryMuseStatus, 5, 0.577f, 0.134f),
        new(DutyActions.SearingLight, JobId.Summoner, DutyActions.SearingLightStatus, 5, 0.790f, 0.135f),
    ];

    // The job guide's 25y, 20s and 120s recast on one enemy. The native 7.58 replay lists 0x0E 1221 with Param0 246 on it, and its
    // Full EffectResult at index 0 at a median of 798 ms.
    private const float ChainStratagemRange = 25f;
    private static readonly PartyBuff ChainStratagemDebuff = new(DutyActions.ChainStratagem, JobId.Scholar, DutyActions.ChainStratagemStatus, 246, 0.798f, 0f);
    private readonly List<(SimEnemy Target, SimStatus Status)> chains = [];

    // The job guide's 30y for Closed Position, its 30s recast, and Devilment's 20s and 120s. The 7.58 replays list Closed
    // Position's 1824 on the partner and Devilment's 1825 with Param0 20 on the Dancer, each at index 0, with their Full
    // EffectResults at 584 ms (one native sample) and a native median of 580 ms.
    private const float DancePartnerRange = 30f;
    private static readonly PartyBuff DancePartnerGain = new(DutyActions.ClosedPosition, JobId.Dancer, DutyActions.DancePartnerStatus, 0, 0.584f, 0f);
    private static readonly PartyBuff DevilmentGain = new(DutyActions.Devilment, JobId.Dancer, DutyActions.DevilmentStatus, 20, 0.580f, 0f);
    // Each Dancer's partner, from the Closed Positions the ledger accepted.
    private readonly Dictionary<SimCharacter, SimCharacter> partners = new();

    private const int BattleLitanyCriticalRate = 100, ChainStratagemCriticalRate = 100, DevilmentRates = 200;
    // Arcane Circle's 3%, Starry Muse's 5% and Searing Light's 5%, in that order, by which of them the seat holds (bits 1, 2, 4).
    private static readonly int[][] DamageBonusSets = [[], [3], [5], [3, 5], [5], [3, 5], [5, 5], [3, 5, 5]];

    // The seat's stats with what its party buffs add, read when a hit or heal rolls and when a DoT or regen is placed, so
    // a tick keeps what its placement had. The ledger's ruling: a buff under two sources counts once, and the damage buffs
    // multiply in turn. Against the enemy a hit or a DoT on it names, Chain Stratagem's points add to Litany's under the rate's
    // cap; a heal or a ground DoT names none. Devilment's points add to both rates; a heal rolls no direct hit.
    private CombatStats StatsOf(SimCharacter member, SimEnemy? target = null)
    {
        var stats = world.Party.CombatStatsOf(member);
        var (litany, circle, muse, searing, devilment, chained) = (false, false, false, false, false, false);
        var statuses = member.ActiveStatuses;
        for (var i = 0; i < statuses.Count; i++)
        {
            litany |= statuses[i].StatusId == DutyActions.BattleLitanyStatus;
            circle |= statuses[i].StatusId == DutyActions.ArcaneCircleStatus;
            muse |= statuses[i].StatusId == DutyActions.StarryMuseStatus;
            searing |= statuses[i].StatusId == DutyActions.SearingLightStatus;
            devilment |= statuses[i].StatusId == DutyActions.DevilmentStatus;
        }
        if (target is not null)
            foreach (var chain in chains) chained |= ReferenceEquals(chain.Target, target) && chain.Status.IsActive;
        if (!litany && !circle && !muse && !searing && !devilment && !chained) return stats;
        return stats with
        {
            CriticalRateBonus = (litany ? BattleLitanyCriticalRate : 0) + (chained ? ChainStratagemCriticalRate : 0) + (devilment ? DevilmentRates : 0),
            DirectHitRateBonus = devilment ? DevilmentRates : 0,
            DamageBonuses = DamageBonusSets[(circle ? 1 : 0) | (muse ? 2 : 0) | (searing ? 4 : 0)],
        };
    }

    // Those statuses on the seat itself, from the presses of the seat's job the ledger accepted and that released:
    // what JobActions has a press spend, one stack at a time, then grant. The status list carries them to every client.
    // Recitation too: a heal it covers that the ledger doesn't settle (Indomitability, Excogitation) spends it here.
    private static void UpdateHeld(SimCharacter player, JobId job, uint actionId)
    {
        if (JobActions.Spends(DutyActions.RecitationStatus, actionId)) player.RemoveStatus(DutyActions.RecitationStatus);
        if (job is not (JobId.Monk or JobId.Machinist or JobId.Dragoon or JobId.Lancer or JobId.Ninja)) return;
        foreach (var statusId in HeldStatuses)
            if (JobActions.Spends(statusId, actionId)) player.AddStatus(statusId, 0f, -1);
        foreach (var grant in JobActions.CasterStatuses(actionId))
            if (HeldStatuses.Contains(grant.StatusId))
            {
                player.RemoveStatus(grant.StatusId);
                player.AddStatusParam(grant.StatusId, grant.Stacks, grant.Duration);
            }
    }

    // Use the client's own combo for a local player. For a remote Dragoon, the host advances the
    // path that grants Chaos Thrust or Chaotic Spring from accepted presses, using the 7.58 aliases.
    private bool UpdateDragoonCombo(SimCharacter player, PlayerAction action)
    {
        if (Natives.Data.Action(action.ActionId)?.ActionCategory != 3 || AutoAttackHandler.IsAutoAttack(action.ActionId)) return false;
        if (player is SimPlayer) return action.ActionId is 88 or 25772 && IsComboContinuation(action.ActionId);
        if (player is not SimNetworkPuppet || DutyActions.PlayerDamage(JobId.Dragoon, action.ActionId) is not { } row) return false;
        var now = world.Events.Elapsed;
        var previous = dragoonCombos.GetValueOrDefault(player);
        var last = now - previous.At <= 30f ? previous.Step : 0u;
        var target = TargetById(action.TargetId);
        if (target is null || DamageTargetRefusal(target) != DutyActionRefusal.None
            || !InRange(player, target, DutyActions.PlayerRange(JobId.Dragoon, row) + player.HitboxRadius)) return false;
        var next = action.ActionId switch
        {
            DutyActions.TrueThrust or 16479 => 1u,
            87 or 36955 when last == 1 => 2u,
            _ => 0u,
        };
        dragoonCombos[player] = (next, now);
        return last == 2 && action.ActionId is 88 or 25772;
    }

    private void ResolveHealerLimitBreak(SimCharacter caster, float radius, int level)
    {
        // The Action sheet supplies the radius. The descriptions for 206, 207 and 208 give the HP percentages.
        var percent = level switch { 1 => 25u, 2 => 60u, _ => 100u };
        foreach (var (member, v) in vitals)
        {
            if (!member.IsActive || !InRange(caster, member, radius)) continue;
            if (member.Dead)
            {
                if (level == 3) pendingRaises.TryAdd(member, HealerLimitBreakRaiseDelay);
                continue;
            }
            var restored = (uint)((ulong)v.MaxHp * percent / 100);
            v.Hp += Math.Min(v.MaxHp - v.Hp, restored);
            Show(member);
            CountWalkingDeadHeal(member, restored);
        }
    }

    // These effects belong to the fight and can outlast a phase's event queue.
    private void TickRaises(float deltaSeconds)
    {
        if (pendingRaises.Count == 0) return;
        foreach (var (member, remaining) in pendingRaises.ToArray())
        {
            if (remaining > deltaSeconds)
            {
                pendingRaises[member] = remaining - deltaSeconds;
                continue;
            }
            pendingRaises.Remove(member);
            RaiseFromLimitBreak(member, vitals[member]);
        }
    }

    private void RaiseFromLimitBreak(SimCharacter member, Vitals v)
    {
        if (ActionsOver || !member.IsActive || !member.Dead) return;
        if (casts.TryGetValue(member, out var interrupted)) CancelCast(member, interrupted);
        if (raiseOffers.Remove(member, out var offer)) offer.Status.Despawn();
        v.Hp = v.MaxHp;
        v.Mp = v.MaxMp;
        v.Shields.Clear();
        member.MarkAlive();
        member.AddStatusParam(Transcendent, 0, LimitBreakProtectionSeconds);
        member.ActorControl.Raise();
        Show(member);
    }

    private sealed record PendingRaiseOffer(RaiseOffer Offer, SimStatus Status, Placement Destination, float CreatedAt);

    internal RaiseOffer? OfferFor(SimCharacter? target)
        => !ActionsOver && target is { Dead: true, IsActive: true }
        && raiseOffers.TryGetValue(target, out var offer) && offer.Status.IsActive ? offer.Offer : null;

    internal bool AnswerRaise(SimCharacter target, long offerId, bool accept)
    {
        if (OfferFor(target)?.Id != offerId || !raiseOffers.Remove(target, out var offer)) return false;
        offer.Status.Despawn();
        if (!accept) return true;
        var v = vitals[target];
        v.Hp = Math.Max(1u, v.MaxHp / 5);
        v.Mp = v.MaxMp / 5;
        v.Shields.Clear();
        pendingRaises.Remove(target);
        target.MarkAlive();
        target.TeleportTo(offer.Destination);
        target.ActorControl.SetMode(CharacterModes.Normal);
        target.AddStatusParam(diedWithWeakness.Remove(target) ? BrinkOfDeath : Weakness, 0, WeaknessSeconds);
        target.AddStatusParam(Transcendent, 0, RaiseProtectionSeconds);
        Show(target);
        return true;
    }

    internal void OnMemberKilled(SimCharacter member)
    {
        if (!vitals.ContainsKey(member)) return;
        dragoonCombos.Remove(member);
        healingOverTime.RemoveAll(heal => ReferenceEquals(heal.Target, member));
        if (member.HasStatus(Weakness) || member.HasStatus(BrinkOfDeath)) diedWithWeakness.Add(member);
        else diedWithWeakness.Remove(member);
    }

    private SimCharacter? PartyTarget(ulong targetId)
        => vitals.Keys.FirstOrDefault(member => member.IsActive && (ulong)member.GameObjectId == targetId);

    private void TickRaiseOffers(bool runBots)
    {
        if (raiseOffers.Count == 0) return;
        foreach (var (member, offer) in raiseOffers.ToArray())
        {
            if (!offer.Status.IsActive)
            {
                raiseOffers.Remove(member);
                continue;
            }
            if (runBots && AllowBotRaises && member is SimPartyNpc && world.Events.Elapsed - offer.CreatedAt >= BotRaiseAcceptanceSeconds)
                AnswerRaise(member, offer.Offer.Id, accept: true);
        }
    }

    private void OfferRaise(SimCharacter caster, SimCharacter target)
    {
        var status = target.AddStatusParam(RaiseOffered, 0, RaiseOfferSeconds, caster.GameObjectId);
        var offer = new RaiseOffer(Random.Shared.NextInt64(1, long.MaxValue), ((ISimPartyMember)caster).Role);
        raiseOffers[target] = new PendingRaiseOffer(offer, status, caster.Placement(), world.Events.Elapsed);
    }

    // The swing's own timer already held it to a target in reach; the ledger checks its own.
    private void ResolveAutoAttack(SimCharacter player, JobId job, PlayerAction swing)
    {
        if (!player.IsAlive() || player.ActionsLocked || !vitals.ContainsKey(player)) return;
        if (TargetById(swing.TargetId) is not { } target || DamageTargetRefusal(target, allowImmuneHit: true) != DutyActionRefusal.None
            || !InRange(player, target, AutoAttackHandler.ReachOf(job) + player.HitboxRadius)) return;
        var (amount, flags) = Roll(player, target, DutyActions.AutoAttackHit, 0);
        HitEnemy(target, amount, swing, hitFlags: flags);
    }

    // Only for a hit that landed, once per target.
    private (uint Amount, byte Flags) Roll(SimCharacter source, SimEnemy target, uint amount, byte forced)
        => StatsOf(source, target).Roll(amount, forced, hitRng);

    // False if the action cannot release at its aim. An area action with a valid aim may still hit nothing.
    private bool ResolvePlayerDamage(SimCharacter player, JobId job, ActionRow action, PlayerAction acted, uint? amount = null)
    {
        var range = DutyActions.PlayerRange(job, action);
        var origin = player.Placement();
        var castType = action.CastType;
        var hitFlags = amount is null ? (byte)(DutyActions.GuaranteedHit(job, action.Id) | HeldHit(player, job, action.Id)) : (byte)0;
        float? length = null;
        if (action.TargetArea)
        {
            if (acted.GroundTarget is not { } ground) return false;
            var position = world.Coordinates.ToLocal(ground);
            if (!float.IsFinite(position.X) || !float.IsFinite(position.Z)
                || Vector2.DistanceSquared(new(position.X, position.Z), new(player.Position.X, player.Position.Z)) > range * range) return false;
            origin = new Placement(position, origin.Rotation);
            if (castType == CastType.GroundCircle) castType = CastType.Circle;
        }
        else if (action.CanTargetHostile && (range > 0 || action.EffectRange == 0))
        {
            if (TargetById(acted.TargetId) is not { Targetable: true, Dead: false } target
                || !InRange(player, target, range + player.HitboxRadius)) return false;
            if (castType is CastType.SingleTarget or CastType.None || action.EffectRange == 0)
            {
                if (DamageTargetRefusal(target, allowImmuneHit: true) == DutyActionRefusal.None)
                    HitDirect(target);
                return true;
            }
            if (castType is CastType.Circle or CastType.Circle2 or CastType.Custom)
                origin = target.Placement();
            else
            {
                origin = origin.Face(target.Position);
                if (castType == CastType.Charge) length = Vector3.Distance(player.Position, target.Position);
            }
        }

        if (castType is CastType.SingleTarget or CastType.None || (castType == CastType.Charge && length is null)) return false;
        var hitbox = origin.Position == player.Position ? player.HitboxRadius : 0f;
        var query = new AoeQuery(action.Id, origin, size: length, castTypeOverride: castType, casterHitboxRadius: hitbox);
        var damageable = Targets.Where(enemy => DamageTargetRefusal(enemy, allowImmuneHit: true) == DutyActionRefusal.None).ToList();
        // The boss defeat closes combat to new actions. Apply the other hits of this same action first.
        foreach (var enemy in query.Run(new CharacterFind<SimEnemy>(damageable)).OrderBy(enemy => ReferenceEquals(enemy, Boss)))
            HitDirect(enemy);
        return true;

        // A limit break's fixed amount is no ordinary hit and rolls nothing.
        void HitDirect(SimEnemy enemy)
        {
            var (dealt, flags) = amount is { } fixedAmount ? (fixedAmount, (byte)0) : Roll(player, enemy, DutyActions.PlayerHit(action), hitFlags);
            if (HitEnemy(enemy, dealt, acted, hitFlags: flags,
                    listAtFloor: amount is null && LifeSurges(player, action.Id)) == 0 || action.ActionCategory != 3) return;
            if (wildfires.TryGetValue(player, out var charge) && charge is { Remaining: > 0f, Status.IsActive: true, Hits: < 6 }
                && ReferenceEquals(charge.Target, enemy)) charge.Hits++;
        }
    }

    // botHits: a bot's release, whose effect ShowRelease sends. hitFlags mark only a hit that dealt damage or an immune one.
    // listAtFloor: Life Surge's weaponskill, whose hit on an enemy already held at its HP floor lists its whole amount
    // and flags, as the 7.58 replays' 1 HP Oracle took 57,925, while the ledger keeps the floor.
    private uint HitEnemy(SimEnemy enemy, uint amount, PlayerAction? action, List<PlayerDamageHit>? botHits = null, byte hitFlags = 0,
        bool listAtFloor = false)
    {
        // The action landed on an immune target. Keep its zero-damage entry and HP confirmation.
        var immuneHit = action is not null && FindAdd(enemy) is { Invulnerable: true, ShowImmuneHits: true };
        var floored = listAtFloor && action is not null && AtHpFloor(enemy);
        // The local action's effect and confirmation go out before the NPC's death packet.
        var dealt = DealDamage(enemy, amount, deferPresentation: botHits is not null || action is not null
            && (action.SourceSequence is not null || AutoAttackHandler.IsAutoAttack(action.ActionId)));
        if (action is null && botHits is null || (dealt == 0 && !immuneHit && !floored) || enemy.Proxy is not { Exists: true } target) return dealt;
        var health = ReferenceEquals(enemy, Boss)
            ? Scaled(bossHp, Tuning.BossMaxHp, target.MaxHealth)
            : FindAdd(enemy) is { } add ? Scaled(add.Hp, add.MaxHp, target.MaxHealth) : 0u;
        var hit = floored ? new PlayerDamageHit(target, amount, health, hitFlags, Lost: 0)
            : new PlayerDamageHit(target, dealt, health, dealt > 0 || immuneHit ? hitFlags : (byte)0);
        action?.RecordDamage(hit);
        botHits?.Add(hit);
        return dealt;
    }

    // A bot's press: instant now, a hard cast when its bar completes unmoved.
    public DutyActionRefusal BotUse(SimCharacter member, DutyAction action, SimCharacter? target)
    {
        var targetId = (ulong)(target ?? member).GameObjectId;
        var refusal = Validate(member, action, targetId);
        if (refusal != DutyActionRefusal.None) return refusal;
        if (casts.ContainsKey(member)) return DutyActionRefusal.AlreadyCasting;

        var castSeconds = CastSeconds(action);
        if (castSeconds <= 0f)
        {
            var hits = new List<PlayerDamageHit>();
            var heals = new List<PlayerHeal>();
            ShowRelease(member, action, ResolveValidated(member, action, targetId, recastSpent: 0f, botHits: hits, botHeals: heals), hits, heals);
            return DutyActionRefusal.None;
        }
        // The GCD runs from the press and is handed back if the cast is lost.
        StartCooldown(vitals[member], action, 0f);
        casts[member] = new PendingCast(action, targetId, member.Position, castSeconds);
        if (member is SimPartyNpc)
            member.Casting.NativeCast(action.ActionId, ActionType.Action, 0f, castSeconds, interruptible: true, targetId: (target ?? member).GameObjectId);
        return DutyActionRefusal.None;
    }

    private void TickCasts(float deltaSeconds)
    {
        foreach (var member in casts.Keys.ToList())
        {
            var cast = casts[member];
            if (!member.IsAlive() || Vector3.Distance(member.Position, cast.From) > MovedDistance)
            {
                CancelCast(member, cast);
                continue;
            }
            cast.Remaining -= deltaSeconds;
            if (cast.Remaining > 0f) continue;
            casts.Remove(member);
            // Checked again: the target may have died and the MP gone since the press.
            if (ValidateAtRelease(member, cast.Action, cast.TargetId) != DutyActionRefusal.None) continue;
            Spend(member, cast.Action);
            var hits = new List<PlayerDamageHit>();
            var heals = new List<PlayerHeal>();
            ShowRelease(member, cast.Action, ApplyEffect(member, cast.Action, cast.TargetId, botHits: hits, botHeals: heals), hits, heals);
            if (ActionsOver) return;
        }
    }

    private void CancelCast(SimCharacter member, PendingCast cast)
    {
        casts.Remove(member);
        if (vitals.TryGetValue(member, out var v) && cast.Action.OnGcd) v.Cooldowns[GcdKey] = 0f;
        if (member is SimPartyNpc && member.IsActive) member.Casting.Cancel(CastCancelReason.Interrupted);
    }

    private IReadOnlyList<SimCharacter> ResolveValidated(SimCharacter member, DutyAction action, ulong targetId, float recastSpent,
        PlayerAction? playerAction = null, List<PlayerDamageHit>? botHits = null, byte hitFlags = 0, List<PlayerHeal>? botHeals = null)
    {
        StartCooldown(vitals[member], action, recastSpent);
        Spend(member, action);
        return ApplyEffect(member, action, targetId, playerAction, botHits, hitFlags, botHeals);
    }

    public DutyActionRefusal Validate(SimCharacter member, DutyAction action, ulong targetId)
        => Validate(member, action, targetId, allowImmuneHit: false);

    private DutyActionRefusal Validate(SimCharacter member, DutyAction action, ulong targetId, bool allowImmuneHit)
    {
        var refusal = ValidateAtRelease(member, action, targetId, allowImmuneHit);
        if (refusal != DutyActionRefusal.None) return refusal;
        return CooldownOf(vitals[member], action) > CooldownTolerance ? DutyActionRefusal.OnCooldown : DutyActionRefusal.None;
    }

    private DutyActionRefusal ValidateAtRelease(SimCharacter member, DutyAction action, ulong targetId, bool allowImmuneHit = false)
    {
        if (ActionsOver) return DutyActionRefusal.Closed;
        if (!vitals.TryGetValue(member, out var v) || !member.IsAlive()) return DutyActionRefusal.CasterDead;
        if (JobOf(member) != action.Job) return DutyActionRefusal.WrongJob;
        if (member.ActionsLocked) return DutyActionRefusal.ActionsLocked;
        if (v.Mp < ManaCost(member, action)) return DutyActionRefusal.NotEnoughMana;
        if (action.RequiredStatusId != 0 && !member.HasStatus(action.RequiredStatusId)) return DutyActionRefusal.MissingStatus;
        switch (action.Kind)
        {
            case DutyActionKind.Raise:
                if (PartyTarget(targetId) is not { } fallen) return DutyActionRefusal.NoTarget;
                if (!fallen.Dead) return DutyActionRefusal.TargetAlive;
                if (OfferFor(fallen) is not null) return DutyActionRefusal.AlreadyOfferedRaise;
                return InRange(member, fallen, action.Range) ? DutyActionRefusal.None : DutyActionRefusal.OutOfRange;
            case DutyActionKind.Damage:
                if (TargetById(targetId) is not { } enemy) return DutyActionRefusal.NoTarget;
                var damageRefusal = DamageTargetRefusal(enemy, allowImmuneHit);
                if (damageRefusal != DutyActionRefusal.None) return damageRefusal;
                return InRange(member, enemy, action.Range) ? DutyActionRefusal.None : DutyActionRefusal.OutOfRange;
            case DutyActionKind.SingleHeal or DutyActionKind.SingleShield or DutyActionKind.Esuna:
                if (vitals.Keys.FirstOrDefault(m => m.IsActive && (ulong)m.GameObjectId == targetId) is not { } friend) return DutyActionRefusal.NoTarget;
                if (friend.Dead) return DutyActionRefusal.TargetDead;
                return InRange(member, friend, action.Range) ? DutyActionRefusal.None : DutyActionRefusal.OutOfRange;
            default:
                return DutyActionRefusal.None;
        }
    }

    private DutyActionRefusal DamageTargetRefusal(SimEnemy enemy, bool allowImmuneHit = false)
    {
        if (!enemy.IsActive) return DutyActionRefusal.NoTarget;
        if (enemy.Dead) return DutyActionRefusal.TargetDead;
        if (!enemy.Targetable) return DutyActionRefusal.Untargetable;
        return FindAdd(enemy) is { Invulnerable: true } add && (!allowImmuneHit || !add.ShowImmuneHits)
            ? DutyActionRefusal.Invulnerable : DutyActionRefusal.None;
    }

    private static bool InRange(SimCharacter caster, SimCharacter target, float range)
    {
        var delta = target.Position - caster.Position;
        var reach = range + target.HitboxRadius;
        return delta.X * delta.X + delta.Z * delta.Z <= reach * reach;
    }

    private void Spend(SimCharacter member, DutyAction action)
    {
        var v = vitals[member];
        var cost = ManaCost(member, action);
        if (cost == 0) return;
        v.Mp -= cost;
        Show(member);
    }

    private static uint ManaCost(SimCharacter member, DutyAction action) => Recites(member, action) ? 0 : action.ManaCost;

    // A heal Recitation covers, cast under it.
    private static bool Recites(SimCharacter member, DutyAction action)
        => member.HasStatus(DutyActions.RecitationStatus) && JobActions.Spends(DutyActions.RecitationStatus, action.ActionId);

    // Who it landed on.
    private IReadOnlyList<SimCharacter> ApplyEffect(SimCharacter caster, DutyAction action, ulong targetId, PlayerAction? playerAction = null,
        List<PlayerDamageHit>? botHits = null, byte hitFlags = 0, List<PlayerHeal>? botHeals = null)
    {
        switch (action.Kind)
        {
            case DutyActionKind.Damage:
                var enemy = TargetById(targetId)!;
                var (amount, flags) = Roll(caster, enemy, action.Amount, hitFlags);
                HitEnemy(enemy, amount, playerAction, botHits, flags,
                    listAtFloor: playerAction is not null && LifeSurges(caster, action.ActionId));
                return [enemy];
            case DutyActionKind.Raise:
                var fallen = PartyTarget(targetId)!;
                OfferRaise(caster, fallen);
                if (playerAction is not null) playerAction.RaiseTarget = fallen.Proxy;
                return [fallen];
            case DutyActionKind.SelfMitigation:
                if (action.CasterEntry is not null || !AppliedByJobActionHandler(caster))
                    JobActions.ApplyAccepted(caster, action.ActionId, (ulong)caster.GameObjectId, actionRng);
                if (playerAction is not null) playerAction.CasterEntry = action.CasterEntry;
                return [caster];
            case DutyActionKind.Esuna:
                var cleansed = PartyTarget(targetId)!;
                Dispel(cleansed, playerAction);
                return [cleansed];
            default:
                if (action.RequiredStatusId != 0) caster.RemoveStatus(action.RequiredStatusId);
                var recited = Recites(caster, action);
                if (recited) caster.RemoveStatus(DutyActions.RecitationStatus);
                var friends = Friendly(caster, action, targetId);
                foreach (var friend in friends) HealAndShield(caster, friend, action, recited, playerAction, botHeals);
                return friends;
        }
    }

    // That handler runs only for a real press, and only with the UserActions module on.
    private bool AppliedByJobActionHandler(SimCharacter caster)
        => caster is SimPlayer && !world.Party.IsBotDriven(caster) && Natives.UserActions.Enabled;

    private IReadOnlyList<SimCharacter> Friendly(SimCharacter caster, DutyAction action, ulong targetId)
        => ActionTargets.Friendly(new ActionContext(action.ActionId, targetId, caster, actionRng)).Where(vitals.ContainsKey).ToList();

    // A heal goes out with its action: the 0x04 heal, then the shield or regen it left, then a critical's own shield; a
    // player's on its press, a bot's on its release. Each target rolls its own heal from the caster's stats, at full HP
    // too, and a shield is its share of the heal rolled, not of the HP restored. A main shield replaces the one the target
    // holds, of any caster, unless Refuses: then the heal lands alone and 0x14 lists the shield, the held one keeping its
    // amount and timer. A critical's own shield (1918, 2608) is apart: each replaces its own and stays to expire or be
    // spent. Absorb takes the shields in the order the ledger enumerates them, which nothing here makes retail's.
    private void HealAndShield(SimCharacter caster, SimCharacter target, DutyAction action, bool recited, PlayerAction? playerAction,
        List<PlayerHeal>? botHeals)
    {
        if (target.Dead) return;
        var v = vitals[target];
        var (healed, critical) = action.Amount > 0 ? StatsOf(caster).RollHeal(action.Amount, recited, healRng) : (0u, false);
        v.Hp = Math.Min(v.MaxHp, v.Hp + healed);
        CountWalkingDeadHeal(target, healed);
        if (action.HotAmount > 0) ApplyHealingOverTime(caster, target, action);
        var shield = (uint)((ulong)healed * action.ShieldPercent / 100);
        var refused = shield > 0 && Refuses(target, v, action.ShieldStatusId, shield);
        if (shield > 0 && !refused)
        {
            foreach (var held in MainShields)
                if (held != action.ShieldStatusId && v.Shields.Remove(held)) target.RemoveStatus(held);
            Shield(target, v, action.ShieldStatusId, shield, action.ShieldSeconds);
        }
        var criticalShield = critical ? action.CriticalShieldStatusId : (ushort)0;
        if (criticalShield != 0) Shield(target, v, criticalShield, (uint)((ulong)healed * action.CriticalShieldPercent / 100), action.ShieldSeconds);
        Show(target);
        if ((playerAction is not null || botHeals is not null) && target.Proxy is { Exists: true } chara)
        {
            var heal = new PlayerHeal(chara, healed, shield > 0 ? action.ShieldStatusId : action.HotAmount > 0 ? action.HotStatusId : (ushort)0,
                chara.Health, critical, criticalShield, refused);
            playerAction?.RecordHeal(heal);
            botHeals?.Add(heal);
        }
    }

    // Galvanize and the Eukrasian shields: the job guides have them replace one another; a target holds one.
    private static readonly ushort[] MainShields = [DutyActions.Galvanize, DutyActions.EukrasianDiagnosisShield, DutyActions.EukrasianPrognosisShield];

    // A main shield is refused while the one the ledger holds on the target, still up, has more left than the new one's
    // amount, or as much under another status. The replays show a weaker main shield both refused and taken, as what was
    // left of the held one could explain, yet no shield's remainder; so this rule, and its ties, are the ledger's own.
    private static bool Refuses(SimCharacter target, Vitals v, ushort statusId, uint amount)
    {
        foreach (var held in MainShields)
            if (target.HasStatus(held) && v.Shields.TryGetValue(held, out var left))
                return amount < left || amount == left && held != statusId;
        return false;
    }

    private static void Shield(SimCharacter target, Vitals v, ushort statusId, uint amount, float seconds)
    {
        target.RemoveStatus(statusId);
        target.AddStatusParam(statusId, 0, seconds);
        v.Shields[statusId] = amount;
    }

    // Stats: its source's as it was cast, or last recast.
    private sealed record HealingOverTime(SimCharacter Source, SimCharacter Target, SimStatus Status, uint Amount)
    {
        public float Remaining { get; set; } = Status.RemainingTime;
        public required CombatStats Stats { get; set; }
    }

    private void ApplyHealingOverTime(SimCharacter source, SimCharacter target, DutyAction action)
    {
        var existing = healingOverTime.Find(heal => ReferenceEquals(heal.Source, source) && ReferenceEquals(heal.Target, target)
            && heal.Status.IsActive && heal.Status.StatusId == action.HotStatusId);
        // Medica III upgrades Medica II. The same caster cannot sustain both versions at once.
        if (action.HotStatusId is 150 or 3880)
        {
            var other = action.HotStatusId == 150 ? (ushort)3880 : (ushort)150;
            target.RemoveStatus(other, source.GameObjectId);
        }
        if (existing is not null)
        {
            existing.Remaining = action.HotSeconds;
            existing.Stats = StatsOf(source);
            existing.Status.Reapply(action.HotSeconds, 0);
            target.StatusListChanged();
            return;
        }
        var status = target.AddStatusParam(action.HotStatusId, 0, action.HotSeconds, source.GameObjectId);
        healingOverTime.Add(new HealingOverTime(source, target, status, action.HotAmount) { Stats = StatsOf(source) });
    }

    private void TickHealingOverTime(float delta)
    {
        const float interval = DutyActions.DotIntervalSeconds;
        var nextPulse = interval - healingClock;
        healingClock += delta;
        var pulses = (int)((healingClock + DotEpsilon) / interval);
        healingClock -= pulses * interval;
        if (healingOverTime.Count == 0) return;
        foreach (var heal in healingOverTime)
        {
            if (!heal.Target.IsAlive() || !heal.Status.IsActive && heal.Status.RemainingTime > 0f) continue;
            var v = vitals[heal.Target];
            // Every pulse rolls, at full HP too, so the stream moves by pulses alone. Its 0x604 carries no critical.
            for (var pulse = 0; pulse < pulses && nextPulse + pulse * interval <= heal.Remaining + DotEpsilon; pulse++)
            {
                var amount = Math.Min(v.MaxHp - v.Hp, heal.Stats.RollHealTick(heal.Amount, healRng));
                if (amount == 0) continue;
                v.Hp += amount;
                heal.Target.ActorControl.HealOverTime(amount, heal.Source.GameObjectId);
                Show(heal.Target);
                CountWalkingDeadHeal(heal.Target, amount);
            }
            heal.Remaining -= delta;
        }
        healingOverTime.RemoveAll(heal => heal.Remaining <= DotEpsilon || !heal.Target.IsAlive() || !heal.Status.IsActive);
    }

    // Esuna lists one status the sheet lets it dispel and takes it off with its Full EffectResult. UNVERIFIED: which
    // of several retail takes; the 7.58 replays only show 4162, so this takes the lowest slot the client shows.
    private void Dispel(SimCharacter target, PlayerAction? playerAction)
    {
        var status = target.ActiveStatuses.Where(s => s.Slot >= 0 && !s.Hidden && Natives.Data.Status(s.StatusId) is { CanDispel: true })
            .MinBy(s => s.Slot);
        if (playerAction is not null && target.Proxy is { Exists: true } chara)
            playerAction.Dispel = new PlayerDispel(chara, status?.StatusId ?? 0);
        if (status is not null && playerAction?.Dispel is { } shown) dispels.Add(new PendingDispel(target, status, status.Applications, shown));
    }

    // Only the application Esuna listed, still held, by a release that went out: a second Esuna before the first
    // result, a refresh or a new status of the same id while it waits, a death, or a release with no sequence, gets
    // no removal and no result.
    private void TickDispels(float delta)
    {
        for (var i = 0; i < dispels.Count; i++)
        {
            var dispel = dispels[i];
            if ((dispel.Remaining -= delta) > 0f) continue;
            dispels.RemoveAt(i--);
            var status = dispel.Status;
            if (!dispel.Target.IsAlive() || !status.IsActive || status.Applications != dispel.Application
                || dispel.Shown is not { Sequence: not 0 } shown) continue;
            status.End(StatusLossReason.Removed, loseEffect: false);
            if (shown.Target.Exists)
                shown.Target.ReceiveEffectResult(shown.Sequence, 0, shown.Target.Health, clearedStatusSlot: (byte)status.Slot);
        }
    }

    private sealed record PendingDispel(SimCharacter Target, SimStatus Status, uint Application, PlayerDispel Shown)
    {
        public float Remaining { get; set; } = EsunaResultDelay;
    }

    // A gain's Full EffectResult on its target alone, writing the slot the status list shows it in, under the replays' Param 0
    // and source. It keeps the ledger's remaining time, where retail's lists the full 20s. Only the application a release
    // listed, still held by a living target: a gain no release listed, a refresh, a loss or a death while it waits gets none.
    private void TickGainResults(float delta)
    {
        for (var i = 0; i < gainResults.Count; i++)
        {
            var pending = gainResults[i];
            if ((pending.Waited += delta) < pending.Buff.ResultDelay + pending.Buff.ResultStep * pending.Shown.Index) continue;
            gainResults.RemoveAt(i--);
            var status = pending.Status;
            if (!pending.Target.IsAlive() || !status.IsActive || status.Applications != pending.Application || status.Slot < 0
                || pending.Shown is not { Sequence: not 0, Target.Exists: true } shown) continue;
            shown.Target.ReceiveEffectResult(shown.Sequence, shown.Index, shown.Target.Health, clearedStatusSlot: (byte)status.Slot,
                fullStatus: new StatusSlot(status.StatusId, status.Stacks, status.RemainingTime, (status.ShownSource ?? status.SourceObject).ObjectId));
        }
    }

    private sealed record PendingGain(SimCharacter Target, SimStatus Status, uint Application, PlayerStatusGain Shown, PartyBuff Buff)
    {
        public float Waited { get; set; }
    }

    private static float CastSeconds(DutyAction action) => Natives.Data.Action(action.ActionId)?.CastSeconds ?? 0f;

    private const uint GcdKey = uint.MaxValue;

    private static float CooldownOf(Vitals v, DutyAction action)
        => v.Cooldowns.GetValueOrDefault(action.OnGcd ? GcdKey : action.ActionId);

    private static void StartCooldown(Vitals v, DutyAction action, float recastSpent)
        => v.Cooldowns[action.OnGcd ? GcdKey : action.ActionId] = MathF.Max(0f, action.Recast - recastSpent);

    // Only for a bot: a player's own client already played its action. A party-wide action animates
    // on its caster and lists whoever it reached; any other aims at its one recipient. A heal lists on each target what
    // the ledger settled there, as a player's does, and confirms each.
    private static void ShowRelease(SimCharacter member, DutyAction action, IReadOnlyList<SimCharacter> recipients, IReadOnlyList<PlayerDamageHit> hits,
        IReadOnlyList<PlayerHeal> heals)
    {
        if (member is not SimPartyNpc || recipients.Count == 0) return;
        var aim = action.Kind is DutyActionKind.PartyHeal or DutyActionKind.PartyShield ? member : recipients[0];
        // A damage action's one recipient, as much as the ledger took.
        PlayerDamageHit? hit = hits.Count == 1 ? hits[0] : null;
        IReadOnlyList<ActionEffectEntry>? effects = action.Kind == DutyActionKind.Raise ? [ActionEffectEntry.RaiseOffer()]
            : hit is { } dealt ? [ActionEffectEntry.Damage(dealt.Amount, UserActions.ActionEffectHandler.AttackTypeOf(Natives.Data.Action(action.ActionId)), dealt.HitFlags)] : null;
        // One outside CharacterManager null-derefs the client's ApplyAll.
        var healed = UserActions.ActionEffectHandler.Healed(heals, 0);
        var targets = healed.Count > 0 ? healed.Select(UserActions.ActionEffectHandler.HealTarget).ToList()
            : recipients.Where(r => Natives.BattleCharas.IsInCharacterManager(r.GameObjectId.ObjectId))
                .Select(r => new ActionEffectTarget(r.GameObjectId, effects)).ToList();
        var rotation = ReferenceEquals(aim, member) ? member.Rotation : member.Placement().Face(aim.Position).Rotation;
        var sequence = member.Casting.NativeActionEffect(action.ActionId, ReleaseAnimationLock, (ushort)action.ActionId, 0, ActionType.Action, 0,
            rotation: rotation, position: aim.Position, animationTargetId: aim.GameObjectId, targets: targets);
        if (sequence == 0) return;
        for (var i = 0; i < healed.Count; i++) healed[i].Target.ReceiveEffectResult(sequence, (byte)i, healed[i].HealthAfter);
        if (targets.Count != 1) return;
        if (action.Kind == DutyActionKind.Raise) aim.Proxy?.ReceiveEffectResult(sequence, 0, 0);
        else if (hit is { } confirmed) confirmed.Target.ReceiveEffectResult(sequence, 0, confirmed.HealthAfter);
    }

    private void Show(SimCharacter member)
    {
        // A death already sent its own zeros; this would stand the bar back up on a corpse.
        if (member.Dead || !vitals.TryGetValue(member, out var v) || member.Proxy is not { Exists: true } chara) return;
        var shield = (byte)Math.Clamp(ShieldDisplayScale * v.ShieldTotal / v.MaxHp, 0f, ShieldDisplayScale);
        // HP-setting mechanics use 1 as an exact surviving value on every client.
        var health = v.Hp == 1 && chara.MaxHealth > 0 ? 1u : Scaled(v.Hp, v.MaxHp, chara.MaxHealth);
        member.ShowVitals(health, Scaled(v.Mp, v.MaxMp, chara.MaxMana), shield);
    }

    private void ShowBoss()
    {
        if (Boss is { } boss && boss.Proxy is { Exists: true } chara)
            boss.ShowVitals(Scaled(bossHp, Tuning.BossMaxHp, chara.MaxHealth), chara.Mana, 0);
    }

    private static void ShowAdd(Add add)
    {
        if (add.Enemy.Proxy is { Exists: true } chara)
            add.Enemy.ShowVitals(Scaled(add.Hp, add.MaxHp, chara.MaxHealth), chara.Mana, 0);
    }

    private static void ShowAddAndDefeat(Add add)
    {
        if (add.Enemy.Dead) return;
        ShowAdd(add);
        if (add.Hp == 0) add.Enemy.Defeat();
    }

    // The native bar is only a view of the ledger, in its own max. Rounded up so a living member
    // never reads 0.
    private static uint Scaled(uint value, uint max, uint nativeMax)
        => max == 0 ? 0 : (uint)Math.Ceiling((double)value / max * nativeMax);

    private sealed class Vitals(uint maxHp, uint maxMp)
    {
        public uint MaxHp { get; } = maxHp;
        public uint MaxMp { get; } = maxMp;
        public uint Hp { get; set; } = maxHp;
        public uint Mp { get; set; } = maxMp;
        public Dictionary<ushort, uint> Shields { get; } = [];
        public Dictionary<uint, float> Cooldowns { get; } = [];
        public bool Landscape { get; set; }
        public uint ShieldTotal => (uint)Shields.Values.Sum(s => (long)s);
    }

    private sealed class Add(SimEnemy enemy, uint maxHp)
    {
        public SimEnemy Enemy { get; } = enemy;
        public uint MaxHp { get; } = maxHp;
        public uint Hp { get; set; } = maxHp;
        public bool Invulnerable { get; set; }
        public bool ShowImmuneHits { get; init; }
        public uint HpFloor { get; init; }
    }

    // Enemy is the holder of a Target or SelfCircle DoT; a ground one sits at Origin on the caster. Stats: the source's as
    // it was placed, which a recast takes afresh.
    private sealed class PlacedDot(SimCharacter source, PlayerDot def, SimStatus status, SimEnemy? enemy, Placement origin, CombatStats stats)
    {
        public CombatStats Stats { get; } = stats;
        public SimCharacter Source { get; } = source;
        public PlayerDot Def { get; } = def;
        public SimStatus Status { get; } = status;
        public SimEnemy? Enemy { get; } = enemy;
        public SimCharacter Holder => Enemy ?? Source;
        public Placement Origin { get; } = origin;
        public float Remaining { get; set; } = def.Seconds;
    }

    private sealed class Wildfire(SimEnemy target, SimStatus status)
    {
        public SimEnemy Target { get; } = target;
        public SimStatus Status { get; } = status;
        public float Remaining { get; set; } = WildfireDuration;
        public uint Hits { get; set; }
    }

    private sealed class PendingClone(SimCharacter owner, SimEnemy target, uint actionId, int deaths, float delay = CloneDelay, bool area = false)
    {
        public SimCharacter Owner { get; } = owner;
        public SimEnemy Target { get; } = target;
        public uint ActionId { get; } = actionId;
        public int Deaths { get; } = deaths;
        public bool Area { get; } = area;
        public float Remaining { get; set; } = delay;
    }

    private sealed class Demi(DemiKind kind, int deaths)
    {
        public DemiKind Kind { get; } = kind;
        public int Deaths { get; } = deaths;
        public float Elapsed { get; set; }
        public float Next { get; set; } = kind.First;
        public SimEnemy? Target { get; set; }
        public bool Enkindled { get; set; }
    }

    private sealed class LivingShadow(SimEnemy target, int deaths)
    {
        public SimEnemy Target { get; } = target;
        public int Deaths { get; } = deaths;
        public float Elapsed { get; set; }
        public int Next { get; set; }
    }

    private sealed class PendingCast(DutyAction action, ulong targetId, Vector3 from, float remaining)
    {
        public DutyAction Action { get; } = action;
        public ulong TargetId { get; } = targetId;
        public Vector3 From { get; } = from;
        public float Remaining { get; set; } = remaining;
    }
}
