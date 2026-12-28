using System.Linq;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P5CombatPreview;
using static AnoMech.Scenarios.Fru.P5Pandora.FruP5PandoraScenario;

namespace AnoMech.Scenarios.Fru.P5Pandora;

// Each mechanic's own JP strat moves the party through it; this is what lies between them.
public sealed class FruP5PandoraJpAi : IScenarioAi
{
    public string Name => "JP · Nukemaru mechanics + tank LB3 (experimental)";
    public string Group => "JP";

    // Past the last Polarizing echo and the last Akh Morn, on each mechanic's own clock.
    private const float PolarizingOverAfter = 54f;
    private const float FulgentOverAfter = 35.5f;
    // The limit break's 8s cover the end of the bar.
    private const float LimitBreakBeforeBoxLands = 4f;

    public static void Run(SimWorld world)
    {
        FruP5CombatPreviewAi.CloseOnBossAfterMechanics(world, ParadiseAt[0] + PolarizingOverAfter);
        FruP5CombatPreviewAi.CloseOnBossAfterMechanics(world, FulgentAt[2] + FulgentOverAfter);
        LimitBreakForTheBox(world, PandorasBoxAt);
    }

    // The Pandora's Box checkpoint has no mechanic before it to bring the party in.
    internal static void RunBoxCheckpoint(SimWorld world, float boxAt)
    {
        FruP5CombatPreviewAi.CloseOnBossAfterMechanics(world, 0f);
        LimitBreakForTheBox(world, boxAt);
    }

    private static void LimitBreakForTheBox(SimWorld world, float boxAt)
        => world.Events.Add(boxAt + PandorasBoxSeconds - LimitBreakBeforeBoxLands, () => TankLimitBreakIfNoLivingTankIsHuman(world));

    // The off tank's is the main tank's backup when it can't cast; a human's seat presses its own.
    private static void TankLimitBreakIfNoLivingTankIsHuman(SimWorld world)
    {
        var tanks = new[] { PartyRole.MainTank, PartyRole.OffTank }.Where(role => world.Party.Get(role) is { } tank && tank.IsAlive()).ToList();
        if (tanks.Any(role => !world.Party.IsBotDriven(world.Party.Get(role)!))) return;
        foreach (var role in tanks)
            if (world.Party.UseLimitBreak(role)) return;
    }
}
