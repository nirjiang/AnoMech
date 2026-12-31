using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Localization;
using AnoMech.Multiplayer;
using AnoMech.NativeUi;
using AnoMech.Scenarios;
using AnoMech.Windows;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Tests.NativeUi;

public class NativePracticeWindowTests
{
    private NativeUiHarness ui = null!;

    [SetUp]
    public void SetUp() => ui = new NativeUiHarness();

    [TearDown]
    public void TearDown() => ui.Dispose();

    private PracticeViewState State => ((IPracticeView)ui.View).Read();

    private MenuItem Pick(string zone, string label)
    {
        var item = State.Zones.Single(z => z.Name == zone).Groups.SelectMany(g => g.Items).First(i => i.Label == label);
        ((IPracticeView)ui.Main).Select(item);
        return item;
    }

    private void Start(MenuItem item)
    {
        Plugin.Game.StartScenario(new RunScenarioParams(item.Scenario, new LocalPartyProvider(), 0, 0, 1));
        ui.Fake.Frame(1f / 60f, Plugin.Game.Tick);
        ui.Settle();
    }

    [Test]
    public void TheMenuListsEveryScenarioOfTheOriginalMenuOnce()
    {
        var menu = new ScenarioRegionMenu(Plugin.Game.Catalog);
        var listed = State.Zones.SelectMany(z => z.Groups).SelectMany(g => g.Items).ToArray();
        Assert.That(listed.Select(i => i.Scenario).Distinct(), Is.EquivalentTo(Plugin.Game.Catalog.Scenarios.Select(menu.Primary).Distinct()));
        Assert.That(listed, Is.Unique);
        Assert.That(listed, Has.Length.EqualTo(52));
        Assert.That(State.Zones.Select(z => z.Name), Is.Unique);
        Assert.That(State.Zones, Has.All.Matches<MenuZone>(z => z.Groups.SelectMany(g => g.Items).Select(PracticePanel.ItemId).Distinct().Count() == z.Groups.Sum(g => g.Items.Count)));
    }

    [Test]
    public void EveryScenarioCanBePickedAndEveryStratListedSelectsItself()
    {
        foreach (var item in State.Zones.SelectMany(z => z.Groups).SelectMany(g => g.Items).ToArray())
        {
            ((IPracticeView)ui.Main).Select(item);
            Assert.That(State.Selected, Is.EqualTo(item), item.Label);
            Assert.That(State.Title, Is.Not.Empty);
            var strats = State.Strats;
            for (var i = 0; i < strats.Count; i++)
            {
                ((IPracticeView)ui.Main).SelectStrat(i);
                Assert.That(State.Strat, Is.EqualTo(i), $"{item.Label}: {strats[i]}");
                var selection = ui.Main.Selection!;
                Assert.That(strats[i], Does.EndWith(selection.Scenario.AiStrats[selection.Strat!.Value].Name));
                Assert.That(State.Selected, Is.EqualTo(item));
            }
        }
    }

    [Test]
    public void ClickingAZoneThenAScenarioSelectsItInTheOriginalWindowToo()
    {
        ui.Open();
        ui.Click("zone-row:The Weapon's Refrain");
        ui.Click(PracticePanel.ItemId(State.Zones.SelectMany(z => z.Groups).SelectMany(g => g.Items).Single(i => i.Label == "P1 Garuda Complete")));
        Assert.That(ui.Main.SelectedScenario!.DisplayName(), Is.EqualTo("P1 Garuda Complete"));
        Assert.That(Plugin.Config.LastSelectedScenario, Is.EqualTo(ui.Main.SelectedScenario!.FullName()));
        Assert.That(ui.GameMouse, Is.Empty);
    }

    [Test]
    public void EveryNameFitsItsPlaceWithoutBeingCut()
    {
        using var canvas = new NativeCanvas();
        foreach (var zone in State.Zones.ToArray())
        {
            Assert.That(canvas.Measure(ZhTw.Text(zone.Name), 13.5f, bold: true).Width, Is.LessThan(PracticePanel.ZoneNameWidth), zone.Name);
            foreach (var item in zone.Groups.SelectMany(g => g.Items).ToArray())
            {
                ((IPracticeView)ui.Main).Select(item);
                Assert.That(canvas.Measure(ZhTw.Text(item.Label), 13f).Width, Is.LessThan(PracticePanel.ItemNameWidth), item.Label);
                Assert.That(canvas.Measure(State.Title, 22f, bold: true).Width, Is.LessThan(PracticePanel.TitleWidth), State.Title);
                if (State.Description is { } description)
                    Assert.That(canvas.Measure(ZhTw.Text(description), PracticePanel.DescriptionSize, wrapWidth: PracticePanel.TitleWidth).Height, Is.LessThan(PracticePanel.DescriptionHeight), description);
                foreach (var strat in State.Strats)
                    Assert.That(canvas.Measure(strat, 13f, wrapWidth: PracticePanel.StratNameWidth).Height, Is.LessThan(PracticePanel.FieldBoxHeight), strat);
            }
        }
    }

    [Test]
    public void ReleasingOffTheControlCancelsTheClick()
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.Open();
        ui.MoveTo("god-mode");
        ui.Press();
        ui.MoveTo("auto-restart");
        ui.Release();
        Assert.That(Plugin.Practice.AutoRestart, Is.False);
        Assert.That(Plugin.Config.KeepGoingAfterHits, Is.False);
    }

    [Test]
    public void SwitchesWriteTheExistingSettingsAndFollowThem()
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.Open();
        ui.Click("god-mode");
        ui.Click("auto-restart");
        Assert.That((Plugin.Config.KeepGoingAfterHits, Plugin.Practice.AutoRestart), Is.EqualTo((true, true)));

        var before = ui.Uploads;
        Plugin.Practice.AutoRestart = false;
        ui.Settle();
        Assert.That(ui.Uploads, Is.GreaterThan(before), "a change made elsewhere is redrawn");
        ui.Click("auto-restart");
        Assert.That(Plugin.Practice.AutoRestart, Is.True);
    }

    [Test]
    public void MistakesAreCountedOnTheirButtonAndShownOnlyOnceItIsPressed()
    {
        var item = Pick("The Weapon's Refrain", "P1 Garuda Complete");
        Plugin.Config.KeepGoingAfterHits = true;
        ui.Open();
        void Mistake()
        {
            Plugin.Game.Kill(Plugin.Game.Player!, "test");
            ui.Settle();
        }
        Plugin.Game.ZoneIn(item.Scenario.Phase.Zone, SessionMode.Local);
        Start(item);
        Assert.That((State.IssueCount, ui.Main.ShowPracticeIssues), Is.EqualTo((0, false)));
        var before = ui.Uploads;
        Mistake();
        Mistake();
        Assert.That((State.IssueCount, ui.Main.ShowPracticeIssues), Is.EqualTo((2, false)));
        Assert.That(ui.Uploads, Is.GreaterThan(before), "the new count is drawn");

        ui.Click("issues");
        Assert.That(ui.Main.ShowPracticeIssues, Is.True);
        Assert.That(Plugin.Config.KeepGoingAfterHits, Is.True, "the button is not the switch behind it");
        Mistake();
        Assert.That((State.IssueCount, ui.Main.ShowPracticeIssues), Is.EqualTo((3, true)));
        Start(item);
        Assert.That((State.IssueCount, ui.Main.ShowPracticeIssues), Is.EqualTo((0, true)), "a restart keeps it open");
        ui.Click("issues");
        Assert.That(ui.Main.ShowPracticeIssues, Is.False, "it still closes with nothing to show");
        Start(item);
        Mistake();
        Assert.That((State.IssueCount, ui.Main.ShowPracticeIssues), Is.EqualTo((1, false)), "a restart keeps it closed");
    }

    [Test]
    public void ASessionTurnsGodModeAndItsMistakesOffWithoutChangingTheSetting()
    {
        var item = Pick("The Weapon's Refrain", "P1 Garuda Complete");
        Plugin.Config.KeepGoingAfterHits = true;
        Plugin.Game.ZoneIn(item.Scenario.Phase.Zone, SessionMode.Local);
        Start(item);
        Plugin.Game.Kill(Plugin.Game.Player!, "test");
        ui.Open();
        Assert.That((State.GodMode, State.IssueCount), Is.EqualTo((true, 1)));

        var relay = new TestRelay(11, _ => TestRelay.Perfect);
        using var manager = new MultiplayerManager { RelayFactory = relay.Connect, Time = relay.Time };
        DalamudServices.Install(nameof(Plugin.Multiplayer), manager);
        manager.JoinSession(TestRelay.Address, "TESTRM");
        ui.Settle();
        ui.Click("god-mode");
        ui.Click("issues");
        Assert.That((State.GodMode, State.IssueCount, ui.Main.ShowPracticeIssues), Is.EqualTo((false, 0, false)));
        Assert.That(Plugin.Config.KeepGoingAfterHits, Is.True);

        manager.LeaveSession();
        Assert.That(State.GodMode, Is.True);
    }

    [Test]
    public void DropdownsChooseTheRoleAndTheStrat()
    {
        Pick("Futures Rewritten", "Diamond Dust");
        ui.Open();
        ui.Click("role");
        Assert.That(ui.Panel.OpenDropdown, Is.EqualTo("role"));
        ui.Click("option:4");
        Assert.That(ui.Panel.OpenDropdown, Is.Null);
        Assert.That(ui.Main.Selection!.RoleOverride, Is.EqualTo((PartyRole)3));

        var jp = State.Strats.ToList().FindLastIndex(name => name.StartsWith("JP", StringComparison.Ordinal));
        ui.Click("strat");
        ui.MoveTo("popup");
        ui.Wheel(-20f);
        ui.Click($"option:{jp}");
        Assert.That(State.Strat, Is.EqualTo(jp));
        Assert.That(ui.Main.Selection!.Scenario.AiStrats[ui.Main.Selection.Strat!.Value].Group, Does.StartWith("JP"));
    }

    [Test]
    public void AnOpenDropdownCoversWhatIsBehindItAndClosesOnAnOutsideClick()
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.Open();
        var start = ui.CenterOf("start");
        ui.View.Change = state => state with { StartLock = null };
        ui.Settle();
        ui.Click("role");
        ui.MoveTo(start);
        ui.Press();
        ui.Release();
        Assert.That(ui.Panel.OpenDropdown, Is.Null);
        Assert.That(ui.View.Starts, Is.Zero);
    }

    [Test]
    public void AnOpenDropdownOutlivesABriefTripOffTheWindowButNotALongOne()
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.Open();
        ui.Click("role");
        for (var trip = 0; trip < 3; trip++)
        {
            ui.MoveTo(new Vector2(5f, 5f));
            for (var i = 0; i < 12; i++) ui.Frame();
            Assert.That(ui.Panel.OpenDropdown, Is.EqualTo("role"));
            ui.MoveTo("option:4");
        }
        ui.Click("option:4");
        Assert.That(ui.Main.Selection!.RoleOverride, Is.EqualTo((PartyRole)3));

        ui.Click("role");
        ui.MoveTo(new Vector2(5f, 5f));
        ui.Settle();
        ui.Frame();
        Assert.That(ui.Panel.OpenDropdown, Is.Null);
    }

    [Test]
    public void TheWheelAndTheScrollbarMoveTheMenuWithinItsEnds()
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.Open();
        ui.Click("zone-row:Futures Rewritten");
        ui.MoveTo("zone-row:Futures Rewritten");
        ui.Wheel(-2f);
        var scrolled = ui.Panel.MenuScroll;
        Assert.That(scrolled, Is.GreaterThan(0f));
        ui.Wheel(-100f);
        var end = ui.Panel.MenuScroll;
        Assert.That(end, Is.GreaterThan(scrolled));
        ui.Wheel(-1f);
        Assert.That(ui.Panel.MenuScroll, Is.EqualTo(end));

        ui.MoveTo("menu-bar");
        ui.Press();
        ui.MoveTo(ui.Mouse - new Vector2(0f, 900f));
        ui.Release();
        Assert.That(ui.Panel.MenuScroll, Is.Zero);
        Assert.That(ui.GameMouse, Is.Empty);
    }

    [Test]
    public void TheHeaderDragsTheWindowAndKeepsItReachable()
    {
        ui.Open();
        var from = ui.Window.Position;
        ui.MoveTo("header");
        ui.Press();
        ui.MoveTo(ui.Mouse + new Vector2(120f, -60f));
        Assert.That(ui.Window.Position, Is.EqualTo(from + new Vector2(120f, -60f)));
        ui.MoveTo(new Vector2(-4000f, 9000f));
        ui.Release();
        Assert.That(ui.Window.Position.X, Is.GreaterThan(-PracticePanel.Width));
        Assert.That(ui.Window.Position.Y, Is.LessThanOrEqualTo(1080f - PracticePanel.HeaderHeight));
        Assert.That(ui.ButtonStuck, Is.False);
        Assert.That(ui.GameMouse, Is.Empty);
        ui.Frame();
        Assert.That(ImGui.GetIO().WantCaptureMouse, Is.False);
    }

    [Test]
    public void TheMouseIsTheGamesAgainAFrameAfterItLeaves()
    {
        ui.Open();
        ui.MoveTo("header");
        Assert.That(ImGui.GetIO().WantCaptureMouse, Is.True);
        ui.MoveTo(new Vector2(5f, 5f));
        ui.Frame();
        Assert.That(ImGui.GetIO().WantCaptureMouse, Is.False);
        ui.Press();
        ui.Release();
        ui.Wheel(1f);
        Assert.That(ui.GameMouse, Is.EqualTo(new[] { "down", "up", "wheel" }));
    }

    [Test]
    public void ClosingWhileAButtonIsHeldSwallowsItsReleaseAndThenLetsGo([Values] bool failed)
    {
        ui.Open();
        ui.MoveTo("header");
        ui.Press();
        if (failed) ui.View.Change = _ => throw new InvalidOperationException("no view");
        else ui.Window.IsOpen = false;
        for (var i = 0; i < 5; i++) ui.Frame();
        ui.Release();
        ui.Frame();
        Assert.That(ui.ButtonStuck, Is.False);
        Assert.That(ui.GameMouse, Is.Empty);
        Assert.That(ImGui.GetIO().WantCaptureMouse, Is.False);
        ui.Press();
        Assert.That(ui.GameMouse, Is.EqualTo(new[] { "down" }));
    }

    [Test]
    public void DisposingWhileAButtonIsHeldStillSwallowsItsRelease()
    {
        ui.Open();
        ui.MoveTo("header");
        ui.Press();
        ui.Window.Dispose();
        void Bare()
        {
            ImGui.NewFrame();
            ImGui.Render();
        }
        for (var i = 0; i < 5; i++) Bare();
        Assert.That(ImGui.GetIO().WantCaptureMouse, Is.True);
        ImGui.GetIO().AddMouseButtonEvent(0, false);
        Bare();
        Assert.That(ImGui.GetIO().WantCaptureMouse, Is.False);
        Assert.That(ui.LiveTextures, Is.Zero);
    }

    [Test]
    public void AnImGuiWindowOnTopKeepsItsOwnClicks()
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.Open();
        var target = ui.CenterOf("god-mode");
        ui.DrawImGuiWindow = () =>
        {
            ImGui.SetNextWindowPos(target - new Vector2(50f, 50f));
            ImGui.SetNextWindowSize(new Vector2(100f, 100f));
            ImGui.Begin("on top");
            ImGui.End();
        };
        ui.Settle();
        ui.MoveTo(target);
        ui.Frame();
        ui.Press();
        ui.Release();
        Assert.That(Plugin.Config.KeepGoingAfterHits, Is.False);
        Assert.That(ui.GameMouse, Is.Empty);
    }

    [Test]
    public void ItRepaintsOnlyWhenSomethingChangesAndFreesReplacedTextures()
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.Open();
        var settled = ui.Uploads;
        for (var i = 0; i < 100; i++) ui.Frame();
        Assert.That(ui.Uploads, Is.EqualTo(settled));
        ui.MoveTo("start");
        ui.Settle();
        Assert.That(ui.Uploads, Is.GreaterThan(settled));
        Assert.That(ui.LiveTextures, Is.EqualTo(1));
    }

    [Test]
    public void TheWaymarkListChoosesTheLayoutAndAFixedOneIsOnlyShown()
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.Open();
        ui.Click("waymark");
        ui.Click("option:1");
        Assert.That((State.Waymark, ui.Main.Selection!.Waymark), Is.EqualTo((1, 1)));
        ui.View.Change = state => state with { WaymarkLock = "鎖定" };
        ui.Settle();
        ui.Click("waymark");
        Assert.That(ui.Panel.OpenDropdown, Is.Null);
        ui.View.Change = state => state;

        Pick("The Omega Protocol", "P5 Delta");
        Assert.That(State.Waymarks, Is.Empty);
        var item = Pick("妖星亂舞", "P1 傳送陣");
        ui.Settle();
        Assert.That(State.Waymarks, Has.Count.EqualTo(1));
        Assert.That(ui.Panel.AreaOf("waymark"), Is.Null);
        Assert.That(item.Scenario.Phase.Zone.WaymarkPresets[ui.Main.Selection!.Waymark], Is.SameAs(WaymarkPresets.Zenith));
    }

    [Test]
    public void ChangingTheWaymarksInTheInstancePlacesThem()
    {
        var item = Pick("The Weapon's Refrain", "P1 Garuda Complete");
        Plugin.Game.ZoneIn(item.Scenario.Phase.Zone, SessionMode.Local);
        Start(item);
        ui.Open();
        var placed = new RecordedWaymarks();
        Natives.Waymarks = placed;
        ui.Click("waymark");
        ui.Click("option:1");
        Assert.That(placed.Last, Is.EqualTo(item.Scenario.Phase.Zone.WaymarkPresets[1].Markers.Select(marker => marker.Slot)));
    }

    private sealed class RecordedWaymarks : IWaymarks
    {
        public WaymarkSlot[] Last { get; private set; } = [];

        public bool Place(IReadOnlyList<(WaymarkSlot Slot, Vector3 Position)> markers)
        {
            Last = markers.Select(marker => marker.Slot).ToArray();
            return true;
        }

        public void ClearAll() { }
    }

    [Test]
    public void SoloIsOfferedWhereSupportedAndLockedDuringARun()
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.Open();
        Assert.That(ui.Panel.AreaOf("solo"), Is.Null);
        var item = Pick("Futures Rewritten", "Fulgent Blade");
        ui.Settle();
        ui.Click("solo");
        Assert.That(State.Solo, Is.True);
        Plugin.Game.ZoneIn(item.Scenario.Phase.Zone, SessionMode.Local);
        Start(item);
        Assert.That(State.SoloLock, Is.Not.Null);
        ui.Click("solo");
        Assert.That(State.Solo, Is.True);
    }

    [Test]
    public void ASetShowsItsProgressAndCanBeStoppedBetweenItsRuns()
    {
        var item = Pick("The Weapon's Refrain", "P1 Garuda Complete");
        Plugin.Practice.StartSet([new RunScenarioParams(item.Scenario, new LocalPartyProvider(), 0, 0, 1), new RunScenarioParams(item.Scenario, new LocalPartyProvider(), 0, 0, 1)]);
        ui.View.Change = state => state with { CanStopSet = false };
        ui.Open();
        Assert.That(State.SetProgress, Is.EqualTo("連續練習 1 / 2"));
        Assert.That(State.RoleLock ?? State.StratLock ?? State.WaymarkLock, Is.Not.Null);
        Assert.That(ui.Panel.AreaOf("stop-set"), Is.Null);
        ui.View.Change = state => state with { CanStopSet = true };
        ui.Settle();
        ui.Click("stop-set");
        Assert.That(Plugin.Practice.InSet, Is.False);
        Assert.That(State.SetProgress, Is.Null);
        Plugin.Practice.CancelSet("已完成全部 2 段練習。");
        Assert.That(State.SetMessage, Is.EqualTo("已完成全部 2 段練習。"));
    }

    [Test]
    public void TheStreakIsShown()
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.Open();
        var before = ui.Uploads;
        ui.View.Change = state => state with { Streak = 12 };
        ui.Settle();
        Assert.That(ui.Uploads, Is.GreaterThan(before));
    }

    [Test]
    public void EveryFruScenarioIsDescribedOnTheCardAndUnderThePointer()
    {
        foreach (var item in State.Zones.Single(zone => zone.Name == "Futures Rewritten").Groups.SelectMany(group => group.Items).ToArray())
        {
            ((IPracticeView)ui.Main).Select(item);
            Assert.That(State.Description, Is.Not.Empty.And.EqualTo(item.Description));
        }
        Pick("Dancing Mad", "P3 Black Hole");
        Assert.That(State.Description, Does.Contain("Original"));
        Pick("妖星亂舞", "P3 黑洞");
        Assert.That(State.Description, Is.Null);
    }

#if DEBUG
    // A release build has no listed scenario that takes one.
    [Test]
    public void ASeedIsPastedClearedReusedAndCopied()
    {
        var item = Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.Open();
        Assert.That((State.Seed, State.CanReuseSeed), Is.EqualTo(("", false)));
        ui.Clipboard = " 1234 ";
        ui.Click("seed-paste");
        Assert.That(ui.Main.Selection!.Seed, Is.EqualTo(1234));
        ui.Clipboard = "not a seed";
        ui.Click("seed-paste");
        Assert.That(ui.Main.Selection!.Seed, Is.EqualTo(1234));
        ui.Click("seed-clear");
        Assert.That(ui.Main.Selection!.Seed, Is.Null);

        Plugin.Game.ZoneIn(item.Scenario.Phase.Zone, SessionMode.Local);
        Start(item);
        ui.Click("seed-reuse");
        Assert.That(ui.Main.Selection!.Seed, Is.EqualTo(1));
        ui.Click("seed-copy");
        Assert.That(ui.Clipboard, Is.EqualTo("1"));
    }

    [Test]
    public void ASetLocksTheSeedButStillLetsItBeCopied()
    {
        var item = Pick("The Weapon's Refrain", "P1 Garuda Complete");
        Plugin.Game.ZoneIn(item.Scenario.Phase.Zone, SessionMode.Local);
        Start(item);
        ui.Open();
        ui.Clipboard = "1234";
        ui.Click("seed-paste");
        var step = new RunScenarioParams(item.Scenario, new LocalPartyProvider(), 0, 0, 7);
        Plugin.Practice.StartSet([step, step]);
        ui.Settle();
        ui.Clipboard = "5678";
        foreach (var id in new[] { "seed-paste", "seed-clear", "seed-reuse" })
        {
            ui.Click(id);
            Assert.That(ui.Main.Selection!.Seed, Is.EqualTo(1234), id);
        }
        ui.Click("seed-copy");
        Assert.That(ui.Clipboard, Is.EqualTo(Plugin.Game.LastRun!.Seed.ToString()));

        Plugin.Practice.CancelSet("");
        ui.Settle();
        ui.Clipboard = "5678";
        ui.Click("seed-paste");
        Assert.That(ui.Main.Selection!.Seed, Is.EqualTo(5678));
    }
#endif

    [Test]
    public void TheOtherPartsOpenAndCloseInTheirOwnWindows([Values("custom-set", "multiplayer")] string id)
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.View.Change = state => state with { HasMultiplayer = true };
        ui.Open();
        var window = id == "custom-set" ? ui.Windows.CustomSet : ui.Windows.Multiplayer;
        ui.Click(id);
        Assert.That((window.IsOpen, window.Panel != null), Is.EqualTo((true, true)));
        ui.Click(id);
        Assert.That(window.IsOpen, Is.False);
    }

#if DEBUG
    [Test]
    public void TheDebugControlsWorkAndLockAsTheyDidInTheOriginalWindow()
    {
        ui.Open();
        ui.Click("bot-controls");
        ui.Click("speed-3");
        ui.Click("debug-tools");
        Assert.That((DebugBotControl.Enabled, Plugin.Game.EventTimeScale, ui.View.DebugToolToggles), Is.EqualTo((true, 3f, 1)));
        ui.View.Change = state => state with { BotControlsLock = "鎖定", SpeedLock = "鎖定" };
        ui.Settle();
        ui.Click("bot-controls");
        ui.Click("speed-1");
        Assert.That((DebugBotControl.Enabled, Plugin.Game.EventTimeScale), Is.EqualTo((true, 3f)));
        ui.View.Change = state => state;
        ui.Settle();
        ui.Click("bot-controls");
        ui.Click("speed-1");
        Assert.That((DebugBotControl.Enabled, Plugin.Game.EventTimeScale), Is.EqualTo((false, 1f)));
    }
#endif

    [Test]
    public void TheMechanicSettingsOpenAndCloseInTheirOwnWindow()
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.Open();
        ui.Click("scenario-settings");
        Assert.That(ui.Windows.ScenarioSettings.IsOpen, Is.True);
        ui.Click("scenario-settings");
        Assert.That(ui.Windows.ScenarioSettings.IsOpen, Is.False);
    }

    [Test]
    public void TheHeaderButtonOpensAndClosesTheSettings()
    {
        ui.Open();
        ui.MoveTo("settings");
        ui.Press();
        ui.Release();
        Assert.That(ui.Windows.Settings.IsOpen, Is.True);
        ui.Windows.Settings.IsOpen = false;
        ui.Settle();
        ui.Click("collapse");
        ui.Click("settings");
        Assert.That(ui.Windows.Settings.IsOpen, Is.True, "folded too");
    }

    [Test]
    public void TheStatusListsTheRunsMistakesWithOrWithoutGodMode()
    {
        var item = Pick("The Weapon's Refrain", "P1 Garuda Complete");
        Plugin.Game.ZoneIn(item.Scenario.Phase.Zone, SessionMode.Local);
        Start(item);
        ui.Open();
        ui.MoveTo("status");
        ui.Settle();
        var before = ui.Uploads;
        Plugin.Game.Kill(Plugin.Game.Player!, "test");
        ui.Settle();
        Assert.That((State.IssueCount, State.RunIssueCount), Is.EqualTo((0, 1)));
        Assert.That(ui.Uploads, Is.GreaterThan(before));
        ui.View.Change = state => state with { RunIssues = Enumerable.Range(0, 200).Select(i => new RunIssue(i, new string('誤', 60)) { Target = "Bot", Position = i % 2 == 0 ? "S 8.0y" : null }).ToArray(), RunIssueCount = 200 };
        Assert.DoesNotThrow(ui.Settle);
        Assert.That(ui.Window.IsOpen, Is.True);
    }

    [Test]
    public void NamesFromTheGameAreTranslatedOnlyWhereTheyAreShown()
    {
        foreach (var zone in State.Zones.Where(zone => zone.Name != "妖星亂舞"))
        {
            Assert.That(ZhTw.Text(zone.Name), Is.Not.EqualTo(zone.Name));
            foreach (var group in zone.Groups)
                if (group.Name is { } name) Assert.That(ZhTw.Text(name), Is.Not.EqualTo(name));
        }
        Pick("Futures Rewritten", "Full phase");
        Assert.That(State.ZoneName, Is.EqualTo("Futures Rewritten"));
        Assert.That(State.Title, Is.EqualTo("P1 完整階段"));
        Assert.That(Plugin.Config.LastSelectedScenario, Does.Contain("Futures Rewritten"));
        Pick("Futures Rewritten", "P1 to P2");
        Assert.That(State.Title, Is.EqualTo("P1 到 P2"));
    }

    [Test]
    public void DisabledControlsIgnoreClicksAndTheRunButtonsCallTheirActions()
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.View.Change = state => state with { StartLock = "請先進入旅館房間。", AutoRestartLock = "鎖定", StopLabel = null };
        ui.Open();
        ui.Click("start");
        ui.Click("auto-restart");
        Assert.That(ui.View.Starts, Is.Zero);
        Assert.That(Plugin.Practice.AutoRestart, Is.False);
        Assert.That(ui.Panel.AreaOf("stop"), Is.Null);

        ui.View.Change = state => state with { StartLock = null, StopLabel = "離開" };
        ui.Settle();
        ui.Click("start");
        ui.Click("stop");
        Assert.That((ui.View.Starts, ui.View.Stops), Is.EqualTo((1, 1)));
    }

    [Test]
    public void CloseAndCollapseFollowTheOriginalWindowsRules()
    {
        ui.Open();
        ui.Click("collapse");
        Assert.That(ui.Panel.Collapsed, Is.True);
        Assert.That(ui.Panel.VisibleHeight, Is.EqualTo(PracticePanel.HeaderHeight));

        ui.View.Change = state => state with { CanClose = false, CanCollapse = false };
        ui.Settle();
        Assert.That(ui.Panel.Collapsed, Is.False);
        Assert.That(ui.Panel.AreaOf("close"), Is.Null);
        Assert.That(ui.Panel.AreaOf("collapse"), Is.Null);

        ui.View.Change = state => state with { RunActive = true, AutoCollapse = true };
        ui.Settle();
        Assert.That(ui.Panel.Collapsed, Is.True);
        ui.View.Change = state => state with { RunActive = true, RunSettled = true, AutoCollapse = true };
        ui.Settle();
        Assert.That(ui.Panel.Collapsed, Is.False);

        ui.Click("close");
        Assert.That(ui.Window.IsOpen, Is.False);
        Assert.That(ImGui.GetIO().WantCaptureMouse, Is.False);
    }

    [Test]
    public void AnOpenDropdownClosesWhenThePanelCollapsesOrItsFieldGoes([Values("collapse", "role", "strat", "waymark", "unselected")] string change)
    {
        Pick("Futures Rewritten", "Diamond Dust");
        ui.Open();
        ui.Click(change is "strat" or "waymark" ? change : "role");
        Assert.That(ui.Panel.OpenDropdown, Is.Not.Null);
        ui.View.Change = state => change switch
        {
            "collapse" => state with { RunActive = true, AutoCollapse = true },
            "role" => state with { InSession = true, Roles = [] },
            "strat" => state with { Strats = [] },
            "waymark" => state with { Waymarks = [] },
            _ => new PracticeViewState { Version = state.Version, Zones = state.Zones },
        };
        Assert.DoesNotThrow(ui.Settle);
        Assert.That(ui.Window.IsOpen, Is.True);
        Assert.That(ui.Panel.OpenDropdown, Is.Null);
    }

    [Test]
    public void AFailedDrawClosesThePanelOnceFreesItAndGivesTheMouseBack([Values] bool upload)
    {
        var log = TraceLog.Create(() => 0f);
        DalamudServices.Install(nameof(Plugin.Log), log);
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.Open();
        ui.MoveTo("start");
        if (upload) ui.UploadFailure = new InvalidOperationException("no texture");
        else ui.View.Change = _ => throw new InvalidOperationException("no view");
        Assert.DoesNotThrow(() => ui.MoveTo("auto-restart"));
        Assert.DoesNotThrow(ui.Settle);
        Assert.That(ui.Window.IsOpen, Is.False);
        Assert.That(ui.LiveTextures, Is.Zero);
        Assert.That(ImGui.GetIO().WantCaptureMouse, Is.False);
        Assert.That(log.Warnings, Has.Count.EqualTo(1));

        // Still broken: it fails once more, not every frame.
        Assert.DoesNotThrow(ui.Open);
        Assert.That(ui.Window.IsOpen, Is.False);
        Assert.That(log.Warnings, Has.Count.EqualTo(2));

        ui.UploadFailure = null;
        ui.View.Change = state => state;
        ui.Open();
        Assert.That(ui.Window.IsOpen, Is.True);
        Assert.That(ui.LiveTextures, Is.EqualTo(1));
        ui.Click("auto-restart");
        Assert.That(Plugin.Practice.AutoRestart, Is.True);
    }

    [TestCase("start")]
    [TestCase("god-mode")]
    [TestCase("auto-restart")]
    [TestCase("option:4")]
    public void AControlThatLocksWhileHeldIgnoresItsRelease(string id)
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.View.Change = state => state with { StartLock = null };
        ui.Open();
        if (id == "option:4") ui.Click("role");
        ui.MoveTo(id);
        ui.Press();
        ui.View.Change = state => state with { StartLock = "鎖定", OptionsLock = "鎖定", AutoRestartLock = "鎖定", RoleLock = "鎖定" };
        ui.Release();
        ui.Settle();
        Assert.That(ui.View.Starts, Is.Zero);
        Assert.That(Plugin.Config.KeepGoingAfterHits, Is.False);
        Assert.That(Plugin.Practice.AutoRestart, Is.False);
        Assert.That(ui.Main.Selection!.RoleOverride, Is.Null);
    }

    [Test]
    public void AControlThatLocksAndUnlocksWhileHeldNeedsANewPress()
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.Open();
        ui.MoveTo("god-mode");
        ui.Press();
        ui.View.Change = state => state with { OptionsLock = "鎖定" };
        ui.Frame();
        ui.View.Change = state => state;
        ui.Frame();
        ui.Release();
        Assert.That(Plugin.Config.KeepGoingAfterHits, Is.False);
    }

    [Test]
    public void ANewStatusOrMistakeWhileHeldDoesNotLoseTheClick()
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.Open();
        ui.MoveTo("god-mode");
        ui.Press();
        ui.View.Change = state => state with { Status = "進行中（有失誤）", IssueCount = 1 };
        ui.Release();
        Assert.That(Plugin.Config.KeepGoingAfterHits, Is.True);
    }

    [Test]
    public void AModalWindowKeepsThePanelBehindItFromBeingClicked()
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.Open();
        var opened = false;
        ui.DrawImGuiWindow = () =>
        {
            ImGui.SetNextWindowPos(new Vector2(5f, 5f));
            ImGui.SetNextWindowSize(new Vector2(60f, 60f));
            ImGui.Begin("owner");
            if (!opened) ImGui.OpenPopup("modal");
            opened = true;
            ImGui.SetNextWindowPos(new Vector2(5f, 5f));
            if (ImGui.BeginPopupModal("modal")) ImGui.EndPopup();
            ImGui.End();
        };
        ui.Settle();
        ui.Click("god-mode");
        Assert.That(Plugin.Config.KeepGoingAfterHits, Is.False);
        Assert.That(ui.GameMouse, Is.Empty);
    }

    [Test]
    public void LeavingThePanelKeepsAnotherOverlaysHoldOnTheMouse([Values("every frame", "once", "directly")] string request)
    {
        ui.Open();
        ui.MoveTo("header");
        if (request != "directly") ui.DrawImGuiWindow = () => ImGui.SetNextFrameWantCaptureMouse(true);
        ui.Frame();
        if (request == "once") ui.DrawImGuiWindow = null;
        if (request == "directly") ui.DrawImGuiWindow = () => ImGui.GetIO().WantCaptureMouse = true;
        ui.MoveTo(new Vector2(5f, 5f));
        Assert.That(ImGui.GetIO().WantCaptureMouse, Is.True);
    }

    [Test]
    public void AButtonHeldThroughClosingAndReopeningClicksNothing()
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ui.Open();
        ui.MoveTo("god-mode");
        ui.Press();
        ui.Window.IsOpen ^= true;
        ui.Frame();
        ui.Window.IsOpen ^= true;
        ui.Settle();
        ui.Release();
        Assert.That(Plugin.Config.KeepGoingAfterHits, Is.False);
        ui.Press();
        ui.Release();
        Assert.That(Plugin.Config.KeepGoingAfterHits, Is.True);
    }

    [Test]
    public void ThePanelShrinksToFitASmallScreenAndMovesBackOntoIt()
    {
        Pick("The Weapon's Refrain", "P1 Garuda Complete");
        ImGui.GetIO().FontGlobalScale = 1.5f;
        ui.Open();
        Assert.That(ui.Scale, Is.EqualTo(1.5f).Within(0.001f));
        ui.MoveTo("header");
        ui.Press();
        ui.MoveTo(ui.Mouse + new Vector2(4000f, 4000f));
        ui.Release();

        ImGui.GetIO().DisplaySize = new Vector2(1280f, 720f);
        ui.Settle();
        AssertOnScreen(1280f, 720f);
        ui.Click("god-mode");
        Assert.That(Plugin.Config.KeepGoingAfterHits, Is.True);

        ImGui.GetIO().DisplaySize = new Vector2(1920f, 1080f);
        ui.Settle();
        Assert.That(ui.Scale, Is.EqualTo(1.5f).Within(0.001f));
        AssertOnScreen(1920f, 1080f);

        ui.MoveTo("header");
        ui.Press();
        ui.MoveTo(ui.Mouse + new Vector2(4000f, 4000f));
        ui.Release();
        ImGui.GetIO().FontGlobalScale = 1f;
        ui.Settle();
        AssertOnScreen(1920f, 1080f);
    }

    [Test]
    public void AMinimizedGameLeavesThePanelOpenWhereItWas()
    {
        ui.Open();
        var before = ui.Window.Position;
        ImGui.GetIO().DisplaySize = Vector2.Zero;
        ui.Settle();
        ImGui.GetIO().DisplaySize = new Vector2(1920f, 1080f);
        ui.Settle();
        Assert.That(ui.Window.IsOpen, Is.True);
        Assert.That(ui.Window.Position, Is.EqualTo(before));
    }

    // To the pixel the panel's image is rounded up to.
    private void AssertOnScreen(float width, float height)
    {
        var end = ui.Window.Position + new Vector2(PracticePanel.Width, PracticePanel.FullHeight) * ui.Scale;
        Assert.That(ui.Window.Position.X, Is.GreaterThanOrEqualTo(0f));
        Assert.That(ui.Window.Position.Y, Is.GreaterThanOrEqualTo(0f));
        Assert.That(end.X, Is.LessThanOrEqualTo(width + 1f));
        Assert.That(end.Y, Is.LessThanOrEqualTo(height + 1f));
    }

    [TestCase("Cannot start: not in an inn.", "無法開始：不在旅館房間內。")]
    [TestCase("Cannot start: busy (cutscene, NPC event, crafting, trading, zoning, combat, mounted, queued, etc.).", "無法開始：角色忙碌中（過場動畫、NPC 事件、製作、交易、切換區域、戰鬥、騎乘、排隊等）。")]
    [TestCase("Waiting for the last action to settle before starting...", "正在等待上一個動作結束後開始…")]
    [TestCase("Cannot start: Reaper's Threshold is up (the Hell's Ingress/Egress portal); start once it has ended.", "無法開始：Reaper 的 Threshold（Hell's Ingress/Egress 傳送門）仍在，請等效果結束後再開始。")]
    [TestCase("Take a seat in the Party panel first.", "請先在隊伍面板選位。")]
    [TestCase("Someone Cleared hasn't taken a seat.", "Someone Cleared 尚未選擇位置。")]
    [TestCase("Practice cleared with mistakes", "練習完成但有失誤")]
    [TestCase("Running with mistakes", "進行中（有失誤）")]
    [TestCase("進行中", "進行中")]
    public void SourceTextsReadInChinese(string source, string expected) => Assert.That(MainWindow.Chinese(source), Is.EqualTo(expected));
}
