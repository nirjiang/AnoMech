using System.Collections.Generic;
using System.Linq;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Scenarios.Fru.P4UsurperAndOracle;

// What the one 7.58 replay that reached P4 (17.39.50) shows of the Fragment of Fate: its NpcSpawn gives
// 201481 of 201481 HP, and each EffectResult it took, tied by global sequence to its ActionEffect, is
// below as seconds after that spawn. One pull, whose last two stretches may have other dodges, so not a
// clean-run sample. The prototype rule that a hit by anything outside these shatters it is how the part
// scenarios already treat it (a baited area, per the Tuufless guide), not read from the replay; what
// retail shows then is UNVERIFIED and not modelled.
internal static class FragmentOfFateEvidence
{
    public const uint MaxHp = 201_481;
    public const uint HpAfterReplay = 6_051;
    // Its own Edge of Oblivion's cast start (opcode 352), after the spawn; the ActionEffect (563) is
    // 4.96s on. The second and third, at 46.861 and 85.098, are the part scenarios' own.
    public const float FirstEdgeOfOblivionAfterSpawn = 7.903f;
    public const float FourthEdgeOfOblivionAfterSpawn = 143.872f;
    private const uint Hit = 16_118;
    private const uint QuietusHit = 6_044;

    public static readonly IReadOnlyList<(float Seconds, uint ActionId, uint Damage)> Hits =
    [
        (23.814f, ActionId.DarklitDragonsong, Hit),
        (43.224f, ActionId.HallowedWingsLeft, Hit),
        (85.332f, ActionId.CrystallizeTimeOracle, Hit),
        (96.660f, ActionId.Maelstrom, Hit),
        (102.155f, ActionId.Maelstrom, Hit),
        (107.181f, ActionId.Maelstrom, Hit),
        (108.165f, ActionId.TidalLightRest, Hit),
        (110.222f, ActionId.TidalLightRest, Hit),
        (112.462f, ActionId.TidalLightFirst, Hit),
        (116.602f, ActionId.Quietus, QuietusHit),
        (116.841f, ActionId.Quietus, QuietusHit),
        (116.841f, ActionId.Quietus, QuietusHit),
        (128.671f, ActionId.HallowedWingsKnockback, Hit),
        (133.132f, ActionId.HallowedWingsKnockback, Hit),
    ];

    // What it takes without breaking: the replay's actions, and the right-hand Hallowed Wings the left
    // one stands for.
    public static readonly IReadOnlySet<uint> Survived = Hits.Select(hit => hit.ActionId).Append(ActionId.HallowedWingsRight).ToHashSet();
}
