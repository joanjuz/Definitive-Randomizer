#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NX;

/// <summary>
/// Evolution options of the 3DS view (GameEvolutionService), with the same meaning and defaults (SWSH-003). <see cref="Operation"/>:
/// 0 custom settings, 1 original randomizer, 2 evolve every level (original), 3 remove trade evolutions (original).
/// </summary>
public sealed record SwordShieldEvolutionOptions(int Operation=0,bool SimilarBst=false,bool SameGrowth=false,bool SharedType=false,bool Legends=true,bool Mythicals=true,
    bool Species=true,int BstTolerance=30,bool Trade=false,int TradeLevel=37)
{
    // C11 (PokeFeur): friendship evolutions (and Sylveon's affection) become level-ups, keeping day and night; special methods
    // (Beauty, places, Inkay, Pancham, rain, critical hits, HP lost, spinning) become plain level-ups; a method with its own level
    // keeps it. Not with «evolve every level».
    public bool Friendship {get;init;}
    public int FriendshipLevel {get;init;}=20;
    public bool Special {get;init;}
    public int SpecialLevel {get;init;}=35;
    public static readonly int[] SpecialMethods={16,25,26,27,28,30,31,39,43,44,45};
}

/// <summary>
/// The 3DS evolution engines (EvolutionRandomizer/SpeciesRandomizer and the custom editor) over the Sword/Shield evolution rows: same
/// filters, BST window, trade conversion and «every level» rules, restricted to the species present in the game. Forms are written as 0,
/// as the Gen7 custom editor does. Returns the cell edits; the caller validates and writes them.
/// </summary>
public static class SwordShieldEvolutions
{
    private const int Low=10,High=11; // SpeciesRandomizer scalars
    private const int Shedinja=292;

    /// <summary>Legendary species of every generation, as the 3DS species lists group them, plus Gen8.</summary>
    public static bool IsLegend(int s)=>s is >=144 and <=146 or 150 or >=243 and <=245 or 249 or 250 or >=377 and <=384 or >=480 and <=488 or >=638 and <=646 or >=716 and <=718 ||
        s is 772 or 773 or >=785 and <=800 or >=803 and <=806 or >=888 and <=892 or >=894 and <=898;
    /// <summary>Mythical species of every generation, as the 3DS species lists group them, plus Gen8.</summary>
    public static bool IsMythical(int s)=>s is 151 or 251 or 385 or 386 or >=489 and <=493 or >=647 and <=649 or >=719 and <=721 or 801 or 802 or 807 or 808 or 809 or 893;

    public static Dictionary<string,int> Randomize(IReadOnlyList<SwordShieldDataCell> rows,IReadOnlyDictionary<int,SwordShieldPersonalEntry> species,SwordShieldEvolutionOptions o,Func<string,int,int> pick)
    {
        if(o.Operation is <0 or >3||o.BstTolerance is <0 or >100||o.TradeLevel is <1 or >100||o.FriendshipLevel is <1 or >100||o.SpecialLevel is <1 or >100)throw new ArgumentOutOfRangeException(nameof(o));
        var edits=new Dictionary<string,int>();
        var slots=rows.GroupBy(c=>(c.Resource,c.Entry,c.Slot)).Select(g=>g.ToDictionary(c=>c.Field)).OrderBy(g=>g["Método"].Entry).ThenBy(g=>g["Método"].Slot).ToArray();
        int[] present=species.Keys.Order().ToArray();
        void Set(Dictionary<string,SwordShieldDataCell> slot,string field,int value){var c=slot[field];if(c.Value!=value)edits[c.Key]=value;else edits.Remove(c.Key);}
        switch(o.Operation)
        {
            case 0:
                foreach(var s in slots)
                {
                    if(o.Species&&s["Especie"].Value>0){Set(s,"Especie",Custom(s["Especie"].Value,s["Especie"].Key));Set(s,"Forma",0);}
                    if(o.Trade&&s["Método"].Value is 5 or 6 or 7){Set(s,"Método",4);Set(s,"Argumento",0);Set(s,"Nivel",o.TradeLevel);}
                }
                break;
            case 1:
                foreach(var s in slots){Set(s,"Especie",Original(s["Especie"].Value,s["Especie"].Key));Set(s,"Forma",0);}
                break;
            case 2:
                // Every species evolves at level 1 into a random one picked as for Bulbasaur, and keeps only its first branch (EvolutionRandomizer).
                foreach(var s in slots)
                {
                    if(s["Método"].Slot>0){Set(s,"Método",0);continue;}
                    Set(s,"Método",4);Set(s,"Argumento",0);Set(s,"Nivel",1);Set(s,"Forma",0);Set(s,"Especie",Original(1,s["Especie"].Key));
                }
                break;
            case 3:
                // Trade → level 30, trade holding an item → level up holding it by day, Shelmet/Karrablast → level up with the other in the party.
                foreach(var s in slots)
                    switch(s["Método"].Value)
                    {
                        case 5:Set(s,"Método",4);Set(s,"Nivel",30);break;
                        case 6:Set(s,"Método",19);break;
                        case 7:Set(s,"Método",22);if(s["Método"].Entry==588)Set(s,"Argumento",616);else if(s["Método"].Entry==616)Set(s,"Argumento",588);break;
                    }
                break;
        }
        if(o.Operation!=2&&(o.Friendship||o.Special))
            foreach(var s in slots)
            {
                int method=s["Método"].Value;
                int target=o.Friendship?method switch{1 or 29=>4,2=>32,3=>33,_=>-1}:-1;
                if(target<0&&o.Special&&Array.IndexOf(SwordShieldEvolutionOptions.SpecialMethods,method)>=0)target=4;
                if(target<0)continue;
                // A method that already has its own level (Inkay 30, Pancham 32, Goomy 50) keeps it.
                Set(s,"Método",target);Set(s,"Argumento",0);if(s["Nivel"].Value==0)Set(s,"Nivel",method is 1 or 2 or 3 or 29?o.FriendshipLevel:o.SpecialLevel);
            }
        return edits;

        int Custom(int old,string key)
        {
            var pool=present;
            if(o.BstTolerance>0&&species.TryGetValue(old,out var before))pool=pool.Where(s=>Math.Abs(species[s].BST-before.BST)*100<=before.BST*o.BstTolerance).ToArray();
            if(pool.Length==0)throw new InvalidDataException("No hay especies en el intervalo de BST elegido.");
            return pool[pick(key,pool.Length)];
        }
        int Original(int old,string key)
        {
            var allowed=present.Where(s=>s!=old&&s!=Shedinja&&(o.Legends||!IsLegend(s))&&(o.Mythicals||!IsMythical(s))).ToArray();
            if(allowed.Length==0)throw new InvalidDataException("Sin especies para los filtros del motor original.");
            if(!species.TryGetValue(old,out var before))return allowed[pick(key,allowed.Length)];
            bool Fits(int s)=>(!o.SameGrowth||species[s].Values[(int)SwordShieldField.Growth]==before.Values[(int)SwordShieldField.Growth])&&
                (!o.SharedType||new[]{species[s].Values[6],species[s].Values[7]}.Intersect(new[]{before.Values[6],before.Values[7]}).Any());
            // The BST window widens as SpeciesRandomizer's does after failed draws; the other filters never relax.
            for(int expand=0;expand<=40;expand++)
            {
                int lo=before.BST*Low/(High+expand),hi=before.BST*(High+expand)/Low;
                var pool=allowed.Where(s=>Fits(s)&&(!o.SimilarBst||species[s].BST>=lo&&species[s].BST<=hi)).ToArray();
                if(pool.Length>0)return pool[pick(key,pool.Length)];
                if(!o.SimilarBst)break;
            }
            return allowed[pick(key,allowed.Length)];
        }
    }
}
