#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace pk3DS.Core.Randomizers;

/// <summary>One story window: it ends at its milestone trainers (gym leader, kahuna, Elite Four...), whose level is the window's cap.</summary>
public sealed record TrainerStoryStage(string Name, IReadOnlyList<int> Milestones, int BaseCap);

/// <summary>Where a trainer is fought: story window and position inside it. FromWalkthrough is false when the place came from its level.</summary>
public sealed record TrainerStoryPoint(int Stage, int Order, bool FromWalkthrough);

/// <summary>How the caps of a window's two milestones relate (version 2 reports it for every scaled trainer).</summary>
public enum TrainerStoryWindowKind
{
    /// <summary>First window: it starts at the profile's recorded start level (the lowest original ace of its trainers).</summary>
    First,
    /// <summary>The next cap is higher than the previous one: trainers climb from the previous cap towards the next.</summary>
    Rising,
    /// <summary>Higher next cap, but the separation leaves no room above the previous cap: the window stays at the previous cap.</summary>
    Narrow,
    /// <summary>Both caps are equal: every trainer of the window stays "separation" levels below it.</summary>
    Equal,
    /// <summary>The next cap is lower than the previous one: every trainer stays "separation" levels below the next cap.</summary>
    Decreasing,
}

/// <summary>Levels a window's regular trainers can take: Start for its first position, End for its last.</summary>
public readonly record struct TrainerStoryWindow(int Stage, int Start, int End, TrainerStoryWindowKind Kind);

/// <summary>
/// Story chronology of one game, built from the WikiDex walkthrough (tools/story-chronology): the order of the places and the
/// trainers of each place, matched with the game's trainers by team. It drives "Escalado progresivo de entrenadores sin cap" the
/// way the USUM table does: a trainer moves from the previous milestone's cap towards just below the next one, by its position in
/// the window (curve 1.6). Trainers after the Champion (postgame) and trainers the chronology does not place are not scaled.
/// </summary>
public sealed class TrainerStoryProfile
{
    public const double CurvePower = 1.6;
    public string Game { get; }
    public IReadOnlyList<TrainerStoryStage> Stages { get; }
    public IReadOnlyDictionary<int, TrainerStoryPoint> Points { get; }
    private readonly Dictionary<int, int> _milestoneStage = new();
    private readonly Dictionary<int, int[]> _orders;
    /// <summary>Audited trainers whose whole team stays at or above the window's start (the cap of the boss just beaten).</summary>
    public IReadOnlySet<int> Floors { get; }
    /// <summary>1: the original profiles. 2: XY.v2, placed by evidence (walkthrough, the game's maps) with its own team model.</summary>
    public int Version { get; }
    /// <summary>Version 2: level where the first window starts (the lowest original ace of its placed trainers).</summary>
    public int? FirstWindowStart { get; }
    /// <summary>Version 2: optional content (Battle Château) that does not count in its window's positions, as USUM's optional trainers.</summary>
    public IReadOnlySet<int> Optional { get; }
    /// <summary>A trainer never goes below its own level while the cap of its window is not lower than the one of the game (BDSP).</summary>
    public bool KeepLevels { get; init; }
    private readonly IReadOnlyDictionary<int, int[]> _teams;

    public TrainerStoryProfile(string game, IReadOnlyList<TrainerStoryStage> stages, IReadOnlyDictionary<int, TrainerStoryPoint> points, IReadOnlySet<int>? floors = null,
        int version = 1, int? firstWindowStart = null, IReadOnlySet<int>? optional = null, IReadOnlyDictionary<int, int[]>? teams = null)
    {
        Game = game;
        Stages = stages;
        Points = points;
        Floors = floors ?? new HashSet<int>();
        Version = version;
        FirstWindowStart = firstWindowStart;
        Optional = optional ?? new HashSet<int>();
        _teams = teams ?? new Dictionary<int, int[]>();
        for (int s = 0; s < stages.Count; s++)
            foreach (int id in stages[s].Milestones)
                _milestoneStage[id] = s;
        // The denominator of each window: every distinct position of the window (regular, important and boss trainers), as in USUM;
        // optional content (version 2) is placed in it but does not add positions.
        _orders = points.Where(p => p.Value.Stage < stages.Count && !Optional.Contains(p.Key)).GroupBy(p => p.Value.Stage)
            .ToDictionary(g => g.Key, g => g.Select(p => p.Value.Order).Distinct().Order().ToArray());
    }

    /// <summary>Version 2: the trainer's original levels, slot by slot (null when the profile does not record them).</summary>
    public int[]? OriginalTeam(int trainer) => _teams.TryGetValue(trainer, out var levels) ? levels : null;

    /// <summary>Profiles shipped with the app: XY, ORAS, SM, DP, Pt, HGSS, BW, B2W2, BDSP and SWSH (embedded JSON).</summary>
    public static TrainerStoryProfile? Load(string key)
    {
        using var stream = typeof(TrainerStoryProfile).Assembly.GetManifestResourceStream("pk3DS.Core.Story." + key + ".json");
        return stream is null ? null : Parse(stream);
    }

    /// <summary>
    /// The chronologies of a game by version: 1, the first one; the last, every trainer at the earliest point of the story where it can be
    /// reached (X/Y had another one in between). Recipes without a version were made with the first and keep their results.
    /// </summary>
    public static TrainerStoryProfile? Load(string key, int version) =>
        version <= 1 ? Load(key) : Load(key + ".v" + Math.Min(version, LatestVersion(key))) ?? Load(key);
    public static int LatestVersion(string key) => key == "XY" ? 3 : 2;

    public static TrainerStoryProfile Parse(Stream stream)
    {
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        var stages = root.GetProperty("stages").EnumerateArray().Select(s => new TrainerStoryStage(s.GetProperty("name").GetString() ?? "",
            s.GetProperty("milestones").EnumerateArray().Select(m => m.GetInt32()).ToArray(), s.GetProperty("cap").GetInt32())).ToArray();
        var points = new Dictionary<int, TrainerStoryPoint>();
        foreach (var p in root.GetProperty("points").EnumerateObject())
        {
            var v = p.Value.EnumerateArray().Select(x => x.GetInt32()).ToArray();
            if (v.Length != 3 || v[0] < 0 || v[0] > stages.Length)
                throw new InvalidDataException("Cronología de entrenadores inválida: " + p.Name);
            points[int.Parse(p.Name)] = new TrainerStoryPoint(v[0], v[1], v[2] == 1);
        }
        if (stages.Length == 0 || stages.Any(s => s.BaseCap is < 1 or > 100))
            throw new InvalidDataException("Cronología de entrenadores sin etapas válidas.");
        var floors = new HashSet<int>();
        if (root.TryGetProperty("floors", out var list))
            foreach (var f in list.EnumerateArray())
                if (!points.TryGetValue(f.GetInt32(), out var at) || at.Stage >= stages.Length || !floors.Add(f.GetInt32()))
                    throw new InvalidDataException("Suelo de cronología inválido: " + f.GetInt32());
        int version = root.TryGetProperty("version", out var versionNode) ? versionNode.GetInt32() : 1;
        if (version is < 1 or > 2)
            throw new InvalidDataException("Versión de cronología no admitida: " + version);
        int? start = root.TryGetProperty("start", out var s0) ? s0.GetInt32() : null;
        if (start is < 1 or > 100)
            throw new InvalidDataException("Inicio de la primera ventana inválido: " + start);
        var optional = new HashSet<int>();
        if (root.TryGetProperty("optional", out var opt))
            foreach (var o in opt.EnumerateArray())
                if (!points.TryGetValue(o.GetInt32(), out var at) || at.Stage >= stages.Length || !optional.Add(o.GetInt32()))
                    throw new InvalidDataException("Entrenador opcional inválido: " + o.GetInt32());
        var teams = new Dictionary<int, int[]>();
        if (root.TryGetProperty("teams", out var tl))
            foreach (var t in tl.EnumerateObject())
            {
                int[] levels = t.Value.EnumerateArray().Select(x => x.GetInt32()).ToArray();
                if (levels.Length is 0 or > 6 || levels.Any(l => l is < 1 or > 100))
                    throw new InvalidDataException("Equipo original inválido: " + t.Name);
                teams[int.Parse(t.Name)] = levels;
            }
        if (version >= 2 && start is null)
            throw new InvalidDataException("La cronología versión 2 necesita el inicio de la primera ventana.");
        return new TrainerStoryProfile(root.GetProperty("game").GetString() ?? "", stages, points, floors, version, start, optional, teams)
            { KeepLevels = root.TryGetProperty("keepLevels", out var keep) && keep.GetBoolean() };
    }

    public bool IsMilestone(int trainer) => _milestoneStage.ContainsKey(trainer);

    /// <summary>
    /// Cap of the window after the trainer's own (the milestone that follows its next one), or null when the trainer is not placed or its
    /// window is the last. <paramref name="configuredCap"/> as in <see cref="Target(int, Func{IReadOnlyList{int}, int?}, Func{int, int?}, int, int, double)"/>.
    /// </summary>
    public int? FollowingCap(int trainer, Func<IReadOnlyList<int>, int?> configuredCap)
    {
        if (!Points.TryGetValue(trainer, out var point) || point.Stage + 1 >= Stages.Count)
            return null;
        var stage = Stages[point.Stage + 1];
        return Math.Clamp(configuredCap(stage.Milestones) ?? stage.BaseCap, 1, 100);
    }

    /// <summary>
    /// The game is the one the chronology was built from: every milestone trainer exists and each window's lowest boss level is the
    /// recorded one. A romhack that changed its bosses fails and keeps the scaling by level.
    /// </summary>
    public bool Matches(Func<int, int?> originalAce) =>
        Stages.All(s => s.Milestones.Select(originalAce).ToArray() is var aces && aces.All(a => a is > 0) && aces.Min() == s.BaseCap);

    /// <summary>
    /// Structural recognition that does not depend on levels: the game has exactly <paramref name="trainerCount"/> trainer
    /// records and every trainer of the chronology, milestones included, still has a team. A project whose bosses were already
    /// re-levelled (a previous randomization or manual edits) keeps its chronology; a romhack that changed the roster does not.
    /// </summary>
    public bool MatchesLayout(int trainerCount, int expectedCount, Func<int, bool> hasTeam) =>
        trainerCount == expectedCount && Points.Keys.All(hasTeam) && Stages.All(s => s.Milestones.All(hasTeam));

    /// <summary>Trainer records of the games whose layout can be recognized structurally (trdata entries, ID 0 included).</summary>
    public static int? LayoutCount(string key) => key switch { "XY" => 785, _ => null };

    /// <summary>
    /// Level the trainer's ace should reach, or null when it is not scaled (postgame or not in the chronology).
    /// <paramref name="configuredCap"/> gives the cap a Level Cap rule sets for a window's milestone trainers (null keeps the
    /// game's own level); <paramref name="originalAce"/> gives any trainer's original ace (the first window starts at its lowest one).
    /// </summary>
    public int? Target(int trainer, Func<IReadOnlyList<int>, int?> configuredCap, Func<int, int?> originalAce, int gap, int minimumLevel = 1, double power = CurvePower)
        => Target(trainer, configuredCap, originalAce, gap, out _, minimumLevel, power);

    /// <summary>As <see cref="Target(int, Func{IReadOnlyList{int}, int?}, Func{int, int?}, int, int, double)"/>; <paramref name="windowStart"/>
    /// is the lowest level of the trainer's window (the previous milestone's cap), or 0 when it is not scaled.</summary>
    public int? Target(int trainer, Func<IReadOnlyList<int>, int?> configuredCap, Func<int, int?> originalAce, int gap, out int windowStart, int minimumLevel = 1, double power = CurvePower)
    {
        windowStart = 0;
        if (!Points.TryGetValue(trainer, out var point) || point.Stage >= Stages.Count)
            return null;
        int Cap(int stage) => Math.Clamp(configuredCap(Stages[stage].Milestones) ?? Stages[stage].BaseCap, 1, 100);
        // A boss lands on its window's configured cap; without a Level Cap rule it keeps its own level (the Elite Four differ).
        if (_milestoneStage.TryGetValue(trainer, out int milestone))
            return configuredCap(Stages[milestone].Milestones) is int configured ? Math.Max(minimumLevel, Math.Clamp(configured, 1, 100)) : null;

        int next = Cap(point.Stage), previous = point.Stage > 0 ? Cap(point.Stage - 1) : 0;
        int ceiling = Math.Max(minimumLevel, next - 1);
        int end = Math.Min(Math.Clamp(next - gap, 1, 100), ceiling);
        // Late windows can have a lower cap than an earlier one: an older higher cap never pushes a trainer over the next boss.
        if (previous > 0 && previous < next)
            end = Math.Max(end, Math.Min(previous, ceiling));
        end = Math.Min(end, ceiling);

        int start;
        if (previous > 0)
            start = Math.Min(end, previous);
        else
        {
            // The first window has no previous milestone: it starts at the lowest original ace of its trainers.
            int lowest = Points.Where(p => p.Value.Stage == point.Stage && !IsMilestone(p.Key)).Select(p => originalAce(p.Key)).OfType<int>().DefaultIfEmpty(end).Min();
            start = Math.Max(minimumLevel, Math.Min(Math.Clamp(lowest, 1, 100), end));
        }

        var orders = _orders.TryGetValue(point.Stage, out var o) ? o : [];
        double progress = 1.0;
        if (orders.Length > 1)
        {
            int rank = 0;
            for (int i = 0; i < orders.Length && orders[i] <= point.Order; i++)
                rank = i;
            progress = rank / (double)(orders.Length - 1);
        }
        double curved = Math.Pow(Math.Clamp(progress, 0, 1), power > 0 && !double.IsNaN(power) ? power : CurvePower);
        int target = (int)Math.Round(start + (end - start) * curved, MidpointRounding.AwayFromZero);
        windowStart = Math.Max(minimumLevel, start);
        target = Math.Clamp(target, start, end);
        if (KeepLevels && next >= Stages[point.Stage].BaseCap && originalAce(trainer) is int own)
            target = Math.Max(target, Math.Min(own, end));
        return Math.Max(minimumLevel, target);
    }

    // ---- Version 2 (XY.v2): windows from the configured caps only, explicit cap relations and a team model. ----

    /// <summary>Version 2: the minimum level of a window whose next boss has <paramref name="nextCap"/>: never at or above that cap.</summary>
    public static int EffectiveMinimum(int nextCap, int minimumLevel) => Math.Max(1, Math.Min(minimumLevel, Math.Clamp(nextCap, 1, 100) - 1));

    /// <summary>
    /// Version 2 window of <paramref name="stage"/>. Its end is <paramref name="gap"/> levels below the next milestone's cap and
    /// always below that cap; its start is the previous milestone's cap (the first window starts at the profile's recorded level,
    /// so the current project's levels never move it). Equal or decreasing caps leave no room: the whole window stays at its end.
    /// The minimum level (5 in X/Y) is a protection, never above a configured cap: for a next cap of 5 or less it drops to that
    /// cap − 1 (at least 1), so the window stays below its boss (<see cref="EffectiveMinimum"/>).
    /// </summary>
    public TrainerStoryWindow Window(int stage, Func<IReadOnlyList<int>, int?> configuredCap, int gap, int minimumLevel = 1)
    {
        if (stage < 0 || stage >= Stages.Count)
            throw new ArgumentOutOfRangeException(nameof(stage));
        int Cap(int s) => Math.Clamp(configuredCap(Stages[s].Milestones) ?? Stages[s].BaseCap, 1, 100);
        int next = Cap(stage);
        minimumLevel = EffectiveMinimum(next, minimumLevel);
        int ceiling = Math.Max(minimumLevel, next - 1);
        int wanted = Math.Clamp(next - Math.Max(0, gap), 1, 100);
        if (stage == 0)
        {
            int first = Math.Max(minimumLevel, Math.Min(FirstWindowStart ?? 1, ceiling));
            return new(stage, first, Math.Max(first, Math.Min(wanted, ceiling)), TrainerStoryWindowKind.First);
        }
        int previous = Cap(stage - 1);
        if (previous < next)
        {
            // A separation that would end the window below the boss just beaten keeps it at that boss's cap.
            int end = Math.Max(minimumLevel, Math.Min(Math.Max(wanted, previous), ceiling));
            int start = Math.Max(minimumLevel, Math.Min(previous, end));
            return new(stage, start, end, end > start ? TrainerStoryWindowKind.Rising : TrainerStoryWindowKind.Narrow);
        }
        int flat = Math.Max(minimumLevel, Math.Min(wanted, ceiling));
        return new(stage, flat, flat, previous == next ? TrainerStoryWindowKind.Equal : TrainerStoryWindowKind.Decreasing);
    }

    /// <summary>
    /// Version 2 level of the trainer's ace, or null when it is not scaled (postgame, not in the chronology, or a milestone without
    /// a configured cap). A milestone takes its configured cap; any other trainer its position in its window along the curve.
    /// </summary>
    public int? TargetV2(int trainer, Func<IReadOnlyList<int>, int?> configuredCap, int gap, out TrainerStoryWindow window, int minimumLevel = 1, double power = CurvePower)
    {
        window = default;
        if (!Points.TryGetValue(trainer, out var point) || point.Stage >= Stages.Count)
            return null;
        window = Window(point.Stage, configuredCap, gap, minimumLevel);
        if (_milestoneStage.TryGetValue(trainer, out int milestone))
            // An explicit cap is the user's rule: the minimum protection does not raise it.
            return configuredCap(Stages[milestone].Milestones) is int configured ? Math.Clamp(configured, 1, 100) : null;
        var orders = _orders.TryGetValue(point.Stage, out var o) ? o : [];
        double progress = 1.0;
        if (orders.Length > 1)
        {
            int rank = 0;
            for (int i = 0; i < orders.Length && orders[i] <= point.Order; i++)
                rank = i;
            progress = rank / (double)(orders.Length - 1);
        }
        double curved = Math.Pow(Math.Clamp(progress, 0, 1), power > 0 && !double.IsNaN(power) ? power : CurvePower);
        int target = (int)Math.Round(window.Start + (window.End - window.Start) * curved, MidpointRounding.AwayFromZero);
        return Math.Clamp(target, window.Start, window.End);
    }

    /// <summary>
    /// Version 2: lowest level any member of the trainer's team may take. The first window and the audited areas right after a
    /// boss keep the whole team at the window's start; any other team may reach <paramref name="gap"/> (at least 2) levels below
    /// it, never below the minimum.
    /// </summary>
    public int MemberFloor(int trainer, TrainerStoryWindow window, int gap, int minimumLevel = 1) =>
        Math.Clamp(Floors.Contains(trainer) || window.Kind == TrainerStoryWindowKind.First ? window.Start : window.Start - Math.Max(2, gap),
            Math.Max(1, Math.Min(minimumLevel, window.Start)), 100);

    /// <summary>
    /// Version 2 team levels: the ace (highest member) lands on <paramref name="target"/> and every other member keeps its distance
    /// below the ace; when the distances do not fit between <paramref name="floor"/> and the target they are compressed in
    /// proportion, so the members keep their order and no member falls under the floor.
    /// </summary>
    public static int[] DistributeTeam(IReadOnlyList<int> levels, int target, int floor)
    {
        if (levels.Count == 0)
            return [];
        target = Math.Clamp(target, 1, 100);
        floor = Math.Clamp(Math.Min(floor, target), 1, 100);
        int ace = levels.Max();
        int widest = ace - levels.Min();
        int room = target - floor;
        var result = new int[levels.Count];
        for (int i = 0; i < levels.Count; i++)
        {
            int below = ace - levels[i];
            if (widest > room)
                below = (int)Math.Round(below * room / (double)widest, MidpointRounding.AwayFromZero);
            result[i] = Math.Clamp(target - below, floor, 100);
        }
        return result;
    }
}
