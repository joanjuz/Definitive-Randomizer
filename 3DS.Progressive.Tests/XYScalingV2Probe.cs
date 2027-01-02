using System.IO;
using System.Text;
using pk3DS.Core;
using pk3DS.Core.Randomizers;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Models;

/// <summary>
/// --xy-scaling-report &lt;salida&gt; &lt;extracción…&gt;: Trainer Scaling V2 on real X/Y trainer tables, in memory (nothing is written to
/// the sources). For representative Trainer Level Caps configurations it runs the real engine with the previous scaling (version
/// 1) and the new one (version 2) and checks, for version 2: every placed regular trainer inside its window and below its next
/// boss, in story order, its team above its member floor, bosses on their caps, postgame untouched, no member under 5, the same
/// levels on an already randomized project, and the known cases. It writes one CSV per source and configuration (original,
/// version 1, version 2 and version 2 without the minimum of 5) that tools/story-chronology/xy_report.py summarizes.
/// </summary>
internal static class XYScalingV2Probe
{
    private static readonly int[][] Milestones = [[6], [76], [21], [22], [23], [24], [25], [26], [187, 269, 270, 271], [276]];
    internal static readonly (string Name, int[] Caps)[] Configurations =
    [
        ("propietario", [16, 30, 37, 45, 47, 52, 65, 78, 82, 85]),
        ("originales", [12, 25, 32, 34, 37, 42, 48, 59, 65, 68]),
        ("bajos", [10, 18, 24, 28, 31, 35, 40, 46, 52, 55]),
        ("altos", [20, 34, 42, 50, 55, 60, 70, 80, 88, 92]),
        // Equal, consecutive and decreasing caps: windows without room must stay explicit.
        ("iguales-decrecientes", [15, 25, 25, 24, 30, 31, 40, 38, 50, 55]),
    ];
    private const int Minimum = 5, Gap = 2;

    internal static void Run(string output, IReadOnlyList<string> sources, Action<bool, string> check)
    {
        Directory.CreateDirectory(output);
        var story = TrainerStoryProfile.Load("XY.v2")!;
        int post = story.Stages.Count;
        var bySource = new Dictionary<string, Dictionary<string, Dictionary<int, int[]>>>();
        foreach (string source in sources)
        {
            string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(source));
            string romfs = Directory.GetDirectories(source).First(d => Path.GetFileName(d).Contains("rom", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(d, "a")));
            string exefs = Directory.GetDirectories(source).First(d => Path.GetFileName(d).Contains("exe", StringComparison.OrdinalIgnoreCase));
            var config = new GameConfig(Directory.EnumerateFiles(Path.Combine(romfs, "a"), "*", SearchOption.AllDirectories).Count(f => Path.GetFileName(f).Length == 1));
            config.Initialize(romfs, exefs, 2);
            check(config.XY, "XY extraction: " + name);
            byte[][] headers = config.GetGARCData("trdata").Files, teams = config.GetGARCData("trpoke").Files;
            var current = Levels(config, headers, teams);
            check(story.MatchesLayout(headers.Length, TrainerStoryProfile.LayoutCount("XY")!.Value, id => id > 0 && id < teams.Length && teams[id].Length > 0),
                $"ScalingV2 layout recognized ({name})");
            bySource[name] = [];
            // New settings use the latest version; a template captured before it existed (no version) replays version 1.
            var fresh = new ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerLogicHost(config, headers, teams);
            int Version(ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerLogicHost h) => EditorValues.Flatten(h.Options()).First(p => p.Key == "GlobalCaps.StoryVersion").Value;
            var older = System.Text.Json.Nodes.JsonNode.Parse(fresh.Capture(EditorValues.Flatten(fresh.Options()).ToDictionary(p => p.Key, p => p.Value)))!;
            older["LevelCaps"]!.AsObject().Remove("StoryScalingVersion");
            var replay = new ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerLogicHost(config, headers, teams);
            replay.Restore(older.ToJsonString());
            check(Version(new(config, headers, teams)) == 3 && Version(replay) == 1, $"ScalingV2 new settings use version 3; templates without a version replay version 1 ({name})");
            foreach (var (configName, caps) in Configurations)
            {
                var v1 = Run(config, headers, teams, caps, 1);
                var v2 = Run(config, headers, teams, caps, 2);
                bySource[name][configName] = v2;
                // Version 3 only moves Terminus Cave, open from Route 18: the rest of the game is the one of version 2.
                var v3 = Run(config, headers, teams, caps, 3);
                int[] cave = [370, 371, 376, 377, 378, 400, 401, 420, 421, 425];
                check(v2.All(p => cave.Contains(p.Key) || System.Text.Json.JsonSerializer.Serialize(p.Value) == System.Text.Json.JsonSerializer.Serialize(v3[p.Key])), $"ScalingV3 only Terminus Cave changes ({name} · {configName})");
                string tag = $"{name} · {configName}";
                int? Configured(IReadOnlyList<int> m) => caps[Array.FindIndex(Milestones, g => g.SequenceEqual(m))];
                var regular = story.Points.Where(p => p.Value.Stage < post && !story.IsMilestone(p.Key) && v2.ContainsKey(p.Key)).ToArray();
                var outside = regular.Where(p => !story.Optional.Contains(p.Key) && story.Window(p.Value.Stage, Configured, Gap, Minimum) is var w
                    && (v2[p.Key].Max() < w.Start || v2[p.Key].Max() > w.End || v2[p.Key].Max() >= Math.Max(caps[p.Value.Stage], Minimum + 1))).ToArray();
                foreach (var p in outside.Take(5)) Console.WriteLine($"  fuera #{p.Key} ventana {p.Value.Stage}: {string.Join("/", v2[p.Key])}");
                check(outside.Length == 0, $"{tag}: every placed trainer inside its window and below its next boss ({regular.Length})");
                var underFloor = regular.Where(p => v2[p.Key].Min() < story.MemberFloor(p.Key, story.Window(p.Value.Stage, Configured, Gap, Minimum), Gap, Minimum)).ToArray();
                foreach (var p in underFloor.Take(5)) Console.WriteLine($"  bajo el suelo #{p.Key}: {string.Join("/", v2[p.Key])}");
                check(underFloor.Length == 0, $"{tag}: every team above its member floor (previous cap − max(2, separación); audited areas at the previous cap)");
                bool ordered = regular.Where(p => !story.Optional.Contains(p.Key)).GroupBy(p => p.Value.Stage)
                    .All(g => g.OrderBy(p => p.Value.Order).Select(p => v2[p.Key].Max()).ToArray() is var o && o.Zip(o.Skip(1)).All(z => z.First <= z.Second));
                check(ordered, $"{tag}: aces follow the story order inside every window");
                check(Milestones.Select((ids, m) => ids.All(id => v2[id].Max() == caps[m])).All(v => v), $"{tag}: bosses take their configured caps");
                check(story.Points.Where(p => p.Value.Stage == post && current.ContainsKey(p.Key)).All(p => v2[p.Key].SequenceEqual(current[p.Key])), $"{tag}: postgame trainers keep their levels");
                check(v2.Where(p => story.Points.TryGetValue(p.Key, out var at) && at.Stage < post).All(p => p.Value.All(l => l >= Minimum)), $"{tag}: no scaled Pokémon below level 5");
                (int Id, int Window)[] known = [(151, 3), (248, 5), (403, 6), (344, 7), (536, 8), (341, 8), (593, 8), (46, 0), (65, 7), (98, 3)];
                check(known.All(k => story.Points[k.Id].Stage == k.Window && v2[k.Id].Max() >= (k.Window > 0 ? Math.Min(caps[k.Window - 1], caps[k.Window] - 1) - Gap : Minimum) && v2[k.Id].Max() < Math.Max(caps[k.Window], Minimum + 1)),
                    $"{tag}: known cases (Elisa, Janelle, Molly y Mila, Amapola 2, Esmeralda, rival de Calle Victoria, Ruta 22, Bahía Azul) in their windows");
                Write(Path.Combine(output, $"{name}-{configName}.csv"), story, current, v1, v2, caps);
            }
        }
        // An already randomized project with the original roster gets the same version 2 levels as the original game.
        if (bySource.Count > 1)
        {
            var names = bySource.Keys.ToArray();
            foreach (var (configName, _) in Configurations)
            {
                var a = bySource[names[0]][configName];
                foreach (string other in names.Skip(1))
                {
                    var b = bySource[other][configName];
                    var differ = story.Points.Where(p => p.Value.Stage < post && !story.IsMilestone(p.Key) && a.ContainsKey(p.Key) && b.ContainsKey(p.Key)
                        && a[p.Key].Length == b[p.Key].Length && !a[p.Key].SequenceEqual(b[p.Key])).Select(p => p.Key).ToArray();
                    foreach (int id in differ.Take(5)) Console.WriteLine($"  distinto #{id}: {string.Join("/", a[id])} ≠ {string.Join("/", b[id])}");
                    check(differ.Length == 0, $"{names[0]} = {other} · {configName}: same version 2 levels on an already randomized project");
                }
            }
        }
    }

    /// <summary>
    /// --xy-scaling-persistence-probe &lt;extracción&gt;: the effective scaling parameters survive a captured trainer template (the
    /// JSON that history, Global Template, profiles and Batch carry): curve 2.40 and separation 3 replay the same levels and differ
    /// from 1.60; a template without curve or version replays 1.60 and version 1; caps below the minimum of 5 stay explicit.
    /// In memory; the source is not written.
    /// </summary>
    internal static void RunPersistence(string source, Action<bool, string> check)
    {
        string romfs = Directory.GetDirectories(source).First(d => Path.GetFileName(d).Contains("rom", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(d, "a")));
        string exefs = Directory.GetDirectories(source).First(d => Path.GetFileName(d).Contains("exe", StringComparison.OrdinalIgnoreCase));
        var config = new GameConfig(Directory.EnumerateFiles(Path.Combine(romfs, "a"), "*", SearchOption.AllDirectories).Count(f => Path.GetFileName(f).Length == 1));
        config.Initialize(romfs, exefs, 2);
        byte[][] headers = config.GetGARCData("trdata").Files, teams = config.GetGARCData("trpoke").Files;
        int[] caps = Configurations[0].Caps;
        Dictionary<string, int> Values(ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerLogicHost host, int version, int curve, int gap, int[] c)
        {
            var values = EditorValues.Flatten(host.Options()).ToDictionary(p => p.Key, p => p.Value);
            foreach (var (k, v) in new[] { ("CHK_RandomPKM", 0), ("CHK_Level", 0), ("CHK_LevelCaps", 1), ("GlobalCaps.ApplyPrevious", 1), ("GlobalCaps.Story", 1),
                         ("GlobalCaps.StoryVersion", version), ("GlobalCaps.CurvePower", curve), ("GlobalCaps.PreviousGap", gap) })
                values[k] = v;
            foreach (string k in values.Keys.Where(k => k.StartsWith("Rule.", StringComparison.Ordinal) && k.EndsWith(".LevelCap", StringComparison.Ordinal)).ToArray()) values[k] = 0;
            for (int m = 0; m < Milestones.Length; m++)
                foreach (int id in Milestones[m])
                {
                    values[$"Rule.{id}.CapUse"] = 1; values[$"Rule.{id}.LevelCap"] = c[m]; values[$"Rule.{id}.Nerf"] = 0; values[$"Rule.{id}.Mega"] = 0;
                    values[$"Rule.{id}.MoveUse"] = 0; values[$"Rule.{id}.Status"] = 1; values[$"Rule.{id}.EV"] = -1;
                }
            return values;
        }
        ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerLogicHost Host() => new(config, headers, teams);
        Dictionary<int, int[]> Levels2((byte[][] H, byte[][] T) r) => Levels(config, r.H, r.T);
        bool Same(Dictionary<int, int[]> a, Dictionary<int, int[]> b) => a.Count == b.Count && a.All(p => b[p.Key].SequenceEqual(p.Value));

        // Curve 2.40 and separation 3: captured, restored in a new session and replayed from the template alone.
        var first = Host();
        var direct = Levels2(first.Run(Values(first, 2, 240, 3, caps), 7));
        string json = first.Capture(Values(first, 2, 240, 3, caps));
        var restored = Host();
        restored.Restore(json);
        var options = EditorValues.Flatten(restored.Options()).ToDictionary(p => p.Key, p => p.Value);
        check(options["GlobalCaps.CurvePower"] == 240 && options["GlobalCaps.PreviousGap"] == 3 && options["GlobalCaps.StoryVersion"] == 2,
            "ScalingV2 the captured template keeps curve 2.40, separation 3 and version 2");
        var replayed = Levels2(restored.Run(options, 7));
        var standard = Levels2(Host().Run(Values(Host(), 2, 160, 3, caps), 7));
        check(Same(direct, replayed) && !Same(direct, standard), "ScalingV2 curve 2.40 replays the same levels from the template and differs from 1.60");

        // A template captured before curve and version were saved replays 1.60 and version 1.
        var node = System.Text.Json.Nodes.JsonNode.Parse(json)!;
        node["LevelCaps"]!.AsObject().Remove("CurvePower");
        node["LevelCaps"]!.AsObject().Remove("StoryScalingVersion");
        var older = Host();
        older.Restore(node.ToJsonString());
        var oldOptions = EditorValues.Flatten(older.Options()).ToDictionary(p => p.Key, p => p.Value);
        check(oldOptions["GlobalCaps.CurvePower"] == 160 && oldOptions["GlobalCaps.StoryVersion"] == 1, "ScalingV2 a template without curve or version shows 1.60 and version 1");
        check(Same(Levels2(older.Run(oldOptions, 7)), Levels2(Host().Run(Values(Host(), 1, 160, 3, caps), 7))), "ScalingV2 a template without curve or version replays the historical scaling");

        // Exceptionally low caps: bosses keep their explicit cap (even under 5) and every other placed trainer stays below its boss.
        int[] low = [3, 4, 4, 6, 6, 5, 8, 10, 12, 14];
        var lowLevels = Levels2(Host().Run(Values(Host(), 2, 160, 2, low), 7));
        var story = TrainerStoryProfile.Load("XY.v2")!;
        bool bosses = Milestones.Select((ids, m) => ids.All(id => lowLevels[id].Max() == low[m])).All(v => v);
        var above = story.Points.Where(p => p.Value.Stage < story.Stages.Count && !story.IsMilestone(p.Key) && !story.Optional.Contains(p.Key) && lowLevels.ContainsKey(p.Key)
            && lowLevels[p.Key].Max() >= Math.Max(2, low[p.Value.Stage])).ToArray();
        foreach (var p in above.Take(5)) Console.WriteLine($"  no por debajo #{p.Key} ventana {p.Value.Stage}: {string.Join("/", lowLevels[p.Key])}");
        check(bosses && above.Length == 0 && lowLevels.Values.All(l => l.All(x => x >= 1)), "ScalingV2 caps under 5: bosses on their cap and trainers below their boss");
    }

    private static Dictionary<int, int[]> Run(GameConfig config, byte[][] headers, byte[][] teams, int[] caps, int version)
    {
        var host = new ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerLogicHost(config, headers, teams);
        var values = EditorValues.Flatten(host.Options()).ToDictionary(p => p.Key, p => p.Value);
        foreach (var (k, v) in new[] { ("CHK_RandomPKM", 0), ("CHK_Level", 0), ("CHK_LevelCaps", 1), ("GlobalCaps.ApplyPrevious", 1), ("GlobalCaps.Story", 1), ("GlobalCaps.StoryVersion", version), ("GlobalCaps.PreviousGap", Gap) })
            if (values.ContainsKey(k)) values[k] = v;
        if (!values.ContainsKey("GlobalCaps.StoryVersion"))
            throw new InvalidOperationException("La opción de versión del escalado no aparece en X/Y.");
        // Non-milestone rules in "Ace" (0), as in the owner's recipe: they follow the chronology.
        foreach (string k in values.Keys.Where(k => k.StartsWith("Rule.", StringComparison.Ordinal) && k.EndsWith(".LevelCap", StringComparison.Ordinal)).ToArray()) values[k] = 0;
        for (int m = 0; m < Milestones.Length; m++)
            foreach (int id in Milestones[m])
            {
                values[$"Rule.{id}.CapUse"] = 1; values[$"Rule.{id}.LevelCap"] = caps[m]; values[$"Rule.{id}.Nerf"] = 0; values[$"Rule.{id}.Mega"] = 0;
                values[$"Rule.{id}.MoveUse"] = 0; values[$"Rule.{id}.Status"] = 1; values[$"Rule.{id}.EV"] = -1;
            }
        var (h, t) = host.Run(values, 12345);
        return Levels(config, h, t);
    }

    /// <summary>Version 2 levels computed without the X/Y minimum of 5, to show whether the design needs that protection.</summary>
    private static int[]? WithoutMinimum(TrainerStoryProfile story, int id, int[] caps, int[] current)
    {
        if (!story.Points.TryGetValue(id, out var point) || point.Stage >= story.Stages.Count || story.IsMilestone(id))
            return null;
        int? Configured(IReadOnlyList<int> m) => caps[Array.FindIndex(Milestones, g => g.SequenceEqual(m))];
        if (story.TargetV2(id, Configured, Gap, out var window, 1) is not int target)
            return null;
        int[] spread = story.OriginalTeam(id) is { } o && o.Length == current.Length ? o : current;
        return TrainerStoryProfile.DistributeTeam(spread, target, story.MemberFloor(id, window, Gap, 1));
    }

    private static void Write(string path, TrainerStoryProfile story, Dictionary<int, int[]> current, Dictionary<int, int[]> v1, Dictionary<int, int[]> v2, int[] caps)
    {
        int post = story.Stages.Count;
        int? Configured(IReadOnlyList<int> m) => caps[Array.FindIndex(Milestones, g => g.SequenceEqual(m))];
        var sb = new StringBuilder("id,etapa,ventana,tipo_ventana,original,v1,v2,v2_sin_minimo,motivo\n");
        foreach (int id in current.Keys.Order())
        {
            string L(int[] l) => string.Join("/", l);
            story.Points.TryGetValue(id, out var point);
            string stage = point is null ? "" : point.Stage.ToString();
            string window = "", kind = "", reason;
            if (point is null) reason = "sin cronología (no se escala)";
            else if (point.Stage >= post) reason = "postgame (sin escalar)";
            else
            {
                var w = story.Window(point.Stage, Configured, Gap, Minimum);
                window = $"{w.Start}-{w.End}";
                kind = w.Kind.ToString();
                var reasons = new List<string>();
                if (story.IsMilestone(id)) reasons.Add("jefe: cap configurado");
                if (story.Optional.Contains(id)) reasons.Add("opcional (Château)");
                if (story.Floors.Contains(id)) reasons.Add("suelo auditado");
                if (w.Kind is TrainerStoryWindowKind.Equal or TrainerStoryWindowKind.Decreasing or TrainerStoryWindowKind.Narrow) reasons.Add("ventana sin margen: " + w.Kind);
                var free = WithoutMinimum(story, id, caps, current[id]);
                if (free is not null && free.Min() < Minimum) reasons.Add("mínimo 5 aplicado");
                if (!story.IsMilestone(id) && story.OriginalTeam(id) is { } o && o.Length > 1 && v2[id].Length == o.Length
                    && v2[id].Max() - v2[id].Min() < o.Max() - o.Min()) reasons.Add("dispersión comprimida");
                if (!story.Points[id].FromWalkthrough) reasons.Add("ubicación solo por nivel/WikiDex");
                reason = string.Join("; ", reasons);
            }
            var noMin = WithoutMinimum(story, id, caps, current[id]);
            sb.Append($"{id},{stage},{window},{kind},{L(current[id])},{L(v1[id])},{L(v2[id])},{(noMin is null ? "" : L(noMin))},\"{reason}\"\n");
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    private static Dictionary<int, int[]> Levels(GameConfig config, byte[][] h, byte[][] t) =>
        Enumerable.Range(1, h.Length - 1).Where(i => t[i].Length > 0).ToDictionary(i => i, i => new TrainerData6(h[i], t[i], config.ORAS).Team.Select(p => (int)p.Level).ToArray());
}
