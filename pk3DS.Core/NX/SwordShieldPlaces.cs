#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
namespace pk3DS.Core.NX;
/// <summary>
/// Names of the places of Sword and Shield for the lists of the editors, taken from the game: the maps say which zone uses each encounter table and the
/// text of the game names the zones (<c>z_r0101</c> → PLACENAME_Z_R0101). Only for display; the keys of the tables never change.
/// </summary>
public sealed class SwordShieldPlaces
{
    // The tables of a zone, in the order of the game; the last two are only in the tables of hidden Pokémon.
    private static readonly string[] Weather=["Tiempo normal","Nublado","Lluvia","Tormenta","Sol intenso","Nieve","Ventisca","Tormenta de arena","Niebla","Árboles de bayas","Pesca"];
    private const int Spawners=20;
    private readonly Dictionary<string,string> _labels=new(StringComparer.Ordinal);
    private readonly Dictionary<string,string[]> _zones=new(StringComparer.Ordinal);
    private readonly Dictionary<string,string[]> _tables=new(StringComparer.Ordinal);

    public SwordShieldPlaces(byte[] placement,byte[] encounters,byte[] labelTable,IReadOnlyList<string> lines)
    {
        int n=0;foreach(string label in SwitchGfPack.AreaNames(labelTable)){if(n<lines.Count&&lines[n].Trim() is {Length:>0} text)_labels.TryAdd(label,text);n++;}
        var pack=new SwitchGfPack(placement);int zoneNames=pack.Find("ZoneNameHashTable.tbl"),areaNames=pack.Find("AreaNameHashTable.tbl");if(zoneNames<0||areaNames<0)throw new InvalidDataException("Faltan los nombres de las zonas.");
        var known=new Dictionary<ulong,string>();foreach(string z in SwitchGfPack.AreaNames(pack.Read(zoneNames)))known.TryAdd(SwitchGfPack.NameHash(z),z);
        var uses=new Dictionary<ulong,List<string>>();
        foreach(string area in SwitchGfPack.AreaNames(pack.Read(areaNames)))
        {
            int index=pack.Find(area+".bin");if(index<0)continue;var fb=new SwitchFlatBuffer(pack.Read(index));var zones=new List<string>();
            foreach(int zone in fb.Tables(fb.Root,0,true))
            {
                int info=fb.Table(zone,0),id=info<0?-1:fb.Field(info,1,8);string name=id>=0&&known.TryGetValue(fb.U64(id),out var z)?z:"z"+area[1..];zones.Add(name);
                foreach(int holder in fb.Tables(zone,Spawners))
                {
                    int spawner=fb.Table(holder,0),at=spawner<0?-1:fb.Field(spawner,7,8);if(at<0)continue;
                    if(!uses.TryGetValue(fb.U64(at),out var list))uses[fb.U64(at)]=list=[];if(!list.Contains(name))list.Add(name);
                }
            }
            _zones[area]=[..zones];
        }
        var data=new SwitchGfPack(encounters);
        foreach(string file in new[]{"encount_symbol_k.bin","encount_symbol_t.bin","encount_k.bin","encount_t.bin"})
        {
            int index=data.Find(file);if(index<0)continue;var fb=new SwitchFlatBuffer(data.Read(index));var names=new List<string>();
            foreach(int table in fb.Tables(fb.Root,1,true))
            {
                int at=fb.Field(table,0,8);ulong hash=at<0?0:fb.U64(at);
                names.Add(known.TryGetValue(hash,out var direct)?Place(direct):uses.TryGetValue(hash,out var by)?string.Join(" y ",by.Select(Place).Distinct()):"");
            }
            // Several tables of one place are numbered.
            var seen=new Dictionary<string,int>(StringComparer.Ordinal);
            _tables[file]=[..names.Select(p=>{if(p.Length==0)return p;int k=seen[p]=seen.GetValueOrDefault(p)+1;return names.Count(x=>x==p)>1?p+" · tabla "+k:p;})];
        }
    }

    /// <summary>The name of a zone: its own, the one of the place it belongs to (a building, another part of a route) or its code.</summary>
    public string Place(string zone)
    {
        string? Named(string z){string key="PLACENAME_"+z.ToUpperInvariant();if(!_labels.TryGetValue(key+"_01",out var a))return null;return _labels.TryGetValue(key+"_02",out var b)&&b!="Área Silvestre"?a+" ("+b+")":a;}
        if(Named(zone) is string own)return own;
        for(int cut=zone.LastIndexOf('_');cut>1;cut=zone.LastIndexOf('_',cut-1))if(Named(zone[..cut]) is string outside)return outside+" · interior";
        return zone.Length>4&&int.TryParse(zone[^2..],out int part)&&part>1&&Named(zone[..^2]+"01") is string first?first+" · parte "+part:zone;
    }
    /// <summary>«encount_k.bin/3/1» → «Ruta 1 · Nublado · ocultos», or null.</summary>
    public string? Encounters(string region)
    {
        var parts=region.Split('/');if(parts.Length!=3||!_tables.TryGetValue(parts[0],out var names)||!int.TryParse(parts[1],out int zone)||!int.TryParse(parts[2],out int weather)||zone>=names.Length||names[zone].Length==0)return null;
        return names[zone]+" · "+(weather<Weather.Length?Weather[weather]:"tabla "+weather)+(parts[0].StartsWith("encount_symbol_",StringComparison.Ordinal)?" · visibles":" · ocultos");
    }
    /// <summary>The name of one zone of an area, or null.</summary>
    public string? Zone(string area,int zone)=>_zones.TryGetValue(area,out var zones)&&zone>=0&&zone<zones.Length?Place(zones[zone]):null;
    /// <summary>The places of an area of the map, or null.</summary>
    public string? Area(string area)
    {
        if(!_zones.TryGetValue(area,out var zones)||zones.Length==0)return null;var names=zones.Select(Place).Where(n=>!n.StartsWith("z_",StringComparison.Ordinal)).Distinct().ToArray();if(names.Length==0)return null;
        return names.Length<=3?string.Join(", ",names):string.Join(", ",names.Take(3))+" y otros";
    }
    /// <summary>«Zona 1 · visible 3» of an area → «Ruta 1 · visible 3».</summary>
    public string Group(string area,string group)
    {
        int cut=group.IndexOf(" · ",StringComparison.Ordinal);
        return cut>5&&group.StartsWith("Zona ",StringComparison.Ordinal)&&int.TryParse(group[5..cut],out int zone)&&_zones.TryGetValue(area,out var zones)&&zone<zones.Length?Place(zones[zone])+group[cut..]:group;
    }
}
