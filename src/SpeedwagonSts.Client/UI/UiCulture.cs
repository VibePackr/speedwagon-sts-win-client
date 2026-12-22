using System.Globalization;

namespace SpeedwagonSts.Client.UI;

/// <summary>
/// Display language. English is the neutral language (Resources/Strings.resx); Korean comes from
/// Strings.ko.resx. Any other Windows display language falls back to English.
/// </summary>
static class UiCulture
{
    /// <summary>Selectable languages: "" follows Windows. Names are shown in their own language.</summary>
    public static readonly (string Code, string Name)[] Languages = { ("en", "English"), ("ko", "한국어") };

    /// <summary>Call once at startup, before any window or localized string is created.</summary>
    public static void Apply(string? code)
    {
        if (string.IsNullOrEmpty(code) || !Languages.Any(l => l.Code == code)) return; // keep the Windows display language
        var c = CultureInfo.GetCultureInfo(code);
        CultureInfo.CurrentUICulture = c;
        CultureInfo.DefaultThreadCurrentUICulture = c;
    }

    public static bool IsKorean => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ko";

    /// <summary>Font for the UI chrome: Malgun Gothic for Korean, Segoe UI otherwise (Hangul still falls back to Malgun Gothic).</summary>
    public static string FontFamily => IsKorean ? "Malgun Gothic" : "Segoe UI";

    /// <summary>Transcript text mixes Korean and English whatever the UI language, so it keeps a font with both.</summary>
    public const string TranscriptFontFamily = "Malgun Gothic";
}
