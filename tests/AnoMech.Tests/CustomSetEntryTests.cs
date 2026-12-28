using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.P25Intermission;
using AnoMech.Scenarios.Fru.P2DiamondDust;
using AnoMech.Scenarios.Umad;

namespace AnoMech.Tests;

public class CustomSetEntryTests
{
    [Test]
    public void EverySelectableStratAndLayoutSurvivesASave()
    {
        var catalog = ScenarioCatalog.Create();
        foreach (var scenario in catalog.Scenarios)
            for (var strat = 0; strat < scenario.AiStrats.Count; strat++)
                for (var layout = 0; layout < scenario.Phase.Zone.WaymarkPresets.Count; layout++)
                {
                    var resolved = CustomSetEntry.Capture(new ScenarioSelection(scenario, strat, layout, null, PartyRole.OffTank)).Resolve(catalog);
                    var expected = WaymarkPresets.UsesZenithOnly(scenario, scenario.AiStrats[strat].Group)
                        ? WaymarkPresets.Zenith : scenario.Phase.Zone.WaymarkPresets[layout];
                    Assert.That(resolved?.Scenario, Is.SameAs(scenario));
                    Assert.That(resolved!.SelectedAi, Is.EqualTo(strat), scenario.FullName());
                    Assert.That(scenario.Phase.Zone.WaymarkPresets[resolved.SelectedWaymark], Is.SameAs(expected), scenario.FullName());
                }
    }

    [Test]
    public void AManaStratSavedUnderItsOldRegionStillResolvesToIt()
    {
        var catalog = ScenarioCatalog.Create();
        var scenario = catalog.Scenarios.Single(s => s is FruP2DiamondDustScenario);
        var resolved = new CustomSetEntry(scenario.FullName(), "JP", "JP · Mana", "DZ Zenith Waymarks", null).Resolve(catalog);
        Assert.That(scenario.AiStrats[resolved!.SelectedAi!.Value], Is.InstanceOf<FruP2DiamondDustJpManaAi>());
        Assert.That(FruZone.Instance.WaymarkPresets[resolved.SelectedWaymark], Is.SameAs(WaymarkPresets.Zenith));
    }

    [Test]
    public void OnlyTheZenithDrawnRegionsFixTheLayout()
    {
        var catalog = ScenarioCatalog.Create();
        Assert.Multiple(() =>
        {
            foreach (var scenario in catalog.Scenarios)
            {
                var fixesJp = scenario.Phase.Zone is not FruZone || scenario is FruP25IntermissionScenario;
                if (scenario.Phase.Zone is UmadZone || scenario is IScenarioRegionVariant or IDutyScenario or FruP25IntermissionScenario)
                    Assert.That(WaymarkPresets.UsesZenithOnly(scenario, "JP"), Is.EqualTo(fixesJp), scenario.FullName());
                Assert.That(WaymarkPresets.UsesZenithOnly(scenario, "NA"), Is.False, scenario.FullName());
            }
        });
    }
}
