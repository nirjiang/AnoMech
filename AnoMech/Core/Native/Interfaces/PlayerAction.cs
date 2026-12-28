using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.UserActions;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Core.Native.Interfaces;

// A step of the player's own action: a cast bar starting (CastSeconds long), then resolving or
// interrupted; an instant action only resolves. TargetId is the GameObjectId it was aimed at.
public sealed record PlayerAction(PlayerActionStep Step, ActionType ActionType, uint ActionId, ulong TargetId,
    float CastSeconds = 0f, Vector3? GroundTarget = null)
{
    internal ushort? SourceSequence { get; init; }
    internal ComboRole? Combo { get; init; }
    internal bool AwaitingHostEffect { get; set; }
    internal bool LocalEffectScheduled { get; init; }
    internal List<PlayerDamageHit>? DamageHits { get; private set; }
    internal IBattleCharaProxy? RaiseTarget { get; set; }
    internal List<PlayerHeal>? Heals { get; private set; }
    // The caster's own effect and optional HP confirmation, set by the ledger on an accepted press. With a hit's
    // SourceHeal the confirmation names that hit's target and index.
    internal ActionEffectEntry? CasterEntry { get; set; }
    internal uint? CasterHealthAfter { get; set; }
    internal PlayerDispel? Dispel { get; set; }
    internal List<PlayerStatusGain>? StatusGains { get; private set; }
    // Set by the ledger on a press it took whose own effects wait for it (DutyCombat.AwaitsAcceptance).
    internal bool Accepted { get; set; }

    internal void RecordDamage(PlayerDamageHit hit) => (DamageHits ??= []).Add(hit);
    internal void RecordHeal(PlayerHeal heal) => (Heals ??= []).Add(heal);
    internal void RecordStatusGain(PlayerStatusGain gain) => (StatusGains ??= []).Add(gain);
}

// A status the ledger gave one of the action's targets, listed as that target's only entry. Sequence and Index: the
// release's global sequence and the target's index in it, set by whoever sent it, which the delayed Full EffectResult names.
internal sealed record PlayerStatusGain(IBattleCharaProxy Target, ActionEffectEntry Entry)
{
    internal uint Sequence { get; set; }
    internal byte Index { get; set; }
}

// SourceHeal: what the hit heals its caster at source, listed on this target's entry. Lost: the HP the target lost when
// that is not the Amount listed, as on an enemy held at its HP floor.
internal readonly record struct PlayerDamageHit(IBattleCharaProxy Target, uint Amount, uint HealthAfter, byte HitFlags = 0, uint SourceHeal = 0,
    uint? Lost = null);

// Esuna's one target. StatusId: what it lists as taken, 0 for none. Sequence: the release's global sequence, set by
// whoever sent it, which the delayed Full EffectResult names.
internal sealed record PlayerDispel(IBattleCharaProxy Target, ushort StatusId)
{
    internal uint Sequence { get; set; }
}

// StatusId: the shield or regen the heal left, 0 for none; StatusRefused: that shield didn't take. CriticalStatusId: the
// shield only a critical heal adds, 0 for none.
internal readonly record struct PlayerHeal(IBattleCharaProxy Target, uint Amount, ushort StatusId, uint HealthAfter, bool Critical = false,
    ushort CriticalStatusId = 0, bool StatusRefused = false);

public enum PlayerActionStep
{
    CastStarted,
    Resolved,
    Interrupted,
}
