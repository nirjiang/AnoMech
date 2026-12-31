using AnoMech.Core.Combat;
using AnoMech.NativeUi;
using AnoMech.Scenarios;

namespace AnoMech.Windows;

internal static class RaiseOfferForm
{
    internal static void Draw()
    {
        if (Plugin.Multiplayer.LocalRaiseOffer() is not { } offer) return;
        SettingsUi.TextWrapped($"{SettingsGrid.RoleLabel(offer.Caster)} 想要復活你。");
        if (SettingsUi.Button("接受##accept", NativePanel.Accent)) Answer(offer, accept: true);
        SettingsUi.SameLine();
        if (SettingsUi.Button("拒絕##decline")) Answer(offer, accept: false);
    }

    private static void Answer(RaiseOffer offer, bool accept)
        => _ = Plugin.Framework.Run(() => Plugin.Multiplayer.AnswerLocalRaise(offer.Id, accept));
}
