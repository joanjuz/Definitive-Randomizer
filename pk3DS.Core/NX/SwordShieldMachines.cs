#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
namespace pk3DS.Core.NX;
// SWSH 1.3.2 mapping, pkNX Tables8 at d191cd0e5c05f2af81d9a41c1f1d82e6621b351a (GPL-3.0).
/// <summary>Compatibility choices of the 3DS machine editor, for Sword/Shield TMs, TRs and tutors.</summary>
/// <param name="Random">The earlier Switch randomizer (each flag on with CompatibilityPercent).</param>
/// <param name="Sanity">TM Sanity: a TM/TR whose move the Pokémon learns by level becomes compatible.</param>
/// <param name="Follow">TM Follow Evolutions: evolutions inherit the TM/TR compatibility of their pre-evolutions.</param>
public sealed record SwordShieldMachineOptions(bool Random=false,bool Sanity=false,bool Follow=false,bool TutorSanity=false,bool TutorFollow=false);
public static class SwordShieldMachines
{
    private static readonly int[] TM={5,25,6,7,8,9,19,42,63,416,345,76,669,83,86,91,103,113,115,219,120,156,157,168,173,182,184,196,202,204,211,213,201,240,241,258,250,251,261,263,129,270,279,280,286,291,311,313,317,328,331,333,340,341,350,362,369,371,372,374,384,385,683,409,419,421,422,423,424,427,433,472,478,440,474,490,496,506,512,514,521,523,527,534,541,555,566,577,580,581,604,678,595,598,206,403,684,693,707,784};
    private static readonly int[] TR={14,34,53,56,57,58,59,67,85,87,89,94,97,116,118,126,127,133,141,161,164,179,188,191,200,473,203,214,224,226,227,231,242,247,248,253,257,269,271,276,285,299,304,315,322,330,334,337,339,347,348,349,360,370,390,394,396,398,399,402,404,405,406,408,411,412,413,414,417,428,430,437,438,441,442,444,446,447,482,484,486,492,500,502,503,526,528,529,535,542,583,599,605,663,667,675,676,706,710,776};
    /// <summary>What the game teaches.</summary>
    public static SwordShieldTaught Original=>new(TM,TR,TypeTutorMoves,ArmorTutorMoves);
    public static IEnumerable<int> Compatible(byte[] personal,int entry,SwordShieldTaught? taught=null)
    {
        if(entry<0||entry>=SwordShieldPersonalTable.EntryCount||personal.Length!=SwordShieldPersonalTable.EntryCount*176)throw new ArgumentOutOfRangeException(nameof(entry));
        for(int i=0;i<100;i++){if((personal[entry*176+0x28+i/8]&(1<<(i%8)))!=0)yield return (taught?.Machines??TM)[i];if((personal[entry*176+0x3C+i/8]&(1<<(i%8)))!=0)yield return (taught?.Records??TR)[i];}
    }
    public static readonly int[] TypeTutorMoves=[520,519,518,338,307,308,434,796];
    public static readonly int[] ArmorTutorMoves=[805,807,812,804,803,813,811,810,815,814,797,806,800,809,799,808,798,802];
    public static int Move(string group,int bit)=>group switch{"MT"=>TM[bit],"TR"=>TR[bit],"Tutor"=>TypeTutorMoves[bit],"Tutor Armadura"=>ArmorTutorMoves[bit],_=>throw new ArgumentOutOfRangeException(nameof(group))};
    private static bool IsMachine(string group)=>group is "MT" or "TR";

    /// <summary>Sanity and Follow Evolutions over compatibility values (key → 0/1), adding flags only, as the 3DS editor.</summary>
    public static void Complete(IReadOnlyList<SwordShieldDataCell> cells,IDictionary<string,int> values,SwordShieldMachineOptions o,
        IReadOnlyDictionary<int,IReadOnlyList<SwordShieldLearnMove>> learned,IReadOnlyCollection<(int Source,int Target)> edges,SwordShieldTaught? taught=null)
    {
        bool Sane(string group)=>IsMachine(group)?o.Sanity:o.TutorSanity;
        bool Follows(string group)=>IsMachine(group)?o.Follow:o.TutorFollow;
        foreach(var c in cells)
            if(Sane(c.Field)&&values[c.Key]==0&&learned.TryGetValue(c.Entry,out var moves)&&moves.Any(m=>m.Move==(taught??Original).Move(c.Field,c.Slot)))values[c.Key]=1;
        if(!o.Follow&&!o.TutorFollow)return;
        var byEntry=cells.GroupBy(c=>c.Entry).ToDictionary(g=>g.Key,g=>g.ToDictionary(c=>(c.Field,c.Slot)));
        bool changed;
        do
        {
            changed=false;
            foreach(var (source,target) in edges)
            {
                if(!byEntry.TryGetValue(source,out var from)||!byEntry.TryGetValue(target,out var to))continue;
                foreach(var pair in from)
                    if(Follows(pair.Key.Field)&&values[pair.Value.Key]==1&&to.TryGetValue(pair.Key,out var cell)&&values[cell.Key]==0){values[cell.Key]=1;changed=true;}
            }
        }while(changed);
    }

    /// <summary>Evolution edges (source → target personal index); forms resolved through the personal table.</summary>
    public static IReadOnlyCollection<(int Source,int Target)> Edges(IReadOnlyList<SwordShieldDataCell> evolutionRows,SwordShieldPersonalTable table)
    {
        var index=table.Entries().GroupBy(e=>(e.Species,e.Form)).ToDictionary(g=>g.Key,g=>g.First().Index);
        var edges=new HashSet<(int,int)>();
        foreach(var slot in evolutionRows.GroupBy(c=>(c.Entry,c.Slot)))
        {
            var cell=slot.ToDictionary(c=>c.Field,c=>c.Value);
            if(cell.GetValueOrDefault("Método")<=0||!cell.TryGetValue("Especie",out int species)||species<=0)continue;
            int form=cell.GetValueOrDefault("Forma");
            if(!index.TryGetValue((species,form),out int target)&&!index.TryGetValue((species,0),out target))continue;
            if(target!=slot.Key.Entry)edges.Add((slot.Key.Entry,target));
        }
        return edges;
    }
}
