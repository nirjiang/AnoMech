using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.UserActions;
using AnoMech.Windows;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Uwu;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Uwu.UwuConstants;
using AnoMech.Scenarios.Uwu.P3TitanGaols;
using AnoMech.Scenarios.Uwu.UltimateAnnihilation;
using AnoMech.Scenarios.Uwu.UltimatePredation;
using AnoMech.Scenarios.Uwu.UltimateSuppression;

namespace AnoMech.Tests;

public class UwuJpTests
{
    [Test]
    public void MarkersKeepBothExistingPresets()
    {
        var layouts = UwuZone.Instance.WaymarkPresets;
        Assert.That(layouts[0].Markers, Is.EqualTo(StandardWaymarks));
        Assert.That(layouts[1].Markers, Is.EqualTo(NaurWaymarks));
        Assert.That(layouts[2].Markers.Select(x => x.Slot), Is.EqualTo(new[]
        {
            WaymarkSlot.A, WaymarkSlot.B, WaymarkSlot.C, WaymarkSlot.D, WaymarkSlot.One, WaymarkSlot.Two, WaymarkSlot.Three,
        }));
        Assert.That(layouts[2].Markers.Select(x => x.Offset), Is.EqualTo(new[]
        {
            new Vector3(0, 0, -6.7f), new(6.699f, 0, 0), new(0, 0, 6.699f), new(-6.7f, 0, 0),
            Vector3.Zero, new(0, 0, -19), new(13.4f, 0, -13.4f),
        }));
    }

    [TestCase(1)]
    [TestCase(7)]
    [TestCase(20)]
    public void GaolsIgnoreNaForcePlayerSetting(int seed)
    {
        var run = ScenarioRun.Execute(typeof(UwuP3TitanGaolsScenario), 1, seed, new ScenarioRunOptions
        {
            PlayerRole = OffTank,
            Overrides = o =>
            {
                var settings = (UwuP3TitanGaolsStateOverrides)o;
                settings.FirstJump = Direction.E;
                settings.PlayerAlwaysInFirstGaols = true;
            },
            Probe = p =>
            {
                if (!p.Crossed(25)) return;
                var prisoners = Enum.GetValues<PartyRole>().Where(r => p.Member(r)!.HasStatus(StatusId.Fetters));
                Assert.That(prisoners, Is.EquivalentTo(new[] { CasterDps, RegenHealer, ShieldHealer }));
                Assert.That(p.Member(RegenHealer)!.Position.Length(), Is.LessThan(2));
                Assert.That(p.Member(CasterDps)!.Position.X, Is.GreaterThan(4));
                Assert.That(p.Member(ShieldHealer)!.Position.X, Is.LessThan(-5));
            },
        });
        Assert.That(run.Passed, run.ToString);
    }

    [TestCase(MeleeDpsA, 20.5f, -11, 2)]
    [TestCase(OffTank, 27.1f, 2, -4)]
    public void WrongOrbAssignmentFails(PartyRole role, float at, float x, float z)
    {
        var run = ScenarioRun.Execute(typeof(UltimateAnnihilationScenario), 1, 3, new ScenarioRunOptions
        {
            PlayerRole = role, Takeovers = [new(at, new(x, z))], StopAt = 28.5f, WriteArtifactsOnFailure = false,
        });
        Assert.That(run.MechanicFailures.Any(f => f.Reason.Contains("Orb requires")), run.ToString);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SoloOrbNeedsMitigation(bool rampart)
    {
        var run = ScenarioRun.Execute(typeof(UltimateAnnihilationScenario), 1, 3, new ScenarioRunOptions
        {
            PlayerRole = MainTank, UserActionsEnabled = true, Takeovers = [new(26.85f, new(2f, -4f))],
            StopAt = 28.5f, WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                if (rampart && p.Crossed(27.2f)) Press(p, 7531);
            },
        });
        Assert.That(run.Passed, Is.EqualTo(rampart), run.ToString);
        if (!rampart) Assert.That(run.MechanicFailures.Any(f => f.Reason.Contains("solo orbs")), run.ToString);
    }

    private static void Press(ScenarioProbe p, uint action)
    {
        var player = p.World.Party.Player!;
        JobActions.ApplyEffects(player, action, (ulong)player.GameObjectId, new Random(1));
    }

    [TestCase(14.6f, 20.6f, true)]
    [TestCase(15.8f, 21.8f, true)]
    [TestCase(0, 21.8f, false)]
    [TestCase(13, 21.8f, false)]
    [TestCase(17.5f, 21.8f, false)]
    [TestCase(15.8f, 0, false)]
    [TestCase(15.8f, 19.8f, false)]
    [TestCase(15.8f, 23.5f, false)]
    public void HumanMtMustTimeBothBreaks(float first, float second, bool pass)
    {
        var run = ScenarioRun.Execute(typeof(UltimateSuppressionScenario), 1, 3, new ScenarioRunOptions
        {
            PlayerRole = MainTank, UserActionsEnabled = true, Takeovers = [new(12, new(3, 3))],
            StopAt = pass ? null : 23.3f, WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                if (first > 0 && p.Crossed(first) || second > 0 && p.Crossed(second)) Press(p, 4240);
                if (pass && p.Crossed(22.6f)) Core.SimObjects.DebugBotControl.Enabled = true;
            },
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.Passed, Is.EqualTo(pass), run.ToString);
    }

    [TestCase(JobId.Paladin, 199u)]
    [TestCase(JobId.Warrior, 4240u)]
    public void HumanStCannotSpendTheMtGauge(JobId job, uint action)
    {
        var run = ScenarioRun.Execute(typeof(UltimateSuppressionScenario), 1, 3, new ScenarioRunOptions
        {
            PlayerRole = OffTank, UserActionsEnabled = true, Takeovers = [new(12, new(-3, -3))],
            StopAt = 17.1f, WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                if (p.Crossed(13)) ((FakeBattleCharas)Natives.BattleCharas).Player.ClassJob = (byte)job;
                if (p.Crossed(14.4f)) Press(p, action);
            },
        });
        Assert.That(run.MechanicFailures.Any(f => f.Reason.Contains("three bars")), run.ToString);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void PredationWithoutActionsStillChecksOffTankPosition(bool correct)
    {
        var run = ScenarioRun.Execute(typeof(UltimatePredationScenario), 1, 0, new ScenarioRunOptions
        {
            PlayerRole = OffTank, UserActionsEnabled = false, Takeovers = [new(20.5f, null)],
            WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                if (p.Crossed(21.9f))
                {
                    var state = ((UltimatePredationScenario)p.Game.ActiveScenario!).LastState!;
                    p.World.Party.Player!.SetPosition(correct ? state.ResolvedSafeSecondSet!.Value.Position : Vector3.Zero);
                }
                if (p.Crossed(24f)) Core.SimObjects.DebugBotControl.Enabled = true;
            },
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.Passed, Is.EqualTo(correct), run.ToString);
        if (!correct) Assert.That(run.MechanicFailures, Is.Not.Empty);
    }

    [TestCase(MainTank, true)]
    [TestCase(MainTank, false)]
    [TestCase(OffTank, true)]
    [TestCase(OffTank, false)]
    public void SuppressionWithoutActionsStillChecksTankPosition(PartyRole role, bool correct)
    {
        var spot = role == MainTank ? new Vector2(3, 3) : new Vector2(-3, -3);
        var run = ScenarioRun.Execute(typeof(UltimateSuppressionScenario), 1, 3, new ScenarioRunOptions
        {
            PlayerRole = role, UserActionsEnabled = false, Takeovers = [new(12, correct ? spot : Vector2.Zero)],
            WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                if (p.Time >= 22.65f && p.Time < 32f)
                    p.Member(role)!.SetPosition(p.Member(role == MainTank ? OffTank : MainTank)!.Position);
                if (p.Crossed(32f)) Core.SimObjects.DebugBotControl.Enabled = true;
            },
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.Passed, Is.EqualTo(correct), run.ToString);
        if (!correct) Assert.That(run.MechanicFailures, Is.Not.Empty);
    }

    [TestCase(21.5f, true)]
    [TestCase(0, false)]
    [TestCase(5, false)]
    [TestCase(23, false)]
    public void HumanStCoversCross(float at, bool pass)
    {
        var run = ScenarioRun.Execute(typeof(UltimatePredationScenario), 1, 0, new ScenarioRunOptions
        {
            PlayerRole = OffTank, UserActionsEnabled = true, Takeovers = [new(20.5f, null)],
            StopAt = 23.5f, WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                if (p.Crossed(21.9f))
                {
                    var destination = ((UltimatePredationScenario)p.Game.ActiveScenario!).LastState!.ResolvedSafeSecondSet!.Value.Position;
                    p.World.Party.Player!.SetPosition(destination);
                }
                if (at > 0 && p.Crossed(at)) Press(p, 3540);
            },
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.Passed, Is.EqualTo(pass), run.ToString);
    }

    [TestCase(29f)]
    [TestCase(30f)]
    public void HumanMtWithoutActionsDiesInLightPillarAfterLimitBreak(float enterAt)
    {
        var run = ScenarioRun.Execute(typeof(UltimateSuppressionScenario), 1, 3, new ScenarioRunOptions
        {
            PlayerRole = MainTank, UserActionsEnabled = false, Takeovers = [new(12, new(3, 3))],
            StopAt = 32f, WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                if (p.Time >= 22.65f && p.Time < enterAt)
                    p.Member(MainTank)!.SetPosition(p.Member(OffTank)!.Position);
                if (p.Crossed(enterAt))
                {
                    var state = ((UltimateSuppressionScenario)p.Game.ActiveScenario!).LastState!;
                    p.Member(MainTank)!.SetPosition(state.LightPillarPlacement.Position);
                }
            },
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.Deaths.Any(d => d.Role == MainTank && d.ActionId == ActionId.LightPillarCircle
            && d.Time > enterAt), run.ToString);
    }

    [TestCase(typeof(UltimateSuppressionScenario), 16f, 3, 3, 17.2f)]
    [TestCase(typeof(UltimatePredationScenario), 22.3f, 0, 0, 22.6f)]
    public void ProtectionDoesNotExcuseWrongPosition(Type scenario, float at, float x, float z, float stop)
    {
        var run = ScenarioRun.Execute(scenario, 1, 3, new ScenarioRunOptions
        {
            PlayerRole = MeleeDpsA, UserActionsEnabled = true, Takeovers = [new(at, new(x, z))],
            StopAt = stop, WriteArtifactsOnFailure = false,
        });
        Assert.That(run.MechanicFailures, Is.Not.Empty, run.ToString);
    }

    [Test]
    public void SuppressionNeedsOffTankMitigationEvenUnderLimitBreak()
    {
        var run = ScenarioRun.Execute(typeof(UltimateSuppressionScenario), 1, 3, new ScenarioRunOptions
        {
            PlayerRole = OffTank, UserActionsEnabled = true, Takeovers = [new(12, new(-3, -3))],
            StopAt = 20.5f, WriteArtifactsOnFailure = false,
        });
        Assert.That(run.MechanicFailures.Any(f => f.Reason.Contains("ST party mitigation")), run.ToString);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TwoLimitBreaks(bool actions)
    {
        var run = ScenarioRun.Execute(typeof(UltimateSuppressionScenario), 1, 3, new ScenarioRunOptions
        {
            PlayerRole = CasterDps,
            UserActionsEnabled = actions,
            StopAt = 22.5f,
            Probe = p =>
            {
                if (p.Crossed(15) || p.Crossed(21))
                {
                    Assert.That(p.World.Party.LimitBreak.FilledBars, Is.Zero);
                    Assert.That(p.World.Party.Player!.FindStatus(863)?.RemainingTime, Is.GreaterThan(7));
                }
            },
        });
        Assert.That(run.Passed, run.ToString);
    }

    [TestCase(typeof(UwuP3TitanGaolsScenario))]
    [TestCase(typeof(UltimateAnnihilationScenario))]
    [TestCase(typeof(UltimatePredationScenario))]
    [TestCase(typeof(UltimateSuppressionScenario))]
    public void Clears(Type scenario)
    {
        var catalog = ScenarioCatalog.Create();
        var entry = catalog.Scenarios.Single(s => s.GetType() == scenario);
        var menu = new ScenarioRegionMenu(catalog);
        Assert.That(menu.Groups(entry), Is.EqualTo(new[] { "NA", "JP · PF" }));
        Assert.That(menu.DefaultRegion(entry), Is.EqualTo("NA"));
        Assert.That(menu.Resolve(entry, "JP · PF"), Is.SameAs(entry));
        var strats = entry.AiStrats;
        Assert.That(strats[1].Name, Is.EqualTo("新みんとっと"));
        Assert.That(strats[0].Name, Is.EqualTo(scenario == typeof(UwuP3TitanGaolsScenario) ? "Zeal / The Balance" : "NAUR"));
        var na = ScenarioRun.Execute(scenario, 0, 19);
        Assert.That(na.Passed, na.ToString);
        for (var seed = 0; seed < 32; seed++)
        {
            var run = ScenarioRun.Execute(scenario, 1, seed, new ScenarioRunOptions
            {
                UserActionsEnabled = seed % 2 == 0,
                Probe = p =>
                {
                    if (p.Game.ActiveScenario is UltimatePredationScenario { LastState: { } state } && p.Crossed(22.4f))
                    {
                        var spot = state.ResolvedSafeCardinal!.Value.Position2;
                        Assert.That(Vector2.Dot(spot, state.GarudaPlacement.Position2), Is.Negative);
                        Assert.That(Vector2.Distance(spot, state.TitanPlacement.Position2), Is.GreaterThan(10));
                        Assert.That(Vector2.Distance(spot, state.ResolvedSafeSecondSet!.Value.Position2), Is.EqualTo(2).Within(0.01));
                    }
                    if (scenario == typeof(UltimateSuppressionScenario) && p.Crossed(37.6f))
                    {
                        Assert.That(p.Member(OffTank)!.Position.Z, Is.LessThan(-5));
                        Assert.That(p.Member(MainTank)!.Position.X, Is.EqualTo(-6.7f).Within(0.5f));
                    }
                },
            });
            Assert.That(run.Passed, run.ToString);
        }
    }
}
