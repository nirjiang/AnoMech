using System.Numerics;
using AnoMech.NativeUi;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Tests.NativeUi;

// A window that breaks tells the player once and comes back with /anomech.
public class DrawingFailureTests
{
    private NativeUiHarness ui = null!;
    private TraceLog log = null!;

    [SetUp]
    public void SetUp()
    {
        ui = new NativeUiHarness();
        log = TraceLog.Create(() => 0f);
        DalamudServices.Install(nameof(Plugin.Log), log);
    }

    [TearDown]
    public void TearDown() => ui.Dispose();

    private void Break()
    {
        ui.UploadFailure = new InvalidOperationException("no texture");
        // Everything open has to paint again.
        ImGui.GetIO().FontGlobalScale += 0.1f;
        ui.Settle();
    }

    [Test]
    public void SeveralWindowsBreakingTogetherAreReportedOnceAndAllComeBack()
    {
        ui.Open();
        ui.Windows.Settings.IsOpen = ui.Windows.ScenarioSettings.IsOpen = true;
        ui.Settle();
        Break();
        ui.Settle();
        Assert.That((ui.Windows.Practice.IsOpen, ui.Windows.Settings.IsOpen, ui.Windows.ScenarioSettings.IsOpen), Is.EqualTo((false, false, false)));
        Assert.That((ui.Notices, log.Warnings.Count), Is.EqualTo((1, 3)));

        ui.UploadFailure = null;
        ui.Windows.TogglePractice();
        ui.Settle();
        Assert.That((ui.Windows.Practice.IsOpen, ui.Windows.Settings.IsOpen, ui.Windows.ScenarioSettings.IsOpen), Is.EqualTo((true, true, true)));
        ui.Windows.TogglePractice();
        ui.Settle();
        Assert.That((ui.Windows.Practice.IsOpen, ui.Windows.Settings.IsOpen, ui.Notices), Is.EqualTo((false, true, 1)), "a plain toggle again");
    }

    [Test]
    public void ABrokenWindowComesBackWithoutClosingThePracticeWindow()
    {
        ui.Open();
        ui.UploadFailure = new InvalidOperationException("no texture");
        ui.Windows.Settings.IsOpen = true;
        ui.Settle();
        Assert.That((ui.Windows.Practice.IsOpen, ui.Windows.Settings.IsOpen), Is.EqualTo((true, false)));
        ui.UploadFailure = null;
        ui.Windows.TogglePractice();
        ui.Settle();
        Assert.That((ui.Windows.Practice.IsOpen, ui.Windows.Settings.IsOpen), Is.EqualTo((true, true)));
    }

    [Test]
    public void OpeningItFromItsOwnButtonAlsoEndsTheFailure()
    {
        ui.Open();
        ui.UploadFailure = new InvalidOperationException("no texture");
        ui.Windows.Settings.IsOpen = true;
        ui.Settle();
        ui.UploadFailure = null;
        ui.Windows.Settings.IsOpen = true;
        ui.Settle();
        ui.Windows.TogglePractice();
        Assert.That((ui.Windows.Practice.IsOpen, ui.Windows.Settings.IsOpen), Is.EqualTo((false, true)));
    }

    [Test]
    public void ABrokenRaiseOfferStaysDownUntilAskedForOrTheNextOffer()
    {
        long? offer = 1;
        ui.View.Raise = () => offer;
        ui.View.DrawRaise = () => SettingsUi.TextUnformatted("復活");
        ui.UploadFailure = new InvalidOperationException("no texture");
        ui.Settle();
        ui.Settle();
        Assert.That((ui.Windows.RaiseOffer.IsOpen, ui.Notices, log.Warnings.Count), Is.EqualTo((false, 1, 1)));
        ui.UploadFailure = null;
        ui.Settle();
        Assert.That(ui.Windows.RaiseOffer.IsOpen, Is.False);
        ui.Windows.TogglePractice();
        ui.Settle();
        Assert.That((ui.Windows.RaiseOffer.IsOpen, ui.Window.IsOpen), Is.EqualTo((true, true)));

        ui.UploadFailure = new InvalidOperationException("no texture");
        offer = 2;
        ImGui.GetIO().FontGlobalScale = 1.1f;
        ui.Settle();
        offer = null;
        ui.UploadFailure = null;
        ui.Settle();
        ui.Windows.Practice.IsOpen = true;
        ui.Settle();
        ui.Windows.TogglePractice();
        Assert.That(ui.Window.IsOpen, Is.False, "an offer that is over needs no reopening");
        offer = 3;
        ui.Settle();
        Assert.That(ui.Windows.RaiseOffer.IsOpen, Is.True);
    }

    [Test]
    public void TypingInAWindowThatBreaksGivesTheKeyboardBack()
    {
        ui.Target = ui.Windows.Settings;
        ui.Open();
        ui.Click("threshold");
        Assert.That(ImGui.GetIO().WantTextInput, Is.True);
        Break();
        Assert.That(ImGui.GetIO().WantTextInput, Is.False);
        ui.Key(ImGuiKey.W);
        Assert.That(ui.GameKeys, Is.EqualTo(new[] { "W" }));
    }
}
