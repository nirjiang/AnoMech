using System;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;

namespace AnoMech.NativeUi;

// The text field being typed into. A see-through ImGui box runs the editing: while one is active
// Dalamud keeps every key from the game and feeds it the input method, and the keyboard is the
// game's again on the first frame the box isn't there, whatever ended it.
internal sealed class TextEntry(string id, string text, int maxLength, ImGuiInputTextFlags filter, Action<string> changed, Action? entered)
{
    // ImGui hands the box the keyboard a frame or two after it is asked to.
    private const int StartFrames = 10;
    private const ImGuiWindowFlags BoxFlags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings
        | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoMouseInputs | ImGuiWindowFlags.NoNavInputs | ImGuiWindowFlags.NoFocusOnAppearing;
    private static readonly ImGuiCol[] Colors =
        [ImGuiCol.Text, ImGuiCol.FrameBg, ImGuiCol.FrameBgHovered, ImGuiCol.FrameBgActive, ImGuiCol.TextSelectedBg, ImGuiCol.Border, ImGuiCol.NavHighlight];

    private bool placed = true;
    private bool active;
    private int frames;

    public string Id => id;
    public string Text { get; private set; } = text;
    // The selection runs between the two.
    public int Anchor { get; private set; }
    public int Caret { get; private set; }
    // Where the panel shows the caret, for the input method's own window.
    public Vector2 CaretAt { get; set; }
    public float ScrolledBy { get; set; }

    public void Select(int anchor, int caret) => (Anchor, Caret, placed) = (anchor, caret, true);

    // Returns whether the field still has the keyboard.
    public bool Run(Vector2 caret, ImGuiViewportPtr viewport)
    {
        var (before, selected) = (Text, (Anchor, Caret));
        var io = ImGui.GetIO();
        var style = ImGui.GetStyle();
        // The panel decides what a click on it does; ImGui would take it for one outside the box.
        var clicked = io.MouseClicked[0];
        io.MouseClicked[0] = false;
        ImGui.SetNextWindowViewport(viewport.ID);
        ImGui.SetNextWindowPos(caret - style.FramePadding - new Vector2(ImGui.CalcTextSize(Text[..Caret]).X, 0f));
        ImGui.SetNextWindowSize(new Vector2(viewport.Size.X, ImGui.GetFrameHeight()));
        if (frames == 0) ImGui.SetNextWindowFocus();
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        foreach (var color in Colors) ImGui.PushStyleColor(color, Vector4.Zero);
        var next = Text;
        var enter = false;
        ImGui.Begin("##AnoMech typing", BoxFlags);
        try
        {
            ImGui.SetNextItemWidth(-1f);
            if (frames == 0) ImGui.SetKeyboardFocusHere();
            // An ID of its own, or ImGui would carry the text over from the field typed in before.
            enter = ImGui.InputText($"##{id}", ref next, maxLength, filter | ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.CallbackAlways, Follow);
            var focused = ImGui.IsItemActive();
            if (active && !focused || !active && frames > StartFrames) frames = -1;
            active = focused;
        }
        finally
        {
            ImGui.End();
            ImGui.PopStyleColor(Colors.Length);
            ImGui.PopStyleVar();
            io.MouseClicked[0] = clicked;
        }
        Text = next;
        (Anchor, Caret) = (Math.Min(Anchor, next.Length), Math.Min(Caret, next.Length));
        if (next != before) changed(next);
        Moved = next != before || selected != (Anchor, Caret);
        if (enter) entered?.Invoke();
        if (frames < 0) return false;
        frames++;
        return true;
    }

    // Whether the last run changed what the field shows.
    public bool Moved { get; private set; }

    private int Follow(scoped ref ImGuiInputTextCallbackData data)
    {
        var bytes = data.BufTextSpan;
        if (placed)
        {
            placed = false;
            var line = Encoding.UTF8.GetString(bytes);
            data.SelectionStart = Encoding.UTF8.GetByteCount(line.AsSpan(0, Math.Min(Anchor, line.Length)));
            data.SelectionEnd = data.CursorPos = Encoding.UTF8.GetByteCount(line.AsSpan(0, Math.Min(Caret, line.Length)));
            return 0;
        }
        Caret = Encoding.UTF8.GetCharCount(bytes[..data.CursorPos]);
        // Without a selection both ends can be left over from an earlier one.
        Anchor = data.SelectionStart == data.SelectionEnd ? Caret
            : Encoding.UTF8.GetCharCount(bytes[..(data.CursorPos == data.SelectionStart ? data.SelectionEnd : data.SelectionStart)]);
        return 0;
    }
}
