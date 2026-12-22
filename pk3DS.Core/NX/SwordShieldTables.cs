#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;

namespace pk3DS.Core.NX;

/// <summary>A whole trainer: the 20 bytes of its header and the 32 of each Pokémon, in hexadecimal. The team may be larger or smaller than the original.</summary>
public sealed record SwordShieldTrainerRow(string Header,IReadOnlyList<string> Team);

/// <summary>
/// Whole records of the tables whose shape an edit by cells cannot express: teams of another size, evolutions a species did not have, and
/// the compatibility of every machine (78 000 cells in a few KB). One part per action.
/// </summary>
public sealed record SwordShieldTableValues
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyDictionary<int,SwordShieldTrainerRow>? Trainers {get;init;}
    /// <summary>Personal entry → bits of TM (100), TR (100), tutor (8) and Isle of Armor tutor (18): 13+13+1+3 bytes.</summary>
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyDictionary<int,string>? Machines {get;init;}
    /// <summary>Species entry → its nine rows of 8 bytes.</summary>
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyDictionary<int,string>? Evolutions {get;init;}
    [JsonIgnore] public SwordShieldDataSection Section=>(Trainers,Machines,Evolutions) switch
    {
        ({Count:>0},null,null)=>SwordShieldDataSection.TrainerTeams,(null,{Count:>0},null)=>SwordShieldDataSection.Machines,(null,null,{Count:>0})=>SwordShieldDataSection.Evolutions,
        _=>throw new InvalidDataException("La acción de tablas debe llevar una sola tabla con datos."),
    };
}

public static class SwordShieldTables
{
    private static readonly (int Offset,int Bits)[] MachineFields=[(0x28,100),(0x3C,100),(0x38,8),(0xA8,18)];
    public const int HeaderSize=20,PokemonSize=32,EvolutionSize=72,MachineSize=30;
    public static string TeamPath(int id)=>$"bin/trainer/trainer_poke/trainer_poke_{id:000}.bin";
    public static string HeaderPath(int id)=>$"bin/trainer/trainer_data/trainer_data_{id:000}.bin";
    public static string EvolutionPath(int id)=>$"bin/pml/evolution/evo_{id:000}.bin";

    public static SwordShieldTrainerRow Trainer(ReadOnlySpan<byte> header,byte[] team)
    {
        if(header.Length!=HeaderSize||header[3]>6||team.Length<header[3]*PokemonSize)throw new InvalidDataException("Entrenador incompatible.");
        return new(Convert.ToHexString(header),Enumerable.Range(0,header[3]).Select(i=>Convert.ToHexString(team,i*PokemonSize,PokemonSize)).ToArray());
    }
    public static string Machines(ReadOnlySpan<byte> personal,int entry)
    {
        var bytes=new byte[MachineSize];int to=0;
        foreach(var (offset,bits) in MachineFields){int n=(bits+7)/8;for(int i=0;i<n;i++)bytes[to++]=(byte)(personal[entry*SwordShieldPersonalTable.EntrySize+offset+i]&Mask(bits,i));}
        return Convert.ToHexString(bytes);
    }
    private static int Mask(int bits,int index)=>bits-index*8>=8?0xFF:(1<<(bits-index*8))-1;
    private static byte[] Hex(string text,int size)
    {
        byte[] bytes;try{bytes=Convert.FromHexString(text??"");}catch(FormatException){throw new InvalidDataException("Los datos de la tabla no son válidos.");}
        return bytes.Length==size?bytes:throw new InvalidDataException("Un registro de la tabla tiene otro tamaño.");
    }

    /// <summary>Writes the records and reads the section again with the checks of its editor: ranges, species, forms and moves.</summary>
    public static SwordShieldDataResult Apply(SwordShieldTableValues values,IReadOnlyDictionary<string,byte[]> files,byte[] personal)
    {
        var section=values.Section;var result=new Dictionary<string,byte[]>(StringComparer.Ordinal);byte[] entries=personal;
        void Put(string path,byte[] data)
        {
            if(!files.TryGetValue(path,out var was))throw new InvalidDataException("La tabla no existe en el juego: "+path);
            if(!was.AsSpan().SequenceEqual(data))result[path]=data;
        }
        foreach(var (id,row) in values.Trainers??new Dictionary<int,SwordShieldTrainerRow>())
        {
            byte[] header=Hex(row.Header,HeaderSize);
            if(row.Team.Count is <1 or >6||header[3]!=row.Team.Count)throw new InvalidDataException("Equipo de tamaño inválido en el entrenador "+id+".");
            if(header[2]>1)throw new InvalidDataException("Modo de combate inválido en el entrenador "+id+".");
            Put(HeaderPath(id),header);Put(TeamPath(id),row.Team.SelectMany(p=>Hex(p,PokemonSize)).ToArray());
        }
        foreach(var (id,row) in values.Evolutions??new Dictionary<int,string>())Put(EvolutionPath(id),Hex(row,EvolutionSize));
        if(values.Machines is {} machines)
        {
            entries=(byte[])personal.Clone();var table=new SwordShieldPersonalTable(personal);
            foreach(var (id,row) in machines)
            {
                if(!table.Read(id).Present)throw new InvalidDataException("La entrada "+id+" no está en el juego.");
                byte[] bytes=Hex(row,MachineSize);int from=0;
                foreach(var (offset,bits) in MachineFields)for(int i=0;i<(bits+7)/8;i++)
                {int at=id*SwordShieldPersonalTable.EntrySize+offset+i,mask=Mask(bits,i);entries[at]=(byte)(entries[at]&~mask|bytes[from++]&mask);}
            }
            if(!entries.AsSpan().SequenceEqual(personal))result[SwordShieldDataEditor.PersonalPath]=entries;
        }
        var combined=files.ToDictionary(p=>p.Key,p=>p.Value);foreach(var p in result)combined[p.Key]=p.Value;
        var before=SwordShieldDataEditor.Read(section,files,personal).ToDictionary(c=>c.Key);var after=SwordShieldDataEditor.Read(section,combined,entries);
        SwordShieldDataEditor.CheckSpecies(after.Where(c=>result.ContainsKey(c.Resource)),personal);
        var changes=new List<SwordShieldDataChange>();
        foreach(var c in after){int was=before.Remove(c.Key,out var old)?old.Value:0;if(was!=c.Value)changes.Add(new(c.Resource,c.Location,c.Field,was,c.Value));}
        changes.AddRange(before.Values.Where(c=>c.Value!=0).Select(c=>new SwordShieldDataChange(c.Resource,c.Location,c.Field,c.Value,0)));
        foreach(int id in values.Trainers?.Keys??[])if(result.TryGetValue(HeaderPath(id),out var now))
            for(int i=0;i<HeaderSize;i++)if(files[HeaderPath(id)][i]!=now[i])changes.Add(new(HeaderPath(id),id+" / 0",HeaderField(i),files[HeaderPath(id)][i],now[i]));
        // Bytes no editor shows still make a change, so the operation is never taken as empty.
        foreach(var p in result)if(!changes.Any(c=>c.Resource==p.Key))changes.Add(new(p.Key,"0 / 0","Otros datos",0,1));
        return new(result,changes);
    }
    private static string HeaderField(int i)=>i switch{0 or 1=>"Clase ("+(i+1)+")",2=>"Modo de combate",3=>"Pokémon del equipo",>=4 and <=11=>"Objeto "+((i-4)/2+1)+" ("+((i-4)%2+1)+")",12=>"IA",_=>"Dato "+i};
}
