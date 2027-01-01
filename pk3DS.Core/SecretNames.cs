#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using pk3DS.Core.NX;

namespace pk3DS.Core;

/// <summary>
/// Dialogues that do not tell what they are about to give: the in-game trades say «Pokémon» where they named the one they offer, and the question of the
/// Ability Capsule and the Ability Patch does not say the new ability. Only the texts change, each language with its own words.
/// The lines are written as the editor shows them (<see cref="TextCodes"/>).
/// </summary>
public static partial class SecretNames
{
    /// <summary>Which of the times a line says the name is the Pokémon offered: most trades ask for another one, and there it is all of them.</summary>
    internal enum Turn { All, First, Last, LastButOne }

    /// <summary>What a trade says instead of the name.</summary>
    internal static string Word(string language) => language switch { "ja" => "ポケモン", "ko" => "포켓몬", "zh-Hans" => "宝可梦", "zh-Hant" => "寶可夢", _ => "Pokémon" };

    /// <summary>The line without the name of the Pokémon offered, with the article or the particle beside it as the new word needs.</summary>
    /// <param name="offered">The names, or the codes that the game fills in with it.</param>
    internal static string Hide(string line, string language, IEnumerable<string> offered, Turn turn = Turn.All)
    {
        // A Latin name inside another word is not the name; the letter of a break («\\n») is not part of a word.
        static string Pattern(string name) => name[0] is '[' or > 'ɏ' ? Regex.Escape(name) : @"(?<!(?<!\\)[A-Za-zÀ-ÿ])" + Regex.Escape(name) + "(?![A-Za-zÀ-ÿ])";
        string names = string.Join('|', offered.Where(n => n.Length > 0).Distinct().OrderByDescending(n => n.Length).Select(Pattern));
        if (names.Length == 0)
            return line;
        var found = Regex.Matches(line, names).ToArray();
        // Where both are the same species, a line that says it once says what is asked for.
        if (turn != Turn.All && found.Length < 2)
            return line;
        found = turn switch { Turn.First => found[..1], Turn.Last => found[^1..], Turn.LastButOne => found[^2..^1], _ => found };
        foreach (var match in found.Reverse())
        {
            string before = line[..match.Index], after = line[(match.Index + match.Length)..];
            line = Before(before, language) + Word(language) + (language == "ko" ? After(after) : after);
        }
        return line;
    }

    // The codes that write the article of the name that follows: «[VAR 1302(0001)]», «[VAR 1002][VAR 1502(0001)]».
    [GeneratedRegex(@"(?:\[VAR 1[035]02(?:\([0-9A-F,]+\))?\])+$")]
    private static partial Regex Article();

    private static string Before(string text, string language)
    {
        if (Article().Match(text) is { Success: true } code)
            return text[..code.Index] + language switch { "en" => "a ", "fr" or "it" or "es" => "un ", "de" => "ein ", _ => "" };
        (string From, string To)[] words = language switch
        {
            "en" => [("an ", "a ")],
            "fr" => [("d’", "de "), ("l’", "le "), ("d'", "de "), ("l'", "le ")],
            "it" => [("dell’", "del "), ("all’", "al "), ("un’", "un "), ("l’", "il "), ("dello ", "del "), ("allo ", "al "), ("uno ", "un "), ("lo ", "il "), ("quello ", "quel ")],
            _ => [],
        };
        // «Cuida a Abra»: the word needs an owner that the name did not.
        if (language == "es" && Regex.IsMatch(text, @"(?<![A-Za-zÀ-ÿ])[Aa] $"))
            return text + "mi ";
        // The line can break between the two words.
        string end = text.Length > 2 && text[^2] == '\\' && text[^1] is ('n' or 'r' or 'c') ? text[^2..] : "";
        string start = text[..^end.Length];
        foreach (var (from, to) in words)
        {
            string word = end.Length > 0 ? from.TrimEnd() : from;
            int at = start.Length - word.Length;
            if (at >= 0 && start.EndsWith(word, StringComparison.OrdinalIgnoreCase) && (at == 0 || !char.IsLetter(start[at - 1]) || at > 1 && start[at - 2] == '\\'))
                return start[..at] + (char.IsUpper(start[at]) ? char.ToUpperInvariant(to[0]) + to[1..] : to)[..(end.Length > 0 ? ^1 : ^0)] + end;
        }
        return text;
    }

    // 포켓몬 ends in a consonant.
    private static string After(string text)
    {
        foreach (var (from, to) in new[] { ("는", "은"), ("를", "을"), ("가", "이"), ("와", "과"), ("로", "으로"), ("랑", "이랑"), ("라", "이라"), ("야", "이야") })
            if (text.StartsWith(from, StringComparison.Ordinal) && (from == "라" || text.Length == 1 || text[1] is < '가' or > '힣'))
                return to + text[1..];
        return text;
    }

    // ---- 3DS -------------------------------------------------------------------------------------------------------------------------------
    /// <summary>The order of the text archives: eight in the sixth generation, ten in the seventh.</summary>
    private static readonly string[] Languages3ds = ["ja", "ja", "en", "fr", "it", "de", "es", "ko", "zh-Hans", "zh-Hant"];
    public static int Languages(string family) => family is "XY" or "ORAS" ? 8 : 10;

    /// <summary>A stretch of a dialogue file where somebody offers a Pokémon.</summary>
    /// <param name="Species">The one the text names by itself; 0 where the game fills it in.</param>
    private sealed record Place(int File, int First, int Last, int Species = 0);

    // The same files and lines in every language. In other files the code of the Pokémon offered means something else.
    private static readonly Dictionary<string, Place[]> Trades3ds = new()
    {
        ["XY"] = [new(57, 31, 31), new(129, 0, 31, 133), new(238, 0, 99), new(308, 0, 99), new(349, 28, 33, 280), new(414, 0, 99)],
        ["ORAS"] = [new(21, 0, 99), new(540, 0, 99), new(551, 0, 99)],
        ["SM"] = [new(12, 14, 25), new(12, 26, 31, 761), new(12, 32, 37, 61), new(12, 38, 43, 440), new(12, 44, 49, 75), new(12, 50, 55, 762), new(12, 56, 61, 663)],
        ["USUM"] = [new(14, 14, 19), new(14, 20, 25, 701), new(14, 26, 31, 714), new(14, 32, 37, 339), new(14, 38, 43, 24), new(14, 44, 49, 708), new(14, 50, 55, 422), new(14, 56, 61, 128)],
    };
    // The game text: the names of the species, and the question of the Ability Capsule.
    private static readonly Dictionary<string, (int Names, int File, int Line)> Text3ds = new()
    {
        ["XY"] = (80, 140, 149), ["ORAS"] = (98, 164, 149), ["SM"] = (55, 1, 61), ["USUM"] = (60, 1, 61),
    };
    public static int NamesFile(string family) => Text3ds[family].Names;
    public static int AbilityFile(string family) => Text3ds[family].File;
    public static IReadOnlyList<int> TradeFiles(string family) => [.. Trades3ds[family].Select(p => p.File).Distinct()];
    private const string Offered = "[VAR 0101(0001)]", Ability = "[VAR 0106(0001)]", Holder = "[VAR 0102(0000)]";
    private const int SameSpecies = 708;

    /// <summary>One of the dialogue files without the names of the Pokémon offered; the same bytes when it does not have any.</summary>
    public static byte[] Trades(string family, int language, int file, byte[] dialogue, byte[] names)
    {
        var lines = SwordShieldText.Lines(dialogue);
        var species = SwordShieldText.Lines(names);
        string code = Languages3ds[language];
        var changes = new Dictionary<int, string>();
        string Name(int id) => code == "zh-Hans" && Chinese.TryGetValue(id, out var name) ? name.Simplified : code == "zh-Hant" && Chinese.TryGetValue(id, out name) ? name.Traditional : species[id];
        foreach (var place in Trades3ds[family].Where(p => p.File == file))
            for (int i = place.First; i <= place.Last && i < lines.Count; i++)
            {
                string line = Hide(lines[i], code, [Offered]);
                if (place.Species == SameSpecies)
                    line = Phantump(line, i - place.First, code, Name(place.Species));
                else if (place.Species != 0)
                    line = Hide(line, code, [Name(place.Species)]);
                if (family == "XY" && file == 129)
                    line = Once(line, Word(code));
                if (line != lines[i])
                    changes[i] = line;
            }
        return changes.Count == 0 ? dialogue : SwordShieldText.Replace(dialogue, changes);
    }

    // The names of the Chinese lists are in characters of the font of the game; the dialogues write them with the usual ones.
    private static readonly Dictionary<int, (string Simplified, string Traditional)> Chinese = new()
    {
        [761] = ("甜竹竹", "甜竹竹"), [61] = ("蚊香君", "蚊香君"), [440] = ("小福蛋", "小福蛋"), [75] = ("隆隆石", "隆隆石"), [762] = ("甜舞妮", "甜舞妮"), [663] = ("烈箭鹰", "烈箭鷹"),
        [701] = ("摔角鹰人", "摔角鷹人"), [714] = ("嗡蝠", "嗡蝠"), [339] = ("泥泥鳅", "泥泥鰍"), [24] = ("阿柏怪", "阿柏怪"), [708] = ("小木灵", "小木靈"), [422] = ("无壳海兔", "無殼海兔"), [128] = ("肯泰罗", "肯泰羅"),
    };

    // «My secret Pokémon, Eevee, for…» would say the word twice.
    private static string Once(string line, string word) => Regex.Replace(line, "(" + word + "(?: secreto| segreto)?)(?:(,) |(\\\\n)|[ 　])" + word + ",?( (?!\\[))?", m => m.Groups[1].Value + m.Groups[3].Value + (m.Groups[3].Success ? "" : m.Groups[4].Value));

    // Ultra Sun and Ultra Moon: a Phantump for another Phantump. The first and the third line name both.
    private static string Phantump(string line, int at, string language, string name)
    {
        if (at is not (0 or 2))
            return Hide(line, language, [name]);
        // «…gegen mein Paragoni tauschen? … warum ich mein Paragoni gegen dein Paragoni tauschen möchte»
        if (language == "de" && at == 0)
            return Regex.Replace(line, @"(?<=mein(?:\\n| ))" + Regex.Escape(name), Word(language));
        // «Brocélôme contre Brocélôme» is the last one; «two Phantump» or «between Phantump» stays, because there is only one.
        return Hide(line, language, [name], Turn.Last);
    }

    private static readonly Dictionary<string, (string Told, string Kept)> Questions = new()
    {
        ["en"] = ("Would you like to change {0}’s\\nAbility to {1}?", "Would you like to change\\n{0}’s Ability?"),
        ["fr"] = ("Voulez-vous que le talent {0}\\ndevienne {1}[HEX E07F]?", "Voulez-vous changer le talent\\n{0}[HEX E07F]?"),
        ["it"] = ("Vuoi sostituire l’abilità di {0}\\ncon l’abilità {1}?", "Vuoi cambiare l’abilità\\ndi {0}?"),
        ["de"] = ("Soll die Fähigkeit von {0} zu\\n{1} geändert werden?", "Möchtest du die Fähigkeit von\\n{0} ändern?"),
        ["es"] = ("¿Quieres que la habilidad de {0}\\npase a ser {1}?", "¿Quieres cambiar la habilidad de\\n{0}?"),
        ["ko"] = ("{0}의 특성을\\n{1}[VAR 1900(0005)]로 바꾸겠습니까?", "{0}의 특성을\\n바꾸겠습니까?"),
        ["zh-Hans"] = ("要将{0}的特性\\n更改成{1}吗？", "要改变{0}的\\n特性吗？"),
        ["zh-Hant"] = ("要將{0}的特性\\n變更成{1}嗎？", "要變更{0}的\\n特性嗎？"),
        ["kana"] = ("{0}の　とくせいを\\n{1}に　かえますか？", "{0}の　とくせいを\\nかえますか？"),
        ["ja"] = ("{0}の　特性を\\n{1}に　変えますか？", "{0}の　特性を\\n変えますか？"),
    };
    private static (string Told, string Kept) Question(string family, int language)
    {
        string code = language == 0 ? "kana" : Languages3ds[language];
        // French writes «de» or «d’» with a code of its own in the seventh generation.
        string holder = code != "fr" ? Holder : family is "XY" or "ORAS" ? "de " + Holder : "[VAR 1408(0000)]" + Holder;
        var (told, kept) = Questions[code];
        return (string.Format(told, holder, Ability), string.Format(kept, holder));
    }

    /// <summary>Whether the question keeps the new ability to itself, or null when the line is not one of the two.</summary>
    public static bool? AbilityKept(string family, int language, byte[] text)
    {
        var lines = SwordShieldText.Lines(text);
        int at = Text3ds[family].Line;
        var (told, kept) = Question(family, language);
        return at >= lines.Count ? null : lines[at] == kept ? true : lines[at] == told ? false : null;
    }
    public static byte[] KeepAbility(string family, int language, byte[] text, bool keep)
    {
        if (AbilityKept(family, language, text) is not { } now)
            throw new InvalidDataException("La pregunta de la Cápsula Habilidad no es la del juego.");
        var (told, kept) = Question(family, language);
        return now == keep ? text : SwordShieldText.Replace(text, new Dictionary<int, string> { [Text3ds[family].Line] = keep ? kept : told });
    }

    // ---- Sword and Shield ------------------------------------------------------------------------------------------------------------------
    // Every trade has eight lines, the last two of them the nickname and the name of the trainer; then, the ones that ask for a form of Galar.
    private static readonly int[] TradesSwitch = [52, 819, 546, 175, 856, 859, 562, 538, 539, 122, 884], FormsSwitch = [52, 83, 222, 77, 122, 554, 263, 618, 110, 103, 105];
    private const int FirstForm = 127;
    private static readonly Dictionary<string, string> LanguagesSwitch = new()
    {
        ["JPN"] = "ja", ["JPN_KANJI"] = "ja", ["English"] = "en", ["French"] = "fr", ["Italian"] = "it", ["German"] = "de", ["Spanish"] = "es", ["Korean"] = "ko", ["Simp_Chinese"] = "zh-Hans", ["Trad_Chinese"] = "zh-Hant",
    };
    public const string SwitchTrades = "script/field_trade", SwitchNames = "common/monsname";

    /// <summary>The lines of the trades with the name of the Pokémon offered, as they are without it.</summary>
    public static IReadOnlyDictionary<int, string> Switch(string folder, IReadOnlyList<string> lines, IReadOnlyList<string> species)
    {
        string code = LanguagesSwitch[folder];
        var changes = new Dictionary<int, string>();
        void At(int i, int offered, Turn turn)
        {
            if (i < lines.Count && Hide(lines[i], code, [species[offered]], turn) is var line && line != lines[i])
                changes[i] = line;
        }
        for (int trade = 0; trade < TradesSwitch.Length; trade++)
            for (int i = 0; i < 6; i++)
                // Meowth and Yamask are traded for their form of Galar: the first line names both. Of the others, only the fifth of Yamask is about the one given.
                if (TradesSwitch[trade] is not (52 or 562))
                    At(trade * 8 + i, TradesSwitch[trade], Turn.All);
                else if (i == 0)
                    At(trade * 8, TradesSwitch[trade], Turn.Last);
                else if (i == 4 && TradesSwitch[trade] == 562)
                    At(trade * 8 + i, TradesSwitch[trade], Turn.All);
        // In English they only name the one asked for.
        for (int form = 0; code != "en" && form < FormsSwitch.Length; form++)
            At(FirstForm + form, FormsSwitch[form], code is "ja" or "ko" ? Turn.LastButOne : Turn.Last);
        // The lines that name both would lose the other name if they were done twice: the rest tell that it is done.
        return changes.Keys.Any(i => i < FirstForm && i % 8 != 0 || i is > 0 and < FirstForm && TradesSwitch[i / 8] is not (52 or 562)) ? changes : new Dictionary<int, string>();
    }
}
