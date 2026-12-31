using System.Reflection;
using AnoMech.Core.Game;
using AnoMech.Tests.NativeUi;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Tests.Windows;

public class FailureBannerTests
{
    private NativeUiHarness ui = null!;
    private TraceLog log = null!;

    [SetUp]
    public void SetUp()
    {
        ui = new NativeUiHarness();
        log = TraceLog.Create(() => 0f);
        DalamudServices.Install(nameof(Plugin.Log), log);
        Plugin.Config.EnableMechanicResultMarks = false;
    }

    [TearDown]
    public void TearDown() => ui.Dispose();

    private static void Fail(string reason)
        => typeof(Game).GetMethod("OnMechanicFailed", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(string)])!.Invoke(Plugin.Game, [reason]);

    private void Seconds(float seconds)
    {
        for (var at = 0f; at < seconds; at += ImGui.GetIO().DeltaTime) ui.Frame();
    }

    [Test]
    public void AFailureShowsThenFadesAndIsPaintedOnce()
    {
        Fail("Fell off the arena");
        Seconds(2f);
        Assert.That((ui.Banner.Opacity, ui.Uploads), Is.EqualTo((1f, 1)));
        Seconds(1.5f);
        Assert.That(ui.Banner.Opacity, Is.InRange(0.3f, 0.7f));
        Seconds(1f);
        Assert.That((ui.Banner.Opacity, ui.Uploads, ui.LiveTextures), Is.EqualTo((0f, 1, 0)));
    }

    [Test]
    public void WithResultMarksOnThereIsNoBanner()
    {
        Plugin.Config.EnableMechanicResultMarks = true;
        Fail("Fell off the arena");
        ui.Settle();
        Assert.That(ui.Uploads, Is.Zero);
    }

    [Test]
    public void ItNeverTakesTheMouse()
    {
        Fail("Fell off the arena");
        ui.Settle();
        ui.MoveTo(new System.Numerics.Vector2(960f, 324f));
        ui.Press();
        ui.Release();
        ui.Wheel(1f);
        Assert.That(ui.GameMouse, Is.EqualTo(new[] { "down", "up", "wheel" }));
    }

    [Test]
    public void ABannerThatKeepsBreakingIsReportedOnceAndWorksAgainLater()
    {
        ui.UploadFailure = new InvalidOperationException("no texture");
        for (var i = 0; i < 3; i++)
        {
            Fail("Fell off the arena");
            ui.Settle();
        }
        Assert.That((ui.BannerNotices, ui.Notices, log.Warnings.Count), Is.EqualTo((1, 0, 1)));
        ui.UploadFailure = null;
        Fail("Fell off the arena");
        ui.Settle();
        Assert.That((ui.Banner.Opacity, ui.LiveTextures), Is.EqualTo((1f, 1)));
    }
}
