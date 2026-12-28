#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace pk3DS.Core.BDSP;

/// <summary>A value of a Unity object: a number, a text, a list, or named fields. It keeps its type, so it is written back as it was read.</summary>
public sealed class UnityValue
{
    internal readonly UnityType Type;
    internal long Integer;
    internal float Single;
    internal double Double;
    internal byte[]? Raw;
    internal UnityValue[] Fields = [];
    public List<UnityValue> Items { get; internal set; } = [];

    internal UnityValue(UnityType type) => Type = type;

    public string Name => Type.Name;
    public bool IsList => Type.Kind == UnityKind.List;
    public IEnumerable<string> FieldNames => Type.Kind == UnityKind.Record ? Type.Children.Select(c => c.Name) : [];
    public UnityValue this[string field] => Find(field) ?? throw new KeyNotFoundException($"{Type.Name} no tiene el campo {field}.");
    public UnityValue this[int index] => Items[index];
    public int Count => Items.Count;
    public bool Has(string field) => Find(field) is not null;
    private UnityValue? Find(string field)
    {
        for (int i = 0; i < Fields.Length; i++)
            if (Type.Children[i].Name == field)
                return Fields[i];
        return null;
    }

    public int Int
    {
        get => checked((int)Integer);
        set => Set(value);
    }
    public float Float { get => Single; set => Single = value; }
    public string Text
    {
        get => Encoding.UTF8.GetString(Raw ?? []);
        set => Raw = Encoding.UTF8.GetBytes(value);
    }

    /// <summary>The number or text of a simple value, for reports.</summary>
    public object Plain => Type.Kind switch { UnityKind.Integer => Integer, UnityKind.Single => Single, UnityKind.Double => Double, UnityKind.Text => Text, _ => Raw ?? [] };

    private void Set(long value)
    {
        if (Type.Kind != UnityKind.Integer)
            throw new InvalidOperationException($"{Type.Name} no es un número entero.");
        int bits = Type.Size * 8;
        long min = Type.Signed ? -(1L << (bits - 1)) : 0, max = bits == 64 ? long.MaxValue : Type.Signed ? (1L << (bits - 1)) - 1 : (1L << bits) - 1;
        if (bits < 64 && (value < min || value > max))
            throw new ArgumentOutOfRangeException(nameof(value), $"{Type.Name} admite de {min} a {max}.");
        Integer = value;
    }

    /// <summary>A copy to be added to a list of the same type.</summary>
    internal bool Same(UnityValue other) => Type.Kind switch
    {
        UnityKind.Record => Fields.Length == other.Fields.Length && Fields.Zip(other.Fields).All(p => p.First.Same(p.Second)),
        UnityKind.List => Items.Count == other.Items.Count && Items.Zip(other.Items).All(p => p.First.Same(p.Second)),
        UnityKind.Integer => Integer == other.Integer, UnityKind.Single => Single.Equals(other.Single), UnityKind.Double => Double.Equals(other.Double),
        _ => (Raw ?? []).AsSpan().SequenceEqual(other.Raw ?? []),
    };
    public UnityValue Clone() => new(Type)
    {
        Integer = Integer, Single = Single, Double = Double, Raw = Raw is null ? null : (byte[])Raw.Clone(),
        Fields = [.. Fields.Select(f => f.Clone())], Items = [.. Items.Select(i => i.Clone())],
    };

    /// <summary>A list with these numbers; its element type must be an integer.</summary>
    public void SetNumbers(IEnumerable<int> values)
    {
        if (!IsList)
            throw new InvalidOperationException($"{Type.Name} no es una lista.");
        Items = [.. values.Select(v => new UnityValue(Type.Children[0]) { Int = v })];
    }
    /// <summary>Replaces the items with copies of those of a list of the same type.</summary>
    internal void CopyItems(UnityValue from) => Items = [.. from.Items.Select(i => i.Clone())];
    /// <summary>Writes the 32 bits of a number, whatever its sign.</summary>
    internal void SetBits(uint bits) => Integer = Type is { Kind: UnityKind.Integer, Size: 4 } ? Type.Signed ? (int)bits : bits : throw new InvalidOperationException($"{Type.Name} no es de 32 bits.");
    public int[] Numbers() => [.. Items.Select(i => i.Int)];
}

internal enum UnityKind { Integer, Single, Double, Text, List, Bytes, Record }

/// <summary>One node of the type tree.</summary>
internal sealed class UnityType
{
    internal string Name = "", Declared = "";
    internal UnityKind Kind;
    internal int Size;
    internal bool Signed, Aligned, AlignedList;
    internal UnityType[] Children = [];

    internal UnityValue Read(ReadOnlySpan<byte> d, ref int p)
    {
        var v = new UnityValue(this);
        switch (Kind)
        {
            case UnityKind.Integer:
                v.Integer = (Size, Signed) switch
                {
                    (1, true) => (sbyte)d[p], (1, _) => d[p],
                    (2, true) => BinaryPrimitives.ReadInt16LittleEndian(d[p..]), (2, _) => BinaryPrimitives.ReadUInt16LittleEndian(d[p..]),
                    (4, true) => BinaryPrimitives.ReadInt32LittleEndian(d[p..]), (4, _) => BinaryPrimitives.ReadUInt32LittleEndian(d[p..]),
                    _ => BinaryPrimitives.ReadInt64LittleEndian(d[p..]),
                };
                p += Size;
                break;
            case UnityKind.Single: v.Single = BinaryPrimitives.ReadSingleLittleEndian(d[p..]); p += 4; break;
            case UnityKind.Double: v.Double = BinaryPrimitives.ReadDoubleLittleEndian(d[p..]); p += 8; break;
            case UnityKind.Text:
            case UnityKind.Bytes:
                int length = Length(d, ref p);
                v.Raw = d.Slice(p, length).ToArray();
                p += length;
                break;
            case UnityKind.List:
                int count = Length(d, ref p);
                v.Items = new List<UnityValue>(count);
                for (int i = 0; i < count; i++)
                    v.Items.Add(Children[0].Read(d, ref p));
                break;
            default:
                v.Fields = new UnityValue[Children.Length];
                for (int i = 0; i < Children.Length; i++)
                    v.Fields[i] = Children[i].Read(d, ref p);
                break;
        }
        if (Aligned || AlignedList)
            p = (p + 3) & ~3;
        return v;
    }

    private static int Length(ReadOnlySpan<byte> d, ref int p)
    {
        int n = BinaryPrimitives.ReadInt32LittleEndian(d[p..]);
        p += 4;
        return n >= 0 && n <= d.Length - p ? n : throw new InvalidDataException("Lista de Unity con un tamaño imposible.");
    }

    internal void Write(MemoryStream s, UnityValue v)
    {
        Span<byte> b = stackalloc byte[8];
        switch (Kind)
        {
            case UnityKind.Integer: BinaryPrimitives.WriteInt64LittleEndian(b, v.Integer); s.Write(b[..Size]); break;
            case UnityKind.Single: BinaryPrimitives.WriteSingleLittleEndian(b, v.Single); s.Write(b[..4]); break;
            case UnityKind.Double: BinaryPrimitives.WriteDoubleLittleEndian(b, v.Double); s.Write(b); break;
            case UnityKind.Text:
            case UnityKind.Bytes:
                BinaryPrimitives.WriteInt32LittleEndian(b, v.Raw!.Length);
                s.Write(b[..4]);
                s.Write(v.Raw);
                break;
            case UnityKind.List:
                BinaryPrimitives.WriteInt32LittleEndian(b, v.Items.Count);
                s.Write(b[..4]);
                foreach (var i in v.Items)
                    Children[0].Write(s, i);
                break;
            default:
                for (int i = 0; i < Children.Length; i++)
                    Children[i].Write(s, v.Fields[i]);
                break;
        }
        if (Aligned || AlignedList)
            while ((s.Position & 3) != 0)
                s.WriteByte(0);
    }
}

/// <summary>The serialized file of a bundle, Unity 2019.4 (version 21) with type trees.</summary>
public sealed class UnityAssets
{
    public sealed record Asset(long Id, int Index, string Name, string Script);
    private sealed class Slot { public long Id; public int Record, Offset, Size, Type; public byte[]? New; }

    private readonly byte[] _file;
    private readonly int _data;
    private readonly List<(int Class, UnityType? Root)> _types = [];
    private readonly List<Slot> _slots = [];

    private UnityAssets(byte[] file, int data) { _file = file; _data = data; }

    // A table of the game, and a set of pictures.
    private const int Behaviour = 114, Atlas = 687078895;

    /// <summary>The tables of the game (MonoBehaviour) and the sets of pictures (SpriteAtlas), by their name and the fields of their data.</summary>
    public IReadOnlyList<Asset> Assets { get; private set; } = [];

    public static UnityAssets Read(byte[] d)
    {
        uint version = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(8));
        if (version != 21 || d[16] != 0)
            throw new InvalidDataException($"Versión de datos de Unity no admitida: {version}.");
        if (BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(4)) != d.Length)
            throw new InvalidDataException("Los datos de Unity están incompletos.");
        var a = new UnityAssets(d, (int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(12)));
        int p = 20;
        p = Array.IndexOf(d, (byte)0, p) + 1 + 4;
        if (d[p++] == 0)
            throw new InvalidDataException("Los datos de Unity no llevan los nombres de sus campos.");
        int types = I32(d, ref p);
        for (int i = 0; i < types; i++)
        {
            int cls = I32(d, ref p);
            p += 3; // stripped flag and script index
            p += cls == Behaviour ? 32 : 16;
            int nodes = I32(d, ref p), text = I32(d, ref p), at = p;
            p += nodes * 32 + text;
            int dependencies = I32(d, ref p);
            p += dependencies * 4;
            int node = 0;
            a._types.Add((cls, cls is Behaviour or Atlas ? Tree(d, at, nodes, at + nodes * 32, ref node) : null));
        }
        int objects = I32(d, ref p);
        for (int i = 0; i < objects; i++)
        {
            p = (p + 3) & ~3;
            a._slots.Add(new Slot { Record = p, Id = BinaryPrimitives.ReadInt64LittleEndian(d.AsSpan(p)), Offset = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(p + 8)),
                Size = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(p + 12)), Type = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(p + 16)) });
            p += 20;
        }
        // In a table m_GameObject (12), m_Enabled (4 with padding) and m_Script (12) come before m_Name.
        a.Assets = [.. a._slots.Select((s, i) => (s, i)).Where(x => a._types[x.s.Type].Class is Behaviour or Atlas).Select(x =>
        {
            bool table = a._types[x.s.Type].Class == Behaviour;
            int at = a._data + x.s.Offset + (table ? 28 : 0), n = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(at));
            return new Asset(x.s.Id, x.i, Encoding.UTF8.GetString(d, at + 4, n), string.Join(",", a._types[x.s.Type].Root!.Children.Skip(table ? 4 : 1).Select(c => c.Name)));
        })];
        return a;
    }

    public UnityValue Open(string name) => Open(Assets.SingleOrDefault(a => a.Name == name) ?? throw new InvalidDataException($"Falta la tabla {name}."));
    public UnityValue Open(Asset asset)
    {
        var s = _slots[asset.Index];
        int p = 0;
        var data = s.New ?? _file.AsSpan(_data + s.Offset, s.Size);
        var v = _types[s.Type].Root!.Read(data, ref p);
        return p == data.Length ? v : throw new InvalidDataException($"{asset.Name}: sobran {data.Length - p} bytes.");
    }

    public void Save(string name, UnityValue value) => Save(Assets.Single(a => a.Name == name), value);
    public void Save(Asset asset, UnityValue value)
    {
        var s = _slots[asset.Index];
        using var o = new MemoryStream(s.Size + 64);
        _types[s.Type].Root!.Write(o, value);
        s.New = o.ToArray();
    }

    public byte[] Write()
    {
        using var o = new MemoryStream(_file.Length + 4096);
        o.Write(_file, 0, _data);
        var placed = new List<(Slot Slot, int Offset, int Size)>();
        int end = 0;
        foreach (var s in _slots.OrderBy(s => s.Offset))
        {
            // The gap before each object is kept, so an unchanged file is the same file.
            int start = ((int)o.Position - _data + 7) & ~7;
            if (((end + 7) & ~7) != s.Offset)
                throw new InvalidDataException("Los objetos de Unity no están en el orden esperado.");
            while (o.Position < _data + start)
                o.WriteByte(0);
            var data = s.New ?? _file.AsSpan(_data + s.Offset, s.Size);
            o.Write(data);
            placed.Add((s, start, data.Length));
            end = s.Offset + s.Size;
        }
        o.Write(_file, _data + end, _file.Length - _data - end);
        byte[] file = o.ToArray();
        foreach (var (s, offset, size) in placed)
        {
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(s.Record + 8), offset);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(s.Record + 12), size);
        }
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(4), (uint)file.Length);
        return file;
    }

    private static int I32(byte[] d, ref int p) { int v = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(p)); p += 4; return v; }

    // ---- type tree: 32-byte nodes in depth-first order ----
    private const int AlignFlag = 0x4000;
    private static UnityType Tree(byte[] d, int at, int count, int text, ref int i)
    {
        int o = at + i * 32, level = d[o + 2];
        string declared = Text(d, text, BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o + 4))), name = Text(d, text, BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o + 8)));
        int size = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(o + 12));
        bool aligned = (BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(o + 20)) & AlignFlag) != 0;
        i++;
        var children = new List<UnityType>();
        while (i < count && d[at + i * 32 + 2] > level)
            children.Add(Tree(d, at, count, text, ref i));
        var t = new UnityType { Name = name, Declared = declared, Size = size, Aligned = aligned };
        if (declared == "Array" && children.Count == 2)
        {
            t.Kind = UnityKind.List;
            t.Children = [children[1]];
        }
        else if (children is [{ Kind: UnityKind.List } list])
        {
            // "string", "vector" and the like only wrap an array.
            t.Children = list.Children;
            t.AlignedList = list.Aligned;
            t.Kind = declared == "string" ? UnityKind.Text : list.Children[0] is { Kind: UnityKind.Integer, Size: 1, Aligned: false } ? UnityKind.Bytes : UnityKind.List;
        }
        else if (children.Count > 0)
        {
            t.Kind = UnityKind.Record;
            t.Children = [.. children];
        }
        else
        {
            t.Kind = declared switch { "float" => UnityKind.Single, "double" => UnityKind.Double, _ => UnityKind.Integer };
            t.Signed = declared is "int" or "SInt8" or "SInt16" or "SInt32" or "SInt64" or "short" or "long long";
            if (size is not (1 or 2 or 4 or 8))
                throw new InvalidDataException($"Tipo de Unity no admitido: {declared} {name}.");
        }
        return t;
    }

    private static string Text(byte[] d, int text, uint offset)
    {
        if ((offset & 0x80000000) != 0)
            return Common.TryGetValue((int)(offset & 0x7FFFFFFF), out string? known) ? known : "#" + (offset & 0x7FFFFFFF);
        int s = text + (int)offset;
        return Encoding.UTF8.GetString(d, s, Array.IndexOf(d, (byte)0, s) - s);
    }

    // Unity's shared name table: the offset of a name is the length of everything before it.
    private static readonly Dictionary<int, string> Common = Shared();
    private static Dictionary<int, string> Shared()
    {
        const string names = "AABB|AnimationClip|AnimationCurve|AnimationState|Array|Base|BitField|bitset|bool|char|ColorRGBA|Component|data|deque|double|dynamic_array|FastPropertyName|first|float|Font|GameObject|Generic Mono|GradientNEW|GUID|GUIStyle|int|list|long long|map|Matrix4x4f|MdFour|MonoBehaviour|MonoScript|m_ByteSize|m_Curve|m_EditorClassIdentifier|m_EditorHideFlags|m_Enabled|m_ExtensionPtr|m_GameObject|m_Index|m_IsArray|m_IsStatic|m_MetaFlag|m_Name|m_ObjectHideFlags|m_PrefabInternal|m_PrefabParentObject|m_Script|m_StaticEditorFlags|m_Type|m_Version|Object|pair|PPtr<Component>|PPtr<GameObject>|PPtr<Material>|PPtr<MonoBehaviour>|PPtr<MonoScript>|PPtr<Object>|PPtr<Prefab>|PPtr<Sprite>|PPtr<TextAsset>|PPtr<Texture>|PPtr<Texture2D>|PPtr<Transform>|Prefab|Quaternionf|Rectf|RectInt|RectOffset|second|set|short|size|SInt16|SInt32|SInt64|SInt8|staticvector|string|TextAsset|TextMesh|Texture|Texture2D|Transform|TypelessData|UInt16|UInt32|UInt64|UInt8|unsigned int|unsigned long long|unsigned short|vector|Vector2f|Vector3f|Vector4f";
        var table = new Dictionary<int, string>();
        int at = 0;
        foreach (string name in names.Split('|'))
        {
            table[at] = name;
            at += name.Length + 1;
        }
        return table;
    }
}
