using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace GalaxyEggbert.Game;

public enum Language
{
    English,
    French,
    German,
    Czech,
    Slovak,
    Spanish,
    Italian,
    Polish,
    Portuguese,
    Dutch,
    Hungarian,
    Romanian,
    Swedish,
    Russian,
    Ukrainian,
    Finnish,
    Danish,
    Norwegian,
    Turkish,
    Greek,
}

/// <summary>The game's texts: the English one is the key, Tr() gives it in the chosen language.</summary>
public static partial class Localization
{
    public static readonly Language[] kLanguages = Enum.GetValues<Language>();
    public static int kLanguageCount => kLanguages.Length;

    private static readonly (string Code, string Name)[] kInfo =
    [
        ("en", "English"), ("fr", "Français"), ("de", "Deutsch"), ("cs", "Čeština"), ("sk", "Slovenčina"),
        ("es", "Español"), ("it", "Italiano"), ("pl", "Polski"), ("pt", "Português"), ("nl", "Nederlands"),
        ("hu", "Magyar"), ("ro", "Română"), ("sv", "Svenska"), ("ru", "Русский"), ("uk", "Українська"),
        ("fi", "Suomi"), ("da", "Dansk"), ("nb", "Norsk"), ("tr", "Türkçe"), ("el", "Ελληνικά"),
    ];

    private static readonly Dictionary<string, string>?[] tables_ = new Dictionary<string, string>?[kInfo.Length];
    private static volatile int current_;

    public static Language CurrentLanguage() => (Language)current_;
    public static void SetLanguage(Language language) => current_ = (int)language;
    public static string LanguageCode(Language language) => kInfo[(int)language].Code;
    public static string LanguageName(Language language) => kInfo[(int)language].Name;

    /// <summary>"cs", "cs-CZ", "cs_CZ.UTF-8": the language, null when it is none of the game's.</summary>
    public static Language? ParseLanguage(string codeOrLocale)
    {
        if (codeOrLocale.Length < 2 || (codeOrLocale.Length > 2 && char.IsAsciiLetter(codeOrLocale[2]))) return null;
        string code = codeOrLocale[..2].ToLowerInvariant();
        if (code is "no" or "nn") return Language.Norwegian;
        int index = Array.FindIndex(kInfo, info => info.Code == code);
        return index < 0 ? null : (Language)index;
    }

    public static (string English, string Text)[] Translations(Language language) => language switch
    {
        Language.French => kFrenchTranslations,
        Language.German => kGermanTranslations,
        Language.Czech => kCzechTranslations,
        Language.Slovak => kSlovakTranslations,
        Language.Spanish => kSpanishTranslations,
        Language.Italian => kItalianTranslations,
        Language.Polish => kPolishTranslations,
        Language.Portuguese => kPortugueseTranslations,
        Language.Dutch => kDutchTranslations,
        Language.Hungarian => kHungarianTranslations,
        Language.Romanian => kRomanianTranslations,
        Language.Swedish => kSwedishTranslations,
        Language.Russian => kRussianTranslations,
        Language.Ukrainian => kUkrainianTranslations,
        Language.Finnish => kFinnishTranslations,
        Language.Danish => kDanishTranslations,
        Language.Norwegian => kNorwegianTranslations,
        Language.Turkish => kTurkishTranslations,
        Language.Greek => kGreekTranslations,
        _ => [],
    };

    private static Dictionary<string, string> Build(Language language)
    {
        var table = new Dictionary<string, string>();
        foreach (var (english, text) in Translations(language)) table.TryAdd(english, text);
        return table;
    }

    public static string Tr(string english)
    {
        int language = current_;
        if (language == 0) return english;
        return (tables_[language] ??= Build((Language)language)).GetValueOrDefault(english, english);
    }

    /// <summary>Marks a text that is translated where it is shown.</summary>
    public static string TrMark(string english) => english;

    /// <summary>{0}..{9} replaced; one without an argument stays.</summary>
    public static string Format(string pattern, params string[] args)
    {
        var result = new StringBuilder(pattern.Length + 16);
        for (int i = 0; i < pattern.Length; ++i)
        {
            if (pattern[i] == '{' && i + 2 < pattern.Length && pattern[i + 2] == '}' && pattern[i + 1] is >= '0' and <= '9' &&
                pattern[i + 1] - '0' < args.Length)
            {
                result.Append(args[pattern[i + 1] - '0']);
                i += 2;
                continue;
            }
            result.Append(pattern[i]);
        }
        return result.ToString();
    }

    public static string TrFormat(string english, params string[] args) => Format(Tr(english), args);

    /// <summary>With a number's noun: a language with more plural forms has them joined by '|'.</summary>
    public static string TrCount(string one, string other, long count, params string[] args)
    {
        if (count == 1) return TrFormat(one, args);
        string forms = Tr(other);
        if (forms.Contains('|'))
        {
            var form = forms.Split('|').Take(3).ToArray();
            long n = count < 0 ? -count : count;
            long tens = n % 100, units = n % 10;
            bool slavicFew = units is >= 2 and <= 4 && tens is not (>= 12 and <= 14);
            int which = CurrentLanguage() switch
            {
                Language.Czech or Language.Slovak => n is >= 2 and <= 4 ? 0 : 1,
                Language.Polish => slavicFew ? 0 : 1,
                Language.Romanian => n == 0 || tens is >= 1 and <= 19 ? 0 : 1,
                Language.Russian or Language.Ukrainian => units == 1 && tens != 11 ? 2 : slavicFew ? 0 : 1,
                _ => 0,
            };
            forms = form[Math.Min(which, form.Length - 1)];
        }
        return Format(forms, args);
    }

    /// <summary>A number as the original prints it, whatever the system's language.</summary>
    public static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}
