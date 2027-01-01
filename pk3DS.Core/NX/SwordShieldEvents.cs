#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NX;

/// <summary>Species filters and level scaling of the 3DS static/gift/trade editor, for Sword/Shield events.</summary>
/// <param name="Generations">Bit g (1–8) set = generation g allowed.</param>
public sealed record SwordShieldEventOptions(bool Species=true,int Generations=0x1FE,bool Legends=true,bool Mythicals=true,bool SimilarBst=false,int BstTolerance=30,
    bool LegendToLegend=false,bool NoLegendGifts=true,bool BasicStarter=false,bool ScaleLevels=false,int LevelScale=100,int LevelFlat=0)
{
    /// <summary>3DS «Randomizar formas» and «Permitir formas de combate» (P08). Null = form 0, the earlier behaviour.</summary>
    public SwordShieldFormOptions? Forms {get;init;}
    /// <summary>Keep the story Zacian, Zamazenta and Eternatus (P09). False in recipes made before the option, as they were.</summary>
    public bool ProtectStoryLegends {get;init;}
    // Written only when used.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public pk3DS.Core.Randomizers.StarterRules? Starters {get;init;}
}

public static class SwordShieldEvents
{
    /// <summary>Unevolved starters of generations 1–8.</summary>
    public static readonly int[] BasicStarters=[1,4,7,152,155,158,252,255,258,387,390,393,495,498,501,650,653,656,722,725,728,810,813,816];
    // Gifts that 3DS also keeps out of «Bloquear legendarios en regalos e intercambios»: Type: Null, Cosmog, Cosmoem, Poipole.
    private static readonly int[] SpecialGifts=[772,789,790,803];
    private static readonly int[] GenerationStart=[0,1,152,252,387,494,650,722,810,899];
    public static int Generation(int species){for(int g=1;g<=8;g++)if(species<GenerationStart[g+1])return g;return 9;}
    private static bool Rare(int s)=>SwordShieldEvolutions.IsLegend(s)||SwordShieldEvolutions.IsMythical(s);

    /// <summary>The replacement pool for one event, following the 3DS rules (explicit starter pool, then legend-to-legend, then filters and BST).</summary>
    public static int[] Pool(int original,bool playerReceived,bool starterSlot,SwordShieldEventOptions o,IReadOnlyDictionary<int,SwordShieldPersonalEntry> present)
    {
        if(o.Generations is < 0 or > 0x1FF||o.BstTolerance is < 0 or > 100)throw new ArgumentOutOfRangeException(nameof(o));
        if(o.BasicStarter&&starterSlot)return BasicStarters.Where(present.ContainsKey).ToArray();
        IEnumerable<int> pool;
        if(!playerReceived&&o.LegendToLegend&&Rare(original))pool=present.Keys.Where(Rare);
        else
        {
            pool=present.Keys.Where(s=>(o.Generations>>Generation(s)&1)==1&&(o.Legends||!SwordShieldEvolutions.IsLegend(s))&&(o.Mythicals||!SwordShieldEvolutions.IsMythical(s)));
            if(playerReceived&&o.NoLegendGifts)pool=pool.Where(s=>!Rare(s)&&!SpecialGifts.Contains(s));
        }
        if(o.SimilarBst&&o.BstTolerance>0&&present.TryGetValue(original,out var source))
        {int bst=source.BST;pool=pool.Where(s=>Math.Abs(present[s].BST-bst)*100<=bst*o.BstTolerance);}
        var result=pool.OrderBy(s=>s).ToArray();
        if(result.Length==0)throw new InvalidDataException("Eventos: el filtro de generación, BST o legendarios no deja reemplazos válidos.");
        return result;
    }

    public static int Level(int level,SwordShieldEventOptions o)=>!o.ScaleLevels||level<=0?level:Math.Clamp((int)Math.Round(level*o.LevelScale/100.0)+o.LevelFlat,1,100);
}
