using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace pk3DS.Core.NX;

/// <summary>
/// In-game trades of Sword/Shield 1.3.2 that accept any Pokémon.
/// <para>RomFS: every record of field_trade.bin asks for species 0 and form 255, the wildcards of the game's own box filter
/// (species 0 skips the species test; form 255 becomes the internal 28, which skips the form test). Nature (25) and gender (0) are
/// already wildcards and are not touched; nor is the offered Pokémon.</para>
/// <para>ExeFS: the filter (.text 0xAC8500, same address and bytes in both games) rejects eggs and corrupt data only after a non-zero
/// species; with the wildcard it would let them through. Two instructions are swapped (.text 0xAC872C) so the rejection always comes
/// first: with a species the result is identical to the original; with the wildcard eggs and corrupt data stay rejected.</para>
/// </summary>
public static class SwordShieldTradeAnyMon
{
    public const string Algorithm="swsh-trade-any-v1";
    public const string Path="bin/script_event_data/field_trade.bin";
    public const int TextOffset=0xAC872C;
    private static readonly byte[] Original={0xF6,0x00,0x00,0x34,0x15,0x1B,0x00,0x37}; // cbz w22,#0xAC8748 ; tbnz w21,#0,#0xAC8A90
    private static readonly byte[] Patch={0x35,0x1B,0x00,0x37,0xD6,0x00,0x00,0x34};    // tbnz w21,#0,#0xAC8A90 ; cbz w22,#0xAC8748
    private const int RequiredForm=17,RequiredSpecies=18,AnyForm=255;

    public static bool Supports(string titleId)=>SwordShieldExeFs.Supports(titleId);
    public static byte[] Build(string titleId,ReadOnlySpan<byte> main)=>SwordShieldExeFs.Build(titleId,main,TextOffset,Original,Patch,"Aceptar cualquier Pokémon en los intercambios","El filtro de intercambios no tiene los bytes esperados; no se aplica el parche.");
    public static byte[] Ips()=>SwordShieldExeFs.Ips(TextOffset,Patch);

    /// <summary>Returns field_trade.bin with every record asking for any Pokémon. A record without one of the two fields is copied to the end with a vtable that has it (the records only hold scalars).</summary>
    public static byte[] AcceptAny(byte[] fieldTrade)
    {
        var fb=new SwitchFlatBuffer(fieldTrade);var data=new List<byte>(fieldTrade);
        int vector=fb.Field(fb.Root,0,4);if(vector<0)throw new InvalidDataException("field_trade.bin sin tabla de intercambios.");vector=fb.Reference(vector);int count=fb.I32(vector);
        if(count<=0||count>256)throw new InvalidDataException("Número de intercambios inesperado.");
        for(int i=0;i<count;i++)
        {
            int slot=vector+4+4*i,table=fb.Reference(slot);
            int vtable=table-fb.I32(table);int vlen=fb.U16(vtable),tlen=fb.U16(vtable+2);int fields=(vlen-4)/2;
            int Offset(int f)=>f<fields?fb.U16(vtable+4+2*f):0;
            int form=Offset(RequiredForm),species=Offset(RequiredSpecies);
            if(form!=0&&species!=0){Set(data,table+form,new byte[]{AnyForm});Set(data,table+species,new byte[4]);continue;}
            // Copy: new vtable, then the table at the same alignment (mod 8) with the missing fields appended.
            int newFields=Math.Max(fields,RequiredSpecies+1);var offsets=new int[newFields];for(int f=0;f<fields;f++)offsets[f]=Offset(f);
            var body=new List<byte>(fieldTrade.AsSpan(table,tlen).ToArray());
            if(species==0){while(body.Count%4!=0)body.Add(0);offsets[RequiredSpecies]=body.Count;body.AddRange(new byte[4]);}else Set(body,species,new byte[4]);
            if(form==0){offsets[RequiredForm]=body.Count;body.Add(AnyForm);}else Set(body,form,new byte[]{AnyForm});
            while(body.Count%4!=0)body.Add(0);
            while(data.Count%2!=0)data.Add(0);
            int newVtable=data.Count;var vt=new byte[4+2*newFields];BinaryPrimitives.WriteUInt16LittleEndian(vt,(ushort)vt.Length);BinaryPrimitives.WriteUInt16LittleEndian(vt.AsSpan(2),(ushort)body.Count);
            for(int f=0;f<newFields;f++)BinaryPrimitives.WriteUInt16LittleEndian(vt.AsSpan(4+2*f),(ushort)offsets[f]);
            data.AddRange(vt);while(data.Count%8!=table%8)data.Add(0);
            int newTable=data.Count;var head=new byte[4];BinaryPrimitives.WriteInt32LittleEndian(head,newTable-newVtable);for(int b=0;b<4;b++)body[b]=head[b];
            data.AddRange(body);var link=new byte[4];BinaryPrimitives.WriteInt32LittleEndian(link,newTable-slot);Set(data,slot,link);
        }
        while(data.Count%8!=0)data.Add(0);
        var result=data.ToArray();Verify(fieldTrade,result);return result;
    }

    /// <summary>Reopens the result: every record asks for species 0 and form 255, and every other field reads as before.</summary>
    public static void Verify(byte[] original,byte[] result)
    {
        var a=new SwitchFlatBuffer(original);var b=new SwitchFlatBuffer(result);
        int[] ta=a.Tables(a.Root,0,true),tb=b.Tables(b.Root,0,true);if(ta.Length!=tb.Length)throw new InvalidDataException("Cambió el número de intercambios.");
        for(int i=0;i<ta.Length;i++)
        {
            if(b.Field(tb[i],RequiredSpecies,4) is var s&&(s<0||b.I32(s)!=0))throw new InvalidDataException("Especie pedida sin comodín en el intercambio "+i+".");
            if(b.Field(tb[i],RequiredForm,1) is var f&&(f<0||b.Data[f]!=AnyForm))throw new InvalidDataException("Forma pedida sin comodín en el intercambio "+i+".");
            for(int field=0;field<35;field++)
            {
                if(field is RequiredForm or RequiredSpecies)continue;
                int fa=Safe(a,ta[i],field),fbb=Safe(b,tb[i],field);int width=Width(field);
                byte[] va=fa<0?new byte[width]:a.Data.AsSpan(fa,width).ToArray(),vb=fbb<0?new byte[width]:b.Data.AsSpan(fbb,width).ToArray();
                if(!va.AsSpan().SequenceEqual(vb))throw new InvalidDataException($"Cambió el campo {field} del intercambio {i}.");
            }
        }
    }
    private static int Safe(SwitchFlatBuffer fb,int table,int field){try{return fb.Field(table,field,Width(field));}catch(InvalidDataException){return -1;}}
    // EncounterTrade (pkNX schema): widths of the scalar fields 0–36.
    private static int Width(int field)=>field switch{4 or 9 or 15=>8,2 or 3 or 6 or 8 or 10 or 18 or 19 or 21 or 22=>4,12 or 31 or 32 or 33 or 34=>2,_=>1};
    private static void Set(List<byte> data,int at,byte[] value){for(int i=0;i<value.Length;i++)data[at+i]=value[i];}
}
