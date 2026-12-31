using System.Reflection;
using AnoMech.Core;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;

namespace AnoMech.Tests.NativeUi;

public class NativeSettingsWindowTests
{
    private NativeUiHarness ui = null!;

    [SetUp]
    public void SetUp()
    {
        ui = new NativeUiHarness();
        ui.Target = ui.Windows.Settings;
        ui.Open();
    }

    [TearDown]
    public void TearDown() => ui.Dispose();

    private static IEnumerable<TestCaseData> Switches()
    {
        yield return Of("open-on-inn", config => config.OpenSimMenuOnInn);
        yield return Of("auto-collapse", config => config.AutoCollapseWhileRunning);
        yield return Of("bgm", config => !config.SuppressBgm);
        yield return Of("marks", config => config.EnableMechanicResultMarks);
        yield return Of("actions", config => config.EnableUserActions);
        yield return Of("mitigation", config => config.EnableTankMitigation);
#if DEBUG
        yield return Of("safe-mode", config => config.SafeMode);
#endif
        static TestCaseData Of(string id, Func<Configuration, bool> read) => new TestCaseData(id, read).SetArgDisplayNames(id);
    }

    [TestCaseSource(nameof(Switches))]
    public void ASwitchTurnsItsSettingOverAndBack(string id, Func<Configuration, bool> read)
    {
        var before = read(Plugin.Config);
        ui.Click(id);
        Assert.That(read(Plugin.Config), Is.EqualTo(!before));
        ui.Click(id);
        Assert.That(read(Plugin.Config), Is.EqualTo(before));
        Assert.That(ui.GameMouse, Is.Empty);
    }

    [Test]
    public void TurningOwnActionsOffDisablesThemAndLocksWhatDependsOnThem()
    {
        ui.Click("actions");
        Assert.That(ui.Fake.UserActions.Enabled, Is.False);
        var before = (Plugin.Config.CastInterruptThreshold, Plugin.Config.EnableTankMitigation);
        foreach (var id in new[] { "threshold-less", "threshold-more", "mitigation" }) ui.Click(id);
        Assert.That((Plugin.Config.CastInterruptThreshold, Plugin.Config.EnableTankMitigation), Is.EqualTo(before));
        ui.Click("actions");
        Assert.That(ui.Fake.UserActions.Enabled, Is.True);
    }

    [Test]
    public void TheSlidecastWindowStepsWithinItsEnds()
    {
        ui.Click("threshold-more");
        ui.Click("threshold-more");
        Assert.That(Plugin.Config.CastInterruptThreshold, Is.EqualTo(0.6f));
        ui.Click("threshold-less");
        Assert.That(Plugin.Config.CastInterruptThreshold, Is.EqualTo(0.55f));
        Plugin.Config.CastInterruptThreshold = 0.02f;
        ui.Settle();
        ui.Click("threshold-less");
        ui.Click("threshold-less");
        Assert.That(Plugin.Config.CastInterruptThreshold, Is.Zero);
        Plugin.Config.CastInterruptThreshold = 4.98f;
        ui.Settle();
        ui.Click("threshold-more");
        ui.Click("threshold-more");
        Assert.That(Plugin.Config.CastInterruptThreshold, Is.EqualTo(5f));
    }

    [Test]
    public void TheSlidecastWindowCanBeTypedAndStaysWithinItsEnds()
    {
        ui.Click("threshold");
        ui.Key(ImGuiKey.A, control: true);
        ui.Type("0.37");
        Assert.That(Plugin.Config.CastInterruptThreshold, Is.EqualTo(0.37f));
        ui.Key(ImGuiKey.A, control: true);
        ui.Type("12");
        Assert.That(Plugin.Config.CastInterruptThreshold, Is.EqualTo(5f));
        ui.Key(ImGuiKey.A, control: true);
        ui.Type("+-");
        Assert.That(Plugin.Config.CastInterruptThreshold, Is.EqualTo(5f), "not a number");
        ui.Key(ImGuiKey.Escape);
        Assert.That(Plugin.Config.CastInterruptThreshold, Is.EqualTo(0.5f), "put back");
        ui.Click("actions");
        ui.Click("threshold");
        Assert.That(ImGui.GetIO().WantTextInput, Is.False, "locked");
    }

    [Test]
    public void LoggingOpensAndClosesTheLogAndTheButtonBesideItOnlyOpensTheFolder()
    {
        var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"native-settings-{Guid.NewGuid():N}");
        var plugins = Plugin.PluginInterface;
        var paths = (PluginFolder)DispatchProxy.Create<IDalamudPluginInterface, PluginFolder>();
        paths.Folder = new DirectoryInfo(folder);
        DalamudServices.Install(nameof(Plugin.PluginInterface), paths);
        DalamudServices.Install(nameof(Plugin.LogManager), new LogManager());
        try
        {
            ui.Click("open-logs");
            Assert.That((ui.LogFolders, Plugin.Config.EnableEventLogging), Is.EqualTo((1, false)));
            ui.Click("logging");
            Assert.That(Plugin.Config.EnableEventLogging, Is.True);
            var log = Directory.GetFiles(Path.Combine(folder, "logs")).Single();
            Assert.That(() => File.Open(log, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose(), Throws.InstanceOf<IOException>());
            ui.Click("logging");
            Assert.That(() => File.Open(log, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose(), Throws.Nothing);
        }
        finally
        {
            Plugin.LogManager.Dispose();
            DalamudServices.Install(nameof(Plugin.PluginInterface), plugins);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Test]
    public void AChangeMadeElsewhereIsRedrawnAndCancelsAHeldPress()
    {
        ui.MoveTo("mitigation");
        ui.Press();
        var before = ui.Uploads;
        Plugin.Config.EnableUserActions = false;
        ui.Release();
        ui.Settle();
        Assert.That(ui.Uploads, Is.GreaterThan(before));
        Assert.That(Plugin.Config.EnableTankMitigation, Is.True);
    }

    public class PluginFolder : DalamudServices.NullService
    {
        public DirectoryInfo Folder { get; set; } = null!;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
            => method!.Name == "get_ConfigDirectory" ? Folder : base.Invoke(method, args);
    }
}
