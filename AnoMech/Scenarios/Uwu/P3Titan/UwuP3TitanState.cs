using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Uwu.P3TitanGaols;

namespace AnoMech.Scenarios.Uwu.P3Titan;

public sealed class UwuP3TitanState
{
    // UNVERIFIED: the radius.
    public const float SecondShrinkRadius = 12f;

    // Everyone the gaols could take but D4, H1 and H2.
    public static readonly IReadOnlyList<PartyRole> Sacrifices =
        [PartyRole.OffTank, PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps];

    // On Titan's side of the centre, off the gaols' line.
    public Vector3 RaiseSpot { get; }

    public UwuP3TitanGaolsState Gaols { get; }
    public float SecondJumpBearing { get; }
    public PartyRole JailedHealer { get; }
    public IReadOnlyList<PartyRole> LandslideBaits { get; }
    public IReadOnlyList<Vector3> CentralBombs { get; }

    // Where Weight of the Land lands, until its snapshot.
    public List<(Vector2 At, float Until)> Puddles { get; } = [];

    public UwuP3TitanState(Rng rng)
    {
        Gaols = new UwuP3TitanGaolsState(rng);
        Gaols.FixSurvivors([PartyRole.CasterDps, PartyRole.RegenHealer, PartyRole.ShieldHealer], PartyRole.MainTank);
        var raiseSpot = Gaols.FromJumpFrame(new Vector2(8f, -4f));
        RaiseSpot = new Vector3(raiseSpot.X, 0f, raiseSpot.Y);
        SecondJumpBearing = 90f * rng.Next(4);
        JailedHealer = rng.NextBool() ? PartyRole.RegenHealer : PartyRole.ShieldHealer;
        LandslideBaits = Enumerable.Range(0, 3).Select(_ => (PartyRole)rng.Next(8)).ToList();
        // Clockwise. UNVERIFIED: which one falls first.
        var firstBomb = 45f + 90f * rng.Next(4);
        CentralBombs = Enumerable.Range(0, 4).Select(i => UwuP3TitanGaolsState.AtBearing(firstBomb + 90f * i, 4.24f)).ToList();
    }
}
