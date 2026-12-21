#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.NX;

/// <summary>
/// Alternate forms in Sword/Shield replacements (parity P08), as the 3DS form options: «Randomizar formas», «Permitir formas regionales»
/// and «Permitir formas de combate y fusiones». Null options keep form 0, the earlier behaviour.
/// </summary>
public sealed record SwordShieldFormOptions(bool Random=true,bool Regional=true,bool Battle=false);

public static class SwordShieldForms
{
    // Forms that exist only in battle or need a held item to stay (pkNX Legal.BattleForms): never placed outside a battle.
    private static readonly HashSet<int> BattleOnly=[351,421,648,681,716,746,778,845,875,877,888,889,890];
    // Fusions (Kyurem, Necrozma, Calyrex): only with «Permitir formas de combate y fusiones».
    private static readonly HashSet<int> Fusions=[646,800,898];
    // Alolan and Galarian forms by species.
    private static readonly Dictionary<int,int[]> RegionalForms=new()
    {
        [19]=[1],[20]=[1],[26]=[1],[27]=[1],[28]=[1],[37]=[1],[38]=[1],[50]=[1],[51]=[1],[52]=[1,2],[53]=[1],[74]=[1],[75]=[1],[76]=[1],[88]=[1],[89]=[1],[103]=[1],[105]=[1],
        [77]=[1],[78]=[1],[79]=[1],[80]=[2],[83]=[1],[110]=[1],[122]=[1],[144]=[1],[145]=[1],[146]=[1],[199]=[1],[222]=[1],[263]=[1],[264]=[1],[554]=[1],[555]=[2],[562]=[1],[618]=[1],
    };
    /// <summary>A form that the game must not receive outside a battle, whatever the options (pkNX FormRandomizer for generation 8).</summary>
    public static bool IsUnsafe(int species,int form)=>form!=0&&(species switch
    {
        25=>form==8, // Partner Pikachu (LGPE)
        133=>form==1, // Partner Eevee (LGPE)
        555=>form is 1 or 3, // Zen Mode
        658=>true, // Ash-Greninja and Battle Bond, as a Mega
        718=>form>=4, // Complete Forme
        774=>form>=7, // Minior cores
        _=>BattleOnly.Contains(species),
    });
    public static bool IsRegional(int species,int form)=>RegionalForms.TryGetValue(species,out var forms)&&forms.Contains(form);

    /// <summary>
    /// The form of a replacement: one of the forms the game has (present in personal) and the options allow, drawn with
    /// <paramref name="pick"/>. <paramref name="fits"/> (Progressive BST) drops the forms out of range; when none is left, form 0.
    /// </summary>
    public static int Pick(int species,IReadOnlyDictionary<(int Species,int Form),SwordShieldPersonalEntry> present,SwordShieldFormOptions? options,Func<int,int> pick,Func<SwordShieldPersonalEntry,bool>? fits=null)
    {
        if(options is not {Random:true})return 0;
        var forms=Allowed(species,present,options);
        if(fits is not null)forms=forms.Where(f=>fits(present[(species,f)])).ToArray();
        return forms.Length<=1?forms.FirstOrDefault():forms[pick(forms.Length)];
    }
    public static int[] Allowed(int species,IReadOnlyDictionary<(int Species,int Form),SwordShieldPersonalEntry> present,SwordShieldFormOptions options)=>
        present.Keys.Where(k=>k.Species==species&&(k.Form==0||!IsUnsafe(species,k.Form)&&(options.Regional||!IsRegional(species,k.Form))&&(options.Battle||!Fusions.Contains(species))))
            .Select(k=>k.Form).OrderBy(f=>f).ToArray();
}

/// <summary>W08: Max Raid Battle options (pkNX «Randomize Raids»): species similar in BST by default, legends only when chosen.</summary>
public sealed record SwordShieldRaidOptions(bool SimilarBst=true,bool Legends=false)
{
    public const string Member="nest_hole_encount.bin";
}

// C11: Max Raid rewards (nest_hole_drop_rewards.bin and nest_hole_bonus_rewards.bin), as pkNX «Raid Rewards».
// Randomize: every item becomes a random allowed item, and a TR stays a TR. NoExpCandies: Exp. Candy XS–XL and Rare Candy
// leave the rewards (Extreme Shield). Probabilities and quantities per star are kept.
// C11: Dynamax Adventures (Crown Tundra), as pkNX «Dynamax Adventures» but safer: the legendary bosses (single capture) stay,
// species are present and not legendary, form only where the table has the field, no Gigantamax, and the four moves are the
// last level-up moves at the row's level (species with fewer than four are left out).
public sealed record SwordShieldAdventureOptions(bool SimilarBst=true)
{
    public const string Path="bin/appli/chika/data_table/underground_exploration_poke.bin";
}

public sealed record SwordShieldRaidRewardOptions(bool Randomize=true,bool NoExpCandies=false)
{
    public static readonly string[] Members={"nest_hole_drop_rewards.bin","nest_hole_bonus_rewards.bin"};
    public const int FirstTr=1130,LastTr=1229,RareCandy=50;
    public static bool IsTr(int item)=>item is >=FirstTr and <=LastTr;
    public static bool IsExpCandy(int item)=>item==RareCandy||item is >=1124 and <=1128;
}
