using System.IO;
using System.Text;
using System.Buffers.Binary;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services.Switch;

internal static class SwitchFieldTmReviewChecks
{
    private static byte[] Names(params string[] areas)
    {
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream,Encoding.UTF8,true);
        writer.Write("AHTB"u8);writer.Write(areas.Length);
        foreach(string area in areas){var bytes=Encoding.UTF8.GetBytes(area+"\0");writer.Write(SwitchGfPack.NameHash(area));writer.Write((ushort)bytes.Length);writer.Write(bytes);}
        return stream.ToArray();
    }
    private static Dictionary<string,byte[]> Mixed()
    {
        var files=SwitchFieldTmChecks.Files();var tm=new SwitchGfPack(files[SwordShieldGameplay.PlacementPath]).Read(1);
        var ordinary=new SwitchGfPack(SwitchFieldTmChecks.Files(model:"bin/field/model/unit_obj/unit_obj_itemred01/unit_obj_itemred01")[SwordShieldGameplay.PlacementPath]).Read(1);
        files[SwordShieldGameplay.PlacementPath]=SwitchWorldChecks.Pack(("AreaNameHashTable.tbl",Names("a_0101","a_0202","a_0301","dlc-unreviewed")),("a_0101.bin",tm),("a_0202.bin",ordinary),("a_0301.bin",tm),("dlc-unreviewed.bin",tm),("opaque",new byte[]{4,9,2}));
        return files;
    }
    private static Dictionary<string,byte[]> UnsupportedYellow()
    {
        var files=SwitchFieldTmChecks.Files();var pack=new SwitchGfPack(files[SwordShieldGameplay.PlacementPath]);var fb=new SwitchFlatBuffer(pack.Read(1));
        int zone=fb.Tables(fb.Root,0)[0],holder=fb.Tables(zone,6)[1],yellow=fb.Table(holder,0);
        // Only the MT reader follows this reference; ordinary readers intentionally skip yellow contents.
        BinaryPrimitives.WriteInt32LittleEndian(fb.Data.AsSpan(fb.Field(yellow,7)),int.MaxValue);
        files[SwordShieldGameplay.PlacementPath]=pack.Rewrite(new Dictionary<int,byte[]>{{1,fb.Data}});return files;
    }
    private static string WriteFixture(string parent,Dictionary<string,byte[]> files)
    {
        string root=SwordShieldChecks.Fixture(parent,"source");
        foreach(var p in files){string path=Path.Combine(root,"romfs",p.Key);Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,p.Value);}
        return root;
    }
    private static void RejectMessage(Action action,string expected,Action<bool,string> check,string name)
    {
        try{action();check(false,name);}catch(Exception ex){check(ex.Message.Contains(expected,StringComparison.Ordinal),name);}
    }
    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        var table=SwordShieldChecks.Table();var files=UnsupportedYellow();
        reject(()=>SwordShieldFieldTms.Inventory(files[SwordShieldGameplay.PlacementPath],files[SwordShieldGameplay.ItemHashesPath]),"R01_MTParserRejectsUnsupportedYellow");
        check(SwordShieldWorldData.Read(files,true,false).Count==7,"R01_OrdinaryReaderStillReadsRedAndHidden");
        var config=new SwordShieldGameplayOptions(123,VisibleItems:true,HiddenItems:true);
        var regular=SwordShieldGameplay.Generate(files,table,false,config);
        check(regular.FieldTms is null&&regular.Changes.Count==7&&regular.Changes.All(c=>c.Field=="Objeto"&&c.Before==17&&c.After==4),"R01_OrdinaryRandomizationPreservesPreviousSwapsWithMTOff");
        var input=new SwitchGfPack(files[SwordShieldGameplay.PlacementPath]);var output=new SwitchGfPack(regular.Files()[SwordShieldGameplay.PlacementPath]);
        var offsets=SwordShieldWorldData.Read(files,true,false).SelectMany(c=>Enumerable.Range(c.Offset,8)).ToHashSet();var before=input.Read(1);var after=output.Read(1);
        check(Enumerable.Range(0,before.Length).All(i=>offsets.Contains(i)||before[i]==after[i]),"R01_UnsupportedYellowBytesUntouchedByOrdinaryRandomization");
        reject(()=>SwordShieldGameplay.Generate(files,table,false,config with{FieldTms=true}),"R01_MTRequestStillBlockedInEngine");
        string temp=Path.Combine(Path.GetTempPath(),"dr-field-tm-review-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            string root=WriteFixture(temp,files);var project=SwordShieldProject.Open(root);var editor=new SwordShieldWorldEditor(project,true);
            check(editor.Entries.Count==1&&editor.Read(editor.Entries[0].Id).SelectMany(g=>g.Fields).Count()==7,"R01_OrdinaryEditorOpensDespiteMTIncompatibility");
            check(editor.FieldTmUnavailable?.StartsWith("MT no disponibles:",StringComparison.Ordinal)==true&&editor.RandomOptions.Any(g=>g.Name==editor.FieldTmUnavailable),"R01_ExplicitMTUnavailableDiagnosticInOptions");
            var values=EditorValues.Flatten(editor.RandomOptions);var scope=editor.Entries.Select(e=>e.Id).ToArray();var proposal=editor.Preview(values,scope);editor.Apply(proposal);
            check(project.GameplayHistory.Single().Options.FieldTms==false&&project.GameplayHistory.Single().Changes.Count==7,"R01_OrdinaryEditorPreviewAndApplyRemainAvailable");
            var manual=EditorValues.Flatten(editor.Read(scope[0]));var key=manual.Keys.First();manual[key]=17;editor.Save(scope[0],manual);
            check(project.GameplayHistory.Count==2&&project.GameplayHistory.Last().Changes.Single().Field=="Objeto","R01_OrdinaryManualSaveRemainsAvailable");
            values["FieldTms"]=1;
            RejectMessage(()=>editor.Preview(values,scope),"MT no disponibles:",check,"R01_EditorMTRequestRejectsWithExplicitDiagnostic");
            string source=Path.Combine(root,"romfs",SwordShieldGameplay.PlacementPath);var changed=File.ReadAllBytes(source);changed[^1]^=1;File.WriteAllBytes(source,changed);
            RejectMessage(()=>new SwordShieldWorldEditor(project,true),"La extracción cambió",check,"R01_ChangedSourceNotHiddenByOptionalMTParser");
            RejectMessage(()=>editor.Preview(values,scope),"La extracción cambió",check,"R01_ChangedSourceStillBlocksMTRequest");
            var corrupt=new Dictionary<string,byte[]>(files){[SwordShieldGameplay.PlacementPath]=new byte[24]};
            var corruptRoot=WriteFixture(Path.Combine(temp,"corrupt"),corrupt);
            reject(()=>new SwordShieldWorldEditor(SwordShieldProject.Open(corruptRoot),true),"R01_GeneralArchiveCorruptionStillBlocksOpening");
        }
        finally{Directory.Delete(temp,true);}

        var mixed=Mixed();var both=new SwordShieldGameplayOptions(123,VisibleItems:true,HiddenItems:true){FieldTms=true,WorldScope=new[]{"a_0101","a_0202"}};
        var result=SwordShieldGameplay.Generate(mixed,table,false,both);var mixedInput=new SwitchGfPack(mixed[SwordShieldGameplay.PlacementPath]);var mixedOutput=new SwitchGfPack(result.Files()[SwordShieldGameplay.PlacementPath]);
        check(result.FieldTms is {Modified:2}&&result.Changes.Count(c=>c.Field=="Objeto")==14,"R02_CombinedScopeProcessesKnownAreasWithAndWithoutTMs");
        check(mixedInput.Read(3).SequenceEqual(mixedOutput.Read(3))&&mixedInput.Read(4).SequenceEqual(mixedOutput.Read(4))&&mixedInput.Read(5).SequenceEqual(mixedOutput.Read(5)),"R02_UnselectedMTAndDLCAndOpaqueMembersUnchanged");
        var ordinaryOnly=SwordShieldGameplay.Generate(mixed,table,false,both with{FieldTms=false});var ordinaryPack=new SwitchGfPack(ordinaryOnly.Files()[SwordShieldGameplay.PlacementPath]);
        check(ordinaryPack.Read(2).SequenceEqual(mixedOutput.Read(2)),"R02_IndependentOrdinaryRNGInAreaWithoutTMs");
        var tmOnly=SwordShieldGameplay.Generate(mixed,table,false,new(123){FieldTms=true,WorldScope=new[]{"a_0101","a_0202"}});
        check(tmOnly.FieldTms is {Modified:2}&&new SwitchGfPack(tmOnly.Files()[SwordShieldGameplay.PlacementPath]).Read(2).SequenceEqual(mixedInput.Read(2)),"R02_MTOnlySelectionAllowsKnownEmptyAreaWithoutModifyingIt");
        var empty=both with{WorldScope=new[]{"a_0202"}};var noTms=SwordShieldGameplay.Generate(mixed,table,false,empty);
        check(noTms.FieldTms is {Eligible:0,Modified:0}&&noTms.Changes.Count==7,"R02_CombinedKnownEmptyMTScopeStillRandomizesOrdinaryItems");
        check(noTms.Files()[SwordShieldGameplay.PlacementPath].SequenceEqual(SwordShieldGameplay.Generate(mixed,table,false,empty with{FieldTms=false}).Files()[SwordShieldGameplay.PlacementPath]),"R02_EmptyMTCategoryPreservesOrdinaryOutputByteForByte");
        RejectMessage(()=>SwordShieldGameplay.Generate(mixed,table,false,new(123){FieldTms=true,WorldScope=new[]{"a_0202"}}),"No hay ubicaciones MT",check,"R02_MTOnlyWithoutAnyEligibleLocationStillRejects");
        RejectMessage(()=>SwordShieldGameplay.Generate(mixed,table,false,both with{WorldScope=new[]{"a_0101","unknown"}}),"Área desconocida",check,"R02_UnknownAreaRejectedEvenAlongsideValidArea");
        RejectMessage(()=>SwordShieldGameplay.Generate(mixed,table,false,both with{WorldScope=new[]{"a_0101","dlc-unreviewed"}}),"DLC no habilitado",check,"R02_UnaccreditedDLCMTAreaRejectedEvenAlongsideValidArea");
        reject(()=>SwordShieldGameplay.Generate(mixed,table,false,both with{WorldScope=Array.Empty<string>()}),"R02_EmptyExplicitScopeRejected");
        reject(()=>SwordShieldGameplay.Generate(mixed,table,false,both with{WorldScope=new[]{"a_0101","a_0101"}}),"R02_DuplicateAreaRejected");
        string mixedTemp=Path.Combine(Path.GetTempPath(),"dr-field-tm-scope-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(mixedTemp);
        try
        {
            var project=SwordShieldProject.Open(WriteFixture(mixedTemp,mixed));var editor=new SwordShieldWorldEditor(project,true);var values=EditorValues.Flatten(editor.RandomOptions);values["FieldTms"]=1;values["TmSeed"]=123;
            // A filter selecting two of the available regions must remain precisely that selection.
            var selected=editor.Entries.Where(e=>e.Name.EndsWith("a_0101",StringComparison.Ordinal)||e.Name.EndsWith("a_0202",StringComparison.Ordinal)).Select(e=>e.Id).ToArray();
            var proposal=editor.Preview(values,selected);editor.Apply(proposal);var history=project.GameplayHistory.Single();
            check(history.Options.Seed==123&&history.Options.WorldScope!.SequenceEqual(new[]{"a_0101","a_0202"})&&history.FieldTms?.Modified==2,"R02_EditorPreservesExplicitPartialScopeAndEffectiveSeed");
            check(history.Changes.All(c=>c.Location.StartsWith("a_0101/",StringComparison.Ordinal)||c.Location.StartsWith("a_0202/",StringComparison.Ordinal)),"R02_EditorNeverExpandsSelection");
        }
        finally{Directory.Delete(mixedTemp,true);}
    }
}
