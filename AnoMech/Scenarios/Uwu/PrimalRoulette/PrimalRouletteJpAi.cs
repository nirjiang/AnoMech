using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Uwu.PrimalRoulette;

public sealed class PrimalRouletteJpAi : IScenarioAi<PrimalRouletteState>
{
    public string Name => "新みんとっと";
    public string Group => "JP · PF";

    private const float WickedWheelEdge = 10.5f;
    private const float InsideTheTornado = 6.7f;

    private static readonly Vector2 Two = new(0f, -19f);
    private static readonly Vector2 Three = new(13.4f, -13.4f);

    private PrimalRouletteState state = null!;

    public void Run(PrimalRouletteState stateParam, SimWorld world)
    {
        state = stateParam;
        var ai = new AiManager(world);

        ai.Move(0.5f, () => OrbGroups(new(4f, -4f), new(4f, 4f), new(-4f, 4f)));
        ai.Move(30.15f, () => OrbGroups(new(6.5f, -9.5f), new(9.5f, 6.5f), new(-9.5f, 6.5f)));
        ai.Move(31.30f, () => AiMove.Single(PartyRole.MainTank, new(-6.5f, -9.5f)), sprint: true);
        ai.Move(35.30f, () => AiMove.All(Two));

        for (var segment = 0; segment < PrimalRouletteState.SegmentStarts.Length; segment++)
        {
            var start = PrimalRouletteState.SegmentStarts[segment];
            var anchor = JpAnchor(segment);
            switch (state.Order[segment])
            {
                case Primal.Titan: DodgeTripleWeights(ai, start, anchor); break;
                case Primal.Ifrit: BaitEruptionsThenSprintToTheIntercard(ai, start); break;
                default: OutOfTheWheelThenIntoTheTornado(ai, start, Two); break;
            }
        }

        ai.Move(115.50f, () => AiMove.All(Two));
    }

    private Vector2 JpAnchor(int segment) =>
        segment > 0 && state.Order[segment - 1] == Primal.Ifrit ? Three : Two;

    private static IAiMove OrbGroups(Vector2 main, Vector2 off, Vector2 party) =>
        AiMove.Create(main, off, party, party, party, party, party, party).NaturalOrder();

    private static void DodgeTripleWeights(AiManager ai, float start, Vector2 anchor)
    {
        var other = Vector2.Lerp(Two, Three, 0.5f);
        ai.Move(start + 4.30f, () => AiMove.All(other), sprint: true);
        ai.Move(start + 7.30f, () => AiMove.All(anchor), sprint: true);
        ai.Move(start + 10.30f, () => AiMove.All(other), sprint: true);
        ai.Move(start + 13.30f, () => AiMove.All(anchor));
    }

    private static void BaitEruptionsThenSprintToTheIntercard(AiManager ai, float start) =>
        ai.Move(start + 6.40f, () => AiMove.All(Three), sprint: true);

    private static void OutOfTheWheelThenIntoTheTornado(AiManager ai, float start, Vector2 anchor)
    {
        ai.Move(start + 1.00f, () => AiMove.All(PrimalRouletteState.TowardCentre(anchor, WickedWheelEdge)));
        ai.Move(start + 9.25f, () => AiMove.All(PrimalRouletteState.TowardCentre(anchor, InsideTheTornado)), jitter: 0f);
        ai.Move(start + 22.65f, () => AiMove.All(Two), sprint: true);
    }
}
