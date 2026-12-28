using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Native.Interfaces;

// The server's ActionEffect packet: plays the action's release animation and VFX, and queues each
// target's effects until that target's EffectResult confirms them. No targets sends none; some
// actions only animate with one. World space.
public readonly record struct ActionEffectData(
    uint ActionId,
    ActionType ActionType,
    float AnimationLock,
    ushort SpellId,
    byte AnimationVariation,
    byte Flags,
    float Rotation,
    Vector3 Position,
    GameObjectId? AnimationTarget = null,
    IReadOnlyList<ActionEffectTarget>? Targets = null,
    GameObjectId? Ballista = null,
    // The local player's request this answers (ActionManager.LastUsedActionSequence); 0 for none.
    ushort SourceSequence = 0);

// A target's index in ActionEffectData.Targets is what its EffectResult names. At most 8 effects.
public readonly record struct ActionEffectTarget(GameObjectId Id, IReadOnlyList<ActionEffectEntry>? Effects = null);

// One effect entry as the server sends it.
public readonly record struct ActionEffectEntry(byte Type, byte Param0, byte Param1, byte Param2, byte Param3, byte Param4, ushort Value)
{
    private const byte DodgeType = 0x01;
    private const byte DamageType = 0x03;
    private const byte HealType = 0x04;
    private const byte NoEffectType = 0x08;
    private const byte StatusLossType = 0x10;
    private const byte StatusGainType = 0x0E;
    private const byte StatusNoEffectType = 0x14;
    private const byte KnockbackType = 0x1F;
    private const byte AttractType = 0x20;
    private const byte ActionMarkerType = 0x1B;
    public const byte SetHpType = 0x4A;
    private const byte EukrasiaType = 0x3E;
    private const byte UnaspectedElement = 7;
    // Param4 bit: Param3 carries bits 16-23 of the amount.
    private const byte LargeValueFlag = 0x40;
    // Param4 bit: the effect applies to the source.
    private const byte AtSourceFlag = 0x80;

    // Param0 of a damage entry, as the 7.58 replays mark a critical and a direct hit.
    public const byte CriticalHit = 0x20;
    public const byte DirectHit = 0x40;

    // AttackType as in the Action sheet: 1-4 physical, 5 magic, 6 darkness; 0 is typeless and sends
    // no element either, which is a push's zero hit.
    public static ActionEffectEntry Damage(uint amount, byte attackType, byte hitFlags = 0) => new(
        DamageType, hitFlags,
        attackType == 0 ? (byte)0 : (byte)(UnaspectedElement << 4 | (attackType & 0x0F)),
        0, (byte)(amount >> 16), amount > ushort.MaxValue ? LargeValueFlag : (byte)0, (ushort)amount);

    public static ActionEffectEntry Dodge() => new(DodgeType, 0, 0, 0, 0, 0, 0);

    // atSource: on the entry of the target it came from, healing the source, as the 7.58 replays list Walking
    // Dead's and Life Surge's heals (Param4 0xC0 with a large amount). critical: a heal's critical, which the replays
    // carry in Param1 (0x20) with Param0 0, not where a hit carries its flags.
    public static ActionEffectEntry Heal(uint amount, bool atSource = false, bool critical = false) => new(
        HealType, 0, critical ? CriticalHit : (byte)0, 0, (byte)(amount >> 16),
        (byte)((amount > ushort.MaxValue ? LargeValueFlag : 0) | (atSource ? AtSourceFlag : 0)), (ushort)amount);

    // HP set outright, as the 7.58 replays' Hell's Judgment sends it; its EffectResult carries the HP.
    public static ActionEffectEntry SetHp(ushort hp) => new(SetHpType, 0, 0, 0, 0, 0, hp);

    // The gain flytext; the status list puts it on the character. Retail's Param0 is the low byte
    // of the status's strength (10 for Battle Litany's 10%); whether the client reads it is
    // UNVERIFIED. param2: as FRU's 40232 sends 0xC7 for Down for the Count (status param 0x0EC7).
    public static ActionEffectEntry StatusGain(ushort statusId, byte param0 = 0, byte param2 = 0) => new(StatusGainType, param0, 0, param2, 0, 0, statusId);

    // A status the action would have left that didn't take, as the 7.58 replays list a refused Eukrasian Prognosis II
    // shield (0x14 2609; BossMod's StatusNoEffect). Their Param2 varies from 4 to 255 for reasons not identified, so it
    // is left 0 here rather than any one sample's value.
    public static ActionEffectEntry StatusNoEffect(ushort statusId) => new(StatusNoEffectType, 0, 0, 0, 0, 0, statusId);

    // Every Eukrasia in nine 7.58 FRU replays (507 casts): this one entry on its caster, no EffectResult.
    // What the client does with it (the Sage gauge's flag?) is UNVERIFIED.
    internal static ActionEffectEntry Eukrasia() => new(EukrasiaType, 0, 0, 0, 0, AtSourceFlag, 262);

    // The 7.58 replays' Esuna lists the status it takes, or, with none to take, a zero 0x08.
    internal static ActionEffectEntry StatusLoss(ushort statusId) => new(StatusLossType, 0, 0, 0, 0, 0, statusId);
    internal static ActionEffectEntry NoEffect() => new(NoEffectType, 0, 0, 0, 0, 0, 0);

    // Four of the 7.58 replays place this entry first on a successful resurrection cast.
    internal static ActionEffectEntry RaiseOffer() => new(StatusGainType, 0, 0x14, 0x08, 0, 0, 148);

    public static ActionEffectEntry Knockback(uint knockbackRow) => new(KnockbackType, 0, 0, 0, 0, 0, (ushort)knockbackRow);

    // Draws the target in toward the source by an Attract sheet row (BossMod's ActionEffectType 0x20).
    public static ActionEffectEntry Attract(uint attractRow) => new(AttractType, 0, 0, 0, 0, 0, (ushort)attractRow);

    // Retail ends every target's list of an enemy action with it. On the local player's own action it
    // sets ActionManager.Combo, as a combo starter or, with comboContinuation, the next step.
    public static ActionEffectEntry ActionMarker(uint actionId, bool comboContinuation = false)
        => new(ActionMarkerType, comboContinuation ? (byte)1 : (byte)0, 0, 0, 0, AtSourceFlag, (ushort)actionId);
}
