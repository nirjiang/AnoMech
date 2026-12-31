using System.Drawing;
using System.Numerics;
using AnoMech.Scenarios;

namespace AnoMech.NativeUi;

// The selected scenario's own settings, whatever its settings code describes.
internal sealed class ScenarioSettingsPanel(IPracticeView view, bool collapsed) : FormPanel(new Vector2(PanelWidth, MaxHeight), collapsed)
{
    public const float PanelWidth = 540f;
    public const float MaxHeight = 624f;

    private IScenario? scenario;

    public string ScenarioTitle { get; private set; } = "";

    protected override string Title => "機制設定";

    protected override void Describe() => view.DrawScenarioSettings();

    protected override void Refresh()
    {
        if (view.SelectedScenario != scenario)
        {
            scenario = view.SelectedScenario;
            StartOver();
        }
        // The same scenario is named by the menu it was picked from.
        if (view.ScenarioTitle is var name && name != ScenarioTitle) (ScenarioTitle, Dirty) = (name, true);
        base.Refresh();
    }

    protected override void PaintHeaderText(NativeCanvas canvas)
    {
        base.PaintHeaderText(canvas);
        canvas.Text(ScenarioTitle, new RectangleF(100f, 0f, PanelWidth - 190f, HeaderHeight), 13f, Muted);
    }

    protected override void PaintEmpty(NativeCanvas canvas, RectangleF area)
        => canvas.Text("這個場景沒有可以調整的設定。", area, 13f, Muted, center: true);
}
