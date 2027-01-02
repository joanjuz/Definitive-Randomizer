using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core.NDS;

namespace ThreeDS.Progressive.Services.Nds;

internal sealed partial class NdsProject
{
    /// <summary>
    /// The clean game with the tables and code of a romhack over it, only to read them: every editor finds its data where the clean game has
    /// it. Code is taken only while it keeps its size and nearly all its bytes, so nothing in it has moved; <paramref name="refused"/> says
    /// which sections keep the clean values for that reason. Neither ROM changes, and this project is never exported.
    /// </summary>
    /// <param name="anyBase">Only the tests: their games are not the original ones.</param>
    internal static NdsProject OpenOver(string clean, string hack, out IReadOnlyDictionary<NdsSection, string> refused, out IReadOnlyDictionary<NdsSection, string> notes, bool anyBase = false)
    {
        var project = Open(clean, anyBase);
        try
        {
            using var rom = NdsRom.Open(hack);
            if (NdsIdentity.Identify(rom).Profile != project.Identity.Profile)
                throw new InvalidDataException("La ROM no es de " + project.Game + ".");
            var out1 = new Dictionary<NdsSection, string>();
            var said = new Dictionary<NdsSection, string>();
            bool g4 = project._gen4 is not null;
            foreach (var (key, (path, _)) in g4 ? project._gen4!.Profile.Files : project._gen5!.Profile.Files)
                try { project._files[path] = Narc.Read(rom.ReadFile(path), romhack: true).Write(); }
                // A table the base does not have either is already marked as unavailable.
                catch (FileNotFoundException) when (Gen5Feature.OptionalTables.TryGetValue(key, out string? feature) && project.Unavailable.ContainsKey(feature)) { }
                catch (Exception e) when (e is FileNotFoundException or InvalidDataException) { throw new InvalidDataException($"No se puede leer {path} ({key}) de la ROM: {e.Message}"); }
            // Values are compared by their place, so a facility with another number of Pokémon or longer teams stays as in the clean game.
            foreach (var facility in NdsFacility.Of(project.GameCode))
                foreach (string path in new[] { facility.Trainers, facility.Pokemon })
                    try
                    {
                        byte[] table = rom.ReadFile(path), original = g4 ? project._gen4!.ReadRawFile(path) : project._gen5!.ReadRawFile(path);
                        if (!Narc.Read(table).Files.Select(x => x.Length).SequenceEqual(Narc.Read(original).Files.Select(x => x.Length)))
                            throw new InvalidDataException("otro formato");
                        project._files[path] = table;
                    }
                    catch (Exception e) when (e is FileNotFoundException or InvalidDataException) { out1.TryAdd(NdsSection.Facilities, "la ROM guarda de otra forma " + facility.Name); }
            // New trainers belong to scripts a profile does not carry, and tools leave them in other formats: only the ones of the game are read.
            int added = 0;
            foreach (string key in new[] { Gen5Profile.TrainerData, Gen5Profile.TrainerPokemon })
            {
                string path = project.TablePaths[key];
                // Boundless Black 2 has more teams than trainers: each table is measured against its own.
                var data = project._gen4 is not null ? project._gen4.CopyNarc(key) : project._gen5!.CopyNarc(key);
                var table = Narc.Read(project._files[path]);
                added = Math.Max(added, table.Files.Count - data.Files.Count);
                if (table.Files.Count > data.Files.Count) { table.Files.RemoveRange(data.Files.Count, table.Files.Count - data.Files.Count); project._files[path] = table.Write(); }
            }
            if (added > 0) said[NdsSection.Trainers] = added + " entrenadores nuevos: los usan mapas que el perfil no lleva.";
            // The game knows how many items each shop of the sequels has.
            if (project._gen5 is { Profile.ShopOverlay: < 0 } sequel)
            {
                string path = project.TablePaths[Gen5Profile.ShopItems];
                Narc wanted = Narc.Read(project._files[path]), original = sequel.CopyNarc(Gen5Profile.ShopItems);
                int more = 0;
                for (int i = 0; i < Math.Min(wanted.Files.Count, original.Files.Count); i++)
                {
                    int length = original.Files[i].Length;
                    if (wanted.Files[i].Length == length) continue;
                    more++;
                    wanted.Files[i] = wanted.Files[i].Length > length ? wanted.Files[i][..length] : original.Files[i];
                }
                if (more > 0) { project._files[path] = wanted.Write(); said[NdsSection.Shops] = more + " tiendas venden otra cantidad de objetos: solo se repiten los que caben en la tienda original."; }
            }
            void Refuse(string why, params NdsSection[] sections) { foreach (var s in sections) out1.TryAdd(s, why); }
            static bool Near(byte[] a, byte[] b) { if (a.Length != b.Length) return false; int n = 0; for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) n++; return n <= Math.Max(4096, a.Length / 10); }
            void Overlay(int id, params NdsSection[] sections)
            {
                if (id < 0) return;
                try
                {
                    byte[] code = rom.ReadOverlay(id);
                    if (Near(code, g4 ? project._gen4!.ReadOverlay(id) : project._gen5!.ReadOverlay(id))) { project._overlays[id] = code; return; }
                }
                catch (InvalidDataException) { }
                Refuse("la ROM reorganiza el código del juego que los contiene", sections);
            }
            if (g4)
            {
                var p = project._gen4!.Profile;
                bool hgss = p.Kind == Gen4Kind.HeartGoldSoulSilver;
                Overlay(p.StarterOverlay, NdsSection.Starters);
                Overlay(p.FieldOverlay, hgss ? [NdsSection.Tutors] : [NdsSection.EggMoves, NdsSection.Tutors]);
                byte[]? arm9 = null;
                try { arm9 = rom.ReadArm9(); if (!Near(arm9, project._gen4!.Arm9())) arm9 = null; } catch (InvalidDataException) { arm9 = null; }
                if (arm9 is not null) project._arm9 = arm9;
                else Refuse("la ROM reorganiza el código del juego que los contiene", hgss ? [NdsSection.Shops, NdsSection.MoveLists, NdsSection.Starters] : [NdsSection.Shops, NdsSection.MoveLists]);
                if (p.TutorCompatFile is { } compat)
                    try { project._files[compat] = rom.ReadFile(compat); } catch (FileNotFoundException) { Refuse("falta " + compat, NdsSection.Tutors); }
            }
            else
            {
                var p = project._gen5!.Profile;
                Overlay(p.StarterCryOverlay, NdsSection.Starters);
                Overlay(p.FieldOverlay, NdsSection.Tutors);
                if (p.ShopOverlay >= 0 && p.ShopOverlay != p.FieldOverlay) Overlay(p.ShopOverlay, NdsSection.Shops);
                else if (p.ShopOverlay >= 0 && !project._overlays.ContainsKey(p.ShopOverlay)) Refuse("la ROM reorganiza el código del juego que los contiene", NdsSection.Shops);
            }
            project.Revision++;
            refused = out1;
            notes = said;
            return project;
        }
        catch { project.Dispose(); throw; }
    }

    /// <summary>Copy of a table as the project has it now.</summary>
    internal Narc Table(string key) => _gen4 is not null ? Gen4View.CopyNarc(key) : Gen5View.CopyNarc(key);
    /// <summary>ROM paths of the tables the profile knows, by key.</summary>
    private bool Reads(string key) => key != Gen5Profile.ItemData || !Unavailable.ContainsKey(Gen5Feature.Prices);
    internal IReadOnlyDictionary<string, string> TablePaths => _gen4 is not null ? _gen4.Profile.Files.Where(p => Reads(p.Key)).ToDictionary(p => p.Key, p => p.Value.Path) : _gen5!.Profile.Files.Where(p => Reads(p.Key)).ToDictionary(p => p.Key, p => p.Value.Path);
    internal bool HasTable(string key) => TablePaths.ContainsKey(key);
    /// <summary>Bytes of one member of a trainer's team, by the trainer's flags (own moves, items).</summary>
    internal int TeamMemberSize(int flags) => _gen4 is not null ? _gen4.TeamEntrySize(flags) : 8 + ((flags & 2) != 0 ? 2 : 0) + ((flags & 1) != 0 ? 8 : 0);
    internal string? ReadStarterProblem() => _gen4 is not null ? Gen4Randomizer.StartersProblem(Gen4View) : Gen5Randomizer.StartersProblem(Gen5View);

    /// <summary>Starters of the sequels and Black/White as a romhack left them, wherever its scripts have them now; null when they are not found.</summary>
    internal IReadOnlyList<int>? FindStarters(NdsProject clean)
    {
        if (_gen5 is null) { try { return Gen4View.Starters(); } catch (InvalidDataException) { return null; } }
        var (before, now) = (clean.Table(Gen5Profile.Scripts), Table(Gen5Profile.Scripts));
        var found = _gen5.Profile.StarterOffsets.Select(p => NdsScriptLocator.Species(before, now, p, MaxSpecies, out _)).ToArray();
        return found.All(s => s > 0) ? found : null;
    }

    /// <summary>Data without an editor (trainer AI, yields, forms, move effects, encounter rates), by "record:offset".</summary>
    internal override NdsPreview PreviewFields(string table, IReadOnlyDictionary<string, int> edits) =>
        new(_id, Revision, "Datos adicionales · " + table, null, NdsRecordFields.Write(Generation, MaxSpecies, table, Table(table), TablePaths.TryGetValue(table, out string? path) ? path : throw new ArgumentException("Tabla desconocida: " + table), edits),
            new JsonObject { ["Kind"] = "Fields", ["Action"] = "Datos adicionales", ["Table"] = table, ["Edits"] = JsonSerializer.SerializeToNode(edits.ToDictionary(p => p.Key, p => p.Value)) });

    internal override NdsProject Clean() => Open(SourcePath, IsRomhack);
    internal override IReadOnlyList<string> Batch(Func<int, JsonObject> recipe, bool newSeeds, int count, string folder, string name, IProgress<string>? progress, CancellationToken cancel, Action<NdsSession, string>? done = null) =>
        BuildBatch(SourcePath, IsRomhack, recipe, newSeeds, count, folder, name, progress, cancel, done);

    /// <summary>A second project of the same ROM with the same changes, in memory: a profile is planned on it before it touches this one.</summary>
    internal override NdsProject Twin()
    {
        var recipe = CaptureGlobal();
        var twin = Open(SourcePath, IsRomhack);
        try { twin.ApplyGlobal(recipe, newSeeds: false); return twin; }
        catch { twin.Dispose(); throw; }
    }
}
