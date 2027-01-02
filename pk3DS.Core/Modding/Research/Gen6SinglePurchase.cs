#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace pk3DS.Core.Modding.Research;

/// <summary>
/// The special shops of X, Y, Omega Ruby and Alpha Sapphire that take money sell one of each item. The game already has that rule for machines: the
/// shop asks how many there are in the Bag, shows a mark and answers «you already have it». Here the shop asks a mark of the save instead, one
/// per shop and slot, that is set when the item is paid. The marks live in the event variables 0x411B–0x4137, which no script, map or code of the
/// four games uses. Items without limit are a list by number, so it does not depend on what the shops sell.
/// </summary>
/// <remarks>The routines come from <c>native/3ds/single-purchase-gen6/build.py</c>. In X/Y they take the place of three functions that nothing
/// calls, imports or points to; in OR/AS, the zero padding after .text (<see cref="OrasCodePadding"/>).</remarks>
public static partial class Gen6SinglePurchase
{
    private sealed record Form(int Code, string CodeWords, int Others, string OtherWords, int Unlimited, (int At, int Entry)[] Hooks, int First, int Shops, int Stride)
    {
        public (int At, byte[] Bytes)[] Blocks { get; } = [(Code, Convert.FromHexString(CodeWords)), (Others, Convert.FromHexString(OtherWords))];
    }

    /// <summary>Items are numbered below this in the four games.</summary>
    public const int MostItems = 800;
    private const int ListBytes = MostItems / 8;
    // The original instruction of each hook, in the order of Form.Hooks. The branches of the count and the payment change with the version.
    private const uint LoadPickXy = 0xE5D01229, LoadPickOras = 0xE5D02235;

    /// <summary>What X and Y have where the routines and the list go: functions that nothing uses.</summary>
    private static readonly Dictionary<int, string> UnusedXy = new()
    {
        [0x3AE620] = "F0432DE90050A0E11CD04DE2880090E5000050E33E00000A1800D0E5060050E33B00001A180095E5000050E3060A901D3300001A0500A0E1450000EB0060A0E1240095E50070A0E30080E0E3000050E31500000A064190E708908DE214708DE50C308DE214208DE20010A0E30500A0E10C708DE508808DE500908DE5940000EB0C109DE5000051E3000054130400000A0100A0E1001091E5B82091E508109DE5160000EA000050E3ECFFFF1A280095E5000050E31600000A064190E704608DE208708DE50C708DE50C308DE208208DE20210A0E30500A0E140018DE87C0000EB0C109DE5000051E3000054130600000A0100A0E1001091E5B82091E504109DE532FF2FE11CD08DE2F083BDE8000050E3EBFFFF1A1CD08DE2000A9FED",
        [0x349DBC] = "70402DE9010072E310D04DE20150A0E10240A0E10060A0E10B00000A0D00A0E176F2FCEBA8209FE50410A0E10600A0E1283F01EB002050E2140000AA0D00A0E10000A0E110D08DE27080BDE80040A0E378AFF4EB000050E300F020E3F8FFFFDA0420A0E10510A0E10600A0E1E3FFFFEB014084E20600A0E16EAFF4EB040050E100F020E3F5FFFFCA10D08DE27080BDE80D30A0E10410A0E10600A0E1A83E01EB0010A0E30D00A0E1204C01EB050080E0FF1000E20420A0E10600A0E1A2FDFFEB0D00A0E100F020E3",
        [0x226128] = "F0412DE90060A0E10150A0E10040A0E30100A0E190C105EBD4709FE5100A10EE070050E1878C87E1050000CA0020A0E30410A0E30600A0E1BAC305EB000050E30100000A0440A0E30C0000EA0500A0E181C105EB100A10EE080050E10600008A0020A0E3",
    };

    /// <summary>First special shop and how many slots of each one can have a mark, for the texts.</summary>
    public static int FirstShop => XY.First;
    public static int SlotsPerShop(string family) => family == "XY" ? XY.Stride : AlphaSapphire.Stride;
    public static bool Supports(string? family) => family is "XY" or "ORAS";

    public static IReadOnlyList<int> Parse(string? list) => string.IsNullOrEmpty(list) ? [] :
        [.. list.Split(',').Select(n => int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out int item) && item is > 0 and < MostItems ? item
            : throw new InvalidDataException("La lista de objetos sin límite no es válida.")).Distinct().Order()];
    public static string Text(IEnumerable<int> items) => string.Join(',', items.Distinct().Order());

    /// <summary>Whether it is on and its list of items without limit; null when the place holds something else.</summary>
    public static (bool On, string Unlimited)? Read(string family, byte[] code)
    {
        foreach (var form in Forms(family))
        {
            if (form.Hooks.Any(h => h.At + 4 > code.Length) || form.Unlimited + ListBytes > code.Length) continue;
            if (Original(family, form, code)) return (false, "");
            if (!form.Hooks.All(h => Word(code, h.At) == Call(h.At, h.Entry)) || !form.Blocks.All(b => code.AsSpan(b.At, b.Bytes.Length).SequenceEqual(b.Bytes))) continue;
            var list = code.AsSpan(form.Unlimited, ListBytes).ToArray();
            return (true, Text(Enumerable.Range(0, MostItems).Where(i => (list[i / 8] >> (i % 8) & 1) != 0)));
        }
        return null;
    }

    public static byte[] Apply(string family, byte[] code, bool on, string unlimited)
    {
        var items = Parse(on ? unlimited : ""); var now = Read(family, code) ?? throw new InvalidDataException("El código de las tiendas no es el del juego; no se modificó ningún archivo.");
        var form = Forms(family).Single(f => now.On ? f.Hooks.All(h => Word(code, h.At) == Call(h.At, h.Entry)) : Original(family, f, code));
        byte[] next = (byte[])code.Clone();
        if (on)
        {
            foreach (var (at, bytes) in form.Blocks) bytes.CopyTo(next, at);
            var list = new byte[ListBytes]; foreach (int i in items) list[i / 8] |= (byte)(1 << (i % 8));
            list.CopyTo(next, form.Unlimited);
            foreach (var (at, entry) in form.Hooks) Put(next, at, Call(at, entry));
            return next;
        }
        if (!now.On) return next;
        foreach (var (at, length) in Rooms(form))
            if (family == "XY") Convert.FromHexString(UnusedXy[at]).CopyTo(next, at); else next.AsSpan(at, length).Clear();
        for (int i = 0; i < form.Hooks.Length; i++) Put(next, form.Hooks[i].At, Before(family, form, i));
        return next;
    }

    private static Form[] Forms(string family) => family switch { "XY" => [XY], "ORAS" => [OmegaRuby, AlphaSapphire], _ => throw new NotSupportedException("Este juego no tiene aquí la compra única.") };
    private static IEnumerable<(int At, int Length)> Rooms(Form form) => [.. form.Blocks.Select(b => (b.At, b.Bytes.Length)), (form.Unlimited, ListBytes)];
    private static bool Original(string family, Form form, byte[] code)
    {
        for (int i = 0; i < form.Hooks.Length; i++) if (Word(code, form.Hooks[i].At) != Before(family, form, i)) return false;
        return Rooms(form).All(r => family == "XY" ? code.AsSpan(r.At, r.Length).SequenceEqual(Convert.FromHexString(UnusedXy[r.At])) : !code.AsSpan(r.At, r.Length).ContainsAnyExcept((byte)0));
    }

    /// <summary>What the game has in each hook: calls to its own functions, or the load of the mark «sells machines».</summary>
    private static uint Before(string family, Form form, int hook)
    {
        int at = form.Hooks[hook].At, or = ReferenceEquals(form, OmegaRuby) ? 8 : 0;
        return family == "XY"
            ? hook switch { 0 => Call(at, 0x230244), <= 4 => Call(at, 0x3AF594), 5 => LoadPickXy, 6 => 0xE5D40229, 7 => 0xE5D50029, _ => Call(at, 0x333E20) }
            : hook switch { 0 => Call(at, 0x24676C), <= 4 => Call(at, 0x3EA110 + or), 5 => LoadPickOras, 6 or 7 => 0xE5D40235, 8 => 0xE5D50035, _ => Call(at, 0x362AA0 + or) };
    }
    private static uint Call(int from, int to) => 0xEB000000 | (uint)((to - from - 8) >> 2) & 0xFFFFFF;
    private static uint Word(byte[] data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
    private static void Put(byte[] data, int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(at), value);
}
