using System;
using System.Linq;
using AnoMech.Core.Game.Party;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Scenarios.Umad.P4KefkaSays;

// ImGui panel rendered in the main window's "Scenario config" pane when this
// scenario is active. Owns the StateOverrides instance and writes user choices into
// it. See UmadP2ForsakenSettingsWindow for the canonical shape.
public sealed class UmadP4KefkaSaysSettingsWindow
{
    internal bool TraditionalChinese { get; set; }
    private string Ui(string original, string chinese) => TraditionalChinese ? chinese : original;

    public UmadP4KefkaSaysStateOverrides Overrides { get; } = new();

    // Which seat the per-player rows are showing. UI state only; never broadcast.
    private PartyRole editingSeat = PartyRole.MainTank;

    public void Draw()
    {
        var solo = !PerRole.SeatsActive;
        if (ImGui.Button(Ui("Auto", "全部隨機")))
        {
            ResetFight();
            if (solo) ResetMine();
        }
        if (SettingsGrid.Begin("##umadp4kefkasays"))
        {
            if (solo) DrawPlayerRows();
            DrawTruths();
            DrawFlood();
            SettingsGrid.End();
        }
        if (!solo) ImGui.TextDisabled(Ui("Per-player assignments: use the button below.", "按下方按鈕設定個人分配。"));
        if (ImGui.CollapsingHeader(Ui("Kefka's Blizzard and Thunder", "卡夫卡五次冰雷"))) DrawMysteries();
    }

    public void DrawPerPlayer()
    {
        if (ImGui.Button(Ui("Auto", "全部隨機")))
        {
            Overrides.Debuffs.Clear();
            Overrides.FloodDebuffs.Clear();
        }
        if (SettingsGrid.Begin("##umadp4kefkasaysplayers"))
        {
            editingSeat = SettingsGrid.SeatRow("##p4seat", editingSeat);
            DrawPlayerRows();
            SettingsGrid.ForcedRecapRow(Ui("Grand Cross 1 / 2 set:", "已指定大十字 1／2"), Overrides.Debuffs);
            SettingsGrid.ForcedRecapRow(Ui("Grand Cross 3 set:", "已指定大十字 3"), Overrides.FloodDebuffs);
            SettingsGrid.End();
        }
        SettingsGrid.ConflictRows(Overrides.Validate());
    }

    private void DrawPlayerRows()
    {
        ComboRow(Ui("grand Cross 1 → 2:", "自己：大十字 1 → 2"), "debuffs", Overrides.Debuffs.Effective(editingSeat),
        [
            Ui("Shriek+Bomb → Lightning", "詛咒之聲＋加速度 → 雷"), Ui("Shriek+Bomb → Water", "詛咒之聲＋加速度 → 水"),
            Ui("Bomb → Lightning", "只有加速度 → 雷"), Ui("Bomb → Water", "只有加速度 → 水"),
            Ui("Lightning → Shriek+Bomb", "雷 → 詛咒之聲＋加速度"), Ui("Lightning → Bomb", "雷 → 只有加速度"),
            Ui("Water → Shriek+Bomb", "水 → 詛咒之聲＋加速度"), Ui("Water → Bomb", "水 → 只有加速度"),
        ], v => Overrides.Debuffs.Set(editingSeat, v), player: true);
        ComboRow(Ui("grand Cross 3:", "自己：大十字 3"), "flood", Overrides.FloodDebuffs.Effective(editingSeat),
        [
            Ui("Beyond Death + White Wound", "紫色人形＋生者之傷（紫）"), Ui("Beyond Death + Black Wound", "紫色人形＋死者之傷（青）"),
            Ui("Allagan Field + White Wound", "黃色人形＋生者之傷（紫）"), Ui("Allagan Field + Black Wound", "黃色人形＋死者之傷（青）"),
        ], v => Overrides.FloodDebuffs.Set(editingSeat, v), player: true);
    }

    private void DrawTruths()
    {
        TruthRow(Ui("Exdeath 1:", "大十字 1"), "ex1", Overrides.ExdeathCast1Real, v => Overrides.ExdeathCast1Real = v);
        DrawExdeath2();
        TruthRow(Ui("Exdeath 3:", "大十字 3"), "ex3", Overrides.ExdeathCast3Real, v => Overrides.ExdeathCast3Real = v);
        TruthRow(Ui("Exdeath 4:", "青紫牆"), "ex4", Overrides.ExdeathCast4Real, v => Overrides.ExdeathCast4Real = v);
        ToggleRow(Ui("Short elements:", "先處理的雷水"), "short", Overrides.Wave1First,
            Ui("Grand Cross 1", "大十字 1"), Ui("Grand Cross 2", "大十字 2"), v => Overrides.Wave1First = v);
        ToggleRow(Ui("Chaos casts first:", "混沌先詠唱"), "chaosorder", Overrides.InfernoFirst,
            Ui("Inferno", "火"), Ui("Tsunami", "水"), v => Overrides.InfernoFirst = v);
        TruthRow(Ui("Chaos 1:", "混沌第 1 次"), "chaos1", Overrides.ChaosCast1Real, v => Overrides.ChaosCast1Real = v);
        TruthRow(Ui("Chaos 2:", "混沌第 2 次"), "chaos2", Overrides.ChaosCast2Real, v => Overrides.ChaosCast2Real = v);
    }

    private void DrawFlood()
    {
        var direction = Overrides.NeoExdeathDirection?.Index();
        ComboRow(Ui("Exdeath's side:", "新生艾克斯迪司出現方位"), "exside", direction,
            TraditionalChinese ? ["北", "東北", "東", "東南", "南", "西南", "西", "西北"] : Direction.All.Select(d => d.Name()).ToArray(),
            v => Overrides.NeoExdeathDirection = v is { } i ? Direction.All[i] : null);
        ToggleRow(Ui("Hits facing Exdeath's left:", "面向王時左邊實際顏色"), "floodleft", Overrides.Antilight0White,
            Ui("White", "紫（生者）"), Ui("Black", "青（死者）"), v => Overrides.Antilight0White = v);
    }

    private void DrawMysteries()
    {
        string[] english = ["1st Mystery Magic", "2nd Mystery Magic", "3rd Mystery Magic", "Mana Charge", "Mana Release"];
        string[] chinese = ["謎題魔法 1", "謎題魔法 2", "謎題魔法 3", "單獨雷、單獨冰", "最後魔法釋放（解讀後的結果）"];
        if (!SettingsGrid.Begin("##umadp4mysteries")) return;
        for (var i = 0; i < 5; i++)
        {
            var k = i;
            SettingsGrid.Section(Ui(english[i], chinese[i]));
            TruthRow(Ui("Blizzard:", "冰"), $"blizz{i}", Overrides.BlizzardReal[i], v => Overrides.BlizzardReal[k] = v);
            ToggleRow(Ui("Lethal cones:", "冰實際扇形"), $"cones{i}", Overrides.BlizzardOffset[i] is { } o ? o == 0 : null,
                Ui("NW + SE", "西北＋東南"), Ui("NE + SW", "東北＋西南"), v => Overrides.BlizzardOffset[k] = v switch { true => 0, false => 1, _ => null });
            TruthRow(Ui("Thunder:", "雷"), $"thunder{i}", Overrides.LightningReal[i], v => Overrides.LightningReal[k] = v);
            ComboRow(Ui("Lethal line beside centre:", "中央旁邊有雷的一側"), $"lines{i}", LineSide(i),
                [Ui("NW", "西北"), Ui("SE", "東南"), Ui("NE", "東北"), Ui("SW", "西南")], v => SetLineSide(k, v));
        }
        SettingsGrid.End();
    }

    private int? LineSide(int cast)
        => Overrides.LightningOffset[cast] is { } offset && Overrides.LightningOrientation[cast] is { } orientation
            ? offset + (orientation > 0f ? 0 : 2)
            : null;

    private void SetLineSide(int cast, int? side)
    {
        Overrides.LightningOffset[cast] = side is { } s ? s % 2 : null;
        Overrides.LightningOrientation[cast] = side is { } t ? (t < 2 ? 1f : -1f) : null;
    }

    private void TruthRow(string label, string id, bool? value, Action<bool?> set)
        => ToggleRow(label, id, value, Ui("Real", "真"), Ui("Fake", "假"), set);

    private void ToggleRow(string label, string id, bool? value, string yes, string no, Action<bool?> set)
    {
        SettingsGrid.Row(label);
        if (ImGui.RadioButton($"{Ui("Auto", "隨機")}##{id}", value == null)) set(null);
        ImGui.SameLine();
        if (ImGui.RadioButton($"{yes}##{id}", value == true)) set(true);
        ImGui.SameLine();
        if (ImGui.RadioButton($"{no}##{id}", value == false)) set(false);
    }

    private void ComboRow<T>(string label, string id, T? value, string[] options, Action<T?> set, bool player = false) where T : struct, Enum
        => ComboRow(label, id, value is { } v ? Convert.ToInt32(v) : null, options, i => set(i is { } n ? (T)Enum.ToObject(typeof(T), n) : null), player);

    private void ComboRow(string label, string id, int? value, string[] options, Action<int?> set, bool player = false)
    {
        if (player) SettingsGrid.PlayerRow(label);
        else SettingsGrid.Row(label);
        string[] labels = [Ui("Auto", "隨機"), .. options];
        var selected = value + 1 ?? 0;
        SettingsGrid.ItemWidth(220);
        if (ImGui.Combo($"##{id}", ref selected, labels, labels.Length)) set(selected == 0 ? null : selected - 1);
    }

    // Exdeath 2 gets a fourth choice: mirror cast 1's resolution (Wave2True = !Wave1True).
    private void DrawExdeath2()
    {
        SettingsGrid.Row(Ui("Exdeath 2:", "大十字 2"));
        (ExdeathCast2Mode Mode, string Label)[] modes =
        [
            (ExdeathCast2Mode.Auto, Ui("Auto", "隨機")), (ExdeathCast2Mode.Real, Ui("Real", "真")),
            (ExdeathCast2Mode.Fake, Ui("Fake", "假")), (ExdeathCast2Mode.OppositeTo1, Ui("Opposite to 1", "與第 1 次相反")),
        ];
        for (var i = 0; i < modes.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            if (ImGui.RadioButton($"{modes[i].Label}##ex2", Overrides.ExdeathCast2 == modes[i].Mode)) Overrides.ExdeathCast2 = modes[i].Mode;
        }
    }

    // Solo's own picks only: a host's seat assignments are kept apart.
    private void ResetMine()
    {
        Overrides.Debuffs.Mine = null;
        Overrides.FloodDebuffs.Mine = null;
    }

    private void ResetFight()
    {
        Array.Clear(Overrides.BlizzardReal);
        Array.Clear(Overrides.LightningReal);
        Array.Clear(Overrides.BlizzardOffset);
        Array.Clear(Overrides.LightningOffset);
        Array.Clear(Overrides.LightningOrientation);
        Overrides.ExdeathCast1Real = null;
        Overrides.ExdeathCast2 = ExdeathCast2Mode.Auto;
        Overrides.ExdeathCast3Real = null;
        Overrides.ExdeathCast4Real = null;
        Overrides.ChaosCast1Real = null;
        Overrides.ChaosCast2Real = null;
        Overrides.InfernoFirst = null;
        Overrides.Wave1First = null;
        Overrides.NeoExdeathDirection = null;
        Overrides.Antilight0White = null;
    }
}
