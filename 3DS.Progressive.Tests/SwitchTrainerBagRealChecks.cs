using System.Buffers.Binary;
using System.IO;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Services.Switch;

/// <summary>«Sin mochila contra entrenadores» on a real Sword or Shield 1.3.2 (read-only; exports go to a temporary folder). With only exefs/main, the patch alone.</summary>
internal static class SwitchTrainerBagRealChecks
{
    internal static void Run(string root,Action<bool,string> check)
    {
        byte[] main=File.ReadAllBytes(Path.Combine(root,"exefs/main")),text=SwordSurpriseMod.ReadSegment(main,0);const int at=SwordShieldTrainerBag.TextOffset;
        string title=Convert.ToHexString(main.AsSpan(0x40,4))=="A3B75BCD"?"0100ABF008968000":"01008DB008C2C000";
        uint Word(ReadOnlySpan<byte> from,int offset)=>BinaryPrimitives.ReadUInt32LittleEndian(from[offset..]);
        // The comparison is there once, after the question of who the opponent is (bl 0x7F3790), and the branch goes to where the bag is hidden (mov w8,#2 ; str w8,[x19,#0x14]).
        int found=0;for(int o=0;o+12<=text.Length;o+=4)if(text.AsSpan(o,12).SequenceEqual(text.AsSpan(at,12)))found++;
        check(found==1&&Word(text,at-4)==0x97FFC272&&Word(text,at-0x90)==0x321F03E8&&Word(text,at-0x8C)==0xB9001668,"SwshTrainerBag_"+title+"_TheMenuComparisonIsUnique");
        byte[] ips=SwordShieldTrainerBag.Build(title,main),after=(byte[])text.Clone();
        int offset=(int)BinaryPrimitives.ReadUInt32BigEndian(ips.AsSpan(5)),size=BinaryPrimitives.ReadUInt16BigEndian(ips.AsSpan(9));ips.AsSpan(11,size).CopyTo(after.AsSpan(offset-0x100));
        int branch=((int)(Word(after,at+8)<<8)>>13)*4;
        check(offset==at+0x100&&size==12&&ips.Length==5+6+12+4&&Word(after,at)==0x51000408&&Word(after,at+4)==0x7100091F&&(Word(after,at+8)&0xFF00001F)==0x54000009&&at+8+branch==at-0x90,"SwshTrainerBag_"+title+"_TrainersGoToTheSameBranch");
        byte[] other=(byte[])main.Clone();other[0x40]^=0xFF;bool rejected=false;try{SwordShieldTrainerBag.Build(title,other);}catch(NotSupportedException){rejected=true;}
        check(rejected,"SwshTrainerBag_"+title+"_OtherBuildRejected");
        if(!File.Exists(Path.Combine(root,"exefs/main.npdm")))return;
        string temp=Path.Combine(Path.GetTempPath(),"swsh-bag-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            var project=SwordShieldProject.Open(root);project.UndoEnabled=true;string before=project.RevisionHash;
            check(project.TrainerBagSupported&&!project.TrainerBagHidden&&!project.HasChanges,"SwshTrainerBag_OffByDefault");
            project.SetTrainerBagHidden(true);string alone=Path.Combine(temp,"alone"),both=Path.Combine(temp,"both"),file=SwordShieldExeFs.FileName(title);project.Export(alone,SwitchModLayout.Ryujinx);
            check(project.HasChanges&&project.RevisionHash!=before&&File.ReadAllBytes(Path.Combine(alone,"exefs",file)).SequenceEqual(ips)&&!Directory.GetFiles(alone,"*",SearchOption.AllDirectories).Any(f=>Path.GetRelativePath(alone,f).StartsWith("romfs",StringComparison.Ordinal)),"SwshTrainerBag_ExportsOnlyThePatch");
            project.SetAffectionRemoved(true);project.Export(both,SwitchModLayout.Ryujinx);
            check(Directory.GetFiles(Path.Combine(both,"exefs")).Length==1&&File.ReadAllBytes(Path.Combine(both,"exefs",file)).SequenceEqual(SwordShieldExeFs.Combine(new[]{SwordShieldAffection.Build(title,main),ips})),"SwshTrainerBag_SharesThePatchFile");
            var recipe=project.CaptureGlobal();var profile=SwitchProfiles.FromRecipe(recipe,"Mochila",DateTime.UtcNow);var replay=SwordShieldProject.Open(root);replay.ApplyGlobal(replay.PreviewGlobal(recipe,keepSeeds:true));
            check(profile.Operations.Any(o=>o.Type=="nx.runtime.trainer-bag")&&replay.TrainerBagHidden&&replay.AffectionRemoved&&replay.RevisionHash==project.RevisionHash,"SwshTrainerBag_RecipeAndProfileRepeatIt");
            project.SetAffectionRemoved(false);project.SetTrainerBagHidden(false);check(!project.TrainerBagHidden&&project.RevisionHash==before&&project.TrainerBagHistory.Count==2,"SwshTrainerBag_RestoreReturnsToTheOriginalState");
            project.Undo();check(project.TrainerBagHidden,"SwshTrainerBag_UndoBringsItBack");
            var fresh=SwordShieldProject.Open(root);var editor=new SwordShieldRecordEditor(fresh,SwordShieldDataSection.TrainerTeams);var values=ThreeDS.Progressive.Models.EditorValues.Flatten(editor.RandomOptions);
            check(values.TryGetValue("NoTrainerBag",out int initial)&&initial==0,"SwshTrainerBag_TrainerEditorOffersTheOption");
            values["Species"]=0;SwitchParityChecks.NoTrainerExtras(values);values["NoTrainerBag"]=1;var proposal=editor.Preview(values,editor.Entries.Select(e=>e.Id).ToArray());
            check(proposal.Changes.Any(c=>c.Field=="Mochila contra entrenadores"&&c.After=="Quitada")&&!fresh.TrainerBagHidden,"SwshTrainerBag_PreviewShowsItWithoutApplying");
            editor.Apply(proposal);check(fresh.TrainerBagHidden&&!fresh.AffectionRemoved,"SwshTrainerBag_ApplyHidesIt");
        }
        finally{Directory.Delete(temp,true);}
    }
}
