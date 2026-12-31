using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AnoMech.NativeUi;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Tests.NativeUi;

// Typing in a self-drawn window, through ImGui's own text box and Dalamud's rule for keys.
public class TextEntryTests
{
    private NativeUiHarness ui = null!;
    private string seed = "";
    private string? locked;

    [SetUp]
    public void SetUp()
    {
        (seed, locked, composing) = ("", null, null);
        ui = new NativeUiHarness();
        ui.View.Change = state => state with { Seed = seed, SeedLock = locked };
        ui.View.SeedTyped = text => seed = text;
        ui.Open();
    }

    [TearDown]
    public void TearDown() => ui.Dispose();

    private bool Held => ImGui.GetIO().WantTextInput;

    // A click near the left edge, so the caret starts before the text.
    private void ClickStart()
    {
        var area = ui.Panel.AreaOf("seed")!.Value;
        ui.MoveTo(ui.Target.Position + new Vector2(area.X + 3f, area.Y + area.Height / 2f) * ui.Target.Scale);
        ui.Press();
        ui.Release();
        ui.Settle();
    }

    [Test]
    public void TypingGoesToTheFieldAndNotTheGame()
    {
        ui.Type("1");
        Assert.That((seed, ui.GameKeys.Count), Is.EqualTo(("", 1)));
        ui.Click("seed");
        Assert.That((Held, ui.Panel.Typing?.Id), Is.EqualTo((true, "seed")));
        ui.Type("12a34");
        Assert.That((seed, ui.GameKeys.Count), Is.EqualTo(("1234", 1)));
        ui.Key(ImGuiKey.Backspace);
        Assert.That(seed, Is.EqualTo("123"));
    }

    [Test]
    public void SelectingReplacesCopiesAndPastes()
    {
        ui.Click("seed");
        ui.Type("123456");
        ui.Key(ImGuiKey.LeftArrow, shift: true);
        ui.Key(ImGuiKey.LeftArrow, shift: true);
        Assert.That((ui.Panel.Typing!.Anchor, ui.Panel.Typing.Caret), Is.EqualTo((6, 4)));
        ui.Key(ImGuiKey.C, control: true);
        Assert.That(ui.Clipboard, Is.EqualTo("56"));
        ui.Type("9");
        Assert.That(seed, Is.EqualTo("12349"));
        ui.Key(ImGuiKey.A, control: true);
        ui.Clipboard = "777";
        ui.Key(ImGuiKey.V, control: true);
        Assert.That(seed, Is.EqualTo("777"));
        ui.Key(ImGuiKey.A, control: true);
        ui.Key(ImGuiKey.Delete);
        Assert.That(seed, Is.Empty);
        Assert.That(ui.GameKeys, Is.Empty);
    }

    [Test]
    public void TheMouseMovesTheCaretAndSelects()
    {
        ui.Click("seed");
        ui.Type("1234");
        ClickStart();
        Assert.That((Held, ui.Panel.Typing!.Caret), Is.EqualTo((true, 0)));
        ui.Type("9");
        Assert.That(seed, Is.EqualTo("91234"));
        ClickStart();
        ui.Press();
        ui.MoveTo(ui.Mouse + new Vector2(200f, 0f));
        ui.Release();
        ui.Settle();
        Assert.That((ui.Panel.Typing!.Anchor, ui.Panel.Typing.Caret), Is.EqualTo((0, 5)));
        ui.Type("5");
        Assert.That(seed, Is.EqualTo("5"));
    }

    [Test]
    public void TextTooLongIsCutAndTheCaretStaysInSight()
    {
        ui.Click("seed");
        ui.Clipboard = new string('8', 300);
        ui.Key(ImGuiKey.V, control: true);
        Assert.That(seed, Is.Empty, "ImGui refuses a paste that doesn't fit");
        ui.Type(new string('8', 300));
        Assert.That(seed, Has.Length.EqualTo(16));
        ui.Settle();
        var area = ui.Panel.AreaOf("seed")!.Value;
        Assert.That(ui.Panel.Typing!.CaretAt.X, Is.InRange(area.Left, area.Right));
        ui.Key(ImGuiKey.Home);
        ui.Settle();
        Assert.That(ui.Panel.Typing!.CaretAt.X, Is.InRange(area.Left, area.Right));
    }

    [Test]
    public void EscapePutsTheTextBackAndEnterKeepsItAndBothGiveTheKeyboardBack([Values] bool enter)
    {
        seed = "12";
        ui.Click("seed");
        ui.Type("34");
        Assert.That(seed, Is.EqualTo("1234"));
        ui.Key(enter ? ImGuiKey.Enter : ImGuiKey.Escape);
        ui.Settle();
        Assert.That((seed, Held, ui.Panel.Typing), Is.EqualTo((enter ? "1234" : "12", false, (TextEntry?)null)));
        ui.Key(ImGuiKey.Key1);
        Assert.That(ui.GameKeys, Is.EqualTo(new[] { "Key1" }));
    }

    [Test]
    public void TabStaysInTheField()
    {
        ui.Click("seed");
        ui.Type("12");
        ui.Key(ImGuiKey.Tab);
        ui.Type("3");
        Assert.That((seed, Held, ui.GameKeys.Count), Is.EqualTo(("123", true, 0)));
    }

    [Test]
    public void ClickingStraightIntoAnotherWindowsFieldLeavesBothTextsAlone()
    {
        ui.Click("seed");
        ui.Type("1234");
        ui.Windows.Settings.IsOpen = true;
        ui.Settle();
        ui.Target = ui.Windows.Settings;
        Assert.That(Held, Is.True, "still typing the seed");
        ui.Click("threshold");
        var typing = ui.Target.Panel!.Typing;
        Assert.That((typing?.Id, typing?.Text, Plugin.Config.CastInterruptThreshold), Is.EqualTo(("threshold", "0.50", 0.5f)));
        ui.Key(ImGuiKey.A, control: true);
        ui.Type("0.37");
        Assert.That((seed, Plugin.Config.CastInterruptThreshold), Is.EqualTo(("1234", 0.37f)));
    }

    [Test]
    public void OtherWindowsStillSeeAClickMadeWhileTyping()
    {
        ui.Click("seed");
        ui.MoveTo("seed");
        ui.Press();
        Assert.That((Held, ImGui.GetIO().MouseClicked[0]), Is.EqualTo((true, true)));
        ui.Release();
    }

    private static readonly (string Name, Action<NativeUiHarness> End)[] Endings =
    [
        ("a click on the panel", ui => ui.Click("header")),
        ("a click on another window", ui =>
        {
            ui.Windows.Settings.IsOpen = true;
            ui.Settle();
            ui.Target = ui.Windows.Settings;
            ui.Click("header");
            ui.Target = ui.Windows.Practice;
        }),
        // Dalamud drops ImGui's focus when the game gets a click.
        ("a click on the game", ui =>
        {
            ui.MoveTo(new Vector2(5f, 5f));
            ui.Settle();
            Assert.That(ImGui.GetIO().WantCaptureMouse, Is.False);
            ui.Press();
            ImGui.ClearWindowFocus();
            ui.Release();
        }),
        ("closing", ui => ui.Target.IsOpen = false),
        ("folding", ui => ui.Click("collapse")),
        ("a drawing failure", ui =>
        {
            ui.UploadFailure = new InvalidOperationException("test");
            ui.Type("1");
            ui.UploadFailure = null;
        }),
        ("the field going away", ui => ui.View.Change = state => state with { Seed = null }),
        ("the field being locked", ui => ui.View.Change = state => state with { Seed = "", SeedLock = "鎖定" }),
        ("another scenario", ui =>
        {
            var view = (IPracticeView)ui.Main;
            view.Select(view.Read().Zones[1].Groups[0].Items[0]);
        }),
        ("no longer being drawn", ui =>
        {
            for (var i = 0; i < 2; i++)
            {
                ImGui.NewFrame();
                ImGui.Render();
            }
        }),
    ];

    [Test]
    public void TheGameHasTheKeyboardBackAfter([Range(0, 9)] int index)
    {
        var (name, end) = Endings[index];
        ui.Click("seed");
        ui.Type("1");
        Assert.That(Held, Is.True);
        end(ui);
        if (index != 9) ui.Settle();
        Assert.That(Held, Is.False, name);
        Assert.That(ui.Target.Panel?.Typing == null || index == 9, Is.True, name);
        var before = ui.GameKeys.Count;
        ui.Key(ImGuiKey.Key1);
        Assert.That(ui.GameKeys, Has.Count.EqualTo(before + 1), name);
    }

    private delegate bool ReplaceSelection(ImGuiInputTextStatePtr state, ReadOnlySpan<char> text);
    private (int, int, int)? composing;

    // What Dalamud's input method support does to the active box while a word is being composed.
    private unsafe void Compose(string text, bool commit)
    {
        var dalamud = typeof(Dalamud.Interface.Utility.ImGuiHelpers).Assembly.GetType("Dalamud.Interface.Internal.ImGuiInputTextStatePtrExtensions")!;
        var replace = dalamud.GetMethod("ReplaceSelectionAndPushUndo")!.CreateDelegate<ReplaceSelection>();
        var state = new ImGuiInputTextStatePtr(&ImGui.GetCurrentContext().Handle->InputTextState);
        if (composing is { } before)
        {
            ImGuiP.Custom_StbTextUndo(state);
            (state.Stb.SelectStart, state.Stb.SelectEnd, state.Stb.Cursor) = before;
        }
        dalamud.GetMethod("SanitizeSelectionRange")!.Invoke(null, [state]);
        Assert.That(replace(state, text), Is.True);
        composing = commit ? null : (state.Stb.SelectStart, state.Stb.SelectEnd, state.Stb.Cursor);
        dalamud.GetMethod("SetSelectionRange")!.Invoke(null, [state, state.Stb.SelectStart, text.Length, 0]);
        if (commit) state.Stb.SelectStart = state.Stb.Cursor = state.Stb.SelectEnd;
        ui.Settle();
    }

    [Test]
    public void AnInputMethodComposesInTheFieldAndLeavesOnlyTheFinishedWord()
    {
        ui.Click("seed");
        ui.Type("12");
        ui.Key(ImGuiKey.LeftArrow);
        Compose("ㄓ", commit: false);
        Assert.That((seed, ui.Panel.Typing!.Text), Is.EqualTo(("1ㄓ2", "1ㄓ2")));
        Compose("ㄓㄨㄥ", commit: false);
        Assert.That(ui.Panel.Typing!.Text, Is.EqualTo("1ㄓㄨㄥ2"));
        Compose("中文", commit: true);
        Assert.That((seed, ui.Panel.Typing!.Anchor, ui.Panel.Typing.Caret), Is.EqualTo(("1中文2", 3, 3)));
        ui.Type("9");
        Assert.That(seed, Is.EqualTo("1中文92"));
        Assert.That(ui.GameKeys, Is.Empty);
    }

    private static Vector2 candidates;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void PlaceCandidates(ImGuiViewport* viewport, ImGuiPlatformImeData* data) => candidates = data->InputPos;

    [Test]
    public unsafe void TheInputMethodsListOpensAtTheCaret([Values(1f, 1.5f)] float scale)
    {
        ImGui.GetIO().FontGlobalScale = scale;
        ImGui.GetIO().Handle->SetPlatformImeDataFn = (delegate* unmanaged[Cdecl]<ImGuiViewport*, ImGuiPlatformImeData*, void>)&PlaceCandidates;
        ui.Settle();
        ui.Click("seed");
        ui.Type("1234567");
        var caret = ui.Target.Position + ui.Panel.Typing!.CaretAt * ui.Target.Scale;
        Assert.That(Vector2.Distance(candidates, caret), Is.LessThan(4f));
        ui.Key(ImGuiKey.Home);
        ui.Settle();
        caret = ui.Target.Position + ui.Panel.Typing!.CaretAt * ui.Target.Scale;
        Assert.That(Vector2.Distance(candidates, caret), Is.LessThan(4f));
    }

    [Test]
    public void ALockedFieldTakesNoKeyboard()
    {
        locked = "鎖定";
        ui.Settle();
        ui.Click("seed");
        ui.Type("1");
        Assert.That((seed, Held), Is.EqualTo(("", false)));
    }

    // The box is there only to type into: it can't be seen, clicked or change the cursor.
    [Test]
    public void TheBoxTakesNoMouseAndExistsOnlyWhileTyping()
    {
        Assert.That(ImGuiP.FindWindowByName("##AnoMech typing").IsNull, Is.True);
        ui.Click("seed");
        var box = ImGuiP.FindWindowByName("##AnoMech typing");
        Assert.That(box.Active, Is.True);
        ui.MoveTo("seed");
        ui.Settle();
        Assert.That(ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem), Is.False);
        Assert.That(ImGui.GetMouseCursor(), Is.EqualTo(ImGuiMouseCursor.Arrow));
        ui.Click("seed-clear");
        Assert.That(box.Active, Is.False);
    }

    [Test]
    public void CenteredTextDrawnBeforeItDoesNotFlattenTheLine()
    {
        using var canvas = new NativeCanvas();
        var alone = canvas.Edges("0.50", 13f);
        canvas.Render(100f, 40f, 1f, target => target.Text("甲", new System.Drawing.RectangleF(0f, 0f, 100f, 40f), 13f, System.Numerics.Vector4.One, center: true));
        Assert.That(alone[^1], Is.GreaterThan(15f));
        Assert.That(canvas.Edges("0.50", 13f), Is.EqualTo(alone));
    }
}
