using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;

namespace AnoMech.NativeUi;

// The self-drawn windows and which of them is in front: the one last opened or clicked.
internal sealed class NativeWindows : IDisposable
{
    public NativeWindow Practice { get; }
    public NativeWindow Issues { get; }
    public NativeWindow Settings { get; }
    public NativeWindow ScenarioSettings { get; }
    public NativeWindow CustomSet { get; }
    public NativeWindow Party { get; }
    public NativeWindow Multiplayer { get; }
    public NativeWindow RaiseOffer { get; }

    private readonly IPracticeView view;
    private readonly NativeWindow[] all;
    private readonly List<NativeWindow> backToFront;
    private readonly Action drawingFailed;
    private NativeWindow? raised;
    // The offer whose window broke, which stays down until it is asked for again.
    private long? closedRaise;

    // `drawingFailed` tells the player; it runs once for however many windows break before one is reopened.
    public NativeWindows(IPracticeView view, Action openLogs, Func<RawImageSpecification, byte[], IDalamudTextureWrap> upload, Action drawingFailed)
    {
        this.view = view;
        this.drawingFailed = drawingFailed;
        Practice = new NativeWindow("practice", new Vector2(0.5f), collapsed => new PracticePanel(view, collapsed), upload);
        Issues = Bound("issues", new Vector2(0.95f, 0.5f), collapsed => new IssuesPanel(collapsed), () => view.IssuesOpen, open => view.IssuesOpen = open);
        Settings = new NativeWindow("settings", new Vector2(0.5f), _ => new SettingsPanel(openLogs), upload);
        ScenarioSettings = new NativeWindow("scenario-settings", new Vector2(0.03f, 0.5f), collapsed => new ScenarioSettingsPanel(view, collapsed), upload);
        CustomSet = Beside("custom-set", new Vector2(0.92f, 0.3f), "連續練習", view.DrawCustomSet, () => view.CustomSetOpen, open => view.CustomSetOpen = open);
        Party = Beside("party", new Vector2(0.92f, 0.3f), "隊伍", view.DrawParty, () => view.PartyOpen, open => view.PartyOpen = open);
        Multiplayer = Beside("multiplayer", new Vector2(0.05f, 0.3f), "多人連線", view.DrawMultiplayer, () => view.MultiplayerOpen, open => view.MultiplayerOpen = open);
        RaiseOffer = Bound("raise-offer", new Vector2(0.5f, 0.2f), _ => new NamedFormPanel("復活", view.DrawRaiseOffer, new Vector2(280f, 160f), collapsed: false, dismissable: false),
            () => view.RaiseOffer is { } offer && offer != closedRaise, open => closedRaise = open ? null : view.RaiseOffer);
        all = [Practice, Issues, Settings, ScenarioSettings, CustomSet, Party, Multiplayer, RaiseOffer];
        backToFront = [.. all];

        NativeWindow Bound(string name, Vector2 anchor, Func<bool, NativePanel> create, Func<bool> get, Action<bool> set) => new BoundWindow(name, anchor, create, upload, get, set);

        // On screen only next to the unfolded practice window.
        NativeWindow Beside(string name, Vector2 anchor, string title, Action describe, Func<bool> get, Action<bool> set)
            => Bound(name, anchor, collapsed => new NamedFormPanel(title, describe, new Vector2(400f, 600f), collapsed),
                () => Practice is { IsOpen: true, Panel.Collapsed: false } && get(), set);
    }

    public void Draw()
    {
        view.Follow();
        if (view.StaysOpen && !Practice.Failed) Practice.IsOpen = true;
        var anyOpen = false;
        foreach (var window in all)
        {
            anyOpen |= window.IsOpen;
            if (window.JustOpened || window == raised) BringToFront(window);
        }
        raised = null;
        NativeWindow? top = null;
        if (anyOpen && !BlockedByImGui())
        {
            top = backToFront.FindLast(window => window.Covers(ImGui.GetMousePos()));
            if (top != null && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) BringToFront(top);
        }
        foreach (var window in backToFront)
        {
            var failures = window.Failures;
            window.Draw(window == top);
            if (window.Failures != failures && !all.Any(other => other != window && WaitsToReopen(other))) drawingFailed();
        }
    }

    // Opens or closes the practice window, unless a drawing error closed something: then all of it comes back.
    public void TogglePractice()
    {
        var failed = all.Where(WaitsToReopen).ToArray();
        if (failed.Length == 0)
        {
            Practice.IsOpen ^= true;
            return;
        }
        foreach (var window in failed) window.Reopen();
        Practice.IsOpen = true;
    }

    private bool WaitsToReopen(NativeWindow window) => window.Failed && (window != RaiseOffer || view.RaiseOffer is { } offer && offer == closedRaise);

    public void ShowSettings()
    {
        Settings.IsOpen = true;
        // Asked for from inside another window's drawing, so its place changes on the next frame.
        raised = Settings;
    }

    public void ShowMultiplayer()
    {
        Practice.IsOpen = true;
        Multiplayer.IsOpen = true;
    }

    // What belongs to the practice window goes with it when the player leaves the inn.
    public void CloseWithPractice()
    {
        Practice.IsOpen = false;
        ScenarioSettings.IsOpen = false;
    }

    public void Dispose()
    {
        foreach (var window in all) window.Dispose();
    }

    private void BringToFront(NativeWindow window)
    {
        backToFront.Remove(window);
        backToFront.Add(window);
    }

    // An open popup or modal takes every click outside it, as it does from ImGui's own windows.
    private static bool BlockedByImGui()
        => ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow | ImGuiHoveredFlags.AllowWhenBlockedByPopup | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)
           || ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup);

    // Open while something else says so.
    private sealed class BoundWindow(string name, Vector2 anchor, Func<bool, NativePanel> create, Func<RawImageSpecification, byte[], IDalamudTextureWrap> upload, Func<bool> get, Action<bool> set)
        : NativeWindow(name, anchor, create, upload)
    {
        public override bool IsOpen { get => get(); set => set(value); }
    }
}
