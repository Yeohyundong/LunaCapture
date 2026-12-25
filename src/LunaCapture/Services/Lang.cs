global using static LunaCapture.Services.Lang;
using System.Runtime.InteropServices;

namespace LunaCapture.Services;

/// <summary>
/// 화면 언어. 사용자에게 보이는 문구는 T("한국어", "English")로 두 언어를 한자리에 적는다.
/// 설정을 바꾸면 다시 시작하지 않고 적용되므로, 문구를 static readonly나 const로 미리 만들어 두지 않는다.
/// </summary>
internal static class Lang
{
    /// <summary>설정에 저장하는 값. 순서는 설정 창의 선택지 순서와 같다.</summary>
    internal static readonly string[] Options = ["auto", "ko", "en"];

    static bool? s_korean;
    internal static bool Korean => Fixed != null ? Fixed == "ko" : s_korean ??= WindowsKorean;

    /// <summary>자체 검사에서 설정과 관계없이 쓸 언어. 평소에는 null이다.</summary>
    internal static string? Fixed;

    [DllImport("kernel32.dll")] static extern ushort GetUserDefaultUILanguage();
    static bool WindowsKorean => (GetUserDefaultUILanguage() & 0x3FF) == 0x12; // LANG_KOREAN

    /// <summary>auto이거나 모르는 값이면 Windows 표시 언어를 따른다. 한국어가 아니면 영어로 보여 준다.</summary>
    internal static void Use(string? option) => s_korean = option switch
    {
        "ko" => true,
        "en" => false,
        _ => WindowsKorean
    };

    internal static string T(string ko, string en) => Korean ? ko : en;

    /// <summary>영어 문장에 넣을 개수. 1이면 단수로 쓴다.</summary>
    internal static string Qty(int count, string one) => count == 1 ? $"1 {one}" : $"{count} {one}s";
}
