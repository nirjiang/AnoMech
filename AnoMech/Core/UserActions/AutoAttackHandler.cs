using System.Linq;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using AnoMech.Core.Native.Implementations.Interop;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.UserActions;

// The client only flips the auto-attack flag; the swings are server ActionEffects on the
// server's own weapon-delay timer, which the sim firewall blocks. This runs that timer and
// replays each swing at the player's target, with the damage a duty's ledger gave it.
internal sealed unsafe class AutoAttackHandler : IUserActionHandler
{
    public const uint AttackActionId = 7;
    public const uint ShotActionId = 8;
    public const float SwingLock = 0.1f;
    // UNVERIFIED: the auto reach past both hitboxes.
    private const float MeleeRange = 2.1f;
    private const float RangedRange = 25f;
    private const float FallbackDelay = 3f;

    // Counts down even while out of range or idle, as the server's does, so re-engaging
    // after the delay has run out swings at once.
    private float swingCooldown;
    private byte swingCount;
    private readonly System.Random rng = new();

    // Each swing, ahead of its packet: what a listener records on it as dealt goes out with it.
    public event System.Action<PlayerAction>? Swung;

    public static bool IsAutoAttack(uint actionId) => actionId is AttackActionId or ShotActionId;

    public void OnScenarioStart()
    {
        swingCooldown = 0f;
        swingCount = 0;
    }

    public void OnTick(float deltaSeconds)
    {
        if (swingCooldown > 0f) swingCooldown -= deltaSeconds;
        if (swingCooldown > 0f) return;
        if (!Natives.PlayerInput.IsAutoAttacking) return;
        // Stun and death only hold the swing; autos stay on.
        if (Plugin.Game is not { } game || game.Player is not { Dead: false, ActionsLocked: false }) return;

        var player = (BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        if (player == null || player->CastInfo.IsCasting) return;
        if (TargetedEnemy(game) is not { } enemy) return;

        var job = PlayerJob.Current;
        if (!InReach(player, enemy, ReachOf(job))) return;

        var actionId = ActionIdOf(job);
        swingCooldown = WeaponDelay();
        var swing = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, (ulong)enemy.GameObjectId)
        {
            LocalEffectScheduled = true,
        };
        Swung?.Invoke(swing);
        Swing(swing, enemy.GameObjectId, (byte)(swingCount++ % 3));
        JobActions.ApplyAutoAttack(game.Player, actionId, enemy.GameObjectId, rng);
    }

    // Shaped like the server's: no source sequence (it swings on its own timer), a 0.1s lock and
    // the variation cycling 0-2, and the damage entry's attack type from the weapon (see AttackTypeOf).
    internal static void Swing(PlayerAction swing, GameObjectId enemyId, byte variation)
    {
        var player = Natives.BattleCharas.LocalPlayer;
        var hit = swing.DamageHits is [var dealt, ..] && dealt.Target.Exists ? dealt : (PlayerDamageHit?)null;
        var attackType = AttackTypeOf((JobId)player.ClassJob);
        var sequence = player.ReceiveActionEffect(new ActionEffectData(
            swing.ActionId, ActionType.Action, SwingLock, (ushort)swing.ActionId, variation, 0, player.Rotation, player.Position,
            AnimationTarget: enemyId,
            Targets: [new ActionEffectTarget(enemyId, hit is { } landed ? [ActionEffectEntry.Damage(landed.Amount, attackType, landed.HitFlags)] : null)]));
        if (sequence != 0 && hit is { } result) result.Target.ReceiveEffectResult(sequence, 0, result.HealthAfter);
    }

    // The damage type of a job's auto-attack, which retail takes from the weapon and no sheet column
    // holds: 1 slashing, 2 piercing, 3 blunt. Read off the first four 7.58 replays' 8,877 player swings
    // (ActionEffect Param1's low nibble against the player's job), which cover 16 jobs: Paladin, Warrior,
    // Dragoon, White Mage, Summoner, Scholar, Ninja, Machinist, Dark Knight, Astrologian, Samurai, Red Mage,
    // Dancer, Reaper, Sage and Pictomancer; Bard and Viper are from the supplementary 22.11.31 replay.
    // UNVERIFIED, by weapon family: Monk, Black Mage, Blue Mage, the base classes, and Gunbreaker and
    // Beastmaster, which fall to slashing.
    internal static byte AttackTypeOf(JobId job) => job switch
    {
        JobId.Lancer or JobId.Archer or JobId.Dragoon or JobId.Bard or JobId.Machinist or JobId.RedMage or JobId.Dancer => 2,
        JobId.Pugilist or JobId.Monk or JobId.Conjurer or JobId.Thaumaturge or JobId.Arcanist or JobId.WhiteMage or JobId.BlackMage
            or JobId.Summoner or JobId.Scholar or JobId.Sage or JobId.Pictomancer or JobId.BlueMage => 3,
        _ => 1,
    };

    // An ally the duty spawns (the Fragment of Fate, the Visions: IsHostile false, which the spawn sends as
    // battalion 0) is no one to swing at; a hostile with HP of its own (a crystal) is.
    internal static bool CanBeSwungAt(SimEnemy enemy) => enemy.IsActive && enemy.Targetable && enemy.SpawnConfig.IsHostile;

    // The swing is delivered to the enemy, so it must resolve through CharacterManager.
    private static SimEnemy? TargetedEnemy(Game.Game game)
    {
        if (Plugin.TargetManager.Target is not { } target) return null;
        var enemy = game.World.Children.OfType<SimEnemy>()
            .FirstOrDefault(e => CanBeSwungAt(e) && (ulong)e.GameObjectId == target.GameObjectId);
        if (enemy == null) return null;
        var cm = CharacterManager.Instance();
        if (cm == null || cm->LookupBattleCharaByEntityId(enemy.GameObjectId.ObjectId) == null) return null;
        return enemy;
    }

    // Dancer's chakram throw is Attack at range; Shot plays nothing on it.
    private static uint ActionIdOf(JobId job)
        => job is JobId.Archer or JobId.Bard or JobId.Machinist ? ShotActionId : AttackActionId;

    // Casters and healers swing in melee like everyone else.
    internal static float ReachOf(JobId job)
        => job is JobId.Archer or JobId.Bard or JobId.Machinist or JobId.Dancer ? RangedRange : MeleeRange;

    // SimEnemy.Position is scenario-local; compare world positions.
    private static bool InReach(BattleChara* player, SimEnemy enemy, float range)
    {
        var bc = enemy.BattleCharaPtr();
        if (bc == null) return false;
        var dx = bc->Position.X - player->Position.X;
        var dz = bc->Position.Z - player->Position.Z;
        var reach = range + player->HitboxRadius + bc->HitboxRadius;
        return dx * dx + dz * dz <= reach * reach;
    }

    private static float WeaponDelay()
    {
        var equipped = InventoryManager.Instance()->GetInventoryContainer(InventoryType.EquippedItems);
        if (equipped == null) return FallbackDelay;
        var mainHand = equipped->GetInventorySlot(0);
        if (mainHand == null || mainHand->ItemId == 0) return FallbackDelay;
        if (!Plugin.DataManager.GetExcelSheet<Item>().TryGetRow(mainHand->ItemId, out var item) || item.Delayms == 0)
            return FallbackDelay;
        return item.Delayms / 1000f;
    }
}
