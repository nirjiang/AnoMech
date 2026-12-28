using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P1Fatebreaker;
using AnoMech.Scenarios.Fru.P2DiamondDust;

namespace AnoMech.Scenarios.Fru.P2Usurper;

// Hallowed Ray's target; Mirror, Mirror's two red mirrors a quarter turn apart on the rim's eight
// spots and its white one on any other; and Banish III's pairs or spread.
public sealed class FruP2UsurperState
{
    // The stage's clock from the Usurper's spawn, as the replay's pulls run it.
    public const float QuadrupleSlapFirstAt = 9.87f;
    public const float QuadrupleSlapSecondAt = 16.44f;
    public const float DiamondDustAt = 23.44f;
    public const float HallowedRayAt = 77.82f;
    public const float MirrorMirrorAt = 89.63f;
    public const float MirrorsShowAt = 92.63f;
    public const float MirrorKicksAt = 106.81f;
    public const float FirstConesAt = 107.44f;
    public const float RedKicksLandAt = 116.81f;
    public const float RedConesAt = 117.41f;
    public const float BanishAt = 117.91f;
    public const float BanishLandsAt = BanishAt + 5.1f;
    public const float LightRampantAt = 124.36f;
    public const float LightRampantEndsAt = LightRampantAt + 46.6f;
    public const float AbsoluteZeroAt = 178.74f;

    // The intermission, on the same clock, from the replays' pulls. UNVERIFIED: that the crystals
    // open to attacks as the Ice Veil's Invincibility shows, 3.8s after their spawn.
    public const float SwellingFrostAt = 192.15f;
    public const float SwellingFrostEndsAfter = 16.6f;
    public const float CrystalsAppearAt = 210.9f;
    public const float CrystalsOpenAt = CrystalsAppearAt + 3.8f;
    public const float EndlessIceAgeAt = 215.75f;
    public const float EndlessIceAgeSeconds = 40f;
    public const float FirstBlizzardAt = 220.85f;
    public const float BlizzardInterval = 5.4f;
    public const int BlizzardRounds = 6;
    public const float FirstStormAt = 221.9f;
    public const float StormInterval = 3.3f;
    public const float FirstRayAt = 231.85f;
    public const float RayInterval = 2.05f;
    public const float IcecrusherAt = CrystalsAppearAt + 40.95f;

    public const int LightCrystals = 4;
    public const float LightCrystalRadius = 15f;
    public const float DarkCrystalRadius = 8f;

    // Each House of Light source's cones go to this many nearest it.
    public const int ConeBaits = 4;

    public const float MirrorRadius = 20f;
    // Where the tank holds the Usurper for her Scythe Kick, opposite the white mirror.
    public const float ScytheKickRadius = 9.7f;

    public PartyRole RayTarget { get; }
    public int FirstRedOctant { get; }
    public int SecondRedTurn { get; }
    public int WhiteOctant { get; }
    public bool BanishPairs { get; }

    // The intermission's field as it stands, for whoever plans around it: the Crystals of Light
    // clockwise from north, the Ice Veil, and the areas that bots need to avoid.
    public SimEnemy?[] LightCrystalsOnField { get; } = new SimEnemy?[LightCrystals];
    public SimEnemy? IceVeil { get; set; }
    public List<(AoeQuery Area, float Until)> Telegraphs { get; } = [];

    // Set by the scenario for its run; the one way a strat's tank takes the Usurper.
    internal FruP1Enmity? Targeting { get; set; }
    internal SimCharacter? FirstSlapTarget { get; set; }

    public FruP2UsurperState(Rng rng)
    {
        RayTarget = (PartyRole)rng.Next(8);
        FirstRedOctant = rng.Next(8);
        SecondRedTurn = rng.NextBool() ? 2 : -2;
        WhiteOctant = Enumerable.Range(0, 8).Where(o => o != FirstRedOctant && o != SecondRedOctant).ElementAt(rng.Next(6));
        BanishPairs = rng.NextBool();
    }

    public int SecondRedOctant => (FirstRedOctant + SecondRedTurn + 8) % 8;
    public int UsurperOctant => (WhiteOctant + 4) % 8;
    // The red mirror on the Usurper's side: the nearer her, or level, the one clockwise of her
    // (UNVERIFIED for level, after the guide's "nearest or clockwise").
    public int MeleeRedOctant => SideRank(FirstRedOctant) <= SideRank(SecondRedOctant) ? FirstRedOctant : SecondRedOctant;
    public int RangedRedOctant => MeleeRedOctant == FirstRedOctant ? SecondRedOctant : FirstRedOctant;

    public Vector3 WhitePosition => Point(WhiteOctant, MirrorRadius);
    public Vector3 MeleeRedPosition => Point(MeleeRedOctant, MirrorRadius);
    public Vector3 RangedRedPosition => Point(RangedRedOctant, MirrorRadius);
    public Vector3 ScytheKickPosition => Point(UsurperOctant, ScytheKickRadius);

    public static Vector3 LightCrystalPosition(int crystal) => Point(2 * crystal, LightCrystalRadius);
    public static Vector3 DarkCrystalPosition(int crystal) => Point(2 * crystal + 1, DarkCrystalRadius);

    public static Vector3 Point(float octant, float radius) => FruP2DiamondDustState.Point(octant, radius);

    private int SideRank(int octant)
    {
        var clockwise = (octant - UsurperOctant + 8) % 8;
        return 2 * Math.Min(clockwise, 8 - clockwise) + (clockwise > 4 ? 1 : 0);
    }
}
