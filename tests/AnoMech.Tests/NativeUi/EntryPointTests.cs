using AnoMech.Core.Game;
using AnoMech.NativeUi;

namespace AnoMech.Tests.NativeUi;

// The chat command, the plugin list's buttons and a stay, over the self-drawn windows.
public class EntryPointTests
{
    private NativeUiHarness ui = null!;

    [SetUp]
    public void SetUp()
    {
        ui = new NativeUiHarness();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => 0f));
    }

    [TearDown]
    public void TearDown() => ui.Dispose();

    [Test]
    public void TheCommandAndThePluginListToggleThePracticeWindow([Values] bool command)
    {
        foreach (var open in new[] { true, false, true })
        {
            if (command) ui.Command("");
            else ui.OpenMainUi();
            ui.Settle();
            Assert.That(ui.Window.IsOpen, Is.EqualTo(open));
        }
        Assert.That(ui.Uploads, Is.GreaterThan(0));
    }

    [Test]
    public void TheSubcommandsOpenTheirWindows()
    {
        ui.Command("config");
        ui.Settle();
        Assert.That((ui.Windows.Settings.IsOpen, ui.Window.IsOpen), Is.EqualTo((true, false)));
        ui.Command("config");
        Assert.That(ui.Windows.Settings.IsOpen, Is.False);

        ui.Command("mp");
        ui.Settle();
        Assert.That((ui.Window.IsOpen, ui.Windows.Multiplayer.IsOpen), Is.EqualTo((true, true)));
        ui.Command("multiplayer");
        ui.Settle();
        Assert.That((ui.Window.IsOpen, ui.Windows.Multiplayer.IsOpen), Is.EqualTo((true, true)), "it only opens");
    }

    [Test]
    public void AStayKeepsThePracticeWindowOpenUntilItEnds()
    {
        ZoneIn();
        ui.Settle();
        Assert.That(ui.Window.IsOpen, Is.True);
        ui.Command("");
        ui.Settle();
        Assert.That(ui.Window.IsOpen, Is.True, "the way out can't be closed");

        Plugin.Game.Leave();
        Pump(inInstance: false);
        ui.Command("");
        ui.Settle();
        Assert.That(ui.Window.IsOpen, Is.False);
    }

    [Test]
    public void AWindowThatCannotBeDrawnInAStayIsNotTriedEveryFrame()
    {
        ZoneIn();
        ui.UploadFailure = new InvalidOperationException("no texture");
        ui.Settle();
        Assert.That((ui.Window.IsOpen, ui.Notices), Is.EqualTo((false, 1)));
        ui.UploadFailure = null;
        ui.Command("");
        ui.Settle();
        Assert.That((ui.Window.IsOpen, ui.Notices), Is.EqualTo((true, 1)));
    }

    private void ZoneIn()
    {
        var view = (IPracticeView)ui.Main;
        var item = view.Read().Zones.SelectMany(zone => zone.Groups).SelectMany(group => group.Items).First();
        view.Select(item);
        Plugin.Game.ZoneIn(item.Scenario.Phase.Zone, SessionMode.Local);
        Pump(inInstance: true);
    }

    private void Pump(bool inInstance)
    {
        for (var i = 0; i < 600 && Plugin.Game.World.Map.IsInInstance != inInstance; i++) ui.Fake.Frame(1f / 60f, Plugin.Game.Tick);
        Assert.That(Plugin.Game.World.Map.IsInInstance, Is.EqualTo(inInstance));
    }
}
