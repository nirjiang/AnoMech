using System;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Scenarios;

// AsuMech's SimEnemy.Fork members its scenarios call, over what SimEnemy already offers.
internal static class SimEnemyForkExtensions
{
    extension(SimEnemy enemy)
    {
        public void NativeCast(uint actionId, ActionType actionType, float omenDelay, float castTime, bool interruptible, float? rotation = null, Vector3? position = null, GameObjectId? targetId = null, GameObjectId? ballistaId = null)
            => enemy.Casting.NativeCast(actionId, actionType, omenDelay, castTime, interruptible, rotation, position, targetId, ballistaId);

        public void NativeActionEffect(uint actionId, float animationLock, ushort spellId, byte animationVariaton, ActionType actionType, byte flags, float? rotation = null, Vector3? position = null, GameObjectId? animationTargetId = null, GameObjectId? actionTargetId = null, GameObjectId? ballistaId = null)
            => enemy.Casting.NativeActionEffect(actionId, animationLock, spellId, animationVariaton, actionType, flags, rotation, position, animationTargetId,
                actionTargetId is { } target ? [new ActionEffectTarget(target)] : null, ballistaId);

        public static SpawnVisibility LegacyVisibility(bool helper, bool visible) =>
            helper ? SpawnVisibility.InvisibleHelper : visible ? SpawnVisibility.Visible : SpawnVisibility.HiddenUntilShown;

        public bool IsMoving => enemy.MoveDestination != null;

        // For adds whose HP bar the sim drains on a timer; the bar shows a fraction of the spawn's max HP.
        public void SetHealth(uint maxHealth, float fraction)
        {
            if (enemy.Proxy is not { Exists: true } chara) return;
            enemy.ShowVitals((uint)MathF.Ceiling(chara.MaxHealth * Math.Clamp(fraction, 0f, 1f)), chara.Mana, 0);
        }
    }
}
