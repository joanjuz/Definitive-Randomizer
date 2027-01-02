#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
namespace pk3DS.Core.NX;

/// <summary>
/// The Battle Tower: 177 trainers, each with the numbers of the Pokémon it chooses from, and the list of those Pokémon. A row of the list leaves
/// out what is zero, so giving it one of those values moves the row to the end of the file with all its values written.
/// </summary>
public static class SwordShieldTower
{
    public const string PokemonPath="bin/field/param/battle_tower/battle_tower_poke_table.bin",TrainerPath="bin/field/param/battle_tower/battle_tower_trainer_table.bin";
    /// <summary>First entry of the Pokémon; the ones before are the trainers.</summary>
    public const int FirstPokemon=1000;
    public const string Choice="Pokémon";
    internal const string Iv="IV (iguales en las seis estadísticas)";
    private const int Fields=26,Talent=15,Stats=6,Number=11,Bytes=16,Size=80;
    private static readonly (int Field,string Name,int Min,int Max)[] Shown=
    [
        (10,"Especie",1,898),(7,"Forma",0,127),(13,"Naturaleza",0,24),(9,"Objeto equipado",0,1607),(22,"Movimiento 1",0,826),(23,"Movimiento 2",0,826),(24,"Movimiento 3",0,826),(25,"Movimiento 4",0,826),(Talent,Iv,0,31),
        (4,"EV PS",0,1),(1,"EV Ataque",0,1),(2,"EV Defensa",0,1),(5,"EV Ataque Especial",0,1),(6,"EV Defensa Especial",0,1),(0,"EV Velocidad",0,1),
    ];
    private static int Width(int field)=>field is <=8 or 14?1:4;
    private static int Value(SwitchFlatBuffer fb,int row,int field){int at=fb.Field(row,field,Width(field));return at<0?0:Width(field)==1?fb.Data[at]:fb.I32(at);}
    private static int[] Rows(SwitchFlatBuffer fb)
    {
        int[] rows=fb.Tables(fb.Root,0,true);if(rows.Length is 0 or >5000)throw new InvalidDataException("Lista de Pokémon de la Torre Batalla incompatible.");
        for(int i=0;i<rows.Length;i++)
            if(fb.U16(rows[i]-fb.I32(rows[i]))>4+Fields*2||Value(fb,rows[i],Number)!=i||Enumerable.Range(1,Stats-1).Any(s=>Value(fb,rows[i],Talent+s)!=Value(fb,rows[i],Talent)))throw new InvalidDataException("Pokémon de la Torre Batalla incompatible.");
        return rows;
    }
    internal static IEnumerable<SwordShieldDataCell> Cells(byte[] trainers,byte[] pokemon,int? only)
    {
        var sets=new SwitchFlatBuffer(pokemon);int[] rows=Rows(sets);var people=new SwitchFlatBuffer(trainers);int[] who=people.Tables(people.Root,0,true);if(who.Length is 0 or >=FirstPokemon)throw new InvalidDataException("Entrenadores de la Torre Batalla incompatibles.");
        for(int i=0;i<who.Length;i++)
        {
            int[] choices=people.Vector(who[i],5,2,true);if(only is not null&&only!=i)continue;
            for(int slot=0;slot<choices.Length;slot++)yield return new(TrainerPath,i,slot,Choice,people.U16(choices[slot]),0,rows.Length-1,choices[slot],2);
        }
        for(int i=0;i<rows.Length;i++)
            if(only is null||only==FirstPokemon+i)foreach(var (field,name,min,max) in Shown)yield return new(PokemonPath,FirstPokemon+i,0,name,Value(sets,rows[i],field),min,max,i*Fields+field,-1);
    }
    /// <summary>Class of each trainer, by the numbers of the trainer classes of the game.</summary>
    public static IReadOnlyList<int> Classes(byte[] trainers){var fb=new SwitchFlatBuffer(trainers);return [..fb.Tables(fb.Root,0,true).Select(t=>fb.Field(t,3,2) is >=0 and var at?fb.U16(at):0)];}

    /// <summary>Writes values by row and field: in their place when the row has them all.</summary>
    internal static byte[] Patch(byte[] source,IReadOnlyDictionary<int,int> changes)
    {
        var fb=new SwitchFlatBuffer(source);int[] rows=Rows(fb);int list=fb.Vector(fb.Root,0,4,true)[0];
        var output=new List<byte>(fb.Data);int schema=-1;var bytes=fb.Data;
        foreach(var row in changes.GroupBy(c=>c.Key/Fields).OrderBy(g=>g.Key))
        {
            var values=row.ToDictionary(c=>c.Key%Fields,c=>c.Value);if(values.Remove(Talent,out int talent))for(int s=0;s<Stats;s++)values[Talent+s]=talent;
            int at=rows[row.Key];
            if(values.All(v=>v.Value==Value(fb,at,v.Key)||fb.Field(at,v.Key,Width(v.Key))>=0))
            {
                foreach(var (field,value) in values)if(fb.Field(at,field,Width(field)) is >=0 and var place)if(Width(field)==1)output[place]=(byte)value;else Put(output,place,value);
                continue;
            }
            int[] all=[..Enumerable.Range(0,Fields).Select(f=>values.GetValueOrDefault(f,Value(fb,at,f)))];
            while(output.Count%4!=0)output.Add(0);
            if(schema<0)
            {
                schema=output.Count;output.AddRange(new byte[4+Fields*2]);Short(output,schema,4+Fields*2);Short(output,schema+2,Size);for(int f=0;f<Fields;f++)Short(output,schema+4+f*2,Place(f));
                while(output.Count%4!=0)output.Add(0);
            }
            int moved=output.Count;output.AddRange(new byte[Size]);Put(output,moved,moved-schema);for(int f=0;f<Fields;f++)if(Width(f)==1)output[moved+Place(f)]=(byte)all[f];else Put(output,moved+Place(f),all[f]);
            Put(output,list+row.Key*4,moved-(list+row.Key*4));
        }
        bytes=[..output];_=Rows(new SwitchFlatBuffer(bytes));return bytes;
    }
    // The ten small values first, then the others: four bytes of the reference to the schema and what is left to align.
    private static int Place(int field)=>field<=8?4+field:field==14?13:Bytes+4*(field<14?field-9:field-10);
    private static void Put(List<byte> data,int at,int value){for(int i=0;i<4;i++)data[at+i]=(byte)(value>>8*i);}
    private static void Short(List<byte> data,int at,int value){data[at]=(byte)value;data[at+1]=(byte)(value>>8);}
    internal static void Check(IEnumerable<SwordShieldDataCell> after,IReadOnlySet<string> edited)
    {
        foreach(var row in after.Where(c=>c.Field.StartsWith("Movimiento ",StringComparison.Ordinal)).GroupBy(c=>c.Entry))
            if(row.Any(c=>edited.Contains(c.Key))&&row.All(c=>c.Value==0))throw new InvalidDataException($"Torre Batalla · Pokémon {row.Key-FirstPokemon:000}: necesita al menos un movimiento.");
    }
}
