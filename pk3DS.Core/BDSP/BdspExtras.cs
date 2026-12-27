#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace pk3DS.Core.BDSP;

/// <summary>What the player gets from changes that need code of their own in the program of the game; nothing of it is in the tables.</summary>
public sealed record BdspExtras
{
    /// <summary>A repellent lasts until another one is used, which turns it off and is not spent.</summary>
    public bool EndlessRepel { get; init; }
    /// <summary>Nine levels separated by commas: until each of the eight badges, and until the League is won. Empty: no caps.</summary>
    public string LevelCaps { get; init; } = "";
    /// <summary>How many times more the game rolls for a shiny Pokémon; 0 or 1 is the original.</summary>
    public int ShinyRolls { get; init; }
    /// <summary>One more object, sold in every Pokémon shop: a candy that raises one level and is not used up.</summary>
    public bool EndlessCandy { get; init; }
    /// <summary>Two more options in the menu of a Pokémon of the team.</summary>
    public bool RememberMoves { get; init; }
    public bool RenameInMenu { get; init; }

    public const int CapCount = 9, MostRolls = 1024;
    /// <summary>One Pokémon in how many is shiny with these rolls, each of them one in 4096.</summary>
    public static int OddsOf(int rolls) => (int)Math.Round(1 / (1 - Math.Pow(4095.0 / 4096, Math.Max(1, rolls))));
    /// <summary>The caps as numbers. They cannot go down: a badge never takes levels away.</summary>
    public static int[] Caps(string text)
    {
        int[] caps = [.. text.Split(',').Select(t => int.TryParse(t, out int n) ? n : 0)];
        return caps.Length == CapCount && caps.All(c => c is >= 1 and <= 100) && caps.Zip(caps.Skip(1)).All(c => c.First <= c.Second)
            ? caps : throw new ArgumentException("Los topes de nivel deben ser nueve números de 1 a 100, sin que ninguno sea menor que el anterior.");
    }
}

/// <summary>
/// The instructions of those changes, made by <c>tools/bdsp-code/build.py</c> for each game (its source is there): the new code, in a table of the
/// developers that the game never runs, and the places that go to it.
/// </summary>
internal static class BdspOwnCode
{
    /// <summary>Lists of place, original word and new word. The table of caps and the first word of each menu option depend on what is chosen.</summary>
    private sealed record Code(uint[][] Repel, uint[][] Caps, uint[][] Menu, uint[][] Candy, int CapTable, uint[] NoMoves, uint[] NoName, uint[][] Rolls);
    private static readonly Lazy<Dictionary<string, Code>> All = new(() =>
    {
        using var s = typeof(BdspOwnCode).Assembly.GetManifestResourceStream("pk3DS.Core.BDSP.Code.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, Code>>(s)!;
    });

    internal static IEnumerable<(int Place, uint Word)> Changes(BdspGame game, BdspExtras extras)
    {
        var code = All.Value[game.Key];
        var words = new List<(int, uint)>();
        if (extras.EndlessRepel)
            words.AddRange(New(code.Repel));
        if (extras.EndlessCandy)
            words.AddRange(New(code.Candy));
        if (extras.LevelCaps.Length > 0)
            words.AddRange(WithCaps(code, BdspExtras.Caps(extras.LevelCaps)));
        if (extras.RememberMoves || extras.RenameInMenu)
            words.AddRange(Menu(code, extras.RememberMoves, extras.RenameInMenu));
        if (extras.ShinyRolls > 1)
            words.AddRange(Rolls(code, extras.ShinyRolls));
        return words;
    }
    private static IEnumerable<(int Place, uint Word)> New(uint[][] list) => list.Select(w => ((int)w[0], w[2]));
    private static IEnumerable<(int Place, uint Word)> WithCaps(Code code, int[] caps)
    {
        byte[] table = [.. caps.Select(c => (byte)c), 0, 0, 0];
        return New(code.Caps).Select(w => (w.Place - code.CapTable) is >= 0 and < 12 and var at ? (w.Place, BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan(at))) : w);
    }
    private static IEnumerable<(int Place, uint Word)> Menu(Code code, bool moves, bool name) =>
        New(code.Menu).Select(w => !moves && w.Place == code.NoMoves[0] ? (w.Place, code.NoMoves[1]) : !name && w.Place == code.NoName[0] ? (w.Place, code.NoName[1]) : w);
    private static IEnumerable<(int Place, uint Word)> Rolls(Code code, int rolls)
    {
        if (rolls is < 2 or > BdspExtras.MostRolls)
            throw new ArgumentException("Las tiradas de shiny deben estar entre 2 y " + BdspExtras.MostRolls + ".");
        // The counter of the game starts below zero, and its two comparisons (lower, higher or same) take the sign into account. An egg counts apart.
        uint[] words = [0x12800017u | (uint)(rolls - 2) << 5, code.Rolls[1][1] & ~0xFu | 0xB, code.Rolls[2][1] & ~0xFu | 0xA, 0x11000318u | (uint)rolls << 10];
        return code.Rolls.Select((r, i) => ((int)r[0], words[i]));
    }

    /// <summary>Takes these changes out of a patch; false when only a part of one is there or it is another one.</summary>
    internal static bool Take(BdspGame game, Dictionary<int, uint> words, out BdspExtras found)
    {
        var code = All.Value[game.Key];
        var extras = found = new BdspExtras();
        uint At(uint place) => words.GetValueOrDefault((int)place);
        bool One(uint[][] places, Func<BdspExtras?> read)
        {
            if (!places.Any(p => words.ContainsKey((int)p[0])))
                return true;
            if (read() is not { } made || !Changes(game, made).All(c => words.TryGetValue(c.Place, out uint w) && w == c.Word))
                return false;
            foreach (uint[] p in places)
                words.Remove((int)p[0]);
            extras = new() { EndlessRepel = extras.EndlessRepel || made.EndlessRepel, EndlessCandy = extras.EndlessCandy || made.EndlessCandy, LevelCaps = extras.LevelCaps + made.LevelCaps, ShinyRolls = extras.ShinyRolls + made.ShinyRolls,
                RememberMoves = extras.RememberMoves || made.RememberMoves, RenameInMenu = extras.RenameInMenu || made.RenameInMenu };
            return true;
        }
        BdspExtras? Caps()
        {
            byte[] table = new byte[12];
            for (int i = 0; i < 12; i += 4)
                BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(i), At((uint)(code.CapTable + i)));
            string text = string.Join(',', table.Take(BdspExtras.CapCount));
            try { _ = BdspExtras.Caps(text); return new() { LevelCaps = text }; } catch (ArgumentException) { return null; }
        }
        bool ok = One(code.Repel, () => new() { EndlessRepel = true }) && One(code.Candy, () => new() { EndlessCandy = true }) && One(code.Caps, Caps)
            && One(code.Menu, () => (At(code.NoMoves[0]) != code.NoMoves[1], At(code.NoName[0]) != code.NoName[1]) is var (moves, name) && (moves || name) ? new() { RememberMoves = moves, RenameInMenu = name } : null)
            && One(code.Rolls, () => (int)(At(code.Rolls[3][0]) >> 10 & 0xFFF) is >= 2 and <= BdspExtras.MostRolls and var rolls ? new() { ShinyRolls = rolls } : null);
        found = extras;
        return ok;
    }

    internal static bool Matches(BdspGame game, Func<int, uint> word)
    {
        var code = All.Value[game.Key];
        return code.Repel.Concat(code.Caps).Concat(code.Menu).Concat(code.Candy).Concat(code.Rolls).All(w => word((int)w[0]) == w[1]);
    }

    // ---- texts ---------------------------------------------------------------------------------------------------------------------------
    // The rows of the menu are the ones the new code asks for: they go after the last of the game.
    private const int FirstRow = 112;
    private const string MenuText = "ss_pokelist", MovesLabel = "SS_pokelist_60", NameLabel = "SS_pokelist_61";
    private static readonly Dictionary<string, (string Moves, string Name)> Words = new()
    {
        ["english"] = ("Remember a move", "Rename"), ["french"] = ("Réapprendre une capacité", "Renommer"), ["german"] = ("An Attacke erinnern", "Umbenennen"), ["italian"] = ("Ricorda mossa", "Cambia soprannome"),
        ["spanish"] = ("Recordar movimiento", "Cambiar mote"), ["jpn"] = ("わざを　おもいだす", "ニックネームを　かえる"), ["jpn_kanji"] = ("技を　思い出す", "ニックネームを　変える"), ["korean"] = ("기술 떠올리기", "닉네임 바꾸기"),
        ["simp_chinese"] = ("回忆招式", "更改昵称"), ["trad_chinese"] = ("回憶招式", "更改暱稱"),
    };
    internal static string TextFile(string language) => "Message/" + language;

    /// <summary>The names of the two options in the ten languages, and their rows in the table of menus.</summary>
    internal static void AddMenuRows(BdspTables tables)
    {
        var rows = tables.Table(BdspProject.UiTables, "UIDatabase")["ContextMenu"];
        if (rows.Count > FirstRow)
            return;
        foreach (string label in new[] { MovesLabel, NameLabel })
        {
            var row = rows[FirstRow - 1].Clone();
            (row["MessageFile"].Text, row["MessageLabel"].Text) = (MenuText, label);
            rows.Items.Add(row);
        }
        foreach (var (language, words) in Words)
        {
            var labels = tables.Table(TextFile(language), language + "_" + MenuText)["labelDataArray"];
            foreach (var (label, text) in new[] { (MovesLabel, words.Moves), (NameLabel, words.Name) })
            {
                // The text of "put it back in the Bag", another option of this menu.
                var made = labels.Items.Single(l => l["labelName"].Text == "SS_pokelist_30").Clone();
                (made["labelIndex"].Int, made["arrayIndex"].Int, made["labelName"].Text) = (labels.Count, labels.Count, label);
                var word = made["wordDataArray"][0];
                (word["str"].Text, word["strWidth"].Float) = (text, Width(text));
                labels.Items.Add(made);
            }
        }
    }

    // ---- the endless candy -----------------------------------------------------------------------------------------------------------------
    /// <summary>The Candy Jar: the game has its row and its name, but never gives it.</summary>
    internal const int Jar = 124, JarPrice = 10;
    internal const string JarName = "Caramelo Infinito";
    // Important (it cannot be sold); not to be held, and valid, which the jar is not.
    private const int CannotSell = 1 << 1, CanHold = 1 << 6;
    private static readonly Dictionary<string, (string One, string Many, string[] Says)> Candy = new()
    {
        ["english"] = ("Endless Candy", "Endless Candies", ["A candy that never runs out, no matter how often", "it is used. It instantly raises the level of a", "single Pokémon by one."]),
        ["french"] = ("Bonbon Infini", "Bonbons Infinis", ["Un bonbon plein d’énergie qui ne s’épuise jamais.", "Il permet à un Pokémon de monter d’un niveau."]),
        ["german"] = ("Endlosbonbon", "Endlosbonbons", ["Ein energiereiches Bonbon, das den Level eines", "Pokémon dauerhaft um 1 erhöht.", "Es geht niemals zur Neige."]),
        ["italian"] = ("Caramella infinita", "Caramelle infinite", ["Caramella altamente energetica che non finisce", "mai. Fa salire un Pokémon di un livello."]),
        ["spanish"] = (JarName, "Caramelos Infinitos", ["Caramelo energético que sube a un Pokémon de", "nivel. Por mucho que se use, nunca se acaba."]),
        ["jpn"] = ("なくならないアメ", "なくならないアメ", ["なんど　つかっても　なくならない　アメ。", "あたえると　ポケモン　１ひきの", "レベルが　１だけ　あがる。"]),
        ["jpn_kanji"] = ("なくならないアメ", "なくならないアメ", ["何度　使っても　なくならない　アメ。", "あたえると　ポケモン　１匹の", "レベルが　１だけ　あがる。"]),
        ["korean"] = ("무한사탕", "무한사탕", ["아무리 써도 없어지지 않는 사탕.", "먹이면 포켓몬 1마리의", "레벨이 1만큼 올라간다."]),
        ["simp_chinese"] = ("无限糖果", "无限糖果", ["无论使用多少次都不会用完的糖果。", "将它交给宝可梦后，", "１只宝可梦的等级仅会提高１。"]),
        ["trad_chinese"] = ("無限糖果", "無限糖果", ["無論使用多少次都不會用完的糖果。", "餵給寶可夢後，", "能讓１隻寶可夢的等級提高１級。"]),
    };

    /// <summary>The jar works as a Rare Candy, with its picture, and every Pokémon shop sells it.</summary>
    internal static void AddCandy(BdspTables tables)
    {
        var items = tables.Table(BdspProject.Personal, "ItemTable")["Item"];
        var made = items[BdspData.RareCandy].Clone();
        (made["no"].Int, made["price"].Int, made["flags0"].Int) = (Jar, JarPrice, (made["flags0"].Int | CannotSell) & ~CanHold);
        items.Items[Jar] = made;
        var shop = tables.Table(BdspProject.Masterdatas, "ShopTable")["FS"];
        var row = shop[0].Clone();
        (row["ItemNo"].Int, row["BadgeNum"].Int, row["ZoneID"].Int) = (Jar, 0, -1);
        shop.Items.Add(row);
        foreach (var (language, (one, many, says)) in Candy)
        {
            foreach (string form in new[] { "", "_acc", "_classified", "_acc_classified", "_plural", "_plural_classified" })
                Write("ss_itemname" + form, "ITEMNAME_", [form.StartsWith("_plural", StringComparison.Ordinal) ? many : one]);
            Write("ss_iteminfo", "ITEMINFO_", says);

            // The gender and the size of the letters are those of the Rare Candy.
            void Write(string table, string label, string[] lines)
            {
                var rows = tables.Table(TextFile(language), language + "_" + table)["labelDataArray"].Items;
                var (from, to) = (rows.Single(l => l["labelName"].Text == label + "050"), rows.FindIndex(l => l["labelName"].Text == label + Jar));
                var text = from.Clone();
                (text["labelIndex"].Int, text["arrayIndex"].Int, text["labelName"].Text) = (rows[to]["labelIndex"].Int, rows[to]["arrayIndex"].Int, rows[to]["labelName"].Text);
                var words = text["wordDataArray"];
                var word = words[words.Count - 1].Clone();
                words.Items.Clear();
                for (int i = 0; i < lines.Length; i++)
                {
                    var line = word.Clone();
                    if (i < lines.Length - 1)
                        (line["patternID"].Int, line["eventID"].Int) = (7, 1);     // and the next one goes below
                    (line["str"].Text, line["strWidth"].Float) = (lines[i], Width(lines[i]));
                    words.Items.Add(line);
                }
                rows[to] = text;
            }
        }
    }
    private static float Width(string text) => text.Sum(c => c < 0x2000 ? 14.5f : 31f);

    /// <summary>With a repellent active, the Bag says that it wore off instead of that another one cannot be used.</summary>
    internal static void RepelText(BdspTables tables)
    {
        foreach (string language in BdspProject.Languages)
        {
            var off = tables.Peek(TextFile(language), language + "_dp_scenario3")["labelDataArray"].Items.Single(l => l["labelName"].Text == "91-msg_spray_01");
            var row = tables.Table(TextFile(language), language + "_ss_bag")["labelDataArray"].Items.Single(l => l["labelName"].Text == "SS_bag_111");
            foreach (string field in new[] { "attributeValueArray", "tagDataArray", "wordDataArray" })
                row[field].CopyItems(off[field]);
        }
    }
}
