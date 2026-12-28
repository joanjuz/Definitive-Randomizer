#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>From which level a species is to be expected, by the evolutions the game has now.</summary>
public sealed class NdsStages
{
    // The usual level of an evolution without one (stones, trades, friendship…): the first and the second of a line.
    private const int First = 25, Second = 36;
    // Pokémon that hatch from an egg before the first one of their line in the games they come from: their evolution is found in the wild from the start.
    private static readonly HashSet<int> Babies = [172, 173, 174, 175, 236, 238, 239, 240, 298, 360, 406, 433, 438, 439, 440, 446, 447, 458];
    private readonly Dictionary<int, (int From, int Level)> _before = [];
    private readonly Dictionary<int, int[]> _next;
    private readonly uint _seed;

    internal NdsStages(IReadOnlyList<NdsCell> evolutions, uint seed)
    {
        _seed = seed;
        _next = Gen5Randomizer.EvolutionTargets(evolutions);
        var rows = evolutions.GroupBy(c => c.Entry).ToDictionary(g => g.Key, g => g.ToDictionary(c => c.Local));
        var evolved = _next.Values.SelectMany(t => t).ToHashSet();
        foreach (var (species, row) in rows.OrderBy(r => r.Key))
            for (int i = 0; row.TryGetValue($"E{i}.Method", out var method); i++)
            {
                int target = row[$"E{i}.Species"].Value;
                if (method.Value == 0)
                    continue;
                string name = method.Options is { } names && method.Value < names.Count ? names[method.Value] : "";
                bool byLevel = name == "Nivel" || name.StartsWith("Nivel (", StringComparison.Ordinal);
                Add(species, target, byLevel ? row[$"E{i}.Param"].Value : null, evolved);
            }
    }

    /// <summary>The same rules for the evolutions of another game; <c>Level</c> is null when it does not ask for one.</summary>
    public NdsStages(IEnumerable<(int From, int To, int? Level)> evolutions, uint seed)
    {
        _seed = seed;
        var ways = evolutions.Where(e => e.To > 0 && e.To != e.From).OrderBy(e => e.From).ToArray();
        _next = ways.GroupBy(e => e.From).ToDictionary(g => g.Key, g => g.Select(e => e.To).Distinct().ToArray());
        var evolved = ways.Select(e => e.To).ToHashSet();
        foreach (var (from, to, level) in ways)
            Add(from, to, level, evolved);
    }
    private void Add(int species, int target, int? asked, HashSet<int> evolved)
    {
        if (target == 0 || target == species)
            return;
        int level = asked ?? (Babies.Contains(species) ? 1 : evolved.Contains(species) ? Second : First);
        // The easiest way to get it, when there are several.
        if (!_before.TryGetValue(target, out var known) || level < known.Level)
            _before[target] = (species, level);
    }

    /// <summary>Whether it is in some evolution.</summary>
    public bool Knows(int species) => _before.ContainsKey(species) || _next.ContainsKey(species);

    /// <summary>The species, or the one it comes from while its level is too low for the evolution.</summary>
    public int NotBefore(int species, int level)
    {
        // Random evolutions can go round in circles.
        for (int depth = 0; depth < 4 && _before.TryGetValue(species, out var from) && level < from.Level; depth++)
            species = from.From;
        return species;
    }

    /// <summary>The first species of a line of three becomes the second.</summary>
    public int Middle(int species) => !_before.ContainsKey(species) && _next.TryGetValue(species, out var into)
        && into.Where(t => _next.TryGetValue(t, out var then) && then.Length > 0).ToArray() is { Length: > 0 } ways ? ways[Gen5Randomizer.Index(_seed, $"middle/{species}", ways.Length)] : species;
}

/// <summary>Where the same wild species has the same replacement.</summary>
public enum NdsWildArea
{
    /// <summary>Each table: a kind of encounter of a map (and of a season).</summary>
    Table,
    /// <summary>The whole map.</summary>
    Map,
    /// <summary>All the maps with the same name; only where the game tells their names.</summary>
    Place,
}

/// <summary>The new species of each wild slot: the rules shared by every game, by table, by map or by place.</summary>
internal sealed class NdsWildPicker(Gen5RandomizerOptions options, IReadOnlyList<Gen5BaseStats> stats, int maxSpecies, SpeciesPick pick, Func<IReadOnlyList<NdsCell>> evolutions)
{
    private readonly SpeciesPick _pick = NdsWildRules.EveryOnce(options.CatchEmAll, options, maxSpecies, pick);
    private readonly Dictionary<string, SpeciesPick> _areas = [];
    private readonly Dictionary<string, int> _known = [];
    private readonly NdsStages? _stages = options.NoEarlyWildEvolutions ? new(evolutions(), options.Seed) : null;

    /// <param name="table">The table, for the themes and the species that must differ; <paramref name="key"/> is the slot's within it.</param>
    /// <param name="method">Land, water or fishing.</param>
    internal int Pick(string table, string key, string map, string place, string method, int original, int level)
    {
        int species;
        if (options.WildGlobalMapping || options.WildArea == NdsWildArea.Table)
            species = Area(table)(options.Wild, options.WildGlobalMapping ? $"wild/{original}" : key, original, level, null);
        else
        {
            string area = (options.WildArea == NdsWildArea.Map ? "map/" + map : "place/" + place) + (options.WildSplitMethods ? "/" + method : ""), own = $"wild/{area}/{original}";
            // The first slot decides: another level would give another species with the progressive strength.
            if (!_known.TryGetValue(own, out species))
                _known[own] = species = Area(area)(options.Wild, own, original, level, null);
        }
        if (_stages is null || level < 1)
            return species;
        int final = Math.Clamp(Math.Clamp((int)Math.Round(level * (100 + options.WildLevelPercent) / 100.0), 1, 100) + options.WildLevelFlat, 1, 100);
        return _stages.NotBefore(species, final);
    }
    private SpeciesPick Area(string name) => _areas.TryGetValue(name, out var known) ? known
        : _areas[name] = Gen5Randomizer.UniquePicker(options, NdsWildRules.Themed(options, stats, maxSpecies, name, _pick));
}
