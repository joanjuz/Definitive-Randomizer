using System;
using System.IO;
using System.Collections.Generic;
using System.Buffers.Binary;
using System.Text;
using System.Linq;
namespace pk3DS.Core.NX;
// SWSH message format: kwsch/pkNX TextFile (GPL-3.0). Lines that do not change keep their bytes.
public static class SwordShieldText
{
    public static IReadOnlyList<string> Read(byte[] data)
    {
        if(data.Length<16||BinaryPrimitives.ReadUInt16LittleEndian(data)!=1||BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8))!=0)throw new InvalidDataException("Banco de nombres no compatible.");
        int count=BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2)),size=checked((int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4))),section=checked((int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12)));
        if(section<16||size<4||section>data.Length-size||section+size!=data.Length||BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(section))!=size||count>(size-4)/8)throw new InvalidDataException("Banco de nombres truncado.");
        var names=new List<string>();
        for(int line=0;line<count;line++)
        {
            int d=section+4+line*8,offset=BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(d)),words=BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(d+4));
            if(offset<4+count*8||offset>size-words*2)throw new InvalidDataException("Nombre fuera del banco.");
            ushort key=unchecked((ushort)(0x7C89+line*0x2983));var text=new StringBuilder();
            for(int w=0;w<words;w++){ushort c=(ushort)(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(section+offset+w*2))^key);key=(ushort)((key<<3)|(key>>13));if(c==0)break;if(c==0x10||c>=0xBDFF&&c<=0xBE02){text.Clear();break;}text.Append((char)c);}names.Add(text.ToString());
        }
        return names.AsReadOnly();
    }
    /// <summary>Every line as the editor shows it (<see cref="TextCodes"/>).</summary>
    public static IReadOnlyList<string> Lines(byte[] data)
    {
        var lines=new List<string>();foreach(var units in Units(data)){int end=End(units);lines.Add(TextCodes.Switch.Show(units[..end]));}
        return lines.AsReadOnly();
    }
    /// <summary>The file with these lines changed. The number of lines, their order, their flags and the other lines stay as they are.</summary>
    public static byte[] Replace(byte[] data,IReadOnlyDictionary<int,string> changes)
    {
        _=Read(data);int section=(int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12)),count=BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2));
        if(changes.Keys.Any(l=>l<0||l>=count))throw new ArgumentOutOfRangeException(nameof(changes),"Línea de texto fuera del archivo.");
        var old=Units(data).ToArray();var output=new MemoryStream();output.Write(data,0,section);var table=new byte[4+count*8];data.AsSpan(section,table.Length).CopyTo(table);output.Write(table);
        for(int line=0;line<count;line++)
        {
            int d=4+line*8,offset=BinaryPrimitives.ReadInt32LittleEndian(table.AsSpan(d)),words=BinaryPrimitives.ReadUInt16LittleEndian(table.AsSpan(d+4));byte[] raw;
            if(changes.TryGetValue(line,out var text))
            {
                var units=TextCodes.Switch.Parse(text);units.Add(0);
                // The two Japanese versions of a line fill the shorter one with zeros, so that both take the same room.
                if(old[line] is var was&&End(was)<was.Length-1)while(units.Count<was.Length)units.Add(0);
                if(units.Count>ushort.MaxValue)throw new InvalidDataException("La línea es demasiado larga.");
                raw=new byte[units.Count*2];Crypt(units,line,raw);
            }
            else raw=data.AsSpan(section+offset,words*2).ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(table.AsSpan(d),(int)output.Position-section);BinaryPrimitives.WriteUInt16LittleEndian(table.AsSpan(d+4),(ushort)(raw.Length/2));
            output.Write(raw);if(raw.Length%4==2)output.Write([0,0]);
        }
        byte[] result=output.ToArray();int size=result.Length-section;BinaryPrimitives.WriteInt32LittleEndian(table,size);table.CopyTo(result,section);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4),size);
        var back=Lines(result);foreach(var (line,text) in changes)if(back[line]!=text)throw new InvalidDataException("El texto no se puede guardar tal como está escrito: "+text);
        return result;
    }
    private static void Crypt(List<ushort> units,int line,byte[] raw)
    {ushort key=unchecked((ushort)(0x7C89+line*0x2983));for(int w=0;w<units.Count;w++){BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(w*2),(ushort)(units[w]^key));key=(ushort)((key<<3)|(key>>13));}}
    // The terminator; the arguments of a code can be zero too.
    private static int End(ushort[] units){int i=0;while(i<units.Length&&units[i]!=0)i+=units[i]==0x10&&i+2<units.Length?units[i+1]+2:1;return Math.Min(i,units.Length);}
    private static IEnumerable<ushort[]> Units(byte[] data)
    {
        _=Read(data);int count=BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2)),section=(int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12));
        for(int line=0;line<count;line++)
        {
            int d=section+4+line*8,offset=BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(d));var units=new ushort[BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(d+4))];ushort key=unchecked((ushort)(0x7C89+line*0x2983));
            for(int w=0;w<units.Length;w++){units[w]=(ushort)(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(section+offset+w*2))^key);key=(ushort)((key<<3)|(key>>13));}
            yield return units;
        }
    }
}
