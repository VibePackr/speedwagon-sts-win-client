namespace SpeedwagonSts.Client.Core;

// Model destinations, including distinct scripts. The browser uses BCP 47
// tags for voices. The model uses full language names in its prompts.
// https://huggingface.co/tencent/Hy-MT3-1.8B#supported-languages
internal sealed record CaptionLanguage(string Code, string Name, string? Tag = null)
{
    public static readonly CaptionLanguage[] All =
    [
        new("ko", "Korean", "ko-KR"), new("en", "English", "en-US"), new("ja", "Japanese", "ja-JP"),
        new("zh", "Chinese", "zh-CN"), new("zh-TR", "Traditional Chinese", "zh-TW"), new("es", "Spanish"),
        new("fr", "French"), new("de", "German"), new("vi", "Vietnamese"),
        new("th", "Thai"), new("pt", "Portuguese"), new("it", "Italian"),
        new("af", "Afrikaans"), new("am", "Amharic"), new("ar", "Arabic"),
        new("as", "Assamese"), new("az", "Azerbaijani"), new("ba", "Bashkir"),
        new("be", "Belarusian"), new("bg", "Bulgarian"), new("bn", "Bengali"),
        new("bo", "Tibetan"), new("ca", "Catalan"), new("ceb", "Cebuano"),
        new("ckb", "Central Kurdish"), new("cs", "Czech"), new("cy", "Welsh"),
        new("da", "Danish"), new("el", "Greek"), new("eo", "Esperanto"),
        new("et", "Estonian"), new("eu", "Basque"), new("fa", "Persian"),
        new("fi", "Finnish"), new("ga", "Irish"), new("gd", "Scottish Gaelic"),
        new("gl", "Galician"), new("gu", "Gujarati"), new("he", "Hebrew"),
        new("hi", "Hindi"), new("hr", "Croatian"), new("ht", "Haitian Creole"),
        new("hu", "Hungarian"), new("hy", "Armenian"), new("id", "Indonesian"),
        new("is", "Icelandic"), new("jv", "Javanese"), new("ka", "Georgian"),
        new("kk", "Arabic Kazakh", "kk-Arab"), new("kk-Cyrl", "Cyrillic Kazakh"), new("km", "Khmer"),
        new("kn", "Kannada"), new("ku", "Kurdish"), new("ky", "Kyrgyz"),
        new("lb", "Luxembourgish"), new("lo", "Lao"), new("lt", "Lithuanian"),
        new("lv", "Latvian"), new("mg", "Malagasy"), new("mk", "Macedonian"),
        new("ml", "Malayalam"), new("mn", "Traditional Mongolian", "mn-Mong"), new("mn-Cyrl", "Cyrillic Mongolian"),
        new("mr", "Marathi"), new("ms", "Malay"), new("mt", "Maltese"),
        new("my", "Burmese"), new("nb", "Norwegian"), new("ne", "Nepali"),
        new("nl", "Dutch"), new("nn", "Norwegian Nynorsk"), new("or", "Odia"),
        new("pa", "Punjabi"), new("pl", "Polish"), new("ps", "Pashto"),
        new("ro", "Romanian"), new("ru", "Russian"), new("sa", "Sanskrit"),
        new("sd", "Sindhi"), new("si", "Sinhala"), new("sk", "Slovak"),
        new("sl", "Slovenian"), new("so", "Somali"), new("sq", "Albanian"),
        new("sr", "Serbian"), new("su", "Sundanese"), new("sv", "Swedish"),
        new("sw", "Swahili"), new("ta", "Tamil"), new("te", "Telugu"),
        new("tg", "Tajik"), new("tk", "Turkmen"), new("tl", "Filipino", "fil"),
        new("tr", "Turkish"), new("tt", "Tatar"), new("ug", "Uyghur"),
        new("uk", "Ukrainian"), new("ur", "Urdu"), new("uz", "Uzbek"),
        new("war", "Waray"), new("yi", "Yiddish"), new("yue", "Cantonese", "yue-HK"),
    ];
    // The common speech-input set for the packaged Cohere Transcribe 2 and Whisper profiles.
    public static readonly HashSet<string> Spoken = ["ar", "de", "el", "en", "es", "fr", "it", "ja", "ko", "nl", "pl", "pt", "vi", "zh"];
    public static readonly Dictionary<string, CaptionLanguage> ByCode = All.ToDictionary(x => x.Code);
    public static readonly CaptionLanguage[] Pair = [ByCode["ko"], ByCode["en"]];
    public static bool Extra(string code) => code is not ("ko" or "en") && ByCode.ContainsKey(code);
}
