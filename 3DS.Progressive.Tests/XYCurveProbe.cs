using System.IO;
using pk3DS.Core;
using pk3DS.Core.Randomizers;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Models;

/// <summary>
/// --xy-curve-probe: X/Y trainer curve on real extractions, in memory (nothing written). For several Trainer Level Caps
/// configurations it checks that the chronology stays active even when the bosses were already re-levelled, every
/// placed regular trainer lands between the cap of the boss just beaten and the next one, audited areas keep their whole
/// team at the window's start, no scaled Pokémon is below level 5 and postgame trainers keep their levels.
/// </summary>
internal static class XYCurveProbe
{
    private static readonly int[][] Milestones = [[6], [76], [21], [22], [23], [24], [25], [26], [187, 269, 270, 271], [276]];
    internal static readonly (string Name, int[] Caps)[] Configurations =
    [
        ("propietario", [16, 30, 37, 45, 47, 52, 65, 78, 82, 85]),
        ("originales", [12, 25, 32, 34, 37, 42, 48, 59, 65, 68]),
        ("bajos", [10, 18, 24, 28, 31, 35, 40, 46, 52, 55]),
        ("altos", [20, 34, 42, 50, 55, 60, 70, 80, 88, 92]),
    ];

    internal static void Run(IReadOnlyList<string> sources, Action<bool, string> check)
    {
        var story = TrainerStoryProfile.Load("XY")!;
        foreach (string source in sources)
        {
            string romfs = Directory.GetDirectories(source).First(d => Path.GetFileName(d).Contains("rom", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(d, "a")));
            string exefs = Directory.GetDirectories(source).First(d => Path.GetFileName(d).Contains("exe", StringComparison.OrdinalIgnoreCase));
            var config = new GameConfig(Directory.EnumerateFiles(Path.Combine(romfs, "a"), "*", SearchOption.AllDirectories).Count(f => Path.GetFileName(f).Length == 1));
            config.Initialize(romfs, exefs, 2);
            check(config.XY, "XY extraction: " + source);
            byte[][] headers = config.GetGARCData("trdata").Files, teams = config.GetGARCData("trpoke").Files;
            var original = Levels(config, headers, teams);
            int? Ace(int id) => original.TryGetValue(id, out var l) && l.Length > 0 ? l.Max() : null;
            bool vanilla = story.Matches(Ace);
            bool layout = story.MatchesLayout(headers.Length, TrainerStoryProfile.LayoutCount("XY")!.Value, id => id > 0 && id < teams.Length && teams[id].Length > 0);
            check(layout, $"XY layout recognized ({Path.GetFileName(source)}; bosses {(vanilla ? "original" : "re-levelled")})");
            foreach (var (name, caps) in Configurations)
            {
                var host = new ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerLogicHost(config, headers, teams);
                var values = EditorValues.Flatten(host.Options()).ToDictionary(p => p.Key, p => p.Value);
                foreach (var (k, v) in new[] { ("CHK_RandomPKM", 0), ("CHK_Level", 0), ("CHK_LevelCaps", 1), ("GlobalCaps.ApplyPrevious", 1), ("GlobalCaps.Story", 1), ("GlobalCaps.StoryVersion", 1), ("GlobalCaps.PreviousGap", 2) })
                    if (values.ContainsKey(k)) values[k] = v;
                // Non-milestone rules in "Ace" (0), as in the owner's recipe: they follow the chronology.
                foreach (string k in values.Keys.Where(k => k.StartsWith("Rule.", StringComparison.Ordinal) && k.EndsWith(".LevelCap", StringComparison.Ordinal)).ToArray()) values[k] = 0;
                for (int m = 0; m < Milestones.Length; m++)
                    foreach (int id in Milestones[m])
                    {
                        // A complete per-trainer rule (the host reads every field of a Rule.N.* group).
                        values[$"Rule.{id}.CapUse"] = 1; values[$"Rule.{id}.LevelCap"] = caps[m]; values[$"Rule.{id}.Nerf"] = 0; values[$"Rule.{id}.Mega"] = 0;
                        values[$"Rule.{id}.MoveUse"] = 0; values[$"Rule.{id}.Status"] = 1; values[$"Rule.{id}.EV"] = -1;
                    }
                var (h2, t2) = host.Run(values, 12345);
                var scaled = Levels(config, h2, t2);
                string tag = $"{Path.GetFileName(source)} · {name}";
                var regular = story.Points.Where(p => p.Value.Stage < story.Stages.Count && !story.IsMilestone(p.Key) && scaled.ContainsKey(p.Key)).ToArray();
                var outside = regular.Where(p => scaled[p.Key].Max() >= caps[p.Value.Stage] || p.Value.Stage > 0 && scaled[p.Key].Max() < caps[p.Value.Stage - 1]).ToArray();
                foreach (var p in outside.Take(5)) Console.WriteLine($"  fuera #{p.Key} ventana {p.Value.Stage}: {string.Join("/", scaled[p.Key])} (caps {(p.Value.Stage > 0 ? caps[p.Value.Stage - 1] : 0)}..{caps[p.Value.Stage]})");
                check(outside.Length == 0, $"{tag}: every placed trainer between the previous boss cap and the next ({regular.Length})");
                var low = scaled.Where(p => story.Points.TryGetValue(p.Key, out var at) && at.Stage < story.Stages.Count && p.Value.Any(l => l < 5)).ToArray();
                foreach (var p in low.Take(5)) Console.WriteLine($"  bajo 5 #{p.Key}: {string.Join("/", p.Value)}");
                check(low.Length == 0, $"{tag}: no scaled Pokémon below level 5");
                var floors = story.Floors.Where(id => scaled.ContainsKey(id) && story.Points[id].Stage > 0 && scaled[id].Min() < caps[story.Points[id].Stage - 1]).ToArray();
                check(floors.Length == 0, $"{tag}: audited areas keep the whole team at the previous boss cap ({story.Floors.Count})");
                bool postgame = story.Points.Where(p => p.Value.Stage == story.Stages.Count && original.ContainsKey(p.Key)).All(p => scaled[p.Key].SequenceEqual(original[p.Key]));
                check(postgame, $"{tag}: postgame trainers keep their levels");
                bool bosses = Milestones.Select((ids, m) => ids.All(id => scaled[id].Max() == caps[m])).All(v => v);
                check(bosses, $"{tag}: bosses take their configured caps");
                // Known cases from the playthrough.
                (int Id, int Window)[] known = [(151, 3), (248, 5), (403, 6), (344, 7), (536, 8), (341, 8), (593, 8)];
                check(known.All(k => story.Points[k.Id].Stage == k.Window && scaled[k.Id].Max() >= caps[k.Window - 1] && scaled[k.Id].Max() < caps[k.Window]),
                    $"{tag}: Elisa, Janelle, Molly y Mila, Amapola 2, Esmeralda and the Victory Road rival land after their previous boss");
                bool relative = regular.Where(p => !story.Floors.Contains(p.Key) && original[p.Key].Length > 1 && original[p.Key].Min() + (scaled[p.Key].Max() - original[p.Key].Max()) >= 5)
                    .All(p => original[p.Key].Zip(scaled[p.Key]).All(z => z.Second - z.First == scaled[p.Key].Max() - original[p.Key].Max()));
                check(relative, $"{tag}: relative differences inside teams are kept where no floor applies");
            }
        }
    }

    private static Dictionary<int, int[]> Levels(GameConfig config, byte[][] h, byte[][] t) =>
        Enumerable.Range(1, h.Length - 1).Where(i => t[i].Length > 0).ToDictionary(i => i, i => new TrainerData6(h[i], t[i], config.ORAS).Team.Select(p => (int)p.Level).ToArray());
}
