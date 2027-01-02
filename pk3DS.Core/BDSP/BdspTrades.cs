#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.BDSP;

/// <summary>
/// The Pokémon each in-game trade asks for. The game has it in four places: the table of trades; the list of the window that opens to choose one,
/// which turns the others grey; the script, which compares the chosen one; and the program, which compares it again with the table and stops the
/// game when they differ. The first three always change together. To take any Pokémon the list is empty, the script only refuses an egg (which it
/// reads as species 0) and one instruction of the program is taken out.
/// </summary>
internal static class BdspTrades
{
    /// <param name="Script">The script that makes the trade.</param>
    /// <param name="Text">Where the dialogue is, without the language.</param>
    /// <param name="Label">How every line of the dialogue starts.</param>
    private sealed record Place(string Script, string Text, string Label);
    private static readonly Place[] Places =
    [
        new("c03r0201", "_dp_scenario1", "73-msg_c03r0201_girl3_"), new("c04r0301", "_dp_scenario2", "9-msg_c04r0301_babyboy1_"),
        new("c09r0101", "_dp_scenario2", "196-msg_c09r0101_woman2_"), new("w226r0101", "_dp_scenario3", "63-msg_w226r0101_01_"),
    ];
    private const string M = BdspProject.Masterdatas, E = BdspProject.Scripts;
    private const int FirstWindow = 15;

    // ---- the program ---------------------------------------------------------------------------------------------------------------------
    // The jump after comparing the species with the table, where the trade is prepared. Measured in each game.
    private static readonly Dictionary<string, int> Compare = new() { ["BD"] = 0x1AF3470, ["SP"] = 0x1F5BDF0 };
    private const uint Jump = 0x540003E1 /* b.ne +0x7c */, Nop = 0xD503201F;
    internal static IEnumerable<(int Place, uint Word)> Changes(BdspGame game) => [(Compare[game.Key], Nop)];
    /// <summary>Takes this change out of a patch; false when its place is there with something else.</summary>
    internal static bool Take(BdspGame game, Dictionary<int, uint> words) => !words.Remove(Compare[game.Key], out uint word) || word == Nop;
    internal static bool Matches(BdspGame game, Func<int, uint> word) => word(Compare[game.Key]) == Jump;

    // ---- the data ------------------------------------------------------------------------------------------------------------------------
    internal static bool TakesAny(BdspTables t) => Places.All(p => new BdspScript(t.Peek(E, p.Script)).TradeAsks() == 0);

    /// <summary>Any Pokémon from now on. What the table asks for stays, because the dialogue still names it.</summary>
    internal static void TakeAny(BdspTables t)
    {
        for (int i = 0; i < Places.Length; i++)
            Ask(t, i, 0);
    }

    private static void Ask(BdspTables t, int trade, int species)
    {
        new BdspScript(t.Table(E, Places[trade].Script)).SetTradeAsks(species);
        var window = t.Table(BdspProject.UiTables, "UIDatabase")["BoxOpenParam"][FirstWindow + trade];
        if (window["IsTrade"].Int != 1 || window["MonsNo"].Items.Skip(1).Any(m => m.Int != 0))
            throw new InvalidDataException("La ventana de los intercambios no tiene la forma esperada.");
        window["MonsNo"][0].Int = species;
    }

    /// <summary>After changing the table: the script and the window ask for the same, and the dialogue names both Pokémon.</summary>
    internal static void Follow(BdspTables t, BdspTables original, IReadOnlySet<int> trades)
    {
        bool any = TakesAny(t), secret = Keeps(t, original);
        var (rows, first) = (t.Peek(M, "LocalKoukanData")["data"], original.Peek(M, "LocalKoukanData")["data"]);
        foreach (int trade in trades.Order())
        {
            if (!any)
                Ask(t, trade, rows[trade]["target"].Int);
            Name(t, original, trade, rows, first, secret);
        }
    }

    /// <summary>The dialogues stop naming the Pokémon they give, in the ten languages. They name the one asked for.</summary>
    internal static void Keep(BdspTables t, BdspTables original)
    {
        var (rows, first) = (t.Peek(M, "LocalKoukanData")["data"], original.Peek(M, "LocalKoukanData")["data"]);
        for (int i = 0; i < Places.Length; i++)
            Name(t, original, i, rows, first, true);
    }

    /// <summary>Whether the four dialogues keep it to themselves: they say «Pokémon» more times than in the game.</summary>
    internal static bool Keeps(BdspTables t, BdspTables original) => Places.All(p => Says(t, p) > Says(original, p));
    private static int Says(BdspTables t, Place place) => t.Peek("Message/english", "english" + place.Text)["labelDataArray"].Items.Where(l => l["labelName"].Text.StartsWith(place.Label, StringComparison.Ordinal))
        .SelectMany(l => l["wordDataArray"].Items).Sum(w => w["str"].Text.Split(SecretNames.Word("en")).Length - 1);

    // The language as SecretNames calls it, and how wide «Pokémon» is in the dialogues.
    private const float Latin = 119.671875f;
    private static (string Code, float Width) Language(string name) => name switch
    {
        "jpn" or "jpn_kanji" => ("ja", 126), "korean" => ("ko", 96), "simp_chinese" => ("zh-Hans", 96), "trad_chinese" => ("zh-Hant", 96),
        "french" => ("fr", Latin), "german" => ("de", Latin), "italian" => ("it", Latin), "spanish" => ("es", Latin), _ => ("en", Latin),
    };

    /// <summary>Writes the dialogue again from the original one, with the new names, in the ten languages.</summary>
    private static void Name(BdspTables t, BdspTables original, int trade, UnityValue rows, UnityValue first, bool secret)
    {
        (int Old, int New)[] species = [(first[trade]["target"].Int, rows[trade]["target"].Int), (first[trade]["monsno"].Int, rows[trade]["monsno"].Int)];
        var place = Places[trade];
        foreach (string language in BdspProject.Languages)
        {
            string file = "Message/" + language, asset = language + place.Text;
            var names = original.Peek(BdspProject.Names, language + "_ss_monsname")["labelDataArray"].Items;
            UnityValue Word(int s) => names.First(l => l["labelName"].Text == $"MONSNAME_{s:000}")["wordDataArray"][0];
            var pairs = species.Select(s => (Old: Word(s.Old), New: Word(s.New))).ToArray();
            var (code, wide) = Language(language);
            var lines = t.Table(file, asset)["labelDataArray"].Items.Where(l => l["labelName"].Text.StartsWith(place.Label, StringComparison.Ordinal)).ToDictionary(l => l["labelName"].Text);
            foreach (var before in original.Peek(file, asset)["labelDataArray"].Items.Where(l => lines.ContainsKey(l["labelName"].Text)))
            {
                var words = lines[before["labelName"].Text]["wordDataArray"].Items;
                var was = before["wordDataArray"].Items;
                for (int w = 0; w < was.Count; w++)
                {
                    string text = was[w]["str"].Text;
                    float width = was[w]["strWidth"].Float;
                    string given = pairs[1].Old["str"].Text;
                    if (secret && SecretNames.Hide(text, code, [given]) is var kept && kept != text)
                    {
                        // An article that changes with the word counts as so many letters of it.
                        int said = text.Split(given).Length - 1, word = SecretNames.Word(code).Length;
                        width += said * (wide - pairs[1].Old["strWidth"].Float) + (kept.Length - text.Length - said * (word - given.Length)) * wide / word;
                        text = kept;
                    }
                    // Through marks, so that a new name is never taken for an old one.
                    for (int i = 0; i < pairs.Length; i++)
                    {
                        string old = pairs[i].Old["str"].Text;
                        int times = (text.Length - text.Replace(old, "", StringComparison.Ordinal).Length) / old.Length;
                        text = text.Replace(old, ((char)(0xE000 + i)).ToString(), StringComparison.Ordinal);
                        width += times * (pairs[i].New["strWidth"].Float - pairs[i].Old["strWidth"].Float);
                    }
                    for (int i = 0; i < pairs.Length; i++)
                        text = text.Replace(((char)(0xE000 + i)).ToString(), pairs[i].New["str"].Text, StringComparison.Ordinal);
                    (words[w]["str"].Text, words[w]["strWidth"].Float) = (text, width);
                }
            }
        }
    }
}
