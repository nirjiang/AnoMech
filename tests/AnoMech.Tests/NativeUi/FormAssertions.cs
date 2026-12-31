using AnoMech.NativeUi;

namespace AnoMech.Tests.NativeUi;

internal static class FormAssertions
{
    public static SettingsForm Form(this NativeUiHarness ui) => ((FormPanel)ui.Target.Panel!).Form;

    public static IEnumerable<string> Texts(this NativeUiHarness ui) => ui.Form().Items.Where(item => item.Kind == SettingKind.Text).Select(item => item.Label);

    public static SettingItem Item(this NativeUiHarness ui, string label) => ui.Form().Items.First(item => item.Label == label);

    // By what it says, where its id carries more.
    public static void ClickOn(this NativeUiHarness ui, string label) => ui.Click(ui.Item(label).Id);

    public static string? TooltipOf(this NativeUiHarness ui, string label)
    {
        ui.MoveTo(ui.Item(label).Id);
        ui.Settle();
        return ui.Form().Tooltip;
    }
}
