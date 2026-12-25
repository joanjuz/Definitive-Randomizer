#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace pk3DS.Core.BDSP;

public enum BdspPick { Keep, Similar, Random }
public enum BdspWild { Keep, ByArea, BySlot, OneToOne }
public enum BdspItems { Keep, Shuffle, Random }
public enum BdspCompatibility { Keep, Random, ByType, Full }

/// <summary>Everything the randomizer of Brilliant Diamond and Shining Pearl can do. The defaults change nothing.</summary>
public sealed record BdspOptions
{
    // Species
    public bool AllowLegendaries { get; init; } = true;
    public bool Generation1 { get; init; } = true;
    public bool Generation2 { get; init; } = true;
    public bool Generation3 { get; init; } = true;
    public bool Generation4 { get; init; } = true;
    // Encounters
    public BdspWild Wild { get; init; }
    public bool WildSimilar { get; init; } = true;
    public bool Underground { get; init; }
    public int WildLevelPercent { get; init; } = 100;
    // Trainers
    public BdspPick Trainers { get; init; }
    public bool KeepLeaderTypes { get; init; } = true;
    public bool RivalKeepsStarter { get; init; } = true;
    public int FullyEvolvedLevel { get; init; }
    public int TrainerLevelPercent { get; init; } = 100;
    public bool BestTrainerAi { get; init; }
    // Pokémon given or scripted
    public bool Starters { get; init; }
    public bool StartersWithTwoEvolutions { get; init; } = true;
    public IReadOnlyList<int> CustomStarters { get; init; } = [];
    public BdspPick Statics { get; init; }
    public bool StaticsKeepLegendary { get; init; } = true;
    public BdspPick Gifts { get; init; }
    public BdspPick Trades { get; init; }
    // Pokémon data
    public bool ShuffleStats { get; init; }
    public bool Types { get; init; }
    public bool Abilities { get; init; }
    public bool BanWonderGuard { get; init; } = true;
    public bool BanTrapAbilities { get; init; } = true;
    public bool BanNegativeAbilities { get; init; } = true;
    public bool WildHeldItems { get; init; }
    public int MinimumCatchRate { get; init; }
    public bool FastHatching { get; init; }
    public bool Evolutions { get; init; }
    public bool RemoveTradeEvolutions { get; init; }
    // Moves
    public bool LevelUp { get; init; }
    public int StabPercent { get; init; } = 40;
    public bool EggMoves { get; init; }
    public bool Machines { get; init; }
    public BdspCompatibility Compatibility { get; init; }
    public bool MovePower { get; init; }
    public bool MoveTypes { get; init; }
    // Items
    public BdspItems FieldItems { get; init; }
    public bool Shops { get; init; }
    public bool CheapRareCandy { get; init; }
}

/// <summary>
/// The randomizer always starts from the original files: the same options and seed give the same mod. Each section draws from its own sequence,
/// so changing one section does not move the others.
/// </summary>
public sealed partial class BdspRandomizer
{
    public const int LastSpecies = 493;
    private const string M = BdspProject.Masterdatas, S = BdspProject.Settings, E = BdspProject.Scripts, P = BdspProject.Personal, U = BdspProject.Underground;
    private static readonly HashSet<int> Legendaries = [144, 145, 146, 150, 151, 243, 244, 245, 249, 250, 251, 377, 378, 379, 380, 381, 382, 383, 384, 385, 386, 480, 481, 482, 483, 484, 485, 486, 487, 488, 489, 490, 491, 492, 493];
    private static readonly int[][] StarterLines = [[387, 388, 389], [390, 391, 392], [393, 394, 395]];

    private readonly BdspProject _project;
    private readonly BdspOptions _o;
    private readonly ulong _seed;
    private readonly BdspTables _t;
    private readonly List<BdspChange> _changes = [];
    private readonly BdspNames _names;

    private readonly UnityValue _personal, _moves;
    private readonly int[] _bst = new int[LastSpecies + 1];
    private readonly bool[] _usable;
    private List<int> _pool = [];

    private BdspRandomizer(BdspProject project, BdspOptions options, ulong seed)
    {
        _project = project;
        _o = options;
        _seed = seed;
        _t = new BdspTables(project);
        _names = new BdspNames(_t);
        _personal = _t.Table(P, "PersonalTable")["Personal"];
        _moves = _t.Table(P, "WazaTable")["Waza"];
        for (int i = 1; i <= LastSpecies; i++)
            _bst[i] = Bst(_personal[i]);
        var hidden = _t.Table(BdspProject.UiTables, "UIDatabase")["HideWazaName"].Items.Select(h => int.Parse(h["WazaID"].Text[^3..])).ToHashSet();
        _usable = [.. _moves.Items.Select((m, i) => i > 0 && i != 165 && m["isValid"].Int == 1 && !hidden.Contains(i))];
    }

    public static BdspResult Generate(BdspProject project, BdspOptions options, ulong seed)
    {
        var r = new BdspRandomizer(project, options, seed);
        r.Run();
        return new BdspResult(r._t.Changed(), r._changes);
    }

    /// <summary>The names of the species in Spanish, by number; for the interface.</summary>
    public static IReadOnlyList<string> SpeciesNames(BdspProject project)
    {
        var names = new BdspNames(new BdspTables(project));
        return [.. Enumerable.Range(0, LastSpecies + 1).Select(names.Species)];
    }

    private void Run()
    {
        Validate();
        _pool = [.. Enumerable.Range(1, LastSpecies).Where(InPool)];
        if (_pool.Count < 10)
            throw new ArgumentException("Elige al menos una generación.");
        PersonalData();
        MoveData();
        Evolve();
        MachineMoves();
        LevelUpMoves();
        EggMoveLists();
        MachineCompatibility();
        int[] starters = PickStarters();
        WildEncounters();
        UndergroundEncounters();
        ScriptedPokemon(starters);
        TradedPokemon();
        TrainerTeams(starters);
        Items();
        ShopItems();
    }

    private void Validate()
    {
        static void Range(int v, int min, int max, string name) { if (v < min || v > max) throw new ArgumentException($"{name}: usa un valor de {min} a {max}."); }
        Range(_o.WildLevelPercent, 10, 300, "Nivel de los salvajes");
        Range(_o.TrainerLevelPercent, 10, 300, "Nivel de los entrenadores");
        Range(_o.FullyEvolvedLevel, 0, 100, "Nivel de evolución final");
        Range(_o.MinimumCatchRate, 0, 255, "Ratio de captura mínimo");
        Range(_o.StabPercent, 0, 100, "Movimientos del mismo tipo");
        if (_o.CustomStarters.Count is not (0 or 3) || _o.CustomStarters.Any(s => s is < 1 or > LastSpecies) || _o.CustomStarters.Distinct().Count() != _o.CustomStarters.Count)
            throw new ArgumentException("Elige tres iniciales distintos.");
    }

    // ---- shared rules ----------------------------------------------------------------------------------------------------
    private static int Bst(UnityValue p) => p["basic_hp"].Int + p["basic_atk"].Int + p["basic_def"].Int + p["basic_agi"].Int + p["basic_spatk"].Int + p["basic_spdef"].Int;
    private bool InPool(int s) => (_o.AllowLegendaries || !Legendaries.Contains(s)) && (s <= 151 ? _o.Generation1 : s <= 251 ? _o.Generation2 : s <= 386 ? _o.Generation3 : _o.Generation4);
    private BdspRandom Draw(string section) => new(_seed, section);
    private void Log(string section, string where, string before, string after) { if (before != after) _changes.Add(new(section, where, before, after)); }
    private static int Scale(int level, int percent) => level <= 0 ? level : Math.Clamp((level * percent + 50) / 100, 1, 100);

    /// <summary>A species of the pool, with a similar total when asked; the window grows until there are enough to choose from.</summary>
    private int Species(BdspRandom r, int original, bool similar, Func<int, bool>? rule = null, ISet<int>? used = null)
    {
        var all = _pool.Where(s => rule?.Invoke(s) ?? true).ToList();
        if (used is not null && all.Where(s => !used.Contains(s)).ToList() is { Count: > 0 } free)
            all = free;
        if (all.Count == 0)
            return original;
        if (!similar)
            return r.Pick(all);
        int bst = _bst[original];
        for (int percent = 8; ; percent += 6)
        {
            var near = all.Where(s => Math.Abs(_bst[s] - bst) * 100 <= bst * percent).ToList();
            if (near.Count >= Math.Min(8, all.Count))
                return r.Pick(near);
        }
    }

    private int[] TypesOf(int species) => [.. new[] { _personal[species]["type1"].Int, _personal[species]["type2"].Int }.Distinct()];

    private IEnumerable<(int Method, int Parameter, int Species, int Form, int Level)> EvolutionsOf(int species)
    {
        int[] a = _t.Table(P, "EvolveTable")["Evolve"][species]["ar"].Numbers();
        for (int i = 0; i + 4 < a.Length; i += 5)
            yield return (a[i], a[i + 1], a[i + 2], a[i + 3], a[i + 4]);
    }
    private int NextStage(int species) => EvolutionsOf(species).Select(e => e.Species).FirstOrDefault(species);
    private int FinalStage(int species)
    {
        for (int i = 0; i < 4 && NextStage(species) is var n && n != species; i++)
            species = n;
        return species;
    }

    /// <summary>The last four moves that a Pokémon has learned at its level.</summary>
    private int[] MovesAt(int species, int level)
    {
        int[] a = _t.Table(P, "WazaOboeTable")["WazaOboe"][species]["ar"].Numbers();
        var known = new List<int>();
        for (int i = 0; i + 1 < a.Length; i += 2)
            if (a[i] <= level && !known.Contains(a[i + 1]))
                known.Add(a[i + 1]);
        return [.. known.TakeLast(4), .. new int[Math.Max(0, 4 - known.Count)]];
    }

    // ---- wild --------------------------------------------------------------------------------------------------------------
    private static readonly string[] Grass = ["ground_mons", "tairyo", "day", "night", "swayGrass", "gbaRuby", "gbaSapp", "gbaEme", "gbaFire", "gbaLeaf"], Water = ["water_mons", "boro_mons", "ii_mons", "sugoi_mons"];
    private const int Unown = 201;

    private void WildEncounters()
    {
        if (_o.Wild == BdspWild.Keep && _o.WildLevelPercent == 100)
            return;
        var r = Draw("wild");
        var table = _t.Table(S, _project.Game.EncounterTable);
        var world = new Dictionary<int, int>();
        int Change(int old, Dictionary<int, int> area)
        {
            if (_o.Wild == BdspWild.Keep || old == 0)
                return old;
            if (_o.Wild == BdspWild.BySlot)
                return Species(r, old, _o.WildSimilar);
            var map = _o.Wild == BdspWild.OneToOne ? world : area;
            return map.TryGetValue(old, out int now) ? now : map[old] = Species(r, old, _o.WildSimilar, used: map.Values.ToHashSet());
        }
        foreach (var zone in table["table"].Items)
        {
            // The Solaceon Ruins keep Unown: their letters are drawn apart from the species.
            var area = new Dictionary<int, int>();
            string place = _names.Zone(zone["zoneID"].Int);
            foreach (string field in Grass.Concat(Water))
                foreach (var slot in zone[field].Items)
                {
                    int old = slot["monsNo"].Int;
                    if (old == 0)
                        continue;
                    if (old != Unown)
                    {
                        slot["monsNo"].Int = Change(old, area);
                        Log("Salvajes", $"{place} · {FieldName(field)}", _names.Species(old), _names.Species(slot["monsNo"].Int));
                    }
                    slot["minlv"].Int = Scale(slot["minlv"].Int, _o.WildLevelPercent);
                    slot["maxlv"].Int = Scale(slot["maxlv"].Int, _o.WildLevelPercent);
                }
        }
        if (_o.WildLevelPercent != 100)
            Log("Salvajes", "Todas las zonas", "Nivel original", $"Nivel al {_o.WildLevelPercent} %");
        foreach (var (list, fields, place) in new[] { ("urayama", new[] { "monsNo" }, "Jardín Trofeo"), ("safari", ["MonsNo"], "Gran Pantano"), ("mistu", ["Normal", "Rare", "SuperRare"], "Árboles con miel") })
        {
            var area = new Dictionary<int, int>();
            foreach (var row in table[list].Items)
                foreach (string f in fields)
                {
                    int old = row[f].Int;
                    row[f].Int = Change(old, area);
                    Log("Salvajes", place, _names.Species(old), _names.Species(row[f].Int));
                }
        }
    }

    private static string FieldName(string f) => f switch
    {
        "ground_mons" => "hierba o cueva", "tairyo" => "aparición masiva", "day" => "día", "night" => "noche", "swayGrass" => "Poké Radar", "water_mons" => "surf",
        "boro_mons" => "Caña Vieja", "ii_mons" => "Caña Buena", "sugoi_mons" => "Supercaña", _ => "especiales",
    };

    private void UndergroundEncounters()
    {
        if (!_o.Underground)
            return;
        var r = Draw("underground");
        foreach (string asset in _t.Assets(U).Where(a => a.StartsWith("UgEncount_", StringComparison.Ordinal)).Append("UgSpecialPokemon").ToArray())
        {
            var map = new Dictionary<int, int>();
            foreach (var row in _t.Table(U, asset)[asset == "UgSpecialPokemon" ? "Sheet1" : "table"].Items)
            {
                int old = row["monsno"].Int;
                if (old == 0)
                    continue;
                if (!map.TryGetValue(old, out int now))
                    map[old] = now = Species(r, old, _o.WildSimilar, used: map.Values.ToHashSet());
                row["monsno"].Int = now;
                Log("Subsuelo", asset == "UgSpecialPokemon" ? "Pokémon especiales" : "Guarida " + asset[^2..], _names.Species(old), _names.Species(now));
            }
        }
    }

    // ---- starters, scripted battles and gifts ------------------------------------------------------------------------------
    private int[] PickStarters()
    {
        if (!_o.Starters)
            return [];
        if (_o.CustomStarters.Count == 3)
            return [.. _o.CustomStarters];
        var r = Draw("starters");
        var evolved = Enumerable.Range(1, LastSpecies).SelectMany(EvolutionsOf).Select(e => e.Species).ToHashSet();
        bool Rule(int s) => !_o.StartersWithTwoEvolutions || (!evolved.Contains(s) && NextStage(s) is var n && n != s && NextStage(n) != n);
        var picked = new HashSet<int>();
        var pool = _pool.Where(Rule).ToList();
        if (pool.Count < 3)
            pool = _pool.Where(s => !evolved.Contains(s)).ToList();
        if (pool.Count < 3)
            pool = _pool;
        while (picked.Count < 3)
            picked.Add(r.Pick(pool));
        return [.. picked];
    }

    private void ScriptedPokemon(int[] starters)
    {
        var r = Draw("statics");
        if (starters.Length == 3)
        {
            // The game still says which case was opened with the original number, so every later choice of the story keeps working.
            var gift = new BdspScript(_t.Table(E, "d27r0101"));
            gift.StarterGift(starters);
            gift.StarterNames(starters);
            new BdspScript(_t.Table(E, "r201")).StarterNames(starters);
            new BdspScript(_t.Table(E, "t02r0101")).StarterNames(starters);
            for (int i = 0; i < 3; i++)
                Log("Iniciales", "En lugar de " + _names.Species(StarterLines[i][0]), _names.Species(StarterLines[i][0]), _names.Species(starters[i]));
        }
        if (_o.Statics != BdspPick.Keep)
        {
            var used = new HashSet<int>();
            foreach (string asset in ScriptAssets())
            {
                var scripts = _t.Copies(E, asset).Select(t => new BdspScript(t)).ToArray();
                foreach (int old in scripts.SelectMany(s => s.Battles()).Distinct().ToArray())
                {
                    bool first = asset == "d27r0101";
                    int now = Species(r, old, first || _o.Statics == BdspPick.Similar, _o.StaticsKeepLegendary && Legendaries.Contains(old) ? Legendaries.Contains : null, used);
                    if (_o.StaticsKeepLegendary && Legendaries.Contains(old) && !Legendaries.Contains(now))
                        now = old;
                    used.Add(now);
                    foreach (var script in scripts)
                        script.ReplaceBattle(old, now);
                    Log("Combates fijos", asset.ToUpperInvariant(), _names.Species(old), _names.Species(now));
                }
                foreach (var script in scripts)
                    script.Apply();
            }
        }
        if (_o.Gifts != BdspPick.Keep)
        {
            var g = Draw("gifts");
            foreach (string asset in ScriptAssets())
            {
                var scripts = _t.Copies(E, asset).Select(t => new BdspScript(t)).ToArray();
                foreach (var (old, egg) in scripts.SelectMany(s => s.Gifts()).Distinct().ToArray())
                {
                    int now = Species(g, old, _o.Gifts == BdspPick.Similar, s => !egg || !EvolvedSpecies.Contains(s) && !Legendaries.Contains(s));
                    foreach (var script in scripts)
                        script.ReplaceGift(old, now);
                    Log(egg ? "Huevos" : "Regalos", asset.ToUpperInvariant(), _names.Species(old), _names.Species(now));
                }
                foreach (var script in scripts)
                    script.Apply();
            }
        }
    }
    private HashSet<int>? _evolved;
    private HashSet<int> EvolvedSpecies => _evolved ??= Enumerable.Range(1, LastSpecies).SelectMany(EvolutionsOf).Select(e => e.Species).ToHashSet();
    private string[] ScriptAssets() => [.. _t.Assets(E).Distinct().Where(a => !a.StartsWith("EvCam", StringComparison.Ordinal) && a is not ("bg_attr" or "SEA01")).Where(a => BdspScript.HoldsPokemon.Contains(a))];

    private void TradedPokemon()
    {
        if (_o.Trades == BdspPick.Keep)
            return;
        var r = Draw("trades");
        var map = new Dictionary<int, int>();
        foreach (var t in _t.Table(M, "LocalKoukanData")["data"].Items)
        {
            int old = t["monsno"].Int;
            if (!map.TryGetValue(old, out int now))
            {
                map[old] = now = Species(r, old, _o.Trades == BdspPick.Similar, used: map.Values.ToHashSet());
                Log("Intercambios", "A cambio de " + _names.Species(t["target"].Int), _names.Species(old), _names.Species(now));
            }
            t["monsno"].Int = now;
            // Gender 0 is male: only a species that can be male keeps it.
            int ratio = _personal[now]["sex"].Int;
            t["sex"].Int = ratio == 255 ? 2 : ratio == 254 ? 1 : ratio == 0 ? 0 : t["sex"].Int;
            int[] moves = MovesAt(now, t["level"].Int);
            for (int i = 0; i < t["waza"].Count; i++)
                t["waza"][i].Int = moves[i];
        }
    }

    // ---- trainers ------------------------------------------------------------------------------------------------------------
    [GeneratedRegex("_TR_(RIVAL|HERO|HEROINE)_")] private static partial Regex Friends();
    [GeneratedRegex("_TR_(LEADER|BIGFOUR|CHAMPION|GINGALBOSS|GINGALEADER|RIVAL|HERO|HEROINE)")] private static partial Regex Bosses();
    [GeneratedRegex("_TR_(LEADER|BIGFOUR)")] private static partial Regex Leaders();

    private void TrainerTeams(int[] starters)
    {
        bool species = _o.Trainers != BdspPick.Keep, levels = _o.TrainerLevelPercent != 100, evolve = _o.FullyEvolvedLevel > 0, newMoves = _o.LevelUp;
        if (!species && !levels && !evolve && !newMoves && !_o.BestTrainerAi && !_o.Abilities && starters.Length == 0)
            return;
        var r = Draw("trainers");
        var table = _t.Table(M, "TrainerTable");
        var original = new BdspTables(_project).Table(P, "PersonalTable")["Personal"];
        for (int id = 1; id < table["TrainerPoke"].Count; id++)
        {
            var data = table["TrainerData"][id];
            var team = table["TrainerPoke"][id];
            string label = data["NameLabel"].Text;
            bool friend = Friends().IsMatch(label);
            if (_o.BestTrainerAi && team["P1MonsNo"].Int > 0)
                data["AIBit"].Int |= 111;
            int[] members = [.. Enumerable.Range(1, 6).Where(i => team[$"P{i}MonsNo"].Int > 0)];
            int theme = -1;
            if (species && _o.KeepLeaderTypes && Leaders().IsMatch(label))
            {
                var types = members.SelectMany(i => new[] { original[team[$"P{i}MonsNo"].Int]["type1"].Int, original[team[$"P{i}MonsNo"].Int]["type2"].Int }.Distinct()).GroupBy(t => t).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First();
                theme = types.Count() * 2 > members.Length ? types.Key : -1;
            }
            var used = new HashSet<int>();
            foreach (int i in members)
            {
                string p = "P" + i;
                int old = team[p + "MonsNo"].Int, now = old, level = Scale(team[p + "Level"].Int, _o.TrainerLevelPercent);
                int line = friend && (_o.RivalKeepsStarter || !species) ? Array.FindIndex(StarterLines, l => l.Contains(old)) : -1;
                if (line >= 0 && starters.Length == 3)
                {
                    now = starters[line];
                    for (int stage = Array.IndexOf(StarterLines[line], old); stage > 0; stage--)
                        now = NextStage(now);
                }
                else if (line < 0 && species)
                    now = Species(r, old, _o.Trainers == BdspPick.Similar, theme >= 0 ? s => TypesOf(s).Contains(theme) : null, used);
                if (evolve && level >= _o.FullyEvolvedLevel)
                    now = FinalStage(now);
                used.Add(now);
                team[p + "MonsNo"].Int = now;
                team[p + "Level"].Int = level;
                if (now != old)
                {
                    team[p + "FormNo"].Int = 0;
                    team[p + "Sex"].Int = 3;
                    Log("Entrenadores", $"{id} · {_names.Trainer(label)} · Nv. {level}", _names.Species(old), _names.Species(now));
                }
                if (now != old || _o.Abilities)
                    team[p + "Tokusei"].Int = _personal[now][r.Next(2) == 0 ? "tokusei1" : "tokusei2"].Int;
                if (now != old || newMoves)
                {
                    int[] moves = MovesAt(now, level);
                    for (int k = 0; k < 4; k++)
                        team[$"{p}Waza{k + 1}"].Int = moves[k];
                }
            }
        }
        if (_o.BestTrainerAi)
            Log("Entrenadores", "Todos", "IA original", "IA de los líderes de gimnasio");
        if (levels)
            Log("Entrenadores", "Todos", "Nivel original", $"Nivel al {_o.TrainerLevelPercent} %");
    }
}

/// <summary>SplitMix64, seeded with the seed of the run and the name of the section.</summary>
internal sealed class BdspRandom
{
    private ulong _state;
    internal BdspRandom(ulong seed, string section)
    {
        ulong h = 14695981039346656037;
        foreach (char c in section)
            h = (h ^ c) * 1099511628211;
        _state = seed ^ h;
    }
    private ulong Raw()
    {
        ulong z = _state += 0x9E3779B97F4A7C15;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }
    internal int Next(int max) => (int)(Raw() % (ulong)max);
    internal int Next(int min, int max) => min + Next(max - min + 1);
    internal bool Chance(int percent) => Next(100) < percent;
    internal T Pick<T>(IReadOnlyList<T> list) => list[Next(list.Count)];
    internal void Shuffle<T>(IList<T> list) { for (int i = list.Count - 1; i > 0; i--) { int k = Next(i + 1); (list[i], list[k]) = (list[k], list[i]); } }
}

/// <summary>Spanish names for the report.</summary>
internal sealed class BdspNames(BdspTables tables)
{
    private readonly Dictionary<string, Dictionary<string, string>> _texts = [];
    private string Text(string file, string asset, string label)
    {
        if (!_texts.TryGetValue(asset, out var t))
            _texts[asset] = t = tables.Table(file, asset)["labelDataArray"].Items.GroupBy(l => l["labelName"].Text).ToDictionary(g => g.Key, g => string.Join(" ", g.First()["wordDataArray"].Items.Select(w => w["str"].Text)).Trim());
        return t.TryGetValue(label, out string? s) && s.Length > 0 ? s : label;
    }
    internal string Species(int id) => id == 0 ? "—" : Text(BdspProject.Names, "spanish_ss_monsname", $"MONSNAME_{id:000}");
    internal string Move(int id) => id == 0 ? "—" : Text("Message/spanish", "spanish_ss_wazaname", $"WAZANAME_{id:000}");
    internal string Item(int id) => Text("Message/spanish", "spanish_ss_itemname", $"ITEMNAME_{id:000}");
    // The list of names skips number 9.
    internal string Type(int id) => Text("Message/spanish", "spanish_ss_typename", $"TYPENAME_{(id < 9 ? id : id + 1):000}");
    internal string Ability(int id) => Text("Message/spanish", "spanish_ss_tokusei", $"TOKUSEI_{id:000}");
    internal string Trainer(string label) => Text("Message/spanish", "spanish_dp_trainers_name", label);

    private Dictionary<int, string>? _zones;
    internal string Zone(int id)
    {
        _zones ??= tables.Table(BdspProject.Settings, "MapInfo")["ZoneData"].Items.GroupBy(z => z["ZoneID"].Int).ToDictionary(g => g.Key, g => g.First()["PokePlaceName"].Text);
        return _zones.TryGetValue(id, out string? label) && label.Length > 0 ? Text("Message/spanish", "spanish_dp_fld_areaname", label) : "Zona " + id;
    }
}
