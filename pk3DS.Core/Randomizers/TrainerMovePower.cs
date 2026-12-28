using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using pk3DS.Core.Structures;

namespace pk3DS.Core.Randomizers;

/// <summary>One row of the Progressive Move Power table: trainer Pokémon whose final level is inside
/// [<see cref="MinLevel"/>, <see cref="MaxLevel"/>] may only use damaging moves whose nominal power is inside
/// [<see cref="MinPower"/>, <see cref="MaxPower"/>].</summary>
public readonly record struct TrainerMovePowerRange(int MinLevel, int MaxLevel, int MinPower, int MaxPower);

/// <summary>How Progressive Move Power reads a move.</summary>
public enum TrainerMovePowerClass
{
    /// <summary>Not a usable move id.</summary>
    None,
    /// <summary>Status move: not limited by the table (the existing rules still apply).</summary>
    Status,
    /// <summary>Damaging move whose power value describes its damage.</summary>
    Offensive,
    /// <summary>Damaging move hitting several times: power × average hits.</summary>
    MultiHit,
    /// <summary>Fixed damage (Sonic Boom, Dragon Rage, Seismic Toss, Super Fang…): documented equivalent power.</summary>
    FixedDamage,
    /// <summary>One-hit KO (Guillotine, Horn Drill, Fissure, Sheer Cold): never allowed while the table is active.</summary>
    OneHitKO,
    /// <summary>Returns damage received (Counter, Mirror Coat, Metal Burst, Bide): documented equivalent power.</summary>
    Reflection,
    /// <summary>Power computed in battle (weight, speed, friendship, HP, boosts…): documented upper power.</summary>
    VariablePower,
    /// <summary>Damaging move with power 0 or 1 that no list describes: never allowed while the table is active.</summary>
    Unrepresentable,
}

/// <summary>The editable table: defaults, validation, CSV import and export.</summary>
public static class TrainerMovePowerTable
{
    /// <summary>Highest power a row may use. Multi-hit moves (power × average hits) can exceed the 255 of the power field.</summary>
    public const int PowerLimit = 1000;
    public const string CsvHeader = "MinLevel,MaxLevel,MinPower,MaxPower";

    public static IReadOnlyList<TrainerMovePowerRange> Default { get; } =
    [
        new(1, 10, 1, 55),
        new(11, 16, 1, 65),
        new(17, 23, 1, 75),
        new(24, 30, 1, 85),
        new(31, 37, 1, 95),
        new(38, 47, 1, 110),
        new(48, 52, 1, 120),
        new(53, 65, 1, 140),
        new(66, 78, 1, 160),
        new(79, 100, 1, 250),
    ];

    public static bool IsDefault(IEnumerable<TrainerMovePowerRange> ranges) => ranges.SequenceEqual(Default);

    /// <summary>Every problem of the table (empty when it is valid): levels 1–100 covered once, without gaps or overlaps,
    /// and power ranges 0–<see cref="PowerLimit"/> that are not reversed.</summary>
    public static IReadOnlyList<string> Validate(IReadOnlyList<TrainerMovePowerRange> ranges)
    {
        var errors = new List<string>();
        if (ranges is null || ranges.Count == 0)
        {
            errors.Add("La tabla de Progressive Move Power no tiene filas.");
            return errors;
        }
        if (ranges.Count > 100)
            errors.Add("La tabla de Progressive Move Power admite como máximo 100 filas.");
        for (int i = 0; i < ranges.Count; i++)
        {
            var r = ranges[i];
            string row = $"Fila {i + 1} ({r.MinLevel}-{r.MaxLevel})";
            if (r.MinLevel < 1 || r.MaxLevel > 100 || r.MinLevel > r.MaxLevel)
                errors.Add(row + ": los niveles deben estar entre 1 y 100 y el mínimo no puede superar al máximo.");
            if (r.MinPower < 0 || r.MaxPower < 1 || r.MaxPower > PowerLimit || r.MinPower > r.MaxPower)
                errors.Add(row + $": la potencia debe estar entre 0 y {PowerLimit}, con un máximo de al menos 1 y un mínimo que no lo supere.");
        }
        var sorted = ranges.OrderBy(r => r.MinLevel).ThenBy(r => r.MaxLevel).ToArray();
        if (sorted[0].MinLevel != 1)
            errors.Add($"La tabla debe empezar en el nivel 1 (empieza en el {sorted[0].MinLevel}).");
        for (int i = 1; i < sorted.Length; i++)
        {
            int expected = sorted[i - 1].MaxLevel + 1;
            if (sorted[i].MinLevel < expected)
                errors.Add($"Los intervalos {sorted[i - 1].MinLevel}-{sorted[i - 1].MaxLevel} y {sorted[i].MinLevel}-{sorted[i].MaxLevel} se solapan.");
            else if (sorted[i].MinLevel > expected)
                errors.Add($"Faltan los niveles {expected}-{sorted[i].MinLevel - 1}.");
        }
        if (sorted[^1].MaxLevel != 100)
            errors.Add($"La tabla debe terminar en el nivel 100 (termina en el {sorted[^1].MaxLevel}).");
        return errors;
    }

    /// <summary>The row for <paramref name="level"/> (clamped to 1–100), or null when the table does not cover it.</summary>
    public static TrainerMovePowerRange? Find(IReadOnlyList<TrainerMovePowerRange> ranges, int level)
    {
        int l = Math.Clamp(level, 1, 100);
        foreach (var r in ranges)
        {
            if (l >= r.MinLevel && l <= r.MaxLevel)
                return r;
        }
        return null;
    }

    public static string ToCsv(IEnumerable<TrainerMovePowerRange> ranges)
    {
        var sb = new StringBuilder();
        sb.Append(CsvHeader).Append("\r\n");
        foreach (var r in ranges.OrderBy(r => r.MinLevel))
            sb.Append(string.Join(",", r.MinLevel, r.MaxLevel, r.MinPower, r.MaxPower)).Append("\r\n");
        return sb.ToString();
    }

    /// <summary>Reads a CSV with the columns of <see cref="CsvHeader"/> (header optional; comma or semicolon; lines starting
    /// with # are comments). The result is validated: a table with gaps, overlaps or invalid powers is rejected.</summary>
    public static bool TryParseCsv(string text, out List<TrainerMovePowerRange> ranges, out List<string> errors)
    {
        ranges = [];
        errors = [];
        if (string.IsNullOrWhiteSpace(text))
        {
            errors.Add("El CSV está vacío.");
            return false;
        }
        int line = 0;
        foreach (string raw in text.Replace("\r", string.Empty).Split('\n'))
        {
            line++;
            string content = raw.Trim().TrimStart('﻿');
            if (content.Length == 0 || content.StartsWith('#'))
                continue;
            string[] cells = content.Split(content.Contains(';') ? ';' : ',').Select(c => c.Trim()).ToArray();
            if (cells.Length > 0 && cells[0].Equals("MinLevel", StringComparison.OrdinalIgnoreCase))
                continue;
            if (cells.Length != 4)
            {
                errors.Add($"Línea {line}: se esperaban 4 columnas ({CsvHeader}).");
                continue;
            }
            var values = new int[4];
            bool ok = true;
            for (int i = 0; i < 4; i++)
                ok &= int.TryParse(cells[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i]);
            if (!ok)
            {
                errors.Add($"Línea {line}: los valores deben ser números enteros.");
                continue;
            }
            ranges.Add(new TrainerMovePowerRange(values[0], values[1], values[2], values[3]));
        }
        if (errors.Count == 0)
            errors.AddRange(Validate(ranges));
        if (errors.Count != 0)
            return false;
        ranges = ranges.OrderBy(r => r.MinLevel).ToList();
        return true;
    }
}

/// <summary>
/// Classification and nominal power of each move for Progressive Move Power. It reuses the lists of
/// <see cref="LevelUpPowerScaling"/> and adds a documented equivalent power for the moves whose damage does not come
/// from a fixed power value. No battle simulation: the equivalent is a conservative upper reference.
/// </summary>
public static class TrainerMovePowerPolicy
{
    public static readonly IReadOnlySet<int> OneHitKOMoves = new HashSet<int> { 12, 32, 90, 329 };

    public static readonly IReadOnlySet<int> ReflectionMoves = new HashSet<int> { 68, 243, 368, 117 };

    /// <summary>
    /// Equivalent power of fixed-damage, reflection and variable-power moves. Values are a conservative reference
    /// (the strong case, not the average), so these moves appear later than their data power would suggest.
    /// </summary>
    public static readonly IReadOnlyDictionary<int, int> EquivalentPower = new Dictionary<int, int>
    {
        // Fixed damage.
        [49] = 70,   // Sonic Boom: 20 HP, a large share of an early Pokémon's HP.
        [82] = 110,  // Dragon Rage: 40 HP, knocks out most Pokémon below level 20.
        [69] = 80,   // Seismic Toss: damage = level.
        [101] = 80,  // Night Shade: damage = level.
        [149] = 80,  // Psywave: 0.5–1.5 × level.
        [162] = 100, // Super Fang: half the target's HP.
        [717] = 100, // Nature's Madness: half the target's HP.
        [283] = 150, // Endeavor: target HP down to the user's.
        [515] = 150, // Final Gambit: damage = user's HP.
        // Damage reflection.
        [68] = 120,  // Counter
        [243] = 120, // Mirror Coat
        [368] = 120, // Metal Burst
        [117] = 100, // Bide
        // Variable power (upper reference).
        [67] = 120, [447] = 120,  // Low Kick, Grass Knot (weight)
        [484] = 120, [535] = 120, // Heavy Slam, Heat Crash (weight ratio)
        [360] = 150, [486] = 150, // Gyro Ball, Electro Ball (speed)
        [216] = 102, [218] = 102, // Return, Frustration (friendship)
        [175] = 200, [179] = 200, // Flail, Reversal (low HP)
        [462] = 120, [378] = 120, // Crush Grip, Wring Out (target HP)
        [386] = 200,              // Punishment (target boosts)
        [500] = 120, [681] = 120, // Stored Power, Power Trip (+2 in two stats)
        [376] = 200,              // Trump Card (low PP)
        [222] = 150,              // Magnitude
        [217] = 120,              // Present
        [363] = 100,              // Natural Gift
        [374] = 130,              // Fling (Iron Ball)
        [251] = 100,              // Beat Up (one hit per party member)
        [255] = 300,              // Spit Up (three Stockpiles)
    };

    /// <summary>Damaging moves that are not a sensible emergency attack: they faint the user, depend on a condition the
    /// Pokémon will not meet (sleeping target, a previous flinch, no held item…) or have an effect that is not a real attack.
    /// Only the emergency choice of «Garantizar al menos un movimiento ofensivo» excludes them.</summary>
    public static readonly IReadOnlySet<int> UnreliableEmergencyMoves = new HashSet<int>
    {
        120, 153, 515, 802,  // Self-Destruct, Explosion, Final Gambit, Misty Explosion (the user faints)
        138, 173,            // Dream Eater, Snore (sleeping target / sleeping user)
        264, 252, 660,       // Focus Punch, Fake Out, First Impression (fail after the first turn or when hit)
        387, 562,            // Last Resort, Belch (need earlier moves / a berry)
        255, 251, 283,       // Spit Up, Beat Up, Endeavor (depend on prior state)
        165,                 // Struggle
    };

    public static TrainerMovePowerClass Classify(int move, IReadOnlyList<Move> data)
    {
        if (data is null || move <= 0 || move >= data.Count || data[move] is not { } m)
            return TrainerMovePowerClass.None;
        if (OneHitKOMoves.Contains(move))
            return TrainerMovePowerClass.OneHitKO;
        if (m.Category == 0)
            return TrainerMovePowerClass.Status;
        if (ReflectionMoves.Contains(move))
            return TrainerMovePowerClass.Reflection;
        if (LevelUpPowerScaling.FixedDamageMoves.Contains(move))
            return EquivalentPower.ContainsKey(move) ? TrainerMovePowerClass.FixedDamage : TrainerMovePowerClass.Unrepresentable;
        if (LevelUpPowerScaling.VariablePowerMoves.Contains(move))
            return EquivalentPower.ContainsKey(move) ? TrainerMovePowerClass.VariablePower : TrainerMovePowerClass.Unrepresentable;
        if (m.Power <= 1)
            return TrainerMovePowerClass.Unrepresentable;
        return m.HitMax > 1 ? TrainerMovePowerClass.MultiHit : TrainerMovePowerClass.Offensive;
    }

    /// <summary>
    /// Nominal power compared with the table: the move data (balances and manual edits included) for normal moves,
    /// power × average hits for multi-hit moves (as <see cref="LevelUpPowerScaling.EffectivePower"/>), and the documented
    /// equivalent for fixed-damage, reflection and variable moves. Null for status moves (not limited), one-hit KO and
    /// unrepresentable moves (never allowed).
    /// </summary>
    public static decimal? NominalPower(int move, IReadOnlyList<Move> data) => Classify(move, data) switch
    {
        TrainerMovePowerClass.Offensive or TrainerMovePowerClass.MultiHit => LevelUpPowerScaling.EffectivePower(move, data),
        TrainerMovePowerClass.FixedDamage or TrainerMovePowerClass.Reflection or TrainerMovePowerClass.VariablePower => EquivalentPower[move],
        _ => null,
    };

    /// <summary>A damaging move (any class except status): counts toward the minimum of offensive moves.</summary>
    public static bool IsDamaging(TrainerMovePowerClass c) => c is TrainerMovePowerClass.Offensive or TrainerMovePowerClass.MultiHit
        or TrainerMovePowerClass.FixedDamage or TrainerMovePowerClass.Reflection or TrainerMovePowerClass.VariablePower
        or TrainerMovePowerClass.OneHitKO or TrainerMovePowerClass.Unrepresentable;
}

/// <summary>What Progressive Move Power did in one randomization.</summary>
public sealed class TrainerMovePowerDiagnostics
{
    private const int DetailLimit = 40;
    public int PokemonChecked { get; internal set; }
    public int PokemonPreserved { get; internal set; }
    public int MovesReplaced { get; internal set; }
    public int MovesRemoved { get; internal set; }
    /// <summary>Pokémon without any usable moveset inside the table: the randomization is blocked (see
    /// <see cref="TrainerMovePowerFilter.ThrowIfBlocked"/>) so the configuration can be adjusted.</summary>
    public int Blocked { get; internal set; }
    public int Insufficient { get; internal set; }
    public int RuleConflicts { get; internal set; }
    /// <summary>Pokémon that ended without any damaging move and received an emergency attack from outside their natural
    /// or configured set («Garantizar al menos un movimiento ofensivo»).</summary>
    public int EmergencyAttacks { get; internal set; }
    public List<string> Details { get; } = [];
    /// <summary>The blocking conflicts (first <c>DetailLimit</c>), also listed in <see cref="Details"/>.</summary>
    public List<string> Conflicts { get; } = [];

    /// <summary>A Pokémon left as it was (original moves or Metronome): not filtered, counted apart.</summary>
    public void MarkPreserved() => PokemonPreserved++;

    public bool HasIssues => MovesRemoved + Blocked + Insufficient + RuleConflicts > 0;
    public bool IsBlocked => Blocked > 0;

    internal void Add(string detail)
    {
        if (Details.Count < DetailLimit)
            Details.Add(detail);
    }

    internal void AddConflict(string detail)
    {
        Blocked++;
        if (Conflicts.Count < DetailLimit)
            Conflicts.Add(detail);
        Add(detail);
    }

    public string Summary()
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"Progressive Move Power: {PokemonChecked} Pokémon comprobados, {MovesReplaced} movimientos sustituidos");
        if (MovesRemoved > 0) sb.Append(CultureInfo.InvariantCulture, $", {MovesRemoved} retirados sin alternativa");
        if (Insufficient > 0) sb.Append(CultureInfo.InvariantCulture, $", {Insufficient} sin el mínimo de ofensivos");
        if (Blocked > 0) sb.Append(CultureInfo.InvariantCulture, $", {Blocked} sin ningún moveset válido dentro del rango (aleatorización bloqueada)");
        if (RuleConflicts > 0) sb.Append(CultureInfo.InvariantCulture, $", {RuleConflicts} conflictos con la potencia mínima de una regla");
        if (EmergencyAttacks > 0) sb.Append(CultureInfo.InvariantCulture, $", {EmergencyAttacks} Pokémon recibieron un ataque de emergencia ajeno a su conjunto");
        if (PokemonPreserved > 0) sb.Append(CultureInfo.InvariantCulture, $"; {PokemonPreserved} conservan sus movimientos originales o Metrónomo (sin filtrar)");
        sb.Append('.');
        foreach (string d in Details)
            sb.Append('\n').Append("· ").Append(d);
        return sb.ToString();
    }
}

/// <summary>
/// Progressive Move Power for one trainer randomization: a damaging move is allowed for a Pokémon when its nominal
/// power (<see cref="TrainerMovePowerPolicy.NominalPower"/>) is inside the row of the Pokémon's final level. Status moves
/// are not limited. Shared by the Gen6 and Gen7 engines of the app and LegacyBatch, so all of them apply the same criterion.
/// </summary>
public sealed class TrainerMovePowerFilter
{
    private readonly TrainerMovePowerRange[] _ranges;
    private readonly IReadOnlyList<Move> _data;

    public TrainerMovePowerFilter(IEnumerable<TrainerMovePowerRange> ranges, IReadOnlyList<Move> data)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _ranges = ranges.OrderBy(r => r.MinLevel).ToArray();
        var errors = TrainerMovePowerTable.Validate(_ranges);
        if (errors.Count != 0)
            throw new ArgumentException(string.Join(" ", errors));
    }

    public IReadOnlyList<TrainerMovePowerRange> Ranges => _ranges;

    /// <summary>«Garantizar al menos un movimiento ofensivo»: a moveset left without any damaging move may take one
    /// emergency attack from outside its natural or configured set.</summary>
    public bool GuaranteeOffensive { get; init; }
    public TrainerMovePowerDiagnostics Diagnostics { get; } = new();

    public TrainerMovePowerRange RangeFor(int level) => TrainerMovePowerTable.Find(_ranges, level)!.Value;

    public TrainerMovePowerClass Classify(int move) => TrainerMovePowerPolicy.Classify(move, _data);
    public decimal? NominalPower(int move) => TrainerMovePowerPolicy.NominalPower(move, _data);
    public bool IsDamaging(int move) => TrainerMovePowerPolicy.IsDamaging(Classify(move));

    /// <summary>Whether a Pokémon of final level <paramref name="level"/> may use <paramref name="move"/>.</summary>
    public bool Allows(int move, int level)
    {
        var c = Classify(move);
        if (c == TrainerMovePowerClass.None)
            return false;
        if (c == TrainerMovePowerClass.Status)
            return true;
        if (NominalPower(move) is not { } power)
            return false;
        var range = RangeFor(level);
        return power >= range.MinPower && power <= range.MaxPower;
    }

    public Func<int, bool> For(int level) => move => Allows(move, level);

    /// <summary>
    /// Conflict between a rule's minimum power and the table: the table's maximum prevails. A minimum above the maximum of
    /// the level is lowered to that maximum and reported.
    /// </summary>
    public int ResolveRuleMinimum(int ruleMinimum, int level, string owner)
    {
        if (ruleMinimum <= 0)
            return ruleMinimum;
        var range = RangeFor(level);
        if (ruleMinimum <= range.MaxPower)
            return ruleMinimum;
        Diagnostics.RuleConflicts++;
        Diagnostics.Add($"{owner}: la regla pide potencia mínima {ruleMinimum}, por encima del máximo {range.MaxPower} del nivel {level}; se usa {range.MaxPower}.");
        return range.MaxPower;
    }

    /// <summary>Natural moves at <paramref name="level"/> (the last four learned, as <see cref="Learnset.GetEncounterMoves"/>)
    /// skipping the moves the table does not allow.</summary>
    public int[] CurrentMoves(Learnset set, int level, int count = 4)
    {
        var moves = set?.GetEncounterMoves(level, For(level)) ?? new int[4];
        Array.Resize(ref moves, count);
        return moves;
    }

    /// <summary>Force High Power inside the table: the strongest allowed damaging moves of the learnset.</summary>
    public int[] HighPowered(IEnumerable<int> learnset, int level, int count = 4)
    {
        var moves = (learnset ?? [])
            .Where(m => m > 0 && IsDamaging(m) && Allows(m, level))
            .Distinct()
            .OrderByDescending(m => NominalPower(m))
            .ThenBy(m => m)
            .Take(count)
            .ToArray();
        Array.Resize(ref moves, count);
        return moves;
    }

    /// <summary>
    /// Stops the randomization when a Pokémon had no usable moveset inside the table. The engines call it once every
    /// trainer has been generated and before committing anything, so the user can adjust the table or the options.
    /// </summary>
    public void ThrowIfBlocked()
    {
        if (Diagnostics.IsBlocked)
            throw new TrainerMovePowerConflictException(Diagnostics);
    }

    /// <summary>
    /// Final validation of a trainer Pokémon's moveset, before Smart Items. Moves the table does not allow are replaced by
    /// the strongest allowed damaging move of <paramref name="source"/> (the sets the configuration permits, without
    /// duplicates and passing <paramref name="eligible"/>); without an alternative they are removed. The result keeps
    /// at least one damaging move — and <paramref name="minimumDamaging"/> when the source allows it — whenever a valid
    /// one exists. A moveset that would end empty takes the allowed status moves of the source; without any, the maximum
    /// is still respected: nothing above it is kept, the Pokémon is reported as a blocking conflict and the engine aborts
    /// the randomization (<see cref="ThrowIfBlocked"/>). Draws no random numbers.
    /// </summary>
    public int[] Finalize(int[] moves, int level, IEnumerable<int> source, int minimumDamaging, Func<int, bool> eligible, string owner,
        Func<IReadOnlyList<int>, int> emergencyPick = null)
    {
        ArgumentNullException.ThrowIfNull(moves);
        eligible ??= _ => true;
        Diagnostics.PokemonChecked++;
        int length = moves.Length;
        var result = new int[length];
        var used = new HashSet<int>();
        var emptied = new List<int>();
        for (int i = 0; i < length; i++)
        {
            int m = moves[i];
            if (m <= 0)
                continue;
            if (Allows(m, level) && used.Add(m))
                result[i] = m;
            else if (!used.Contains(m))
                emptied.Add(i);
        }

        var pool = (source ?? []).Where(m => m > 0 && eligible(m)).Distinct().ToArray();
        var offensive = new Queue<int>(pool
            .Where(m => IsDamaging(m) && Allows(m, level) && !used.Contains(m))
            .OrderByDescending(m => NominalPower(m))
            .ThenBy(m => m));
        int Next()
        {
            while (offensive.Count > 0)
            {
                int m = offensive.Dequeue();
                if (used.Add(m))
                    return m;
            }
            return 0;
        }

        foreach (int slot in emptied)
        {
            int removed = moves[slot];
            int replacement = Next();
            if (replacement > 0)
            {
                result[slot] = replacement;
                Diagnostics.MovesReplaced++;
            }
            else
            {
                Diagnostics.MovesRemoved++;
                Diagnostics.Add($"{owner} (nivel {level}): sin alternativa para el movimiento {removed}; se retira.");
            }
        }

        bool changed = emptied.Count != 0;
        int required = Math.Clamp(Math.Max(1, minimumDamaging), 0, length);
        int Damaging() => result.Count(m => m > 0 && IsDamaging(m));
        while (Damaging() < required)
        {
            // An empty slot first; otherwise the last status move gives way to an attack.
            int slot = Array.FindIndex(result, m => m <= 0);
            if (slot < 0)
                slot = Array.FindLastIndex(result, m => m > 0 && !IsDamaging(m));
            if (slot < 0)
                break;
            int replacement = Next();
            if (replacement <= 0)
                break;
            if (result[slot] > 0)
                used.Remove(result[slot]);
            result[slot] = replacement;
            Diagnostics.MovesReplaced++;
            changed = true;
        }
        if (GuaranteeOffensive && emergencyPick is not null && Damaging() == 0)
        {
            // Emergency attack (only when the option is on): any move the mandatory exclusions and the trainer's rule allow,
            // inside the power range, damaging and not already in the moveset. The engine picks among them (STAB and the
            // strongest attack stat first) with its own random generator; nothing above the maximum is ever chosen.
            var candidates = Enumerable.Range(1, Math.Max(0, _data.Count - 1))
                .Where(m => !used.Contains(m) && !TrainerMovePowerPolicy.UnreliableEmergencyMoves.Contains(m)
                    && IsDamaging(m) && Allows(m, level) && eligible(m))
                .ToArray();
            int chosen = candidates.Length == 0 ? 0 : emergencyPick(candidates);
            if (chosen > 0 && Array.IndexOf(candidates, chosen) >= 0)
            {
                int slot = Array.FindIndex(result, m => m <= 0);
                if (slot < 0)
                    slot = Array.FindLastIndex(result, m => m > 0 && !IsDamaging(m));
                if (slot < 0)
                    slot = length - 1;
                if (result[slot] > 0)
                    used.Remove(result[slot]);
                result[slot] = chosen;
                used.Add(chosen);
                Diagnostics.EmergencyAttacks++;
                Diagnostics.MovesReplaced++;
                Diagnostics.Add($"{owner} (nivel {level}): sin ataques válidos en su conjunto; ataque de emergencia {chosen}.");
                changed = true;
            }
            else
            {
                Diagnostics.AddConflict($"{owner} (nivel {level}): ningún ataque permitido por las exclusiones y las reglas cabe en el rango de potencia {RangeFor(level).MinPower}–{RangeFor(level).MaxPower}; no se puede garantizar un movimiento ofensivo.");
                return new int[length];
            }
        }

        if (Damaging() < required)
        {
            Diagnostics.Insufficient++;
            Diagnostics.Add($"{owner} (nivel {level}): {Damaging()} de {required} movimientos ofensivos dentro del rango de potencia.");
        }

        if (result.All(m => m <= 0))
        {
            // No attack fits: the status moves the configuration allows keep the moveset usable (never a move above
            // the maximum). The source already carries the exclusions, the rule and the learnset of natural moves.
            int occupied = Math.Max(1, moves.Count(m => m > 0));
            var support = pool.Where(m => !IsDamaging(m) && Allows(m, level) && used.Add(m)).OrderBy(m => m).Take(occupied).ToArray();
            for (int i = 0; i < support.Length; i++)
            {
                result[i] = support[i];
                Diagnostics.MovesReplaced++;
                changed = true;
            }
            if (support.Length == 0)
            {
                Diagnostics.AddConflict($"{owner} (nivel {level}): ningún movimiento permitido por la configuración cabe en el rango de potencia {RangeFor(level).MinPower}–{RangeFor(level).MaxPower}.");
                return new int[length];
            }
        }

        // A moveset already inside the table keeps its exact order; a changed one is compacted (moves first, empty slots last).
        if (!changed)
            return moves.ToArray();
        var compact = result.Where(m => m > 0).ToList();
        while (compact.Count < length)
            compact.Add(0);
        return compact.ToArray();
    }
}

/// <summary>Progressive Move Power found Pokémon without any usable moveset inside the table; nothing was applied.</summary>
public sealed class TrainerMovePowerConflictException : InvalidOperationException
{
    public TrainerMovePowerConflictException(TrainerMovePowerDiagnostics diagnostics)
        : base(BuildMessage(diagnostics)) => Diagnostics = diagnostics;

    public TrainerMovePowerDiagnostics Diagnostics { get; }

    private static string BuildMessage(TrainerMovePowerDiagnostics diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"Progressive Move Power: {diagnostics.Blocked} Pokémon no tienen ningún movimiento válido dentro del rango de potencia de su nivel. ");
        sb.Append("No se ha aplicado la aleatorización de entrenadores. Si no está activada, la opción «Garantizar al menos un movimiento ofensivo» les asigna un ataque permitido. Ajusta la tabla (sube la potencia máxima o baja la mínima de esos niveles) o amplía los movimientos permitidos.");
        foreach (string c in diagnostics.Conflicts)
            sb.Append('\n').Append("· ").Append(c);
        if (diagnostics.Blocked > diagnostics.Conflicts.Count)
            sb.Append('\n').Append(CultureInfo.InvariantCulture, $"· … y {diagnostics.Blocked - diagnostics.Conflicts.Count} más.");
        return sb.ToString();
    }
}

/// <summary>Persisted state of Progressive Move Power inside the trainer template (<c>MovePower</c>). A template without
/// it — every template captured before the option existed — leaves the option off.</summary>
public sealed class TrainerMovePowerSettings
{
    public bool Enabled { get; set; }
    /// <summary>«Garantizar al menos un movimiento ofensivo». Subordinate to <see cref="Enabled"/>; absent from the JSON
    /// while off, so a template or recipe saved before the option existed keeps its exact content and meaning.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool GuaranteeOffensive { get; set; }
    public List<TrainerMovePowerRow> Ranges { get; set; } = [];

    public static TrainerMovePowerSettings Create(bool enabled, IEnumerable<TrainerMovePowerRange> ranges, bool guaranteeOffensive = false) => new()
    {
        Enabled = enabled,
        GuaranteeOffensive = guaranteeOffensive,
        Ranges = ranges.Select(r => new TrainerMovePowerRow { MinLevel = r.MinLevel, MaxLevel = r.MaxLevel, MinPower = r.MinPower, MaxPower = r.MaxPower }).ToList(),
    };

    public static TrainerMovePowerSettings CreateDefault(bool enabled) => Create(enabled, TrainerMovePowerTable.Default);

    public List<TrainerMovePowerRange> ToRanges() =>
        (Ranges ?? []).Select(r => new TrainerMovePowerRange(r.MinLevel, r.MaxLevel, r.MinPower, r.MaxPower)).OrderBy(r => r.MinLevel).ToList();

    public TrainerMovePowerSettings Clone() => Create(Enabled, ToRanges(), GuaranteeOffensive);

    /// <summary>Problems of the persisted state (empty when valid). Without rows only a disabled state is valid.</summary>
    public IReadOnlyList<string> Validate()
    {
        var ranges = ToRanges();
        if (ranges.Count == 0)
            return Enabled ? ["Progressive Move Power está activado, pero la tabla no tiene filas."] : [];
        return TrainerMovePowerTable.Validate(ranges);
    }

    /// <summary>The filter for one randomization, or null when the option is off.</summary>
    public TrainerMovePowerFilter CreateFilter(IReadOnlyList<Move> data) => Enabled ? new TrainerMovePowerFilter(ToRanges(), data) { GuaranteeOffensive = GuaranteeOffensive } : null;

    /// <summary>A disabled state with the initial table carries nothing: it is stored as no state at all.</summary>
    public bool IsEmptyDefault => !Enabled && !GuaranteeOffensive && (Ranges is null || Ranges.Count == 0 || TrainerMovePowerTable.IsDefault(ToRanges()));
}

public sealed class TrainerMovePowerRow
{
    public int MinLevel { get; set; }
    public int MaxLevel { get; set; }
    public int MinPower { get; set; }
    public int MaxPower { get; set; }
}
