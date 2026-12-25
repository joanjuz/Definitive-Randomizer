#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace pk3DS.Core.BDSP;

/// <summary>A UnityFS asset bundle (format 6 or 7, LZ4 or stored blocks), as Brilliant Diamond and Shining Pearl store their data.</summary>
public sealed class UnityBundle
{
    private sealed class Entry { public string Path = ""; public uint Flags; public byte[] Data = []; }

    private const int BlockSize = 0x20000;
    private const uint InfoAtEnd = 0x80;
    private readonly uint _format;
    private readonly string _player = "", _engine = "";
    private readonly byte[] _dataHash = [];
    private readonly List<Entry> _entries = [];

    public IReadOnlyList<string> Paths => [.. _entries.Select(e => e.Path)];

    /// <summary>The serialized file of the bundle: the entry that is not a resource stream.</summary>
    public byte[] Main
    {
        get => _entries[MainIndex].Data;
        set => _entries[MainIndex].Data = value;
    }
    private int MainIndex => _entries.FindIndex(e => (e.Flags & 4) != 0) is var i and >= 0 ? i : throw new InvalidDataException("El AssetBundle no contiene datos serializados.");

    private UnityBundle(uint format, string player, string engine, byte[] hash) { _format = format; _player = player; _engine = engine; _dataHash = hash; }

    public static bool IsBundle(ReadOnlySpan<byte> data) => data.Length > 32 && data[..8].SequenceEqual("UnityFS\0"u8);

    public static UnityBundle Read(byte[] file)
    {
        if (!IsBundle(file))
            throw new InvalidDataException("No es un AssetBundle de Unity.");
        int p = 8;
        uint format = U32(file, ref p);
        if (format is not (6 or 7))
            throw new InvalidDataException($"Formato de AssetBundle no admitido: {format}.");
        string player = Text(file, ref p), engine = Text(file, ref p);
        long size = (long)U64(file, ref p);
        int packed = (int)U32(file, ref p), plain = (int)U32(file, ref p);
        uint flags = U32(file, ref p);
        if (size != file.Length)
            throw new InvalidDataException("El AssetBundle está incompleto.");
        if (format >= 7)
            p = (p + 15) & ~15;
        int infoAt = (flags & InfoAtEnd) != 0 ? file.Length - packed : p;
        byte[] info = Unpack(file.AsSpan(infoAt, packed), plain, flags & 0x3F);
        if ((flags & InfoAtEnd) == 0)
            p += packed;

        int q = 16;
        var bundle = new UnityBundle(format, player, engine, info[..16]);
        int blocks = (int)U32(info, ref q);
        using var data = new MemoryStream();
        for (int i = 0; i < blocks; i++)
        {
            int full = (int)U32(info, ref q), stored = (int)U32(info, ref q);
            uint kind = BinaryPrimitives.ReadUInt16BigEndian(info.AsSpan(q));
            q += 2;
            data.Write(Unpack(file.AsSpan(p, stored), full, kind & 0x3F));
            p += stored;
        }
        byte[] all = data.ToArray();
        int count = (int)U32(info, ref q);
        long next = 0;
        for (int i = 0; i < count; i++)
        {
            long offset = (long)U64(info, ref q), length = (long)U64(info, ref q);
            uint entryFlags = U32(info, ref q);
            if (offset != next || offset + length > all.Length)
                throw new InvalidDataException("El AssetBundle tiene un índice que no se admite.");
            next = offset + length;
            bundle._entries.Add(new Entry { Path = Text(info, ref q), Flags = entryFlags, Data = all.AsSpan((int)offset, (int)length).ToArray() });
        }
        return bundle;
    }

    public byte[] Write()
    {
        byte[] all = [.. _entries.SelectMany(e => e.Data)];
        int blocks = (all.Length + BlockSize - 1) / BlockSize;
        var packed = new byte[blocks][];
        System.Threading.Tasks.Parallel.For(0, blocks, i => packed[i] = Lz4.Compress(all.AsSpan(i * BlockSize, Math.Min(BlockSize, all.Length - i * BlockSize))));

        using var info = new MemoryStream();
        info.Write(_dataHash);
        U32(info, (uint)blocks);
        for (int i = 0; i < blocks; i++)
        {
            int full = Math.Min(BlockSize, all.Length - i * BlockSize);
            bool stored = packed[i].Length >= full;
            if (stored)
                packed[i] = all.AsSpan(i * BlockSize, full).ToArray();
            U32(info, (uint)full);
            U32(info, (uint)packed[i].Length);
            info.WriteByte(0);
            info.WriteByte(stored ? (byte)0 : (byte)3);
        }
        U32(info, (uint)_entries.Count);
        long at = 0;
        foreach (var e in _entries)
        {
            U64(info, (ulong)at);
            U64(info, (ulong)e.Data.Length);
            U32(info, e.Flags);
            Text(info, e.Path);
            at += e.Data.Length;
        }
        byte[] plain = info.ToArray(), index = Lz4.Compress(plain);

        using var o = new MemoryStream();
        o.Write("UnityFS\0"u8);
        U32(o, _format);
        Text(o, _player);
        Text(o, _engine);
        long sizeAt = o.Position;
        U64(o, 0);
        U32(o, (uint)index.Length);
        U32(o, (uint)plain.Length);
        U32(o, 0x43);
        while (_format >= 7 && (o.Position & 15) != 0)
            o.WriteByte(0);
        o.Write(index);
        foreach (byte[] b in packed)
            o.Write(b);
        byte[] file = o.ToArray();
        BinaryPrimitives.WriteUInt64BigEndian(file.AsSpan((int)sizeAt), (ulong)file.Length);
        return file;
    }

    private static byte[] Unpack(ReadOnlySpan<byte> data, int size, uint kind) => kind switch
    {
        0 => data.ToArray(),
        2 or 3 => Lz4.Decompress(data, size),
        _ => throw new InvalidDataException("El AssetBundle usa una compresión que no se admite."),
    };

    private static uint U32(byte[] d, ref int p) { uint v = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(p)); p += 4; return v; }
    private static ulong U64(byte[] d, ref int p) { ulong v = BinaryPrimitives.ReadUInt64BigEndian(d.AsSpan(p)); p += 8; return v; }
    private static string Text(byte[] d, ref int p) { int e = Array.IndexOf(d, (byte)0, p); string s = Encoding.UTF8.GetString(d, p, e - p); p = e + 1; return s; }
    private static void U32(Stream s, uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); s.Write(b); }
    private static void U64(Stream s, ulong v) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteUInt64BigEndian(b, v); s.Write(b); }
    private static void Text(Stream s, string v) { s.Write(Encoding.UTF8.GetBytes(v)); s.WriteByte(0); }
}

/// <summary>LZ4 raw blocks.</summary>
internal static class Lz4
{
    internal static byte[] Decompress(ReadOnlySpan<byte> s, int size)
    {
        var o = new byte[size];
        int i = 0, n = 0;
        while (i < s.Length)
        {
            int token = s[i++], length = token >> 4;
            if (length == 15)
                length += More(s, ref i);
            s.Slice(i, length).CopyTo(o.AsSpan(n));
            i += length;
            n += length;
            if (i >= s.Length)
                break;
            int distance = s[i] | (s[i + 1] << 8);
            i += 2;
            length = token & 15;
            if (length == 15)
                length += More(s, ref i);
            length += 4;
            if (distance == 0 || distance > n)
                throw new InvalidDataException("Bloque LZ4 dañado.");
            for (int k = 0; k < length; k++, n++)
                o[n] = o[n - distance];
        }
        return n == size ? o : throw new InvalidDataException("Bloque LZ4 incompleto.");
    }

    private static int More(ReadOnlySpan<byte> s, ref int i)
    {
        int total = 0, b;
        do { b = s[i++]; total += b; } while (b == 255);
        return total;
    }

    // Greedy with a hash of the last position; the format asks for five final literals and no match in the last twelve bytes.
    internal static byte[] Compress(ReadOnlySpan<byte> s)
    {
        var o = new List<byte>(s.Length / 2 + 16);
        var last = new int[1 << 15];
        int i = 0, from = 0, limit = s.Length - 12;
        while (i < limit)
        {
            uint four = BinaryPrimitives.ReadUInt32LittleEndian(s[i..]);
            int h = (int)((four * 2654435761u) >> 17), at = last[h] - 1;
            last[h] = i + 1;
            if (at < 0 || i - at > 65535 || BinaryPrimitives.ReadUInt32LittleEndian(s[at..]) != four)
            {
                i++;
                continue;
            }
            int length = 4, max = s.Length - 5 - i;
            while (length < max && s[at + length] == s[i + length])
                length++;
            Emit(o, s[from..i], i - at, length);
            i += length;
            from = i;
        }
        Emit(o, s[from..], 0, 0);
        return [.. o];
    }

    private static void Emit(List<byte> o, ReadOnlySpan<byte> literals, int distance, int length)
    {
        int l = literals.Length, m = length - 4;
        o.Add((byte)((Math.Min(l, 15) << 4) | (length > 0 ? Math.Min(m, 15) : 0)));
        if (l >= 15)
            Rest(o, l - 15);
        o.AddRange(literals);
        if (length == 0)
            return;
        o.Add((byte)distance);
        o.Add((byte)(distance >> 8));
        if (m >= 15)
            Rest(o, m - 15);
    }

    private static void Rest(List<byte> o, int v)
    {
        for (; v >= 255; v -= 255)
            o.Add(255);
        o.Add((byte)v);
    }
}
