#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NX;

/// <summary>One route of the evolution template (the CSV of the 3DS «Template de evoluciones»). Form is the target form.</summary>
public sealed record SwordShieldEvolutionRoute(int Source,int Target,int Method,int Level,int Argument,int Form);

/// <summary>
/// The 3DS evolution template for Sword/Shield (parity E03/E04): every route is added, or updated when the species already evolves into the
/// same target by the same method; the original routes are kept. Routes whose species are not in the game are left out and reported.
/// </summary>
public static class SwordShieldEvolutionTemplate
{
    private const string Folder="bin/pml/evolution/";
    private const int Slots=9,SlotSize=8;
    public static string PathOf(int index)=>Folder+"evo_"+index.ToString("000",System.Globalization.CultureInfo.InvariantCulture)+".bin";
    public static SwordShieldDataResult Apply(IReadOnlyDictionary<string,byte[]> files,byte[] personal,IReadOnlyList<SwordShieldEvolutionRoute> routes,List<string>? skipped=null)
    {
        if(routes.Count==0)throw new InvalidDataException("El template no contiene evoluciones.");
        var present=new SwordShieldPersonalTable(personal).Entries().Where(e=>e.Form==0&&e.Species>0).Select(e=>e.Species).ToHashSet();
        var output=new Dictionary<string,byte[]>(StringComparer.Ordinal);var changes=new List<SwordShieldDataChange>();
        foreach(var group in routes.GroupBy(r=>r.Source).OrderBy(g=>g.Key))
        {
            foreach(var r in group)
                if(r.Method is <1 or >49||r.Level is <0 or >100||r.Argument is <0 or >65535||r.Form is <-1 or >255||r.Target is <1 or >898)throw new InvalidDataException($"Ruta de evolución inválida: {r.Source} → {r.Target}.");
            var usable=group.Where(r=>present.Contains(r.Source)&&present.Contains(r.Target)).ToArray();
            foreach(var r in group.Except(usable))skipped?.Add($"{r.Source} → {r.Target}: la especie no está en este juego.");
            if(usable.Length==0)continue;
            string path=PathOf(group.Key);
            if(!files.TryGetValue(path,out var original)||original.Length!=Slots*SlotSize)throw new InvalidDataException("Falta la tabla de evolución de la especie "+group.Key+".");
            var data=(byte[])original.Clone();
            int U16(int slot,int at)=>BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(slot*SlotSize+at));
            // The original 3DS normalizer removes its two known historical mistakes.
            for(int s=0;s<Slots;s++)if(group.Key==356&&U16(s,4)==477&&U16(s,0)==4||group.Key==370&&U16(s,4)==594&&U16(s,0)==1)data.AsSpan(s*SlotSize,SlotSize).Clear();
            foreach(var r in usable)
            {
                int slot=Enumerable.Range(0,Slots).FirstOrDefault(s=>U16(s,4)==r.Target&&U16(s,0)==r.Method&&(r.Method!=8||U16(s,2)==r.Argument),-1);
                if(slot<0)slot=Enumerable.Range(0,Slots).FirstOrDefault(s=>U16(s,0)==0,-1);
                if(slot<0)throw new InvalidDataException($"La especie {r.Source} ya tiene sus nueve rutas ocupadas. No se sobrescribió ninguna evolución.");
                var at=data.AsSpan(slot*SlotSize,SlotSize);
                BinaryPrimitives.WriteUInt16LittleEndian(at,(ushort)r.Method);BinaryPrimitives.WriteUInt16LittleEndian(at[2..],(ushort)r.Argument);
                BinaryPrimitives.WriteUInt16LittleEndian(at[4..],(ushort)r.Target);at[6]=(byte)Math.Max(0,r.Form);at[7]=(byte)r.Level;
            }
            for(int s=0;s<Slots;s++)
            {
                int o=s*SlotSize;string location=group.Key+" / "+s;
                void Field(string name,int before,int after){if(before!=after)changes.Add(new(path,location,name,before,after));}
                Field("Método",BinaryPrimitives.ReadUInt16LittleEndian(original.AsSpan(o)),U16(s,0));Field("Argumento",BinaryPrimitives.ReadUInt16LittleEndian(original.AsSpan(o+2)),U16(s,2));
                Field("Especie",BinaryPrimitives.ReadUInt16LittleEndian(original.AsSpan(o+4)),U16(s,4));Field("Forma",original[o+6],data[o+6]);Field("Nivel",original[o+7],data[o+7]);
            }
            if(!data.AsSpan().SequenceEqual(original))output[path]=data;
        }
        return new SwordShieldDataResult(output,changes);
    }
}
