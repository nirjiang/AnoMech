using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P3Apocalypse;
using AnoMech.Scenarios.Fru.P3UltimateRelativity;
using Dalamud.Bindings.ImGui;
using static AnoMech.Scenarios.Fru.FruConstants;
using Actions = AnoMech.Scenarios.Fru.FruActions;

namespace AnoMech.Scenarios.Fru.P3Oracle;

// P3 as one fight on one Oracle, with HP and resources carried through: Hell's Judgment, the Ultimate
// Relativity JP scenario itself, Shockwave Pulsar, Black Halo, the Apocalypse JP scenario itself and
// Memory's End, each at its point of the replays' timeline. Its clock starts as the Ice Veil falls; a
// run started here skips to the Oracle's arrival. It ends as she leaves after Memory's End, before P4,
// and the numbers are uncalibrated.
public sealed class FruP3OracleScenario : IDutyScenario
{
    // Seven P3 openings in four replays put the Hell's Judgment bar 27.65-27.70s after the Ice Veil's death.
    internal const float HellsJudgmentAt = 27.68f;
    // UNVERIFIED: when the Oracle, in the replays' actor list long before, appears.
    internal const float OracleArrivesAt = HellsJudgmentAt - 3f;
    // Nineteen replays open her to attacks 27.544-27.703s after the Ice Veil's death, 66-161ms before the bar.
    internal const float OracleTargetableAt = HellsJudgmentAt - 0.1f;
    // From the Hell's Judgment bar, as the replays' pulls run them. Each JP scenario starts where its
    // own first bar meets the replays': Ultimate Relativity's 1s in, Spell-in-Waiting Refrain's 2.1s in.
    internal const float RelativityAt = HellsJudgmentAt + 7.3f;
    internal const float ShockwavePulsarAt = HellsJudgmentAt + 69.54f;
    internal const float BlackHaloAt = HellsJudgmentAt + 77.72f;
    internal const float ApocalypseAt = HellsJudgmentAt + 87.94f;
    internal const float MemorysEndAt = HellsJudgmentAt + 147.66f;
    // The Oracle's swings between her casts, from the Hell's Judgment bar.
    private static readonly float[] AutoAttackTimes = [69.39f, 77.49f, 85.51f, 88.57f, 93.59f, 101.69f, 108.77f, 137.89f, 145.95f];

    // UNVERIFIED prototype: the guide's "below 20%" as the bar ends. The one replay that went on to P4
    // had her at 18.2% just before it; three that did not, at 20.3-25.6%.
    internal const uint MemorysEndHpPercent = 20;
    // The replays' hit follows the end of the bar by 0.04-0.15s.
    private const float MemorysEndHitAfter = 0.1f;
    // That replay's Oracle stops being targetable this long after the hit.
    internal const float OracleLeavesAfter = 3.47f;

    // UNVERIFIED, every value. The HP leaves the JP strat's bots under the Memory's End check.
    internal static readonly DutyTuning Tuning = new()
    {
        BossMaxHp = 280_000,
        HitOverrides = new Dictionary<uint, uint>
        {
            [ActionId.OracleAutoAttack] = 8_000,
        },
    };

    public string Name => "Oracle of Darkness (JP; experimental)";
    public IPhase Phase => FruZone.P3;
    public IReadOnlyList<IScenarioAi> AiStrats => [new FruP3OracleJpAi(), new FruP3OracleJpAi(safeSpotReference: true)];
    internal FruPracticeResources Resources { get; } = new();
    public object SettingsOverrides => Resources;

    private SimWorld world = null!;
    private int? selectedAi;
    private FruP3UltimateRelativityJpScenario? relativity;
    private FruP3ApocalypseJpScenario? apocalypse;
    private DutyCombat? combat;
    private SimEnemy? oracle;
    private bool cleared;

    public bool VictoryReached => cleared;

    public void DrawSettings()
    {
        ImGui.TextWrapped("Experimental P3 stage, from Hell's Judgment through Memory's End.");
        Resources.DrawSettings();
    }

    public void Run(SimWorld worldParam, int? selectedAiParam)
    {
        world = worldParam;
        OnRunEnded();
        var ledger = new DutyCombat(world, Tuning);
        Resources.Apply(world, ledger);
        Start(ledger, selectedAiParam);
        world.Events.Advance(OracleArrivesAt);
    }

    // On the ledger an earlier stage of the same fight hands on as the Ice Veil falls, already
    // continued with this Tuning.
    internal void RunOn(DutyCombat carried, SimWorld worldParam, int? selectedAiParam)
    {
        world = worldParam;
        OnRunEnded();
        Start(carried, selectedAiParam);
    }

    private void Start(DutyCombat ledger, int? selectedAiParam)
    {
        selectedAi = selectedAiParam;
        relativity = new FruP3UltimateRelativityJpScenario();
        apocalypse = new FruP3ApocalypseJpScenario();
        oracle = null;
        cleared = false;
        combat = ledger;
        world.Combat = combat;
        if (selectedAi is { } idx && idx < AiStrats.Count)
            ((FruP3OracleJpAi)AiStrats[idx]).Run(world);

        world.Events.Add(OracleArrivesAt, SpawnOracle);
        world.Events.Add(OracleTargetableAt, () => oracle?.SetTargetable(true));
        world.Events.Add(HellsJudgmentAt, () => oracle?.Cast(Actions.HellsJudgment));
        world.Events.Add(RelativityAt, StartRelativity);
        world.Events.Add(ShockwavePulsarAt, EndRelativity);
        world.Events.Add(ShockwavePulsarAt, () => oracle?.VoiceLine(VoiceLineId.ShockwavePulsar));
        world.Events.Add(ShockwavePulsarAt, () => oracle?.Cast(Actions.ShockwavePulsar));
        world.Events.Add(BlackHaloAt, BlackHalo);
        world.Events.Add(ApocalypseAt, StartApocalypse);
        foreach (var at in AutoAttackTimes)
            world.Events.Add(HellsJudgmentAt + at, SwingAtTank);
        world.Events.Add(MemorysEndAt, () => oracle?.Cast(ActionId.MemorysEnd));
        world.Events.Add(MemorysEndAt + (Natives.Data.Action(ActionId.MemorysEnd)?.CastSeconds ?? 0f) + MemorysEndHitAfter, ResolveMemorysEnd);
    }

    private void SpawnOracle()
    {
        oracle = world.SpawnEnemy(new EnemySpawnConfig(
            BNpcBaseId: BNpcBaseId.OracleP3,
            NameId: BNpcNameId.Oracle,
            Level: Level,
            Targetable: false,
            EnemyList: EnemyListMode.Always,
            Placement: new Placement(Vector3.Zero, MathF.PI),
            LayoutId: LayoutId.OracleP3,
            Appearance: Appearance.Oracle));
        // The Oracle's damage check leads to P4 even at the damage floor.
        if (oracle is not null) combat?.BindBoss(oracle, hpFloor: 1);
        else world.Fail("The Oracle did not spawn");
    }

    private void StartRelativity()
    {
        if (relativity is null) return;
        relativity.ExistingOracle = oracle;
        relativity.Run(world, selectedAi is null ? null : 0);
    }

    // UNVERIFIED: when retail takes the hourglasses away and lets time run again.
    private void EndRelativity()
    {
        foreach (var hourglass in world.Children.OfType<SimEnemy>().Where(enemy => enemy.BNpcBaseId == BNpcBaseId.SorrowsHourglassP3).ToList())
            hourglass.Despawn();
        world.Map.SetWeather(WeatherId.Oracle, 0f);
    }

    private void StartApocalypse()
    {
        if (apocalypse is null) return;
        apocalypse.ExistingOracle = oracle;
        apocalypse.Run(world, selectedAi);
    }

    // The boss's tank: the MT, or the ST once the MT is down.
    private SimCharacter? Tank()
        => new[] { PartyRole.MainTank, PartyRole.OffTank }.Select(world.Party.Get).FirstOrDefault(m => m is not null && m.IsAlive());

    private void BlackHalo()
    {
        if (Tank() is { } tank) oracle?.Cast(Actions.BlackHalo, tank);
    }

    private void SwingAtTank()
    {
        if (oracle is { Targetable: true } boss && Tank() is { } tank) boss.CastFromHelper(Actions.OracleAutoAttack, tank);
    }

    private void ResolveMemorysEnd()
    {
        if (combat is not { Closed: false } running) return;
        var below = (ulong)running.BossHp * 100 < (ulong)running.Tuning.BossMaxHp * MemorysEndHpPercent;
        DiagnosticLog.Info($"[Fru] P3: Memory's End reads the Oracle at {running.BossHp}/{running.Tuning.BossMaxHp} HP: "
                           + (below ? "below 20%, she leaves." : "20% or above, the enrage."));
        if (below)
        {
            oracle?.CastFromHelper(Actions.MemorysEndHit);
            world.Events.Add(OracleLeavesAfter, Leave);
            return;
        }
        oracle?.CastFromHelper(Actions.MemorysEndEnrage);
        world.Events.Add(1f, () =>
        {
            // Godmode spares everyone, and nothing else ends the run from here.
            if (world.Party.IsAlive) world.Fail($"Memory's End went off with the Oracle at {MemorysEndHpPercent}% HP or above");
        });
    }

    private void Leave()
    {
        oracle?.SetTargetable(false);
        cleared = true;
    }

    public void Tick(float delta, float elapsed)
    {
        if (combat is { Closed: false } running) running.Tick(delta);
    }

    public void OnVictory()
    {
        ClearTheField();
        OnRunEnded();
    }

    private void ClearTheField(bool phaseChange = false)
    {
        foreach (var enemy in world.Children.OfType<SimEnemy>().ToList())
        {
            if (phaseChange) enemy.CancelForPhaseChange();
            else enemy.CancelCast(CastCancelReason.Cancelled);
        }
        foreach (var tether in world.Children.OfType<SimTether>().ToList()) tether.Despawn();
        foreach (var light in world.Children.OfType<SimEventObject>().ToList()) light.Despawn();
        foreach (var member in world.Party.AllMembers()) member.StopMoving();
        oracle?.FadeOut();
    }

    // For a fight that goes on past this stage: as the Oracle leaves, the stage's own teardown and
    // every event still queued go, and the ledger is handed on open.
    internal DutyCombat? HandOver()
    {
        if (!cleared || combat is not { } carried) return null;
        world.Events.ClearPending();
        ClearTheField(phaseChange: true);
        combat = null;
        return carried;
    }

    public void OnRunEnded()
    {
        combat?.Dispose();
        if (world is not null && ReferenceEquals(world.Combat, combat)) world.Combat = null;
    }
}
