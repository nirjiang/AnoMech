using System;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    private readonly long[] hostRaiseOffers = new long[Enum.GetValues<PartyRole>().Length];
    private RaiseOffer? peerRaiseOffer;
    private long? raiseResponseSent;

    internal RaiseOffer? LocalRaiseOffer()
    {
        var game = Plugin.Game;
        if (!game.World.Map.IsInInstance || game.Paused || game.Player is not { Dead: true } player) return null;
        if (game.Status is SessionStatus.Frozen or SessionStatus.Succeeded or SessionStatus.CompletedFailed or SessionStatus.CompletedWithMistake)
            return null;
        if (game.Mode != SessionMode.Peer) return game.World.Combat?.OfferFor(player);
        return PeerInRun && peerRunStarted && peerRaiseOffer is { } offer && raiseResponseSent != offer.Id ? offer : null;
    }

    internal void AnswerLocalRaise(long offerId, bool accept)
    {
        if (LocalRaiseOffer()?.Id != offerId || Plugin.Game.Player is not { } player) return;
        if (Plugin.Game.Mode != SessionMode.Peer)
        {
            Plugin.Game.World.Combat?.AnswerRaise(player, offerId, accept);
            return;
        }
        raiseResponseSent = offerId;
        // Use the existing, sender-checked player input stream so deployed relays can forward it.
        _ = Send(new ActedMessage(MyPeerId, PlayerActionStep.Resolved, ActionType.None, 0, PacketActor.None, 0f,
            peerRunId, Raise: new RaiseDecision(offerId, accept)));
    }

    private void SendRaiseOffers()
    {
        var party = Plugin.Game.World.Party;
        var combat = Plugin.Game.World.Combat;
        foreach (var role in Session.ClaimedBy.Keys)
        {
            if (party.Get(role) is not SimNetworkPuppet target) continue;
            var offer = combat?.OfferFor(target);
            var id = offer?.Id ?? 0;
            if (hostRaiseOffers[(int)role] == id) continue;
            hostRaiseOffers[(int)role] = id;
            _ = Send(new RaiseOfferMessage(hostRunId, role, id, offer?.Caster ?? role));
        }
    }

    private void ReceiveRaiseOffer(RaiseOfferMessage offer)
    {
        if (offer.OfferId < 0 || !Enum.IsDefined(offer.Caster)) return;
        peerRaiseOffer = offer.OfferId == 0 ? null : new RaiseOffer(offer.OfferId, offer.Caster);
        raiseResponseSent = null;
    }
}
