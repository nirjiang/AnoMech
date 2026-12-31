using System.Runtime.InteropServices;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.Windows.Windows;

namespace AnoMech.Tests.NativeUi;

internal static unsafe class MissingGlyphs
{
    public const string PanelText = "AnoMech0123456789·—…−　、。「」一上不並中主乘也事互交人仍件任伍伺但位何作你使來依保修個候停側備傳傷先克入內全再出分切刑列判到制前剛剪副功動勝包區即原友受只可合同命和員唱啟單器回在地坦域場壞多失夾奪始子字安完定害家容封對尚左己已幾弄式待後從必忙息情感態成或戰戲房所才打技持排接插換援播擇擬支收改放效敗敵數料新斷施旅早易時景更會有服未本束東板果查樂標模機檔檢次止正步死段比決沒沿法消清減準滑滿無然版狀玩現理生用由登的目相看知碌確示秒移稍種穩突窗立站第筆等算簿結給線練繼續置習者而職背能自致與般色處血行衝被補裡製複西視角計訊記設詠試話認誤請護責貼資起跳較返送這通連進遊過選還那部配重錄錯門閉開間關除隊隨離面音項須顯館騎鬥魂點（）＋，／：";

    public static char[] Of(string family, IEnumerable<char> characters) => characters.Where(c => !Covered(family, c)).ToArray();

    public static char[] InAnyFont(IEnumerable<char> characters)
        => characters.Where(c => !new[] { "Yu Gothic UI", "Meiryo UI", "Segoe UI", "Segoe UI Symbol" }.Any(family => Covered(family, c))).ToArray();

    private static bool Covered(string family, char character)
    {
        using var factory = default(ComPtr<IDWriteFactory>);
        using var fonts = default(ComPtr<IDWriteFontCollection>);
        using var members = default(ComPtr<IDWriteFontFamily>);
        using var font = default(ComPtr<IDWriteFont>);
        Marshal.ThrowExceptionForHR(DWriteCreateFactory(DWRITE_FACTORY_TYPE.DWRITE_FACTORY_TYPE_SHARED, __uuidof<IDWriteFactory>(), (IUnknown**)factory.GetAddressOf()));
        Marshal.ThrowExceptionForHR(factory.Get()->GetSystemFontCollection(fonts.GetAddressOf(), false));
        uint index;
        BOOL exists;
        fixed (char* name = family) Marshal.ThrowExceptionForHR(fonts.Get()->FindFamilyName(name, &index, &exists));
        if (!exists) return false;
        Marshal.ThrowExceptionForHR(fonts.Get()->GetFontFamily(index, members.GetAddressOf()));
        Marshal.ThrowExceptionForHR(members.Get()->GetFont(0, font.GetAddressOf()));
        Marshal.ThrowExceptionForHR(font.Get()->HasCharacter(character, &exists));
        return exists;
    }
}
