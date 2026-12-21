using System.Buffers.Binary;
using System.IO;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services.Switch;

/// <summary>«Aceptar cualquier Pokémon en los intercambios» on a real Sword or Shield 1.3.2 extraction (read-only; exports go to a temporary folder).</summary>
internal static class SwitchTradeAnyRealChecks
{
    private static uint Word(ReadOnlySpan<byte> text,int at)=>BinaryPrimitives.ReadUInt32LittleEndian(text[at..]);
    private static int Target(uint w,int at)=>(w>>24)==0x37?at+(int)(((w>>5)&0x3FFF)<<18)/(1<<16):at+(int)(((w>>5)&0x7FFFF)<<13)/(1<<11);
    internal static void Run(string root,Action<bool,string> check)
    {
        byte[] main=File.ReadAllBytes(Path.Combine(root,"exefs/main"));
        string title=Convert.ToHexString(main.AsSpan(0x40,4))=="A3B75BCD"?"0100ABF008968000":"01008DB008C2C000";
        byte[] text=SwordSurpriseMod.ReadSegment(main,0);int at=SwordShieldTradeAnyMon.TextOffset;
        // The filter: egg-or-corrupt getter in mode 2, required species loaded from the filter, then «cbz species» before «tbnz egg».
        check(Word(text,at-0x18)==0x321F03E1&&(Word(text,at-0x10)&0xFC000000)==0x94000000&&Word(text,at-0x8)==0xB9400116&&Word(text,at)==0x340000F6&&Word(text,at+4)==0x37001B15,"SwshTradeAny_FilterHasTheExpectedInstructions");
        byte[] ips=SwordShieldTradeAnyMon.Build(title,main);
        byte[] image=new byte[0x100+text.Length];text.CopyTo(image,0x100);int p=5;
        while(p<ips.Length-4){int o=(int)BinaryPrimitives.ReadUInt32BigEndian(ips.AsSpan(p));int n=BinaryPrimitives.ReadUInt16BigEndian(ips.AsSpan(p+4));ips.AsSpan(p+6,n).CopyTo(image.AsSpan(o));p+=6+n;}
        var patched=image.AsSpan(0x100);uint w0=Word(patched,at),w1=Word(patched,at+4);
        // Same two branches with the same destinations, in the other order: tbnz w21 (egg/corrupt → reject) first, then cbz w22.
        check((w0&0xFF00001F)==0x37000015&&Target(w0,at)==Target(Word(text,at+4),at+4)&&(w1&0xFF00001F)==0x34000016&&Target(w1,at+4)==Target(Word(text,at),at)&&
            patched[..at].SequenceEqual(text.AsSpan(0,at))&&patched[(at+8)..].SequenceEqual(text.AsSpan(at+8)),"SwshTradeAny_IpsOnlySwapsTheTwoBranches");
        byte[] other=(byte[])main.Clone();other[0x40]^=0xFF;bool rejected=false;try{SwordShieldTradeAnyMon.Build(title,other);}catch(NotSupportedException){rejected=true;}
        check(rejected,"SwshTradeAny_OtherBuildRejected");
        // RomFS: every record asks for species 0 and form 255; every other field reads as before (Verify reopens and compares).
        byte[] source=File.ReadAllBytes(Path.Combine(root,"romfs",SwordShieldTradeAnyMon.Path));byte[] any=SwordShieldTradeAnyMon.AcceptAny(source);
        var fb=new SwitchFlatBuffer(any);var records=fb.Tables(fb.Root,0,true);
        check(records.Length==23&&records.All(t=>fb.I32(fb.Field(t,18,4))==0&&fb.Data[fb.Field(t,17,1)]==255&&fb.I32(fb.Field(t,19,4))==25),"SwshTradeAny_EveryRecordAsksForAnyPokemon");
        check(SwordShieldTradeAnyMon.AcceptAny(any).AsSpan().SequenceEqual(SwordShieldTradeAnyMon.AcceptAny(any))&&new SwitchFlatBuffer(SwordShieldTradeAnyMon.AcceptAny(any)).Tables(0+new SwitchFlatBuffer(any).Root,0,true).Length==23,"SwshTradeAny_TransformIsStable");
        string temp=Path.Combine(Path.GetTempPath(),"swsh-trade-any-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            var project=SwordShieldProject.Open(root);project.UndoEnabled=true;
            check(project.TradeAnySupported&&!project.TradesAcceptAny&&!project.HasChanges,"SwshTradeAny_OffByDefault");
            string before=project.RevisionHash;project.SetTradesAcceptAny(true);
            check(project.TradesAcceptAny&&project.HasChanges&&project.RevisionHash!=before&&project.TradeAnyHistory.Count==1,"SwshTradeAny_ProjectRecordsTheOperation");
            string ryujinx=Path.Combine(temp,"ryujinx"),atmosphere=Path.Combine(temp,"atmosphere");project.Export(ryujinx,SwitchModLayout.Ryujinx);project.Export(atmosphere,SwitchModLayout.Atmosphere);
            string file=SwordShieldExeFs.FileName(title);
            check(File.ReadAllBytes(Path.Combine(ryujinx,"exefs",file)).SequenceEqual(ips)&&File.ReadAllBytes(Path.Combine(atmosphere,"atmosphere/exefs_patches",SwordShieldProject.ExeFsPatchFolder,file)).SequenceEqual(ips)&&
                File.ReadAllBytes(Path.Combine(ryujinx,"romfs",SwordShieldTradeAnyMon.Path)).SequenceEqual(any)&&File.ReadAllBytes(Path.Combine(atmosphere,"atmosphere/contents",title,"romfs",SwordShieldTradeAnyMon.Path)).SequenceEqual(any)&&
                Directory.GetFiles(ryujinx,"*",SearchOption.AllDirectories).Count(f=>f.Contains(Path.DirectorySeparatorChar+"romfs"+Path.DirectorySeparatorChar))==1&&!File.Exists(Path.Combine(ryujinx,"exefs/main")),"SwshTradeAny_ExportsTheTradeFileAndTheIps");
            // With «Quitar el afecto» too: one IPS per Build ID with both records.
            project.SetAffectionRemoved(true);string both=Path.Combine(temp,"both");project.Export(both,SwitchModLayout.Ryujinx);
            check(Directory.GetFiles(Path.Combine(both,"exefs")).Length==1&&File.ReadAllBytes(Path.Combine(both,"exefs",file)).SequenceEqual(SwordShieldExeFs.Combine(new[]{SwordShieldAffection.Build(title,main),ips})),"SwshTradeAny_OneIpsWithBothPatches");
            var recipe=project.CaptureGlobal();var profile=SwitchProfiles.FromRecipe(recipe,"Intercambios",DateTime.UtcNow);
            check(profile.Operations.Any(o=>o.Type=="nx.runtime.trade-any")&&profile.Operations.Any(o=>o.Type=="nx.runtime.affection"),"SwshTradeAny_ProfileV2Action");
            var replay=SwordShieldProject.Open(root);replay.ApplyGlobal(replay.PreviewGlobal(recipe,keepSeeds:true));
            check(replay.TradesAcceptAny&&replay.AffectionRemoved&&replay.RevisionHash==project.RevisionHash,"SwshTradeAny_RecipeReplaysTheSameState");
            project.SetTradesAcceptAny(false);project.SetAffectionRemoved(false);check(!project.TradesAcceptAny&&project.RevisionHash==before,"SwshTradeAny_RestoreReturnsToTheOriginalState");
            project.Undo();check(!project.TradesAcceptAny&&project.AffectionRemoved,"SwshTradeAny_UndoStepsBackOneOperation");
            // Order does not matter: randomized offers keep their new species and also get the wildcards.
            SwordShieldProject Make(bool anyFirst){var x=SwordShieldProject.Open(root);if(anyFirst)x.SetTradesAcceptAny(true);x.ApplyData(x.PreviewData(SwordShieldDataSection.Trades,null,new SwordShieldDataOptions(77)));if(!anyFirst)x.SetTradesAcceptAny(true);return x;}
            var first=Make(true);var last=Make(false);string a=Path.Combine(temp,"a"),b=Path.Combine(temp,"b");first.Export(a,SwitchModLayout.Ryujinx);last.Export(b,SwitchModLayout.Ryujinx);
            byte[] ta=File.ReadAllBytes(Path.Combine(a,"romfs",SwordShieldTradeAnyMon.Path));var fa=new SwitchFlatBuffer(ta);
            check(ta.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(b,"romfs",SwordShieldTradeAnyMon.Path)))&&!ta.AsSpan().SequenceEqual(any)&&fa.Tables(fa.Root,0,true).All(t=>fa.I32(fa.Field(t,18,4))==0),"SwshTradeAny_ComposesWithTradeRandomizationInAnyOrder");
            // The trade editor checkbox: it starts from the project state; on its own it applies only this operation.
            var fresh=SwordShieldProject.Open(root);var editor=new SwordShieldRecordEditor(fresh,SwordShieldDataSection.Trades);
            var values=EditorValues.Flatten(editor.RandomOptions);
            check(values.TryGetValue("AcceptAny",out int initial)&&initial==0,"SwshTradeAny_TradeEditorOffersTheOption");
            values["Enabled"]=0;values["AcceptAny"]=1;var proposal=editor.Preview(values,editor.Entries.Select(e=>e.Id).ToArray());
            check(proposal.Changes.Any(c=>c.Field=="Pokémon pedido")&&!fresh.TradesAcceptAny,"SwshTradeAny_TradePreviewShowsItWithoutApplying");
            editor.Apply(proposal);
            check(fresh.TradesAcceptAny&&EditorValues.Flatten(new SwordShieldRecordEditor(fresh,SwordShieldDataSection.Trades).RandomOptions)["AcceptAny"]==1,"SwshTradeAny_TradeApplyEnablesIt");
        }
        finally{Directory.Delete(temp,true);}
    }
}
