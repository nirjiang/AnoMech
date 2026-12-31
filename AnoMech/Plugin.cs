using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Implementations.Interop;
using AnoMech.Core.Native.Implementations.Pointers;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Multiplayer;
using AnoMech.NativeUi;
using AnoMech.Windows;
using Dalamud.Game.Command;
using Dalamud.Game.DutyState;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using CSFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace AnoMech;

public sealed class Plugin : IAsyncDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static ITargetManager TargetManager { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IAddonLifecycle AddonLifecycle { get; private set; } = null!;
    [PluginService] internal static ISigScanner SigScanner { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider GameInterop { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IToastGui ToastGui { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IDutyState DutyState { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IGameConfig GameConfig { get; private set; } = null!;

    private const string CommandName = "/anomech";
    private const string CommandAlias = "/ano";
    private bool commandsRegistered;

    internal static Configuration Config { get; private set; } = null!;
    internal static Game Game { get; private set; } = null!;
    internal static PracticeLoop Practice { get; private set; } = null!;
    internal static MultiplayerManager Multiplayer { get; private set; } = null!;
    internal RunController Runs { get; private set; } = null!;

    // Plugin-lifetime singletons, static like the PluginServices above so sim code reaches them
    // without a Plugin reference.
    internal static LogManager LogManager { get; private set; } = null!;
    private MainWindow MainWindow { get; init; }
    private FailureBanner? FailureBanner { get; init; }
    private NativeWindows NativeWindows { get; init; }
#if DEBUG
    private readonly WindowSystem windowSystem = new("AnoMech");
    private DamageDebugWindow DamageDebugWindow { get; init; }
    private DebugToolsWindow DebugToolsWindow { get; init; }
#endif

    private OpcodeUpdater? opcodeUpdater;

    public Plugin()
    {
        // First, so every subsequent construction step's own logging is captured from the start.
        DiagnosticLog.Initialize();
        try
        {
            Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();

            LogManager = new LogManager();
            if (Config.EnableEventLogging) LogManager.Open();

            GameNatives.Install();
            opcodeUpdater = new OpcodeUpdater();
            Game = new Game();
            Practice = new PracticeLoop(Game);
            Multiplayer = new MultiplayerManager();
            Runs = new RunController(Game, Multiplayer);
            if (Config.EnableUserActions) Natives.UserActions.Enable();
            MainWindow = new MainWindow(this);
            FailureBanner = new FailureBanner(UploadPicture, () => ChatGui.PrintError("[AnoMech] 失敗橫幅繪製失敗，下次機制失敗時會再試。"));
            NativeWindows = new NativeWindows(MainWindow, LogManager.OpenLogsFolder, UploadPicture,
                () => ChatGui.PrintError("[AnoMech] 介面繪製失敗，輸入 /anomech 可重新開啟。"));
#if DEBUG
            DamageDebugWindow = new DamageDebugWindow(this);
            windowSystem.AddWindow(DamageDebugWindow);
            DebugToolsWindow = new DebugToolsWindow(this);
            windowSystem.AddWindow(DebugToolsWindow);
#endif

            if (Config.OpenSimMenuOnInn && ZoneControl.IsInInn())
                NativeWindows.Practice.IsOpen = true;

            CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
            {
                HelpMessage = "Open AnoMech. Subcommands: config, mp, start, reset, leave"
            });
            CommandManager.AddHandler(CommandAlias, new CommandInfo(OnCommand)
            {
                HelpMessage = "Alias for /anomech"
            });
            commandsRegistered = true;

#if DEBUG
            PluginInterface.UiBuilder.Draw += windowSystem.Draw;
#endif
            PluginInterface.UiBuilder.Draw += FailureBanner.Draw;
            PluginInterface.UiBuilder.Draw += NativeWindows.Draw;
            Framework.Update += OnFrameworkUpdate;

            PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
            PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;
            ClientState.TerritoryChanged += OnTerritoryChanged;
            ClientState.Logout += OnLogout;
            DutyState.DutyStarted += OnDutyStarted;
            DutyState.DutyWiped += OnDutyWiped;
            DutyState.DutyCompleted += OnDutyCompleted;

            // Initialize Pointers
            EventObjectManagerPointers.Initialize();
            GameMainPointers.Initialize();
            ModelContainerPointers.Initialize();
            PacketDispatcherPointers.Initialize();
            ResolvedStringPointers.Initialize();

            Log.Information($"===A cool log message from {PluginInterface.Manifest.Name}===");
            // The diagnostic log's own header is written before any hook exists, so it alone
            // doesn't prove a load succeeded.
            DiagnosticLog.Info("[Plugin] constructed OK -- all hooks and pointers initialized.");
        }
        catch (Exception)
        {
            // Dalamud never disposes an instance whose constructor threw; the log writer's open
            // handle would then block every later load from rotating the active log.
            Log.Warning("[Plugin] Load failed during construction -- tearing down partial state.");
            try
            {
                Dispose();
            }
            catch (Exception teardown)
            {
                Log.Warning($"[Plugin] Partial teardown after failed load threw: {teardown.Message}");
            }
            throw;
        }
    }

    public Task LoadAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    // Dalamud keeps this plugin's services and hooks until this completes, so an unload during a
    // stay leaves it as the Leave button does and frames tick on until the guarded lift is done.
    public async ValueTask DisposeAsync()
    {
        var since = Stopwatch.GetTimestamp();
        try
        {
            while (!await Framework.RunOnFrameworkThread(() => DisposeOnceOutOfStay(since)))
                await Framework.DelayTicks(1);
        }
        catch (OperationCanceledException)
        {
            // The game began closing mid-wait.
            await Framework.RunOnFrameworkThread(Dispose);
        }
    }

    // Leaving and the check share one callback, so no tick can start another stay in between.
    // The lift dies by itself well inside the timeout when it can't verify the inn.
    private bool DisposeOnceOutOfStay(long since)
    {
        if (ZoneControl.Current is { } zone && !Framework.IsFrameworkUnloading
            && Stopwatch.GetElapsedTime(since) < UnloadLiftTimeout)
        {
            if (zone.IsActive)
            {
                Log.Information("[Plugin] Unloaded during a stay -- leaving it before teardown.");
                Game?.LeaveNow();
                zone.Revert();
            }
            if (zone.GuardArmed) return false;
        }
        Dispose();
        return true;
    }

    private static readonly TimeSpan UnloadLiftTimeout = TimeSpan.FromSeconds(10);

    // Null-tolerant throughout: the constructor's failure path calls this on a half-built
    // instance, where anything past the throwing step was never assigned.
    private void Dispose()
    {
        try
        {
            DisposeSubsystems();
        }
        finally
        {
            // Dalamud disposes this plugin's hooks once Dispose returns or throws, so a run must be
            // stopped or lifted by then even when a step above threw. A no-op after a clean Game.Dispose.
            ZoneControl.Current?.Dispose();
        }

        // Last, so it captures every other subsystem's teardown logging before the DLL unloads.
        DiagnosticLog.Shutdown();
    }

    private void DisposeSubsystems()
    {
#if DEBUG
        PluginInterface.UiBuilder.Draw -= windowSystem.Draw;
#endif
        if (FailureBanner != null) PluginInterface.UiBuilder.Draw -= FailureBanner.Draw;
        if (NativeWindows != null) PluginInterface.UiBuilder.Draw -= NativeWindows.Draw;
        Framework.Update -= OnFrameworkUpdate;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
        ClientState.TerritoryChanged -= OnTerritoryChanged;
        ClientState.Logout -= OnLogout;
        DutyState.DutyStarted -= OnDutyStarted;
        DutyState.DutyWiped -= OnDutyWiped;
        DutyState.DutyCompleted -= OnDutyCompleted;

#if DEBUG
        windowSystem.RemoveAllWindows();
#endif

        TimelineDebug.Shutdown();
        Multiplayer?.Dispose();
        Game?.Dispose();
        Natives.Dispose();
        GameNatives.DisposeGroundVfx();
        opcodeUpdater?.Dispose();
        LogManager?.Dispose();
        MainWindow?.Dispose();
        FailureBanner?.Dispose();
        NativeWindows?.Dispose();
#if DEBUG
        DamageDebugWindow?.Dispose();
        DebugToolsWindow?.Dispose();
#endif

        if (commandsRegistered)
        {
            CommandManager.RemoveHandler(CommandName);
            CommandManager.RemoveHandler(CommandAlias);
        }
    }

    private unsafe void OnFrameworkUpdate(IFramework framework)
    {
        // FrameDeltaTime, not framework.UpdateDelta: UpdateDelta is wall-clock
        // truncated to whole ms, so summing it drifts. FrameDeltaTime is the
        // full-precision delta the game ticks its own animations with.
        var fw = CSFramework.Instance();
        if (fw == null) return;
        // First: the zone guard must run when Game.Tick is paused or throwing.
        Natives.Tick(fw->FrameDeltaTime);
        // Both ticks reach code driven by whatever a relay sent; neither may take the frame
        // pump down.
        try { Runs.Tick(); }
        catch (Exception e) { DiagnosticLog.Warn($"[Plugin] Runs.Tick threw: {e}"); }
        try { Game.Tick(fw->FrameDeltaTime); }
        catch (Exception e) { DiagnosticLog.Warn($"[Plugin] Game.Tick threw: {e}"); }
#if DEBUG
        try { DamageDebugWindow.Instance?.Tick(fw->FrameDeltaTime); }
        catch (Exception e) { DiagnosticLog.Warn($"[Plugin] DamageDebugWindow.Tick threw: {e}"); }
#endif
        try
        {
            // Every frame, not just while the settings are drawn: peers read what the host has
            // selected whether or not its window is open.
            if (Multiplayer.SessionCode != null)
            {
                Multiplayer.PublishSelectedScenario(MainWindow.Selection);
                Multiplayer.PublishScenarioSettings(MainWindow.SelectedScenario);
            }
            Multiplayer.Tick(fw->FrameDeltaTime);
        }
        catch (Exception e) { DiagnosticLog.Warn($"[Plugin] Multiplayer.Tick threw: {e}"); }
    }

    private static IDalamudTextureWrap UploadPicture(RawImageSpecification specs, byte[] pixels) => TextureProvider.CreateFromRaw(specs, pixels, "AnoMech panel");

    private void OnTerritoryChanged(uint territory)
    {
        ZoneControl.NoteTerritoryChanged(territory);
        var row = DataManager.GetExcelSheet<TerritoryType>()?.GetRowOrDefault(territory);
        var isInn = row?.TerritoryIntendedUse.RowId == 2; // TerritoryIntendedUse.Inn
        if (!isInn)
        {
            var name = row?.PlaceName.ValueNullable?.Name.ExtractText() ?? string.Empty;
            LogManager.LogEnterInstance(territory, name);
        }

        if (!isInn)
        {
            NativeWindows.CloseWithPractice();
            return;
        }
        if (Config.OpenSimMenuOnInn)
            NativeWindows.Practice.IsOpen = true;
    }

    private void OnLogout(int type, int code) => ZoneControl.NoteLogout(type, code);

    private void OnDutyStarted(IDutyStateEventArgs args)
        => LogManager.LogCombatStart(args.TerritoryType.RowId);

    private void OnDutyWiped(IDutyStateEventArgs args)
        => LogManager.LogCombatEnd(args.TerritoryType.RowId, wipe: true);

    private void OnDutyCompleted(IDutyStateEventArgs args)
        => LogManager.LogCombatEnd(args.TerritoryType.RowId, wipe: false);

    private void OnCommand(string command, string args)
    {
        switch (args.Trim())
        {
            case "config":
                ToggleConfigUi();
                break;
            case "mp":
            case "multiplayer":
                NativeWindows.ShowMultiplayer();
                break;
            case "start":
                Runs.Start(MainWindow.Selection, solo: false);
                break;
            case "start solo":
                Runs.Start(MainWindow.Selection, solo: true);
                break;
            case "reset":
                Runs.Reset();
                break;
            case "leave":
                Runs.Leave();
                break;
            default:
                ToggleMainUi();
                break;
        }
    }

    public void ToggleConfigUi() => NativeWindows.Settings.IsOpen ^= true;
    public void ToggleScenarioSettings() => NativeWindows.ScenarioSettings.IsOpen ^= true;
#if DEBUG
    public void ToggleDebugTools() => DebugToolsWindow.Toggle();
#endif
    public void ToggleMainUi() => NativeWindows.TogglePractice();

    public void OpenSettings() => NativeWindows.ShowSettings();
}
