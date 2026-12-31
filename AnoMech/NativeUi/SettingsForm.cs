using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AnoMech.NativeUi;

internal enum SettingKind { Text, Button, Radio, Switch, Combo, Slider, TextBox, Header, Row, Section, Separator }

// One control as it was described. `Id` names it for clicks; `Grid` numbers the two-column
// block it sits in, 0 outside any.
internal sealed record SettingItem(SettingKind Kind, string Id, string Label)
{
    public bool Enabled { get; init; } = true;
    public bool SameLine { get; init; }
    // Against the right edge; what follows on the line keeps clear of it.
    public bool AtRight { get; init; }
    public int Grid { get; init; }
    // Picked, switched on or unfolded.
    public bool On { get; init; }
    public bool Muted { get; init; }
    public Vector4? Color { get; init; }
    public IReadOnlyList<string> Options { get; init; } = [];
    public int Index { get; init; }
    public float MinWidth { get; init; }
    public float Value { get; init; }
    public float Min { get; init; }
    public float Max { get; init; }
    public int Decimals { get; init; }
    public string Text { get; init; } = "";
    public string Hint { get; init; } = "";
    public int MaxLength { get; init; }
    public ImGuiInputTextFlags Filter { get; init; }

    public bool Same(SettingItem other) => other with { Options = Options } == this && other.Options.SequenceEqual(Options);

    // Whether a press on one is still a press on the other: a value may change under it.
    public bool SameControl(SettingItem other) => (Kind, Id, Enabled) == (other.Kind, other.Id, other.Enabled);
}

// Everything one pass described.
internal sealed record SettingsForm(IReadOnlyList<SettingItem> Items, string? Tooltip)
{
    public static readonly SettingsForm Empty = new([], null);

    public bool Same(SettingsForm other)
        => Tooltip == other.Tooltip && Items.Count == other.Items.Count && Items.Zip(other.Items).All(pair => pair.First.Same(pair.Second));

    public bool SameControls(SettingsForm other)
        => Items.Count == other.Items.Count && Items.Zip(other.Items).All(pair => pair.First.SameControl(pair.Second));
}
