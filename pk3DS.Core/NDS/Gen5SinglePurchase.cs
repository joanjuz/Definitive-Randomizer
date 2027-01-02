#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>
/// Special shops of Black/White and their sequels sell one of each item. Everything is in the field overlay: the signed ARM9 does not change. The two
/// functions that draw the prices of a shop become one, and the room they leave has the rest. Each shop has a variable of the save that nothing in the game
/// uses, with one bit for each product, and what was already bought shows the «sold out» of the machines.
/// </summary>
internal static partial class Gen5SinglePurchase
{
    /// <param name="Code">The routine, with nothing in the place of each call to the game.</param>
    /// <param name="Calls">The calls of the routine to the game.</param>
    /// <param name="Drawing">The two functions it replaces, with dots in the place of each call.</param>
    /// <param name="Places">The calls that change, each with the code around it and where the call is in it.</param>
    private sealed record Form(string Code, (int At, Call To)[] Calls, int Open, int Buy, int Fits, int Most, int Mark, int Free, string Drawing, (Call Call, string Pattern, int At)[] Places);

    // The calls of the original drawing functions, whose targets the routine keeps.
    private static readonly (int At, Call To)[] Drawn =
        [(0x08, Call.Param), (0x2C, Call.Number), (0x3C, Call.Expand), (0x4A, Call.Width), (0x56, Call.Window), (0x5A, Call.BitmapWidth), (0x84, Call.Print), (0xB4, Call.HasItem)];
    private const string Mismatch = "La tienda de este juego no tiene el código esperado.";

    private static Form Of(Gen5Data data) => data.Profile.Sequel ? Sequel : Black;

    /// <summary>Whether this game has the code this mechanic changes. A ROM with shops of its own may also use the variables of the save.</summary>
    internal static bool Supports(Gen5Data data)
    {
        if (data.Profile.AddedShops)
            return false;
        byte[] original = data.OriginalOverlay(data.Profile.FieldOverlay);
        var form = Of(data);
        return Find(original, form.Drawing) >= 0 && form.Places.All(p => Find(original, p.Pattern) >= 0);
    }

    /// <summary>How many items can be left without a limit.</summary>
    internal static int MostUnlimited(Gen5Data data) => (Room - Of(data).Free - 2) / 2;

    /// <summary>The items without a limit, or null when the shops are as in the game.</summary>
    internal static int[]? Read(Gen5Data data)
    {
        var form = Of(data);
        byte[] original = data.OriginalOverlay(data.Profile.FieldOverlay), now = data.ReadOverlay(data.Profile.FieldOverlay);
        int start = Find(original, form.Drawing), choose = Place(original, form, Call.Choose);
        return start >= 0 && choose >= 0 && Target(now, choose).To == start + form.Open ? [.. Enumerable.Range(0, MostUnlimited(data)).Select(i => (int)BinaryPrimitives.ReadUInt16LittleEndian(now.AsSpan(start + form.Free + 2 * i))).TakeWhile(i => i != 0)] : null;
    }

    /// <summary>What the special shops sell now, and the items without a limit.</summary>
    internal static (IReadOnlyList<int> Sold, IReadOnlyList<int> Unlimited) Shops(Gen5Data data) =>
        ([.. data.Shops().Where((_, shop) => !data.Profile.FixedShops.Contains(shop)).SelectMany(s => s).Distinct().Order()], Read(data) ?? []);

    internal static IEnumerable<Gen5Change> Apply(Gen5Data data, NdsTweakOptions options, byte[] overlay)
    {
        int[]? before = Read(data);
        if (before is null && !options.SinglePurchase)
            throw new ArgumentException("Los objetos sin límite son para la compra única, que no está activada.");
        int[] now = options.UnlimitedItems is { Length: > 0 } list ? BDSP.BdspSinglePurchase.Parse(list) : before ?? [];
        if (now.Length > MostUnlimited(data))
            throw new ArgumentException($"En este juego caben hasta {MostUnlimited(data)} objetos sin límite.");
        if (before is not null && now.SequenceEqual(before))
            throw new InvalidDataException("La compra única ya está activada con esos objetos sin límite.");
        var form = Of(data);
        byte[] original = data.OriginalOverlay(data.Profile.FieldOverlay);
        int start = Find(original, form.Drawing);
        if (start < 0 || data.Profile.AddedShops)
            throw new InvalidDataException(Mismatch);
        if (before is null)
        {
            var targets = Drawn.ToDictionary(d => d.To, d => Target(original, start + d.At));
            var places = new Dictionary<Call, int>();
            foreach (var (call, pattern, _) in form.Places)
            {
                int at = Place(original, form, call);
                if (at < 0)
                    throw new InvalidDataException(Mismatch);
                places.Add(call, at);
                targets.Add(call, Target(original, at));
                int from = Find(original, pattern);
                if (!overlay.AsSpan(from, pattern.Length / 2).SequenceEqual(original.AsSpan(from, pattern.Length / 2)))
                    throw new InvalidDataException("Otra modificación ocupa el código de las tiendas.");
            }
            // The list picks one of the two functions; both are now the first.
            int pointers = Pointers(original, start);
            if (!overlay.AsSpan(start, Room).SequenceEqual(original.AsSpan(start, Room)) || !overlay.AsSpan(pointers, 8).SequenceEqual(original.AsSpan(pointers, 8)))
                throw new InvalidDataException("Otra modificación ocupa el código de las tiendas.");
            overlay.AsSpan(start, Room).Clear();
            Convert.FromHexString(form.Code).CopyTo(overlay, start);
            foreach (var (at, to) in form.Calls)
                Link(overlay, start + at, targets[to]);
            overlay.AsSpan(pointers, 4).CopyTo(overlay.AsSpan(pointers + 4));
            foreach (var (call, entry) in new[] { (Call.Choose, form.Open), (Call.AddItem, form.Buy), (Call.CanAdd, form.Fits), (Call.Divide, form.Most) })
                Link(overlay, places[call], (start + entry, false));
            yield return new Gen5Change("Mecánicas", "Compra única en las tiendas especiales", 0, 1);
        }
        overlay.AsSpan(start + form.Free, Room - form.Free).Clear();
        for (int i = 0; i < now.Length; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(overlay.AsSpan(start + form.Free + 2 * i), checked((ushort)now[i]));
        if (!now.SequenceEqual(before ?? []))
            yield return new Gen5Change("Mecánicas", "Objetos sin límite en la compra única", before?.Length ?? 0, now.Length);
    }

    private static int Place(byte[] original, Form form, Call call)
    {
        var place = form.Places.Single(p => p.Call == call);
        return Find(original, place.Pattern) is >= 0 and var at ? at + place.At : -1;
    }

    /// <summary>Two addresses in a row, those of the drawing functions, 0x90 bytes apart, in the function before them.</summary>
    private static int Pointers(byte[] original, int start)
    {
        int found = -1;
        for (int at = start - 0x100; at < start; at += 4)
        {
            uint first = BinaryPrimitives.ReadUInt32LittleEndian(original.AsSpan(at)), second = BinaryPrimitives.ReadUInt32LittleEndian(original.AsSpan(at + 4));
            uint memory = first - 1 - (uint)start;
            if (second - first == 0x90 && (first & 3) == 1 && memory is >= 0x02004000 and < 0x02400000 && (memory & 0x1F) == 0)
                found = found < 0 ? at : throw new InvalidDataException(Mismatch);
        }
        return found >= 0 ? found : throw new InvalidDataException(Mismatch);
    }

    /// <summary>The only place with that code, where a dot is any digit; -1 when there is none or more than one.</summary>
    internal static int Find(byte[] data, string pattern)
    {
        int size = pattern.Length / 2, found = -1;
        var bytes = new int[size];
        for (int i = 0; i < size; i++)
            bytes[i] = pattern[2 * i] == '.' ? -1 : Convert.ToInt32(pattern.Substring(2 * i, 2), 16);
        for (int at = 0; at + size <= data.Length; at += 2)
        {
            int i = 0;
            while (i < size && (bytes[i] < 0 || bytes[i] == data[at + i]))
                i++;
            if (i < size)
                continue;
            if (found >= 0)
                return -1;
            found = at;
        }
        return found;
    }

    // Offsets from the start of the overlay, which is loaded at a multiple of four. A call to ARM code starts from a multiple of four.
    internal static (int To, bool Arm) Target(byte[] code, int at)
    {
        int high = BinaryPrimitives.ReadUInt16LittleEndian(code.AsSpan(at)), low = BinaryPrimitives.ReadUInt16LittleEndian(code.AsSpan(at + 2));
        bool arm = low >> 11 == 0x1D;
        if (high >> 11 != 0x1E || !arm && low >> 11 != 0x1F)
            throw new InvalidDataException(Mismatch);
        int offset = ((high & 0x7FF) << 12 | (low & 0x7FF) << 1) << 9 >> 9;
        return ((arm ? at + 4 & ~3 : at + 4) + offset, arm);
    }

    internal static void Link(byte[] code, int at, (int To, bool Arm) target)
    {
        int offset = target.To - (target.Arm ? at + 4 & ~3 : at + 4);
        if (offset is < -0x400000 or >= 0x400000)
            throw new InvalidDataException(Mismatch);
        BinaryPrimitives.WriteUInt16LittleEndian(code.AsSpan(at), (ushort)(0xF000 | offset >> 12 & 0x7FF));
        BinaryPrimitives.WriteUInt16LittleEndian(code.AsSpan(at + 2), (ushort)((target.Arm ? 0xE800 : 0xF800) | offset >> 1 & 0x7FF));
    }
}
