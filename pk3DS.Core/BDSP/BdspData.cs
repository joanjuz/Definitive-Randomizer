#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using pk3DS.Core.NDS;

namespace pk3DS.Core.BDSP;

/// <summary>
/// One state of a game: its tables with every change so far, read as the same cells the DS editors use. A state never changes; each edit or
/// randomization gives a new one, so a preview is a state that is not installed yet and undo goes back to an earlier one.
/// </summary>
public sealed partial class BdspData
{
    public const int LastSpecies = 493;
    internal const string M = BdspProject.Masterdatas, S = BdspProject.Settings, E = BdspProject.Scripts, P = BdspProject.Personal, U = BdspProject.Underground;
    /// <summary>TM01–TM92; 93–100 are the old hidden machines, which the story needs.</summary>
    public const int Machines = 92, AllMachines = 100;
    internal const int KeyItems = 8, NotInBag = 9, TmPocket = 5, RareCandy = 50, Unown = 201, Struggle = 165;

    private readonly BdspTables _t;
    internal BdspTables Tables => _t;
    private readonly BdspLists _lists;
    private readonly Dictionary<NdsSection, IReadOnlyList<NdsCell>> _read = [];
    private NdsDataSource? _source;
    private IReadOnlyList<Gen5Trainer>? _trainers;

    public BdspProject Project { get; }
    public BdspGame Game => Project.Game;
    /// <summary>The game without changes.</summary>
    public BdspData Original { get; }

    public static BdspData Open(BdspProject project)
    {
        var tables = new BdspTables(project);
        return new(project, tables, new BdspLists(tables), null);
    }

    /// <summary>A mod over the game: names, shops, battles and gifts are looked for where the original has them.</summary>
    public BdspData Over(BdspProject mod) => new(mod, new BdspTables(mod), _lists, Original);
    /// <summary>The changes to the program of the game (a patch file), or null when there are none.</summary>
    public byte[]? CodePatch()
    {
        var changes = new List<(int, uint)>();
        if (RoamersChange)
            changes.AddRange(BdspRoamers.Changes(Project.Game, _t.Roamers));
        if (StarterPictures)
        {
            var starters = Starters();
            var models = _t.Peek(M, "PokemonInfo")["Catalog"].Items;
            changes.AddRange(BdspStarterView.Changes(Project.Game, starters, [.. starters.Select(s => BdspStarterView.Scale(s, models.First(m => m["MonsNo"].Int == s)["StatusScale"].Float))]));
        }
        if (TradesTakeAny)
            changes.AddRange(BdspTrades.Changes(Project.Game));
        if (HasReminderLevels)
            changes.AddRange(BdspReminderLevels.Changes(Project.Game));
        if (ItemsReturn)
            changes.AddRange(BdspHeldItems.Changes(Project.Game));
        changes.AddRange(BdspOwnCode.Changes(Project.Game, Extras with { Doubles = HasDoubles, SeveralTeams = HasSeveralTeams, KeyItems = HasKeyItems, SeveralCandies = Extras.EndlessCandy, Counters = Extras.SinglePurchase ? BdspSinglePurchase.Counters(_t) : null }));
        return BdspCodePatch.Write(changes);
    }
    /// <summary>What the patch is for: the pair that flees around the region, and the picture of each starter.</summary>
    /// <summary>Whether a list has moves that only the reminder offers.</summary>
    public bool HasReminderLevels => Learnsets().Values.Any(l => l.Any(m => Randomizers.ReminderLevels.IsMarked(m.Level)));
    public bool RoamersChange => !_t.Roamers.SequenceEqual(BdspRoamers.Original);
    public bool StarterPictures => BdspStarterView.Written && StartersChange;
    public bool StartersChange => !Starters().SequenceEqual(BdspStarterView.Original);
    /// <summary>The in-game trades take any Pokémon, which the patch also needs to allow.</summary>
    public bool TradesTakeAny => BdspTrades.TakesAny(_t);
    /// <summary>Held items come back after a battle; only the patch has it.</summary>
    public bool ItemsReturn => _t.ItemsReturn;
    /// <summary>What the special shops sell, for the single purchase.</summary>
    public IReadOnlyList<int> SoldInSpecialShops => BdspSinglePurchase.Sold(_t);
    private bool HasKeyItems => new[] { BdspOwnCode.Cure, BdspOwnCode.Jar, BdspOwnCode.Spray }.Any(i => _t.Peek(P, "ItemTable")["Item"][i]["fld_pocket"].Int == BdspOwnCode.KeyPocket);
    /// <summary>The repellent, the caps, the shiny rolls and the menu of the team.</summary>
    public BdspExtras Extras => _t.Extras;
    /// <summary>The type chart of the battles as it is now.</summary>
    public NdsTypeChart TypeChart => NdsTypeChart.FromValues(_t.TypeChart ?? BdspTypeChart.Original);
    public string? TypeChartProblem => Project.HasMetadata ? null : "la extracción no tiene RomFS/Data/Managed/Metadata/global-metadata.dat";
    /// <summary>Tables of a file that are not the same in both states.</summary>
    public IReadOnlyList<string> Different(BdspData other, string file) => _t.Different(other._t, file);

    private BdspData(BdspProject project, BdspTables tables, BdspLists lists, BdspData? original)
    {
        Project = project;
        _t = tables;
        _lists = lists;
        Original = original ?? this;
    }

    private BdspData With(Action<BdspTables> edit)
    {
        var tables = _t.Fork();
        edit(tables);
        return new(Project, tables, _lists, Original);
    }

    /// <summary>The texts of a language, and lines of them changed by hand (<see cref="BdspTexts"/>).</summary>
    public IReadOnlyList<GameTextBankFile> TextFiles(string language) => BdspTexts.Files(_t, language);
    public (BdspData Next, IReadOnlyList<Gen5Change> Changes) WriteText(string file, IReadOnlyDictionary<int, string> lines)
    {
        IReadOnlyList<Gen5Change> changes = [];
        var next = With(t => changes = BdspTexts.Write(t, file, lines));
        return (next, changes);
    }

    /// <summary>The changed files of the game, ready to be written as a mod.</summary>
    public IReadOnlyDictionary<string, byte[]> ChangedFiles() => _t.Changed();

    public IReadOnlyList<string> SpeciesNames => _lists.Species;
    public IReadOnlyList<string> MoveNames => _lists.Moves;
    public IReadOnlyList<string> ItemNames => !_t.Extras.EndlessCandy && !_t.Extras.EndlessRepel && !_t.Extras.EndlessCure ? _lists.Items
        : _withOwn ??= [.. _lists.Items.Select((n, i) => i == BdspOwnCode.Jar && _t.Extras.EndlessCandy ? BdspOwnCode.JarName : i == BdspOwnCode.Spray && _t.Extras.EndlessRepel ? BdspOwnCode.SprayName : i == BdspOwnCode.Cure && _t.Extras.EndlessCure ? BdspOwnCode.CureName : n)];
    private string[]? _withOwn;
    public IReadOnlyList<string> TypeNames => _lists.Types;
    public IReadOnlyList<string> AbilityNames => _lists.Abilities;

    /// <summary>What the shared randomizers need to know about the game.</summary>
    public NdsDataSource Source => _source ??= new(new NdsDataSource.Outside(Game.Key, NdsSpeciesSet.Gen4, _lists.Species, _lists.Moves, _lists.Types, _lists.Abilities, _lists.Items,
        MachineRows(_t.Peek(P, "ItemTable")).Select(w => w["wazaNo"].Int).ToArray(), Machines, _lists.GivenAbilities));

    internal static IEnumerable<UnityValue> MachineRows(UnityValue items) => items["WazaMachine"].Items.Where(w => w["machineNo"].Int is >= 1 and <= AllMachines).OrderBy(w => w["machineNo"].Int);

    internal bool Usable(int move) => _lists.Usable.Contains(move);
    /// <summary>Items the game itself lays on the ground, hides or sells, and the ones a Pokémon can hold in it: they all work.</summary>
    public bool Works(int item) => item is not (BdspOwnCode.Jar or BdspOwnCode.Spray or BdspOwnCode.Cure) && (_lists.Given.Contains(item) || NdsTrainerTools.HeldItemIds.Contains(item));
    /// <summary>The place of each item of the field, in the order of the editor; empty when no map has it.</summary>
    internal static IReadOnlyList<string> FieldItemPlaces(BdspTables t, Func<int, string> zone)
    {
        var at = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var o in t.Assets(BdspProject.Masterdatas).Where(a => a.StartsWith("PlaceData_", StringComparison.Ordinal)).Distinct().SelectMany(a => t.PeekCopies(BdspProject.Masterdatas, a)).SelectMany(p => p["Data"].Items))
        {
            if (o["TalkLabel"].Text is not { Length: > 0 } label)
                continue;
            if (!at.TryGetValue(label, out var places)) at[label] = places = [];
            string name = zone(o["zoneID"].Int);
            if (!places.Contains(name)) places.Add(name);
        }
        return [.. new[] { "fld_item", "hide_item" }.SelectMany(a => new BdspScript(t.Peek(BdspProject.Scripts, a)).LabeledItems())
            .Select(i => !at.TryGetValue(i.Label, out var places) ? "" : places.Count <= 2 ? string.Join(" y ", places) : places[0] + " y otros")];
    }

    internal int Pocket(int item) => _lists.Pocket(item);
    internal int Price(int item) => item > 0 && item < _t.Peek(P, "ItemTable")["Item"].Count ? _t.Peek(P, "ItemTable")["Item"][item]["price"].Int : 0;

    public IReadOnlyList<Gen5BaseStats> BaseStats()
    {
        var rows = _t.Peek(P, "PersonalTable")["Personal"];
        return [.. Enumerable.Range(0, LastSpecies + 1).Select(s => rows[s]).Select((p, s) => new Gen5BaseStats(s, (byte)p["basic_hp"].Int, (byte)p["basic_atk"].Int, (byte)p["basic_def"].Int, (byte)p["basic_agi"].Int,
            (byte)p["basic_spatk"].Int, (byte)p["basic_spdef"].Int, (byte)p["type1"].Int, (byte)p["type2"].Int))];
    }

    // ---- learnsets -----------------------------------------------------------------------------------------------------------------
    public IReadOnlyList<NdsLearnsetMove> Learnset(int species)
    {
        int[] a = _t.Peek(P, "WazaOboeTable")["WazaOboe"][species]["ar"].Numbers();
        return [.. Enumerable.Range(0, a.Length / 2).Select(i => new NdsLearnsetMove(a[i * 2 + 1], a[i * 2]))];
    }
    public IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> Learnsets() => Enumerable.Range(1, LastSpecies).ToDictionary(s => s, Learnset);
    /// <summary>
    /// Most level-up moves of a species. The original ones have up to 31, but the program has no fixed buffer: the reminder collects them in a list
    /// that grows (CoreParam.CollectRemindableWaza) and counts them in a byte.
    /// </summary>
    public int LearnsetLimit => 100;

    /// <summary>The last four different moves learned up to a level.</summary>
    internal int[] MovesAt(int species, int level)
    {
        var known = new List<int>();
        foreach (var m in Learnset(species).Where(m => m.Level <= level && m.Move > 0))
        {
            known.Remove(m.Move);
            known.Add(m.Move);
        }
        return [.. known.TakeLast(4), .. new int[Math.Max(0, 4 - known.Count)]];
    }

    public (BdspData Next, IReadOnlyList<Gen5Change> Changes) ReplaceLearnsets(IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> sets)
    {
        int limit = LearnsetLimit;
        var changes = new List<Gen5Change>();
        var next = With(t =>
        {
            var table = t.Table(P, "WazaOboeTable")["WazaOboe"];
            foreach (var (species, moves) in sets.OrderBy(p => p.Key))
            {
                if (species is < 1 or > LastSpecies)
                    throw new ArgumentException("Especie desconocida: " + species);
                if (moves.Count > limit)
                    throw new ArgumentException($"Este juego admite como máximo {limit} movimientos por nivel por especie.");
                if (moves.Any(m => m.Level != 0 && !Randomizers.ReminderLevels.IsValid(m.Level, false) || !Usable(m.Move)))
                    throw new ArgumentException($"{SpeciesNames[species]}: cada movimiento debe existir en el juego y tener un nivel de 0 (al evolucionar) a 100.");
                var before = Learnset(species);
                // One species of the original keeps a move out of order: its list can be written back as it is.
                var after = moves.Select(m => m.Level).SequenceEqual(Original.Learnset(species).Select(m => m.Level)) ? moves.ToArray() : [.. moves.OrderBy(m => m.Level)];
                if (before.SequenceEqual(after))
                    continue;
                table[species]["ar"].SetNumbers(after.SelectMany(m => new[] { m.Level, m.Move }).ToArray());
                changes.Add(new Gen5Change(SpeciesNames[species] + " · Level Up", "Movimientos por nivel", before.Count, after.Length));
            }
        });
        return (next.Settle(this, changes), changes);
    }

    // ---- what follows a change ------------------------------------------------------------------------------------------------------
    /// <summary>
    /// The DS games work out a trainer's ability from its slot and, without a list of its own, the moves from the level. These games store both, so
    /// a team that had the ones of its species and level gets the new ones when the species, its level or its data change.
    /// </summary>
    /// <param name="chosen">What was edited by hand, which stays as it was written.</param>
    private BdspData Settle(BdspData before, List<Gen5Change> changes, IReadOnlyDictionary<string, int>? chosen = null) => With(t =>
    {
        var now = _t.Peek(M, "TrainerTable")["TrainerPoke"];
        var was = before._t.Peek(M, "TrainerTable")["TrainerPoke"];
        var data = _t.Peek(P, "PersonalTable")["Personal"];
        var old = before._t.Peek(P, "PersonalTable")["Personal"];
        if (ReferenceEquals(now, was) && ReferenceEquals(data, old) && ReferenceEquals(_t.Peek(P, "WazaOboeTable"), before._t.Peek(P, "WazaOboeTable")))
            return;
        UnityValue? table = null;
        UnityValue Row(int id) => (table ??= t.Table(M, "TrainerTable")["TrainerPoke"])[id];
        // A team that was not there before has nothing to follow, and the rows of the extra ones can move.
        var rows = TeamRows(before._t.Peek(M, "TrainerTable")).ToDictionary(r => (r.Owner, r.Number), r => r.Id);
        foreach (var (id, from) in TeamRows(_t.Peek(M, "TrainerTable")).Select(r => (r.Id, rows.GetValueOrDefault((r.Owner, r.Number)))).Where(r => r.Item2 > 0))
            foreach (string p in Slots)
            {
                int species = now[id][p + "MonsNo"].Int, level = now[id][p + "Level"].Int, previous = was[from][p + "MonsNo"].Int;
                if (species is < 1 or > LastSpecies || previous is < 1 or > LastSpecies)
                    continue;
                string key = $"{id}:P{p[1] - '1'}.";
                int ability = now[id][p + "Tokusei"].Int;
                if (chosen?.ContainsKey(key + "Ability") == true) { }
                else if (ability == was[from][p + "Tokusei"].Int && AbilitySlot(old[previous], ability) is > 0 and var slot && data[species][AbilityFields[slot - 1]].Int is > 0 and var right && right != ability)
                    Row(id)[p + "Tokusei"].Int = right;
                else if (AbilitySlot(data[species], ability) == 0 && species != previous)
                    Row(id)[p + "Tokusei"].Int = data[species]["tokusei1"].Int;
                if (chosen is not null && Enumerable.Range(1, 4).Any(k => chosen.ContainsKey(key + "Move" + k)))
                    continue;
                int[] moves = Moves(now[id], p);
                if (moves.SequenceEqual(Moves(was[from], p)) && moves.SequenceEqual(before.MovesAt(previous, was[from][p + "Level"].Int)) && MovesAt(species, level) is var learned && !learned.SequenceEqual(moves) && learned[0] != 0)
                    for (int k = 0; k < 4; k++)
                        Row(id)[$"{p}Waza{k + 1}"].Int = learned[k];
            }
    });

    internal static readonly string[] Slots = ["P1", "P2", "P3", "P4", "P5", "P6"], AbilityFields = ["tokusei1", "tokusei2", "tokusei3"],
        StatFields = ["basic_hp", "basic_atk", "basic_def", "basic_agi", "basic_spatk", "basic_spdef"];
    internal static int AbilitySlot(UnityValue species, int ability) => Array.FindIndex(AbilityFields, n => species[n].Int == ability) + 1;
    internal static int[] Moves(UnityValue row, string slot) => [.. Enumerable.Range(1, 4).Select(k => row[$"{slot}Waza{k}"].Int)];
}

/// <summary>Names in Spanish by number, and what exists in the game; read once from the original files.</summary>
internal sealed class BdspLists
{
    private const string Text = "Message/spanish";
    private readonly UnityValue _items;
    internal IReadOnlyList<string> Species { get; }
    internal IReadOnlyList<string> Moves { get; }
    internal IReadOnlyList<string> Items { get; }
    internal IReadOnlyList<string> Types { get; }
    internal IReadOnlyList<string> Abilities { get; }
    internal IReadOnlyDictionary<string, string> TrainerNames { get; }
    internal IReadOnlyDictionary<string, string> TrainerClasses { get; }
    /// <summary>Moves the game lets a Pokémon know: the interface hides the others.</summary>
    internal IReadOnlySet<int> Usable { get; }
    /// <summary>Abilities some Pokémon of the game has, without the ones that only work on their own species.</summary>
    internal IReadOnlySet<int> GivenAbilities { get; }
    internal IReadOnlySet<int> Given { get; }
    private readonly Dictionary<int, string> _zones;

    internal BdspLists(BdspTables t)
    {
        Dictionary<string, string> Texts(string file, string asset) => t.Peek(file, asset)["labelDataArray"].Items.GroupBy(l => l["labelName"].Text)
            .ToDictionary(g => g.Key, g => string.Join(" ", g.First()["wordDataArray"].Items.Select(w => w["str"].Text)).Trim());
        string[] List(string file, string asset, string label, int count) { var texts = Texts(file, asset); return [.. Enumerable.Range(0, count).Select(i => texts.GetValueOrDefault($"{label}_{i:000}", ""))]; }
        var moves = t.Peek(BdspProject.Personal, "WazaTable")["Waza"];
        var hidden = t.Peek(BdspProject.UiTables, "UIDatabase")["HideWazaName"].Items.Select(h => int.Parse(h["WazaID"].Text[^3..])).ToHashSet();
        Usable = Enumerable.Range(1, moves.Count - 1).Where(m => m != BdspData.Struggle && moves[m]["isValid"].Int == 1 && !hidden.Contains(m)).ToHashSet();
        _items = t.Peek(BdspProject.Personal, "ItemTable")["Item"];
        Species = List(BdspProject.Names, "spanish_ss_monsname", "MONSNAME", BdspData.LastSpecies + 1);
        Moves = List(Text, "spanish_ss_wazaname", "WAZANAME", moves.Count);
        Items = List(Text, "spanish_ss_itemname", "ITEMNAME", _items.Count);
        // The list of names skips number 9.
        var types = List(Text, "spanish_ss_typename", "TYPENAME", 19);
        Types = [.. Enumerable.Range(0, 18).Select(i => types[i < 9 ? i : i + 1])];
        var personal = t.Peek(BdspProject.Personal, "PersonalTable")["Personal"];
        var used = personal.Items.SelectMany(p => BdspData.AbilityFields.Select(n => p[n].Int)).ToHashSet();
        Abilities = List(Text, "spanish_ss_tokusei", "TOKUSEI", used.Max() + 1);
        GivenAbilities = used.Where(a => a is > 0 and < 200 and not (59 or 121 or 122)).ToHashSet();
        TrainerNames = Texts(Text, "spanish_dp_trainers_name");
        TrainerClasses = Texts(Text, "spanish_dp_trainers_type");
        var ground = new[] { "fld_item", "hide_item" }.SelectMany(a => new BdspScript(t.Peek(BdspProject.Scripts, a)).Items()).Select(i => i.Item);
        var shop = t.Peek(BdspProject.Masterdatas, "ShopTable");
        Given = ground.Concat(new[] { "FS", "FixedShop", "BPShop" }.SelectMany(n => shop[n].Items).Select(i => i["ItemNo"].Int)).Distinct().Where(i => Pocket(i) is not (-1 or BdspData.KeyItems or BdspData.NotInBag)).ToHashSet();
        var areas = Texts(Text, "spanish_dp_fld_areaname");
        _zones = t.Peek(BdspProject.Settings, "MapInfo")["ZoneData"].Items.GroupBy(z => z["ZoneID"].Int).ToDictionary(g => g.Key, g => areas.GetValueOrDefault(g.First()["PokePlaceName"].Text, ""));
    }

    internal int Pocket(int item) => item > 0 && item < _items.Count ? _items[item]["fld_pocket"].Int : -1;
    internal string Zone(int id) => _zones.TryGetValue(id, out string? name) && name.Length > 0 ? name : "Zona " + id;
}
