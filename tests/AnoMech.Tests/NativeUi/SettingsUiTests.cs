using AnoMech.NativeUi;

namespace AnoMech.Tests.NativeUi;

// What scenario settings code gets back from its controls, pass by pass.
public class SettingsUiTests
{
    private static SettingsForm Pass(Action draw, SettingsUi.Use? use = null, HashSet<string>? unfolded = null, string? hovered = null)
        => SettingsUi.Record(draw, unfolded ?? [], hovered, use);

    [Test]
    public void OnlyTheControlThatWasUsedReportsIt()
    {
        var (auto, set, reset) = (0, 0, 0);
        void Draw()
        {
            if (SettingsUi.RadioButton("隨機##a", true)) auto++;
            if (SettingsUi.RadioButton("北##a", false)) set++;
            if (SettingsUi.Button("全部隨機")) reset++;
        }
        var form = Pass(Draw);
        Assert.That((auto, set, reset), Is.EqualTo((0, 0, 0)));
        Assert.That(form.Items.Select(item => (item.Kind, item.Label, item.On)), Is.EqualTo(new[]
        {
            (SettingKind.Radio, "隨機", true), (SettingKind.Radio, "北", false), (SettingKind.Button, "全部隨機", false),
        }));
        Pass(Draw, new SettingsUi.Use("北##a"));
        Pass(Draw, new SettingsUi.Use("全部隨機"));
        Assert.That((auto, set, reset), Is.EqualTo((0, 1, 1)));
    }

    [Test]
    public void ACheckboxTurnsItsValueOverAndAComboTakesTheOptionPicked()
    {
        var (on, at) = (false, 0);
        void Draw()
        {
            SettingsUi.Checkbox("開關", ref on);
            SettingsUi.NextItemWidth(150f);
            SettingsUi.Combo("##選項", ref at, ["甲", "乙", "丙"], 2);
        }
        var combo = Pass(Draw).Items[1];
        Assert.That((combo.Options, combo.Index, combo.MinWidth), Is.EqualTo((new[] { "甲", "乙" }, 0, 150f)));
        Pass(Draw, new SettingsUi.Use("開關"));
        Pass(Draw, new SettingsUi.Use("##選項", 1f));
        Assert.That((on, at), Is.EqualTo((true, 1)));
    }

    [Test]
    public void ASliderRoundsToWhatItShowsAndStaysInItsRange([Values(-3f, 0f, 1.26f, 9f)] float to)
    {
        var (value, changes) = (1f, 0);
        void Draw()
        {
            if (SettingsUi.SliderFloat("數值", ref value, 0f, 3f, "%.1f")) changes++;
        }
        Pass(Draw, new SettingsUi.Use("數值", to));
        Assert.That(value, Is.EqualTo(to switch { < 0f => 0f, > 3f => 3f, _ => MathF.Round(to, 1) }));
        Pass(Draw, new SettingsUi.Use("數值", to));
        Assert.That(changes, Is.EqualTo(1), "a value it already has is no change");
    }

    [Test]
    public void NothingInADisabledBlockCanBeUsedEvenInAnEnabledOneInside()
    {
        var used = 0;
        void Draw()
        {
            SettingsUi.BeginDisabled();
            SettingsUi.BeginDisabled(false);
            if (SettingsUi.Button("內")) used++;
            SettingsUi.EndDisabled();
            SettingsUi.EndDisabled();
            if (SettingsUi.Button("外")) used++;
        }
        Assert.That(Pass(Draw, new SettingsUi.Use("內")).Items.Select(item => item.Enabled), Is.EqualTo(new[] { false, true }));
        Assert.That(used, Is.Zero);
        Pass(Draw, new SettingsUi.Use("外"));
        Assert.That(used, Is.EqualTo(1));
    }

    [Test]
    public void AHeaderShowsWhatIsUnderItOnlyWhileOpen()
    {
        var unfolded = new HashSet<string>();
        void Draw()
        {
            if (SettingsUi.CollapsingHeader("更多")) SettingsUi.Button("裡面");
        }
        Assert.That(Pass(Draw, unfolded: unfolded).Items, Has.Count.EqualTo(1));
        Assert.That(Pass(Draw, new SettingsUi.Use("更多"), unfolded).Items, Has.Count.EqualTo(2));
        Assert.That(Pass(Draw, unfolded: unfolded).Items[0].On, Is.True);
        Assert.That(Pass(Draw, new SettingsUi.Use("更多"), unfolded).Items, Has.Count.EqualTo(1));
    }

    [Test]
    public void ControlsWithTheSameLabelAreToldApart()
    {
        var used = new List<int>();
        void Draw()
        {
            for (var i = 0; i < 3; i++)
                if (SettingsUi.Button("全部隨機")) used.Add(i);
        }
        foreach (var item in Pass(Draw).Items) Pass(Draw, new SettingsUi.Use(item.Id));
        Assert.That(used, Is.EqualTo(new[] { 0, 1, 2 }));
    }

    [Test]
    public void ATooltipShowsOnlyForTheControlUnderThePointer()
    {
        void Draw()
        {
            SettingsUi.Button("甲");
            if (SettingsUi.IsItemHovered()) SettingsUi.SetTooltip("甲的說明");
            SettingsUi.Button("乙");
        }
        Assert.That(new[] { null, "甲", "乙" }.Select(id => Pass(Draw, hovered: id).Tooltip), Is.EqualTo(new[] { null, "甲的說明", null }));
    }

    [Test]
    public void DrawingOutsideTheWindowOrLeavingABlockOpenIsAnError()
    {
        Assert.That(() => SettingsUi.Button("x"), Throws.InvalidOperationException);
        Assert.That(() => Pass(() => SettingsUi.BeginDisabled()), Throws.InvalidOperationException);
        Assert.That(() => Pass(SettingsUi.BeginGrid), Throws.InvalidOperationException);
        Assert.That(() => Pass(() => throw new NotSupportedException()), Throws.InstanceOf<NotSupportedException>());
        Assert.That(() => SettingsUi.Button("x"), Throws.InvalidOperationException, "a pass that failed is over");
    }
}
