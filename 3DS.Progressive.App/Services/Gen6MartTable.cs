using System.IO;
using System.Security.Cryptography;
namespace ThreeDS.Progressive.Services;

/// <summary>Gen6 inventories relocated within verified RO-page padding; code size, segment mappings and BSS remain unchanged.</summary>
internal sealed class Gen6MartTable
{
    private readonly string _headerPath;
    private readonly byte[] _headerHash;
    private readonly int _cave,_end,_counts,_pointer,_stock,_family;
    private readonly uint _address;
    private readonly int _shops;
    private readonly bool _upgradePointers;
    internal bool NeedsPointerUpgrade=>_upgradePointers;
    internal int MaxItemsPerShop=>_family==1?60:64;
    internal int Capacity=>(_end-_cave-64)/2;
    private static int I(byte[] b,int p)=>checked((int)BitConverter.ToUInt32(b,p));
    private static int Aligned(int n)=>checked((n+4095)&~4095);
    internal Gen6MartTable(GameProjectSession project,byte[] source,int stock,int[] stockCounts)
        :this(project.GameConfiguration.ORAS,project.ProjectRoot,source,stock,stockCounts) { }
    internal Gen6MartTable(bool oras,string root,byte[] source,int stock,int[] stockCounts)
    {
        _family=oras?2:1;_shops=stockCounts.Length;_stock=stock;
        _headerPath=new[]{"DecryptedExHeader.bin","ExHeader.bin","exheader.bin"}.Select(n=>Path.Combine(root,n)).FirstOrDefault(File.Exists)??throw new InvalidDataException("Falta ExHeader para verificar el padding de tiendas.");
        byte[] header=File.ReadAllBytes(_headerPath);if(header.Length<64)throw new InvalidDataException("ExHeader truncado.");_headerHash=SHA256.HashData(header);
        int text=I(header,24),ro=I(header,40),data=I(header,56),roFile=Aligned(text);
        if((long)roFile+Aligned(ro)+Aligned(data)!=source.Length||I(header,20)!=Aligned(text)/4096||I(header,36)!=Aligned(ro)/4096)throw new InvalidDataException("Layout ExHeader/code.bin incompatible.");
        _cave=checked((roFile+ro+15)&~15);_end=roFile+Aligned(ro);
        if(Capacity<stockCounts.Sum())throw new InvalidDataException("Padding RO insuficiente para ampliar tiendas.");
        _address=checked(BitConverter.ToUInt32(header,32)+(uint)(_cave+64-roFile));
        uint stockAddress=checked(BitConverter.ToUInt32(header,32)+(uint)(stock-roFile));
        _counts=stock-(_family==2?0x236:0x1BA);
        if(_counts<roFile||_counts+_shops>roFile+ro)throw new InvalidDataException("Cantidades de tiendas fuera de RO.");
        if(source.AsSpan(_cave,4).SequenceEqual("DRM6"u8))
        {
            _pointer=I(source,_cave+24);
            int version=I(source,_cave+4);_upgradePointers=_family==1&&version==1;
            if(version is not (1 or 2)||version==2&&_family!=1||I(source,_cave+8)!=_family||I(source,_cave+12)!=_end-_cave||I(source,_cave+16)!=stock||I(source,_cave+20)!=_counts||I(source,_cave+28)!=_cave+64||I(source,_cave+32)!=Capacity||BitConverter.ToUInt32(source,_cave+40)!=_address||_pointer<roFile+Aligned(ro)||_pointer>source.Length-4||_pointer%4!=0||BitConverter.ToUInt32(source,_pointer)!=_address)throw new InvalidDataException("Descriptor de tiendas Gen6 incompatible.");
            int total=source.AsSpan(_counts,_shops).ToArray().Sum(v=>(int)v);
            if(source.AsSpan(_counts,_shops).ToArray().Any(n=>n<1||n>MaxItemsPerShop)||total>Capacity||I(source,_cave+44)!=total||!Digest(source).AsSpan(0,16).SequenceEqual(source.AsSpan(_cave+48,16))||source.AsSpan(_cave+64+total*2,_end-(_cave+64+total*2)).ToArray().Any(v=>v!=0))throw new InvalidDataException("Integridad de tiendas Gen6 inválida.");
        }
        else
        {
            if(source.AsSpan(_cave,_end-_cave).ToArray().Any(v=>v!=0)||!source.AsSpan(_counts,_shops).SequenceEqual(stockCounts.Select(n=>(byte)n).ToArray()))throw new InvalidDataException("El padding o las cantidades Gen6 ya fueron modificados.");
            byte[] needle=BitConverter.GetBytes(stockAddress);var refs=new List<int>();
            for(int p=roFile+Aligned(ro);p<=source.Length-4;p+=4)if(source.AsSpan(p,4).SequenceEqual(needle))refs.Add(p);
            if(refs.Count!=1)throw new InvalidDataException("Puntero de inventarios Gen6 ausente o ambiguo.");_pointer=refs[0];
        }
        if(_family==1)
        {
            if((long)_pointer+_shops*4>source.Length)throw new InvalidDataException("Vector de punteros XY truncado.");
            bool relocated=TableOffset(source)!=_stock;bool v2=relocated&&I(source,_cave+4)==2;
            // Accredited vectors: stock; v1 (only the first pointer relocated); v2 (every pointer relocated). A v1 descriptor
            // whose 26 pointers were repaired by the manual tool reparar_tiendas_XY.py carries the v2 vector (the descriptor
            // digest does not cover the vector); the next mart edit migrates it to v2 as for any v1 descriptor.
            int Mismatch(bool complete)
            {
                var counts=complete?Counts(source):stockCounts;uint address=complete?_address:stockAddress;
                for(int i=0;i<_shops;i++)
                {
                    uint expected=relocated&&i==0?_address:address;
                    if(BitConverter.ToUInt32(source,_pointer+i*4)!=expected)return i+1;
                    address=checked(address+(uint)counts[i]*2);
                }
                return 0;
            }
            int bad=Mismatch(v2);
            if(bad!=0&&relocated&&!v2&&Mismatch(true)==0)bad=0;
            if(bad!=0)throw new InvalidDataException("Puntero XY desconocido en tienda "+bad);
        }
    }
    /// <summary>
    /// Reads every inventory by the counts and pointers of the code, without accrediting the layout: a ROM made with another tool may have
    /// changed both. X/Y has a pointer per shop; ORAS only one, for the first.
    /// </summary>
    internal static int[][] Inventories(bool oras,string root,byte[] source,int stock,int shops)
    {
        string path=new[]{"DecryptedExHeader.bin","ExHeader.bin","exheader.bin"}.Select(n=>Path.Combine(root,n)).FirstOrDefault(File.Exists)??throw new InvalidDataException("Falta ExHeader para leer las tiendas.");
        byte[] header=File.ReadAllBytes(path);if(header.Length<64)throw new InvalidDataException("ExHeader truncado.");
        int roFile=Aligned(I(header,24)),data=checked(roFile+Aligned(I(header,40))),counts=stock-(oras?0x236:0x1BA);uint ro=BitConverter.ToUInt32(header,32);
        if(counts<roFile||data>source.Length)throw new InvalidDataException("Layout ExHeader/code.bin incompatible.");
        // The vector: the run of pointers whose second one sits its first count after the first; the original stock address when it was not moved.
        long File_(uint address)=>address<ro?-1:(long)address-ro+roFile;
        bool Vector(int p)
        {
            for(int i=0;i<(oras?1:shops);i++){long at=File_(BitConverter.ToUInt32(source,p+i*4));if(at<roFile||at+source[counts+i]*2>data)return false;}
            return true;
        }
        var found=new List<int>();uint original=checked(ro+(uint)(stock-roFile));int size=oras?4:shops*4;
        for(int p=data;p<=source.Length-size;p+=4)if(BitConverter.ToUInt32(source,p)==original&&Vector(p))found.Add(p);
        if(found.Count==0&&source.AsSpan().IndexOf("DRM6"u8) is >=0 and var cave&&I(source,cave+24) is var moved&&moved>=data&&moved<=source.Length-size&&Vector(moved))found.Add(moved);
        if(found.Count!=1)throw new InvalidDataException("No se localizan los punteros de las tiendas.");
        var rows=new int[shops][];long next=0;
        for(int i=0;i<shops;i++)
        {
            if(i==0||!oras)next=File_(BitConverter.ToUInt32(source,found[0]+i*4));
            int n=source[counts+i];if(next<roFile||next+n*2>data)throw new InvalidDataException("La tienda "+(i+1)+" apunta fuera de su tabla.");
            rows[i]=Enumerable.Range(0,n).Select(k=>(int)BitConverter.ToUInt16(source,(int)next+k*2)).ToArray();next+=n*2;
        }
        return rows;
    }
    internal void ValidateHeader(){if(!SHA256.HashData(File.ReadAllBytes(_headerPath)).SequenceEqual(_headerHash))throw new IOException("ExHeader cambió desde la lectura de tiendas.");}
    internal int[] Counts(byte[] code)=>code.AsSpan(_counts,_shops).ToArray().Select(n=>(int)n).ToArray();
    internal int TableOffset(byte[] code)=>code.AsSpan(_cave,4).SequenceEqual("DRM6"u8)?_cave+64:_stock;
    internal IReadOnlyList<(int Offset,int Length)> MintMutableRanges=>[(_stock,GameMart6Service.CountsXY.Sum()*2),(_counts,_shops),(_pointer,_family==1?_shops*4:4),(_cave,_end-_cave)];
    private byte[] Digest(byte[] code)
    {using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);hash.AppendData(code.AsSpan(_cave,48));hash.AppendData(code.AsSpan(_counts,_shops));hash.AppendData(code.AsSpan(_cave+64,_end-_cave-64));return hash.GetHashAndReset();}
    internal byte[] Build(byte[] source,IReadOnlyList<int[]> rows)
    {
        ValidateHeader();if(rows.Count!=_shops||rows.Any(r=>r.Length<1||r.Length>MaxItemsPerShop||r.Any(i=>i<0||i>ushort.MaxValue))||rows.Sum(r=>r.Length)>Capacity)throw new InvalidDataException($"Inventario fuera de capacidad: máximo {MaxItemsPerShop} por tienda y {Capacity} en total.");
        int old=TableOffset(source);var oldCounts=Counts(source);bool changed=false;
        for(int i=0;i<_shops;i++){if(rows[i].Length!=oldCounts[i]||!rows[i].SequenceEqual(Enumerable.Range(0,oldCounts[i]).Select(n=>(int)BitConverter.ToUInt16(source,old+n*2))))changed=true;old+=oldCounts[i]*2;}
        if(!changed&&!_upgradePointers)return (byte[])source.Clone();
        if(TableOffset(source)==_stock&&rows.Select(r=>r.Length).SequenceEqual(oldCounts))
        {
            byte[] fixedSize=(byte[])source.Clone();int at=_stock;
            foreach(var row in rows)foreach(int item in row){BitConverter.GetBytes((ushort)item).CopyTo(fixedSize,at);at+=2;}
            return fixedSize;
        }
        byte[] next=(byte[])source.Clone();Array.Clear(next,_cave,_end-_cave);"DRM6"u8.CopyTo(next.AsSpan(_cave));
        int[] meta=[_family==1?2:1,_family,_end-_cave,_stock,_counts,_pointer,_cave+64,Capacity,0,unchecked((int)_address),rows.Sum(r=>r.Length)];
        for(int i=0;i<meta.Length;i++)BitConverter.GetBytes(meta[i]).CopyTo(next,_cave+4+i*4);
        BitConverter.GetBytes(_address).CopyTo(next,_pointer);int cursor=_cave+64;
        if(_family==1){uint address=_address;for(int i=0;i<_shops;i++){BitConverter.GetBytes(address).CopyTo(next,_pointer+i*4);address=checked(address+(uint)rows[i].Length*2);}}
        for(int i=0;i<_shops;i++){next[_counts+i]=(byte)rows[i].Length;foreach(int item in rows[i]){BitConverter.GetBytes((ushort)item).CopyTo(next,cursor);cursor+=2;}}
        Digest(next).AsSpan(0,16).CopyTo(next.AsSpan(_cave+48));return next;
    }
}
