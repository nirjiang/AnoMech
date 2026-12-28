using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.P1Fatebreaker;
using AnoMech.Scenarios.Fru.P1ToP2;
using AnoMech.Scenarios.Fru.P1ToP3;
using AnoMech.Scenarios.Fru.P1ToP5;
using AnoMech.Scenarios.Fru.P2Usurper;
using AnoMech.Scenarios.Fru.P3Oracle;
using AnoMech.Scenarios.Fru.P4DarklitDragonsong;
using AnoMech.Scenarios.Fru.P4UsurperAndOracle;
using AnoMech.Scenarios.Fru.P5CombatPreview;
using AnoMech.Scenarios.Fru.P5Pandora;
using AnoMech.Windows;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

public class FruRegionMenuTests
{
    private static IEnumerable<TestCaseData> RegionPairs()
        => ScenarioCatalog.Create().Scenarios.OfType<IScenarioRegionVariant>()
            .Select(variant => new TestCaseData(variant.OriginalScenarioType, variant.GetType()));

    [TestCaseSource(nameof(RegionPairs))]
    public void BothRegionsShareOneMechanicAndRouteToTheirOwnImplementation(Type originalType, Type jpType)
    {
        var catalog = ScenarioCatalog.Create();
        var menu = new ScenarioRegionMenu(catalog);
        var original = catalog.Scenarios.Single(scenario => scenario.GetType() == originalType);
        var jp = catalog.Scenarios.Single(scenario => scenario.GetType() == jpType);
        var phaseMenu = menu.ScenariosOf(original.Phase);

        Assert.That(phaseMenu.Count(scenario => scenario == original), Is.EqualTo(1));
        Assert.That(phaseMenu, Does.Not.Contain(jp));
        Assert.That(menu.Primary(jp), Is.SameAs(original));
        Assert.That(menu.Groups(original), Is.EqualTo(new[] { "NA", "JP · Mana", "JP" }));
        Assert.That(menu.Groups(jp), Is.EqualTo(menu.Groups(original)));
        Assert.That(menu.DefaultRegion(original), Is.EqualTo("NA"));
        Assert.That(menu.DefaultRegion(jp), Is.EqualTo("JP"));
        Assert.That(menu.Resolve(original, "JP"), Is.SameAs(jp));
        Assert.That(menu.Resolve(jp, "NA"), Is.SameAs(original));
        Assert.That(menu.Resolve(jp, "JP · Mana"), Is.SameAs(original));
        Assert.That(menu.Resolve(original, null), Is.SameAs(original));
        Assert.That(original.AiStrats.SkipLast(1).All(ai => ai.Group is null or "NA"), Is.True);
        Assert.That(original.AiStrats[^1].Group, Is.EqualTo("JP · Mana"));
        Assert.That(jp.AiStrats.All(ai => ai.Group == "JP"), Is.True);
    }

    [Test]
    public void FruPhasesKeepTheEightOriginalMechanicButtonsAndTheIntermission()
    {
        var catalog = ScenarioCatalog.Create();
        var menu = new ScenarioRegionMenu(catalog);
        var originals = catalog.Scenarios.Where(scenario => scenario.Phase.Zone is FruZone && scenario is not IScenarioRegionVariant and not IDutyScenario).ToArray();
        Assert.That(originals, Has.Length.EqualTo(9));
        foreach (var phase in catalog.PhasesOf(FruZone.Instance))
            Assert.That(menu.ScenariosOf(phase).Where(scenario => scenario is not IDutyScenario), Is.EqualTo(originals.Where(scenario => scenario.Phase == phase).ToArray()));
    }

    [Test]
    public void FruGroupsShowEachPrimaryOnceInFightOrder()
    {
        var catalog = ScenarioCatalog.Create();
        var menu = new ScenarioRegionMenu(catalog);
        var groups = FruMenuGroup.Create(catalog);
        Assert.That(groups.Select(g => g.Name + " | " + string.Join(" | ", g.Entries.Select(e => e.Label))), Is.EqualTo(new[]
        {
            "P1 Fatebreaker | Full phase | Cyclonic Break (Boss) | Utopian Sky | Turn of the Heavens | Fall of Faith | Burnt Strike / Explosion",
            "P2 Usurper of Frost | Full phase | Diamond Dust | Light Rampant | Ice Veil / 水晶階段 | Ice Veil checkpoint",
            "P3 Oracle of Darkness | Full phase | Ultimate Relativity | Apocalypse",
            "P4 Usurper & Oracle | Full phase | Darklit Dragonsong | Crystallize Time",
            "P5 Pandora | Full phase | Fulgent Blade | Paradise Regained",
            "Multi-phase | P1 to P2 | P1 to P3",
        }));
        var entries = groups.SelectMany(g => g.Entries).ToArray();
        var primaries = catalog.Scenarios.Where(s => s.Phase.Zone is FruZone).Select(menu.Primary).Distinct();
        Assert.That(entries.Select(e => e.Scenario), Is.EquivalentTo(primaries));
        Assert.That(entries.Select(e => e.Title).Distinct().Count(), Is.EqualTo(entries.Length));
        Assert.That(entries.Select(e => e.Scenario.FullName()).Distinct().Count(), Is.EqualTo(entries.Length));
        Assert.That(groups.Take(5).Select(g => g.Entries[0].Title), Is.EqualTo(Enumerable.Range(1, 5).Select(i => $"P{i} Full phase")));
        foreach (var entry in entries)
        {
            Assert.That(entry.Tooltip, Is.Not.Empty);
            Assert.That(entry.Tooltip.Contains("JP only"), Is.EqualTo(menu.Groups(entry.Scenario).SequenceEqual(new[] { "JP" })));
            if (entry.Scenario is not IDutyScenario)
                Assert.That(entry.Label, Is.EqualTo(entry.Scenario.Name));
        }
    }

    [Test]
    public void TheP1StageLeadsItsOwnFirstPhaseAheadOfItsFiveGuideGroups()
    {
        var catalog = ScenarioCatalog.Create();
        var menu = new ScenarioRegionMenu(catalog);
        var stage = catalog.Scenarios.OfType<FruP1FatebreakerScenario>().Cast<IDutyScenario>().Single();
        Assert.That(stage.Name, Does.Contain("experimental"));
        Assert.That(stage.Phase, Is.SameAs(FruZone.P1));
        Assert.That(stage.SupportsMultiplayer, Is.False);
        Assert.That(stage, Is.Not.InstanceOf<IScenarioRegionVariant>());
        Assert.That(stage.AiStrats.All(ai => ai.Group == "JP"), Is.True);
        var drills = catalog.Scenarios.OfType<FruP1PracticeScenario>().ToArray();
        Assert.That(drills, Has.Length.EqualTo(5));
        var chain = catalog.Scenarios.OfType<FruP1ToP2Scenario>().Single();
        var longChain = catalog.Scenarios.OfType<FruP1ToP3Scenario>().Single();
        Assert.That(catalog.Scenarios.OfType<FruP1ToP5Scenario>(), Is.Empty);
        Assert.That(menu.ScenariosOf(FruZone.P1), Is.EqualTo(new IScenario[] { stage, chain, longChain }.Concat(drills)));
        Assert.That(drills.Select(drill => drill.FullName()).Distinct().Count(), Is.EqualTo(drills.Length));
        Assert.That(drills.All(drill => menu.DefaultRegion(drill) == "JP" && !((IScenario)drill).SupportsMultiplayer), Is.True);
        Assert.That(catalog.PhasesOf(FruZone.Instance)[0], Is.SameAs(FruZone.P1));
        Assert.That(catalog.Scenarios.OfType<IDutyScenario>().Count(scenario => scenario is not FruP2CrystalPracticeScenario),
            Is.EqualTo(7 + drills.Length));
    }

    [TestCase(typeof(FruP1ToP5Scenario))]
    [TestCase(typeof(FruP5CombatPreviewScenario))]
    [TestCase(typeof(FruP5PandorasBoxPracticeScenario))]
    public void RestoringARemovedScenarioLeavesNoScenarioSelected(Type type)
    {
        using var duty = new DutyHarness(type);
        Assert.That(duty.Game.Catalog.Scenarios.Any(s => s.GetType() == type), Is.False);
        Plugin.Config.LastSelectedScenario = duty.Scenario.FullName();
        // Exercise startup selection without constructing the Dalamud UI.
        var window = (MainWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        typeof(MainWindow).GetMethod("RestoreSelectedScenario", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(window, null);
        Assert.That(window.Selection, Is.Null);
    }

    [Test]
    public void TheP1ToP3FightAndP3StageAreJpButtonsOnTheirOwnPhases()
    {
        var catalog = ScenarioCatalog.Create();
        var menu = new ScenarioRegionMenu(catalog);
        IDutyScenario chain = catalog.Scenarios.OfType<FruP1ToP3Scenario>().Single();
        IDutyScenario stage = catalog.Scenarios.OfType<FruP3OracleScenario>().Single();
        Assert.That(chain.Phase, Is.SameAs(FruZone.P1));
        Assert.That(stage.Phase, Is.SameAs(FruZone.P3));
        foreach (var entry in new[] { chain, stage })
        {
            Assert.That(entry.Name, Does.Contain("experimental"));
            Assert.That(entry.SupportsMultiplayer, Is.False);
            Assert.That(entry, Is.Not.InstanceOf<IScenarioRegionVariant>());
            Assert.That(entry.AiStrats, Has.Count.EqualTo(2));
            Assert.That(entry.AiStrats.All(ai => ai.Group == "JP"), Is.True);
            Assert.That(menu.DefaultRegion(entry), Is.EqualTo("JP"));
            Assert.That(menu.ScenariosOf(entry.Phase).Count(scenario => ReferenceEquals(scenario, entry)), Is.EqualTo(1));
        }
    }

    [Test]
    public void TheP1ToP2FightIsOneMoreJpButtonOnP1()
    {
        var catalog = ScenarioCatalog.Create();
        var menu = new ScenarioRegionMenu(catalog);
        var chain = catalog.Scenarios.OfType<FruP1ToP2Scenario>().Cast<IDutyScenario>().Single();
        Assert.That(chain.Name, Does.Contain("experimental"));
        Assert.That(chain.Phase, Is.SameAs(FruZone.P1));
        Assert.That(chain.SupportsMultiplayer, Is.False);
        Assert.That(chain, Is.Not.InstanceOf<IScenarioRegionVariant>());
        Assert.That(chain.AiStrats.All(ai => ai.Group == "JP"), Is.True);
        Assert.That(menu.DefaultRegion(chain), Is.EqualTo("JP"));
        Assert.That(menu.ScenariosOf(FruZone.P1).Count(scenario => ReferenceEquals(scenario, chain)), Is.EqualTo(1));
    }

    [Test]
    public void TheP2StageIsOneMoreButtonOnP2()
    {
        var catalog = ScenarioCatalog.Create();
        var menu = new ScenarioRegionMenu(catalog);
        var stage = catalog.Scenarios.OfType<FruP2UsurperScenario>().Cast<IDutyScenario>().Single();
        Assert.That(stage.Name, Does.Contain("experimental"));
        Assert.That(stage.Phase, Is.SameAs(FruZone.P2));
        Assert.That(stage.SupportsMultiplayer, Is.False);
        Assert.That(stage, Is.Not.InstanceOf<IScenarioRegionVariant>());
        Assert.That(stage.AiStrats.All(ai => ai.Group == "JP"), Is.True);
        Assert.That(menu.ScenariosOf(FruZone.P2).Count(scenario => ReferenceEquals(scenario, stage)), Is.EqualTo(1));
        var checkpoint = menu.ScenariosOf(FruZone.P2).OfType<FruP2CrystalPracticeScenario>().Single();
        Assert.That(checkpoint.Name, Does.Contain("checkpoint").And.Contain("practice"));
    }

    [Test]
    public void TheHiddenPandorasBoxCheckpointStillRunsDirectly()
    {
        var catalog = ScenarioCatalog.Create();
        var menu = new ScenarioRegionMenu(catalog);
        IDutyScenario checkpoint = new FruP5PandorasBoxPracticeScenario();
        Assert.Multiple(() =>
        {
            Assert.That(checkpoint.Name, Does.Contain("checkpoint").And.Contain("practice"));
            Assert.That(checkpoint.IsCheckpointPractice, Is.True);
            Assert.That(checkpoint.SupportsMultiplayer, Is.False);
            Assert.That(checkpoint.AiStrats.All(ai => ai.Group == "JP"), Is.True);
            Assert.That(menu.ScenariosOf(FruZone.P5).OfType<FruP5PandoraScenario>().Single(), Is.Not.Null, "the stage stays");
        });
    }

    [Test]
    public void OtherEncountersKeepTheirOriginalMenusAndGroups()
    {
        var catalog = ScenarioCatalog.Create();
        var menu = new ScenarioRegionMenu(catalog);
        foreach (var zone in catalog.Zones.Where(zone => zone is not FruZone))
            foreach (var phase in catalog.PhasesOf(zone))
            {
                Assert.That(menu.ScenariosOf(phase), Is.EqualTo(catalog.ScenariosOf(phase)));
                foreach (var scenario in catalog.ScenariosOf(phase))
                {
                    Assert.That(menu.Groups(scenario), Is.EqualTo(scenario.AiStrats.Select(ai => ai.Group).OfType<string>().Distinct().ToArray()));
                    foreach (var ai in scenario.AiStrats)
                        Assert.That(menu.Region(scenario, ai), Is.EqualTo(ai.Group));
                }
            }
    }

    [TestCase("NA")]
    [TestCase("JP")]
    public void DarklitRegionSelectionRunsTheMatchingOpening(string region)
    {
        var catalog = ScenarioCatalog.Create();
        var menu = new ScenarioRegionMenu(catalog);
        var mechanic = catalog.Scenarios.Single(scenario => scenario.GetType() == typeof(FruP4DarklitDragonsongScenario));
        var selected = menu.Resolve(mechanic, region);
        var observed = false;
        var run = ScenarioRun.Execute(selected.GetType(), 0, 0, new ScenarioRunOptions
        {
            Probe = p =>
            {
                if (!p.Crossed(6.5f)) return;
                var shiva = p.World.Children.OfType<SimEnemy>().Single(enemy => enemy.BNpcBaseId == BNpcBaseId.UsurperP4);
                Assert.That(shiva.Position.Z, Is.EqualTo(region == "NA" ? 0f : 12f));
                foreach (var role in PerRole.All)
                {
                    var member = p.Member(role)!;
                    if (region == "NA") Assert.That(member.Position.Length(), Is.LessThan(1f));
                    else Assert.That(MathF.Abs(member.Position.X - shiva.Position.X), Is.GreaterThan(9f));
                }
                observed = true;
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(observed, Is.True);
    }
}
