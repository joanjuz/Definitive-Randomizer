#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>
/// Where the wild encounter tables and the items of a Nintendo DS game are, read from the map headers and the map events of the ROM itself. Only used to
/// show names: nothing here is written, and a ROM whose tables cannot be read simply has no names.
/// </summary>
public sealed class NdsPlaces
{
    public static NdsPlaces None { get; } = new([], []);
    private readonly Dictionary<int, string> _encounters, _items;
    private NdsPlaces(Dictionary<int, string> encounters, Dictionary<int, string> items) { _encounters = encounters; _items = items; }

    /// <summary>The place of an encounter file, or null.</summary>
    public string? Encounter(int file) => _encounters.GetValueOrDefault(file);
    /// <summary>The place of an item of the field, by its position in the list of the editor, or null (some are given by a script, or never used).</summary>
    public string? FieldItem(int index) => _items.GetValueOrDefault(index);

    private const int VisibleScript = 7000, HiddenScript = 8000, LastScript = 8800;

    public static NdsPlaces Read(NdsRom rom, Gen4Data data) => Guard(() =>
    {
        if (Gen4EventProfile.For(rom.Header) is not { } p)
            return None;
        byte[] headers = data.Arm9().AsSpan(p.HeaderOffset, p.HeaderCount * 24).ToArray();
        var labels = data.Text(p.LocationNamesText);
        var events = PlatinumEvents.Parse(p, headers, rom.ReadFile(p.MapNamesPath), rom.ReadFile(p.EventPath), rom.ReadFile(p.MapMatrixPath), rom.ReadFile(p.ScriptPath), labels);
        bool johto = data.Profile.Kind == Gen4Kind.HeartGoldSoulSilver;
        int Wild(int map) => johto ? headers[map * 24] is var b && b == 0xFF ? -1 : headers[map * 24]
            : BinaryPrimitives.ReadUInt16LittleEndian(headers.AsSpan(map * 24 + 14)) is var w && w == 0xFFFF ? -1 : w;
        byte[] script = data.CopyNarc(Gen4Profile.Scripts).Files[data.Profile.ItemBallScript], arm9 = data.Arm9();
        var entries = Entries(script, 4);
        // A hidden item keeps the number of its script in the table.
        var scripts = data.FieldItems().Select(i => i.Hidden ? HiddenScript + BinaryPrimitives.ReadUInt16LittleEndian(arm9.AsSpan(i.Offset + 6))
            : entries.TryGetValue(i.Offset, out int n) ? VisibleScript + n : -1);
        return Join(events.Maps, Wild, m => events.Events(m), scripts);
    });

    public static NdsPlaces Read(NdsRom rom, Gen5Data data) => Guard(() =>
    {
        if (Gen5MapProfile.For(rom.Header) is not { } p)
            return None;
        byte[] narc = rom.ReadFile(Gen5MapProfile.HeadersPath), headers = Narc.Read(narc).Files[0];
        var events = Gen5ZoneEvents.Parse(p, narc, rom.ReadFile(p.EventPath), rom.ReadFile(Gen5MapProfile.MatrixPath), rom.ReadFile(p.ScriptPath), data.Text(p.LocationNamesText));
        // Black and White keep the encounter file in 16 bits; the sequels in 8, with something else in the next byte.
        bool sequel = p.GameCode[2] is 'D' or 'E';
        int Wild(int map)
        {
            int w = BinaryPrimitives.ReadUInt16LittleEndian(headers.AsSpan(map * Gen5ZoneEvents.HeaderSize + 20));
            return sequel ? (w & 0xFF) == 0xFF ? -1 : w & 0xFF : w == 0xFFFF ? -1 : w;
        }
        var files = data.CopyNarc(Gen5Profile.Scripts).Files;
        var (visible, hidden) = (Entries(files[data.Profile.ItemBallScript], 6), Entries(files[data.Profile.HiddenItemScript], 6));
        var scripts = data.FieldItems().Select(i => i.File == data.Profile.ItemBallScript ? visible.TryGetValue(i.Offset, out int n) ? VisibleScript + n : -1
            : hidden.TryGetValue(i.Offset, out int h) ? HiddenScript + h : -1);
        return Join(events.Maps, Wild, m => events.Events(m), scripts);
    });

    private static NdsPlaces Guard(Func<NdsPlaces> read)
    {
        try { return read(); }
        catch (Exception e) when (e is InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException or KeyNotFoundException or OverflowException) { return None; }
    }

    /// <summary>Position of the item number inside each entry of an item script → number of the entry.</summary>
    private static Dictionary<int, int> Entries(byte[] script, int inside)
    {
        var found = new Dictionary<int, int>();
        for (int at = 0; at + 4 <= script.Length && BinaryPrimitives.ReadUInt16LittleEndian(script.AsSpan(at)) != 0xFD13; at += 4)
        {
            int target = at + 4 + BinaryPrimitives.ReadInt32LittleEndian(script.AsSpan(at));
            if (target < 0 || target > script.Length)
                break;
            found.TryAdd(target + inside, at / 4);
        }
        return found;
    }

    private static NdsPlaces Join(IReadOnlyList<PlatinumMap> maps, Func<int, int> wild, Func<int, IReadOnlyList<PlatinumEvent>> events, IEnumerable<int> scripts)
    {
        var encounters = new Dictionary<int, List<string>>();
        var given = new Dictionary<int, List<string>>();
        static void Add(Dictionary<int, List<string>> to, int key, string name)
        {
            if (!to.TryGetValue(key, out var names)) to[key] = names = [];
            if (!names.Contains(name)) names.Add(name);
        }
        foreach (var map in maps)
        {
            if (string.IsNullOrWhiteSpace(map.Name))
                continue;
            if (wild(map.Id) is >= 0 and var file)
                Add(encounters, file, map.Name);
            foreach (var e in events(map.Id))
                if (e.Script is >= VisibleScript and < LastScript && e.Kind is PlatinumEventKind.Npc or PlatinumEventKind.Object)
                    Add(given, e.Script, map.Name);
        }
        static string Text(List<string> names) => names.Count <= 2 ? string.Join(" y ", names) : names[0] + " y otros";
        var items = scripts.Select((s, i) => (Index: i, Names: given.GetValueOrDefault(s))).Where(x => x.Names is not null).ToDictionary(x => x.Index, x => Text(x.Names!));
        return new(encounters.ToDictionary(p => p.Key, p => Text(p.Value)), items);
    }
}
