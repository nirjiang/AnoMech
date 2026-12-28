using System;
using System.Collections.Generic;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.EnemyActions;

// One resolve of one cast, shared by its effects in list order. What it decides for each target
// becomes that target's entries in the ActionEffect.
public sealed class EnemyActionContext
{
    // Never removed from, so it enumerates in insertion order.
    private readonly Dictionary<SimCharacter, TargetOutcome> outcomes = [];
    private readonly List<(SimStatus Status, float RevealAt)> hiddenStatuses = [];
    private readonly List<(SimCharacter, ushort)> impactRemovals = [];
    private readonly List<(SimCharacter, uint)> numericHits = [];
    private readonly List<System.Action> beforeRelease = [];

    // Surecast, Arm's Length, Inner Strength.
    internal static readonly ushort[] KnockbackImmunityStatuses = [160, 1209, 2663];

    internal EnemyActionContext(EnemyAction action, SimCharacter caster, SimCharacter? target, Placement origin, SimParty party, float releaseDelay)
    {
        this.releaseDelay = releaseDelay;
        Action = action;
        Caster = caster;
        Target = target;
        Origin = origin;
        Party = party;
    }

    // From this resolve to the ActionEffect: a cast's CastSpec.ActionEffectOffset, 0 for an instant action.
    private readonly float releaseDelay;

    public EnemyAction Action { get; }
    // An enemy, or a party member using an action through SimParty.Act.
    public SimCharacter Caster { get; }
    public SimCharacter? Target { get; }
    public Placement Origin { get; }
    public SimParty Party { get; }
    // Everyone the area caught, nearest to Origin first.
    public IReadOnlyList<SimCharacter> Hits { get; internal set; } = [];

    // The NPCs the area caught, the caster aside; effects reach them only through OnNpcs.
    public IReadOnlyList<SimEnemy> NpcHits { get; internal set; } = [];

    // Set for a run that opted in to numeric combat.
    internal DutyCombat? Combat { get; init; }

    // Priced at this snapshot; taken from HP at TimingSpec.DamageDelay, so what lands between counts.
    internal void AddNumericHit(SimCharacter who, uint amount) => numericHits.Add((who, amount));

    internal IReadOnlyList<(SimCharacter Who, uint Amount)> NumericHits => numericHits;

    // Run just before this cast's ActionEffect goes out, and never if it is dropped first.
    internal void BeforeRelease(System.Action run) => beforeRelease.Add(run);

    internal IReadOnlyList<System.Action> BeforeReleaseRuns => beforeRelease;

    // Decided now; the character dies to this action after TimingSpec.DamageDelay. The first kill wins.
    public void Kill(SimCharacter who, string? explanation = null)
    {
        var outcome = Outcome(who);
        if (outcome.Killed) return;
        outcome.Killed = true;
        outcome.Explanation = explanation;
    }

    public bool IsKilled(SimCharacter who) => outcomes.TryGetValue(who, out var outcome) && outcome.Killed;

    // Sent with the ActionEffect; the ledger takes it with the EffectResult at TimingSpec.DamageDelay.
    internal void SetHp(SimCharacter who, uint hp) => Outcome(who).SetHp = hp;

    // The largest hit is the one shown.
    public void ShowDamage(SimCharacter who, uint amount, DamageKind kind)
    {
        var outcome = Outcome(who);
        if (outcome.Damage is not { } shown || amount > shown.Amount) outcome.Damage = (amount, kind);
    }

    // Decided now; moves the character after `delay` (null = TimingSpec.DamageDelay), unless it died
    // meanwhile. knockbackRow goes into the ActionEffect; null for a push with no Knockback sheet
    // row. The first push wins. Unless ignoresKbi, a knockback immunity status stops it.
    public void Knockback(SimCharacter who, float distance, float speed, float? delay = null, uint? knockbackRow = null, bool ignoresKbi = true)
    {
        if (!ignoresKbi && Array.Exists(KnockbackImmunityStatuses, who.HasStatus)) return;
        var row = knockbackRow is { } id ? Natives.Data.Knockback(id) : null;
        var from = row switch
        {
            { AwayFromTarget: true } when Target is not null => Target.Position,
            // Pushed along the caster's facing: away from a point right behind the pushed one.
            { Direction: 3 } => who.Position - new System.Numerics.Vector3(System.MathF.Sin(Caster.Rotation), 0f, System.MathF.Cos(Caster.Rotation)),
            _ => Caster.Position,
        };
        Outcome(who).Push ??= new Push(from, distance, speed, delay, knockbackRow);
    }

    // In toward the caster by an Attract row after TimingSpec.DamageDelay, unless the character
    // died meanwhile; the row goes into the ActionEffect.
    public void Attract(SimCharacter who, AttractRow row) => Outcome(who).Attract ??= row;

    // Shown as a dodge, for one who escaped the action, e.g. by facing a gaze correctly.
    public void Dodge(SimCharacter who) => Outcome(who).Dodged = true;

    // Listed in the ActionEffect with the action's marker alone: no damage, status or EffectResult.
    public void Mark(SimCharacter who) => Outcome(who).Marked = true;

    // Applied now, so effects after this one see it, and shown to the client, from the caster, with
    // the ActionEffect. delayToEffectResult: shown only with the EffectResult at TimingSpec.DamageDelay.
    // Either way the full duration runs from when it shows. entryParam and entryParam2 go in the ActionEffect's
    // gain entry as its Param0 and Param2. confirmByFull: a Full EffectResult at TimingSpec.StatusConfirmDelays
    // writes it to the slot the status list shows it in.
    public void AddStatus(SimCharacter who, ushort statusId, float duration = 0f, int stacks = 1, bool delayToEffectResult = false,
        byte entryParam = 0, byte entryParam2 = 0, bool confirmByFull = false)
    {
        var revealAt = delayToEffectResult ? MathF.Max(Action.Timing.DamageDelay, releaseDelay) : releaseDelay;
        var delay = duration > 0f ? revealAt : 0f;
        if (who.AddStatus(statusId, duration + delay, stacks, overrideStacks: false, sourceObject: default, broadcastAddEvent: false, hidden: revealAt > 0f,
                appliedBy: (Action, Caster)) is not { Slot: >= 0 } status) return;
        status.ShownAsFrom(Caster);
        Outcome(who).StatusGains.Add((statusId, entryParam, entryParam2));
        if (confirmByFull) Outcome(who).FullConfirm = (status, status.Applications);
        if (status.Hidden) hiddenStatuses.Add((status, revealAt));
    }

    // Taken off at TimingSpec.DamageDelay, unless the character died meanwhile.
    public void RemoveStatusAtImpact(SimCharacter who, ushort statusId) => impactRemovals.Add((who, statusId));

    internal IReadOnlyCollection<TargetOutcome> Outcomes => outcomes.Values;
    internal IReadOnlyList<(SimStatus Status, float RevealAt)> HiddenStatuses => hiddenStatuses;
    internal IReadOnlyList<(SimCharacter Who, ushort StatusId)> ImpactRemovals => impactRemovals;

    private TargetOutcome Outcome(SimCharacter who)
    {
        if (outcomes.TryGetValue(who, out var outcome)) return outcome;
        outcome = new TargetOutcome(who);
        outcomes.Add(who, outcome);
        return outcome;
    }

    internal sealed class TargetOutcome(SimCharacter target)
    {
        public SimCharacter Target { get; } = target;
        public (uint Amount, DamageKind Kind)? Damage { get; set; }
        public uint? SetHp { get; set; }
        public bool Killed { get; set; }
        public bool Dodged { get; set; }
        public bool Marked { get; set; }
        public string? Explanation { get; set; }
        public Push? Push { get; set; }
        public AttractRow? Attract { get; set; }
        public List<(ushort StatusId, byte EntryParam, byte EntryParam2)> StatusGains { get; } = [];
        public (SimStatus Status, uint Applications)? FullConfirm { get; set; }
    }

    internal sealed record Push(System.Numerics.Vector3 From, float Distance, float Speed, float? Delay, uint? KnockbackRow);
}
