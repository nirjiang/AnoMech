using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Localization;
using AnoMech.NativeUi;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Umad.P4KefkaSays;
using AnoMech.Windows;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Tests.NativeUi;

// Saves what the panel really draws, for looking at. ANOMECH_PREVIEW_DIR names the folder.
[Explicit]
public class NativePanelPreviews
{
    private static readonly Vector4 Running = new(0.35f, 0.85f, 0.45f, 1f), Mistake = new(1f, 0.65f, 0.25f, 1f), Idle = new(0.6f, 0.6f, 0.6f, 1f);

    private static readonly Func<PracticeViewState, PracticeViewState> Ready = state => state with { StartLock = null, StatusColor = Idle };

    [Test]
    public void SaveEveryState([Values(100, 150)] int percent)
    {
        using var ui = new NativeUiHarness();
        ImGui.GetIO().FontGlobalScale = percent / 100f;
        ui.View.Change = Ready;
        ui.Open();
        ui.Click("zone-row:Futures Rewritten");
        ui.MoveTo("zone-row:Dancing Mad");
        ui.Settle();
        Save(ui, $"1-menu-{percent}");

        Pick(ui, "Futures Rewritten", "Full phase");
        ui.Settle();
        Save(ui, $"2-selected-{percent}");

        ui.Click("waymark");
        ui.MoveTo("option:1");
        ui.Settle();
        Save(ui, $"3-dropdown-{percent}");
        ui.MoveTo(new Vector2(5f, 5f));
        ui.Settle();

        Pick(ui, "Dancing Mad", "P3 Limit Cut");
        ui.Settle();
        Save(ui, $"4-solo-{percent}");

        Pick(ui, "妖星亂舞", "P3 第一次決戰");
        ((IPracticeView)ui.Main).SelectRole(1);
        Plugin.Config.KeepGoingAfterHits = true;
        ui.View.Change = state => state with
        {
            Zones = [state.Zones.First(zone => Holds(zone, state.Selected))], StartLock = null, StartLabel = "重新開始", StopLabel = "離開",
            Status = "完成但有失誤", StatusColor = Mistake, IssueCount = 4, RunIssues = Issues, RunIssueCount = Issues.Length, Streak = 4,
            CanClose = false, RunActive = true, RunSettled = true,
        };
        ui.MoveTo("status");
        ui.Settle();
        Save(ui, $"5-mistakes-{percent}");

        ui.View.Change = state => state with
        {
            Zones = [state.Zones.First(zone => Holds(zone, state.Selected))], StartLock = "連續練習進行中，結束後才能更改。", StartLabel = "重新開始", StopLabel = "離開",
            Status = "進行中（有失誤）", StatusColor = Mistake, SetProgress = "連續練習 2 / 5", CanStopSet = true, Streak = 12, CanClose = false, RunActive = true,
            RoleLock = "鎖定", StratLock = "鎖定", WaymarkLock = "鎖定", AutoRestartLock = "鎖定", HasMultiplayer = true,
        };
        ui.MoveTo(new Vector2(5f, 5f));
        ui.Settle();
        Save(ui, $"extra/set-{percent}");
    }

#if DEBUG
    // The seed controls, which a release build has no listed scenario for.
    [Test]
    public void SaveTheSeedControls()
    {
        using var ui = new NativeUiHarness();
        ui.View.Change = state => Ready(state) with { Seed = "2072691059", LastSeed = "上次 2072691059（第 12 次，23:59:59）", CanReuseSeed = true, LastResult = "結果（23:59:59）：failed: Fell off the arena" };
        Pick(ui, "The Weapon's Refrain", "P1 Garuda Complete");
        ui.Open();
        Save(ui, "extra/seed-debug-100");
        ui.Click("seed");
        ui.Settle();
        Save(ui, "extra/seed-typing-100");
    }
#endif

    private static bool Holds(MenuZone zone, MenuItem? item) => zone.Groups.Any(group => group.Items.Contains(item!));

    private static readonly RunIssue[] Issues =
    [
        new(12.34f, "") { IsPlayer = true, Target = "You", Role = "MainTank", Reason = "Fell off the arena", Position = "NE 21.4y (X 15.1, Z -15.2)" },
        new(27.5f, "") { Target = "Bot 3", Role = "RegenHealer", Reason = "Feather Rain (stood under a feather)", Position = "S 8.0y (X 0.3, Z 8.0)" },
        new(36.8f, "") { Target = "You", Role = "MainTank", Reason = "Stood in the wrong tower, so the raid took the unsoaked explosion and everyone in it" },
        new(41.02f, "Fell off the arena"),
    ];

    [Test]
    public void SaveTheOtherWindows([Values(100, 150)] int percent)
    {
        using var ui = new NativeUiHarness();
        ImGui.GetIO().FontGlobalScale = percent / 100f;
        ui.Target = ui.Windows.Settings;
        ui.Open();
        Save(ui, $"7-settings-{percent}");
        ui.Click("threshold");
        ui.Key(ImGuiKey.A, control: true);
        ui.Settle();
        Save(ui, $"extra/settings-typing-{percent}");
        ui.Click("actions");
        ui.MoveTo(new Vector2(5f, 5f));
        ui.Settle();
        Save(ui, $"extra/settings-locked-{percent}");
        ui.Target.IsOpen = false;

        ui.Target = ui.Windows.Issues;
        ui.Open();
        Save(ui, $"extra/issues-off-{percent}");
        Plugin.Config.KeepGoingAfterHits = true;
        Pick(ui, "The Weapon's Refrain", "P1 Garuda Complete");
        Plugin.Game.ZoneIn(ui.Main.SelectedScenario!.Phase.Zone, SessionMode.Local);
        Plugin.Game.StartScenario(new RunScenarioParams(ui.Main.SelectedScenario!, new LocalPartyProvider(), 0, 0, 1));
        ui.Fake.Frame(1f / 60f, Plugin.Game.Tick);
        ((List<RunIssue>)Plugin.Game.PracticeIssues).AddRange(Issues);
        ui.Settle();
        // The practice window is drawn too, so the last upload may be its own.
        var (pixels, wide, high) = NativeUiHarness.PictureOf(ui.Windows.Issues);
        Save($"6-issues-{percent}", wide, high, pixels);
        for (var i = 0; i < 12; i++) ((List<RunIssue>)Plugin.Game.PracticeIssues).Add(Issues[i % 4] with { Time = 50f + i * 7f });
        ui.Settle();
        Save(ui, $"extra/issues-scrolled-{percent}");
    }

    // The panel where it is drawn, on a stand-in for the game's picture.
    [Test]
    public void SaveASmallScreenAtALargeScale([Values] bool scenarioSettings)
    {
        using var ui = new NativeUiHarness();
        ImGui.GetIO().DisplaySize = new Vector2(1280f, 720f);
        ImGui.GetIO().FontGlobalScale = 1.5f;
        ui.View.Change = Ready;
        if (scenarioSettings)
        {
            ui.Target = ui.Windows.ScenarioSettings;
            var view = (IPracticeView)ui.Main;
            view.Select(view.Read().Zones.SelectMany(zone => zone.Groups).SelectMany(group => group.Items).First(item => item.Scenario.GetType().Name == "FruP4UsurperAndOracleScenario"));
        }
        else Pick(ui, "Futures Rewritten", "Full phase");
        ui.Open();
        SaveScreen(ui, scenarioSettings ? "9-scenario-screen-1280x720-150" : "8-screen-1280x720-150", ui.Target);
    }

    private static void SaveScreen(NativeUiHarness ui, string name, params NativeWindow[] windows)
    {
        var (width, height) = ((int)ImGui.GetIO().DisplaySize.X, (int)ImGui.GetIO().DisplaySize.Y);
        var screen = new byte[width * height * 4];
        for (var i = 0; i < screen.Length; i += 4) (screen[i], screen[i + 1], screen[i + 2], screen[i + 3]) = (120, 105, 90, 255);
        foreach (var window in windows)
        {
            var picture = NativeUiHarness.PictureOf(window);
            var corner = window.Position - new Vector2(NativePanel.Shadow * window.Scale);
            var (left, top) = ((int)MathF.Round(corner.X), (int)MathF.Round(corner.Y));
            for (var y = Math.Max(0, -top); y < picture.Height && y + top < height; y++)
                for (var x = Math.Max(0, -left); x < picture.Width && x + left < width; x++)
                {
                    var from = (y * picture.Width + x) * 4;
                    var to = ((y + top) * width + x + left) * 4;
                    for (var c = 0; c < 3; c++) screen[to + c] = (byte)((picture.Pixels[from + c] * picture.Pixels[from + 3] + screen[to + c] * (255 - picture.Pixels[from + 3])) / 255);
                }
        }
        Save(name, width, height, screen);
    }

    private static readonly (int Percent, bool SmallScreen)[] Sizes = [(100, false), (150, false), (150, true)];

    // One window alone at each scale, and among the windows it is seen with on a small screen.
    private static void SaveAt(NativeUiHarness ui, string name, (int Percent, bool SmallScreen) size)
    {
        ui.MoveTo(new Vector2(5f, 5f));
        ui.Settle();
        if (!size.SmallScreen)
        {
            var picture = NativeUiHarness.PictureOf(ui.Target);
            Save($"{name}-{size.Percent}", picture.Width, picture.Height, picture.Pixels);
        }
        else
        {
            var windows = ui.Windows;
            SaveScreen(ui, $"{name}-1280x720-150", new[] { windows.Practice, windows.Multiplayer, windows.Party, windows.CustomSet, windows.RaiseOffer }.Where(window => window.IsOpen).ToArray());
        }
    }

    private static void Resize((int Percent, bool SmallScreen) size)
    {
        ImGui.GetIO().FontGlobalScale = size.Percent / 100f;
        if (size.SmallScreen) ImGui.GetIO().DisplaySize = new Vector2(1280f, 720f);
    }

    [Test]
    public void SaveTheCustomSet([ValueSource(nameof(Sizes))] (int Percent, bool SmallScreen) size)
    {
        using var ui = new NativeUiHarness();
        Resize(size);
        ui.View.Change = Ready;
        ui.Open();
        ((IPracticeView)ui.Main).ToggleCustomSet();
        ui.Target = ui.Windows.CustomSet;
        SaveAt(ui, "extra/custom-set-empty", size);
        foreach (var label in new[] { "P1 Garuda Complete", "P2 Ifrit Complete", "Ultimate Predation" })
        {
            Pick(ui, "The Weapon's Refrain", label);
            ui.Settle();
            ui.ClickOn("＋ 加入目前練習");
        }
        SaveAt(ui, "10-custom-set", size);
    }

    [Test]
    public void SaveASession([Values] bool hosting, [ValueSource(nameof(Sizes))] (int Percent, bool SmallScreen) size)
    {
        var who = hosting ? "host" : "guest";
        using var session = SessionHarness.Joined(hosting, windows => windows.Multiplayer);
        var ui = session.Ui;
        Resize(size);
        if (hosting) ((IPracticeView)ui.Main).Select(((IPracticeView)ui.Main).Read().Zones.SelectMany(z => z.Groups).SelectMany(g => g.Items).First(i => i.Scenario.GetType().Name == "UmadP2ForsakenScenario"));
        else session.OtherPicks("UmadP2ForsakenScenario");
        session.Settle();
        SaveAt(ui, $"extra/multiplayer-{who}-no-seat", size);
        Plugin.Multiplayer.ClaimRole(PartyRole.MainTank);
        session.Settle();
        session.Do(other => other.ClaimRole(PartyRole.OffTank));
        session.Settle();
        SaveAt(ui, $"{(hosting ? 11 : 12)}-multiplayer-{who}", size);
        ui.Target = ui.Windows.Party;
        SaveAt(ui, $"{(hosting ? 13 : 14)}-party-{who}", size);
        if (!hosting)
        {
            Plugin.Multiplayer.Session.ScenarioSettings = ["Number: MT 1, OT 2", "Hello World: H1 Near, H2 Far", "Swivel Cannon: Left", "Spinner rotation: CounterClockwise"];
            ui.Target = ui.Windows.ScenarioSettings;
            ui.Open();
            if (!size.SmallScreen) SaveAt(ui, "extra/scenario-guest", size);
            return;
        }
        ui.ClickOn("…");
        SaveAt(ui, "extra/party-menu", size);
        ui.ClickOn("封鎖…");
        SaveAt(ui, "extra/party-ban", size);
    }

    [Test]
    public void SaveTheMultiplayerSetup([ValueSource(nameof(Sizes))] (int Percent, bool SmallScreen) size)
    {
        using var ui = new NativeUiHarness();
        Resize(size);
        // Already answered, so no server is asked.
        const string server = "127.0.0.1:9";
        (Plugin.Config.UseCustomRelay, Plugin.Config.RelayServerUrl) = (true, server);
        foreach (var (field, value) in new (string, object)[] { ("url", server), ("checkedAtMs", Environment.TickCount64), ("state", RelayServerStatus.Reachability.Online) })
            typeof(RelayServerStatus).GetField(field, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.SetValue(null, value);
        ui.View.Change = Ready;
        ui.Open();
        ((IPracticeView)ui.Main).ToggleMultiplayer();
        ui.Target = ui.Windows.Multiplayer;
        SaveAt(ui, "15-multiplayer-setup", size);
        ui.Click("##joincode");
        ui.Type("ABC10");
        ui.Key(ImGuiKey.Enter);
        ui.Settle();
        SaveAt(ui, "extra/multiplayer-setup-code", size);
        Plugin.Config.RelayServerUrl = " ";
        SaveAt(ui, "extra/multiplayer-setup-no-address", size);
    }

    [Test]
    public void SaveTheRaiseOfferAndTheBanner([ValueSource(nameof(Sizes))] (int Percent, bool SmallScreen) size)
    {
        using var ui = new NativeUiHarness();
        Resize(size);
        Plugin.Config.EnableMechanicResultMarks = false;
        (ui.View.Raise, ui.View.DrawRaise) = (() => 1, () =>
        {
            SettingsUi.TextWrapped($"{SettingsGrid.RoleLabel(PartyRole.RegenHealer)} 想要復活你。");
            SettingsUi.Button("接受##accept", NativePanel.Accent);
            SettingsUi.SameLine();
            SettingsUi.Button("拒絕##decline");
        });
        ui.Target = ui.Windows.RaiseOffer;
        SaveAt(ui, "16-raise-offer", size);
        if (size.SmallScreen) return;
        foreach (var (name, reason) in new[] { ("17-banner", "Fell off the arena"), ("extra/banner-long", Issues[2].Reason!) })
        {
            typeof(Game).GetMethod("OnMechanicFailed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, [typeof(string)])!.Invoke(Plugin.Game, [reason]);
            ui.Frame();
            Save(ui, $"{name}-{size.Percent}");
        }
    }

    // Every listed scenario's settings, then the long ones again at their end and in a session.
    [Test]
    public void SaveScenarioSettings([Values(100, 150)] int percent)
    {
        using var ui = new NativeUiHarness();
        ImGui.GetIO().FontGlobalScale = percent / 100f;
        ui.Target = ui.Windows.ScenarioSettings;
        ui.Open();
        var view = (IPracticeView)ui.Main;
        foreach (var item in view.Read().Zones.SelectMany(zone => zone.Groups).SelectMany(group => group.Items).ToArray())
        {
            view.Select(item);
            // Regional versions of one scenario have settings of their own.
            for (var strat = 0; strat < Math.Max(1, view.Read().Strats.Count); strat++)
            {
                if (view.Read().Strats.Count > 0) view.SelectStrat(strat);
                var name = ui.Main.SelectedScenario!.GetType().Name + (item.Japan ? "-JP" : "");
                if (!saved.Add((name, percent))) continue;
                ui.MoveTo(new Vector2(5f, 5f));
                ui.Settle();
                Save(ui, $"scenarios-{percent}/{name}");
                var panel = (ScenarioSettingsPanel)ui.Target.Panel!;
                foreach (var header in panel.Form.Items.Where(i => i.Kind == SettingKind.Header).Select(i => i.Id).ToArray())
                {
                    ui.MoveTo("header");
                    ui.Wheel(-100f);
                    ui.Click(header);
                }
                if (panel.ScrollRange <= 0f) continue;
                ui.MoveTo("header");
                ui.MoveTo(ui.Mouse + new Vector2(0f, 100f));
                for (var page = 2; panel.Scroll < panel.ScrollRange; page++)
                {
                    ui.Wheel(-6f);
                    Save(ui, $"scenarios-{percent}/{name}-{page}");
                }
            }
        }
    }

    // The ones the menu leaves out, what a session changes, and an open list and a locked window.
    [Test]
    public void SaveScenarioSettingsStates([Values(100, 150)] int percent)
    {
        using var ui = new NativeUiHarness();
        ImGui.GetIO().FontGlobalScale = percent / 100f;
        ui.Target = ui.Windows.ScenarioSettings;
        ui.Open();
        var listed = ScenarioCatalog.Create().Scenarios.Select(s => s.GetType()).ToHashSet();
        foreach (var scenario in ScenarioRun.WithHiddenPractices(ScenarioCatalog.Create()).Where(s => !listed.Contains(s.GetType())))
        {
            ui.View.DrawSettings = () => ScenarioSettings.Draw(scenario, inSession: false);
            ui.Settle();
            Save(ui, $"scenarios-{percent}/hidden-{scenario.GetType().Name}");
        }
        ui.View.DrawSettings = null;

        Pick(ui, "Futures Rewritten", "Diamond Dust");
        ui.Settle();
        var panel = (ScenarioSettingsPanel)ui.Target.Panel!;
        ui.Click(panel.Form.Items.First(i => i.Kind == SettingKind.Combo).Id);
        ui.MoveTo("option:2");
        ui.Settle();
        Save(ui, $"extra/scenario-dropdown-{percent}");
        ui.MoveTo("header");
        ui.Press();
        ui.Release();
        ui.View.DrawSettings = () =>
        {
            SettingsUi.BeginDisabled();
            ui.Main.SelectedScenario!.DrawSettings();
            SettingsUi.EndDisabled();
        };
        ui.Settle();
        Save(ui, $"extra/scenario-locked-{percent}");

        PerRole.ForceSeats = true;
        try
        {
            Pick(ui, "The Omega Protocol", "P5 Delta");
            typeof(AnoMech.Multiplayer.MultiplayerManager).GetProperty("IsHost")!.SetValue(Plugin.Multiplayer, true);
            ui.View.DrawSettings = () => ScenarioSettings.Draw(ui.Main.SelectedScenario, inSession: true);
            ui.Settle();
            ui.Click("為每位玩家指定機制");
            foreach (var id in new[] { "有##mon", "近##hw" })
                ui.Click(panel.Form.Items.First(i => i.Id.StartsWith(id)).Id);
            ui.Click(panel.Form.Items.First(i => i.Options.Count == 8).Id);
            ui.Click("option:1");
            foreach (var id in new[] { "有##mon", "近##hw" })
                ui.Click(panel.Form.Items.First(i => i.Id.StartsWith(id)).Id);
            ui.MoveTo("header");
            ui.Settle();
            Save(ui, $"extra/scenario-host-{percent}");
            ui.MoveTo(ui.Mouse + new Vector2(0f, 100f));
            ui.Wheel(-100f);
            Save(ui, $"extra/scenario-host-end-{percent}");

            // The longest recap: every seat asked for a pair of debuffs.
            Pick(ui, "Dancing Mad", "P4 Kefka Says");
            var overrides = (UmadP4KefkaSaysStateOverrides)ui.Main.SelectedScenario!.SettingsOverrides!;
            for (var seat = 0; seat < 8; seat++)
            {
                overrides.Debuffs.Set((PartyRole)seat, (GrandCrossDebuffs)seat);
                overrides.FloodDebuffs.Set((PartyRole)seat, (FloodDebuffs)(seat % 4));
            }
            // The scenario doesn't offer this part itself.
            ui.View.DrawSettings = ui.Main.SelectedScenario!.DrawPerPlayerSettings;
            ui.MoveTo(new Vector2(5f, 5f));
            ui.Settle();
            Save(ui, $"extra/scenario-recap-kefka-{percent}");
            ui.View.DrawSettings = () => ScenarioSettings.Draw(ui.Main.SelectedScenario, inSession: true);
            typeof(AnoMech.Multiplayer.MultiplayerManager).GetProperty("IsHost")!.SetValue(Plugin.Multiplayer, false);
            Plugin.Multiplayer.Session.ScenarioSettings = ScenarioSettingsSummary.Describe(overrides);
            ui.Settle();
            Save(ui, $"extra/scenario-guest-kefka-{percent}");
        }
        finally
        {
            PerRole.ForceSeats = false;
        }
    }

    private static readonly HashSet<(string, int)> saved = [];

    [Test]
    public void SaveTheTightestTexts([Values(100, 150)] int percent)
    {
        using var ui = new NativeUiHarness();
        ImGui.GetIO().FontGlobalScale = percent / 100f;
        var view = (IPracticeView)ui.Main;
        var longest = view.Read().Zones.SelectMany(zone => zone.Groups).SelectMany(group => group.Items).MaxBy(item =>
        {
            view.Select(item);
            return view.Read().Strats.Select(name => name.Length).DefaultIfEmpty().Max();
        })!;
        view.Select(longest);
        var strats = view.Read().Strats.ToList();
        view.SelectStrat(strats.IndexOf(strats.MaxBy(name => name.Length)!));
        ui.View.Change = state => state with { StartLock = MainWindow.Chinese("Cannot start: busy (cutscene, NPC event, crafting, trading, zoning, combat, mounted, queued, etc.)."), Status = "進行中（有失誤）", StatusColor = Mistake };
        ui.Open();
        Save(ui, $"extra/hint-{percent}");
        ui.Click("strat");
        Save(ui, $"extra/long-dropdown-{percent}");
        ui.Click("option:0");
        ui.Click("collapse");
        Save(ui, $"extra/collapsed-{percent}");
    }

    [Test]
    public void EveryCharacterShownHasAGlyph()
    {
        using var ui = new NativeUiHarness();
        var view = (IPracticeView)ui.Main;
        var shown = new HashSet<char>(MissingGlyphs.PanelText);
        foreach (var item in view.Read().Zones.SelectMany(zone => zone.Groups).SelectMany(group => group.Items).ToArray())
        {
            view.Select(item);
            var state = view.Read();
            foreach (var line in state.Strats.Concat(state.Roles).Concat(state.Waymarks)
                .Concat([ZhTw.Text(state.ZoneName), state.Title, ZhTw.Text(item.Label), state.Description is { } text ? ZhTw.Text(text) : ""])) shown.UnionWith(line);
        }
        TestContext.Out.WriteLine($"{shown.Count} characters, not in Microsoft JhengHei UI itself: {new string(MissingGlyphs.Of("Microsoft JhengHei UI", shown))}");
        Assert.That(MissingGlyphs.InAnyFont(MissingGlyphs.Of("Microsoft JhengHei UI", shown)), Is.Empty);
    }

    [Test]
    public void MeasureFrames([Values(100, 150)] int percent)
    {
        using var ui = new NativeUiHarness();
        ImGui.GetIO().FontGlobalScale = percent / 100f;
        ui.View.Change = Ready;
        Pick(ui, "Futures Rewritten", "Diamond Dust");
        ui.Open();
        Report("idle frame", 2000, _ => { });
        Report("repaint frame", 300, i => ui.View.Change = state => Ready(state) with { Status = $"待命{i}" });

        void Report(string name, int frames, Action<int> before)
        {
            var times = new double[frames];
            for (var i = 0; i < frames; i++)
            {
                before(i);
                ImGui.NewFrame();
                var from = Stopwatch.GetTimestamp();
                ui.Windows.Draw();
                times[i] = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
                ImGui.Render();
            }
            Array.Sort(times);
            TestContext.Out.WriteLine($"{percent}% {name}: median {times[frames / 2]:F4} ms, p99 {times[frames * 99 / 100]:F4} ms, max {times[^1]:F4} ms, {ui.Size.Width}x{ui.Size.Height}");
        }
    }

    private static void Pick(NativeUiHarness ui, string zone, string label)
        => ((IPracticeView)ui.Main).Select(((IPracticeView)ui.Main).Read().Zones.Single(z => z.Name == zone).Groups.SelectMany(g => g.Items).First(i => i.Label == label));

    private static void Save(NativeUiHarness ui, string name) => Save(name, ui.Size.Width, ui.Size.Height, ui.Pixels);

    private static void Save(string name, int width, int height, byte[] pixels)
    {
        var folder = Environment.GetEnvironmentVariable("ANOMECH_PREVIEW_DIR") ?? TestContext.CurrentContext.WorkDirectory;
        var rows = new byte[(width * 4 + 1) * height];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var from = (y * width + x) * 4;
                var to = y * (width * 4 + 1) + 1 + x * 4;
                (rows[to], rows[to + 1], rows[to + 2], rows[to + 3]) = (pixels[from + 2], pixels[from + 1], pixels[from], pixels[from + 3]);
            }
        using var data = new MemoryStream();
        using (var zlib = new ZLibStream(data, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(rows);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        (header[8], header[9]) = (8, 6);
        var path = Path.Combine(folder, name + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk("IHDR", header);
        Chunk("IDAT", data.ToArray());
        Chunk("IEND", []);

        void Chunk(string type, byte[] body)
        {
            var typed = System.Text.Encoding.ASCII.GetBytes(type).Concat(body).ToArray();
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, body.Length);
            file.Write(number);
            file.Write(typed);
            BinaryPrimitives.WriteUInt32BigEndian(number, Crc(typed));
            file.Write(number);
        }
    }

    private static uint Crc(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
        }
        return ~crc;
    }
}
