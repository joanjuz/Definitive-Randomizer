using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>Native mechanics, templates, Global Template applications and local operations. Synthetic binaries and tables.</summary>
internal static partial class HistoryCaptureChecks
{
    private static void Systems(Action<bool,string> check,Action<Action,string> reject)
    {
        Classification(check);
        using(var f=new Fixture(GameVersion.USUM))Multitype(f,check);
        using(var f=new Fixture(GameVersion.XY))ShinyTypeChartAndCro(f,check);
        foreach(var version in new[]{GameVersion.USUM,GameVersion.XY})
        {
            using(var f=Create(version))Templates(f,version.ToString(),check);
            using(var f=Create(version))Global(f,version.ToString(),check,reject);
        }
        using(var f=new Fixture(GameVersion.USUM))Local(f,check);
    }

    /// <summary>Every native mechanic is recognised from its journal data and recorded as an instruction.</summary>
    private static void Classification(Action<bool,string> check)
    {
        string root=Path.Combine(Path.GetTempPath(),"history-mechanics-"+Guid.NewGuid().ToString("N"));
        byte[] binary=Enumerable.Range(0,0x400).Select(i=>(byte)i).ToArray(),patched=(byte[])binary.Clone();patched[0x100]^=0xFF;
        FileChange[] files=[new(Path.Combine(root,"ExtractedExeFS","code.bin"),binary,patched)];
        var cases=new (string Type,string Module,string Action,(string,string)[] Parameters,string State)[]
        {
            ("patch.player-level-caps","Mechanics","Player Level Caps X/Y · retirar",[("ActionId","xy.player-level-caps"),("Enable","0"),("Caps","")],"removed"),
            ("patch.nature-mints","Mecánicas/CRO","Instalar mentas",[("ActionId","usum.nature-mints.install"),("Profile","p")],"applied"),
            ("patch.nature-mints-icons","Mentas XY","Instalar iconos de mentas XY",[("ActionId","xy.nature-mints.icons.install")],"applied"),
            ("patch.persistent-items","Persistent Items · USUM","Habilitar Persistent Items",[("Game","USUM")],"applied"),
            ("patch.persistent-items","Mecánicas","Instalar Persistent Items X/Y",[("ActionId","xy.persistent-items"),("Enable","1")],"enabled"),
            ("patch.rare-candy","Caramelo","Retirar",[("ActionId","oras.rare-candy-multiuse"),("Enable","0")],"disabled"),
            ("patch.disguise","Disfraz","Habilitar",[("ActionId","usum.disguise-unlock"),("Enable","1")],"enabled"),
            ("patch.alpha-system","Sistema Alfa","Habilitar",[("ActionId","usum.rks-unlock"),("Enable","1")],"enabled"),
            ("patch.mega-ability-sync","Mega Ability Sync · USUM","Habilitar",[("Enable","1"),("Protocol","3")],"enabled"),
            ("patch.o-power","O-Powers","Editar O-Power",[("ActionId","opower.edit")],"applied"),
            ("patch.catch-zones","Catch Zones","Enable Catch Zones · XY",[("ActionId","catchzones.enable"),("ManifestSHA256",new string('A',64))],"applied"),
            ("patch.move-relearner","Mecánicas/CRO","Aplicar USUM Relearner",[("ActionId","usum.move-relearner")],"applied"),
            ("patch.mega-unlock","Mega Evolutions","Habilitar Mega desde el inicio",[("ActionId","mega-evolution.unlock-from-start")],"applied"),
            ("patch.gen7-adjustments","Obediencia","Los Pokémon intercambiados siempre obedecen",[("ActionId",Gen7Adjustments.ObedienceActionId)],"applied"),
            ("patch.trainer-classes","Entrenadores","Restaurar clases",[("ActionId",GameXYTrainerClassService.ActionId),("Count","3")],"applied"),
            ("patch.cro-recipes","Mecánicas/CRO","Aplicar recetas CRO",[("Recipes","a.json")],"applied"),
        };
        foreach(var c in cases)
        {
            var op=HistoryRegistryCapture.Describe(root,"USUM",c.Module,c.Action,c.Parameters.ToDictionary(p=>p.Item1,p=>p.Item2),[],files);
            bool recipes=c.Type=="patch.cro-recipes";
            check(op is not null&&op.Type==c.Type&&OperationTypeRegistry.Get(c.Type).Kind==OperationTypeRegistry.NativePatch&&op.Config["State"]!.GetValue<string>()==c.State&&
                op.Config["Requires"]!["Capability"]!.GetValue<string>()==c.Type&&op.Embedded.Count==0&&op.Preconditions.All(p=>p.Sha256 is {Length:64})&&
                !op.Config.ToJsonString().Contains(Convert.ToBase64String(patched)[..32])&&op.Coverage==(recipes?"none":"complete"),"Mechanic "+c.Type+" ("+c.State+") recorded as an instruction");
        }
        check(HistoryRegistryCapture.Describe(root,"Platinum","Mega Evolutions","x",new Dictionary<string,string>{{"ActionId","usum.rks-unlock"}},[],files) is null,"Mechanics of other platforms are not described");
    }

    private static void Multitype(Fixture f,Action<bool,string> check)
    {
        var (code,profiles)=MultitypeUnlockChecks.Synthetic();
        string path=Path.Combine(f.Game.ExeFS,"code.bin");File.WriteAllBytes(path,code);
        byte[] ncch=new byte[0x200];"NCCH"u8.CopyTo(ncch.AsSpan(0x100));
        ulong um=profiles[1].TitleId;BitConverter.GetBytes(um).CopyTo(ncch,0x118);File.WriteAllBytes(Path.Combine(f.Root,"HeaderNCCH0.bin"),ncch);
        GameMultitypeUnlockService Service()=>new(f.Session,profiles);
        var count=Count(f);var preview=Service().Preview(new Dictionary<string,int>{{"Enable",1}},[1]);
        check(Count(f)==count,"Multitype: preview records nothing");
        Service().Save(1,new Dictionary<string,int>{{"Enable",1}});var (entry,on)=Last(f);
        check(on is {Type:"patch.multitype",Kind:"native-patch",Rng:null,Reproduction.Potential:"exact"}&&on.Config["State"]!.GetValue<string>()=="enabled"&&NoContent(f,on)&&on.Preconditions.Length>0,"Multitype: activation recorded without the binary");
        byte[] installed=File.ReadAllBytes(path);
        RestorePoints.Undo(f.Session.History,f.Root,entry.Id);RestorePoints.Undo(f.Session.History,f.Root,f.Session.History.Read().Entries[^1].Id);
        check(File.ReadAllBytes(path).SequenceEqual(installed)&&f.Session.History.ReadExtended().Effective().Single().Operation.InstanceId==on.InstanceId,"Multitype: undo and redo keep the instance");
        Service().Save(1,new Dictionary<string,int>{{"Enable",0}});var off=Last(f).Operation;
        Service().Save(1,new Dictionary<string,int>{{"Enable",1}});var again=Last(f).Operation;
        check(off.Config["State"]!.GetValue<string>()=="disabled"&&again.InstanceId!=on.InstanceId&&again.InstanceId!=off.InstanceId,"Multitype: removal and reapplication are operations of their own");
        count=Count(f);Service().Save(1,new Dictionary<string,int>{{"Enable",1}});
        check(Count(f)==count,"Multitype: enabling what is installed records nothing");
    }

    private static void ShinyTypeChartAndCro(Fixture f,Action<bool,string> check)
    {
        byte[] code=new byte[0x4000];
        new byte[]{0x23,0x00,0xD4,0xE5,0x01,0x50,0x85,0xE2,0x05,0x00,0x50,0xE1,0xDE,0xFF,0xFF,0xCA}.CopyTo(code,0x1000);
        new byte[]{0x00,0x20,0x22,0xE0,0x02,0x30,0x21,0xE2,0x03,0x20,0x92,0xE1,0x1C,0x00,0x00,0x0A}.CopyTo(code,0x2000);
        string path=Path.Combine(f.Game.ExeFS,"code.bin");File.WriteAllBytes(path,code);
        var shiny=new GameShinyRateService(f.Session);var roll=shiny.Preview(125,true);shiny.Apply(roll.File,roll.Changes,false);
        var op=Last(f).Operation;
        check(op.Type=="patch.shiny-rate"&&op.Config["Settings"]!["Everything"]!.GetValue<bool>()&&op.Config["Settings"]!["Rerolls"]!.GetValue<int>()==roll.AppliedRerolls&&NoContent(f,op),"Shiny Rate: effective settings");
        shiny=new GameShinyRateService(f.Session);var restore=shiny.Preview(125,false,true);shiny.Apply(restore.File,restore.Changes,true);
        check(Last(f).Operation.Config["State"]!.GetValue<string>()=="removed","Shiny Rate: removal");
        string a=Path.Combine(f.Game.RomFS,"A.cro"),b=Path.Combine(f.Game.RomFS,"B.cro");File.WriteAllBytes(a,CroIntegrityChecks.Cro(1));File.WriteAllBytes(b,CroIntegrityChecks.Cro(2));
        var cro=new GameCroIntegrityService(f.Session);cro.Apply(cro.Preview(false));op=Last(f).Operation;
        check(op.Type=="patch.cro-integrity"&&op.Config["Settings"]!["UpdateCRR"]!.GetValue<bool>()==false&&op.Preconditions.Length>0&&NoContent(f,op),"CRO integrity: option and preconditions");
    }

    private static void Templates(Fixture f,string v,Action<bool,string> check)
    {
        var p=f.Session;string folder=Path.Combine(f.Root,"external");Directory.CreateDirectory(folder);
        var template=AuthoredTemplate.Create(p,"Evolutions");template.Rows.Add(new(){["Source"]="1",["Target"]="25",["Method"]="4",["Level"]="22",["Argument"]="0"});
        string csv=Path.Combine(folder,"rutas.csv");template.Export(csv);byte[] content=File.ReadAllBytes(csv);
        void Apply(){var service=new GameEvolutionService(p);service.Apply(service.PreviewTemplate(csv,service.Entries.Select(e=>e.Id).ToArray()));}
        Apply();var first=Last(f).Operation;Apply();var second=Last(f);
        check(first is {Type:"template.csv",Rng:null,Reproduction.Potential:"exact"}&&first.Coverage=="complete"&&Blob(f,first.Embedded.Single()).SequenceEqual(content)&&
            first.Config["Source"]!["Sha256"]!.GetValue<string>()==ProjectHistory.Hash(content)&&first.Config["TemplateKind"]!.GetValue<string>()=="Evolutions"&&first.Config["Scope"] is not null,v+" evolution CSV: embedded content, SHA-256 and scope");
        check(second.Operation.InstanceId!=first.InstanceId&&second.Entry.Parameters.ContainsKey(ProjectHistory.NoFileChanges)==(second.Entry.Files.Count==0),v+" evolution CSV: every repeated application is recorded");
        check(!first.Config.ToJsonString().Contains("external")&&first.Dependencies.All(d=>!Path.IsPathRooted(d.Ref)),v+" evolution CSV: no local path");
        var moveTemplate=AuthoredTemplate.Create(p,"Moves");moveTemplate.Rows.Add(new(){["Move"]="7",["Power"]="121",["BattlePatch"]=""});string moveCsv=Path.Combine(folder,"balance.csv");moveTemplate.Export(moveCsv);
        var moves=new GameMoveService(p);moves.ApplyMovePreview(moves.PreviewMoves(BatchAction.MoveBalance,new BatchSettings{Seed=5,TemplatePath=moveCsv},moves.Entries.Select(e=>e.Id).ToArray()));
        var balance=Last(f).Operation;
        check(balance.Type=="template.csv"&&balance.Config["TemplateKind"]!.GetValue<string>()=="Moves"&&balance.Config["Settings"]!["Seed"] is null&&Blob(f,balance.Embedded.Single()).SequenceEqual(File.ReadAllBytes(moveCsv)),v+" move balance CSV: content and effective settings");

        // A studio template is one block, however many commits it makes.
        var studio=AuthoredTemplate.Create(p,"Moves");studio.Rows.Add(new(){["Move"]="9",["PP"]="31",["BattlePatch"]=""});
        void Use(int seed){var payload=AuthoredTemplate.Store(p,studio);payload["Seed"]=seed;using var block=HistoryBlock.Authored(studio,seed);studio.Run(p,seed,false,payload);p.History.RecordTemplateUse(payload);}
        var count=Count(f);Use(12);
        var snapshot=p.History.ReadExtended();var op=snapshot.Links.Values.Last(l=>l.Op is not null).Op!;
        check(snapshot.Document.Entries.Count>count.Entries&&snapshot.BlockComplete(op.ApplicationId)==true&&op is {Type:"template.authored",Rng.Seed32:12}&&
            JsonNode.Parse(Blob(f,op.Embedded.Single()))!["Rows"]!.AsArray().Count==1,v+" studio template: one block with its rules and seed");
        count=Count(f);Use(13);
        check(Count(f).Operations>count.Operations&&f.Session.History.ReadExtended().Effective().Last().Operation.ApplicationId!=op.ApplicationId,v+" studio template: a second use is a second block");
        count=Count(f);_=GlobalTemplateDocument.FromHistory(p.History.Read(),p.GameName,p.Generation,null);
        check(Count(f)==count,v+" templates: building a recipe records nothing");
    }

    private static void Global(Fixture f,string v,Action<bool,string> check,Action<Action,string> reject)
    {
        var p=f.Session;
        var moves=new GameMoveService(p);moves.Save(9,moves.Read(9) with{Power=44});
        var template=GlobalTemplateDocument.FromHistory(p.History.Read(),p.GameName,p.Generation,null);
        string saved=Path.Combine(f.Root,"recipe.json");template.Save(saved);
        var count=Count(f);var loaded=GlobalTemplateDocument.Load(saved,p.GameName,p.Generation);loaded.Save(Path.Combine(f.Root,"edited.json"));
        check(Count(f)==count,v+" Global: loading and editing records no application");
        string target=ModuleChecks.PathFor(f,"move");
        string HistoryHash()=>ProjectHistory.Hash(JsonSerializer.SerializeToUtf8Bytes(p.History.Read()));
        HistoryOperationRecord Apply(GlobalTemplateDocument document,int seed)
        {
            byte[] before=File.ReadAllBytes(target),after=(byte[])before.Clone();after[^1]^=(byte)(seed&0x7F|1);
            var rows=Count(f);p.History.CommitGlobalTemplate([new FileChange(target,before,after)],document,seed,HistoryHash());
            var snapshot=p.History.ReadExtended();
            var master=snapshot.Document.Entries.Last(e=>e.Parameters.ContainsKey("GlobalTemplateSnapshot"));
            check(Count(f).Operations==rows.Operations+1&&snapshot.Document.Entries.Count==rows.Entries+1+document.Actions.Count&&
                snapshot.Document.Entries.Where(e=>e.Parameters.GetValueOrDefault("GlobalApplication")==master.Parameters["GlobalApplication"]&&e.Id!=master.Id).All(e=>!snapshot.Links.ContainsKey(e.Id)),
                v+" Global: one block per application and no operation for its rows "+seed);
            return snapshot.Links[master.Id].Op!;
        }
        var first=Apply(loaded,-101);
        check(first is {Type:"global-template.apply",Rng:{Seed32:-101,Isolation:"global-util-rand"},Reproduction.Potential:"seeded"}&&first.Config["RandomSemantics"]!.GetValue<string>()=="legacy-shared-stream"&&
            first.Config["Actions"]!.AsArray().Select(n=>n!.GetValue<string>()).SequenceEqual(loaded.Actions)&&first.Coverage=="complete",v+" Global: recipe, order, seed and legacy random semantics");
        byte[] snapshotBytes=Blob(f,first.Embedded.Single());
        var embedded=JsonNode.Parse(snapshotBytes)!.AsObject();
        check(ProjectHistory.Hash(snapshotBytes)==first.Config["SnapshotSha256"]!.GetValue<string>()&&embedded["Actions"]!.AsArray().Count==loaded.Actions.Count&&
            !Encoding.UTF8.GetString(snapshotBytes).Contains(f.Root.Replace("\\","\\\\"),StringComparison.OrdinalIgnoreCase),v+" Global: embedded snapshot verified by SHA-256 without local paths");
        moves=new GameMoveService(p);moves.ApplyMovePreview(moves.PreviewMoves(BatchAction.MoveRandomize,new BatchSettings{Seed=4,MoveTypes=true},moves.Entries.Select(e=>e.Id).ToArray()));
        var between=Last(f).Operation;moves=new GameMoveService(p);moves.Save(9,moves.Read(9) with{Power=51});
        var second=Apply(loaded,202);
        var effective=p.History.ReadExtended().Effective().Select(e=>e.Operation.InstanceId).ToList();
        check(second.ApplicationId!=first.ApplicationId&&second.InstanceId!=first.InstanceId&&effective.IndexOf(first.InstanceId)<effective.IndexOf(between.InstanceId)&&
            effective.IndexOf(between.InstanceId)<effective.IndexOf(second.InstanceId),v+" Global: consecutive applications keep their order around manual and random operations");
        var history=p.History;var master=history.Read().Entries.Last(e=>e.Parameters.ContainsKey("GlobalTemplateSnapshot"));byte[] applied=File.ReadAllBytes(target);
        RestorePoints.Undo(history,f.Root,master.Id);
        check(!history.ReadExtended().Effective().Any(e=>e.Operation.InstanceId==second.InstanceId)&&history.ReadExtended().Effective().Any(e=>e.Operation.InstanceId==first.InstanceId),v+" Global: undoing reverts only that block");
        RestorePoints.Undo(history,f.Root,history.Read().Entries[^1].Id);
        var reopened=new ProjectHistory(f.Root,p.GameName).ReadExtended();
        check(File.ReadAllBytes(target).SequenceEqual(applied)&&reopened.Effective().Single(e=>e.Operation.InstanceId==second.InstanceId).Operation.ApplicationId==second.ApplicationId&&
            reopened.Diagnostics.All(d=>d.Informational),v+" Global: redo and reopening keep the identity of the block");
        count=Count(f);history.AfterReplace=_=>throw new IOException("synthetic failure");
        reject(()=>history.CommitGlobalTemplate([new FileChange(target,applied,[..applied,0])],loaded,9,HistoryHash()),v+" Global: an interrupted application fails");
        history.AfterReplace=null;
        check(Count(f)==count&&File.ReadAllBytes(target).SequenceEqual(applied),v+" Global: a failed application records nothing");

        // Text and resources of a recipe never enter the embedded snapshot, and what is left out is stated.
        var mixed=GlobalTemplateDocument.Load(saved,p.GameName,p.Generation);var native=mixed.Section("ProgressiveApp")!.AsObject();
        native["ManualEdits"]!["Operations"]!.AsArray().Add(new JsonObject{["Kind"]="resources",["Key"]="resources:x@-1",["Payload"]=new JsonObject{["Files"]=new JsonArray(new JsonObject{["Path"]="secret-resource.bin"})}});
        mixed.SetSection("ProgressiveApp",native.DeepClone());
        var described=HistoryGlobalCapture.Describe(mixed,1,f.Root,p.GameName,p.Generation);
        check(described.Coverage=="partial"&&described.Config["Omitted"]!.AsArray().Count>0&&!described.Embedded.Any(b=>Encoding.UTF8.GetString(b).Contains("secret-resource")),v+" Global: resources stay out and are reported");
    }

    private static void Local(Fixture f,Action<bool,string> check)
    {
        ModuleChecks.CreateArchives(f);
        var text=new GameTextService(f.Session,false);
        var lines=text.Read(0).ToList();
        const string secret="LINEA-PRIVADA-DE-PRUEBA";
        var count=Count(f);text.Save(0,[secret,..lines.Skip(1)]);var (_,op)=Last(f);
        check(Count(f)==(count.Entries+1,count.Operations+1)&&op is {Type:"text.edit",Coverage:"none",Reproduction.Potential:"none"}&&op.Reason==HistoryRegistryCapture.LocalReason&&
            !File.ReadAllText(f.Session.History.ExtensionPath).Contains(secret)&&op.Embedded.Length==0&&f.Session.History.ReadExtended().Coverage()=="partial","Local: text edits keep their reason and no text");
        string path=Path.Combine(f.Game.RomFS,"icon.bin");File.WriteAllBytes(path,[1,2,3]);
        f.Session.History.Commit([new FileChange(path,[1,2,3],[3,2,1])],"SMDH","Guardar icono y metadatos",[],new Dictionary<string,string>{{"Scope","SMDH"}});
        check(Last(f).Operation is {Type:"resource.replace",Coverage:"none",Embedded.Length:0},"Local: resources are recorded without their content");
    }
}
