using System.Globalization;

namespace EasyPort;

internal enum InterfaceLanguage
{
    System, Chinese, English
}

internal static class L
{
    static bool english;
    internal static string Tag => english ? "en-US" : "zh-CN";
    internal static string T(string chinese, string en) => english ? en : chinese;
    internal static void Use(InterfaceLanguage choice)
    {
        english = choice == InterfaceLanguage.English ||
            (choice == InterfaceLanguage.System && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "zh");
    }
}
