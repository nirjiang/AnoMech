using AnoMech.Core.Native.Implementations.Pointers;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Core.Native.Implementations;

// The local player's recast groups, set the way the server does: its full recast-times packet.
internal static unsafe class RecastTimes
{
    // What the server sends at zone-in: every group 0 / 0.
    public static void ClearAll()
    {
        if (Plugin.ObjectTable.LocalPlayer is not { } player) return;
        var packet = new UpdateRecastTimesPacket();
        PacketDispatcherPointers.HandleUpdateRecastTimesPacket(player.EntityId, &packet);
    }

    public static void Set(uint actionId, float seconds)
    {
        var actions = ActionManager.Instance();
        if (actions == null || seconds <= 0) return;
        var group = actions->GetRecastGroup((int)ActionType.Action, actionId);
        if ((uint)group >= UpdateRecastTimesPacket.Capacity) return;
        var recast = actions->GetRecastGroupDetail(group);
        if (recast == null) return;
        var total = actions->GetRecastTime(ActionType.Action, actionId);
        if (total <= 0) return;
        recast->ActionId = actionId;
        recast->Total = total;
        recast->Elapsed = System.Math.Max(0f, total - seconds);
        recast->IsActive = true;
    }
}
