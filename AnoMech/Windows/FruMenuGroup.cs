using System.Collections.Generic;
using System.Linq;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru.P1Fatebreaker;
using AnoMech.Scenarios.Fru.P2Usurper;
using AnoMech.Scenarios.Fru.P25Intermission;
using AnoMech.Scenarios.Fru.P2DiamondDust;
using AnoMech.Scenarios.Fru.P2LightRampant;
using AnoMech.Scenarios.Fru.P3Oracle;
using AnoMech.Scenarios.Fru.P3UltimateRelativity;
using AnoMech.Scenarios.Fru.P3Apocalypse;
using AnoMech.Scenarios.Fru.P4UsurperAndOracle;
using AnoMech.Scenarios.Fru.P4DarklitDragonsong;
using AnoMech.Scenarios.Fru.P4CrystallizeTime;
using AnoMech.Scenarios.Fru.P5Pandora;
using AnoMech.Scenarios.Fru.P5FulgentBlade;
using AnoMech.Scenarios.Fru.P5ParadiseRegained;
using AnoMech.Scenarios.Fru.P1ToP2;
using AnoMech.Scenarios.Fru.P1ToP3;

namespace AnoMech.Windows;

internal sealed record FruMenuGroup(string Name, FruMenuGroup.Entry[] Entries)
{
    internal sealed record Entry(IScenario Scenario, string Label, string Tooltip)
    {
        public string Title => Scenario is FruP1ToP2Scenario or FruP1ToP3Scenario ? Label : $"{Scenario.Phase.Name} {Label}";
    }

    public static FruMenuGroup[] Create(ScenarioCatalog catalog)
    {
        Entry Item<T>(string label, string tooltip) where T : IScenario
            => new(catalog.Scenarios.Single(s => s.GetType() == typeof(T)), label, tooltip);

        const string drill = " with boss HP but no DPS check (JP only).";
        const string mechanic = " without boss HP or a DPS check.";
        return
        [
            new("P1 Fatebreaker",
            [
                Item<FruP1FatebreakerScenario>("Full phase",
                    "Fight Fatebreaker from the pull and deplete his HP before enrage (JP only, experimental)."),
                Item<FruP1CyclonicBreakBossPractice>("Cyclonic Break (Boss)",
                    "Start with the boss's Cyclonic Break and handle Powder Mark" + drill),
                Item<FruP1UtopianSkyPractice>("Utopian Sky",
                    "Start at Powder Mark and practice Utopian Sky through the image's Cyclonic Break" + drill),
                Item<FruP1TurnOfTheHeavensPractice>("Turn of the Heavens",
                    "Start with Fatebreaker away and practice Turn of the Heavens through his return" + drill),
                Item<FruP1FallOfFaithPractice>("Fall of Faith",
                    "Start at Burnished Glory and handle the four Fall of Faith tethers through the next Burnished Glory" + drill),
                Item<FruP1ExplosionPractice>("Burnt Strike / Explosion",
                    "Start at the last Powder Mark and handle Burnt Strike and the Explosion towers" + drill),
            ]),
            new("P2 Usurper of Frost",
            [
                Item<FruP2UsurperScenario>("Full phase",
                    "Start at Quadruple Slap, reach 20% HP or less by Absolute Zero, then destroy the crystals and Ice Veil (JP only, experimental)."),
                Item<FruP2DiamondDustScenario>("Diamond Dust",
                    "Practice Diamond Dust from the Usurper's opening dash" + mechanic),
                Item<FruP2LightRampantScenario>("Light Rampant",
                    "Practice Light Rampant from the Usurper's transformation" + mechanic),
                Item<FruP25IntermissionScenario>("Ice Veil / 水晶階段",
                    "Practice the Crystals of Light and Dark positions from Absolute Zero to Endless Ice Age without boss HP or a DPS check (JP only)."),
                Item<FruP2CrystalPracticeScenario>("Ice Veil checkpoint",
                    "Start at intermission and destroy four Crystals of Light and the Ice Veil before Endless Ice Age, skipping the boss HP check (JP only)."),
            ]),
            new("P3 Oracle of Darkness",
            [
                Item<FruP3OracleScenario>("Full phase",
                    "Start at Hell's Judgment and push the Oracle below 20% HP by Memory's End (JP only, experimental)."),
                Item<FruP3UltimateRelativityScenario>("Ultimate Relativity",
                    "Practice Ultimate Relativity from the opening time stop" + mechanic),
                Item<FruP3ApocalypseScenario>("Apocalypse",
                    "Practice Apocalypse from Spell-in-Waiting Refrain" + mechanic),
            ]),
            new("P4 Usurper & Oracle",
            [
                Item<FruP4UsurperAndOracleScenario>("Full phase",
                    "Start at Materialization, balance both bosses' HP and bring them down before enrage while protecting the Fragment (JP only, experimental)."),
                Item<FruP4DarklitDragonsongScenario>("Darklit Dragonsong",
                    "Practice Darklit Dragonsong from the Usurper's dragon transformation" + mechanic),
                Item<FruP4CrystallizeTimeScenario>("Crystallize Time",
                    "Practice Crystallize Time from the floor freeze" + mechanic),
            ]),
            new("P5 Pandora",
            [
                Item<FruP5PandoraScenario>("Full phase",
                    "Start at Fulgent Blade, survive Pandora's Box and deplete Pandora's HP during Paradise Lost (JP only, experimental)."),
                Item<FruP5FulgentBladeScenario>("Fulgent Blade",
                    "Practice Fulgent Blade from the opening cast" + mechanic),
                Item<FruP5ParadiseRegainedScenario>("Paradise Regained",
                    "Practice the tower sequence from the Paradise Regained cast" + mechanic),
            ]),
            new("Multi-phase",
            [
                Item<FruP1ToP2Scenario>("P1 to P2",
                    "Start at Fatebreaker and meet both phases' HP checks through the Ice Veil (JP only, experimental)."),
                Item<FruP1ToP3Scenario>("P1 to P3",
                    "Start at Fatebreaker and meet all three phases' HP checks through Memory's End (JP only, experimental)."),
            ]),
        ];
    }
}
