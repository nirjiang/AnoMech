#if DEBUG
using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace AnoMech.Windows;

// The developer tools, kept on ImGui: only debug builds have them.
internal sealed class DebugToolsWindow : Window, IDisposable
{
    private readonly DebugMenu menu;

    public DebugToolsWindow(Plugin plugin) : base("AnoMech 除錯工具###AnoMechDebugTools")
    {
        menu = new DebugMenu(plugin);
        Size = new Vector2(620f, 640f);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void Dispose() => menu.Dispose();

    public override void Draw()
    {
        ImGui.BeginDisabled(Plugin.Practice.InSet);
        menu.DrawDebugContent();
        ImGui.EndDisabled();
    }
}
#endif
