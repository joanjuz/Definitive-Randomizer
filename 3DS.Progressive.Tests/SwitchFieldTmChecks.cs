using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Buffers.Binary;
using System.Security.Cryptography;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Services.Switch;
using ThreeDS.Progressive.Models;

internal static class SwitchFieldTmChecks
{
    internal static Dictionary<string,byte[]> Files(int[]? ids=null,bool events=false,bool empty=false,string? model=null)
    {
        var b=new SwordShieldGameplayChecks.BufferFixture();int root=b.Table(1,0),zones=b.Vector(6,4);b.Ref(b.Field(root,0),zones);
        for(int z=0;z<6;z++)
        {
            int zone=b.Table(20,6,19),holders=b.Vector(4,4);b.Ref(zones+4+4*z,zone);b.Ref(b.Field(zone,6),holders);
            int hidden=b.Vector(1,4),hh=b.Table(1,0),hi=b.Table(4,2,3),chances=b.Vector(1,4),chance=b.Table(3,0,1,2);
            b.Ref(b.Field(zone,19),hidden);b.Ref(hidden+4,hh);b.Ref(b.Field(hh,0),hi);b.Ref(b.Field(hi,2),chances);b.Ref(chances+4,chance);b.Long(b.Field(chance,0),109);b.Int(b.Field(chance,1),100);b.Int(b.Field(chance,2),3);b.Int(b.Field(hi,3),45);
            for(int j=0;j<4;j++)
            {
                int holder=b.Table(1,0),item=b.Table(10,1,2,5,6,7,8,9);b.Ref(holders+4+4*j,holder);b.Ref(b.Field(holder,0),item);
                b.Ref(b.Field(item,2),b.String(model??(z==0&&j==0?"bin/field/model/unit_obj/unit_obj_itemred01/unit_obj_itemred01":SwordShieldFieldTms.YellowModel)));b.Long(b.Field(item,1),0x68C3754F4BF8081AUL);b.Long(b.Field(item,5),events?12UL:0xCBF29CE484222645UL);
                int flags=b.Vector(empty?0:8,8);b.Ref(b.Field(item,6),flags);if(!empty){b.Long(flags+4,z==0&&j==0?109UL:100UL);for(int n=1;n<8;n++)b.Long(flags+4+8*n,0xCBF29CE484222645UL);}
                int quantities=b.Vector(8,4);b.Ref(b.Field(item,7),quantities);b.Int(quantities+4,1);b.Int(b.Field(item,8),1);
                int aux=b.Table(2,0,1);b.Ref(b.Field(item,9),aux);b.Int(b.Field(aux,0),1);b.Ref(b.Field(aux,1),b.Table(0));
            }
        }
        byte[] area=b.Finish(root),names=new byte[25];"AHTB"u8.CopyTo(names);BinaryPrimitives.WriteInt32LittleEndian(names.AsSpan(4),1);BinaryPrimitives.WriteUInt16LittleEndian(names.AsSpan(16),7);Encoding.UTF8.GetBytes("a_0101").CopyTo(names,18);
        ids??=new[]{1230,328,419,618,620,690,693,1130,1229,17,4};var hashes=new byte[4+ids.Length*16];BinaryPrimitives.WriteInt32LittleEndian(hashes,ids.Length);
        for(int n=0;n<ids.Length;n++){BinaryPrimitives.WriteUInt64LittleEndian(hashes.AsSpan(4+n*16),(ulong)(100+n));BinaryPrimitives.WriteInt32LittleEndian(hashes.AsSpan(12+n*16),ids[n]);}
        var members=new[]{("AreaNameHashTable.tbl",names),("a_0101.bin",area),("opaque",new byte[]{8,7,6})};
        var archive=SwitchWorldChecks.Pack(members.Select(p=>(p.Item1,SwitchGfPack.EncodeLz4(p.Item2))).ToArray());int ft=(int)BinaryPrimitives.ReadInt64LittleEndian(archive.AsSpan(24));
        for(int n=0;n<members.Length;n++){archive[ft+n*24+2]=2;BinaryPrimitives.WriteInt32LittleEndian(archive.AsSpan(ft+n*24+4),members[n].Item2.Length);}
        return new(){{SwordShieldGameplay.PlacementPath,archive},{SwordShieldGameplay.ItemHashesPath,hashes}};
    }
    private static string Fixture(string temp,bool shield=false)
    {
        string root=SwordShieldChecks.Fixture(temp,shield?"shield":"sword",shield);
        foreach(var p in Files()){string path=Path.Combine(root,"romfs",p.Key);Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,p.Value);}
        return root;
    }
    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        var files=Files();byte[] source=files[SwordShieldGameplay.PlacementPath],hashes=files[SwordShieldGameplay.ItemHashesPath];var table=SwordShieldChecks.Table();
        var inventory=SwordShieldFieldTms.Inventory(source,hashes);
        check(inventory.Pool.SequenceEqual(new[]{328,419,618,620,690,693,1230}),"FieldTM_DiscontinuousPoolSortedWithoutTRsOrOrdinaryItems");
        foreach(int id in new[]{328,419,618,619,620,690,691,692,693,1230})check(SwordShieldFieldTms.IsTm(id),"FieldTM_Whitelist_"+id);
        foreach(int id in new[]{0,1,327,420,617,621,689,694,1130,1229,1278,1279,1607})check(!SwordShieldFieldTms.IsTm(id)&&!SwordShieldGameplay.IsAllowedItem(328),"FieldTM_Excludes_"+id);
        check(SwordShieldFieldTms.Label(1230)=="MT00"&&SwordShieldFieldTms.Label(328)=="MT01"&&SwordShieldFieldTms.Label(419)=="MT92"&&SwordShieldFieldTms.Label(618)=="MT93"&&SwordShieldFieldTms.Label(693)=="MT99","FieldTM_Labels");
        var options=new SwordShieldGameplayOptions(123){FieldTms=true};var a=SwordShieldGameplay.Generate(files,table,false,options);var b=SwordShieldGameplay.Generate(files,table,false,options);
        check(a.FieldTms is {Eligible:2,Modified:2,Protected:21}&&a.Changes.All(c=>c.Before==1230&&c.After!=1230&&SwordShieldFieldTms.IsTm(c.After)),"FieldTM_OnlyTMOptionChangesReviewedLocationsToOtherTMs");
        check(a.Files()[SwordShieldGameplay.PlacementPath].SequenceEqual(b.Files()[SwordShieldGameplay.PlacementPath]),"FieldTM_SameSeedSameBytes");
        check(Enumerable.Range(0,20).Select(seed=>Convert.ToHexString(SHA256.HashData(SwordShieldGameplay.Generate(files,table,false,options with{Seed=(uint)seed}).Files()[SwordShieldGameplay.PlacementPath]))).Distinct().Count()>3,"FieldTM_DifferentSeedsVary");
        var originalPack=new SwitchGfPack(source);var outputPack=new SwitchGfPack(a.Files()[SwordShieldGameplay.PlacementPath]);var before=originalPack.Read(1);var after=outputPack.Read(1);var allowed=inventory.Locations.Where(p=>p.Eligible).SelectMany(p=>Enumerable.Range(p.Offset,8)).ToHashSet();
        check(before.Length==after.Length&&Enumerable.Range(0,before.Length).All(i=>allowed.Contains(i)||before[i]==after[i]),"FieldTM_OnlyFirstHashesChangePreservesAllOtherBytes");
        check(outputPack.Read(0).SequenceEqual(originalPack.Read(0))&&outputPack.Read(2).SequenceEqual(originalPack.Read(2))&&source.SequenceEqual(files[SwordShieldGameplay.PlacementPath]),"FieldTM_AHTBAndOpaqueSiblingsAndSourcePreserved");
        var packed=a.Files()[SwordShieldGameplay.PlacementPath];int fileTable=(int)BinaryPrimitives.ReadInt64LittleEndian(packed.AsSpan(24));
        for(int n=0;n<3;n++)
        {
            int entry=fileTable+24*n,offset=BinaryPrimitives.ReadInt32LittleEndian(packed.AsSpan(entry+16)),length=BinaryPrimitives.ReadInt32LittleEndian(packed.AsSpan(entry+8));var block=packed.AsSpan(offset,length);int cursor=1,literal=block[0]>>4;
            if(literal==15){int extra;do{extra=block[cursor++];literal+=extra;}while(extra==255);}
            check((block[0]&15)==0&&cursor+literal==length&&block.Slice(cursor,literal).SequenceEqual(outputPack.Read(n)),"FieldTM_IndependentLiteralLz4Decoder_"+n);
        }
        check(SwordShieldGameplay.Generate(files,table,false,new(123)).Files().Count==0,"FieldTM_DisabledDoesNotTouchOrLoadPlacement");
        var ordinary=new SwordShieldGameplayOptions(88,VisibleItems:true,HiddenItems:true);
        var ordinaryBefore= new SwitchGfPack(SwordShieldGameplay.Generate(files,table,false,ordinary).Files()[SwordShieldGameplay.PlacementPath]).Read(1);
        var ordinaryWith= new SwitchGfPack(SwordShieldGameplay.Generate(files,table,false,ordinary with{FieldTms=true}).Files()[SwordShieldGameplay.PlacementPath]).Read(1);
        check(Enumerable.Range(0,ordinaryBefore.Length).All(i=>allowed.Contains(i)||ordinaryBefore[i]==ordinaryWith[i]),"FieldTM_OrdinaryVisibleHiddenRandomizationIndependent");
        check(!JsonSerializer.Deserialize<SwordShieldGameplayOptions>("{\"Seed\":12}")!.FieldTms,"FieldTM_OldRecipeMissingOptionIsDisabled");
        foreach(var wrong in new[]{Files(new[]{1130,1229}),Files(events:true),Files(empty:true),Files(model:"unknown"),Files(new[]{1230})})reject(()=>SwordShieldGameplay.Generate(wrong,table,false,options),"FieldTM_RejectUnsafeOrInsufficient_"+Convert.ToHexString(SHA256.HashData(wrong[SwordShieldGameplay.ItemHashesPath])).Substring(0,5)+wrong[SwordShieldGameplay.PlacementPath].Length);
        var ambiguous=Files(new[]{1230,328});var hm=ambiguous[SwordShieldGameplay.ItemHashesPath];BinaryPrimitives.WriteUInt64LittleEndian(hm.AsSpan(20),100);reject(()=>SwordShieldGameplay.Generate(ambiguous,table,false,options),"FieldTM_AmbiguousForwardHashBlocked");
        var inverse=Files(new[]{1230,1230,328});reject(()=>SwordShieldGameplay.Generate(inverse,table,false,options),"FieldTM_AmbiguousReverseHashProtected");
        reject(()=>SwordShieldGameplay.Generate(files,table,false,options with{WorldScope=new[]{"dlc-unknown"}}),"FieldTM_UnaccreditedAreaBlocked");
        reject(()=>SwordShieldFieldTms.Inventory(new byte[20],hashes),"FieldTM_IncompatibleArchiveBlocked");
        reject(()=>SwordShieldFieldTms.Inventory(source,new byte[7]),"FieldTM_IncompatibleHashTableBlocked");
        var aliased=new SwitchFlatBuffer(before);int firstZone=aliased.Tables(aliased.Root,0)[3],firstHolder=aliased.Tables(firstZone,6)[3],firstItem=aliased.Table(firstHolder,0),reference=aliased.Field(firstItem,6);
        int secondOffset=inventory.Locations.Single(p=>p.Eligible&&p.Zone==5).Offset;
        BinaryPrimitives.WriteInt32LittleEndian(aliased.Data.AsSpan(reference),secondOffset-4-reference);
        var aliasFiles=new Dictionary<string,byte[]>(files){[SwordShieldGameplay.PlacementPath]=originalPack.Rewrite(new Dictionary<int,byte[]>{{1,aliased.Data}})};
        reject(()=>SwordShieldGameplay.Generate(aliasFiles,table,false,options),"FieldTM_AllAliasesProtectedIncludingFirstReference");
        var encounter=SwitchWorldChecks.Pack(("encount_k.bin",SwordShieldGameplayChecks.Encounter()));files[SwordShieldGameplay.EncountersPath]=encounter;
        var wild=new SwordShieldGameplayOptions(77,HiddenEncounters:true);var wildBefore=SwordShieldGameplay.Generate(files,table,false,wild);var wildWith=SwordShieldGameplay.Generate(files,table,false,wild with{FieldTms=true});
        check(wildBefore.Files()[SwordShieldGameplay.EncountersPath].SequenceEqual(wildWith.Files()[SwordShieldGameplay.EncountersPath]),"FieldTM_IndependentEncounterRandomStream");
        string temp=Path.Combine(Path.GetTempPath(),"dr-field-tm-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            foreach(bool shield in new[]{false,true})
            {
                var project=SwordShieldProject.Open(Fixture(temp,shield));var preview=project.PreviewGameplay(options);check(project.GameplayHistory.Count==0,"FieldTM_PreviewDoesNotApply_"+shield);project.ApplyGameplay(preview);
                check(project.GameplayHistory.Single().FieldTms is {Pool.Count:7,Dependencies.Count:2},"FieldTM_HistoryRecordsEffectivePoolAndDependencies_"+shield);
                reject(()=>project.ApplyGameplay(preview),"FieldTM_RejectStalePreview_"+shield);
                var recipe=project.CaptureGlobal();check(recipe["Actions"]![0]!["Kind"]!.GetValue<string>()=="gameplay.random","FieldTM_CaptureMTOnlyAsRandomNotManual_"+shield);
                var legacy=(JsonObject)recipe.DeepClone();legacy["Actions"]![0]!["Parameters"]!.AsObject().Remove("FieldTms");
                var oldPreview=SwordShieldProject.Open(project.Root).PreviewGlobal(legacy);
                check(oldPreview.Changes==0,"FieldTM_OldGlobalRecipeDoesNotEnableMTs_"+shield);
                var replay=SwordShieldProject.Open(project.Root).PreviewGlobal(recipe);check(replay.Staged.GameplayHistory.Single().FieldTms is {Modified:2}&&replay.AppliedRecipe["Actions"]![0]!["Parameters"]!["Seed"]!.GetValue<uint>()==replay.Staged.GameplayHistory.Single().FieldTms!.Seed,"FieldTM_GlobalRecordsFreshEffectiveSeed_"+shield);
                var outputs=project.BatchGlobal(recipe,2,temp,"batch-"+shield,SwitchModLayout.Ryujinx);check(outputs.Count==2&&outputs.All(p=>File.Exists(Path.Combine(p.Folder,"romfs",SwordShieldGameplay.PlacementPath))),"FieldTM_BatchTMOnlyExportsTwoMods_"+shield);
                string path=Path.Combine(project.Root,"romfs",SwordShieldGameplay.ItemHashesPath);var bytes=File.ReadAllBytes(path);var fresh=SwordShieldProject.Open(project.Root);var pending=fresh.PreviewGameplay(options);bytes[^1]^=1;File.WriteAllBytes(path,bytes);reject(()=>fresh.ApplyGameplay(pending),"FieldTM_ChangedSourceBlocked_"+shield);
            }
        }
        finally{Directory.Delete(temp,true);}
        SwitchFieldTmReviewChecks.Run(check,reject);
    }
    internal static void Probe(string root,string destination)
    {
        if(Directory.Exists(destination))throw new IOException("El destino del probe debe ser nuevo.");Directory.CreateDirectory(destination);
        var project=SwordShieldProject.Open(root);var files=new[]{SwordShieldGameplay.PlacementPath,SwordShieldGameplay.ItemHashesPath}.ToDictionary(p=>p,p=>File.ReadAllBytes(Path.Combine(root,"romfs",p)));
        var inventory=SwordShieldFieldTms.Inventory(files[SwordShieldGameplay.PlacementPath],files[SwordShieldGameplay.ItemHashesPath]);
        var a=project.PreviewGameplay(new(20261211){FieldTms=true});var b=project.PreviewGameplay(new(20261211){FieldTms=true});
        if(!a.Result.Files()[SwordShieldGameplay.PlacementPath].SequenceEqual(b.Result.Files()[SwordShieldGameplay.PlacementPath]))throw new Exception("Non deterministic MT preview.");
        var original=new SwitchGfPack(files[SwordShieldGameplay.PlacementPath]);var result=new SwitchGfPack(a.Result.Files()[SwordShieldGameplay.PlacementPath]);
        for(int m=0;m<original.Count;m++)
        {
            var before=original.Read(m);var after=result.Read(m);var offsets=inventory.Locations.Where(p=>p.Eligible&&p.Member==m).SelectMany(p=>Enumerable.Range(p.Offset,8)).ToHashSet();
            if(before.Length!=after.Length||Enumerable.Range(0,before.Length).Any(i=>before[i]!=after[i]&&!offsets.Contains(i)))throw new Exception("Unexpected member bytes changed.");
        }
        project.ApplyGameplay(a);var exported=project.Export(Path.Combine(destination,"mod"),SwitchModLayout.Ryujinx);
        foreach(var p in files)if(!File.ReadAllBytes(Path.Combine(root,"romfs",p.Key)).SequenceEqual(p.Value))throw new Exception("Source changed.");
        File.WriteAllText(Path.Combine(destination,"inventory.json"),JsonSerializer.Serialize(new{project.Identity,Inventory=inventory,Report=a.Result.FieldTms,Changes=a.Result.Changes},new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"PASS MT real {project.Identity.Game}: {inventory.Locations.Count} amarillas, {a.Result.FieldTms!.Eligible} elegibles, {a.Result.FieldTms.Protected} protegidas, {a.Result.FieldTms.Modified} cambios; {original.Count} miembros verificados. Salida aislada, sin juego.");
    }
    internal static void RunUi(Action<bool,string> check)
    {
        string temp=Path.Combine(Path.GetTempPath(),"dr-field-tm-ui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            var project=SwordShieldProject.Open(Fixture(temp));var editor=new SwordShieldWorldEditor(project,true);var values=EditorValues.Flatten(editor.RandomOptions);
            check(values["FieldTms"]==0,"FieldTM_UIOffByDefault");
            check(editor.Entries.Count==1,"FieldTM_UIIncludesAreasWithOnlyTMs");
            values["Visible"]=values["Hidden"]=0;values["FieldTms"]=1;values["TmSeed"]=123;
            var proposal=editor.Preview(values,editor.Entries.Select(e=>e.Id).ToArray());
            check(proposal.Changes.Count==2&&proposal.Changes.All(c=>c.Before=="MT00"&&c.After.StartsWith("MT"))&&proposal.Seed==123,"FieldTM_UIOnlyTMsShowsNumbersAndEffectiveSeed");
            check(proposal.Action.Contains("2 elegibles")&&proposal.Action.Contains("21 protegidas"),"FieldTM_UIPreviewReportsEligibleModifiedProtected");
            var json=editor.CaptureOptions(values);var old=JsonNode.Parse(json)!;old["Options"]!.AsObject().Remove("FieldTms");old["Options"]!.AsObject().Remove("TmSeed");editor.RestoreOptions(old.ToJsonString());
            check(EditorValues.Flatten(editor.RandomOptions)["FieldTms"]==0,"FieldTM_UILegacyOptionsDefaultOff");
            editor.RestoreOptions(json);var view=new ThreeDS.Progressive.RecordEditorView(editor);
            ((System.Windows.Controls.Button)view.FindName("RandomizerButton")).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            check(view.OptionControls["FieldTms"] is System.Windows.Controls.CheckBox checkbox&&checkbox.Content?.ToString()=="Randomizar MT del suelo","FieldTM_UISharedAccessibleCheckbox");
            ((System.Windows.Controls.Button)view.FindName("PreviewButton")).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            check(((System.Windows.Controls.TextBlock)view.FindName("ProposalText")).Text.Contains("21 protegidas"),"FieldTM_UIVisiblePreviewCounts");
            string? output=Environment.GetEnvironmentVariable("DR_SWSH_TM_SCREENSHOTS");
            if(output is not null)
            {
                Directory.CreateDirectory(output);
                foreach(var size in new[]{(900,620),(1280,800)})
                {
                    view.Measure(new System.Windows.Size(size.Item1,size.Item2));view.Arrange(new System.Windows.Rect(0,0,size.Item1,size.Item2));view.UpdateLayout();
                    var image=new System.Windows.Media.Imaging.RenderTargetBitmap(size.Item1,size.Item2,96,96,System.Windows.Media.PixelFormats.Pbgra32);image.Render(view);var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                    using var stream=new FileStream(Path.Combine(output,$"field-tms-{size.Item1}.png"),FileMode.Create);encoder.Save(stream);
                }
            }
            editor.Apply(proposal);check(project.GameplayHistory.Single().FieldTms?.Modified==2,"FieldTM_UIApplyUsesSameGameplayEngine");
        }
        finally{Directory.Delete(temp,true);}
    }
}
