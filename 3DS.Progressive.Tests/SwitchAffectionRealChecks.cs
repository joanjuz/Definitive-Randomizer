using System.Buffers.Binary;
using System.IO;
using System.Text.Json.Nodes;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Services.Switch;

/// <summary>«Quitar la mecánica de afecto» on a real Sword or Shield 1.3.2 extraction (read-only; exports go to a temporary folder).</summary>
internal static class SwitchAffectionRealChecks
{
    internal static void Run(string root,Action<bool,string> check)
    {
        byte[] main=File.ReadAllBytes(Path.Combine(root,"exefs/main"));
        string title=Convert.ToHexString(main.AsSpan(0x40,4))=="A3B75BCD"?"0100ABF008968000":"01008DB008C2C000";
        byte[] text=SwordSurpriseMod.ReadSegment(main,0);
        // The getter: same original bytes, ten callers (nine bl and the b of its wrapper), and it ends reading the friendship byte +0x33E.
        check(text.AsSpan(SwordShieldAffection.TextOffset,8).SequenceEqual(new byte[]{0xF3,0x0F,0x1E,0xF8,0xFD,0x7B,0x01,0xA9}),"SwshAffection_OriginalGetterBytes");
        int callers=0;for(int o=0;o+4<=text.Length;o+=4){uint w=BinaryPrimitives.ReadUInt32LittleEndian(text.AsSpan(o));if((w>>26) is 0x25 or 0x05){int imm=(int)(w&0x3FFFFFF);if((imm&0x2000000)!=0)imm-=0x4000000;if(o+imm*4==SwordShieldAffection.TextOffset)callers++;}}
        check(callers==10,"SwshAffection_TenCallersOfTheGetter");
        check(Enumerable.Range(0,64).Any(i=>BinaryPrimitives.ReadUInt32LittleEndian(text.AsSpan(SwordShieldAffection.TextOffset+i*4))==0x394CFA60),"SwshAffection_GetterReadsTheFriendshipByte");
        // The patch: IPS32 at .text + 0x100, mov w0, wzr ; ret.
        byte[] ips=SwordShieldAffection.Build(title,main);
        byte[] image=new byte[0x100+text.Length];text.CopyTo(image,0x100);int at=5;
        while(at<ips.Length-4){int offset=(int)BinaryPrimitives.ReadUInt32BigEndian(ips.AsSpan(at));int size=BinaryPrimitives.ReadUInt16BigEndian(ips.AsSpan(at+4));ips.AsSpan(at+6,size).CopyTo(image.AsSpan(offset));at+=6+size;}
        var patched=image.AsSpan(0x100);
        check(ips.AsSpan(0,5).SequenceEqual("IPS32"u8)&&ips.AsSpan(ips.Length-4).SequenceEqual("EEOF"u8)&&BinaryPrimitives.ReadUInt32LittleEndian(patched[SwordShieldAffection.TextOffset..])==0x2A1F03E0&&BinaryPrimitives.ReadUInt32LittleEndian(patched[(SwordShieldAffection.TextOffset+4)..])==0xD65F03C0&&
            patched[..SwordShieldAffection.TextOffset].SequenceEqual(text.AsSpan(0,SwordShieldAffection.TextOffset))&&patched[(SwordShieldAffection.TextOffset+8)..].SequenceEqual(text.AsSpan(SwordShieldAffection.TextOffset+8)),"SwshAffection_IpsChangesOnlyTheTwoInstructions");
        byte[] other=(byte[])main.Clone();other[0x40]^=0xFF;bool rejected=false;try{SwordShieldAffection.Build(title,other);}catch(NotSupportedException){rejected=true;}
        check(rejected,"SwshAffection_OtherBuildRejected");
        // Through the project: export for Ryujinx and Atmosphère, recipe and Profile V2 action, replay, restore and undo.
        string temp=Path.Combine(Path.GetTempPath(),"swsh-affection-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            var project=SwordShieldProject.Open(root);project.UndoEnabled=true;
            check(project.AffectionSupported&&!project.AffectionRemoved&&!project.HasChanges,"SwshAffection_OffByDefault");
            string before=project.RevisionHash;project.SetAffectionRemoved(true);
            check(project.AffectionRemoved&&project.HasChanges&&project.RevisionHash!=before&&project.AffectionHistory.Count==1,"SwshAffection_ProjectRecordsTheOperation");
            string ryujinx=Path.Combine(temp,"ryujinx"),atmosphere=Path.Combine(temp,"atmosphere");project.Export(ryujinx,SwitchModLayout.Ryujinx);project.Export(atmosphere,SwitchModLayout.Atmosphere);
            string file=SwordShieldAffection.FileName(title);
            check(File.ReadAllBytes(Path.Combine(ryujinx,"exefs",file)).SequenceEqual(ips)&&File.ReadAllBytes(Path.Combine(atmosphere,"atmosphere/exefs_patches",SwordShieldProject.AffectionPatchFolder,file)).SequenceEqual(ips)&&
                !File.Exists(Path.Combine(ryujinx,"exefs/main"))&&Directory.GetFiles(ryujinx,"*",SearchOption.AllDirectories).Count(f=>f.Contains(Path.DirectorySeparatorChar+"romfs"+Path.DirectorySeparatorChar))==0,"SwshAffection_ExportsOnlyTheIpsForBothLayouts");
            var recipe=project.CaptureGlobal();var profile=SwitchProfiles.FromRecipe(recipe,"Afecto",DateTime.UtcNow);
            check(profile.Operations.Any(o=>o.Type=="nx.runtime.affection"),"SwshAffection_ProfileV2Action");
            var replay=SwordShieldProject.Open(root);replay.ApplyGlobal(replay.PreviewGlobal(recipe,keepSeeds:true));
            check(replay.AffectionRemoved&&replay.RevisionHash==project.RevisionHash,"SwshAffection_RecipeReplaysTheSameState");
            project.SetAffectionRemoved(false);check(!project.AffectionRemoved&&project.RevisionHash==before&&project.AffectionHistory.Count==2,"SwshAffection_RestoreReturnsToTheOriginalState");
            project.Undo();check(project.AffectionRemoved,"SwshAffection_UndoBringsThePatchBack");
            // The trainer editor checkbox: it starts from the project state and its proposal carries the change.
            var fresh=SwordShieldProject.Open(root);var editor=new SwordShieldRecordEditor(fresh,SwordShieldDataSection.TrainerTeams);
            var values=ThreeDS.Progressive.Models.EditorValues.Flatten(editor.RandomOptions);
            check(values.TryGetValue("NoAffection",out int initial)&&initial==0,"SwshAffection_TrainerEditorOffersTheOption");
            values["Species"]=0;SwitchParityChecks.NoTrainerExtras(values);values["NoAffection"]=1;
            var proposal=editor.Preview(values,editor.Entries.Select(e=>e.Id).ToArray());
            check(proposal.Changes.Any(c=>c.Field=="Mecánica de afecto en combate"&&c.After=="Quitada")&&!fresh.AffectionRemoved,"SwshAffection_TrainerPreviewShowsItWithoutApplying");
            editor.Apply(proposal);
            check(fresh.AffectionRemoved&&ThreeDS.Progressive.Models.EditorValues.Flatten(new SwordShieldRecordEditor(fresh,SwordShieldDataSection.TrainerTeams).RandomOptions)["NoAffection"]==1,"SwshAffection_TrainerApplyRemovesIt");
        }
        finally{Directory.Delete(temp,true);}
    }
}
