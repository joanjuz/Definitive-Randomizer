using System.IO;
using pk3DS.Core.BDSP;
using pk3DS.Core.NDS;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Services.Bdsp;
using ThreeDS.Progressive.Services.Nds;
using ThreeDS.Progressive.Services.Switch;

/// <summary>--place-names: what the lists of wild tables, field items and shops of a real game are called. Reads only.</summary>
internal static class PlaceNameChecks
{
    internal static void Real(string source)
    {
        if (Directory.Exists(Path.Combine(source, "romfs", "bin")))
        {
            var project = SwordShieldProject.Open(source);
            Show("salvajes", new SwordShieldWorldEditor(project, false).Entries.Select(e => (e.Id, e.Name)), "zona ");
            var items = new SwordShieldWorldEditor(project, true);
            Show("objetos", items.Entries.Select(e => (e.Id, e.Name)), "Área ");
            Console.WriteLine("  grupos: " + string.Join(" | ", items.Entries.Take(12).SelectMany(e => items.Read(e.Id).Select(g => g.Name)).Take(12)));
            var shops = new SwordShieldRecordEditor(project, SwordShieldDataSection.Shops);
            Show("tiendas", shops.Entries.Select(e => (e.Id, e.Name)), "Tiendas ");
            return;
        }
        bool bdsp = BdspProject.LooksLike(source);
        using NdsSession session = bdsp ? BdspSession.Open(source, null) : NdsProject.Open(source, false);
        if (session is NdsProject ds && Environment.GetEnvironmentVariable("PLACE_NAMES_ALL") == "2") Console.WriteLine(string.Join(" | ", ds.LocationTexts().Select((t, i) => i + " " + t)));
        if (Environment.GetEnvironmentVariable("PLACE_NAMES_ALL") == "3") Explore(source, bdsp);
        foreach (var section in new[] { NdsSection.Encounters, NdsSection.FieldItems, NdsSection.Shops })
        {
            var editor = new NdsRecordEditor(session, section);
            Show(section.ToString(), editor.Entries.Select(e => (e.Id, e.Name + (section == NdsSection.Shops ? "  [" + string.Join(", ", session.Read(section).Where(c => c.Entry == e.Id).Take(7).Select(c => c.Value<session.ItemNames.Count?session.ItemNames[c.Value]:"?"+c.Value)) + "]" : ""))),
                section switch { NdsSection.Encounters => "Zona ", NdsSection.FieldItems => "Objeto ", _ => "Tienda " });
        }
    }
    private static void Show(string what, IEnumerable<(int Id, string Name)> entries, string unnamed)
    {
        var all = entries.ToArray(); var plain = all.Where(e => e.Name.StartsWith(unnamed, StringComparison.Ordinal) || e.Name.Contains("· " + unnamed + "0", StringComparison.Ordinal) && unnamed == "zona " && !e.Name.Contains("ultos") && !e.Name.Contains("isibles")).ToArray();
        Console.WriteLine($"{what}: {all.Length} entradas, {plain.Length} sin lugar, {all.Select(e => e.Name).Distinct().Count()} nombres distintos");
        int step = Environment.GetEnvironmentVariable("PLACE_NAMES_ALL") == "1" ? 1 : Math.Max(1, all.Length / 25);
        for (int i = 0; i < all.Length; i += step) Console.WriteLine($"  {all[i].Id} {all[i].Name}");
        if (plain.Length > 0) Console.WriteLine("  sin lugar: " + string.Join(" | ", plain.Take(12).Select(e => e.Id + " " + e.Name)));
    }
    private static void Explore(string source, bool bdsp)
    {
        if (!bdsp)
        {
            using var rom = NdsRom.Open(source); if (NdsHeaderIsGen5(rom)) return;
            var data = Gen4Data.Open(rom, false); byte[] arm9 = data.Arm9();
            var starts = data.Shops().GroupBy(x => x.Shop).ToDictionary(g => 0x02000000u + (uint)g.First().Offset, g => g.Key);
            for (int at = 0; at + 4 <= arm9.Length; at += 4)
            {
                var run = new List<int>(); while (at + 4 <= arm9.Length && starts.TryGetValue(BitConverter.ToUInt32(arm9, at), out int k)) { run.Add(k); at += 4; }
                if (run.Count > 3) Console.WriteLine($"PTR {at:X} {run.Count}: {string.Join(",", run)}");
            }
            return;
        }
        var t = new BdspTables(BdspProject.Open(source)); var fixedIds = t.Peek(BdspProject.Masterdatas, "ShopTable")["FixedShop"].Items.Select(r => r["ShopID"].Int).Distinct().ToHashSet();
        var uses = new Dictionary<int, HashSet<int>>(); var where = new Dictionary<(int, int), HashSet<string>>();
        foreach (string asset in t.Assets(BdspProject.Scripts).Distinct())
        {
            UnityValue script; try { script = t.Peek(BdspProject.Scripts, asset); if (script["Scripts"].Count == 0) continue; } catch (Exception) { continue; }
            foreach (var label in script["Scripts"].Items) foreach (var c in label["Commands"].Items)
            {
                var a = c.IsList ? c : c["Arg"]; if (a.Count != 2 || a[1]["argType"].Int != 1) continue;
                int id = a[0]["data"].Int, v = (int)BitConverter.Int32BitsToSingle(a[1]["data"].Int);
                (uses.TryGetValue(id, out var u) ? u : uses[id] = []).Add(v); (where.TryGetValue((id, v), out var w) ? w : where[(id, v)] = []).Add(asset);
            }
        }
        Console.WriteLine("FIXED " + string.Join(",", fixedIds.Order()));
        foreach (var (id, values) in uses.Where(u => u.Value.Count >= fixedIds.Count - 6 && u.Value.IsSubsetOf(fixedIds))) Console.WriteLine($"CMD {id}: " + string.Join(" ", values.Order().Select(v => v + "=" + string.Join("/", where[(id, v)].Take(4)))));
        var place = t.Assets(BdspProject.Masterdatas).First(x => x.StartsWith("PlaceData_", StringComparison.Ordinal));
        foreach (var row in t.PeekCopies(BdspProject.Masterdatas, place).First()["Data"].Items.Take(1)) Console.WriteLine("ROW " + row);
        foreach (var name in new[] { "ID", "zoneID", "TalkLabel", "ContactLabel", "TrainerID", "ObjectGraphicIndex" }) try { Console.WriteLine(name + " " + string.Join(" ", t.PeekCopies(BdspProject.Masterdatas, place).First()["Data"].Items.Take(5).Select(r => r[name].Text))); } catch (Exception e) { Console.WriteLine(name + " no: " + e.Message); }
    }
    private static bool NdsHeaderIsGen5(NdsRom rom) => rom.Header.GameCode.StartsWith("IR", StringComparison.Ordinal);
}
