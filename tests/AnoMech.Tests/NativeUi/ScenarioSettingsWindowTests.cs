using System.Numerics;
using System.Reflection;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using AnoMech.NativeUi;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Top.P2PartySynergy;
using AnoMech.Windows;

namespace AnoMech.Tests.NativeUi;

public class ScenarioSettingsWindowTests
{
    private NativeUiHarness ui = null!;

    private ScenarioSettingsPanel Panel => (ScenarioSettingsPanel)ui.Target.Panel!;
    private IPracticeView View => ui.Main;

    [SetUp]
    public void SetUp()
    {
        ui = new NativeUiHarness();
        ui.Target = ui.Windows.ScenarioSettings;
    }

    [TearDown]
    public void TearDown() => ui.Dispose();

    private void Show(Action draw)
    {
        ui.View.DrawSettings = draw;
        ui.Open();
    }

    private void Pick(string scenario)
        => View.Select(View.Read().Zones.SelectMany(zone => zone.Groups).SelectMany(group => group.Items).First(item => item.Scenario.GetType().Name == scenario));

    private SettingItem Item(string label) => Panel.Form.Items.First(item => item.Label == label);

    [Test]
    public void RadiosButtonsAndSwitchesReportOneClickEach()
    {
        var (picked, resets, on) = (0, 0, false);
        Show(() =>
        {
            for (var i = 0; i < 3; i++)
            {
                if (i > 0) SettingsUi.SameLine();
                if (SettingsUi.RadioButton($"選{i}", picked == i)) picked = i;
            }
            if (SettingsUi.Button("重設")) resets++;
            SettingsUi.Checkbox("開關", ref on);
        });
        ui.Click("選2");
        Assert.That((picked, resets, on), Is.EqualTo((2, 0, false)));
        Assert.That(Panel.Form.Items.Where(item => item.On).Select(item => item.Label), Is.EqualTo(new[] { "選2" }));
        ui.Click("重設");
        ui.Click("開關");
        Assert.That((picked, resets, on), Is.EqualTo((2, 1, true)));
        ui.Click("開關");
        Assert.That(on, Is.False);
        Assert.That(ui.GameMouse, Is.Empty);
    }

    [Test]
    public void AClickLetGoElsewhereDoesNothing()
    {
        var used = 0;
        Show(() =>
        {
            if (SettingsUi.Button("甲")) used++;
            if (SettingsUi.Button("乙")) used++;
        });
        ui.MoveTo("甲");
        ui.Press();
        ui.MoveTo("乙");
        ui.Release();
        ui.Settle();
        Assert.That(used, Is.Zero);
    }

    [Test]
    public void ADisabledControlCannotBeUsed()
    {
        var (used, at, value, on) = (0, 0, 1f, false);
        Show(() =>
        {
            SettingsUi.BeginDisabled();
            if (SettingsUi.Button("按鈕") || SettingsUi.RadioButton("單選", false) || SettingsUi.CollapsingHeader("標題")) used++;
            SettingsUi.Checkbox("開關", ref on);
            SettingsUi.Combo("下拉", ref at, ["甲", "乙"], 2);
            SettingsUi.SliderFloat("數值", ref value, 0f, 3f, "%.0f");
            SettingsUi.EndDisabled();
        });
        foreach (var item in Panel.Form.Items.ToArray()) ui.Click(item.Id);
        Assert.That((used, at, value, on, Panel.OpenDropdown), Is.EqualTo((0, 0, 1f, false, (string?)null)));
    }

    [Test]
    public void ADropdownPicksAnOptionAndClosesWithoutPickingOnAClickOutside()
    {
        var at = 0;
        Show(() => SettingsUi.Combo("下拉", ref at, ["甲", "乙", "丙", "丁"], 4));
        ui.Click("下拉");
        Assert.That(Panel.OpenDropdown, Is.EqualTo("下拉"));
        ui.Click("option:2");
        Assert.That((at, Panel.OpenDropdown), Is.EqualTo((2, (string?)null)));
        ui.Click("下拉");
        ui.MoveTo(ui.Target.Position + new Vector2(200f, 20f));
        ui.Press();
        ui.Release();
        ui.Settle();
        Assert.That((at, Panel.OpenDropdown), Is.EqualTo((2, (string?)null)));
    }

    // The settings are often short, and the list has to fit inside the window's own picture.
    [Test]
    public void AShortWindowGrowsForAnOpenListAndShrinksAfter()
    {
        var at = 0;
        var options = Enumerable.Range(0, 12).Select(i => $"選項 {i}").ToArray();
        Show(() => SettingsUi.Combo("下拉", ref at, options, options.Length));
        var before = Panel.VisibleHeight;
        ui.Click("下拉");
        Assert.That(Panel.VisibleHeight, Is.GreaterThan(before + 100f));
        Assert.That(Panel.AreaOf("popup")!.Value.Bottom, Is.LessThanOrEqualTo(Panel.VisibleHeight));
        ui.MoveTo("option:1");
        ui.Wheel(-20f);
        ui.Click("option:11");
        Assert.That((at, Panel.VisibleHeight), Is.EqualTo((11, before)));
    }

    [Test]
    public void AnOpenListOutlastsAShortTripOffTheWindowAndNoMore()
    {
        var at = 0;
        Show(() => SettingsUi.Combo("下拉", ref at, ["甲", "乙"], 2));
        ui.Click("下拉");
        var option = ui.CenterOf("option:1");
        ui.MoveTo(new Vector2(5f, 5f));
        for (var i = 0; i < 10; i++) ui.Frame();
        ui.MoveTo(option);
        ui.Press();
        ui.Release();
        ui.Settle();
        Assert.That(at, Is.EqualTo(1));
        ui.Click("下拉");
        ui.MoveTo(new Vector2(5f, 5f));
        for (var i = 0; i < 25; i++) ui.Frame();
        Assert.That(Panel.OpenDropdown, Is.Null);
    }

    [Test]
    public void AnOpenListClosesWhenItsFieldIsLockedOrItsOptionsChange([Values] bool locked)
    {
        var (at, off, options) = (0, false, new[] { "甲", "乙" });
        Show(() =>
        {
            SettingsUi.BeginDisabled(off);
            SettingsUi.Combo("下拉", ref at, options, options.Length);
            SettingsUi.EndDisabled();
        });
        ui.Click("下拉");
        if (locked) off = true;
        else options = ["丙", "丁"];
        ui.Settle();
        Assert.That(Panel.OpenDropdown, Is.Null);
    }

    [Test]
    public void ASliderFollowsThePointerToBothEndsAndKeepsItOffTheWindow()
    {
        var value = 10f;
        Show(() => SettingsUi.SliderFloat("數值", ref value, 0f, 100f, "%.0f"));
        ui.MoveTo("數值");
        ui.Press();
        ui.Frame();
        Assert.That(value, Is.EqualTo(50f).Within(1f));
        var y = ui.Mouse.Y;
        ui.MoveTo(new Vector2(ui.Mouse.X + 900f, y));
        ui.Frame();
        Assert.That(value, Is.EqualTo(100f));
        ui.MoveTo(new Vector2(0f, y));
        ui.Frame();
        Assert.That(value, Is.Zero);
        ui.Release();
        ui.MoveTo("數值");
        ui.Settle();
        Assert.That(value, Is.Zero, "let go");
        Assert.That(ui.ButtonStuck, Is.False);
        Assert.That(ui.GameMouse, Is.Empty);
    }

    [Test]
    public void ADraggedSliderSetsOnlyTheScenarioItWasDraggedIn([Values("same frame", "switched", "closed, then switched")] string order)
    {
        Pick("FruP2UsurperScenario");
        var dragged = (FruPracticeResources)ui.Main.SelectedScenario!.SettingsOverrides!;
        ui.Open();
        ui.MoveTo(Panel.Form.Items.First(item => item.Kind == SettingKind.Slider).Id);
        ui.Press();
        Assert.That(dragged.StartingHpPercent, order == "same frame" ? Is.LessThan(100f) : Is.Positive);
        if (order.StartsWith("closed"))
        {
            ui.Target.IsOpen = false;
            ui.Release();
        }
        Pick("FruP3OracleScenario");
        ui.Open();
        Assert.That(((FruPracticeResources)ui.Main.SelectedScenario!.SettingsOverrides!).StartingHpPercent, Is.EqualTo(100f));
    }

    [Test]
    public void TheTitleFollowsTheMenuTheScenarioWasPickedFrom()
    {
        var items = View.Read().Zones.SelectMany(zone => zone.Groups).SelectMany(group => group.Items).Where(item => item.Scenario.GetType().Name == "UmadP1TeleTrouncingScenario").ToArray();
        View.Select(items.Single(item => !item.Japan));
        ui.Open();
        var before = Panel.ScenarioTitle;
        View.Select(items.Single(item => item.Japan));
        ui.Settle();
        Assert.That((Panel.ScenarioTitle, Panel.ScenarioTitle == before), Is.EqualTo((View.ScenarioTitle, false)));
    }

    [Test]
    public void AHeaderFoldsWhatIsUnderIt()
    {
        Show(() =>
        {
            if (SettingsUi.CollapsingHeader("更多"))
                for (var i = 0; i < 4; i++) SettingsUi.Text($"內容 {i}");
        });
        var folded = Panel.VisibleHeight;
        ui.Click("更多");
        Assert.That(Panel.VisibleHeight, Is.GreaterThan(folded));
        ui.Click("更多");
        Assert.That(Panel.VisibleHeight, Is.EqualTo(folded));
    }

    [Test]
    public void HoveringShowsAControlsExplanation()
    {
        Show(() =>
        {
            SettingsUi.Button("甲");
            if (SettingsUi.IsItemHovered()) SettingsUi.SetTooltip("說明");
        });
        Assert.That(Panel.Form.Tooltip, Is.Null);
        ui.MoveTo("甲");
        ui.Settle();
        Assert.That(Panel.Form.Tooltip, Is.EqualTo("說明"));
    }

    [Test]
    public void OptionsThatDoNotFitCarryOnUnderneath()
    {
        var picked = 0;
        Show(() =>
        {
            SettingsUi.BeginGrid();
            SettingsUi.GridRow("很多選項");
            for (var i = 0; i < 20; i++)
            {
                if (i > 0) SettingsUi.SameLine();
                if (SettingsUi.RadioButton($"選項 {i}", picked == i)) picked = i;
            }
            SettingsUi.EndGrid();
        });
        var areas = Enumerable.Range(0, 20).Select(i => Panel.AreaOf($"選項 {i}")!.Value).ToArray();
        Assert.That(areas.Max(area => area.Right), Is.LessThan(ScenarioSettingsPanel.PanelWidth - 16f));
        Assert.That(areas.Select(area => area.Y).Distinct().Count(), Is.GreaterThan(1));
        for (var i = 0; i < 20; i++)
            for (var j = 0; j < i; j++) Assert.That(areas[i].IntersectsWith(areas[j]), Is.False, $"{i} and {j}");
        ui.Click("選項 19");
        Assert.That(picked, Is.EqualTo(19));
    }

    [Test]
    public void LongSettingsScrollToTheLastOne()
    {
        var picked = -1;
        Show(() =>
        {
            for (var i = 0; i < 60; i++)
                if (SettingsUi.RadioButton($"選項 {i}", picked == i)) picked = i;
        });
        Assert.That(Panel.VisibleHeight, Is.EqualTo(ScenarioSettingsPanel.MaxHeight));
        ui.MoveTo("選項 3");
        ui.Wheel(-200f);
        Assert.That(Panel.Scroll, Is.EqualTo(Panel.ScrollRange));
        ui.Click("選項 59");
        Assert.That(picked, Is.EqualTo(59));
    }

    [Test]
    public void AControlThatGoesAwayWhileHeldIsNotUsed()
    {
        var (used, gone) = (0, false);
        Show(() =>
        {
            if (!gone && SettingsUi.Button("甲")) used++;
            if (SettingsUi.Button("乙")) used++;
        });
        ui.MoveTo("甲");
        ui.Press();
        gone = true;
        ui.Frame();
        ui.Release();
        ui.Settle();
        Assert.That(used, Is.Zero);
    }

    [Test]
    public void AnotherScenarioStartsAtTheTopWithNothingOpen()
    {
        Pick("FruP4UsurperAndOracleScenario");
        ui.Open();
        ui.MoveTo("header");
        ui.MoveTo(ui.Mouse + new Vector2(0f, 200f));
        ui.Wheel(-200f);
        Assert.That(Panel.Scroll, Is.GreaterThan(0f));
        Pick("FruP2DiamondDustScenario");
        ui.Settle();
        ui.Click(Panel.Form.Items.First(item => item.Kind == SettingKind.Combo).Id);
        Assert.That(Panel.OpenDropdown, Is.Not.Null);
        Pick("FruP4UsurperAndOracleScenario");
        ui.Settle();
        Assert.That((Panel.Scroll, Panel.OpenDropdown), Is.EqualTo((0f, (string?)null)));
    }

    [Test]
    public void WithNoScenarioItSaysWhatToDo()
    {
        ui.Open();
        Assert.That(ui.Main.SelectedScenario, Is.Null);
        Assert.That(Panel.Form.Items.Single().Label, Does.StartWith("先在練習面板選擇"));
    }

    [Test]
    public void ACustomSetLocksTheSettingsUntilItEnds()
    {
        Pick("FruP2DiamondDustScenario");
        ui.Open();
        Assert.That(Panel.Form.Items.All(item => item.Enabled), Is.True);
        var set = typeof(PracticeLoop).GetField("set", BindingFlags.Instance | BindingFlags.NonPublic)!;
        set.SetValue(Plugin.Practice, new[] { new RunScenarioParams(ui.Main.SelectedScenario!, new LocalPartyProvider(), 0, 0, 1) });
        ui.Settle();
        Assert.That(Panel.Form.Items[0].Label, Is.EqualTo("連續練習進行中，結束後才能更改。"));
        Assert.That(Panel.Form.Items.Skip(1).Any(item => item.Enabled), Is.False);
        Plugin.Practice.CancelSet();
        ui.Settle();
        Assert.That(Panel.Form.Items.All(item => item.Enabled), Is.True);
    }

    private void Host(bool host)
    {
        typeof(MultiplayerManager).GetProperty(nameof(MultiplayerManager.IsHost))!.SetValue(Plugin.Multiplayer, host);
        typeof(MultiplayerManager).GetProperty(nameof(MultiplayerManager.SessionCode))!.SetValue(Plugin.Multiplayer, "TEST");
        Show(() => ScenarioSettings.Draw(ui.Main.SelectedScenario, inSession: true));
    }

    [Test]
    public void TheHostSetsEachPlayersMechanicAndARunLocksIt()
    {
        Pick("UmadP3LimitCutScenario");
        Host(true);
        var fightWide = Panel.Form.Items.Count;
        ui.MoveTo("header");
        ui.MoveTo(ui.Mouse + new Vector2(0f, 200f));
        ui.Wheel(-200f);
        ui.Click("為每位玩家指定機制");
        Assert.That(Panel.Form.Items, Has.Count.GreaterThan(fightWide));
        Assert.That(Panel.Form.Items.Single(item => item.Options.Count == 8 && item.Options[0].StartsWith("MT — ")).Options, Has.All.EndsWith("模擬隊友"));

        Plugin.Multiplayer.Session.Started = true;
        ui.Settle();
        Assert.That(Panel.Form.Items[0].Label, Does.StartWith("戰鬥進行中無法更改"));
        var plan = Panel.Form.Items.ToList().FindIndex(item => item.Label.StartsWith("Thunder III"));
        Assert.That(Panel.Form.Items.Take(plan).Any(item => item.Enabled && item.Kind is not (SettingKind.Text or SettingKind.Separator)), Is.False);
        Assert.That(Panel.Form.Items.Skip(plan).All(item => item.Enabled), Is.True, "the tank plan is read as it happens");
    }

    [Test]
    public void AGuestReadsWhatTheHostSetAndCanChangeNothing()
    {
        Pick("UmadP3LimitCutScenario");
        Host(false);
        Assert.That(Panel.Form.Items.Single().Label, Is.EqualTo("由主持人設定，目前全部隨機。"));
        Plugin.Multiplayer.Session.ScenarioSettings = ["Number: MT 1, OT 2"];
        ui.Settle();
        Assert.That(Panel.Form.Items.Select(item => (item.Kind, item.Label)), Is.EqualTo(new[] { (SettingKind.Text, "由主持人設定："), (SettingKind.Text, "・編號：MT 1、OT 2") }));
    }

    [Test]
    public void AScenarioNotMadeForSessionsSaysSo()
    {
        var item = View.Read().Zones.SelectMany(zone => zone.Groups).SelectMany(group => group.Items).First(i => !i.Scenario.SupportsMultiplayer);
        View.Select(item);
        Host(true);
        Assert.That(Panel.Form.Items.Single().Label, Is.EqualTo("這個場景不支援多人練習。"));
    }

    [TestCase("Yes, No", "是、否")]
    [TestCase("MT Yes, H1 No", "MT 是、H1 否")]
    [TestCase("MT P1 to P2, OT Full phase", "MT P1 到 P2、OT 完整階段")]
    public void ValuesAreTranslatedWithoutTheirSeats(string text, string shown) => Assert.That(SettingsGrid.Values(text), Is.EqualTo(shown));

    // The same words are action and status names, which stay in English where a mistake is explained.
    [TestCase("Fire", "火")]
    [TestCase("Aero", "風")]
    [TestCase("Headwind", "逆風")]
    [TestCase("Tailwind", "順風")]
    [TestCase("Bait", "誘導")]
    [TestCase("Tether", "連線")]
    [TestCase("Assignment", "分工")]
    [TestCase("Order", "順序")]
    [TestCase("Rotation", "旋轉")]
    public void AWordSharedWithAnActionIsTranslatedOnlyAsASetting(string word, string shown)
    {
        Assert.That(SettingsGrid.Values($"MT {word}, {word}"), Is.EqualTo($"MT {shown}、{shown}"));
        Pick("UmadP3LimitCutScenario");
        Plugin.Multiplayer.Session.ScenarioSettings = [$"{word}: H1 {word}"];
        Host(false);
        Assert.That(Panel.Form.Items[^1].Label, Is.EqualTo($"・{shown}：H1 {shown}"));
        Assert.That(IssueRow.TextOf(new RunIssue(1f, "") { Target = "Bot", Reason = word }), Is.EqualTo($"Bot　{word}"));
    }

    [TestCase("MT, OT all want it, but only one player gets it.", "MT, OT all want it, but only one player gets it.")]
    [TestCase("MT, H1 Full phase", "MT, H1 完整階段")]
    [TestCase("Full phase", "完整階段")]
    public void AProblemIsTranslatedWithoutItsSeats(string text, string shown) => Assert.That(SettingsGrid.Problem(text), Is.EqualTo(shown));

    // The host's summary is shown in the same words.
    [Test]
    public void TheSymbolsReadAsShapesAndKeepTheirOrder()
    {
        Pick("TopP2PartySynergyScenario");
        ui.Open();
        var symbols = Panel.Form.Items.Where(item => item.Id.EndsWith("##symbol")).ToArray();
        Assert.That(symbols.Select(item => item.Label), Is.EqualTo(new[] { "隨機", "叉形", "方形", "圓形", "三角形" }));
        ui.Click(symbols[2].Id);
        Assert.That(((TopP2PartySynergyStateOverrides)ui.Main.SelectedScenario!.SettingsOverrides!).Symbol.Mine, Is.EqualTo(PlaystationSymbol.Square));
    }
}
