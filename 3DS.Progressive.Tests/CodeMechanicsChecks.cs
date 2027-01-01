using pk3DS.Core.Modding.Research;
using pk3DS.Core.NDS;
using pk3DS.Core.NX;

/// <summary>
/// The engines of the code mechanics without game files: a program that is not the measured one is never written, what can be known without it
/// is checked, and an option that is off leaves no trace in a recipe. What they do on real copies is in the probes of each platform.
/// </summary>
internal static class CodeMechanicsChecks
{
    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        foreach(string family in new[]{"XY","ORAS","SM","USUM"})
        {
            byte[] code=new byte[0x600000],battle=new byte[0x180000];Array.Fill(code,(byte)0xA5);Array.Fill(battle,(byte)0xA5);byte[] was=(byte[])code.Clone();
            var (now,blocked)=CodeTweaks3ds.Read(family,code,battle);
            check(now==new CodeTweaks()&&CodeTweaks3ds.Keys.All(blocked.ContainsKey)&&blocked.ContainsKey(CodeTweaks3ds.Single),family+"_Unknown_EverythingIsBlocked");
            reject(()=>CodeTweaks3ds.Apply(family,code,battle,now with{InstantText=true}),family+"_Unknown_TextIsRefused");
            reject(()=>CodeTweaks3ds.Apply(family,code,battle,now with{NurseHelp=true}),family+"_Unknown_NurseIsRefused");
            reject(()=>CodeTweaks3ds.Apply(family,code,battle,now with{Experience=CodeTweaks3ds.LeastExperience-1}),family+"_ExperienceTooLow");
            reject(()=>CodeTweaks3ds.Apply(family,code,battle,now with{Experience=CodeTweaks3ds.MostExperience(family)+1}),family+"_ExperienceTooHigh");
            check(code.SequenceEqual(was),family+"_Unknown_NothingIsWritten");
            // The text speeds alone: a place that is known can be changed and given back while the rest stays blocked.
            uint[] letters=[2,1,0,0,1,1,1,255,2,2,4,255,2,2,2,255];
            for(int i=0;i<letters.Length;i++)BitConverter.GetBytes(letters[i]).CopyTo(code,CodeTweaks3ds.TextPlace(family)+i*4);
            was=(byte[])code.Clone();var on=CodeTweaks3ds.Apply(family,code,battle,now with{InstantText=true});
            check(on.Code.Zip(was).Count(p=>p.First!=p.Second)==3&&on.Battle.SequenceEqual(battle)&&CodeTweaks3ds.Read(family,on.Code,on.Battle).Now.InstantText,family+"_Text_OnlyTheFastSpeedChanges");
            check(CodeTweaks3ds.Apply(family,on.Code,on.Battle,now).Code.SequenceEqual(was)&&code.SequenceEqual(was),family+"_Text_ItComesBack");
            check(TrainerTeams3ds.Supports(family)&&TrainerTeams3ds.Read(family,code) is null,family+"_Unknown_TeamsSaySo");
            reject(()=>TrainerTeams3ds.Install(family,code),family+"_Unknown_TeamsAreRefused");
        }
        check(!CodeTweaks3ds.Supports(null)&&!CodeTweaks3ds.Supports("GS")&&!TrainerTeams3ds.Supports(null)&&!Gen6SinglePurchase.Supports("USUM"),"Families_OnlyTheKnownOnes");
        check(Gen6SinglePurchase.Parse("5,3").Order().SequenceEqual([3,5])&&Gen6SinglePurchase.Text([5,3,5])=="3,5"&&Gen6SinglePurchase.Parse(null).Count==0,"Gen6_UnlimitedListRoundTrip");

        foreach(string title in new[]{"0100ABF008968000","01008DB008C2C000"})
        {
            check(SwordShieldCodeTweaks.Supports(title),"Switch_"+title+"_Supported");
            reject(()=>SwordShieldCodeTweaks.Build(title,new byte[0x200],new SwitchCodeTweaks{InstantText=true}),"Switch_"+title+"_AnUnknownProgramIsRefused");
        }
        reject(()=>SwordShieldCodeTweaks.QuickNurse(new byte[64]),"Switch_AnUnknownNurseIsRefused");
        foreach(int owner in new[]{1,149,436})foreach(int number in new[]{1,2,3,4})
        {
            int id=SwordShieldTeams.Id(owner,number);
            check(SwordShieldTeams.Owner(id)==owner&&SwordShieldTeams.Number(id)==number&&SwordShieldTeams.IsExtra(id)==(number>1),$"Switch_Team_{owner}_{number}");
        }
        check(SwordShieldSinglePurchase.Text([9,4,9])=="4,9"&&SwordShieldSinglePurchase.Parse("4,9").SequenceEqual([4,9])&&SwordShieldSinglePurchase.Text([]) is null,"Switch_UnlimitedListRoundTrip");

        // DS: what is off is not in the recipe, and each new key is there when it is on.
        string off=System.Text.Json.JsonSerializer.Serialize(new NdsTweakOptions());
        var every=new NdsTweakOptions{ChangeNature=true,RememberMoves=true,RenameInMenu=true,SeveralCandies=true,SinglePurchase=true,UnlimitedItems="50",PersistentItems=true,
            PlayerLevelCaps="10,20,30,40,50,60,70,80,90",ExperiencePercent=150,EndlessCandy=true,EndlessRepel=true,EndlessCure=true,ShinyRolls=2,BadgeShop="1,1,1"};
        string on2=System.Text.Json.JsonSerializer.Serialize(every);
        string[] keys=["ChangeNature","RememberMoves","RenameInMenu","SeveralCandies","SinglePurchase","UnlimitedItems","PersistentItems","PlayerLevelCaps","ExperiencePercent","EndlessCandy","EndlessRepel","EndlessCure","ShinyRolls","BadgeShop"];
        check(keys.All(k=>!off.Contains("\""+k+"\"")&&on2.Contains("\""+k+"\"")),"Ds_KeysOnlyWhenTheyAreUsed");
        check(System.Text.Json.JsonSerializer.Deserialize<NdsTweakOptions>(on2)==every,"Ds_OptionsRoundTrip");
        check(Gen5NurseMenu.Has(new(){ChangeNature=true})&&!Gen5NurseMenu.Has(new())&&Gen5Battle.Has(new(){ExperiencePercent=50})&&!Gen5Battle.Has(new())&&Gen4Code.Has(new(){SeveralCandies=true})&&!Gen4Code.Has(new()),"Ds_EachEngineKnowsItsOptions");
    }
}
