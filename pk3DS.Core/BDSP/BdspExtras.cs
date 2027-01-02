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
    /// <summary>One more key item, sold in every Pokémon shop: a repellent that is turned on and off and is not used up.</summary>
    public bool EndlessRepel { get; init; }
    /// <summary>Nine levels separated by commas: until each of the eight badges, and until the League is won. Empty: no caps.</summary>
    public string LevelCaps { get; init; } = "";
    /// <summary>How many times more the game rolls for a shiny Pokémon; 0 or 1 is the original.</summary>
    public int ShinyRolls { get; init; }
    /// <summary>One more key item, sold in every Pokémon shop: a candy that raises one level and is not used up.</summary>
    public bool EndlessCandy { get; init; }
    /// <summary>Two more options in the menu of a Pokémon of the team.</summary>
    public bool RememberMoves { get; init; }
    public bool RenameInMenu { get; init; }
    /// <summary>The changes that are on or off, only those in the program.</summary>
    public BdspChange Changes { get; init; }

    /// <summary>One more key item, sold in every Pokémon shop: it heals the team anywhere and is not used up.</summary>
    public bool EndlessCure { get; init; }
    /// <summary>The experience of battles, in percent; 100 is the original.</summary>
    public int ExperiencePercent { get; init; } = 100;
    /// <summary>One of each object in the special shops, and the ones without a limit (numbers separated by commas).</summary>
    public bool SinglePurchase { get; init; }
    public string Unlimited { get; init; } = "";
    /// <summary>The products of those shops as they are now; only the program needs it.</summary>
    internal uint[]? Counters { get; init; }
    /// <summary>What the marks of the table of trainers need; they are not chosen here.</summary>
    internal bool Doubles { get; init; }
    internal bool SeveralTeams { get; init; }
    /// <summary>The endless objects are key items and a shop only sells one of each. Mods made before this have them in another pocket.</summary>
    internal bool KeyItems { get; init; }
    /// <summary>The Endless Candy asks how many levels to raise, as several Rare Candies do. It goes with the candy; mods made before this do not have it.</summary>
    internal bool SeveralCandies { get; init; }

    public const int CapCount = 9, MostRolls = 1024, LeastExperience = 10, MostExperience = 1000;
    /// <summary>One Pokémon in how many is shiny with these rolls, each of them one in 4096.</summary>
    public static int OddsOf(int rolls, int odds = 4096) => (int)Math.Round(1 / (1 - Math.Pow(1 - 1.0 / odds, Math.Max(1, rolls))));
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
    private sealed record Code(uint[][] Repel, uint[][] Caps, uint[][] Menu, uint[][] Candy, int CapTable, uint[] NoMoves, uint[] NoName, uint[][] Rolls, uint[][] Experience, int Marks, int Unlimited, Dictionary<string, uint[][]> Small);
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
        if (extras.ExperiencePercent != 100)
            words.AddRange(Experience(code, extras.ExperiencePercent));
        if (extras.SinglePurchase)
            words.AddRange(Single(code, extras.Counters ?? [], BdspSinglePurchase.Bits(BdspSinglePurchase.Parse(extras.Unlimited))));
        foreach (string name in new[] { extras.EndlessCure ? CureCode : "", extras.Doubles ? DoublesCode : "", extras.SeveralTeams ? TeamsCode : "", extras.KeyItems ? KeyItemsCode : "", extras.SeveralCandies ? CandiesCode : "" }.Where(n => n.Length > 0))
            words.AddRange(New(code.Small[name]));
        foreach (var change in BdspSmallChange.In(extras.Changes))
            words.AddRange(New(Small(code, change)));
        return words;
    }
    private const string CureCode = "EndlessCure", DoublesCode = "DoubleBattles", TeamsCode = "SeveralTeams", KeyItemsCode = "KeyItems", CandiesCode = "SeveralCandies", SingleCode = "SinglePurchase";
    private static uint[][] Small(Code code, BdspSmallChange change) => code.Small.GetValueOrDefault(change.Key.ToString(), []);   // nothing: it is not in the program
    private static IEnumerable<(int Place, uint Word)> New(uint[][] list) => list.Select(w => ((int)w[0], w[2]));
    private static IEnumerable<(int Place, uint Word)> WithCaps(Code code, int[] caps)
    {
        byte[] table = [.. caps.Select(c => (byte)c), 0, 0, 0];
        return New(code.Caps).Select(w => (w.Place - code.CapTable) is >= 0 and < 12 and var at ? (w.Place, BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan(at))) : w);
    }
    private static IEnumerable<(int Place, uint Word)> Single(Code code, uint[] counters, uint[] unlimited)
    {
        uint In(int place, int start, uint[] table, uint word) => place >= start && place - start < table.Length * 4 ? table[(place - start) / 4] : word;
        return New(code.Small[SingleCode]).Select(w => (w.Place, In(w.Place, code.Unlimited, unlimited, In(w.Place, code.Marks, counters, w.Word))));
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

    // The game divides by 5 with a multiplication (its two halves) and a shift. The largest multiplier of 32 bits is exact for every amount it can have.
    private static (uint Times, int Shift) ExperienceFactor(int percent)
    {
        int shift = 0;
        ulong Times(int s) => ((ulong)percent * (1UL << s) + 499) / 500;
        while (Times(shift + 1) <= uint.MaxValue)
            shift++;
        return ((uint)Times(shift), shift);
    }
    private static IEnumerable<(int Place, uint Word)> Experience(Code code, int percent)
    {
        if (percent is < BdspExtras.LeastExperience or > BdspExtras.MostExperience)
            throw new ArgumentException($"La experiencia debe estar entre el {BdspExtras.LeastExperience} y el {BdspExtras.MostExperience} %.");
        var (times, shift) = ExperienceFactor(percent);
        uint[] words = [0x5280000Bu | (times & 0xFFFF) << 5, 0x72A0000Bu | times >> 16 << 5, 0xD340FD40u | (uint)shift << 16];
        return code.Experience.Select((r, i) => ((int)r[0], words[i]));
    }
    private static BdspExtras? ExperienceOf(uint low, uint high, uint shift)
    {
        double percent = ((low >> 5 & 0xFFFF) | (high >> 5 & 0xFFFF) << 16) * 500.0 / Math.Pow(2, shift >> 16 & 0x3F);
        return percent is >= BdspExtras.LeastExperience and <= BdspExtras.MostExperience ? new() { ExperiencePercent = (int)Math.Round(percent) } : null;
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
                RememberMoves = extras.RememberMoves || made.RememberMoves, RenameInMenu = extras.RenameInMenu || made.RenameInMenu, EndlessCure = extras.EndlessCure || made.EndlessCure, ExperiencePercent = made.ExperiencePercent != 100 ? made.ExperiencePercent : extras.ExperiencePercent, Changes = extras.Changes | made.Changes,
                SinglePurchase = extras.SinglePurchase || made.SinglePurchase, Unlimited = extras.Unlimited + made.Unlimited };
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
        uint[] Words(int start, int count) => [.. Enumerable.Range(0, count).Select(i => At((uint)(start + i * 4)))];
        bool ok = One(code.Repel, () => new() { EndlessRepel = true }) && One(code.Candy, () => new() { EndlessCandy = true }) && BdspSmallChange.All.All(c => One(Small(code, c), () => new() { Changes = c.Key })) && One(code.Caps, Caps)
            && One(code.Small[CureCode], () => new() { EndlessCure = true }) && One(code.Small[DoublesCode], () => new() { Doubles = true }) && One(code.Small[TeamsCode], () => new() { SeveralTeams = true }) && One(code.Small[KeyItemsCode], () => new() { KeyItems = true }) && One(code.Small[CandiesCode], () => new() { SeveralCandies = true })
            && One(code.Small[SingleCode], () => new() { SinglePurchase = true, Counters = Words(code.Marks, BdspSinglePurchase.Marks), Unlimited = BdspSinglePurchase.Items(Words(code.Unlimited, BdspSinglePurchase.ItemWords)) })
            && One(code.Experience, () => ExperienceOf(At(code.Experience[0][0]), At(code.Experience[1][0]), At(code.Experience[2][0])))
            && One(code.Menu, () => (At(code.NoMoves[0]) != code.NoMoves[1], At(code.NoName[0]) != code.NoName[1]) is var (moves, name) && (moves || name) ? new() { RememberMoves = moves, RenameInMenu = name } : null)
            && One(code.Rolls, () => (int)(At(code.Rolls[3][0]) >> 10 & 0xFFF) is >= 2 and <= BdspExtras.MostRolls and var rolls ? new() { ShinyRolls = rolls } : null);
        found = extras;
        return ok;
    }

    internal static bool Matches(BdspGame game, Func<int, uint> word)
    {
        var code = All.Value[game.Key];
        return code.Repel.Concat(code.Caps).Concat(code.Menu).Concat(code.Candy).Concat(code.Rolls).Concat(code.Experience).Concat(code.Small.Values.SelectMany(w => w)).All(w => word((int)w[0]) == w[1]);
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

    // ---- the endless candy and the endless repellent -----------------------------------------------------------------------------------------
    /// <summary>The Candy Jar and the pocket for power-ups: the game has their rows and names, but never gives them.</summary>
    internal const int Cure = 123, Jar = 124, Spray = 125, OwnPrice = 10;
    internal const string JarName = "Caramelo Infinito", SprayName = "Repelente Infinito", CureName = "Cura Infinita";
    private const int MaxRepel = 77, SacredAsh = 44;
    /// <summary>The pocket of key items, and the first of three places after all the ones it has.</summary>
    internal const int KeyPocket = 8;
    private const int KeyOrder = 200;
    // Important (a key item: it cannot be sold); not to be held, and valid, which the rows of the game are not.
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

    private static readonly Dictionary<string, (string One, string Many, string[] Says)> Repellent = new()
    {
        ["english"] = ("Endless Repel", "Endless Repels", ["Keeps weak wild Pokémon away until it is used", "again, which turns it off. It never runs out."]),
        ["french"] = ("Repousse Infini", "Repousses Infinis", ["Éloigne les Pokémon sauvages faibles jusqu’à ce", "qu’on l’utilise à nouveau. Il ne s’épuise jamais."]),
        ["german"] = ("Endlosschutz", "Endlosschutz", ["Hält schwache wilde Pokémon fern, bis man ihn", "erneut einsetzt. Er geht niemals zur Neige."]),
        ["italian"] = ("Repellente infinito", "Repellenti infiniti", ["Tiene lontani i Pokémon selvatici deboli finché", "non lo si usa di nuovo. Non finisce mai."]),
        ["spanish"] = (SprayName, "Repelentes Infinitos", ["Evita encuentros con Pokémon salvajes débiles.", "Úsalo otra vez para apagarlo. Nunca se gasta."]),
        ["jpn"] = ("なくならないスプレー", "なくならないスプレー", ["なんど　つかっても　なくならない　スプレー。", "よわい　やせいの　ポケモンが　でなくなる。", "もういちど　つかうと　とまる。"]),
        ["jpn_kanji"] = ("なくならないスプレー", "なくならないスプレー", ["何度　使っても　なくならない　スプレー。", "弱い　野生の　ポケモンが　出なくなる。", "もう一度　使うと　止まる。"]),
        ["korean"] = ("무한스프레이", "무한스프레이", ["아무리 써도 없어지지 않는 스프레이.", "약한 야생 포켓몬이 나오지 않게 된다.", "다시 사용하면 꺼진다."]),
        ["simp_chinese"] = ("无限喷雾", "无限喷雾", ["无论使用多少次都不会用完的喷雾。", "弱小的野生宝可梦将不会出现。", "再次使用后，效果就会消失。"]),
        ["trad_chinese"] = ("無限噴霧", "無限噴霧", ["無論使用多少次都不會用完的噴霧。", "弱小的野生寶可夢將不會出現。", "再次使用後，效果就會消失。"]),
    };

    // The last text is what the Bag says when it is used.
    private static readonly Dictionary<string, (string One, string Many, string[] Says, string Used)> Healing = new()
    {
        ["english"] = ("Endless Cure", "Endless Cures", ["Fully heals your whole team anywhere, except in", "battle. It never runs out."], "Your team is fully healed!"),
        ["french"] = ("Soin Infini", "Soins Infinis", ["Soigne toute l’équipe n’importe où, sauf en", "combat. Il ne s’épuise jamais."], "Votre équipe est en pleine forme !"),
        ["german"] = ("Endlosheilung", "Endlosheilungen", ["Heilt überall das ganze Team, nur nicht im", "Kampf. Sie geht niemals zur Neige."], "Dein Team ist wieder topfit!"),
        ["italian"] = ("Cura infinita", "Cure infinite", ["Cura tutta la squadra ovunque, tranne che in", "lotta. Non finisce mai."], "La tua squadra è in piena forma!"),
        ["spanish"] = (CureName, "Curas Infinitas", ["Cura del todo a tu equipo en cualquier sitio,", "salvo en combate. Nunca se gasta."], "¡Tu equipo está en plena forma!"),
        ["jpn"] = ("なくならないくすり", "なくならないくすり", ["なんど　つかっても　なくならない　くすり。", "せんとうちゅう　いがいなら　どこでも", "てもちの　ポケモンを　かいふくする。"], "てもちの　ポケモンは　げんきに　なった！"),
        ["jpn_kanji"] = ("なくならないくすり", "なくならないくすり", ["何度　使っても　なくならない　くすり。", "戦闘中　以外なら　どこでも", "手持ちの　ポケモンを　回復する。"], "手持ちの　ポケモンは　元気に　なった！"),
        ["korean"] = ("무한회복약", "무한회복약", ["아무리 써도 없어지지 않는 약.", "배틀 중이 아니면 어디서나", "지닌 포켓몬을 모두 회복한다."], "지닌 포켓몬이 건강해졌다!"),
        ["simp_chinese"] = ("无限伤药", "无限伤药", ["无论使用多少次都不会用完的药。", "除了对战中，在任何地方", "都能回复同行的所有宝可梦。"], "同行的宝可梦恢复了精神！"),
        ["trad_chinese"] = ("無限傷藥", "無限傷藥", ["無論使用多少次都不會用完的藥。", "除了對戰中，在任何地方", "都能回復同行的所有寶可夢。"], "同行的寶可夢恢復了精神！"),
    };

    /// <summary>It is used as a repellent is, so the Bag asks for no Pokémon; it has the picture of the Sacred Ash. The text has the name that the new code asks for.</summary>
    internal static void AddCure(BdspTables tables)
    {
        AddItem(tables, MaxRepel, Cure, Healing.ToDictionary(h => h.Key, h => (h.Value.One, h.Value.Many, h.Value.Says)));
        var items = tables.Table(BdspProject.Personal, "ItemTable")["Item"];
        items[Cure]["iconid"].Int = items[SacredAsh]["iconid"].Int;
        foreach (string language in BdspProject.Languages)
            AddBagText(tables, language, CuredLabel, Healing[language].Used);
    }
    private const string CuredLabel = "dp_scenario3";

    /// <summary>The jar works as a Rare Candy, with its picture, and every Pokémon shop sells it.</summary>
    internal static void AddCandy(BdspTables tables) => AddItem(tables, BdspData.RareCandy, Jar, Candy);

    /// <summary>The same with a Max Repel, and the text of the Bag when it is turned off, with the name that the new code asks for.</summary>
    internal static void AddRepel(BdspTables tables)
    {
        AddItem(tables, MaxRepel, Spray, Repellent);
        foreach (string language in BdspProject.Languages)
            AddBagText(tables, language, OffLabel, null);
    }
    private const string OffLabel = "DP_menu_msg2_2255_01";
    // A text for the Bag, as the one that says that a repellent is over, with its words or with others.
    private static void AddBagText(BdspTables tables, string language, string label, string? text)
    {
        var labels = tables.Table(TextFile(language), language + "_ss_bag")["labelDataArray"];
        if (labels.Items.Any(l => l["labelName"].Text == label))
            return;
        var made = tables.Peek(TextFile(language), language + "_dp_scenario3")["labelDataArray"].Items.Single(l => l["labelName"].Text == "91-msg_spray_01").Clone();
        (made["labelIndex"].Int, made["arrayIndex"].Int, made["labelName"].Text) = (labels.Count, labels.Count, label);
        if (text is not null)
        {
            var words = made["wordDataArray"];
            words.Items.RemoveRange(0, words.Count - 1);
            (words[0]["str"].Text, words[0]["strWidth"].Float) = (text, Width(text));
        }
        labels.Items.Add(made);
    }

    private static void AddItem(BdspTables tables, int like, int item, Dictionary<string, (string One, string Many, string[] Says)> texts)
    {
        var items = tables.Table(BdspProject.Personal, "ItemTable")["Item"];
        var made = items[like].Clone();
        (made["no"].Int, made["price"].Int, made["flags0"].Int) = (item, OwnPrice, (made["flags0"].Int | CannotSell) & ~CanHold);
        (made["fld_pocket"].Int, made["sort"].Int) = (KeyPocket, KeyOrder + item - Cure);
        items.Items[item] = made;
        var shop = tables.Table(BdspProject.Masterdatas, "ShopTable")["FS"];
        var row = shop[0].Clone();
        (row["ItemNo"].Int, row["BadgeNum"].Int, row["ZoneID"].Int) = (item, 0, -1);
        shop.Items.Add(row);
        foreach (var (language, (one, many, says)) in texts)
        {
            foreach (string form in new[] { "", "_acc", "_classified", "_acc_classified", "_plural", "_plural_classified" })
                Write("ss_itemname" + form, "ITEMNAME_", [form.StartsWith("_plural", StringComparison.Ordinal) ? many : one]);
            Write("ss_iteminfo", "ITEMINFO_", says);

            // The gender and the size of the letters are those of the object it is like.
            void Write(string table, string label, string[] lines)
            {
                var rows = tables.Table(TextFile(language), language + "_" + table)["labelDataArray"].Items;
                var (from, to) = (rows.Single(l => l["labelName"].Text == label + like.ToString("000")), rows.FindIndex(l => l["labelName"].Text == label + item));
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
    internal static float Width(string text) => text.Sum(c => c < 0x2000 ? 14.5f : 31f);
}
