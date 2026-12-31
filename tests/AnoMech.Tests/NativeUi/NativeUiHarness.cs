using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AnoMech.Core.Game;
using AnoMech.Multiplayer;
using AnoMech.NativeUi;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Umad;
using AnoMech.Windows;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;

namespace AnoMech.Tests.NativeUi;

// The self-drawn windows over the real MainWindow, a real ImGui context and Dalamud's rule for mouse
// messages: one reaches ImGui, and not the game, only while WantCaptureMouse is set.
internal sealed class NativeUiHarness : IDisposable
{
    public MainWindow Main { get; }
    public ScriptedView View { get; }
    public NativeWindows Windows { get; }
    public NativeWindow Window => Windows.Practice;
    // The window ids and clicks refer to.
    public NativeWindow Target { get; set; }
    public FailureBanner Banner { get; }
    public int LogFolders { get; private set; }
    // How often the player was told that a window, or the banner, could not be drawn.
    public int Notices { get; private set; }
    public int BannerNotices { get; private set; }
    public int Uploads { get; private set; }
    public int LiveTextures { get; private set; }
    public byte[] Pixels { get; private set; } = [];
    public (int Width, int Height) Size { get; private set; }
    public List<string> GameMouse { get; } = [];
    public List<string> GameKeys { get; } = [];
    public Vector2 Mouse { get; private set; } = new(5f, 5f);
    public Action? DrawImGuiWindow { get; set; }
    public FakeGame Fake { get; }
    public Exception? UploadFailure { get; set; }

    // Stands in for the system's, which belongs to whoever runs the tests.
    public string Clipboard
    {
        get => Marshal.PtrToStringUTF8(clipboard)!;
        set
        {
            Marshal.FreeCoTaskMem(clipboard);
            clipboard = Marshal.StringToCoTaskMemUTF8(value);
        }
    }

    private static nint clipboard;
    private readonly Plugin plugin;
    private readonly ImGuiContextPtr context;
    private readonly Game game;
    private readonly IDataManager? dataManager = Plugin.DataManager;
    private bool trackedDown;

    public NativeUiHarness(TestRelay? relay = null)
    {
        Fake = FakeGame.Install();
        foreach (var (name, service) in new (string, object)[]
        {
            (nameof(Plugin.ClientState), DispatchProxy.Create<IClientState, DalamudServices.NullService>()),
            (nameof(Plugin.ObjectTable), DispatchProxy.Create<IObjectTable, DalamudServices.NullService>()),
            (nameof(Plugin.Condition), DispatchProxy.Create<ICondition, DalamudServices.NullService>()),
            (nameof(Plugin.DataManager), DispatchProxy.Create<IDataManager, DalamudServices.NullService>()),
            (nameof(Plugin.Config), new Configuration()),
        })
            DalamudServices.Install(name, service);
        context = ImGui.CreateContext();
        var io = ImGui.GetIO();
        io.DisplaySize = new Vector2(1920f, 1080f);
        io.DeltaTime = 0.05f;
        io.Fonts.Build();
        unsafe
        {
            io.Handle->IniFilename = null;
            io.Handle->GetClipboardTextFn = (delegate* unmanaged[Cdecl]<void*, byte*>)&ReadClipboard;
            io.Handle->SetClipboardTextFn = (delegate* unmanaged[Cdecl]<void*, byte*, void>)&WriteClipboard;
        }
        Clipboard = "";

        game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Practice), new PracticeLoop(game));
        DalamudServices.Install(nameof(Plugin.Multiplayer), relay == null ? new MultiplayerManager()
            : new MultiplayerManager { RelayFactory = relay.Connect, Time = relay.Time, NextSeed = () => 1 });
        plugin = (Plugin)RuntimeHelpers.GetUninitializedObject(typeof(Plugin));
        typeof(Plugin).GetProperty(nameof(Plugin.Runs), BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(plugin, new RunController(game, Plugin.Multiplayer));
        Main = new MainWindow(plugin);
        View = new ScriptedView(Main);
        Windows = new NativeWindows(View, () => LogFolders++, Upload, () => Notices++);
        Banner = new FailureBanner(Upload, () => BannerNotices++);
        Target = Windows.Practice;
        typeof(Plugin).GetProperty("NativeWindows", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(plugin, Windows);
    }

    public PracticePanel Panel => (PracticePanel)Window.Panel!;

    public void Command(string arguments)
        => typeof(Plugin).GetMethod("OnCommand", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(plugin, ["/anomech", arguments]);

    public void OpenMainUi() => plugin.ToggleMainUi();

    public void Open()
    {
        Target.IsOpen = true;
        Settle();
    }

    public void Frame()
    {
        ImGui.GetIO().AddMousePosEvent(Mouse.X, Mouse.Y);
        ImGui.NewFrame();
        DrawImGuiWindow?.Invoke();
        Banner.Draw();
        Windows.Draw();
        ImGui.Render();
    }

    // Enough frames for every animation to finish.
    public void Settle()
    {
        for (var i = 0; i < 20; i++) Frame();
    }

    public void MoveTo(Vector2 screen)
    {
        Mouse = screen;
        Frame();
    }

    public void MoveTo(string id) => MoveTo(CenterOf(id));

    public Vector2 CenterOf(string id)
    {
        var area = Target.Panel!.AreaOf(id) ?? throw new AssertionException($"{id} is not on the panel");
        return Target.Position + new Vector2(area.X + area.Width / 2f, area.Y + area.Height / 2f) * Target.Scale;
    }

    public float Scale => Window.Scale;

    public void Press()
    {
        if (ImGui.GetIO().WantCaptureMouse)
        {
            trackedDown = true;
            ImGui.GetIO().AddMouseButtonEvent(0, true);
        }
        else GameMouse.Add("down");
        Frame();
    }

    public void Release()
    {
        if (ImGui.GetIO().WantCaptureMouse && trackedDown)
        {
            trackedDown = false;
            ImGui.GetIO().AddMouseButtonEvent(0, false);
        }
        else GameMouse.Add("up");
        Frame();
    }

    public bool ButtonStuck => trackedDown;

    public void Click(string id)
    {
        MoveTo(id);
        Press();
        Release();
        Settle();
    }

    public void Wheel(float notches)
    {
        if (ImGui.GetIO().WantCaptureMouse) ImGui.GetIO().AddMouseWheelEvent(0f, notches);
        else GameMouse.Add("wheel");
        Settle();
    }

    // Dalamud keeps a key from the game only while a text box has the keyboard.
    public void Key(ImGuiKey key, bool control = false, bool shift = false)
    {
        var io = ImGui.GetIO();
        if (!io.WantTextInput)
        {
            GameKeys.Add(key.ToString());
            Frame();
            return;
        }
        if (control) io.AddKeyEvent(ImGuiKey.ModCtrl, true);
        if (shift) io.AddKeyEvent(ImGuiKey.ModShift, true);
        io.AddKeyEvent(key, true);
        Frame();
        Frame();
        io.AddKeyEvent(key, false);
        io.AddKeyEvent(ImGuiKey.ModCtrl, false);
        io.AddKeyEvent(ImGuiKey.ModShift, false);
        Frame();
        Frame();
    }

    public void Type(string text)
    {
        foreach (var character in text)
            if (ImGui.GetIO().WantTextInput) ImGui.GetIO().AddInputCharacter(character);
            else GameKeys.Add(character.ToString());
        Settle();
    }

    public void Dispose()
    {
        Banner.Dispose();
        Windows.Dispose();
        Plugin.Multiplayer.Dispose();
        game.Dispose();
        ImGui.DestroyContext(context);
        // Tests without one read no game sheets; the stand-in's generic methods throw.
        DalamudServices.Install(nameof(Plugin.DataManager), dataManager!);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe byte* ReadClipboard(void* user) => (byte*)clipboard;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void WriteClipboard(void* user, byte* text)
    {
        Marshal.FreeCoTaskMem(clipboard);
        clipboard = Marshal.StringToCoTaskMemUTF8(Marshal.PtrToStringUTF8((nint)text));
    }

    private IDalamudTextureWrap Upload(RawImageSpecification specs, byte[] pixels)
    {
        if (UploadFailure != null) throw UploadFailure;
        Uploads++;
        LiveTextures++;
        Pixels = pixels;
        Size = (specs.Width, specs.Height);
        return new Texture(this, pixels, specs.Width, specs.Height);
    }

    // What a window has on screen now, whichever painted last.
    public static (byte[] Pixels, int Width, int Height) PictureOf(NativeWindow window)
    {
        var texture = (Texture)typeof(NativeWindow).GetField("texture", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        return (texture.Pixels, texture.Width, texture.Height);
    }

    private sealed class Texture(NativeUiHarness owner, byte[] pixels, int width, int height) : IDalamudTextureWrap
    {
        public byte[] Pixels => pixels;
        public ImTextureID Handle => new(1);
        public int Width => width;
        public int Height => height;
        public void Dispose() => owner.LiveTextures--;
    }
}

// The real window's state with chosen parts replaced, for states that need the running game.
internal sealed class ScriptedView(IPracticeView inner) : IPracticeView
{
    public Func<PracticeViewState, PracticeViewState> Change { get; set; } = state => state;
    public int Starts { get; private set; }
    public int Stops { get; private set; }

    public bool CustomSetOpen { get => inner.CustomSetOpen; set => inner.CustomSetOpen = value; }
    // Set, the party window needs no session.
    public bool? ShowParty { get; set; }
    public bool PartyOpen
    {
        get => ShowParty ?? inner.PartyOpen;
        set
        {
            if (ShowParty == null) inner.PartyOpen = value;
            else ShowParty = value;
        }
    }
    public bool MultiplayerOpen { get => inner.MultiplayerOpen; set => inner.MultiplayerOpen = value; }
    public Func<long?>? Raise { get; set; }
    public long? RaiseOffer => Raise == null ? inner.RaiseOffer : Raise();
    public bool StaysOpen => inner.StaysOpen;
    public void Follow() => inner.Follow();
    public void DrawCustomSet() => inner.DrawCustomSet();
    public void DrawParty() => inner.DrawParty();
    public void DrawMultiplayer() => inner.DrawMultiplayer();
    public Action? DrawRaise { get; set; }
    public void DrawRaiseOffer() => (DrawRaise ?? inner.DrawRaiseOffer)();
    public bool IssuesOpen { get => inner.IssuesOpen; set => inner.IssuesOpen = value; }
    public PracticeViewState Read() => Change(inner.Read());
    public void Select(MenuItem item) => inner.Select(item);
    public void SelectRole(int index) => inner.SelectRole(index);
    public void SelectStrat(int index) => inner.SelectStrat(index);
    public void SelectWaymark(int index) => inner.SelectWaymark(index);
    public void SetGodMode(bool on) => inner.SetGodMode(on);
    public void ToggleIssues() => inner.ToggleIssues();
    public void SetAutoRestart(bool on) => inner.SetAutoRestart(on);
    public void SetSolo(bool on) => inner.SetSolo(on);
    public void StopSet() => inner.StopSet();
    public Action<string>? SeedTyped { get; set; }
    public void SetSeed(string text) => (SeedTyped ?? inner.SetSeed)(text);
    public void PasteSeed() => inner.PasteSeed();
    public void ClearSeed() => inner.ClearSeed();
    public void ReuseSeed() => inner.ReuseSeed();
    public void CopySeed() => inner.CopySeed();
    public void OpenSettings() => inner.OpenSettings();
    public IScenario? SelectedScenario => inner.SelectedScenario;
    public string ScenarioTitle => inner.ScenarioTitle;
    public Action? DrawSettings { get; set; }
    public void DrawScenarioSettings() => (DrawSettings ?? inner.DrawScenarioSettings)();
    public void ToggleScenarioSettings() => inner.ToggleScenarioSettings();
    public void ToggleCustomSet() => inner.ToggleCustomSet();
    public void ToggleMultiplayer() => inner.ToggleMultiplayer();
#if DEBUG
    public int DebugToolToggles { get; private set; }
    public void SetBotControls(bool on) => inner.SetBotControls(on);
    public void SetSpeed(int speed) => inner.SetSpeed(speed);
    public void ToggleDebugTools() => DebugToolToggles++;
#endif
    public void Start() => Starts++;
    public void StopOrLeave() => Stops++;
}
