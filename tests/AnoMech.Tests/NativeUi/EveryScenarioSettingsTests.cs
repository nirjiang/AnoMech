using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AnoMech.NativeUi;
using AnoMech.Scenarios;

namespace AnoMech.Tests.NativeUi;

// Every scenario's settings through the self-drawn window's controls.
public class EveryScenarioSettingsTests
{
    private NativeUiHarness ui = null!;

    [SetUp]
    public void SetUp() => ui = new NativeUiHarness();

    [TearDown]
    public void TearDown()
    {
        PerRole.ForceSeats = false;
        ui.Dispose();
    }

    private static IEnumerable<Action> Parts(IScenario scenario)
    {
        yield return scenario.DrawSettings;
        yield return scenario.DrawMultiplayerSettings;
        if (scenario.HasPerPlayerSettings) yield return scenario.DrawPerPlayerSettings;
    }

    // Opens the folds too, so what is under them counts.
    private static SettingsForm Whole(Action draw, HashSet<string> unfolded)
    {
        while (true)
        {
            var form = SettingsUi.Record(draw, unfolded);
            if (form.Items.All(item => item.Kind != SettingKind.Header || !unfolded.Add(item.Id))) return form;
        }
    }

    [Test]
    public void UsingAChoiceSelectsItInEveryScenario([Values] bool seats)
    {
        PerRole.ForceSeats = seats;
        var controls = 0;
        foreach (var scenario in ScenarioRun.WithHiddenPractices(ScenarioCatalog.Create()))
            foreach (var draw in Parts(scenario))
            {
                var unfolded = new HashSet<string>();
                foreach (var id in Whole(draw, unfolded).Items.Where(item => item.Enabled).Select(item => item.Id).ToArray())
                {
                    if (Now() is not { Enabled: true } item) continue;
                    controls++;
                    switch (item.Kind)
                    {
                        case SettingKind.Radio:
                            Use();
                            Assert.That(Now()!.On, Is.True, $"{scenario.FullName()}: {id}");
                            break;
                        case SettingKind.Switch:
                            Use();
                            Assert.That(Now()!.On, Is.Not.EqualTo(item.On), $"{scenario.FullName()}: {id}");
                            break;
                        case SettingKind.Combo:
                            for (var option = item.Options.Count - 1; option >= 0; option--)
                            {
                                Use(option);
                                Assert.That(Now()!.Index, Is.EqualTo(option), $"{scenario.FullName()}: {id}");
                            }
                            break;
                        case SettingKind.Slider:
                            Use(item.Max);
                            Assert.That(Now()!.Value, Is.EqualTo(item.Max), $"{scenario.FullName()}: {id}");
                            Use(item.Min);
                            Assert.That(Now()!.Value, Is.EqualTo(item.Min), $"{scenario.FullName()}: {id}");
                            break;
                        default:
                            controls--;
                            break;
                    }

                    SettingItem? Now() => SettingsUi.Record(draw, unfolded).Items.FirstOrDefault(i => i.Id == id);
                    void Use(float value = 0f) => SettingsUi.Record(draw, unfolded, null, new SettingsUi.Use(id, value));
                }
            }
        TestContext.Out.WriteLine($"{controls} controls");
        Assert.That(controls, Is.GreaterThan(500));
    }

    [Test]
    public void EveryScenariosSettingsFitTheWindowAndScrollToTheirEnd()
    {
        ui.Target = ui.Windows.ScenarioSettings;
        ui.Open();
        var view = (IPracticeView)ui.Main;
        foreach (var item in view.Read().Zones.SelectMany(zone => zone.Groups).SelectMany(group => group.Items).ToArray())
        {
            view.Select(item);
            ui.Settle();
            var panel = (ScenarioSettingsPanel)ui.Target.Panel!;
            foreach (var control in panel.Form.Items)
                if (panel.AreaOf(control.Id) is { } area) Assert.That((area.Left >= 0f, area.Right <= panel.Size.X), Is.EqualTo((true, true)), $"{item.Label}: {control.Id}");
            ui.MoveTo("header");
            ui.MoveTo(ui.Mouse + new System.Numerics.Vector2(0f, 60f));
            ui.Wheel(-500f);
            Assert.That(panel.Scroll, Is.EqualTo(panel.ScrollRange), item.Label);
            if (panel.Form.Items.LastOrDefault(i => i.Kind is not (SettingKind.Row or SettingKind.Separator)) is { } last)
                Assert.That(panel.AreaOf(last.Id)?.Height, Is.GreaterThan(10f), $"{item.Label}: {last.Id}");
        }
    }

    [Test]
    public void EveryCharacterInTheSettingsHasAGlyph()
    {
        var shown = new HashSet<char>("機制設定這個場景沒有可以調整的設定。");
        foreach (var seats in new[] { false, true })
        {
            PerRole.ForceSeats = seats;
            foreach (var draw in ScenarioRun.WithHiddenPractices(ScenarioCatalog.Create()).SelectMany(Parts))
                foreach (var item in Whole(draw, []).Items)
                    foreach (var text in item.Options.Append(item.Label)) shown.UnionWith(text);
        }
        Assert.That(MissingGlyphs.InAnyFont(MissingGlyphs.Of("Microsoft JhengHei UI", shown)), Is.Empty);
    }

    // The settings window records what a scenario draws; a direct ImGui call would go nowhere.
    [Test]
    public void NoScenarioDrawsWithImGuiItself()
    {
        var direct = Directory.GetFiles(Path.Combine(Repository(), "AnoMech", "Scenarios"), "*.cs", SearchOption.AllDirectories)
            .Where(file => Regex.IsMatch(File.ReadAllText(file), @"using Dalamud\.Bindings\.ImGui;")).Select(Path.GetFileName);
        Assert.That(direct, Is.Empty);
    }

    private static string Repository([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));
}
