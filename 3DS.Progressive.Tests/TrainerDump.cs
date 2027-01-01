using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using pk3DS.Core;
using pk3DS.Core.BDSP;
using pk3DS.Core.Maps;
using pk3DS.Core.Maps.Gen6;
using pk3DS.Core.Maps.Gen7;
using pk3DS.Core.NDS;
using pk3DS.Core.NX;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Services.Nds;
using ThreeDS.Progressive.Services.Switch;

/// <summary>
/// --trainer-dump: every trainer of a game (id, class, name, team species and levels) and the species names, read without modifying
/// the source. tools/story-chronology matches these teams with the WikiDex walkthrough to build the story chronology per game.
/// Sources: a 3DS extraction (romfs/a + exefs), a Nintendo DS ROM (.nds), a Sword/Shield extraction (romfs/bin) or a Brilliant
/// Diamond/Shining Pearl one, which also gives the map where each trainer stands.
/// </summary>
internal static class TrainerDump
{
    private sealed record Pokemon(int Species, int Level);
    private sealed record Trainer(int Id, string Class, string Name, IReadOnlyList<Pokemon> Team)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<string>? Maps { get; init; }
    }
    private sealed record Dump(string Game, IReadOnlyList<string> Species, IReadOnlyList<Trainer> Trainers)
    {
        /// <summary>English name of every map (location · internal name) and the doors between them.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyDictionary<string, string>? Places { get; init; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<int[]>? Links { get; init; }
    }

    /// <summary>Where the trainers of a dump stand: map of each one, names of the maps and doors.</summary>
    private sealed class Atlas
    {
        private readonly Dictionary<int, SortedSet<int>> _maps = [];
        private readonly SortedDictionary<int, string> _names = [];
        private readonly HashSet<(int, int)> _links = [];
        public void Name(int map, string name) => _names[map] = name;
        public void Stands(int trainer, int map) => (_maps.TryGetValue(trainer, out var at) ? at : _maps[trainer] = []).Add(map);
        public void Door(int from, int to) { if (from != to) _links.Add((from, to)); }
        public Dump On(Dump dump) => dump with
        {
            Trainers = [.. dump.Trainers.Select(t => _maps.TryGetValue(t.Id, out var at) ? t with { Maps = [.. at.Select(m => m.ToString(System.Globalization.CultureInfo.InvariantCulture))] } : t)],
            Places = _names.ToDictionary(p => p.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), p => p.Value), Links = [.. _links.Order().Select(l => new[] { l.Item1, l.Item2 })],
        };
    }

    internal static void Run(string source, string output)
    {
        var dump = source.EndsWith(".nds", StringComparison.OrdinalIgnoreCase) ? Nds(source)
            : BdspProject.LooksLike(source) ? Bdsp(source) : Directory.Exists(Path.Combine(source, "romfs", "bin", "trainer")) ? Switch(source) : ThreeDs(source);
        File.WriteAllText(output, JsonSerializer.Serialize(dump, new JsonSerializerOptions { WriteIndented = false }));
        Console.WriteLine($"Dumped {dump.Trainers.Count} trainers of {dump.Game} to {output}");
    }

    private static Dump Nds(string rom)
    {
        using var project = NdsProject.Open(rom, false);
        var trainers = project.Trainers().Select(t => new Trainer(t.Id, t.ClassName, t.Name, t.Team.Select(p => new Pokemon(p.Species, p.Level)).ToArray())).ToArray();
        var atlas = new Atlas();
        var events = project.Events.Data;
        foreach (var map in events.Maps)
        {
            atlas.Name(map.Id, map.Name + " · " + map.InternalName);
            foreach (var e in events.Events(map.Id))
                if (e.Kind == PlatinumEventKind.Warp)
                    atlas.Door(map.Id, e.Destination);
                else if (PlatinumTrainerVision.TrainerId(e.Script) - (events is Gen5ZoneEvents ? 1 : 0) is int id)   // Black and White number the script of a trainer from 0.
                    atlas.Stands(id, map.Id);
        }
        return atlas.On(new(project.Game, project.SpeciesNames.ToArray(), trainers));
    }

    // English names, as the walkthrough has them, and the zone number of each trainer of the maps.
    private static Dump Bdsp(string root)
    {
        var project = BdspProject.Open(root);
        var data = BdspData.Open(project);
        var tables = new BdspTables(project);
        Dictionary<string, string> Texts(string asset) => tables.Peek("Message/english", asset)["labelDataArray"].Items.GroupBy(l => l["labelName"].Text)
            .ToDictionary(g => g.Key, g => string.Concat(g.First()["wordDataArray"].Items.Select(w => w["str"].Text)));
        var (names, classes) = (Texts("english_dp_trainers_name"), Texts("english_dp_trainers_type"));
        var table = tables.Peek(BdspProject.Masterdatas, "TrainerTable");
        var maps = tables.Assets(BdspProject.Masterdatas).Where(a => a.StartsWith("PlaceData_", StringComparison.Ordinal)).Distinct()
            .SelectMany(a => tables.PeekCopies(BdspProject.Masterdatas, a)).SelectMany(t => t["Data"].Items).Where(o => o["TrainerID"].Int > 0)
            .GroupBy(o => o["TrainerID"].Int).ToDictionary(g => g.Key, g => g.Select(o => o["zoneID"].Int.ToString(System.Globalization.CultureInfo.InvariantCulture)).Distinct().Order(StringComparer.Ordinal).ToArray());
        var trainers = data.Trainers().Select(t => new Trainer(t.Id, classes.GetValueOrDefault(table["TrainerType"][table["TrainerData"][t.Id]["TypeID"].Int]["LabelTrType"].Text, ""),
            names.GetValueOrDefault(table["TrainerData"][t.Id]["NameLabel"].Text, ""), t.Team.Select(p => new Pokemon(p.Species, p.Level)).ToArray()) { Maps = maps.GetValueOrDefault(t.Id) }).ToArray();
        return new(project.Game.Name, data.SpeciesNames.ToArray(), trainers);
    }

    private static Dump Switch(string root)
    {
        // Teams straight from the extraction (read only); names through the project's text catalogs.
        var project = SwordShieldProject.Open(root);
        string folder = Path.Combine(root, "romfs", "bin", "trainer");
        var trainers = new List<Trainer>();
        foreach (string file in Directory.GetFiles(Path.Combine(folder, "trainer_poke"), "trainer_poke_*.bin").Order(StringComparer.Ordinal))
        {
            int id = int.Parse(Path.GetFileNameWithoutExtension(file)["trainer_poke_".Length..]);
            byte[] team = File.ReadAllBytes(file), header = File.ReadAllBytes(Path.Combine(folder, "trainer_data", $"trainer_data_{id:000}.bin"));
            var pokemon = Enumerable.Range(0, Math.Min(header[3], team.Length / 32))
                .Select(s => new Pokemon(BinaryPrimitives.ReadUInt16LittleEndian(team.AsSpan(s * 32 + 12)), BinaryPrimitives.ReadUInt16LittleEndian(team.AsSpan(s * 32 + 10)))).ToArray();
            trainers.Add(new(id, "", project.TrainerName(id), pokemon));
        }
        var atlas = new Atlas();
        var ids = SwordShieldMaps.Trainers(File.ReadAllBytes(Path.Combine(folder, "trainer_id_hash_table.tbl")));
        var zones = SwordShieldMaps.Zones(File.ReadAllBytes(Path.Combine(root, "romfs", "bin", "archive", "field", "resident", "placement.gfpak")));
        foreach (var zone in zones)
        {
            atlas.Name(zone.Entry, $"{project.Places?.Zone(zone.Area, zone.Zone)} · {zone.Area}.{zone.Zone}");
            foreach (var thing in zone.Things)
                if (thing.Kind == SwordShieldPlaced.Trainer && ids.TryGetValue(thing.Named, out int id))
                    atlas.Stands(id, zone.Entry);
        }
        return atlas.On(new(project.Identity.Game, Enumerable.Range(0, 899).Select(project.SpeciesName).ToArray(), trainers));
    }

    private static Dump ThreeDs(string root)
    {
        string romfs = Directory.GetDirectories(root).First(d => Path.GetFileName(d).Contains("rom", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(d, "a")));
        string exefs = Directory.GetDirectories(root).First(d => Path.GetFileName(d).Contains("exe", StringComparison.OrdinalIgnoreCase));
        int count = Directory.EnumerateFiles(Path.Combine(romfs, "a"), "*", SearchOption.AllDirectories).Count(f => Path.GetFileName(f).Length == 1);
        var config = new GameConfig(count);
        // Language 6 is Spanish (the species names WikiDex uses).
        config.Initialize(romfs, exefs, 6);
        var data = config.GetGARCData("trdata").Files;
        var poke = config.GetGARCData("trpoke").Files;
        string[] classes = config.GetText(TextName.TrainerClasses), names = config.GetText(TextName.TrainerNames), species = config.GetText(TextName.SpeciesNames);
        var trainers = new List<Trainer>();
        for (int id = 1; id < data.Length; id++)
        {
            IReadOnlyList<Pokemon> team;
            int classId;
            if (config.Generation == 7)
            {
                var t = new TrainerData7(data[id], poke[id]);
                classId = t.TrainerClass;
                team = t.Pokemon.Select(p => new Pokemon(p.Species, p.Level)).ToArray();
            }
            else
            {
                var t = new TrainerData6(data[id], poke[id], config.ORAS);
                classId = t.Class;
                team = t.Team.Select(p => new Pokemon(p.Species, p.Level)).ToArray();
            }
            trainers.Add(new(id, classId < classes.Length ? classes[classId] : "", id < names.Length ? names[id] : "", team));
        }
        // English place names, as the walkthrough has them.
        var english = new GameConfig(count);
        english.Initialize(romfs, exefs, 2);
        var atlas = new Atlas();
        if (config.Generation == 7)
        {
            var maps = Gen7MapBackend.FromConfig(english);
            foreach (var area in maps.Zones)
            {
                foreach (var e in maps.ZoneEvents(area.Id))
                {
                    string? Of(string name) => e.Properties.FirstOrDefault(p => p.Name == name)?.Value;
                    int local = int.Parse(Of("Zona local")!, System.Globalization.CultureInfo.InvariantCulture);
                    int zone = maps.ZoneTable.Values.Where(z => z.Area == area.Id).Select(z => z.Zone).Order().ElementAtOrDefault(local);
                    atlas.Name(zone, (maps.ZoneTable.TryGetValue(zone, out var info) ? info.Name : area.Name) + $" · area {area.Id}.{local}");
                    if (Of("Tipo") == "Entrenador")
                        atlas.Stands(int.Parse(Of("Script")!, System.Globalization.CultureInfo.InvariantCulture) - 1000, zone);
                    else if (e.Kind == MapEventKind.Warp && System.Text.RegularExpressions.Regex.Match(Of("Destino") ?? "", "zona (\\d+)") is { Success: true } to)
                        atlas.Door(zone, int.Parse(to.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
                }
            }
        }
        else
        {
            var maps = Gen6MapBackend.FromConfig(english);
            foreach (var zone in maps.Zones)
            {
                atlas.Name(zone.Id, zone.Name);
                foreach (var e in maps.ZoneEvents(zone.Id))
                {
                    int Of(string name) => int.TryParse(e.Properties.FirstOrDefault(p => p.Name == name)?.Value, out int v) ? v : -1;
                    if (e.Kind == MapEventKind.Warp)
                        atlas.Door(zone.Id, Of("Zona de destino"));
                    else if (e.Kind == MapEventKind.Npc && Of("Script") is >= 3000 and < 5000 and var script)
                        atlas.Stands(script - 3000, zone.Id);
                }
            }
        }
        return atlas.On(new(config.Version.ToString(), species, trainers));
    }
}
