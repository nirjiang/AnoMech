using System.Diagnostics;
using System.Numerics;
using AnoMech.NativeUi;
using Dalamud.Bindings.ImGui;
using Newtonsoft.Json;

namespace AnoMech.Tests.NativeUi;

// What every self-drawn window has to hold to, whichever panel it shows.
public class NativeWindowsTests
{
    private NativeUiHarness ui = null!;

    [SetUp]
    public void SetUp() => ui = new NativeUiHarness();

    [TearDown]
    public void TearDown() => ui.Dispose();

    private static readonly string[] Foldable = ["practice", "issues", "scenario-settings", "custom-set", "party", "multiplayer"];
    private static readonly string[] Every = [.. Foldable, "settings", "raise-offer"];

    private NativeWindow Open(string name)
    {
        ui.Target = Named(name);
        // These are on screen only beside the practice window.
        if (name is "custom-set" or "party" or "multiplayer") ui.Windows.Practice.IsOpen = true;
        if (name == "party") ui.View.ShowParty = true;
        // No address, so no server is asked anything.
        if (name == "multiplayer") (Plugin.Config.UseCustomRelay, Plugin.Config.RelayServerUrl) = (true, " ");
        if (name == "raise-offer") (ui.View.Raise, ui.View.DrawRaise) = (() => 1, () => SettingsUi.TextUnformatted("復活"));
        ui.Open();
        return ui.Target;
    }

    private NativeWindow Named(string name) => name switch
    {
        "practice" => ui.Windows.Practice,
        "issues" => ui.Windows.Issues,
        "scenario-settings" => ui.Windows.ScenarioSettings,
        "custom-set" => ui.Windows.CustomSet,
        "party" => ui.Windows.Party,
        "multiplayer" => ui.Windows.Multiplayer,
        "raise-offer" => ui.Windows.RaiseOffer,
        _ => ui.Windows.Settings,
    };

    // Until the button is up, moving in one step drags as far as it goes.
    private void Drag(Vector2 by)
    {
        ui.MoveTo("header");
        ui.Press();
        ui.MoveTo(ui.Mouse + by);
        ui.Release();
        ui.Settle();
    }

    private void Restart()
    {
        var config = Reloaded(Plugin.Config);
        ui.Dispose();
        ui = new NativeUiHarness();
        DalamudServices.Install(nameof(Plugin.Config), config);
    }

    // As Dalamud stores it.
    private static Configuration Reloaded(Configuration config)
    {
        var settings = new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.Objects, TypeNameAssemblyFormatHandling = TypeNameAssemblyFormatHandling.Simple };
        return JsonConvert.DeserializeObject<Configuration>(JsonConvert.SerializeObject(config, Formatting.Indented, settings), settings)!;
    }

    [Test]
    public void LeavingTheInnClosesTheMechanicSettingsWithThePracticeWindow()
    {
        (ui.Windows.Practice.IsOpen, ui.Windows.ScenarioSettings.IsOpen, ui.Windows.Settings.IsOpen) = (true, true, true);
        ui.Settle();
        ui.Windows.CloseWithPractice();
        ui.Settle();
        Assert.That((ui.Windows.Practice.IsOpen, ui.Windows.ScenarioSettings.IsOpen, ui.Windows.Settings.IsOpen), Is.EqualTo((false, false, true)));
    }

    [Test]
    public void AWindowReopensWhereItWasDraggedAfterARestart([ValueSource(nameof(Every))] string name)
    {
        var window = Open(name);
        var from = window.Position;
        Drag(new Vector2(-37f, 21f));
        Assert.That(window.Position, Is.EqualTo(from + new Vector2(-37f, 21f)));
        Restart();
        Assert.That(Open(name).Position, Is.EqualTo(from + new Vector2(-37f, 21f)));
    }

    [Test]
    public void AFoldedWindowIsStillFoldedAfterARestart([ValueSource(nameof(Foldable))] string name)
    {
        Open(name);
        ui.Click("collapse");
        Restart();
        var window = Open(name);
        Assert.That(window.Panel!.VisibleHeight, Is.EqualTo(NativePanel.HeaderHeight));
        ui.Click("collapse");
        Restart();
        Assert.That(Open(name).Panel!.Collapsed, Is.False);
    }

    [Test]
    public void FoldingForARunIsNotRemembered()
    {
        Open("practice");
        ui.View.Change = state => state with { RunActive = true, AutoCollapse = true };
        ui.Settle();
        Assert.That(ui.Panel.Collapsed, Is.True);
        Assert.That(Plugin.Config.NativeWindows, Is.Empty);
    }

    [Test]
    public void ARememberedPlaceOffTheScreenIsMovedBackOntoIt([ValueSource(nameof(Every))] string name)
    {
        Plugin.Config.NativeWindows[name] = new NativeWindowPlace { X = 5000f, Y = -300f };
        var window = Open(name);
        Assert.That(window.Position.Y, Is.Zero);
        Assert.That(window.Position.X + window.Panel!.Size.X, Is.EqualTo(1920f));
    }

    [Test]
    public void ASettingsFileWithoutAWindowListOpensWindowsAndRemembersThemAgain([ValueSource(nameof(Every))] string name)
    {
        var usual = Open(name).Position;
        Plugin.Config.NativeWindows = null!;
        Restart();
        Assert.That(Plugin.Config.NativeWindows, Is.Null);
        Assert.That((Open(name).IsOpen, ui.Target.Position), Is.EqualTo((true, usual)));
        Drag(new Vector2(-37f, 21f));
        Restart();
        Assert.That(Open(name).Position, Is.EqualTo(usual + new Vector2(-37f, 21f)));
    }

    [Test]
    public void ARememberedPlaceThatIsNoNumberIsIgnored(
        [ValueSource(nameof(Every))] string name, [Values(float.NaN, float.PositiveInfinity)] float broken)
    {
        var usual = Open(name).Position;
        foreach (var place in new[] { new NativeWindowPlace { X = broken, Y = 40f }, new NativeWindowPlace { X = 40f, Y = broken } })
        {
            Plugin.Config.NativeWindows[name] = place;
            Restart();
            Assert.That(Open(name).Position, Is.EqualTo(usual));
        }
    }

    [Test]
    public void DraggingAWindowFoldedForARunDoesNotRememberTheFold()
    {
        Open("practice");
        ui.View.Change = state => state with { RunActive = true, AutoCollapse = true };
        ui.Settle();
        Assert.That(ui.Panel.Collapsed, Is.True);
        Drag(new Vector2(-37f, 21f));
        var dragged = ui.Target.Position;
        Restart();
        Assert.That((Open("practice").Position, ui.Panel.Collapsed), Is.EqualTo((dragged, false)));
    }

    [Test]
    public void DraggingAWindowUnfoldedForThePlayerKeepsTheirFold()
    {
        Open("practice");
        ui.Click("collapse");
        ui.View.Change = state => state with { CanCollapse = false };
        ui.Settle();
        Assert.That(ui.Panel.Collapsed, Is.False);
        Drag(new Vector2(-37f, 21f));
        var dragged = ui.Target.Position;
        Restart();
        Assert.That((Open("practice").Position, ui.Panel.Collapsed), Is.EqualTo((dragged, true)));
    }

    [Test]
    public void ASettingsFileFromBeforeTheWindowsStillLoads()
    {
        var old = JsonConvert.DeserializeObject<Configuration>("""{"Version":0,"KeepGoingAfterHits":true,"LastSelectedScenario":"x"}""")!;
        Assert.That((old.KeepGoingAfterHits, old.LastSelectedScenario, old.NativeWindows.Count), Is.EqualTo((true, "x", 0)));
    }

    [Test]
    public void TheWindowInFrontTakesTheClickAndAClickBringsOneForward()
    {
        Open("practice");
        var settings = Open("settings");
        var god = Plugin.Config.EnableMechanicResultMarks;
        ui.Click("marks");
        Assert.That(Plugin.Config.EnableMechanicResultMarks, Is.EqualTo(!god), "the one opened last is in front");

        // A spot both cover, clicked while the practice window is in front.
        var shared = ui.CenterOf("marks");
        ui.Target = ui.Windows.Practice;
        ui.Click("header");
        ui.MoveTo(shared);
        ui.Press();
        ui.Release();
        ui.Settle();
        Assert.That(settings.Covers(shared) && ui.Window.Covers(shared), Is.True);
        Assert.That(Plugin.Config.EnableMechanicResultMarks, Is.EqualTo(!god), "covered now");

        ui.Windows.ShowSettings();
        ui.Settle();
        ui.Target = settings;
        ui.Click("marks");
        Assert.That(Plugin.Config.EnableMechanicResultMarks, Is.EqualTo(god));
    }

    [Test]
    public void AFailedUploadClosesOnlyThatWindowFreesItAndGivesTheMouseBack([ValueSource(nameof(Every))] string name)
    {
        var log = TraceLog.Create(() => 0f);
        DalamudServices.Install(nameof(Plugin.Log), log);
        var other = Open(name == "settings" ? "issues" : "settings");
        ui.MoveTo(new Vector2(5f, 5f));
        ui.Settle();
        if (name is "custom-set" or "party" or "multiplayer")
        {
            ui.Windows.Practice.IsOpen = true;
            ui.Settle();
        }
        var live = ui.LiveTextures;
        ui.UploadFailure = new InvalidOperationException("no texture");
        var window = Open(name);
        Assert.That(window.IsOpen, Is.False);
        Assert.That(other.IsOpen, Is.True);
        Assert.That(ui.LiveTextures, Is.EqualTo(live));
        Assert.That(log.Warnings, Has.Count.EqualTo(1));
        Assert.That(ImGui.GetIO().WantCaptureMouse, Is.False);

        ui.UploadFailure = null;
        Open(name);
        Assert.That(window.IsOpen, Is.True);
        Assert.That(ui.LiveTextures, Is.EqualTo(live + 1));
    }

    [Test]
    public void TheMouseIsKeptFromTheGameOnlyWhileOnTheWindow([ValueSource(nameof(Every))] string name)
    {
        Open(name);
        ui.MoveTo("header");
        ui.Press();
        ui.Release();
        ui.Wheel(1f);
        Assert.That(ui.GameMouse, Is.Empty);
        ui.MoveTo(new Vector2(5f, 5f));
        ui.Frame();
        ui.Press();
        ui.Release();
        Assert.That(ui.GameMouse, Is.EqualTo(new[] { "down", "up" }));
    }

    [Test]
    public void ClosingWhileHeldStillSwallowsTheRelease([ValueSource(nameof(Every))] string name)
    {
        var window = Open(name);
        ui.MoveTo("header");
        ui.Press();
        window.IsOpen = false;
        for (var i = 0; i < 5; i++) ui.Frame();
        ui.Release();
        ui.Frame();
        Assert.That(ui.ButtonStuck, Is.False);
        Assert.That(ui.GameMouse, Is.Empty);
        Assert.That(ImGui.GetIO().WantCaptureMouse, Is.False);
    }

    [Test]
    public void AWindowShrinksToFitASmallScreen([ValueSource(nameof(Every))] string name)
    {
        ImGui.GetIO().FontGlobalScale = 2f;
        var window = Open(name);
        Drag(new Vector2(4000f, 4000f));
        ImGui.GetIO().DisplaySize = new Vector2(1280f, 720f);
        ui.Settle();
        var end = window.Position + window.Panel!.Size * window.Scale;
        Assert.That(window.Position.X, Is.GreaterThanOrEqualTo(0f));
        Assert.That(window.Position.Y, Is.GreaterThanOrEqualTo(0f));
        Assert.That(end.X, Is.LessThanOrEqualTo(1281f));
        Assert.That(end.Y, Is.LessThanOrEqualTo(721f));
    }

    [Test]
    public void AnIdleWindowIsNotRepainted([ValueSource(nameof(Every))] string name)
    {
        Open(name);
        var settled = ui.Uploads;
        for (var i = 0; i < 100; i++) ui.Frame();
        Assert.That(ui.Uploads, Is.EqualTo(settled));
    }

    // Reading ImGui's state every frame takes many times this long.
    [Test]
    public void ClosedWindowsCostNothingToDraw()
    {
        foreach (var name in Every) Open(name).IsOpen = false;
        ui.Windows.Practice.IsOpen = false;
        ui.Settle();
        var from = Stopwatch.GetTimestamp();
        for (var i = 0; i < 1_000_000; i++) ui.Windows.Draw();
        var took = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
        TestContext.Out.WriteLine($"{took:F1} ms");
        Assert.That(took, Is.LessThan(400d));
    }
}
