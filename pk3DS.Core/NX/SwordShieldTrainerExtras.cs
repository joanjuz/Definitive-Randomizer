using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.NX;

/// <summary>Species sources of the 3DS randomizers: generations (bit g = generation g), game legends and event legends.</summary>
public sealed record SwordShieldSpeciesFilter(int Generations=0x1FE,bool Legends=true,bool Mythicals=true)
{
    public bool Allows(int species)=>(Generations>>SwordShieldEvents.Generation(species)&1)==1&&(Legends||!SwordShieldEvolutions.IsLegend(species))&&(Mythicals||!SwordShieldEvolutions.IsMythical(species));
}

/// <summary>
/// Trainer options of the 3DS randomizer (pk3DS SMTE) for Sword/Shield. Defaults follow the original form, except trainer classes,
/// which stay off until checked in game. Class and team lists: pkNX Trainers.cs / TrainerRandomizer.cs (GPL-3.0).
/// </summary>
public sealed record SwordShieldTrainerExtras(bool TypeTheme=false,bool SixPokemon=false,bool ForceFullyEvolved=false,int EvolveLevel=50,bool MaxIVs=true,
    bool RandomAbilities=true,bool RandomItems=true,bool NoFixedDamage=true,bool MaxAI=true,bool RandomShinies=true,int ShinyChance=3,bool RandomClass=false,bool IgnoreSpecialClasses=true)
{
    /// <summary>Clear «can Gigantamax» (byte 0x09) of every trainer Pokémon; they may still Dynamax. False in older recipes.</summary>
    public bool NoGigantamax {get;init;}
    /// <summary>Clear «can Dynamax» (bit 31 of 0x1C) and Gigantamax: trainers never Dynamax. False in older recipes.</summary>
    public bool NoDynamax {get;init;}
    /// <summary>C11 (PokeFeur): random nature (byte 0x01, 0–24). False in older recipes.</summary>
    public bool RandomNatures {get;init;}
    /// <summary>C11 (PokeFeur): random EV spread (bytes 0x02–0x07), 508 in steps of 4 and at most 252 per stat. False in older recipes.</summary>
    public bool RandomEvs {get;init;}
    /// <summary>A Pokémon below the level of its evolution is the one it comes from.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public bool NoEarlyEvolutions {get;init;}
    /// <summary>From this level the first of a line of three is the second; 0 leaves it.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public int MiddleLevel {get;init;}
    /// <summary>What a whole team has to meet, with random species.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public pk3DS.Core.Randomizers.TrainerTeamOptions Team {get;init;}
    public const int EvTotal=508,EvMax=252;
    [System.Text.Json.Serialization.JsonIgnore] public bool NeedsStages=>NoEarlyEvolutions||MiddleLevel>0;
    public bool NeedsEvolutions=>ForceFullyEvolved||NeedsStages||Team is not null;
    public bool NeedsMoves=>NoFixedDamage;
}

public static class SwordShieldTrainerRules
{
    public static readonly HashSet<int> Important=[32,36,37,77,78,107,108,121,122,123,124,125,126,127,128,129,130,131,132,133,134,135,136,138,143,144,145,149,153,154,155,156,157,158,175,189,190,191,192,193,195,196,197,198,199,202,203,204,210,211,212,213,214,215,216,221,222,225,226,227,231,232,233,234,235,236,237,238,239,240,248,249,250,251,252,253,254,255,256,257,258,259,260,261,262,264,265,266,267,268,269,289,315,316,317,318,319,320,321,324,325,326,327,328,329,330,374,376,414,415,416,417,418,419,420,431,432,433,434];
    // Hop's multi battles and Sordward/Shielbert: three Pokémon.
    public static readonly HashSet<int> MultiBattle=[156,157,158,197,198,199,225,226,227,312,313,314,223,224];
    public static readonly HashSet<int> SpecialClasses=[4,5,6,7,8,11,12,13,14,15,20,21,22,23,24,25,26,27,28,29,30,32,74,75,183,184,185,188,199,200,205,206,207,208,209,210,211,212,213,214,215,216,217,218,219,220,221,222,227,228,229,250,251,252,253];
    // Double-battle, unused, crashing and dummy classes are never assigned.
    public static readonly HashSet<int> BlacklistedClasses=[72,73,170,171,172,173,175,176,178,179,180,181,186,187,202,203,204,230,231,232,233,234,235,236,237,238,239,240,241,242,243,244,245,246,247,248,249,168,169,174,177,182,
        0,1,2,3,9,10,16,17,18,31,119,121,123,125,127,129,131,133,135,137,139,141,143,145,147,148,149,150,151,152,153,155,156,157,158,159,160,161,162,163,164,167,224,226,
        19,47,68,94,95,96,97,98,99,100,101,102,103,104,105,106,107,108,109,110,111,112,113,114,115,116,117,154,222,
        254,255,256,257,258,259,260,261,262,263,264,265,266,267,268,269,270];
    public const uint MaxAiFlags=1|2|4|64; // Basic, Strong, Expert, PokeChange
    public const int DragonRage=82,SonicBoom=49;

    public static int TeamTarget(int trainer)=>MultiBattle.Contains(trainer)?3:6;

    /// <summary>Classes that may be assigned: used by some trainer of the game and not blacklisted (and not special when ignored).</summary>
    public static int[] ClassPool(IEnumerable<int> observed,bool ignoreSpecial)=>observed.Distinct().Where(c=>!BlacklistedClasses.Contains(c)&&(!ignoreSpecial||!SpecialClasses.Contains(c))).OrderBy(c=>c).ToArray();

    /// <summary>Evolves up to three times through the evolution rows (Entry = personal index), as pkNX TryForceEvolve.</summary>
    public static (int Species,int Form) Evolve(int species,int form,IReadOnlyDictionary<(int,int),SwordShieldPersonalEntry> entries,
        IReadOnlyDictionary<int,(int Species,int Form)[]> evolutions,Func<int,int> pick)
    {
        for(int times=0;times<3;times++)
        {
            if(!entries.TryGetValue((species,form),out var entry)&&!entries.TryGetValue((species,0),out entry))break;
            if(!evolutions.TryGetValue(entry.Index,out var next))break;
            var present=next.Where(n=>entries.ContainsKey((n.Species,n.Form))||entries.ContainsKey((n.Species,0))).ToArray();if(present.Length==0)break;
            var chosen=present[pick(present.Length)];species=chosen.Species;form=entries.ContainsKey((chosen.Species,chosen.Form))?chosen.Form:0;
        }
        return (species,form);
    }

    public static IReadOnlyDictionary<int,(int Species,int Form)[]> EvolutionMap(IReadOnlyList<SwordShieldDataCell> rows)=>
        rows.GroupBy(c=>(c.Entry,c.Slot)).Select(g=>(g.Key.Entry,Cells:g.ToDictionary(c=>c.Field,c=>c.Value))).Where(x=>x.Cells.GetValueOrDefault("Método")>0&&x.Cells.GetValueOrDefault("Especie")>0)
            .GroupBy(x=>x.Entry).ToDictionary(g=>g.Key,g=>g.Select(x=>(x.Cells["Especie"],x.Cells.GetValueOrDefault("Forma"))).Distinct().ToArray());

    /// <summary>IV, ability, shiny and held item of one 32-byte trainer Pokémon (pkNX TrainerPoke8 layout).</summary>
    public static void Stats(Span<byte> mon,SwordShieldTrainerExtras o,bool smartItems,Func<string,int,int> pick,string key,int[] heldItems)
    {
        uint iv=BinaryPrimitives.ReadUInt32LittleEndian(mon[0x1C..]);
        if(o.MaxIVs)iv=(iv&0xC0000000u)|0x3FFFFFFFu;
        if(o.RandomShinies)iv=pick(key+"/shiny",100)<o.ShinyChance?iv|0x40000000u:iv&~0x40000000u;
        BinaryPrimitives.WriteUInt32LittleEndian(mon[0x1C..],iv);
        if(o.RandomAbilities)mon[0]=(byte)((mon[0]&0xCF)|((1+pick(key+"/ability",3))<<4));
        if(o.RandomItems&&!smartItems&&heldItems.Length>0)BinaryPrimitives.WriteUInt16LittleEndian(mon[0x10..],(ushort)heldItems[pick(key+"/item",heldItems.Length)]);
        // pkNX TrainerPoke8: CanGigantamax is byte 0x09, CanDynamax bit 31 of the IV word.
        if(o.NoGigantamax||o.NoDynamax)mon[0x09]=0;
        if(o.NoDynamax)BinaryPrimitives.WriteUInt32LittleEndian(mon[0x1C..],BinaryPrimitives.ReadUInt32LittleEndian(mon[0x1C..])&0x7FFFFFFFu);
        if(o.RandomNatures)mon[0x01]=(byte)pick(key+"/nature",25);
        if(o.RandomEvs)
        {
            Span<int> ev=stackalloc int[6];
            for(int step=0;step<SwordShieldTrainerExtras.EvTotal/4;step++)
            {
                int stat=pick(key+"/ev/"+step,6);
                for(int n=0;n<6&&ev[stat]>=SwordShieldTrainerExtras.EvMax;n++)stat=(stat+1)%6;
                ev[stat]+=4;
            }
            for(int stat=0;stat<6;stat++)mon[0x02+stat]=(byte)ev[stat];
        }
    }
}
