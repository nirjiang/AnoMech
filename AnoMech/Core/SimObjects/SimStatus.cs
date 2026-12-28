using System;
using AnoMech.Core.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.SimObjects;

public sealed class SimStatus : ISimObject
{
    private readonly SimCharacter target;
    private float duration;
    private float elapsed;

    public ushort StatusId { get; }
    public GameObjectId SourceObject { get; }

    // Who the client is told applied it; unlike SourceObject, not part of the status's identity.
    internal GameObjectId? ShownSource { get; set; }
    public bool IsActive { get; private set; }
    public ushort Stacks { get; private set; }

    // The StatusManager slot the client shows it in; -1 for a status the client never sees.
    internal int Slot { get; }

    // In effect for the sim but left out of the status list until Reveal, like a status the server
    // only shows the client with the action's EffectResult.
    internal bool Hidden { get; private set; }

    // Stops movement while active, for a status whose sheet row sets no Lock* flag.
    internal bool RootsMovement { get; set; }

    // Outlives its holder's death, as the 7.58 replays keep a Dancer's partner statuses; a despawn or the run's end still ends it.
    internal bool KeptOnDeath { get; set; }

    // How many times it was applied again in place: a refresh is not the application an earlier removal named.
    internal uint Applications { get; private set; }

    // 0 = permanent until removed.
    public float RemainingTime => duration > 0f ? Math.Max(0f, duration - elapsed) : 0f;

    internal SimStatus(SimCharacter target, ushort statusId, float duration, ushort stacks, GameObjectId sourceObject, int slot, bool hidden)
    {
        this.target = target;
        this.duration = duration;
        StatusId = statusId;
        SourceObject = sourceObject;
        IsActive = true;
        Stacks = stacks;
        Slot = slot;
        Hidden = hidden;
    }

    // Shows `applier` as the status's source, e.g. a boss's own transformation.
    public SimStatus ShownAsFrom(SimCharacter applier)
    {
        ShownSource = applier.GameObjectId;
        return this;
    }

    internal void Reveal()
    {
        if (!Hidden) return;
        Hidden = false;
        if (IsActive && Slot >= 0) target.StatusListChanged();
    }

    public void Reapply(float duration, int stacks)
    {
        if (duration > 0f)
        {
            this.duration = duration;
            elapsed = 0f;
        }
        // Negative stacks decrement; clamp to 0 (callers handle removal at 0).
        Stacks = (ushort)Math.Max(0, Stacks + stacks);
        Applications++;
    }

    public void Tick(float deltaSeconds)
    {
        if (!IsActive || duration <= 0f) return;
        elapsed += deltaSeconds;
        if (elapsed >= duration) End(StatusLossReason.Expired);
    }

    public void Despawn() => End(StatusLossReason.Removed);

    // A null reason raises nothing: the character itself is going away, or leaving the run. loseEffect false: a
    // result that clears the slot itself shows the loss, as Esuna's Full EffectResult does.
    internal void End(StatusLossReason? reason, bool loseEffect = true)
    {
        if (!IsActive) return;
        IsActive = false;
        if (Slot >= 0 && !Hidden)
        {
            target.StatusListChanged();
            if (loseEffect) target.ActorControl.LoseEffect(StatusId, Stacks, SourceObject);
        }
        if (reason is { } why) target.SimEvents?.Raise(new StatusLost(target, StatusId, Stacks, why));
    }
}
