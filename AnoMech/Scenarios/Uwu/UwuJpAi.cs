using System.Linq;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;

namespace AnoMech.Scenarios.Uwu;

internal static class UwuJpAi
{
    private static JobId? Job(SimParty party, PartyRole role)
        => party.Get(role) is ISimPartyMember member ? (JobId)member.ClassJob : null;

    internal static (uint Action, ushort Status, float Duration) PartyMitigation(SimParty party)
        => Job(party, PartyRole.OffTank) switch
        {
            JobId.Warrior => (7388, 1457, 30f),
            JobId.DarkKnight => (16471, 1894, 15f),
            JobId.Gunbreaker => (16160, 1839, 15f),
            _ => (3540, 1362, 30f),
        };

    internal static ushort LimitBreakStatus(SimParty party)
        => Job(party, PartyRole.MainTank) switch
        {
            JobId.Paladin => 196,
            JobId.DarkKnight => 864,
            JobId.Gunbreaker => 1931,
            _ => 863,
        };

    internal static bool SkipTankAction(SimParty party, PartyRole role)
        => !Natives.UserActions.Enabled && !Mitigation.Required && party.Get(role) is { } tank && !party.IsBotDriven(tank);

    internal static bool ShieldedSince(SimWorld world, float cue)
    {
        var (_, status, duration) = PartyMitigation(world.Party);
        return world.Party.ActiveMembers().All(m => m.FindStatus(status) is { } shield &&
            world.Events.Elapsed - (duration - shield.RemainingTime) >= cue - 0.05f);
    }

    internal static void ShieldParty(SimParty party)
    {
        var (action, status, duration) = PartyMitigation(party);
        UseBotAction(party, PartyRole.OffTank, action, status, duration);
    }

    internal static void LimitBreak(SimWorld world)
    {
        var party = world.Party;
        var main = party.Get(PartyRole.MainTank);
        if (main is not ISimPartyMember tank || (!party.IsBotDriven(main) && !SkipTankAction(party, PartyRole.MainTank))) return;
        if (party.LimitBreak.FilledBars != 3)
        {
            world.Fail("MT needs all three bars for Suppression");
            return;
        }
        if (party.UseLimitBreak(PartyRole.MainTank)) return;
        UseBotAction(party, PartyRole.MainTank, LimitBreakHandler.ActionId(tank.ClassJob, 3), LimitBreakStatus(party), 8f);
    }

    private static void UseBotAction(SimParty party, PartyRole role, uint action, ushort status, float duration)
    {
        var caster = party.Get(role);
        if (caster is not ISimPartyMember bot || (!party.IsBotDriven(caster) && !SkipTankAction(party, role)) || caster.Dead || caster.ActionsLocked || action == 0) return;
        if (Natives.UserActions.Enabled)
        {
            bot.UseAction(action);
            return;
        }

        if (role == PartyRole.MainTank) party.LimitBreak.Spend();
        foreach (var target in party.ActiveMembers())
        {
            target.RemoveStatus(status);
            target.AddStatusParam(status, 0, duration).ShownAsFrom(caster);
        }
    }
}
