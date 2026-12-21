using System.IO;
using pk3DS.Core.NX;

/// <summary>Pokémon randomization with the 3DS choices on a real Sword/Shield personal table (read-only; not gameplay).</summary>
internal static class SwitchPersonalRealChecks
{
    internal static void Run(string root,Action<bool,string> check)
    {
        byte[] personal=File.ReadAllBytes(Path.Combine(root,"romfs",SwordShieldDataEditor.PersonalPath.Replace('/',Path.DirectorySeparatorChar)));
        var before=new SwordShieldPersonalTable(personal);
        SwordShieldPersonalTable Run(SwordShieldRandomOptions o)=>new(SwordShieldPersonalRandomizer.Generate(personal,personal,o).ToArray());
        var varied=Run(new(5,false,false){StatVariation=true,Deviation=25,StatMask=0b000011});
        var entries=before.Entries().Where(e=>e.Species>0).ToArray();
        // Species with form-changing abilities keep their data (as before).
        var kept=SwordShieldPersonalRandomizer.Generate(personal,personal,new(5,true,false)).ProtectedSpecies.ToHashSet();var typed=entries.Where(e=>!kept.Contains(e.Species)).ToArray();
        check(typed.All(e=>{var a=varied.Read(e.Index).Values;return e.Values[0]==1?a.Take(6).SequenceEqual(e.Values.Take(6)):Enumerable.Range(0,2).All(i=>a[i]>=e.Values[i]*75/100&&a[i]<=Math.Min(255,e.Values[i]*125/100))&&Enumerable.Range(2,4).All(i=>a[i]==e.Values[i]);})
            &&typed.Any(e=>varied.Read(e.Index).Values[1]!=e.Values[1]),"SwshPersonal_StatVariationOnChosenSlots");
        var mono=Run(new(5,true,false,PreserveTypeCount:false){SingleTypeChance=100});var dual=Run(new(5,true,false,PreserveTypeCount:false){SingleTypeChance=0});
        check(typed.Length>500&&typed.All(e=>mono.Read(e.Index).Values[6]==mono.Read(e.Index).Values[7])&&typed.All(e=>dual.Read(e.Index).Values[6]!=dual.Read(e.Index).Values[7]),"SwshPersonal_SingleTypeChance");
        var eggs=Run(new(5,false,false){EggGroups=true,SameEggChance=100});
        check(typed.All(e=>eggs.Read(e.Index).Values[(int)SwordShieldField.EggGroup1]==eggs.Read(e.Index).Values[(int)SwordShieldField.EggGroup2]),"SwshPersonal_SameEggGroupChance");
        var legacy=SwordShieldPersonalRandomizer.Generate(personal,personal,new(5,true,false){EggGroups=true});var legacyAgain=SwordShieldPersonalRandomizer.Generate(personal,personal,new(5,true,false){EggGroups=true,SingleTypeChance=null,SameEggChance=null});
        check(legacy.ToArray().AsSpan().SequenceEqual(legacyAgain.ToArray())&&new SwordShieldPersonalTable(legacy.ToArray()).Entries().Where(e=>e.Species>0).All(e=>(e.Values[6]==e.Values[7])==(before.Read(e.Index).Values[6]==before.Read(e.Index).Values[7])),"SwshPersonal_OldRecipesKeepTheEarlierDraws");
        var both=SwordShieldPersonalRandomizer.Generate(personal,personal,new(5,false,false,Stats:true){StatVariation=true,StatMask=0x3F});
        check(both.Changes.GroupBy(c=>(c.Entry,c.Field)).All(g=>g.Count()==1),"SwshPersonal_VariedAndShuffledStatsOneChangeEach");
    }
}
