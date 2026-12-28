using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace AnoMech.Windows;

internal sealed class RaiseOfferWindow() : Window("AnoMech Resurrection",
    ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing)
{
    public override void PreOpenCheck() => IsOpen = Plugin.Multiplayer.LocalRaiseOffer() is not null;

    public override void Draw()
    {
        if (Plugin.Multiplayer.LocalRaiseOffer() is not { } offer) return;
        ImGui.TextUnformatted($"{offer.Caster} offers to revive you.");
        if (ImGui.Button("Accept"))
            _ = Plugin.Framework.Run(() => Plugin.Multiplayer.AnswerLocalRaise(offer.Id, accept: true));
        ImGui.SameLine();
        if (ImGui.Button("Decline"))
            _ = Plugin.Framework.Run(() => Plugin.Multiplayer.AnswerLocalRaise(offer.Id, accept: false));
    }
}
