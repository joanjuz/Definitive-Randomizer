#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NDS;

// What each item costs and does, and what Pickup finds.
public static partial class NdsCells
{
    private const string ItemTable = Gen5Profile.ItemData;
    private const int Repel = 79, SuperRepel = 76, MaxRepel = 77, KeyItems = 7, MostEffort = 126, MostFriendship = 100;
    private static readonly string[] Cures = ["Quita el sueño", "Quita el veneno", "Quita las quemaduras", "Quita la congelación", "Quita la parálisis", "Quita la confusión", "Quita el enamoramiento"];
    private static readonly string[] Effort = ["PS", "Ataque", "Defensa", "Velocidad", "At. esp.", "Def. esp."];
    private static readonly string[] Friendship = ["Con amistad de 0 a 99", "Con amistad de 100 a 199", "Con amistad de 200 o más"];

    // Records of 34 bytes in Gen4 and 36 in Gen5, which keeps a tenth of the price and has two bytes more before the effects of using it.
    private static void ItemCells(NdsDataSource s, List<Location> list)
    {
        bool gen5 = s.Generation == 5;
        int use = gen5 ? 16 : 14, size = gen5 ? 36 : 34, tens = gen5 ? 10 : 1;
        var files = s.Copy(ItemTable).Files;
        for (int item = 1; item < s.ItemNames.Count; item++)
        {
            int record = NdsItemPrices.Record(s.Generation, s.ShortItemGap, item);
            if (record < 0 || record >= files.Count || files[record].Length != size || s.ItemNames[item].Trim('?', '-', ' ').Length == 0)
                continue;
            byte[] data = files[record];
            if ((BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(8)) >> 7 & 15) == KeyItems)
                continue;
            int entry = item;
            string name = s.ItemNames[item];
            Location L(string group, string field, string local, int at, int min, int max, int width = 1, int shift = 0, int bits = 0, int scale = 1)
            {
                int raw = ReadValue(data, at, width);
                int value = bits > 0 ? raw >> shift & ((1 << bits) - 1) : min < 0 ? (sbyte)raw : raw * scale;
                return new(new NdsCell(entry, name, group, field, local, value, Math.Min(min, value), Math.Max(max, value), bits == 1 ? NdsValueKind.Flag : NdsValueKind.Number),
                    Target.File, ItemTable, record, -1, at, width, -1, shift, bits) { Scale = scale };
            }
            list.Add(L("Precio", gen5 ? "Precio en dinero, de 10 en 10 (al venderlo dan la mitad)" : "Precio en dinero (al venderlo dan la mitad)", "Price", 0, 0, 65535 * tens, 2, scale: tens));
            int effects = data[use + 5];
            bool pp = (effects & 3) != 0, heals = (effects & 4) != 0, used = data[12] != 0, trains = (effects >> 3 | data[use + 6] << 5 & 0x20) is not 0;
            if (used && heals && data[use + 13] > 0)
                // The strength of a medicine repeats what it heals.
                list.Add(L("Curación", "PS que recupera (255 todos, 254 la mitad, 253 un cuarto)", "Heal", use + 13, 1, 255) with { Copies = data[3] == data[use + 13] ? [(record, 3)] : [] });
            if (used && pp)
                list.Add(L("Curación", "PP que recupera (127 todos)", "Pp", use + 14, 1, 127));
            else if (used && !trains && (heals || data[use] != 0) && (data[use + 1] & 3) == 0)
                for (int cure = 0; cure < Cures.Length; cure++)
                    list.Add(L("Curación", Cures[cure], "Cure" + cure, use, 0, 1, 1, cure, 1));
            for (int stat = 0; used && stat < Effort.Length; stat++)
                if ((sbyte)data[use + 7 + stat] is not 0 and var points)
                    list.Add(L("Puntos de esfuerzo", (points > 0 ? "Sube " : "Baja ") + Effort[stat], "Effort" + stat, use + 7 + stat, -MostEffort, MostEffort));
            if (item is Repel or SuperRepel or MaxRepel)
                list.Add(L("Uso", "Pasos que dura", "Steps", 3, 1, 255));
            else if (data[2] != 0 && data[3] is > 0 and < 255)
                list.Add(L("En combate", "Fuerza del efecto al llevarlo", "Force", 3, 1, 254));
            if (data[6] > 0)
                list.Add(L("En combate", "Potencia con Lanzamiento", "Fling", 6, 1, 250));
            if (used && data.AsSpan(use + 15, 3).ContainsAnyExcept((byte)0))
                for (int i = 0; i < 3; i++)
                    list.Add(L("Amistad al usarlo", Friendship[i], "Friend" + i, use + 15 + i, -MostFriendship, MostFriendship));
        }
    }

    // 18 common items and 11 rare ones (UPR-ZX pickupTableLocator); how often each place comes up is in the code, so it stays.
    private static void PickupCells(NdsDataSource s, List<Location> list)
    {
        if (s.OriginalOverlay is null)
            return;
        byte[] now = s.Overlay(s.PickupOverlay), original = s.OriginalOverlay(s.PickupOverlay);
        foreach (var (rare, sign, count) in new[] { (false, "110012001A000300", 18), (true, "19005C00DD00", 11) })
        {
            int start = Gen4Data.FindUnique(original, Convert.FromHexString(sign), rare ? "la tabla de Recogida rara" : "la tabla de Recogida");
            for (int i = 0; i < count; i++)
                list.Add(new(new NdsCell(0, "Objetos que puede encontrar", rare ? "Objetos raros" : "Objetos comunes", (rare ? "Raro " : "Común ") + (i + 1), (rare ? "Rare" : "Common") + i,
                    ReadValue(now, start + i * 2, 2), 1, MaxId(s.ItemNames), NdsValueKind.Item), Target.Overlay, "", -1, s.PickupOverlay, start + i * 2, 2));
        }
    }

    private static void CheckItemPrices(IReadOnlyList<Location> locations, IReadOnlyDictionary<string, int> edits, Func<IReadOnlyList<NdsCell>> shops)
    {
        var free = locations.Select(l => l.Cell).Where(c => c.Local == "Price" && c.Value > 0 && edits.GetValueOrDefault(c.Key, 1) == 0).ToDictionary(c => c.Entry, c => c.EntryName);
        if (free.Count > 0 && shops().FirstOrDefault(c => c.Kind == NdsValueKind.Item && free.ContainsKey(c.Value)) is { } sold)
            throw new ArgumentException($"{free[sold.Value]} está a la venta: su precio debe ser al menos 1.");
    }
}
