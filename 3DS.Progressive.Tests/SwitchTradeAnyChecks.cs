using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Buffers.Binary;
using System.Security.Cryptography;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Services.Switch;

// Research/negative-capability checks. No accept-any implementation is enabled by this suite.
internal static class SwitchTradeAnyChecks
{
    private static readonly string[] Names={"Form","DynamaxLevel","BallItemID","Field03","Hash0","CanGigantamax","HeldItem","Level","Species","Hash1","TrainerID","Memory","TextVar","Feeling","Intensity","Hash2","OTGender","RequiredForm","RequiredSpecies","RequiredNature","UnknownRequirement","ShinyLock","Nature","Gender","IV_SPE","IV_ATK","IV_DEF","IV_HP","IV_SPA","IV_SPD","AbilityNumber","Relearn1","Relearn2","Relearn3","Relearn4"};
    private static readonly int[] Widths={1,1,4,4,8,1,4,1,4,8,4,1,2,1,1,8,1,1,4,4,1,4,4,1,1,1,1,1,1,1,1,2,2,2,2};
    internal sealed record TradeRow(int Index,ulong Key,int OfferedSpecies,int OfferedForm,int RequestedSpecies,int RequestedForm,int RequestedNature,IReadOnlyDictionary<string,string> Fields);
    private static IReadOnlyList<TradeRow> Inspect(byte[] bytes)
    {
        var fb=new SwitchFlatBuffer(bytes);var result=new List<TradeRow>();
        foreach(int row in fb.Tables(fb.Root,0,true))
        {
            if(fb.U16(row-fb.I32(row))>4+Names.Length*2)throw new InvalidDataException("Esquema de intercambio desconocido; no se acredita.");
            long Int(int field){int at=fb.Field(row,field,Widths[field]);if(at<0)return 0;return Widths[field] switch{1=>field is >=23 and <=29?unchecked((sbyte)fb.Data[at]):fb.Data[at],2=>fb.U16(at),_=>fb.I32(at)};}
            ulong Hash(int field){int at=fb.Field(row,field,8);return at<0?0:fb.U64(at);}
            var fields=Enumerable.Range(0,Names.Length).ToDictionary(i=>Names[i],i=>Widths[i]==8?Hash(i).ToString("X16"):Int(i).ToString(System.Globalization.CultureInfo.InvariantCulture));
            result.Add(new(result.Count,Hash(4),(int)Int(8),(int)Int(0),(int)Int(18),(int)Int(17),(int)Int(19),fields));
        }
        return result.AsReadOnly();
    }
    private static uint NameHash(string text){uint hash=0;foreach(char c in text)hash=unchecked(hash*0x83^c);return hash;}
    private static uint[] NativeHashes(byte[] bytes)
    {
        if(bytes.Length<0x3c||BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4))!=0xf1e1||bytes[6]!=10||bytes[7]!=10||BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(10))!=12)throw new InvalidDataException("Perfil AMX no acreditado.");
        int start=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(36)),end=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(40));
        if(start<0x3c||end<start||end>bytes.Length||(end-start)%12!=0)throw new InvalidDataException("Registro nativo AMX truncado.");
        var result=new List<uint>();for(int at=start;at<end;at+=12){if(BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(at))!=0)throw new InvalidDataException("Registro nativo AMX incompatible.");result.Add(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at+8)));}return result.ToArray();
    }
    private static byte[] Table()
    {
        var b=new SwordShieldGameplayChecks.BufferFixture();int root=b.Table(1,0),rows=b.Vector(2,4);b.Ref(b.Field(root,0),rows);
        for(int n=0;n<2;n++)
        {
            int row=b.Table(35,Enumerable.Range(0,35).ToArray());b.Ref(rows+4+n*4,row);
            b.Long(b.Field(row,4),(ulong)(501+n));b.Int(b.Field(row,8),1+n);b.Int(b.Field(row,7),25);b.Int(b.Field(row,18),2-n);b.Int(b.Field(row,17),1);b.Int(b.Field(row,19),25);
            b.Int(b.Field(row,6),17);b.Int(b.Field(row,2),4);b.Int(b.Field(row,10),123456+n);b.Int(b.Field(row,22),7);b.Int(b.Field(row,30),1);
            for(int i=24;i<=29;i++)b.Int(b.Field(row,i),31);
        }
        return b.Finish(root);
    }
    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        string path=SwordShieldDataEditor.EventPath(SwordShieldDataSection.Trades);byte[] source=Table(),original=(byte[])source.Clone();var rows=Inspect(source);
        check(rows.Count==2&&rows[0].RequestedSpecies==2&&rows[0].OfferedSpecies==1,"TradeAny_InventorySeparatesRequestedFromOfferedSpecies");
        check(rows[0].RequestedForm==1&&rows[0].RequestedNature==25&&rows[0].Fields["UnknownRequirement"]=="0","TradeAny_InventoryRetainsAllKnownRequestConstraints");
        var files=new Dictionary<string,byte[]>{{path,source}};var personal=SwordShieldChecks.Table();var editorRows=SwordShieldDataEditor.Read(SwordShieldDataSection.Trades,files,personal);
        check(editorRows.Count==8&&editorRows.Where(c=>c.Field=="Especie").Select(c=>c.Value).SequenceEqual(rows.Select(r=>r.OfferedSpecies)),"TradeAny_CurrentEditorEditsOffersOnly");
        var first=SwordShieldDataEditor.Randomize(SwordShieldDataSection.Trades,files,personal,new(123));var second=SwordShieldDataEditor.Randomize(SwordShieldDataSection.Trades,files,personal,new(123));
        byte[] randomized=first.Files()[path];var changed=Inspect(randomized);
        check(randomized.SequenceEqual(second.Files()[path]),"TradeAny_ExistingOfferRandomizerRemainsDeterministic");
        foreach(string field in Names.Where(n=>n is not ("Species" or "Form" or "CanGigantamax")))check(rows.Select(r=>r.Fields[field]).SequenceEqual(changed.Select(r=>r.Fields[field])),"TradeAny_OfferRandomizationPreserves_"+field);
        check(source.SequenceEqual(original),"TradeAny_InspectionAndOfferPreviewPreserveSourceBytes");
        var allowed=editorRows.Where(c=>c.Field is "Especie" or "Forma" or "Gigantamax").SelectMany(c=>Enumerable.Range(c.Offset,c.Width)).ToHashSet();
        check(Enumerable.Range(0,source.Length).All(i=>source[i]==randomized[i]||allowed.Contains(i)),"TradeAny_NoChangesOutsideExistingOfferRandomizerFields");
        reject(()=>Inspect(new byte[12]),"TradeAny_RejectsTruncatedTradeResource");
        reject(()=>NativeHashes(new byte[24]),"TradeAny_RejectsUnknownAMXResource");
        string temp=Path.Combine(Path.GetTempPath(),"dr-swsh-trade-research-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            string root=SwordShieldChecks.Fixture(temp,"source");var fixture=SwitchFieldTmChecks.Files();fixture[path]=source;
            foreach(var p in fixture){string destination=Path.Combine(root,"romfs",p.Key);Directory.CreateDirectory(Path.GetDirectoryName(destination)!);File.WriteAllBytes(destination,p.Value);}
            var project=SwordShieldProject.Open(root);var trade=project.PreviewData(SwordShieldDataSection.Trades,null,new SwordShieldDataOptions(123));var tm=project.PreviewGameplay(new(123){FieldTms=true});project.ApplyGameplay(tm);
            reject(()=>project.ApplyData(trade),"TradeAny_ExistingTradePreviewRejectsStaleRevisionAfterMT");
            trade=Enumerable.Range(0,32).Select(seed=>project.PreviewData(SwordShieldDataSection.Trades,null,new SwordShieldDataOptions((uint)seed))).First(p=>p.Result.Changes.Count>0);project.ApplyData(trade);
            check(project.GameplayHistory.Single().FieldTms?.Modified==2,"TradeAny_ExistingOfferRandomizationCoexistsWithMTOverlay");
            var recipe=project.CaptureGlobal();var unsupported=(JsonObject)recipe.DeepClone();var action=unsupported["Actions"]!.AsArray().Single(a=>a!["Kind"]!.GetValue<string>()=="data.random")!;action["Parameters"]!["Options"]!["AcceptAny"]=true;
            reject(()=>SwordShieldProject.Open(root).PreviewGlobal(unsupported),"TradeAny_GlobalRejectsUnsupportedAcceptAnyInsteadOfSilentlyApplying");
            var fresh=SwordShieldProject.Open(root);fresh.ApplyGlobal(fresh.PreviewGlobal(recipe));
            check(fresh.GameplayHistory.Single().FieldTms?.Modified==2&&fresh.DataHistory.Any(h=>h.Section==SwordShieldDataSection.Trades),"TradeAny_MTAndExistingOfferGlobalReplayRemainAvailable");
            var outputs=project.BatchGlobal(recipe,2,temp,"mt-offers",SwitchModLayout.Ryujinx);
            check(outputs.Count==2,"TradeAny_MTAndExistingOfferBatchExportsIsolatedMods");
            foreach(var output in outputs)
            {
                string tradePath=Path.Combine(output.Folder,"romfs",path);
                byte[] data=File.Exists(tradePath)?File.ReadAllBytes(tradePath):source;
                check(Inspect(data).Select(r=>r.RequestedSpecies).SequenceEqual(rows.Select(r=>r.RequestedSpecies)),"TradeAny_CombinedExportDoesNotClaimOrEnableAcceptAny_"+Path.GetFileName(output.Folder));
            }
            check(fixture.All(p=>File.ReadAllBytes(Path.Combine(root,"romfs",p.Key)).SequenceEqual(p.Value)),"TradeAny_CombinedSyntheticFlowPreservesAllOriginalResources");
        }
        finally{Directory.Delete(temp,true);}
        Console.WriteLine("Accept-any remains BLOCKED: these checks cover inventory, existing offers/MT and rejection of unsupported configuration, not acceptance of another species.");
    }
    internal static void Probe(string root,string output)
    {
        if(File.Exists(output))throw new IOException("El informe de inventario debe ser nuevo.");var project=SwordShieldProject.Open(root);
        if(!project.Identity.CanEdit)throw new InvalidDataException("Solo se acredita el inventario de la revisión 1.3.2 reconocida.");
        string[] paths={"bin/script_event_data/field_trade.bin","bin/script/amx/field_trade.amx","bin/script/param/script_id/script_id_record.bin"};
        var files=paths.ToDictionary(p=>p,p=>File.ReadAllBytes(Path.Combine(root,"romfs",p)));var rows=Inspect(files[paths[0]]);var natives=NativeHashes(files[paths[1]]);
        foreach(string native in new[]{"PokePartyGetCount","CallFieldTradeBox_","CallFieldTradeDemo_"})if(!natives.Contains(NameHash(native)))throw new InvalidDataException("Script sin la ruta nativa esperada: "+native);
        var scripts=PokeFeurScriptRegistry.Read(files[paths[2]]).Where(r=>r.Amx==paths[1]).ToArray();var read=project.ReadData(SwordShieldDataSection.Trades);
        if(read.Count(c=>c.Field=="Especie")!=rows.Count)throw new InvalidDataException("El inventario no coincide con el editor de ofertas.");
        var hashes=files.ToDictionary(p=>p.Key,p=>Convert.ToHexString(SHA256.HashData(p.Value)));
        if(files.Any(p=>!File.ReadAllBytes(Path.Combine(root,"romfs",p.Key)).SequenceEqual(p.Value)))throw new IOException("El origen cambió durante la inspección.");
        CaptureExistingEditor(project,Path.ChangeExtension(output,"png"));
        File.WriteAllText(output,JsonSerializer.Serialize(new{project.Identity,Status="accept-any-blocked",Rows=rows,Scripts=scripts,Hashes=hashes},new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"PASS inventario real {project.Identity.Game}: {rows.Count} registros, {scripts.Length} enlaces de script, requisitos separados de ofertas, fuentes conservadas. Accept-any BLOQUEADO; sin exportación de mod ni juego.");
    }
    private static void CaptureExistingEditor(SwordShieldProject project,string output)
    {
        Exception? failure=null;var thread=new Thread(()=>
        {
            try
            {
                var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;
                var view=new ThreeDS.Progressive.RecordEditorView(new SwordShieldRecordEditor(project,SwordShieldDataSection.Trades));
                view.Measure(new System.Windows.Size(1280,800));view.Arrange(new System.Windows.Rect(0,0,1280,800));view.UpdateLayout();
                var image=new System.Windows.Media.Imaging.RenderTargetBitmap(1280,800,96,96,System.Windows.Media.PixelFormats.Pbgra32);image.Render(view);var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                using var stream=new FileStream(output,FileMode.CreateNew);encoder.Save(stream);
            }
            catch(Exception ex){failure=ex;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
