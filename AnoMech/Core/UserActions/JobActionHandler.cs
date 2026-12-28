using System;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Core.UserActions;

// Applies a player action's client-side effects from the JobActions table: first clears
// any statuses the action ends (StatusClearedOnAction), then applies its effects — gauge
// writes and status grants, gated by Combo(...) / Random(...) wrappers. Replaces the old
// resource-generation and Continuation handlers. MUST run before ActionEffectHandler: combo-gated
// effects read the PRE-advance combo state, which ActionEffectHandler advances.
internal sealed class JobActionHandler : IUserActionHandler
{
    private readonly Random rng = new();

    // ApplyEffects decides which actions resolve with the module off.
    public bool RunsWhenDisabled => true;

    public void OnAction(PlayerAction action)
    {
        if (!AwaitsTheLedger(action)) OnAction(action.ActionType, action.ActionId, action.TargetId);
    }

    // In a duty Starry Muse spends its Landscape and grants its own statuses only once the ledger accepts it: a press the
    // local ledger accepted carries its 3685; a peer's waits for the host's answer (MultiplayerManager.OnStarryMuseAnswered).
    // A Summoner's demi or elemental summon likewise changes its gauge and statuses: the local ledger marks the press it took,
    // and none is taken in a duty whose ledger has ended.
    internal static bool AwaitsTheLedger(PlayerAction action) => action.ActionType == ActionType.Action
        && (action.ActionId == DutyActions.StarryMuse || DutyCombat.AwaitsAcceptance(action.ActionId))
        && Plugin.Game is { } game && (LimitBreakHandler.SettledByDuty(game)
            || action.ActionId != DutyActions.StarryMuse && game.ActiveScenario is IDutyScenario) && (action.AwaitingHostEffect
            || (action.ActionId == DutyActions.StarryMuse
                ? action.StatusGains?.Exists(gain => gain.Entry is { Type: 0x0E, Value: DutyActions.StarryMuseStatus }) != true
                : !action.Accepted));

    public void OnAction(ActionType actionType, uint actionId, ulong targetId)
    {
        if (actionType != ActionType.Action) return;
        if (Plugin.Game is not { Player: { } player } game) return;
        var settledByDuty = LimitBreakHandler.SettledByDuty(game);
        if (settledByDuty && (LimitBreakHandler.IsLimitBreak(actionId)
            || actionId is DutyActions.Eukrasia or DutyActions.Superbolide or DutyActions.LivingDead or DutyActions.Recitation)) return;

        // In a duty the ledger spends Eukrasia and Recitation, and spends and grants the statuses its hits
        // read, only on a press it accepts.
        Func<ushort, bool>? settled = settledByDuty ? DutyCombat.SettlesStatus : null;
        if (Natives.UserActions.Enabled)
        {
            var free = JobActions.IsFree(player, actionId);
            // Clear first so a line action can re-grant after its own weaponskill clear.
            JobActions.ClearStatuses(player, actionId, settled);
            if (!free) JobActions.ApplyCost(actionId);   // generic spender pass (sheet PrimaryCost)
        }

        JobActions.ApplyEffects(player, actionId, targetId, rng, settled);
    }
}
