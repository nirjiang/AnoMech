using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    // ---- A player's own actions ---------------------------------------------

    // Retail's lock for most actions. The seat's character moves by its player's poses, which
    // that player's own lock already holds back.
    private const float ActionAnimationLock = 0.6f;
    private const uint NoTargetId = 0xE0000000;

    private readonly PeerActionGate actionGate = new();
    private long hostRunId;
    private long peerRunId;
    private uint pressSeq, openPress, openPressAction;
    private (uint Actor, uint Generation) openPressTarget;
    // Our own Starry Muses, and demi and elemental summons, the host is yet to answer, oldest first and a few at most: each
    // one's sequence, action and target (JobActionHandler.AwaitsTheLedger).
    private const int MaxAwaitedMuses = 4;
    private readonly List<(ushort Sequence, uint ActionId, ulong Target)> awaitedMuses = [];

    // The ledger holds no recast for a direct hit or a swing, so a seat's settled presses are held to
    // the least a player can make: a swing's weapon delay and an action's animation lock, with slack.
    private const float MinSwingSeconds = 1.5f, MinPressSeconds = 0.4f;
    private const float MaxActedLagSeconds = 1f, MaxActedLeadSeconds = 3f;
    private readonly Dictionary<(PartyRole Seat, bool Swing), float> settledAt = [];

    private void BeginHostActionRun()
    {
        hostRunId = Random.Shared.NextInt64(1, long.MaxValue);
        actionGate.BeginRun(hostRunId);
        settledAt.Clear();
    }

    private bool Paced(PartyRole seat, uint actionId, float pressClock)
    {
        var swing = AutoAttackHandler.IsAutoAttack(actionId);
        if (settledAt.TryGetValue((seat, swing), out var last) && pressClock - last < (swing ? MinSwingSeconds : MinPressSeconds))
        {
            DiagnosticLog.Warn($"[Multiplayer] Host: {seat}'s action {actionId} came too soon after its last to be settled.");
            return false;
        }
        settledAt[(seat, swing)] = pressClock;
        return true;
    }

    private void BeginPeerActionRun(long runId)
    {
        peerRunId = runId;
        peerRaiseOffer = null;
        raiseResponseSent = null;
        pressSeq = openPress = openPressAction = 0;
        openPressTarget = default;
        awaitedMuses.Clear();
    }

    // The host's answer to one of our awaited Starry Muses, once: our own seat's Starry Muse released to us under its
    // sequence. Its 3685 on our own seat is the ledger's acceptance, and only then does the press spend the Landscape and
    // grant its own statuses. A summon the host refused is answered alone, and changes nothing.
    private void OnStarryMuseAnswered(GamePacket packet)
    {
        if (MyClaimedRole is not { } seat || packet is not EffectPacket { ReleasedToSeat: true, ActionType: ActionType.Action } effect
            || effect.ShownBy != seat || effect.Actor != PacketActor.Seat(seat)) return;
        var awaited = awaitedMuses.FindIndex(muse => muse.Sequence == effect.SourceSequence && muse.ActionId == effect.ActionId);
        if (awaited < 0) return;
        var target = awaitedMuses[awaited].Target;
        awaitedMuses.RemoveAt(awaited);
        if (effect.ActionId != DutyActions.StarryMuse)
        {
            if (!effect.AnswerOnly) Natives.UserActions.ApplyAcceptedSummon(effect.ActionId, target);
            return;
        }
        if (effect.Targets?.Exists(answered => answered.Target == effect.Actor
                && answered.Effects?.Exists(entry => entry is { Type: 0x0E, Value: DutyActions.StarryMuseStatus }) == true) != true) return;
        Natives.UserActions.ApplyAcceptedStarryMuse(target);
    }

    // A cast's start and its end are one press; every other step is a press of its own, which
    // leaves a cast under way (an auto-attack or oGCD during its bar) as it is.
    private uint PressOf(PlayerAction action, ref (uint Actor, uint Generation) target)
    {
        if (action.Step != PlayerActionStep.CastStarted && openPress != 0 && openPressAction == action.ActionId)
        {
            var press = openPress;
            target = openPressTarget;
            openPress = 0;
            openPressTarget = default;
            return press;
        }
        pressSeq++;
        if (action.Step == PlayerActionStep.CastStarted)
        {
            openPress = pressSeq;
            openPressAction = action.ActionId;
            openPressTarget = target;
        }
        return pressSeq;
    }

    // Every client's player shows its own actions itself (UserActions); the rest of the party sees
    // them on that player's seat, as the host shows them there.
    private void OnActed(PlayerAction action)
    {
        if (!running || restartAfterWipe || action.ActionType != ActionType.Action || MyClaimedRole is not { } seat) return;
        if (IsHost)
        {
            if (hostScenarioStarted && !action.LocalEffectScheduled)
                ShowAction(seat, action.Step, action.ActionId, ObjectIdOf(action.TargetId), action.CastSeconds);
        }
        else if (peerRunStarted && replay is { } r)
        {
            var actor = r.HostActorOfObject(action.TargetId);
            var target = (Actor: actor, Generation: r.NpcGeneration(actor));
            var press = PressOf(action, ref target);
            action.AwaitingHostEffect = action.Step == PlayerActionStep.Resolved && action.SourceSequence is > 0
                && Plugin.Game.ActiveScenario is IDutyScenario;
            if (action.AwaitingHostEffect && (action.ActionId == DutyActions.StarryMuse || DutyCombat.AwaitsAcceptance(action.ActionId)))
            {
                if (awaitedMuses.Count == MaxAwaitedMuses) awaitedMuses.RemoveAt(0);
                awaitedMuses.Add((action.SourceSequence!.Value, action.ActionId, action.TargetId));
            }
            var combo = action.AwaitingHostEffect && Natives.UserActions.Enabled ? action.Combo ?? PlayerCombo.RoleOf(action.ActionId) : ComboRole.None;
            _ = Send(new ActedMessage(MyPeerId, action.Step, action.ActionType, action.ActionId, target.Actor,
                action.CastSeconds, peerRunId, press, action.SourceSequence ?? 0, target.Generation, EventClockNow(),
                action.AwaitingHostEffect, (byte)combo, action.GroundTarget?.X, action.GroundTarget?.Y, action.GroundTarget?.Z));
        }
    }

    // Its own seat only, a player's action only, from a living seat, in this run, once.
    private void OnPeerActed(ActedMessage acted)
    {
        if (Session.RoleOf(acted.PeerId) is not { } seat || !running || !hostScenarioStarted || restartAfterWipe) return;
        if (!Enum.IsDefined(acted.Step) || acted.ActionType != ActionType.Action) return;
        var wantsAnswer = acted is { Step: PlayerActionStep.Resolved, WaitsForEffect: true, SourceSeq: > 0 }
            && acted.RunId == hostRunId && Plugin.Game.ActiveScenario is IDutyScenario;
        var seatJob = Plugin.Game.ActiveScenario is IDutyScenario ? (JobId)Session.JobOf(acted.PeerId) : (JobId?)null;
        if (!SimAssets.AllowAction(acted.ActionId, "a player's action", seatJob))
        {
            if (wantsAnswer) ShowAction(seat, PlayerActionStep.Resolved, acted.ActionId, null, 0f, sourceSequence: acted.SourceSeq, answerOnly: true);
            return;
        }
        var target = HostObjectOf(acted.Target, acted.TargetGeneration);
        var member = Plugin.Game.World.Party.Get(seat);
        var actionable = member is { ActionsLocked: false } && member.IsAlive();
        if (Plugin.Game.ActiveScenario is IDutyScenario && member is SimNetworkPuppet puppet
            && Session.JobOf(acted.PeerId) != puppet.ClassJob) actionable = false;
        var step = acted.Step;
        var targetKnown = acted.Target == PacketActor.None || target != null;
        // If the target despawned during a cast, close the open cast without releasing the hit.
        if (step == PlayerActionStep.Resolved && !targetKnown && actionGate.IsOpenCast(acted.PeerId, acted.RunId, acted.PressSeq))
            step = PlayerActionStep.Interrupted;
        var verdict = actionGate.Check(acted.PeerId, acted.RunId, acted.PressSeq, step, acted.ActionId,
            actionable, targetKnown || step == PlayerActionStep.Interrupted);
        if (verdict != ActionVerdict.Accept)
        {
            DiagnosticLog.Warn($"[Multiplayer] Host: dropped {Session.NameOf(acted.PeerId)}'s action {acted.ActionId} ({acted.Step}, press #{acted.PressSeq}): {verdict}.");
            if (wantsAnswer && verdict is ActionVerdict.NotActionable or ActionVerdict.UnknownTarget)
                ShowAction(seat, PlayerActionStep.Resolved, acted.ActionId, target, 0f, sourceSequence: acted.SourceSeq, answerOnly: true);
            return;
        }
        // Named, even for a swing's none, so the ledger shows a hit as it does a local player's: its effect and confirmation before a death.
        var row = Natives.Data.Action(acted.ActionId);
        var ground = row is { TargetArea: true } ? NetGuard.TryPosition(acted.GroundX, acted.GroundY, acted.GroundZ) : null;
        var press = new PlayerAction(step, acted.ActionType, acted.ActionId, target is { } hit ? (ulong)hit : 0,
            NetGuard.Clamp(acted.CastSeconds, 0f, NetGuard.MaxPlayerCastSeconds), ground) { SourceSequence = acted.SourceSeq };
        // A reconnect can deliver old inputs in a burst. The ledger uses today's position,
        // so a press outside the clock window can close the cast but cannot land damage.
        var combat = Plugin.Game.World.Combat;
        var expired = false;
        if (press.Step == PlayerActionStep.CastStarted && combat is not null && member is not null
            && LimitBreakHandler.IsLimitBreak(acted.ActionId) && DutyCombat.JobOf(member) is { } castJob
            && LimitBreakHandler.ActionId((uint)castJob, Plugin.Game.World.Party.LimitBreak.FilledBars) == acted.ActionId)
            LimitBreakHandler.StartCast(Plugin.Game.World.Party, member, acted.ActionId);
        if (press.Step == PlayerActionStep.Resolved && member != null && combat is not null)
        {
            var now = EventClockNow();
            if (acted.PressClock is { } clock && float.IsFinite(clock) && clock >= now - MaxActedLagSeconds && clock <= now + MaxActedLeadSeconds)
            {
                if (Paced(seat, acted.ActionId, clock)) combat.OnSeatActed(member, press);
            }
            else
            {
                expired = true;
                DiagnosticLog.Warn($"[Multiplayer] Host: ignored damage from {seat}'s action {acted.ActionId} outside its run clock window.");
            }
        }
        // A summon the ledger didn't take, or no ledger took once the duty's own ended, answers its owner alone, which changes none
        // of its gauge.
        if (wantsAnswer && press.Step == PlayerActionStep.Resolved && DutyCombat.AwaitsAcceptance(press.ActionId) && !press.Accepted)
        {
            ShowAction(seat, PlayerActionStep.Resolved, acted.ActionId, target, 0f, sourceSequence: acted.SourceSeq, answerOnly: true);
            return;
        }
        var combo = wantsAnswer && !expired && acted.Combo <= (byte)ComboRole.Continuation ? (ComboRole)acted.Combo : ComboRole.None;
        ShowAction(seat, press.Step, press.ActionId, target, press.CastSeconds, press.DamageHits, press.SourceSequence ?? 0,
            answerOwner: wantsAnswer && press.Step == PlayerActionStep.Resolved, combo: combo, ground: press.GroundTarget, raiseTarget: press.RaiseTarget,
            heals: press.Heals, casterEntry: press.CasterEntry, casterHealthAfter: press.CasterHealthAfter, dispel: press.Dispel,
            gains: press.StatusGains);
        if (wantsAnswer && press.Step == PlayerActionStep.Interrupted)
            ShowAction(seat, PlayerActionStep.Resolved, acted.ActionId, null, 0f, sourceSequence: acted.SourceSeq, answerOnly: true);
        // The party has one gauge, the host's, which every client shows: a peer's own client only
        // emptied its copy.
        if (combat is null && press.Step == PlayerActionStep.Resolved && LimitBreakHandler.IsLimitBreak(acted.ActionId))
            Plugin.Game.World.Party.LimitBreak.Spend();
    }

    // As the server shows a seat's own action to the party: its cast bar, the cast's cancel, the
    // action. The seat's own client has shown it already (PacketRecorder.ShownBy).
    private void ShowAction(PartyRole seat, PlayerActionStep step, uint actionId, GameObjectId? target, float castSeconds,
        IReadOnlyList<PlayerDamageHit>? hits = null, ushort sourceSequence = 0, bool answerOwner = false,
        ComboRole combo = ComboRole.None, bool answerOnly = false, Vector3? ground = null, IBattleCharaProxy? raiseTarget = null,
        IReadOnlyList<PlayerHeal>? heals = null, ActionEffectEntry? casterEntry = null, uint? casterHealthAfter = null,
        PlayerDispel? dispel = null, IReadOnlyList<PlayerStatusGain>? gains = null)
    {
        if (recorder is not { } r || Plugin.Game.World.Party.Get(seat) is not { } member) return;
        var landed = step == PlayerActionStep.Resolved
            ? hits?.Where(hit => hit.Target.Exists && Natives.BattleCharas.IsInCharacterManager(hit.Target.EntityId)).ToList() ?? []
            : [];
        var healed = step == PlayerActionStep.Resolved ? ActionEffectHandler.Healed(heals, landed.Count) : [];
        var gained = step == PlayerActionStep.Resolved ? ActionEffectHandler.Gained(gains, landed.Count + healed.Count) : [];
        var dispelled = step == PlayerActionStep.Resolved ? ActionEffectHandler.Listed(dispel) : null;
        r.ShownBy(seat, () =>
        {
            switch (step)
            {
                case PlayerActionStep.CastStarted:
                    member.Casting.NativeCast(actionId, ActionType.Action, 0f, castSeconds, interruptible: true, targetId: target);
                    break;
                case PlayerActionStep.Resolved:
                    var at = casterEntry is not null ? member.GameObjectId : target ?? member.GameObjectId;
                    var animationLock = AutoAttackHandler.IsAutoAttack(actionId) ? AutoAttackHandler.SwingLock : ActionAnimationLock;
                    // What the ledger dealt goes out with the action itself, as for the host's own player.
                    var row = Natives.Data.Action(actionId);
                    var attackType = AutoAttackHandler.IsAutoAttack(actionId) && DutyCombat.JobOf(member) is { } job
                        ? AutoAttackHandler.AttackTypeOf(job)
                        : ActionEffectHandler.AttackTypeOf(row);
                    var marker = ActionEffectEntry.ActionMarker(actionId, combo == ComboRole.Continuation);
                    var targets = landed.Select((hit, i) =>
                    {
                        var damage = ActionEffectEntry.Damage(hit.Amount, attackType, hit.HitFlags);
                        ActionEffectEntry[] dealt = hit.SourceHeal > 0 ? [damage, ActionEffectEntry.Heal(hit.SourceHeal, atSource: true)] : [damage];
                        return new ActionEffectTarget(hit.Target.GameObjectId, i == 0 && combo != ComboRole.None ? [.. dealt, marker] : dealt);
                    }).ToList();
                    targets.AddRange(healed.Select(ActionEffectHandler.HealTarget));
                    targets.AddRange(gained.Select(ActionEffectHandler.GainTarget));
                    if (dispelled is not null) targets.Add(ActionEffectHandler.DispelTarget(dispelled, marker));
                    if (raiseTarget is { Exists: true } raised && Natives.BattleCharas.IsInCharacterManager(raised.EntityId))
                        targets.Add(new ActionEffectTarget(raised.GameObjectId, [ActionEffectEntry.RaiseOffer()]));
                    else if (targets.Count == 0)
                        targets.Add(new ActionEffectTarget(at, casterEntry is { } entry ? [entry] : combo == ComboRole.None ? null : [marker]));
                    var sequence = member.Casting.NativeActionEffect(actionId, animationLock, (ushort)actionId, 0, ActionType.Action, 0,
                        position: ground, animationTargetId: ground.HasValue ? null : at, targets: targets,
                        sourceSequence: sourceSequence);
                    if (sequence == 0) break;
                    if (dispelled is not null) dispelled.Sequence = sequence;
                    for (var i = 0; i < gained.Count; i++) (gained[i].Sequence, gained[i].Index) = (sequence, (byte)(landed.Count + healed.Count + i));
                    var atSource = landed.FindIndex(hit => hit.SourceHeal > 0);
                    if (casterHealthAfter is { } casterHealth)
                        member.Proxy?.ReceiveEffectResult(sequence, (byte)Math.Max(atSource, 0), casterHealth,
                            atSource < 0 ? 0 : landed[atSource].Target.EntityId);
                    if (raiseTarget is { Exists: true } offerTarget && targets[0].Id == offerTarget.GameObjectId)
                        offerTarget.ReceiveEffectResult(sequence, 0, 0);
                    for (var i = 0; i < landed.Count; i++)
                        landed[i].Target.ReceiveEffectResult(sequence, (byte)i, landed[i].HealthAfter);
                    for (var i = 0; i < healed.Count; i++)
                        healed[i].Target.ReceiveEffectResult(sequence, (byte)(landed.Count + i), healed[i].HealthAfter);
                    break;
                case PlayerActionStep.Interrupted:
                    member.Casting.Cancel(CastCancelReason.Silent);
                    break;
            }
        }, releaseToSeat: answerOwner || answerOnly || landed.Count > 0 || healed.Count > 0 || gained.Count > 0 || dispelled is not null, replyOnly: answerOnly);
    }

    // A peer's target, named as the host's packets name actors.
    private GameObjectId? HostObjectOf(uint actor, uint generation)
    {
        if (PacketActor.IsSeat(actor, out var role)) return Plugin.Game.World.Party.Get(role)?.GameObjectId;
        if (!MatchesNpcGeneration(actor, generation)) return null;
        return Plugin.Game.World.Children.OfType<SimEnemy>().FirstOrDefault(e => e.EntityId == actor)?.GameObjectId;
    }

    private bool MatchesNpcGeneration(uint actor, uint generation)
        => PacketActor.IsSpawned(actor) && generation != 0 && recorder?.NpcGeneration(actor) == generation;

    private static GameObjectId? ObjectIdOf(ulong id)
        => (uint)id is 0 or NoTargetId ? null : new GameObjectId { ObjectId = (uint)id, Type = (byte)(id >> 32) };
}
