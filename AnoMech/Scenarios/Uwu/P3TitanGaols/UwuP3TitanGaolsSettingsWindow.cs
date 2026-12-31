using AnoMech.Localization;
using ImGui = AnoMech.NativeUi.SettingsUi;

namespace AnoMech.Scenarios.Uwu.P3TitanGaols;

public sealed class UwuP3TitanGaolsSettingsWindow
{
    public UwuP3TitanGaolsStateOverrides Overrides { get; } = new();

    public void Draw()
    {
        var always = Overrides.PlayerAlwaysInFirstGaols;
        if (ImGui.Checkbox("固定成為前三個 Gaol 之一##titangaols", ref always))
            Overrides.PlayerAlwaysInFirstGaols = always;
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("只適用 NA 打法。MT 不會被關。JP 打法在犧牲之後，固定由 D4、H1、H2 從 Titan 往外排。");

        ImGui.TextUnformatted("Titan 跳往");
        ImGui.SameLine();
        if (ImGui.RadioButton("隨機##titangaolsjump", Overrides.FirstJump == null)) Overrides.FirstJump = null;
        foreach (var d in Direction.Cardinal)
        {
            ImGui.SameLine();
            if (ImGui.RadioButton($"{ZhTw.Text(d.Name())}##titangaolsjump", Overrides.FirstJump == d)) Overrides.FirstJump = d;
        }
    }
}
