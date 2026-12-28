using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.UserActions;

// The server's ActionEffect for the player's own actions, which the sim firewall eats: replayed so
// the client plays the action landing (the hit on its target) and, for a linear combo step, carries
// the Type-0x1B marker that advances the client's own combo. Combo routes (Gnashing Fang etc.) use
// a separate system. Dedup of queued/re-entrant executions is UserActions' job, so OnAction only
// sees actual, once-per-execution calls.
internal sealed class ActionEffectHandler : IUserActionHandler
{
    private const int MaxTargets = 32;
    // Esuna's own ActionEffect carries the 0.6s lock the host's release gives every other seat's.
    private const float DispelAnimationLock = 0.6f;

    public bool RunsWhenDisabled => true;

    public void OnAction(PlayerAction action)
    {
        if (action.AwaitingHostEffect || action.ActionType != ActionType.Action
            || (!action.LocalEffectScheduled && !Natives.UserActions.Enabled && action.DamageHits is not { Count: > 0 } && action.Heals is not { Count: > 0 }
                && action.StatusGains is not { Count: > 0 } && action.Dispel is null)) return;
        Send(action, action.Combo ?? (Natives.UserActions.Enabled ? PlayerCombo.RoleOf(action.ActionId) : ComboRole.None));
    }

    internal static byte AttackTypeOf(ActionRow? row) => LimitBreakHandler.IsDamage(row) ? (byte)8
        : row?.AttackType is >= 1 and <= 6 ? (byte)row.AttackType : (byte)(row?.ActionCategory == 2 ? 5 : 1);

    // Listed after the hits; their EffectResults name them by that index.
    internal static List<PlayerHeal> Healed(IEnumerable<PlayerHeal>? heals, int listed)
        => heals?.Where(heal => heal.Target.Exists && Natives.BattleCharas.IsInCharacterManager(heal.Target.EntityId))
            .Take(Math.Max(0, MaxTargets - listed)).ToList() ?? [];

    // The heal, then the shield or regen it left or the shield refused, then a critical's own shield, as the 7.58 replays
    // list them.
    internal static ActionEffectTarget HealTarget(PlayerHeal heal)
    {
        List<ActionEffectEntry> entries = [ActionEffectEntry.Heal(heal.Amount, critical: heal.Critical)];
        if (heal.StatusId != 0)
            entries.Add(heal.StatusRefused ? ActionEffectEntry.StatusNoEffect(heal.StatusId) : ActionEffectEntry.StatusGain(heal.StatusId));
        if (heal.CriticalStatusId != 0) entries.Add(ActionEffectEntry.StatusGain(heal.CriticalStatusId));
        return new(heal.Target.GameObjectId, entries);
    }

    // Listed after the hits and heals; the ledger sends each one's Full EffectResult later.
    internal static List<PlayerStatusGain> Gained(IEnumerable<PlayerStatusGain>? gains, int listed)
        => gains?.Where(gain => gain.Target.Exists && Natives.BattleCharas.IsInCharacterManager(gain.Target.EntityId))
            .Take(Math.Max(0, MaxTargets - listed)).ToList() ?? [];

    internal static ActionEffectTarget GainTarget(PlayerStatusGain gain) => new(gain.Target.GameObjectId, [gain.Entry]);

    // Esuna's only target, at index 0: what it takes or nothing, then its marker.
    internal static PlayerDispel? Listed(PlayerDispel? dispel)
        => dispel is { Target.Exists: true } && Natives.BattleCharas.IsInCharacterManager(dispel.Target.EntityId) ? dispel : null;

    internal static ActionEffectTarget DispelTarget(PlayerDispel dispel, ActionEffectEntry marker) => new(dispel.Target.GameObjectId,
        [dispel.StatusId == 0 ? ActionEffectEntry.NoEffect() : ActionEffectEntry.StatusLoss(dispel.StatusId), marker]);

    internal static void Send(PlayerAction action, ComboRole role)
    {
        var player = Natives.BattleCharas.LocalPlayer;
        if (!player.Exists) return;

        var actionId = action.ActionId;
        var row = Natives.Data.Action(actionId);
        var hits = action.DamageHits?.Where(hit => hit.Target.Exists && Natives.BattleCharas.IsInCharacterManager(hit.Target.EntityId))
            .Take(MaxTargets).ToList() ?? [];
        var target = (uint)action.TargetId is not (0 or 0xE0000000) && Natives.BattleCharas.IsInCharacterManager((uint)action.TargetId)
            ? new GameObjectId { ObjectId = (uint)action.TargetId, Type = (byte)(action.TargetId >> 32) }
            : hits.Count > 0 ? hits[0].Target.GameObjectId : player.GameObjectId;
        if (action.CasterEntry is not null) target = player.GameObjectId;
        var isGroundAction = row is { TargetArea: true } && action.GroundTarget.HasValue;
        var marker = ActionEffectEntry.ActionMarker(actionId, role == ComboRole.Continuation);
        var attackType = AttackTypeOf(row);
        var targets = hits.Select((hit, index) =>
        {
            var damage = ActionEffectEntry.Damage(hit.Amount, attackType, hit.HitFlags);
            ActionEffectEntry[] dealt = hit.SourceHeal > 0 ? [damage, ActionEffectEntry.Heal(hit.SourceHeal, atSource: true)] : [damage];
            return new ActionEffectTarget(hit.Target.GameObjectId, index == 0 && role != ComboRole.None ? [.. dealt, marker] : dealt);
        }).ToList();
        var heals = Healed(action.Heals, targets.Count);
        targets.AddRange(heals.Select(HealTarget));
        var gains = Gained(action.StatusGains, targets.Count);
        targets.AddRange(gains.Select(GainTarget));
        var dispel = Listed(action.Dispel);
        if (dispel is not null) targets.Add(DispelTarget(dispel, marker));
        if (action.RaiseTarget is { Exists: true } raised && Natives.BattleCharas.IsInCharacterManager(raised.EntityId))
            targets.Add(new ActionEffectTarget(raised.GameObjectId, [ActionEffectEntry.RaiseOffer()]));
        else if (targets.Count == 0)
            targets.Add(new ActionEffectTarget(target, action.CasterEntry is { } entry ? [entry] : role == ComboRole.None ? null : [marker]));

        var sequence = player.ReceiveActionEffect(new ActionEffectData(
            actionId, ActionType.Action, action.Dispel is null ? 0f : DispelAnimationLock, (ushort)actionId, 0, 0, player.Rotation,
            isGroundAction ? action.GroundTarget!.Value : player.Position,
            AnimationTarget: isGroundAction ? null : target, Targets: targets, SourceSequence: action.SourceSequence.GetValueOrDefault()));
        if (sequence == 0) return;
        if (dispel is not null) dispel.Sequence = sequence;
        for (var i = 0; i < gains.Count; i++) (gains[i].Sequence, gains[i].Index) = (sequence, (byte)(hits.Count + heals.Count + i));
        var atSource = hits.FindIndex(hit => hit.SourceHeal > 0);
        if (action.CasterHealthAfter is { } casterHealth)
            player.ReceiveEffectResult(sequence, (byte)Math.Max(atSource, 0), casterHealth, atSource < 0 ? 0 : hits[atSource].Target.EntityId);
        if (action.RaiseTarget is { Exists: true } offerTarget && targets[0].Id == offerTarget.GameObjectId)
            offerTarget.ReceiveEffectResult(sequence, 0, 0);
        for (var i = 0; i < hits.Count; i++)
            hits[i].Target.ReceiveEffectResult(sequence, (byte)i, hits[i].HealthAfter);
        for (var i = 0; i < heals.Count; i++)
            heals[i].Target.ReceiveEffectResult(sequence, (byte)(hits.Count + i), heals[i].HealthAfter);
    }
}
