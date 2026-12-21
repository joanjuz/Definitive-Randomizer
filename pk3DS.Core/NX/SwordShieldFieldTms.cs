#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace pk3DS.Core.NX;

public sealed record SwordShieldFieldTmLocation(string Area,int Zone,int Index,ulong Hash,int? Item,int Offset,int Member,string Protection)
{
    public string Key=>$"{Area}/{Zone}/{Index}";
    public bool Eligible=>Protection.Length==0;
}
public sealed record SwordShieldFieldTmInventory(IReadOnlyList<SwordShieldFieldTmLocation> Locations,IReadOnlyList<int> Pool,IReadOnlyDictionary<int,ulong> Hashes);
public sealed record SwordShieldFieldTmReport(string Algorithm,uint Seed,int Eligible,int Modified,int Protected,IReadOnlyList<string> Areas,IReadOnlyList<int> Pool,IReadOnlyDictionary<string,string> Dependencies);

/// <summary>Known yellow field placements only. Schema/provenance: pkNX SWSH (GPL-3.0).
/// MT item IDs are distinct from move IDs and TRs. No edits to general item legality.</summary>
public static class SwordShieldFieldTms
{
    public const string Algorithm="swsh-field-tms-splitmix64-v1";
    public const string YellowModel="bin/field/model/unit_obj/unit_obj_itemyel01/unit_obj_itemyel01";
    private const ulong EmptyHash=0xCBF29CE484222645UL;
    // Independently inventoried in Sword and Shield 1.3.2. Unreviewed/DLC/event placements stay protected.
    private static readonly HashSet<string> ReviewedLocations=new(("a_0101/3/3 a_0101/5/2 a_0201/0/3 a_0201/1/1 a_0201/1/3 a_0301/0/3 a_0301/1/0 a_0301/1/2 a_0301/2/3 a_0401/0/3 a_0501/0/1 a_0601/0/1 a_0601/0/2 a_0601/1/1 a_0701/0/0 a_0801/0/2 a_0802/0/4 a_0802/0/5 a_0901/0/0 a_0901/2/1 a_0901/4/3 a_1106/0/0 a_1201/2/0 a_d0101/1/4 a_d0201/0/3 a_d0302/0/2 a_d0302/0/3 a_d0401/0/0 a_d0401/0/3 a_wr0101/1/0 a_wr0101/6/0 a_wr0101/8/0 a_wr0101/10/0 a_wr0101/11/0 a_wr0101/13/0 a_wr0101/17/0").Split(' '),StringComparer.Ordinal);
    public static bool IsTm(int id)=>id is >=328 and <=419 or >=618 and <=620 or >=690 and <=693 or 1230;
    public static string Label(int id)=>IsTm(id)?$"MT{(id==1230?0:id<=419?id-327:id<=620?id-525:id-594):00}":$"Objeto {id}";
    public static SwordShieldFieldTmInventory Inventory(byte[] placement,byte[] hashes)
    {
        if(hashes.Length<4)throw new InvalidDataException("Tabla de hashes MT truncada.");
        int count=BinaryPrimitives.ReadInt32LittleEndian(hashes);
        if(count<0||count>100000||hashes.Length!=4L+count*16L)throw new InvalidDataException("Tabla de hashes MT incompatible.");
        var forward=new Dictionary<ulong,HashSet<int>>();var reverse=new Dictionary<int,HashSet<ulong>>();
        for(int n=0;n<count;n++)
        {
            int at=4+n*16;ulong h=BinaryPrimitives.ReadUInt64LittleEndian(hashes.AsSpan(at));int id=BinaryPrimitives.ReadInt32LittleEndian(hashes.AsSpan(at+8));
            if(!forward.TryGetValue(h,out var ids))forward[h]=ids=new();ids.Add(id);
            if(!reverse.TryGetValue(id,out var hs))reverse[id]=hs=new();hs.Add(h);
        }
        var map=reverse.Where(p=>IsTm(p.Key)&&p.Value.Count==1&&forward[p.Value.Single()].Count==1).OrderBy(p=>p.Key).ToDictionary(p=>p.Key,p=>p.Value.Single());
        var pack=new SwitchGfPack(placement);int names=pack.Find("AreaNameHashTable.tbl");if(names<0)throw new InvalidDataException("Falta AreaNameHashTable.tbl para MT.");
        var locations=new List<SwordShieldFieldTmLocation>();var firstHashReferences=new Dictionary<(int Member,int Offset),int>();var areaNames=SwitchGfPack.AreaNames(pack.Read(names));
        if(areaNames.Distinct(StringComparer.Ordinal).Count()!=areaNames.Count)throw new InvalidDataException("Áreas MT duplicadas.");
        foreach(string area in areaNames)
        {
            int member=pack.Find(area+".bin");if(member<0)continue;var fb=new SwitchFlatBuffer(pack.Read(member));int zi=0;var visited=new HashSet<int>();
            foreach(int zone in fb.Tables(fb.Root,0,true))
            {
                int index=0;
                foreach(int holder in fb.Tables(zone,6))
                {
                    int item=fb.Table(holder,0);if(item<0)throw new InvalidDataException("Ubicación MT sin tabla.");
                    string model=fb.String(item,2);int current=index++;
                    var flags=fb.Vector(item,6,8,model==YellowModel);int at=flags.FirstOrDefault(-1);
                    if(at>=0){var reference=(member,at);firstHashReferences[reference]=firstHashReferences.GetValueOrDefault(reference)+1;}
                    if(model!=YellowModel)continue;
                    ulong hash=at<0?0:fb.U64(at);
                    int? id=forward.TryGetValue(hash,out var ids)&&ids.Count==1?ids.Single():null;
                    string protection=at<0?"Vector Flags vacío":id is null?"Hash desconocido o ambiguo":!IsTm(id.Value)?"No es MT (DT u otro objeto)":!map.ContainsKey(id.Value)?"Resolución inversa ambigua":"";
                    string key=$"{area}/{zi}/{current}";
                    if(protection.Length==0&&!ReviewedLocations.Contains(key))protection="Ubicación/área no acreditada (incluye DLC)";
                    // Fail closed for nonstandard event data; these exact scalar patterns were inventoried independently.
                    var quantities=fb.Vector(item,7,4,true);int quantity=fb.Field(item,8,1),eventHash=fb.Field(item,5,8),kind=fb.Field(item,1,8),aux=fb.Table(item,9);
                    int dummy=aux>=0?fb.Table(aux,1):-1;
                    bool emptyDummy=dummy>=0&&fb.Field(dummy,0)<0&&fb.U16(dummy-fb.I32(dummy))==4&&fb.U16(dummy-fb.I32(dummy)+2)==4;
                    bool ordinary=emptyDummy&&fb.U16(aux-fb.I32(aux))<=8&&fb.U16(item-fb.I32(item))<=24&&flags.Length==8&&flags.Skip(1).All(p=>fb.U64(p)==EmptyHash)&&quantities.Length==8&&fb.I32(quantities[0])==1&&quantities.Skip(1).All(p=>fb.I32(p)==0)
                        &&quantity>=0&&fb.Data[quantity]==1&&eventHash>=0&&fb.U64(eventHash)==EmptyHash&&kind>=0&&fb.U64(kind)==0x68C3754F4BF8081AUL&&aux>=0&&fb.Field(aux,0,1)>=0&&fb.Data[fb.Field(aux,0,1)]==1;
                    if(protection.Length==0&&!ordinary)protection="Condiciones de evento/cantidad no acreditadas";
                    if(at>=0&&!visited.Add(at))protection="Ubicación comparte el primer hash";
                    locations.Add(new(area,zi,current,hash,id,at,member,protection));
                }
                zi++;
            }
        }
        var aliases=firstHashReferences.Where(p=>p.Value>1).Select(p=>p.Key).ToHashSet();
        var protectedLocations=locations.Select(p=>aliases.Contains((p.Member,p.Offset))?p with{Protection="Ubicación comparte el primer hash"}:p).ToArray();
        return new(Array.AsReadOnly(protectedLocations),Array.AsReadOnly(map.Keys.ToArray()),new System.Collections.ObjectModel.ReadOnlyDictionary<int,ulong>(map));
    }
    public static (byte[] Placement,IReadOnlyList<SwordShieldGameplayChange> Changes,SwordShieldFieldTmReport Report) Generate(byte[] placement,byte[] hashes,uint seed,IReadOnlyList<string>? scope,bool allowEmpty=false)
    {
        var inventory=Inventory(placement,hashes);var pack=new SwitchGfPack(placement);
        var known=SwitchGfPack.AreaNames(pack.Read(pack.Find("AreaNameHashTable.tbl"))).Where(a=>pack.Find(a+".bin")>=0).ToHashSet(StringComparer.Ordinal);
        if(scope is not null&&(scope.Count==0||scope.Distinct(StringComparer.Ordinal).Count()!=scope.Count||scope.Any(a=>!known.Contains(a))))throw new InvalidDataException("Área desconocida o recurso de área ausente en el alcance MT.");
        if(scope is not null&&inventory.Locations.Any(p=>scope.Contains(p.Area)&&p.Item is int id&&IsTm(id)&&!ReviewedLocations.Any(key=>key.StartsWith(p.Area+"/",StringComparison.Ordinal))))throw new InvalidDataException("Área con MT no acreditadas en la selección. DLC no habilitado.");
        var selected=inventory.Locations.Where(p=>scope is null||scope.Contains(p.Area)).ToArray();var eligible=selected.Where(p=>p.Eligible).ToArray();
        if(eligible.Length==0&&!allowEmpty)throw new InvalidDataException("No hay ubicaciones MT acreditadas en el alcance. DLC no habilitado.");
        if(eligible.Length>0&&inventory.Pool.Count<2)throw new InvalidDataException("Pool MT insuficiente: se requieren al menos dos MT resolubles sin ambigüedad.");
        var members=new Dictionary<int,byte[]>();var changes=new List<SwordShieldGameplayChange>();
        foreach(var p in eligible)
        {
            int[] pool=inventory.Pool.Where(id=>id!=p.Item).ToArray();int after=pool[Pick(seed,p.Key,pool.Length)];
            if(!members.TryGetValue(p.Member,out var member))members[p.Member]=member=pack.Read(p.Member);
            BinaryPrimitives.WriteUInt64LittleEndian(member.AsSpan(p.Offset),inventory.Hashes[after]);
            changes.Add(new(SwordShieldGameplay.PlacementPath,p.Key,"MT del suelo",p.Item!.Value,after));
        }
        var dependencies=new Dictionary<string,string>{{SwordShieldGameplay.PlacementPath,Convert.ToHexString(SHA256.HashData(placement))},{SwordShieldGameplay.ItemHashesPath,Convert.ToHexString(SHA256.HashData(hashes))}};
        return(pack.Rewrite(members),changes.AsReadOnly(),new(Algorithm,seed,eligible.Length,changes.Count,selected.Length-eligible.Length,Array.AsReadOnly(eligible.Select(p=>p.Area).Distinct().OrderBy(a=>a,StringComparer.Ordinal).ToArray()),inventory.Pool,new System.Collections.ObjectModel.ReadOnlyDictionary<string,string>(dependencies)));
    }
    private static int Pick(uint seed,string key,int count)
    {
        ulong state=SwitchGfPack.NameHash(Algorithm+"/"+key)^((ulong)seed<<32),bound=(uint)count,threshold=unchecked(0UL-bound)%bound;
        while(true)
        {
            state=unchecked(state+0x9E3779B97F4A7C15);ulong z=state;z=unchecked((z^(z>>30))*0xBF58476D1CE4E5B9);z=unchecked((z^(z>>27))*0x94D049BB133111EB);z^=z>>31;
            if(z>=threshold)return(int)(z%bound);
        }
    }
}
