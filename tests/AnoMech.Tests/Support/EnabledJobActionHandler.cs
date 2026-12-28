using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.UserActions;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

// The client's own job handler taking a press, with the UserActions module on for that press alone.
internal static class EnabledJobActionHandler
{
    public static void OnAction(ActionType actionType, uint actionId, ulong targetId)
        => Run(handler => handler.OnAction(actionType, actionId, targetId));

    public static void OnAction(PlayerAction press)
        => Run(handler => handler.OnAction(press));

    private static void Run(Action<IUserActionHandler> press)
    {
        var module = Natives.UserActions;
        var was = module.Enabled;
        module.Enable();
        try { press(new JobActionHandler()); }
        finally { if (!was) module.Disable(); }
    }
}
