using System.IO;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Services.Switch;

/// <summary>The small changes of the program on a real Sword or Shield 1.3.2 (read-only; exports go to a temporary folder). SWSH_TWEAKS_KEEP keeps the exported patches for the emulation.</summary>
internal static class SwitchCodeTweaksRealChecks
{
    internal static void Run(string root,Action<bool,string> check)
    {
        byte[] main=File.ReadAllBytes(Path.Combine(root,"exefs/main"));string title=Convert.ToHexString(main.AsSpan(0x40,4))=="A3B75BCD"?"0100ABF008968000":"01008DB008C2C000",tag="SwshCode_"+title+"_";
        (string Name,SwitchCodeTweaks Value)[] singles=[("candy",new(){EndlessCandy=true}),("repel",new(){EndlessRepel=true}),("cure",new(){EndlessCure=true}),("text",new(){InstantText=true}),("fast",new(){FastBattles=true}),("items",new(){PersistentItems=true}),("obey",new(){TradesObey=true}),("single",new(){SinglePurchase=true,UnlimitedItems="50"})];
        var all=new SwitchCodeTweaks{EndlessCandy=true,EndlessRepel=true,EndlessCure=true,InstantText=true,FastBattles=true,PersistentItems=true,QuickCenter=true,TradesObey=true,SinglePurchase=true,UnlimitedItems="50,79"};
        string? keep=Environment.GetEnvironmentVariable("SWSH_TWEAKS_KEEP");
        foreach(var (name,value) in singles.Append(("all",all)))
        {
            byte[] patch=SwordShieldCodeTweaks.Build(title,main,value)!;check(patch.AsSpan(0,5).SequenceEqual("IPS32"u8)&&patch.Length>15,tag+name);
            if(keep is not null){Directory.CreateDirectory(keep);File.WriteAllBytes(Path.Combine(keep,name+".ips"),patch);}
        }
        check(SwordShieldCodeTweaks.Build(title,main,new()) is null&&SwordShieldCodeTweaks.Build(title,main,new(){QuickCenter=true}) is null,tag+"NothingToPatch");
        foreach(var wrong in new SwitchCodeTweaks[]{new(){UnlimitedItems="50"},new(){SinglePurchase=true,UnlimitedItems="328"},new(){SinglePurchase=true,UnlimitedItems="x"}}){bool refused=false;try{SwordShieldCodeTweaks.Build(title,main,wrong);}catch(InvalidDataException){refused=true;}check(refused,tag+"UnlimitedRefused_"+wrong.UnlimitedItems+wrong.SinglePurchase);}
        byte[] other=(byte[])main.Clone();other[0x40]^=0xFF;bool rejected=false;try{SwordShieldCodeTweaks.Build(title,other,all);}catch(NotSupportedException){rejected=true;}check(rejected,tag+"OtherBuildRejected");
        string scriptPath=Path.Combine(root,"romfs",SwordShieldCodeTweaks.NurseScript);if(!File.Exists(scriptPath)||!File.Exists(Path.Combine(root,"exefs/main.npdm")))return;
        byte[] script=File.ReadAllBytes(scriptPath),quick=SwordShieldCodeTweaks.QuickNurse(script);if(keep is not null)File.WriteAllBytes(Path.Combine(keep,"pokemoncenter.amx"),quick);
        check(!quick.AsSpan().SequenceEqual(script)&&BitConverter.ToInt32(quick)==quick.Length,tag+"Nurse");rejected=false;try{SwordShieldCodeTweaks.QuickNurse(quick);}catch(InvalidDataException){rejected=true;}check(rejected,tag+"NurseOnlyOnce");
        string temp=Path.Combine(Path.GetTempPath(),"swsh-code-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            var project=SwordShieldProject.Open(root);project.UndoEnabled=true;string before=project.RevisionHash;check(!project.CodeTweaked&&!project.HasChanges,tag+"OffByDefault");
            check(project.SetCodeTweaks(all)&&!project.SetCodeTweaks(all)&&project.HasChanges&&project.RevisionHash!=before,tag+"Applied");
            project.SetTrainerBagHidden(true);string mod=Path.Combine(temp,"mod"),file=SwordShieldExeFs.FileName(title);project.Export(mod,SwitchModLayout.Ryujinx);
            check(File.ReadAllBytes(Path.Combine(mod,"exefs",file)).SequenceEqual(SwordShieldExeFs.Combine([SwordShieldTrainerBag.Build(title,main),SwordShieldCodeTweaks.Build(title,main,all)!]))&&File.ReadAllBytes(Path.Combine(mod,"romfs",SwordShieldCodeTweaks.NurseScript)).SequenceEqual(quick),tag+"Exported");
            string sd=Path.Combine(temp,"sd");project.Export(sd,SwitchModLayout.Atmosphere);check(Directory.GetFiles(sd,file,SearchOption.AllDirectories).Length==1&&Directory.GetFiles(sd,"pokemoncenter.amx",SearchOption.AllDirectories).Length==1,tag+"ExportedForTheConsole");
            check(project.SoldInSpecialShops() is {Count:>20} sold&&sold.All(SwordShieldSinglePurchase.Covers),tag+"SoldInSpecialShops");
            var recipe=project.CaptureGlobal();var profile=SwitchProfiles.FromRecipe(recipe,"Código",DateTime.UtcNow);var again=SwordShieldProject.Open(root);again.ApplyGlobal(again.PreviewGlobal(recipe,keepSeeds:true));
            check(profile.Operations.Count(o=>o.Type=="nx.runtime.code-tweaks")==1&&again.CodeTweaks==all&&again.RevisionHash==project.RevisionHash,tag+"ProfileRepeatsIt");
            project.SetCodeTweaks(all with{QuickCenter=false,EndlessCandy=false});check(project.CodeTweaks is {QuickCenter:false,EndlessCandy:false,EndlessRepel:true},tag+"OneOff");
            project.Undo();check(project.CodeTweaks==all,tag+"Undo");
            project.SetCodeTweaks(new());project.SetTrainerBagHidden(false);check(!project.HasChanges&&project.RevisionHash==before&&project.CodeTweaksHistory.Count>=2,tag+"BackToTheOriginal");
        }
        finally{Directory.Delete(temp,true);}
    }
}
