using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Services;

/// <summary>
/// Synthetic checks of the creation of Profile V2 from the effective history (P1.4-C1): instances, undo and redo, identities and seeds,
/// embedded legacy streams of Global Template applications, composed blocks, omissions and their consequences, dependencies, contents,
/// size and the read-only access to a project. No ROM, nothing executed, not in game.
/// </summary>
internal static class ProfileV2HistoryChecks
{
    private static readonly DateTime Now=new(2026,12,8,12,0,0,DateTimeKind.Utc);
    private static readonly Guid ProfileA=Guid.Parse("0f5d2a4e-1c2b-4d3a-8e9f-0a1b2c3d4e5f"),ProfileB=Guid.Parse("1f5d2a4e-1c2b-4d3a-8e9f-0a1b2c3d4e5f");
    private static ProfileV2HistoryOptions Options(Guid? id=null)=>new(Now,"Desde el historial",ProfileId:id??ProfileA,AppVersion:"1.1.0-preview.5");
    private static string Sha(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    private static string H(char c)=>new(c,64);
    private const string Csv="Move,Power\n1,40\n";

    /// <summary>A journal with its extension, built entry by entry as the application writes them.</summary>
    private sealed class Fixture(string game="USUM")
    {
        internal readonly List<HistoryEntry> Entries=[];
        internal readonly JsonObject Extension=new(),Applications=new();
        internal readonly Dictionary<string,byte[]> Blobs=new(StringComparer.OrdinalIgnoreCase);
        private int _clock;
        internal string Game=>game;

        internal string Blob(byte[] bytes){string sha=Sha(bytes);Blobs[sha]=bytes;return sha;}
        internal static HistoryOperationRecord Op(string type,JsonObject config,HistoryRngRecord? rng=null,string? opId=null,string? app=null,string coverage="complete",
            string potential="rules",string[]? embedded=null,HistoryReference[]? deps=null,HistoryReference[]? pre=null,string? reason=null)
        {
            var t=OperationTypeRegistry.Get(type);
            return new(opId??Guid.NewGuid().ToString("D"),Guid.NewGuid().ToString("D"),app??Guid.NewGuid().ToString("D"),type,t.Algorithm,t.Kind,config,
                HistoryCanonical.JsonSha256(config),rng,deps??[],pre??[],embedded??[],coverage,new(potential),reason);
        }
        internal HistoryEntry Add(string action,HistoryOperationRecord? op=null,string[]? files=null,Dictionary<string,string>? parameters=null,string module="Editor",string source="editor",
            bool back=false)
        {
            // «back»: the files go from B to A, the bytes they had before an entry that took them from A to B.
            var entry=new HistoryEntry(Guid.NewGuid(),new DateTimeOffset(2026,12,1,10,0,0,TimeSpan.Zero).AddMinutes(_clock++),module,action,[],
                parameters??new Dictionary<string,string>(),(files??[]).Select(f=>back?new HistoryFile(f,H('B'),H('A')):new HistoryFile(f,H('A'),H('B'))).ToArray(),"Action");
            Entries.Add(entry);
            if(op is not null)
            {
                if(!Applications.ContainsKey(op.ApplicationId))Applications[op.ApplicationId]=JsonSerializer.SerializeToNode(new HistoryApplication(source,null,null,null,"test"));
                Extension[entry.Id.ToString("D")]=JsonSerializer.SerializeToNode(new HistoryExtensionEntry(HistoryCanonical.Entry,HistoryCanonical.EntrySha256(entry),op));
            }
            return entry;
        }
        /// <summary>Undoing an entry (or an undo, which redoes it).</summary>
        internal HistoryEntry Undo(HistoryEntry target)
        {
            var entry=new HistoryEntry(Guid.NewGuid(),new DateTimeOffset(2026,12,1,10,0,0,TimeSpan.Zero).AddMinutes(_clock++),"Historial","Deshacer",[],
                new Dictionary<string,string>{["UndoOf"]=target.Id.ToString()},[],"Undo");
            Entries.Add(entry);
            var link=Extension[target.Id.ToString("D")]!.Deserialize<HistoryExtensionEntry>()!;
            Extension[entry.Id.ToString("D")]=JsonSerializer.SerializeToNode(new HistoryExtensionEntry(HistoryCanonical.Entry,HistoryCanonical.EntrySha256(entry),null,HistoryExtensionFile.Reverse(target.Id,link)));
            return entry;
        }
        internal HistoryDocument Journal=>new(2,game,"p",Entries.ToArray());
        internal JsonObject Root=>new(){["Format"]=HistoryExtensionFile.Format,["Version"]=HistoryExtensionFile.Version,["Journal"]=null,
            ["Entries"]=Extension.DeepClone(),["Applications"]=Applications.DeepClone()};
        internal HistoryExtensionSnapshot Snapshot(HistoryExtensionState state=HistoryExtensionState.Loaded,JsonObject? root=null,string? problem=null)=>
            HistoryExtensionFile.Link(Journal,state==HistoryExtensionState.Loaded?root??Root:null,state,problem,sha=>Blobs.GetValueOrDefault(sha));
        internal ProfileV2HistoryResult Create(ProfileV2HistoryOptions? options=null)=>ProfileV2FromHistory.Create(Snapshot(),sha=>Blobs.GetValueOrDefault(sha),options??Options());
    }

    private static HistoryReference File(string path,char hash='C')=>new("file",path,H(hash));
    private static HistoryRngRecord Derived(ulong master,string opId)=>RngContext.ForOperation(master,Guid.Parse(opId)).Describe();
    private static JsonObject Recipe(string name)
    {
        var record=new JsonObject{["Kind"]="record",["Key"]="record:a",["Target"]="trainer:3",
            ["Payload"]=new JsonObject{["Editor"]="GameTrainerService",["Id"]=3,["Values"]=new JsonObject{["Level"]=12}}};
        return new JsonObject
        {
            ["Version"]=1,["ActionCoverageVersion"]=8,["Name"]=name,["Game"]="USUM",["Generation"]=7,["SavedUtc"]="2026-12-01T10:00:00.0000000Z",
            ["RandSettings"]=new JsonArray(),["Trainer"]=null,["Wild"]=null,["LevelCaps"]=null,
            ["Actions"]=new JsonArray(new JsonObject{["Id"]="trainers.randomize",["Parameters"]=new JsonObject{["Level"]=10}},new JsonObject{["Id"]=ManualEditTemplate.ActionId,["Parameters"]=new JsonObject()}),
            ["Assets"]=new JsonArray(),
            ["ProgressiveApp"]=new JsonObject{["ManualEdits"]=new JsonObject{["Version"]=2,["Game"]="USUM",["Generation"]=7,["Entries"]=new JsonArray(),
                ["Operations"]=new JsonArray(record),["MissingHistoryPayloads"]=new JsonArray()}},
        };
    }
    private static HistoryEntry GlobalTemplate(Fixture f,string name,int seed,string[] files,JsonArray? omitted=null)
    {
        byte[] snapshot=Encoding.UTF8.GetBytes(Recipe(name).ToJsonString());
        string sha=f.Blob(snapshot);
        var config=new JsonObject{["Name"]=name,["TemplateSha256"]=H('D'),["Seed"]=seed,["RandomSemantics"]="legacy-shared-stream",
            ["Actions"]=new JsonArray("trainers.randomize",ManualEditTemplate.ActionId),["SnapshotSha256"]=sha,["Sections"]=new JsonArray("Version"),["Omitted"]=omitted??new JsonArray()};
        var op=Fixture.Op("global-template.apply",config,RngContext.Legacy(seed,RngContext.GlobalUtilRand).Describe(),potential:"seeded",embedded:[sha],
            coverage:omitted is {Count:>0}?"partial":"complete",deps:[File("romfs/a/1/0/5",'E')]);
        var master=f.Add("Aplicar Global Template · "+name,op,files,new Dictionary<string,string>{["GlobalTemplateSnapshot"]="{}",["GlobalApplication"]=name+seed},module:"Global Template",source:"legacy");
        // Its per-action rows are not operations.
        f.Add("trainers.randomize",null,files,new Dictionary<string,string>{["ActionId"]="trainers.randomize",["GlobalApplication"]=name+seed},module:"Global Template");
        return master;
    }

    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        void Code(string code,string name,Action action)
        {
            string? got=null;
            try{action();}catch(ProfileV2Exception e){got=e.Code;}
            check(got==code,name+(got==code?"":" (obtenido: "+(got??"sin error")+")"));
        }
        Mixed(check,reject);
        Blocks(check);
        BlockPreconditions(check);
        BlockCroAndReads(check);
        Sources(check,Code);
        Contract(check,Code);
        Size(Code);
        Project(check,reject);
        Review(check,Code);
        ManualConditions(check);
        StripOrder(check);
    }

    // ---- a mixed history ---------------------------------------------------------------------------------------------

    private static void Mixed(Action<bool,string> check,Action<Action,string> reject)
    {
        var f=new Fixture();
        const ulong master=1234567890123456789UL;
        string personalId=Guid.NewGuid().ToString("D");
        var personal=f.Add("Randomizar Pokémon",Fixture.Op("personal.randomize",new JsonObject{["Scope"]="All",["Stats"]=true},Derived(master,personalId),personalId,potential:"seeded",
            deps:[File("romfs/a/0/1/7")]),["romfs/a/0/1/7"]);
        string template=f.Blob(Encoding.UTF8.GetBytes(Csv));
        var trainersOp=Fixture.Op("trainers.randomize",new JsonObject{["Level"]=5},RngContext.Legacy(-123456,RngContext.GlobalUtilRand).Describe(),potential:"seeded",embedded:[template],
            deps:[File("romfs/a/0/1/7",'B'),File("external:rules.csv")]);
        var trainers=f.Add("Randomizar entrenadores",trainersOp,["romfs/a/1/0/5"]);
        var machines=f.Add("Randomizar MT",Fixture.Op("machines.randomize",new JsonObject{["Seeds"]=new JsonArray(11,-22,33),["Excluded"]=new JsonArray(165)},
            RngContext.Legacy(11,RngContext.LocalRandom).Describe(),potential:"seeded"),["exefs/code.bin"]);
        f.Add("Randomizar tutores",Fixture.Op("tutors.randomize",new JsonObject{["Seeds"]=new JsonArray(5,6)},RngContext.Legacy(5,RngContext.LocalRandom).Describe(),potential:"seeded"),
            ["romfs/a/0/0/8"],new Dictionary<string,string>{[CroPreventiveIntegrity.Key]=CroPreventiveIntegrity.Preventive});
        var edit=Fixture.Op("record.edit",new JsonObject{["Kind"]="record",["Classification"]="after-random",["RequiresPreconditions"]=true,["AfterRandom"]=new JsonArray(trainersOp.InstanceId)},
            pre:[new("record","romfs/a/1/0/5#3",H('F'))]);
        f.Add("Editar entrenador",edit,["romfs/a/1/0/5"]);
        f.Add("Aplicar template CSV",Fixture.Op("template.csv",new JsonObject{["TemplateKind"]="Moves",["Settings"]=new JsonObject{["Mode"]="Balance"}},potential:"exact",embedded:[template]),["romfs/a/0/1/1"]);
        f.Add("Editar textos",Fixture.Op("text.edit",new JsonObject{["Local"]=true,["Module"]="Historia y textos",["Changes"]=2},coverage:"none",potential:"none",reason:"Textos: local."),["romfs/a/0/3/2"]);
        f.Add("Randomizar estáticos",Fixture.Op("statics.randomize",new JsonObject{["Level"]=1},RngContext.Legacy(42,RngContext.LocalRandom).Describe(),potential:"seeded",deps:[File("romfs/a/0/3/2")]),["romfs/a/1/9/4"]);
        f.Add("Editar Pokémon (anterior a V3)",null,["romfs/a/0/1/7"]);
        var gt1=GlobalTemplate(f,"Receta A",-77,["romfs/a/1/0/5"]);
        var gt2=GlobalTemplate(f,"Receta A",99,["romfs/a/1/0/5"],new JsonArray(new JsonObject{["What"]="assets",["Count"]=1,["Reason"]="Recursos binarios: no se incorporan."}));
        string second=Guid.NewGuid().ToString("D");
        f.Add("Randomizar Pokémon",Fixture.Op("personal.randomize",new JsonObject{["Scope"]="All",["Stats"]=false},Derived(master+1,second),second,potential:"seeded"),["romfs/a/0/1/7"]);
        // A run of a profile applied twice: its operations keep the profile's identity in each application.
        var reproduced=RngContext.Reproduce(Derived(master,personalId)).Describe();
        f.Add("Perfil",Fixture.Op("personal.randomize",new JsonObject{["Scope"]="All",["Stats"]=true},reproduced,personalId,potential:"seeded"),["romfs/a/0/1/7"],source:"profile");
        f.Add("Perfil",Fixture.Op("personal.randomize",new JsonObject{["Scope"]="All",["Stats"]=true},reproduced,personalId,potential:"seeded"),["romfs/a/0/1/7"],source:"profile");
        var undone=f.Add("Randomizar movimientos",Fixture.Op("moves.randomize",new JsonObject{["Rate"]=1},RngContext.Legacy(3,RngContext.LocalRandom).Describe(),potential:"exact"),["romfs/a/0/1/1"]);
        f.Undo(undone);
        var redone=f.Add("Randomizar evoluciones",Fixture.Op("evolutions.randomize",new JsonObject{["Same"]=true},RngContext.Legacy(-5,RngContext.GlobalUtilRand).Describe(),potential:"seeded"),["romfs/a/0/1/3"]);
        f.Undo(f.Undo(redone));
        f.Add("Restaurar mapa",Fixture.Op("map.restore",new JsonObject{["Instruction"]="restore"},coverage:"none",potential:"none",pre:[new("record","romfs/a/0/1/9#2",H('1'))]),["romfs/a/0/1/9"]);
        f.Add("Mover NPC",Fixture.Op("map.npc-move",new JsonObject{["Instruction"]="npc-move",["Parameters"]=new JsonObject{["X"]="3"}},potential:"exact",pre:[new("record","romfs/a/0/1/9#4",H('2'))]),["romfs/a/0/1/9"]);
        f.Add("Player Level Caps",Fixture.Op("patch.player-level-caps",new JsonObject{["Instruction"]="caps",["State"]="enabled",["Parameters"]=new JsonObject{[CroPreventiveIntegrity.Key]="preventive"}},potential:"exact"),["romfs/a/0/7/7"]);
        f.Add("Randomizar salvajes",Fixture.Op("encounters.randomize",new JsonObject{["Bst"]=true},potential:"rules"),["romfs/a/0/8/2"]);

        var result=f.Create();var d=result.Document;
        string[] expected=["personal.randomize","trainers.randomize","machines.randomize","tutors.randomize","record.edit","template.csv","statics.randomize",
            "legacy-engine-block","legacy-manual-operation","legacy-engine-block","legacy-manual-operation","personal.randomize","personal.randomize","personal.randomize",
            "evolutions.randomize","map.npc-move","patch.player-level-caps","encounters.randomize"];
        check(d.Operations.Select(o=>o.Type).SequenceEqual(expected),"History_EffectiveOrder ("+string.Join(",",d.Operations.Select(o=>o.Type))+")");
        check(d.Provenance.SourceFormat=="history-v3"&&d.Seed.Scheme==DrSeed.Scheme&&d.Seed.Policy==ProfileV2.PerRun&&d.Seed.Master is null,"History_SeedPolicyWithoutMaster");
        check(d.Target.Family=="USUM"&&d.Target.Games.SequenceEqual(["US","UM"]),"History_TargetFamily");
        check(d.Coverage.Level=="partial","History_PartialWithLocalOperations");
        check(d.Operations.All(o=>o.Rng.Mode!=ProfileOperationRegistry.RngDerived||o.Type=="encounters.randomize"),"History_OnlyMissingSeedIsDerived");

        // Identities and seeds.
        var personals=d.Operations.Where(o=>o.Type=="personal.randomize").ToArray();
        check(personals[0].Id==personalId,"Identity_RecordedKeptWhenUnique");
        check(personals[2].Id!=personalId&&personals[3].Id!=personalId&&personals[2].Id!=personals[3].Id,"Identity_CollisionsResolved");
        string Json(object? o)=>JsonSerializer.Serialize(o);
        check(Json(personals[2].Rng.Seed)==Json(reproduced)&&Json(personals[3].Rng.Seed)==Json(reproduced)&&personals[2].Rng.Seed!.Derivation!.Operation==personalId,"Identity_CollisionKeepsRecordedSeedAndKey");
        check(RngContext.Reproduce(personals[2].Rng.Seed!).Seed32==RngContext.ForOperation(master,Guid.Parse(personalId)).Seed32,"Seed_CollisionReproducesSameSeed32");
        check(personals[0].Rng.Mode==ProfileOperationRegistry.RngExplicit&&personals[0].Rng.Seed!.Derivation!.Mode==RngContext.DerivedMode,"Seed_DerivedRecordKeptVerbatim");
        var trainerOp=d.Operations.Single(o=>o.Type=="trainers.randomize");
        check(trainerOp.Rng.Seed!.Seed32==-123456&&RngContext.Reproduce(trainerOp.Rng.Seed).Seed32==-123456,"Seed_NegativeLegacyPreserved");
        check(trainerOp.Reproduction.Potential=="seeded","Seed_GlobalGeneratorStaysSeeded");
        check(d.Operations.Single(o=>o.Type=="evolutions.randomize").Rng.Seed!.Seed32==-5,"UndoRedo_RedoneIncluded");
        check(!d.Operations.Any(o=>o.Type=="moves.randomize"),"UndoRedo_UndoneExcluded");
        var encounters=d.Operations.Single(o=>o.Type=="encounters.randomize");
        check(encounters.Rng.Seed is null&&encounters.Reproduction.Potential=="rules"&&encounters.Coverage.Omitted.Any(o=>o.What=="seed"),"Seed_AbsentNeverInvented");

        // Configurations, contents and CRO/CRR.
        var machineOp=d.Operations.Single(o=>o.Type=="machines.randomize");
        check(machineOp.Config["Seeds"]!.ToJsonString()=="[11,-22,33]"&&machineOp.Rng.Seed!.Seed32==11,"Config_MachineDrawsKept");
        check(d.Operations.Single(o=>o.Type=="tutors.randomize").Config["Seeds"]!.ToJsonString()=="[5,6]","Config_TutorDrawsKept");
        check(d.Operations.Single(o=>o.Type=="tutors.randomize").Cro?.Mode==CroPreventiveIntegrity.Preventive,"Cro_JournalMarkerKept");
        check(d.Operations.Single(o=>o.Type=="patch.player-level-caps").Cro?.Mode==CroPreventiveIntegrity.Preventive,"Cro_ConfigMarkerKept");
        check(d.Operations.Single(o=>o.Type=="record.edit").Cro is null,"Cro_AbsentStaysLegacy");
        check(d.Embedded.TryGetValue(template,out var csv)&&csv.Text==Csv&&csv.MediaType=="text/plain"&&trainerOp.Embedded.SequenceEqual([template]),"Content_TemplateEmbedded");
        var csvOp=d.Operations.Single(o=>o.Type=="template.csv");
        check(csvOp.Embedded.SequenceEqual([template])&&csvOp.Reproduction.Potential=="exact","Content_CsvTemplateShared");

        // Dependencies, order and omissions.
        check(trainerOp.After.SequenceEqual([personalId])&&trainerOp.DependsOn is null,"Order_DataFlowAfter");
        check(trainerOp.Inputs is {} ins&&ins.Select(i=>i.Ref).SequenceEqual(["romfs/a/0/1/7","external:rules.csv"])&&trainerOp.Preconditions.Length==0,"Inputs_KeptNotRequirements");
        var editOp=d.Operations.Single(o=>o.Type=="record.edit");
        check(editOp.After.SequenceEqual([trainerOp.Id])&&editOp.Preconditions.Length==1&&editOp.Preconditions[0].Ref=="romfs/a/1/0/5#3","Order_AfterRandomAndPreconditions");
        var statics=d.Operations.Single(o=>o.Type=="statics.randomize");
        check(statics.Coverage.Omitted.Any(o=>o.What=="precedente:romfs/a/0/3/2")&&statics.Reproduction.Potential=="rules","Omitted_LocalPredecessorLimitsLater");
        check(d.Coverage.Omitted.Count(o=>o.What.Contains("text.edit"))==1&&d.Coverage.Omitted.Count(o=>o.What.Contains("map.restore"))==1,"Omitted_LocalAndRestoreDeclared");
        check(d.Coverage.Omitted.Any(o=>o.What.Contains("Editar Pokémon (anterior a V3)"))&&result.Diagnostics.Any(x=>x.Code=="entry-undescribed"),"Omitted_UndescribedEntryDeclared");
        // P1.4-D3: the type has an executor, which refuses an instruction no editor records instead of adapting it.
        check(d.Operations.Single(o=>o.Type=="map.npc-move").Preconditions.Length==1&&ProfileExecutorRegistry.Default.Find("map.npc-move")!.ConfigProblem(d.Operations.Single(o=>o.Type=="map.npc-move")) is not null,
            "Map_KeptAndAnUnrecordedInstructionIsRefused");

        // Global Template applications: one embedded stream each, never fused.
        check(d.Streams is {Length:2}&&d.Streams[0].Seed.Seed32==-77&&d.Streams[1].Seed.Seed32==99,"Stream_RecordedSeeds");
        check(d.Streams![0].RecipeSha256==d.Streams[1].RecipeSha256&&d.Streams[0].Id!=d.Streams[1].Id,"Stream_RepeatedApplicationsKept");
        var blocks=d.Operations.Where(o=>o.Type==ProfileOperationRegistry.LegacyBlock).ToArray();
        check(blocks.Length==2&&blocks[0].Id!=blocks[1].Id&&blocks.All(b=>b.Config["actions"]![0]!["id"]!.GetValue<string>()=="trainers.randomize"),"Stream_RecipeFromSnapshot");
        check(d.Operations.Where(o=>o.Rng.Stream==d.Streams[0].Id).Select(o=>o.Type).SequenceEqual([ProfileOperationRegistry.LegacyBlock,ProfileOperationRegistry.LegacyManual]),"Stream_ManualPhaseInsideStream");
        check(blocks[0].After.Contains(editOp.Id)||blocks[0].After.Contains(trainerOp.Id),"Stream_BlockAfterWriters");
        check(blocks[1].Coverage.Omitted.Any(o=>o.What=="assets (1)")&&blocks[0].Coverage.Level=="complete","Stream_RecordedOmissionsKept");
        check(ProfileV2.StreamContext(d,d.Streams[0].Id).Seed32==-77,"Stream_ContextReproducesSeed");
        check(ProfileV2.SelectionProblem(d,[blocks[0].Id]) is not null&&ProfileV2.SelectionProblem(d,d.Operations.Where(o=>o.Rng.Stream==d.Streams[0].Id).Select(o=>o.Id).ToArray()) is null,"Stream_SelectedWhole");
        reject(()=>ProfileV2.Resolve(d,blocks[0]),"Stream_NoOwnSeed");
        check(d.Operations.Count(o=>o.Type==ProfileOperationRegistry.LegacyBlock)==2&&!d.Operations.Any(o=>o.Title=="trainers.randomize"),"Stream_NoDuplicatedRows");
        reject(()=>ProfileV2Converter.ToGlobalTemplate(d),"Stream_NoGlobalTemplateExport");

        // Round trip, determinism, independence, portability.
        byte[] bytes=ProfileV2.Write(d);
        check(ProfileV2.Read(bytes).Integrity.DocumentSha256==d.Integrity.DocumentSha256,"Document_RoundTrip");
        check(f.Create().Document.Integrity.DocumentSha256==d.Integrity.DocumentSha256,"Document_Deterministic");
        var other=f.Create(Options(ProfileB)).Document;
        check(other.Id!=d.Id&&other.Integrity.OperationsSha256==d.Integrity.OperationsSha256,"Document_IndependentProfiles");
        other.Operations[0].Config["Scope"]="Changed";
        check(d.Operations[0].Config["Scope"]!.GetValue<string>()=="All"&&ProfileV2.Fingerprint(d.Operations[0])==d.Operations[0].Fingerprint,"Document_NoSharedState");
        string text=Encoding.UTF8.GetString(bytes);
        check(!text.Contains("InstanceId",StringComparison.Ordinal)&&!text.Contains("ApplicationId",StringComparison.Ordinal)&&!text.Contains(":\\\\",StringComparison.Ordinal)&&
            !text.Contains(machines.Id.ToString("D"),StringComparison.Ordinal),"Document_NoHistoryIdentitiesOrPaths");
        check(result.Notes.Any(n=>n.Contains("conserva su semilla registrada",StringComparison.Ordinal)),"Notes_CollisionStated");
        _=personal;_=trainers;_=gt1;_=gt2;
    }

    // ---- composed blocks ------------------------------------------------------------------------------------------

    /// <summary>P1.4-D2 R01: where each precondition of a composed block comes from decides whether it travels.</summary>
    internal static void BlockPreconditions(Action<bool,string> check)
    {
        static HistoryReference Rec(string r,char hash)=>new("record",r,H(hash));
        // parts: (files written, preconditions captured before that part). The closing record carries none of its own.
        (ProfileV2Document Doc,IReadOnlyList<HistoryDiagnostic> Diagnostics) Build((string[] Files,HistoryReference[] Pre)[] parts)
        {
            var f=new Fixture();string content=f.Blob(Encoding.UTF8.GetBytes("{\"Kind\":\"Trainers\"}"));
            var rng=RngContext.Legacy(-9,RngContext.LocalRandom).Describe();
            string app=Guid.NewGuid().ToString("D"),opId=Guid.NewGuid().ToString("D");
            HistoryOperationRecord Part(string role,HistoryReference[] pre,JsonArray? ids=null,string coverage="partial")
            {
                var config=new JsonObject{["TemplateKind"]="Trainers",["Seed"]=-9,["Block"]=app,["Role"]=role};
                if(ids is not null)config["Parts"]=ids;
                return Fixture.Op("template.authored",config,rng,opId,app,coverage,coverage=="complete"?"seeded":"rules",[content],[],pre) with {OperationId=Guid.NewGuid().ToString("D")};
            }
            // Something else always travels, so that a blocked block is a diagnostic and not an empty history.
            f.Add("Randomizar tutores",Fixture.Op("tutors.randomize",new JsonObject(),RngContext.Legacy(2,RngContext.LocalRandom).Describe(),potential:"seeded",deps:[File("romfs/a/0/0/8")]),["romfs/a/0/0/8"]);
            var ids=new JsonArray();
            for(int i=0;i<parts.Length;i++)ids.Add(f.Add("Template",Part(i==0?HistoryBlock.Start:HistoryBlock.Part,parts[i].Pre),parts[i].Files).Id.ToString("D"));
            f.Add("Template",Part(HistoryBlock.Complete,[],ids,"complete"));
            var made=f.Create();
            return (made.Document,made.Diagnostics);
        }
        const string A="romfs/a/1/0/5",B="romfs/a/1/0/6",C="romfs/a/1/0/7",D="romfs/a/1/0/9";
        static bool Same(IEnumerable<HistoryReference> got,params HistoryReference[] want)=>
            got.Select(x=>(x.Kind,x.Ref,x.Sha256)).OrderBy(x=>x).SequenceEqual(want.Select(x=>(x.Kind,x.Ref,x.Sha256)).OrderBy(x=>x));
        static ProfileV2Operation[] Authored(ProfileV2Document d)=>d.Operations.Where(o=>o.Type=="template.authored").ToArray();

        // A valid initial condition, one over a record the earlier part did not change, and one independent of every write.
        var ok=Build([([B],[Rec(A+"#3",'A')]),([C],[Rec(A+"#4",'B')]),([C],[Rec(D+"#1",'E')])]);
        check(Authored(ok.Doc) is [{} o1]&&Same(o1.Preconditions,Rec(A+"#3",'A'),Rec(A+"#4",'B'),Rec(D+"#1",'E')),"BlockPre_InitialAndIndependentKept");
        // The same record read by two parts with the same fingerprint stays once, and the same fingerprint is not a contradiction.
        var repeated=Build([([B],[Rec(A+"#3",'A')]),([C],[Rec(A+"#3",'A')])]);
        check(Authored(repeated.Doc) is [{} o2]&&Same(o2.Preconditions,Rec(A+"#3",'A')),"BlockPre_RepeatedCompatibleOnce");
        // Two fingerprints for the same record over the initial state: contradictory, so the block does not travel.
        var conflict=Build([([B],[Rec(A+"#3",'A')]),([C],[Rec(A+"#3",'B')])]);
        check(Authored(conflict.Doc).Length==0&&conflict.Diagnostics.Count(x=>x.Code=="block-precondition")==3&&conflict.Doc.Coverage.Omitted.Any(x=>x.Reason.Contains("contradicen")),"BlockPre_DifferentFingerprintsBlock");
        // A later condition over what an earlier part changed is an intermediate state: the block does not travel, with a diagnostic.
        var later=Build([([A],[Rec(A+"#3",'A')]),([B],[Rec(A+"#3",'D')])]);
        check(Authored(later.Doc).Length==0&&later.Diagnostics.Count(x=>x.Code=="block-precondition")==3&&later.Doc.Coverage.Omitted.Any(x=>x.Reason.Contains("intermedia")),"BlockPre_IntermediateStateBlocks");
        // A part that changed the file without fingerprinting records changed all of it: any later condition on that file is intermediate.
        var whole=Build([([A],[]),([B],[Rec(A+"#4",'B')])]);
        check(Authored(whole.Doc).Length==0&&whole.Diagnostics.Any(x=>x.Code=="block-precondition"),"BlockPre_WholeFileWriteBlocks");
        // R01.1: a precondition is what a part read, not what it wrote. A part that requires record 3 of a file it changes may have changed
        // record 4 too, so a later condition over any record of that file is conservatively an intermediate state.
        var sameFile=Build([([A],[Rec(A+"#3",'A')]),([B],[Rec(A+"#4",'B')])]);
        check(Authored(sameFile.Doc).Length==0&&sameFile.Diagnostics.Count(x=>x.Code=="block-precondition")==3,"BlockPre_OtherRecordOfAWrittenFileBlocks");
        // A part that only reads A and writes B: a later condition over B is intermediate; over A it is the initial state.
        var readsA=Build([([B],[Rec(A+"#3",'A')]),([C],[Rec(B+"#2",'B')])]);
        var readsAgain=Build([([B],[Rec(A+"#3",'A')]),([C],[Rec(A+"#4",'B')]),([C],[Rec(D+"#2",'C')])]);
        check(Authored(readsA.Doc).Length==0&&Authored(readsAgain.Doc) is [{} o3]&&Same(o3.Preconditions,Rec(A+"#3",'A'),Rec(A+"#4",'B'),Rec(D+"#2",'C')),"BlockPre_ReadsAreNotWrites");
        // Ranges of a written file are the file too: overlapping or not, they block.
        var ranges=Build([([A],[Rec(A+"@0x10+8",'A')]),([A],[Rec(A+"@0x14+8",'B')])]);
        var disjoint=Build([([A],[Rec(A+"@0x10+8",'A')]),([A],[Rec(A+"@0x20+8",'B')])]);
        check(Authored(ranges.Doc).Length==0&&Authored(disjoint.Doc).Length==0,"BlockPre_RangesOfAWrittenFileBlock");
        // The project's own file identity: code.bin is .code.bin, and case does not matter.
        const string Code="exefs/code.bin";
        var codeNames=Build([([Code],[Rec(Code+"@0x10+4",'A')]),([B],[Rec("exefs/.code.bin@0x40+4",'B')])]);
        var codeCase=Build([([Code],[]),([B],[Rec("ExeFS/.CODE.BIN@0x40+4",'B')])]);
        var caseFile=Build([([A],[]),([B],[Rec("ROMFS/A/1/0/5#4",'B')])]);
        check(Authored(codeNames.Doc).Length==0&&Authored(codeCase.Doc).Length==0&&Authored(caseFile.Doc).Length==0,"BlockPre_FileIdentityCodeNamesAndCase");
        // The same identity makes two names of one file compatible when they agree, and contradictory when they do not.
        var sameCode=Build([([B],[Rec(Code+"@0x10+4",'A')]),([C],[Rec("exefs/.code.bin@0x10+4",'A')])]);
        var otherCode=Build([([B],[Rec(Code+"@0x10+4",'A')]),([C],[Rec("EXEFS/.code.bin@0x10+4",'B')])]);
        check(Authored(sameCode.Doc).Length==1&&Authored(otherCode.Doc).Length==0&&otherCode.Diagnostics.Any(x=>x.Code=="block-precondition"),"BlockPre_EquivalentNamesCompareAsOne");
        // A block without conditions is untouched.
        check(Authored(Build([([A],[]),([B],[])]).Doc).Length==1,"BlockPre_OrdinaryBlockUnchanged");
    }

    /// <summary>
    /// P1.4-D4-D R03: in a composed Gen7 shops template only the parts that wrote a CRO or static.crr accredit its CRO/CRR mode (never a part
    /// that wrote neither, never a mix of marked and unmarked writers), and a part's read of a file an earlier part wrote is an intermediate state,
    /// never an input of the operation.
    /// </summary>
    private static void BlockCroAndReads(Action<bool,string> check)
    {
        const string Shop="romfs/Shop.cro",Crr="romfs/.crr/static.crr",Item="romfs/a/0/1/9",Other="romfs/Other.cro";
        string K=CroPreventiveIntegrity.Key,P=CroPreventiveIntegrity.Preventive,L=CroPreventiveIntegrity.Legacy;
        ProfileV2HistoryResult Build(params (string[] Files,string? Mode,HistoryReference[] Deps)[] parts)
        {
            var f=new Fixture();string content=f.Blob(Encoding.UTF8.GetBytes("{\"Kind\":\"Shops\"}"));
            var rng=RngContext.Legacy(-9,RngContext.LocalRandom).Describe();string app=Guid.NewGuid().ToString("D"),opId=Guid.NewGuid().ToString("D");
            HistoryOperationRecord Op(string role,HistoryReference[] deps,JsonArray? ids=null)
            {
                var config=new JsonObject{["TemplateKind"]="Shops",["Seed"]=-9,["Block"]=app,["Role"]=role};if(ids is not null)config["Parts"]=ids;
                bool closing=ids is not null;
                return Fixture.Op("template.authored",config,rng,opId,app,closing?"complete":"partial",closing?"seeded":"rules",[content],deps) with {OperationId=Guid.NewGuid().ToString("D")};
            }
            var ids=new JsonArray();
            for(int i=0;i<parts.Length;i++)
            {
                var (files,mode,deps)=parts[i];
                var e=f.Add("Tiendas",Op(i==0?HistoryBlock.Start:HistoryBlock.Part,deps),files,mode is null?null:new Dictionary<string,string>{[K]=mode});
                ids.Add(e.Id.ToString("D"));
            }
            f.Add("Template",Op(HistoryBlock.Complete,[],ids));
            // An independent operation, so a refused block still leaves a profile to inspect.
            f.Add("Randomizar MT",Fixture.Op("machines.randomize",new JsonObject{["Seeds"]=new JsonArray(3)},RngContext.Legacy(3,RngContext.LocalRandom).Describe(),potential:"seeded"),["exefs/code.bin"]);
            return f.Create();
        }
        ProfileV2Operation? Authored(ProfileV2HistoryResult r)=>r.Document.Operations.SingleOrDefault(o=>o.Type=="template.authored");
        // The part that wrote Shop.cro gives the mode; another part (the item table) that carries an unrelated marker does not contradict it.
        var writer=Build(([Shop,Crr],P,[File(Shop,'A')]),([Item],L,[File(Item,'A')]));
        check(Authored(writer)?.Cro?.Mode==P,"BlockCro_OnlyThePartsThatWroteACroGiveTheMode ["+Authored(writer)?.Cro?.Mode+"]");
        var none=Build(([Item],P,[File(Item,'A')]),([Shop],null,[File(Shop,'A')]));
        check(Authored(none) is {} n&&n.Cro is null,"BlockCro_AModeFromAPartThatWroteNoCroIsNotCarried");
        var mixed=Build(([Shop],P,[File(Shop,'A')]),([Crr],null,[File(Crr,'A')]));
        check(Authored(mixed) is null&&mixed.Diagnostics.Any(x=>x.Code=="cro-invalid"),"BlockCro_MarkedAndUnmarkedWritersAreRefused");
        var disagree=Build(([Shop],P,[File(Shop,'A')]),([Crr],L,[File(Crr,'A')]));
        check(Authored(disagree) is null&&disagree.Diagnostics.Any(x=>x.Code=="cro-invalid"),"BlockCro_WritersThatDisagreeAreRefused");
        // Reads: the inventory read by the first part is an input; the second part's read of Shop.cro after the first wrote it is not.
        var reads=Build(([Shop,Crr],P,[File(Other,'D')]),([Item],P,[File(Item,'A'),File(Shop,'E')]));
        var op=Authored(reads);
        check(op?.Inputs is {} inputs&&inputs.Any(i=>i.Ref==Other&&i.Sha256==H('D'))&&inputs.Any(i=>i.Ref==Item&&i.Sha256==H('A'))&&inputs.All(i=>i.Ref!=Shop)&&
              op.Preconditions.All(p=>p.Ref!=Other),"BlockReads_InitialReadsKeptIntermediateReadsDropped ["+string.Join(", ",op?.Inputs?.Select(i=>i.Ref+"="+i.Sha256![..1])??[])+"]");
        // The first reader of a file of the initial state gives its fingerprint, also when a later part reads it again (unchanged by the block).
        var twice=Build(([Shop],P,[File(Other,'D')]),([Crr],P,[File(Other,'D')]));
        check(Authored(twice)?.Inputs?.Count(i=>i.Ref==Other)==1,"BlockReads_OneInputPerFile");
    }

    private static void Blocks(Action<bool,string> check)
    {
        var f=new Fixture();
        string content=f.Blob(Encoding.UTF8.GetBytes("{\"Kind\":\"Trainers\"}"));
        var rng=RngContext.Legacy(-9,RngContext.LocalRandom).Describe();
        string app=Guid.NewGuid().ToString("D");string opId=Guid.NewGuid().ToString("D");
        HistoryOperationRecord Part(string role,JsonArray? parts=null,string coverage="partial")
        {
            var config=new JsonObject{["TemplateKind"]="Trainers",["Seed"]=-9,["Block"]=app,["Role"]=role};
            if(parts is not null)config["Parts"]=parts;
            return Fixture.Op("template.authored",config,rng,opId,app,coverage,coverage=="complete"?"seeded":"rules",[content],[File("romfs/a/1/0/5")]) with {OperationId=Guid.NewGuid().ToString("D")};
        }
        var p1=f.Add("Template",Part(HistoryBlock.Start),["romfs/a/1/0/5"]);
        var p2=f.Add("Template",Part(HistoryBlock.Part),["romfs/a/1/0/6"]);
        f.Add("Template",Part(HistoryBlock.Complete,new JsonArray(p1.Id.ToString("D"),p2.Id.ToString("D")),"complete"));
        // An incomplete block: a part whose closing record never came.
        string app2=Guid.NewGuid().ToString("D");
        var lone=Fixture.Op("template.authored",new JsonObject{["TemplateKind"]="Moves",["Block"]=app2,["Role"]=HistoryBlock.Start},rng,app:app2,coverage:"partial",embedded:[content]);
        f.Add("Template incompleto",lone,["romfs/a/0/1/1"]);
        f.Add("Randomizar estáticos",Fixture.Op("statics.randomize",new JsonObject(),RngContext.Legacy(1,RngContext.LocalRandom).Describe(),potential:"seeded",deps:[File("romfs/a/1/0/6"),File("romfs/a/0/1/1")]),["romfs/a/1/9/4"]);
        var d=f.Create().Document;
        var authored=d.Operations.Where(o=>o.Type=="template.authored").ToArray();
        check(authored.Length==1&&authored[0].Coverage.Level=="complete"&&authored[0].Reproduction.Potential=="seeded","Block_CompleteIsOneOperation");
        check(!authored[0].Config.ContainsKey("Block")&&!authored[0].Config.ContainsKey("Role")&&!authored[0].Config.ContainsKey("Parts")&&authored[0].Rng.Seed!.Seed32==-9,"Block_HistoryIdentitiesLeft");
        check(d.Coverage.Omitted.Count(o=>o.What.Contains("Template incompleto"))==1,"Block_IncompleteOmitted");
        var statics=d.Operations.Single(o=>o.Type=="statics.randomize");
        check(statics.After.SequenceEqual([authored[0].Id])&&statics.Coverage.Omitted.Any(o=>o.What=="precedente:romfs/a/0/1/1"),"Block_PartsWriteForTheBlock");
        // Undoing a part leaves the block incomplete.
        f.Undo(p2);
        var after=f.Create().Document;
        check(!after.Operations.Any(o=>o.Type=="template.authored")&&after.Coverage.Omitted.Count(o=>o.What.Contains("template.authored"))>=2,"Block_UndonePartIncomplete");
    }

    // ---- old, altered and incompatible sources --------------------------------------------------------------------

    private static void Sources(Action<bool,string> check,Action<string,string,Action> code)
    {
        var f=new Fixture();
        f.Add("Randomizar MT",Fixture.Op("machines.randomize",new JsonObject{["Seeds"]=new JsonArray(1)},RngContext.Legacy(1,RngContext.LocalRandom).Describe(),potential:"seeded"),["exefs/code.bin"]);
        code("history-nothing-portable","Source_NoExtension",()=>ProfileV2FromHistory.Create(f.Snapshot(HistoryExtensionState.Absent),_=>null,Options()));
        var (state,root,problem)=HistoryExtensionFile.Parse(Encoding.UTF8.GetBytes("{nope"));
        code("history-nothing-portable","Source_CorruptExtension",()=>ProfileV2FromHistory.Create(f.Snapshot(state,root,problem),_=>null,Options()));
        var (state2,root2,problem2)=HistoryExtensionFile.Parse(Encoding.UTF8.GetBytes("{\"Format\":\"definitive-history-extension\",\"Version\":9,\"Entries\":{},\"Applications\":{}}"));
        code("history-nothing-portable","Source_IncompatibleExtension",()=>ProfileV2FromHistory.Create(f.Snapshot(state2,root2,problem2),_=>null,Options()));
        code("history-nothing-portable","Source_Empty",()=>new Fixture().Create());
        code("target-unsupported","Source_UnsupportedGame",()=>new Fixture("BW2").Create());
        // An entry altered after its extension was written is not trusted; the rest still travels.
        f.Add("Randomizar tutores",Fixture.Op("tutors.randomize",new JsonObject(),RngContext.Legacy(2,RngContext.LocalRandom).Describe(),potential:"seeded"),["romfs/a/0/0/8"]);
        f.Entries[0]=f.Entries[0] with {Action="Alterada"};
        var altered=f.Create();
        check(altered.Document.Operations.Select(o=>o.Type).SequenceEqual(["tutors.randomize"])&&altered.Diagnostics.Any(x=>x.Code=="entry-altered")&&
            altered.Document.Coverage.Omitted.Any(o=>o.What.Contains("Alterada")),"Source_AlteredEntryOmitted");
        // A missing content: the operation leaves, stated, and is never replaced.
        var g=new Fixture();
        g.Add("Template CSV",Fixture.Op("template.csv",new JsonObject{["TemplateKind"]="Moves"},potential:"exact",embedded:[H('9')]),["romfs/a/0/1/1"]);
        g.Add("Randomizar tutores",Fixture.Op("tutors.randomize",new JsonObject(),RngContext.Legacy(2,RngContext.LocalRandom).Describe(),potential:"seeded"),["romfs/a/0/0/8"]);
        var missing=g.Create();
        check(missing.Document.Operations.Length==1&&missing.Diagnostics.Any(x=>x.Code=="content-missing")&&missing.Document.Coverage.Level=="partial","Source_MissingContentOmitted");
        // A configuration that would carry a local path leaves the profile, stated; nothing is stripped from it.
        var l=new Fixture();
        l.Add("Randomizar tutores",Fixture.Op("tutors.randomize",new JsonObject{["romPath"]="C:/x/rom.3ds"},RngContext.Legacy(2,RngContext.LocalRandom).Describe(),potential:"seeded"),["romfs/a/0/0/8"]);
        l.Add("Randomizar MT",Fixture.Op("machines.randomize",new JsonObject{["Seeds"]=new JsonArray(3)},RngContext.Legacy(3,RngContext.LocalRandom).Describe(),potential:"seeded"),["exefs/code.bin"]);
        var local=l.Create();
        check(local.Document.Operations.Select(o=>o.Type).SequenceEqual(["machines.randomize"])&&local.Diagnostics.Any(x=>x.Code=="not-portable")&&
            !Encoding.UTF8.GetString(ProfileV2.Write(local.Document)).Contains("rom.3ds",StringComparison.Ordinal),"Source_LocalPathOmitted");
        // A Global Template whose recipe was not embedded is never rebuilt from its action names.
        var t=new Fixture();
        t.Add("Aplicar Global Template · X",Fixture.Op("global-template.apply",new JsonObject{["Name"]="X",["Actions"]=new JsonArray("trainers.randomize")},
            RngContext.Legacy(4,RngContext.GlobalUtilRand).Describe(),coverage:"none",potential:"none",reason:"La receta no se pudo incorporar."),["romfs/a/1/0/5"],
            new Dictionary<string,string>{["GlobalTemplateSnapshot"]="{}",["GlobalApplication"]="x"});
        code("history-nothing-portable","Source_GlobalTemplateWithoutRecipe",()=>t.Create());
        // A history exported with its extension.
        var export=new JsonObject{["Version"]=3,["Game"]="USUM",["Project"]="p",["Entries"]=JsonSerializer.SerializeToNode(g.Entries),
            ["Extensions"]=g.Root,["Blobs"]=new JsonObject()};
        if(ProjectHistory.TryImportExport(export.ToJsonString()) is {} import)
            check(ProfileV2FromHistory.FromImport(import,Options()).Document.Operations.Length==1,"Source_ExportedHistory");
        else check(false,"Source_ExportedHistory (export no reconocido)");
    }

    // ---- the contract extension (streams, rng.stream, inputs) -------------------------------------------------------

    private static void Contract(Action<bool,string> check,Action<string,string,Action> code)
    {
        var f=new Fixture();
        GlobalTemplate(f,"Receta",-3,["romfs/a/1/0/5"]);
        f.Add("Randomizar tutores",Fixture.Op("tutors.randomize",new JsonObject(),RngContext.Legacy(2,RngContext.LocalRandom).Describe(),potential:"seeded",deps:[File("romfs/a/0/0/8")]),["romfs/a/0/0/8"]);
        GlobalTemplate(f,"Receta",8,["romfs/a/1/0/5"]);
        var d=f.Create().Document;
        void Bad(string c,string name,ProfileV2Document doc)=>code(c,name,()=>ProfileV2.Write(doc));
        var s=d.Streams!;
        Bad("stream-invalid","Contract_EmptyStreams",d with {Streams=[]});
        Bad("stream-invalid","Contract_UnusedStream",d with {Streams=[..s,s[0] with {Id=Guid.NewGuid().ToString("D")}]});
        Bad("stream-invalid","Contract_StreamVersion",d with {Streams=[s[0] with {Version=2},s[1]]});
        Bad("stream-invalid","Contract_StreamSeedScheme",d with {Streams=[s[0] with {Seed=RngContext.ForOperation(1,Guid.NewGuid()).Describe()},s[1]]});
        Bad("stream-invalid","Contract_StreamIdIsOperation",d with {Streams=[s[0] with {Id=d.Operations[2].Id},s[1]]});
        var ops=d.Operations.ToArray();
        // Moving the tutor operation into the first stream breaks its contiguity.
        var moved=new[]{ops[0],ops[2],ops[1],ops[3],ops[4]};
        Bad("stream-invalid","Contract_StreamConsecutive",d with {Operations=moved.Select(o=>o with {After=[]}).ToArray()});
        Bad("rng-invalid","Contract_SharedWithoutStream",d with {Operations=[ops[0] with {Rng=new(ProfileOperationRegistry.RngShared)},..ops[1..]]});
        Bad("rng-invalid","Contract_StreamOnExplicit",d with {Operations=[..ops[..2],ops[2] with {Rng=ops[2].Rng with {Stream=s[0].Id}},..ops[3..]]});
        Bad("precondition-invalid","Contract_EmptyInputs",d with {Operations=[..ops[..2],ops[2] with {Inputs=[]},..ops[3..]]});
        Bad("precondition-invalid","Contract_LocalInput",d with {Operations=[..ops[..2],ops[2] with {Inputs=[File("C:/rom/a.bin")]},..ops[3..]]});
        Bad("rng-invalid","Contract_ForeignTypeInStream",d with {Operations=[..ops[..2],ops[2] with {Rng=new(ProfileOperationRegistry.RngShared,null,s[0].Id)},..ops[3..]]});
        // A converted recipe (P1.4-B) cannot declare embedded streams.
        var legacy=ProfileV2Converter.FromGlobalTemplate(Encoding.UTF8.GetBytes(Recipe("R").ToJsonString()),new(Now,AppVersion:"1")).Document;
        Bad("stream-invalid","Contract_LegacyDocumentWithoutStreams",legacy with {Streams=s});
        check(legacy.Streams is null&&!Encoding.UTF8.GetString(ProfileV2.Write(legacy)).Contains("\"streams\"",StringComparison.Ordinal),"Contract_P14BDocumentsUnchanged");
        var dup=ProfileV2.Duplicate(d,Guid.NewGuid(),"Copia",Now);
        check(dup.Streams!.Select(x=>x.Id).SequenceEqual(s.Select(x=>x.Id))&&dup.Integrity.OperationsSha256==d.Integrity.OperationsSha256&&!ReferenceEquals(dup.Streams,s),"Contract_DuplicateKeepsStreams");
    }

    // ---- coordinator review: execution identity, orphan contents, fidelity, PV1-STRIP-ORDER --------------------------

    private static void Review(Action<bool,string> check,Action<string,string,Action> code)
    {
        // 1. The execution identity covers the streams and their seeds; documents without streams keep their hash.
        var f=new Fixture();
        GlobalTemplate(f,"Receta",-3,["romfs/a/1/0/5"]);
        var d=f.Create().Document;
        var reseeded=ProfileV2.Read(ProfileV2.Write(d with {Streams=[d.Streams![0] with {Seed=RngContext.Legacy(-4,RngContext.GlobalUtilRand).Describe()}]}));
        check(reseeded.Integrity.OperationsSha256!=d.Integrity.OperationsSha256&&
            ProfileV2.Application(reseeded,null).ProfileOperationsSha256!=ProfileV2.Application(d,null).ProfileOperationsSha256,"Hash_StreamSeedChangesExecutionIdentity");
        check(d.Integrity.OperationsSha256!=ProfileV2.OperationsSha256(d.Operations),"Hash_StreamsCovered");
        var forged=JsonNode.Parse(ProfileV2.Write(d))!.AsObject();
        forged["streams"]![0]!["seed"]!["seed32"]=-4;
        code("operations-altered","Hash_ForgedStreamSeedRejected",()=>ProfileV2.Read(Encoding.UTF8.GetBytes(forged.ToJsonString())));
        var legacy=ProfileV2Converter.FromGlobalTemplate(Encoding.UTF8.GetBytes(Recipe("R").ToJsonString()),new(Now,AppVersion:"1")).Document;
        check(legacy.Integrity.OperationsSha256==ProfileV2.OperationsSha256(legacy.Operations)&&ProfileV2.OperationsSha256(legacy.Operations,null)==ProfileV2.OperationsSha256(legacy.Operations),"Hash_WithoutStreamsUnchanged");

        // 2. Only the contents of included operations stay.
        var c=new Fixture();
        string kept=c.Blob(Encoding.UTF8.GetBytes(Csv)),leaves=c.Blob(Encoding.UTF8.GetBytes("Species,HP\n1,9\n"));
        c.Add("Template CSV local",Fixture.Op("template.csv",new JsonObject{["TemplateKind"]="Moves",["romPath"]="C:/x"},potential:"exact",embedded:[leaves]),["romfs/a/0/1/1"]);
        c.Add("Template doble",Fixture.Op("template.csv",new JsonObject{["TemplateKind"]="Moves"},potential:"exact",embedded:[kept,H('9')]),["romfs/a/0/1/2"]);
        c.Add("Randomizar MT",Fixture.Op("machines.randomize",new JsonObject{["Seeds"]=new JsonArray(3)},RngContext.Legacy(3,RngContext.LocalRandom).Describe(),potential:"seeded"),["exefs/code.bin"]);
        var contents=c.Create();
        check(contents.Document.Operations.Select(o=>o.Type).SequenceEqual(["machines.randomize"])&&contents.Document.Embedded.Count==0,"Contents_OmittedOperationsLeaveNoContent");
        check(contents.Diagnostics.Any(x=>x.Code=="not-portable")&&contents.Diagnostics.Any(x=>x.Code=="content-missing"),"Contents_BothOmissionsStated");

        // 3a. A composed template with another change between its parts is never moved to its closing record.
        var b=new Fixture();
        string content=b.Blob(Encoding.UTF8.GetBytes("{\"Kind\":\"Trainers\"}"));
        var rng=RngContext.Legacy(-9,RngContext.LocalRandom).Describe();
        string app=Guid.NewGuid().ToString("D");
        HistoryOperationRecord Part(string role,JsonArray? parts=null)
        {
            var config=new JsonObject{["TemplateKind"]="Trainers",["Block"]=app,["Role"]=role};
            if(parts is not null)config["Parts"]=parts;
            bool closing=parts is not null;
            return Fixture.Op("template.authored",config,rng,app:app,coverage:closing?"complete":"partial",potential:closing?"seeded":"rules",embedded:[content]);
        }
        var p1=b.Add("Template",Part(HistoryBlock.Start),["romfs/a/1/0/5"]);
        b.Add("Randomizar tutores",Fixture.Op("tutors.randomize",new JsonObject(),RngContext.Legacy(2,RngContext.LocalRandom).Describe(),potential:"seeded",deps:[File("romfs/a/1/0/5")]),["romfs/a/0/0/8"]);
        var p2=b.Add("Template",Part(HistoryBlock.Part),["romfs/a/1/0/6"]);
        b.Add("Template",Part(HistoryBlock.Complete,new JsonArray(p1.Id.ToString("D"),p2.Id.ToString("D"))));
        b.Add("Randomizar estáticos",Fixture.Op("statics.randomize",new JsonObject(),RngContext.Legacy(1,RngContext.LocalRandom).Describe(),potential:"seeded",deps:[File("romfs/a/1/0/6")]),["romfs/a/1/9/4"]);
        var interleaved=b.Create();
        var types=interleaved.Document.Operations.Select(o=>o.Type).ToArray();
        check(types.SequenceEqual(["tutors.randomize","statics.randomize"])&&interleaved.Diagnostics.Count(x=>x.Code=="block-interleaved")==3,"Fidelity_InterleavedBlockNotMoved");
        var tutors=interleaved.Document.Operations[0];var statics=interleaved.Document.Operations[1];
        check(tutors.Reproduction.Potential=="rules"&&tutors.Coverage.Omitted.Any(o=>o.What=="precedente:romfs/a/1/0/5")&&
            statics.Reproduction.Potential=="rules"&&statics.Coverage.Omitted.Any(o=>o.What=="precedente:romfs/a/1/0/6"),"Fidelity_InterleavedReadersLimited");

        // 3b. Limitations travel along a chain of reads; a later write never clears them.
        var ch=new Fixture();
        ch.Add("Editar textos",Fixture.Op("text.edit",new JsonObject{["Local"]=true},coverage:"none",potential:"none",reason:"Textos: local."),["romfs/a/0/3/2"]);
        ch.Add("B",Fixture.Op("statics.randomize",new JsonObject(),RngContext.Legacy(1,RngContext.LocalRandom).Describe(),potential:"seeded",deps:[File("romfs/a/0/3/2")]),["romfs/a/1/9/4"]);
        ch.Add("C",Fixture.Op("encounters.randomize",new JsonObject(),RngContext.Legacy(2,RngContext.LocalRandom).Describe(),potential:"seeded",deps:[File("romfs/a/1/9/4")]),["romfs/a/1/9/5"]);
        ch.Add("D",Fixture.Op("pickup.randomize",new JsonObject(),RngContext.Legacy(3,RngContext.LocalRandom).Describe(),potential:"seeded",deps:[File("romfs/a/1/9/5")]),["romfs/a/1/9/6"]);
        ch.Add("E",Fixture.Op("machines.randomize",new JsonObject(),RngContext.Legacy(4,RngContext.LocalRandom).Describe(),potential:"seeded"),["romfs/a/0/3/2"]);
        ch.Add("F",Fixture.Op("tutors.randomize",new JsonObject(),RngContext.Legacy(5,RngContext.LocalRandom).Describe(),potential:"seeded",deps:[File("romfs/a/0/3/2")]),["romfs/a/0/0/8"]);
        ch.Add("G",Fixture.Op("field-items.randomize",new JsonObject(),RngContext.Legacy(6,RngContext.LocalRandom).Describe(),potential:"seeded",deps:[File("romfs/a/0/1/1")]),["romfs/a/0/1/1"]);
        var chain=ch.Create().Document.Operations;
        check(chain[1].Coverage.Omitted.Any(o=>o.What=="precedente-limitado:romfs/a/1/9/4")&&chain[1].Reproduction.Potential=="rules","Chain_SecondLevelLimited");
        check(chain[2].Coverage.Omitted.Any(o=>o.What=="precedente-limitado:romfs/a/1/9/5")&&chain[2].Reproduction.Potential=="rules","Chain_ThirdLevelLimited");
        check(chain[4].Coverage.Omitted.Any(o=>o.What=="precedente:romfs/a/0/3/2")&&chain[4].Reproduction.Potential=="rules","Chain_LaterWriteDoesNotClear");
        check(chain[5].Coverage.Level=="complete"&&chain[5].Reproduction.Potential=="seeded","Chain_UnrelatedStaysSeeded");

        // 4. PV1-STRIP-ORDER: a captured recipe with several kinds of manual operations may have lost its order.
        var g=new Fixture();
        var recipe=Recipe("Mixta");
        recipe["ProgressiveApp"]!["ManualEdits"]!["Operations"]!.AsArray().Add(new JsonObject{["Kind"]=TemplateApplicationHistory.Kind,["Key"]="template-csv:1",
            ["Payload"]=new JsonObject{["Format"]=TemplateApplicationHistory.Format,["TemplateKind"]=TemplateApplicationHistory.Moves,["Scope"]="All",
                ["Settings"]=new JsonObject{["Mode"]="Balance"},["Csv"]=Csv,["Source"]=new JsonObject{["FileName"]="moves.csv",["Sha256"]=Sha(Encoding.UTF8.GetBytes(Csv))}}});
        string sha=g.Blob(Encoding.UTF8.GetBytes(recipe.ToJsonString()));
        g.Add("Aplicar Global Template · Mixta",Fixture.Op("global-template.apply",new JsonObject{["Name"]="Mixta",["SnapshotSha256"]=sha,["Omitted"]=new JsonArray()},
            RngContext.Legacy(7,RngContext.GlobalUtilRand).Describe(),potential:"seeded",embedded:[sha]),["romfs/a/1/0/5"],
            new Dictionary<string,string>{["GlobalTemplateSnapshot"]="{}",["GlobalApplication"]="m"});
        g.Add("Randomizar tutores",Fixture.Op("tutors.randomize",new JsonObject(),RngContext.Legacy(2,RngContext.LocalRandom).Describe(),potential:"seeded",deps:[File("romfs/a/1/0/5")]),["romfs/a/0/0/8"]);
        var mixed=g.Create().Document;
        var block=mixed.Operations.Single(o=>o.Type==ProfileOperationRegistry.LegacyBlock);
        check(block.Coverage.Omitted.Any(o=>o.What=="orden-manual")&&mixed.Operations.Where(o=>o.Rng.Stream is not null).All(o=>o.Reproduction.Potential=="rules"),"StripOrder_CaptureLimited");
        check(mixed.Operations.Single(o=>o.Type=="tutors.randomize").Coverage.Omitted.Any(o=>o.What=="precedente-limitado:romfs/a/1/0/5"),"StripOrder_ReadersLimited");
        var single=f.Create().Document.Operations.Single(o=>o.Type==ProfileOperationRegistry.LegacyBlock);
        check(!single.Coverage.Omitted.Any(o=>o.What=="orden-manual")&&single.Reproduction.Potential=="seeded","StripOrder_SingleKindNotLimited");
    }

    // ---- PV1-STRIP-ORDER: preserved order and its evidence ----------------------------------------------------------

    internal static JsonObject Manual(string kind,string key)=>new(){["Kind"]=kind,["Key"]=key,
        ["Payload"]=kind=="resources"?new JsonObject{["Files"]=new JsonArray()}:new JsonObject()};
    internal static HistoryDocument Edits(params string[] keys)=>new(2,"USUM","p",keys.Select((key,i)=>new HistoryEntry(Guid.NewGuid(),
        new DateTimeOffset(2026,12,1,10,i,0,TimeSpan.Zero),"Editor","Editar",[],new Dictionary<string,string>{["ManualOperation"]=Manual(key.Split(':')[0],key).ToJsonString()},[],"Edit")).ToArray());
    /// <summary>The journal capture suffixes each key with its entry: the target names the operation.</summary>
    private static string Name(JsonObject op)=>(op["Target"]??op["Key"])!.GetValue<string>();
    internal static IEnumerable<string> Names(ProfileV2Document d)=>d.Operations.Select(o=>o.Config["operation"] as JsonObject).OfType<JsonObject>().Select(Name);
    private static string Order(GlobalTemplateDocument doc)=>string.Join(" ",ManualOperations.Read(doc).Select(Name));
    private static JsonObject? ManualNode(GlobalTemplateDocument doc)=>doc.Section("ProgressiveApp")?["ManualEdits"] as JsonObject;
    /// <summary>A recipe as a file of an earlier version carries it: the same operations, no evidence of their order.</summary>
    internal static GlobalTemplateDocument Unmarked(GlobalTemplateDocument doc)
    {
        var copy=doc.Clone();var app=copy.Section("ProgressiveApp")!.AsObject();app["ManualEdits"]!.AsObject().Remove(ManualOrder.Node);
        copy.SetSection("ProgressiveApp",app);return copy;
    }
    private static (byte[] Bytes,JsonObject Config) Captured(GlobalTemplateDocument doc)
    {
        var captured=HistoryGlobalCapture.Describe(doc,7,Path.Combine(Path.GetTempPath(),"dr-order-project"),"USUM",7);
        return (captured.Embedded.Single(),captured.Config);
    }
    private static ProfileV2Document FromCapture(GlobalTemplateDocument doc)
    {
        var (bytes,config)=Captured(doc);var f=new Fixture();string sha=f.Blob(bytes);
        f.Add("Aplicar Global Template",Fixture.Op("global-template.apply",(JsonObject)config.DeepClone(),RngContext.Legacy(7,RngContext.GlobalUtilRand).Describe(),potential:"seeded",embedded:[sha],
            coverage:config["Omitted"]!.AsArray().Count>0?"partial":"complete"),["romfs/a/1/0/5"],new Dictionary<string,string>{["GlobalTemplateSnapshot"]="{}",["GlobalApplication"]="o"});
        return f.Create().Document;
    }
    private static bool Limited(ProfileV2Document d)=>d.Operations.Any(o=>o.Coverage.Omitted.Any(x=>x.What=="orden-manual"));

    private static void StripOrder(Action<bool,string> check)
    {
        const string A="typechart",B="shiny";
        string[] keys=[A+":1",B+":2",A+":3",B+":4"];
        var captured=GlobalTemplateDocument.FromHistory(Edits(keys),"USUM",7,null);
        check(Order(captured)==string.Join(" ",keys)&&ManualOrder.Accredited(ManualNode(captured)),"Order_JournalCaptureAccredited");

        // Strip: interleaved and repeated kinds stay; leaving something out does not move the rest.
        var copy=captured.Clone();
        check(ShareableProfile.Strip(copy).Count==0&&Order(copy)==string.Join(" ",keys)&&ManualOrder.Accredited(ManualNode(copy)),"Order_StripKeepsInterleaved");
        var filtered=GlobalTemplateDocument.FromHistory(Edits(A+":1","resources:r",B+":2",A+":3","resources:s",B+":4"),"USUM",7,null);
        var left=ShareableProfile.Strip(filtered);
        check(Order(filtered)==string.Join(" ",keys)&&left.Single() is {What:"resources",Count:2}&&ManualOrder.Accredited(ManualNode(filtered)),"Order_FilterKeepsRestAndCounts");
        var old=Unmarked(captured);ShareableProfile.Strip(old);
        check(Order(old)==string.Join(" ",keys)&&ManualNode(old)![ManualOrder.Node] is null,"Order_StripNeverAccredits");

        // Whatever reorders without knowing the mark invalidates it, as an earlier version grouping by kind would.
        var grouped=(JsonObject)ManualNode(captured)!.DeepClone();
        grouped["Operations"]=new JsonArray(grouped["Operations"]!.AsArray().GroupBy(o=>o!["Kind"]!.GetValue<string>()).SelectMany(g=>g).Select(o=>o!.DeepClone()).ToArray());
        check(!ManualOrder.Accredited(grouped)&&ManualOrder.AtRisk(grouped),"Order_RegroupingBreaksTheMark");

        // Profile V1: export and read.
        using(var project=DefinitiveGameDataChecks.Create())
        {
            var profile=ShareableProfile.Create(project.Session,captured,"Orden","","");
            var read=ShareableProfile.Parse(profile.ToJson());
            check(Order(read.Recipe)==string.Join(" ",keys)&&ManualOrder.Accredited(ManualNode(read.Recipe)),"Order_ProfileV1RoundTrip");
            var earlier=ShareableProfile.Parse(ShareableProfile.Create(project.Session,Unmarked(captured),"Antiguo","","").ToJson());
            check(!ManualOrder.Accredited(ManualNode(earlier.Recipe))&&Limited(FromCapture(earlier.Recipe)),"Order_EarlierProfileStaysLimited");
        }

        // Global Template capture in History V3, and the profile built from it.
        var snapshot=GlobalTemplateDocument.Parse(Encoding.UTF8.GetString(Captured(captured).Bytes),"USUM",7);
        check(Order(snapshot)==string.Join(" ",keys)&&ManualOrder.Accredited(ManualNode(snapshot)),"Order_HistoryCaptureKeepsIt");
        var fresh=FromCapture(captured);
        check(!Limited(fresh)&&Names(fresh).SequenceEqual(keys)&&
            fresh.Operations.All(o=>o.Reproduction.Potential=="seeded"),"Order_AccreditedCaptureNotLimited");
        check(Limited(FromCapture(Unmarked(captured))),"Order_EarlierCaptureLimited");

        // A new capture of an affected recipe gains no guarantee: loaded and merged, or applied to a project and rebuilt from its journal.
        var affected=Unmarked(captured);
        var merged=GlobalTemplateDocument.FromHistory(Edits(A+":9"),"USUM",7,affected);
        check(!ManualOrder.Accredited(ManualNode(merged))&&Limited(FromCapture(merged)),"Order_AffectedBaseNotAccredited");
        var journal=Edits(keys);
        var applied=new HistoryEntry(Guid.NewGuid(),new DateTimeOffset(2026,12,1,9,0,0,TimeSpan.Zero),"Global Template","Aplicar",[],
            new Dictionary<string,string>{["GlobalTemplateSnapshot"]=affected.ToJson()},[],"Action");
        var rebuilt=GlobalTemplateDocument.FromHistory(journal with {Entries=[applied,..journal.Entries]},"USUM",7,null);
        check(!ManualOrder.Accredited(ManualNode(rebuilt)),"Order_AffectedApplicationNotAccredited");
        var recorded=applied with {Parameters=new Dictionary<string,string>{["GlobalTemplateSnapshot"]=captured.ToJson()}};
        check(ManualOrder.Accredited(ManualNode(GlobalTemplateDocument.FromHistory(journal with {Entries=[recorded,..journal.Entries]},"USUM",7,null))),"Order_AccreditedApplicationKeepsIt");

        // An explicit sequence and a recipe of an earlier version keep converting.
        var sequence=Unmarked(captured);var app=sequence.Section("ProgressiveApp")!.AsObject();
        app[RecipeSequence.Node]=new JsonObject{["Version"]=RecipeSequence.Version,["Steps"]=new JsonArray(new JsonObject{["Kind"]="operations",["Keys"]=new JsonArray(ManualOperations.Read(sequence).Select(o=>(JsonNode)o["Key"]!.DeepClone()).ToArray())})};
        sequence.SetSection("ProgressiveApp",app);
        var actions=sequence.Section("Actions")!.AsArray();actions.Add(new JsonObject{["Id"]=RecipeSequence.Marker,["Parameters"]=new JsonObject()});sequence.SetSection("Actions",actions);
        check(!Limited(FromCapture(sequence)),"Order_ExplicitSequenceNotLimited");
        var converted=ProfileV2Converter.FromGlobalTemplate(Encoding.UTF8.GetBytes(captured.ToJson()),new(Now,AppVersion:"1")).Document;
        check(Names(converted).SequenceEqual(keys),"Order_MarkedRecipeConvertsWithoutBlock");

        // The conversion filter: a mark that did not match before it never comes back, even when the filtered list matches it again.
        var pair=(JsonObject)JsonNode.Parse(GlobalTemplateDocument.FromHistory(Edits(A+":1",B+":2"),"USUM",7,null).ToJson())!;
        pair["Actions"]!.AsArray().Insert(0,new JsonObject{["Id"]="trainers.randomize",["Parameters"]=new JsonObject()});
        var tampered=(JsonObject)pair.DeepClone();
        tampered["ProgressiveApp"]!["ManualEdits"]!["Operations"]!.AsArray().Insert(1,Manual("resources","resources:c"));
        check(!ManualOrder.Accredited(tampered["ProgressiveApp"]!["ManualEdits"] as JsonObject),"Order_UnmarkedInsertionInvalidates");
        var stale=ProfileV2Converter.Build((JsonObject)tampered.DeepClone(),"USUM","order");
        var frame=stale.Operations.Single(o=>o.Type==ProfileOperationRegistry.LegacyBlock).Config["recipe"]!["ProgressiveApp"]!["ManualEdits"]!.AsObject();
        check(stale.Root["ProgressiveApp"]!["ManualEdits"]!["Operations"]!.AsArray().Count==2&&stale.Root["ProgressiveApp"]!["ManualEdits"]![ManualOrder.Node] is null&&
            frame[ManualOrder.Node] is null,"Order_ConversionDropsInvalidMark");
        var valid=(JsonObject)pair.DeepClone();
        var validManual=valid["ProgressiveApp"]!["ManualEdits"]!.AsObject();
        validManual["Operations"]!.AsArray().Insert(1,Manual("resources","resources:c"));
        ManualOrder.Set(validManual,true);
        var carried=ProfileV2Converter.Build(valid,"USUM","order").Root["ProgressiveApp"]!["ManualEdits"] as JsonObject;
        check(carried!["Operations"]!.AsArray().Count==2&&ManualOrder.Accredited(carried),"Order_ConversionKeepsValidMark");
    }

    private static void Size(Action<string,string,Action> code)
    {
        var f=new Fixture();
        string big=f.Blob(Encoding.UTF8.GetBytes(new string('x',4*1024*1024+16)));
        f.Add("Template CSV",Fixture.Op("template.csv",new JsonObject{["TemplateKind"]="Moves"},potential:"exact",embedded:[big]),["romfs/a/0/1/1"]);
        code("too-large","Size_Over4MiB",()=>f.Create());
    }

    // ---- a project on disk: read only ------------------------------------------------------------------------------

    private static void Project(Action<bool,string> check,Action<Action,string> reject)
    {
        string root=Path.Combine(Path.GetTempPath(),"dr-p14c1-"+Guid.NewGuid().ToString("N"));
        string state=Path.Combine(root,"state"),project=Path.Combine(root,"project");
        try
        {
            Directory.CreateDirectory(Path.Combine(project,"romfs","a"));
            Put(Path.Combine(project,"romfs","a","game.bin"),[1,2,3]);
            var f=new Fixture();
            string content=f.Blob(Encoding.UTF8.GetBytes(Csv));
            f.Add("Randomizar MT",Fixture.Op("machines.randomize",new JsonObject{["Seeds"]=new JsonArray(1,2)},RngContext.Legacy(1,RngContext.LocalRandom).Describe(),potential:"seeded"),["exefs/code.bin"]);
            f.Add("Template CSV",Fixture.Op("template.csv",new JsonObject{["TemplateKind"]="Moves"},potential:"exact",embedded:[content]),["romfs/a/0/1/1"]);
            var history=new ProjectHistory(project,"USUM",state);
            string journal=history.ExtensionPath[..^".v3.json".Length]+".json";
            Directory.CreateDirectory(Path.GetDirectoryName(journal)!);
            Put(journal,JsonSerializer.SerializeToUtf8Bytes(f.Journal,new JsonSerializerOptions{WriteIndented=true}));
            Put(history.ExtensionPath,HistoryExtensionFile.Bytes(f.Root));
            foreach(var (sha,bytes) in f.Blobs)Put(Path.Combine(state,"history",ProjectHistory.BlobFolder,sha.ToUpperInvariant()),bytes);
            var before=Tree(root);
            var result=ProfileV2FromHistory.FromProject(history,Options());
            check(result.Document.Operations.Length==2&&result.Document.Embedded.ContainsKey(content),"Project_Created");
            check(Tree(root).SequenceEqual(before),"Project_NothingWritten");
            Directory.CreateDirectory(journal+".pending");
            var pending=Tree(root);
            reject(()=>ProfileV2FromHistory.FromProject(history,Options()),"Project_InterruptedSaveRefused");
            check(Tree(root).SequenceEqual(pending),"Project_InterruptedSaveUntouched");
        }
        finally{try{Directory.Delete(root,true);}catch(IOException){}}
    }
    private static void Put(string path,byte[] bytes){Directory.CreateDirectory(Path.GetDirectoryName(path)!);System.IO.File.WriteAllBytes(path,bytes);}
    private static string[] Tree(string root)=>Directory.EnumerateFileSystemEntries(root,"*",SearchOption.AllDirectories).Order(StringComparer.Ordinal)
        .Select(p=>p+"|"+(System.IO.File.Exists(p)?Sha(System.IO.File.ReadAllBytes(p))+"|"+System.IO.File.GetLastWriteTimeUtc(p).Ticks:"dir")).ToArray();

    // ---- P1.4-D1 R01/R03: which conditions of a manual edit stay conditions -------------------------------------------------------

    private static void ManualConditions(Action<bool,string> check)
    {
        var record=new HistoryReference("record","romfs/a/1/8/9#9",H('D'));var file=new HistoryReference("file","romfs/a/1/8/9",H('E'));
        JsonObject Edits(params (string Key,JsonNode? Value)[] fields){var row=new JsonObject();foreach(var (k,v) in fields)row[k]=v;return new(){["Edits"]=new JsonArray(row)};}
        JsonObject With(JsonObject config,params (string Key,JsonNode? Value)[] fields){foreach(var (k,v) in fields)config[k]=v;return config;}
        var cases=new (string Label,JsonObject Config,bool Value)[]
        {
            ("complete move edit",With(Edits(("Field","Power"),("Value",60)),("Kind","move"),("Record",9)),true),
            ("complete Pokémon edit",With(Edits(("Record",9),("Field","HP"),("Value","60")),("Kind","pokemon")),true),
            ("complete type chart edit",With(Edits(("Record",17),("Field","Effectiveness"),("Value",8)),("Kind","typechart")),true),
            ("complete TM edit",With(Edits(("Record",3),("Field","MoveId"),("Value",5)),("Kind","machines7")),true),
            ("Pokémon edit of an unknown field",With(Edits(("Record",9),("Field","Nothing"),("Value","60")),("Kind","pokemon")),false),
            ("move edit of an unknown field",With(Edits(("Field","Nothing"),("Value",60)),("Kind","move"),("Record",9)),false),
            // The fields of a record editor exist only in the project it reads: never accredited while rebuilding.
            ("item record with its real field",With(Edits(("Field","Price"),("Value",60)),("Kind","record"),("Editor","GameItemService"),("Record",9)),false),
            ("item record of an unknown field",With(Edits(("Field","Nothing"),("Value",60)),("Kind","record"),("Editor","GameItemService"),("Record",9)),false),
            ("move edit without its record",With(Edits(("Field","Power"),("Value",60)),("Kind","move")),false),
            ("record edit of an unknown editor",With(Edits(("Field","Level"),("Value",5)),("Kind","record"),("Editor","GameNothingService"),("Record",9)),false),
            ("record edit without its editor",With(Edits(("Field","Level"),("Value",5)),("Kind","record"),("Record",9)),false),
            ("record edit of a facility",With(Edits(("Field","Level"),("Value",5)),("Kind","record"),("Editor","GameBattleFacilityService"),("Record",9)),false),
            ("record edit of a native mechanic",With(Edits(("Field","Enabled"),("Value",1)),("Kind","record"),("Editor","GameOPowerService"),("Record",9)),false),
            ("edit without a value",With(Edits(("Field","Power")),("Kind","move"),("Record",9)),false),
            ("TM edit of an unknown field",With(Edits(("Record",3),("Field","Price"),("Value",5)),("Kind","machines7")),false),
            ("type chart edit without its cell",With(Edits(("Field","Effectiveness"),("Value",8)),("Kind","typechart")),false),
            ("edit without edits",new JsonObject{["Kind"]="move",["Record"]=9,["Edits"]=new JsonArray()},false),
            ("unknown kind",With(Edits(("Record",9),("Field","Power"),("Value",60)),("Kind","future")),false),
        };
        foreach(var (label,config,value) in cases)
        {
            var f=new Fixture();
            f.Add("Editar",Fixture.Op("record.edit",config,pre:[record,file]),["romfs/a/1/8/9"]);
            var result=f.Create();var op=result.Document.Operations.SingleOrDefault(o=>o.Type=="record.edit");
            bool kept=op is not null&&op.Preconditions.Contains(record)&&op.Preconditions.Contains(file);
            bool evidence=op is not null&&!op.Preconditions.Any(p=>p.Kind is "record" or "file")&&(op.Inputs??[]).Any(i=>i.Ref==record.Ref);
            check(HistoryManualCapture.Structural(config)==!value&&(value?evidence:kept),
                "Manual_"+(value?"FingerprintsOfARecognizedValueEditAreInputs":"IncompleteOrUnknownKeepsItsConditions")+" · "+label);
        }
        // A condition the applied profile declared stays a condition, even on a value edit; the editor's own fingerprints do not.
        {
            var f=new Fixture();var extra=new HistoryReference("record","romfs/a/1/8/9#4",H('F'));
            var op=Fixture.Op("record.edit",With(Edits(("Field","Power"),("Value",60)),("Kind","move"),("Record",9)),pre:[record,extra],app:Guid.NewGuid().ToString("D"))
                with {Mandatory=[record]};
            f.Add("Aplicar perfil",op,["romfs/a/1/8/9"],source:"profile");
            var rebuilt=f.Create().Document.Operations.Single(o=>o.Type=="record.edit");
            check(rebuilt.Preconditions.Contains(record)&&!rebuilt.Preconditions.Contains(extra)&&(rebuilt.Inputs??[]).Any(i=>i.Ref==extra.Ref),
                "Manual_DeclaredConditionStaysAConditionAndTheFingerprintStaysEvidence");
        }
        // Mandatory is a subset of the recorded file and record preconditions, or the record is invalid.
        {
            var good=Fixture.Op("record.edit",With(Edits(("Field","Power"),("Value",60)),("Kind","move"),("Record",9)),pre:[record]) with {Mandatory=[record]};
            check(HistoryExtensionFile.Problem(good) is null&&HistoryExtensionFile.Problem(good with {Mandatory=[file]}) is not null&&HistoryExtensionFile.Problem(good with {Mandatory=[]}) is not null,
                "Manual_MandatoryIsASubsetOfThePreconditions");
        }
    }

    /// <summary>
    /// P1.4-D3 R02: a map edit and its local restoration are left out together only with complete evidence. Synthetic journals; read only.
    /// </summary>
    internal static void RestoreReview(Action<bool,string> check)
    {
        const string map="romfs/a/0/1/2",other="romfs/a/0/1/7";
        string key=H('9');
        // An edit, then whatever «between» adds, its restoration, then whatever «after» adds; «restorePath» spells the restored file.
        (ProfileV2HistoryResult Result,HistoryOperationRecord Edit,HistoryOperationRecord Restore) Pair(Action<Fixture,HistoryOperationRecord>? between=null,
            Action<Fixture,HistoryOperationRecord,HistoryOperationRecord>? after=null,string restorePath=map)
        {
            var f=new Fixture();
            // An unrelated operation first: a profile with nothing to carry is not created at all.
            f.Add("Randomizar movimientos",Fixture.Op("moves.randomize",new JsonObject{["Rate"]=1},RngContext.Legacy(3,RngContext.LocalRandom).Describe(),potential:"exact"),["romfs/a/0/1/1"]);
            var edit=Fixture.Op("map.nurse",new JsonObject{["Instruction"]="map3ds.gen7.add-nurse",["Parameters"]=new JsonObject{["Area"]="1"},["ResultKey"]=key},
                potential:"exact",pre:[new("record",map+"#11",H('2'))]);
            f.Add("Añadir enfermera",edit,[map]);
            between?.Invoke(f,edit);
            var restore=Fixture.Op("map.restore",new JsonObject{["Instruction"]="map3ds.gen7.add-nurse.restore",["RestoresInstance"]=edit.InstanceId,["RestoresKey"]=key},
                coverage:"none",potential:"none",pre:[new("record",map+"#11",H('3'))]);
            f.Add("Restaurar enfermera",restore,[restorePath],back:true);
            after?.Invoke(f,edit,restore);
            return (f.Create(),edit,restore);
        }
        bool Simplified(ProfileV2HistoryResult r)=>r.Document.Operations.Length>0&&!r.Document.Operations.Any(o=>o.Type.StartsWith("map.",StringComparison.Ordinal))&&
            r.Diagnostics.Any(x=>x.Code=="map-restore-simplified"&&x.Informational);
        bool Kept(ProfileV2HistoryResult r,HistoryOperationRecord edit)=>r.Document.Operations.SingleOrDefault(o=>o.Type=="map.nurse") is {} nurse&&
            nurse.Coverage.Omitted.Any(o=>o.What=="restauracion-local:"+edit.InstanceId)&&nurse.Reproduction.Potential=="rules"&&
            r.Document.Coverage.Omitted.Any(o=>o.What.Contains("map.restore"))&&!r.Diagnostics.Any(x=>x.Code=="map-restore-simplified");
        HistoryOperationRecord Reader(HistoryReference[] pre)=>Fixture.Op("moves.randomize",new JsonObject{["Rate"]=1},RngContext.Legacy(4,RngContext.LocalRandom).Describe(),potential:"exact",pre:pre);

        check(Simplified(Pair().Result),"RestoreReview_ExactReturnWithoutConsumersIsSimplified");
        check(Simplified(Pair(restorePath:"RomFS\\a\\0\\1\\2").Result),"RestoreReview_EquivalentPathSpellingsAreTheSameFile");
        var p=Pair(between:(f,_)=>f.Add("Edición sin descripción",null,[other]));
        check(Kept(p.Result,p.Edit),"RestoreReview_UndescribedEntryBetweenKeepsThePair");
        p=Pair(between:(f,_)=>f.Add("Lee el mapa",Reader([new("record",map+"#4",H('4'))]),[other]));
        check(Kept(p.Result,p.Edit),"RestoreReview_EntryBetweenThatReadsTheMapKeepsThePair");
        p=Pair(between:(f,_)=>f.Add("Lee el mapa",Reader([new("record","RomFS\\A\\0\\1\\2#4",H('4'))]),[other]));
        check(Kept(p.Result,p.Edit),"RestoreReview_ReadThroughAnEquivalentPathKeepsThePair");
        p=Pair(between:(f,_)=>f.Add("Escribe el mapa",Reader([]),["ROMFS/A/0/1/2"]));
        check(Kept(p.Result,p.Edit),"RestoreReview_WriteThroughAnEquivalentPathKeepsThePair");
        p=Pair(between:(f,_)=>f.Add("Otro archivo",Reader([new("file",other,H('5'))]),[other]));
        check(Simplified(p.Result),"RestoreReview_DescribedEntryOnOtherFilesDoesNotBlock");
        p=Pair(after:(f,e,_)=>f.Add("Requiere la edición",Reader([new("operation",e.InstanceId,null)]),[other]));
        check(Kept(p.Result,p.Edit),"RestoreReview_LaterConsumerOfTheEditKeepsThePair");
        p=Pair(after:(f,_,r)=>f.Add("Requiere la restauración",Reader([new("operation",r.InstanceId,null)]),[other]));
        check(Kept(p.Result,p.Edit),"RestoreReview_LaterConsumerOfTheRestorationKeepsThePair");
        // R02.1: incomplete descriptions between, and a later restoration that names an instance of the pair.
        // The entry under test is a valid description (the earlier rule for entries without one is not what keeps the pair).
        static bool Valid(ProfileV2HistoryResult r)=>!r.Diagnostics.Any(x=>x.Code is "entry-invalid" or "entry-undescribed");
        HistoryOperationRecord Partial(string coverage)=>Fixture.Op("moves.randomize",new JsonObject{["Rate"]=1},RngContext.Legacy(5,RngContext.LocalRandom).Describe(),
            coverage:coverage,potential:coverage=="none"?"none":"rules",reason:"Lecturas no descritas.");
        p=Pair(between:(f,_)=>f.Add("Cobertura parcial",Partial("partial"),[other]));
        check(Kept(p.Result,p.Edit)&&Valid(p.Result),"RestoreReview_PartialCoverageBetweenKeepsThePair");
        p=Pair(between:(f,_)=>f.Add("Cobertura vacía",Partial("none"),[other]));
        check(Kept(p.Result,p.Edit)&&Valid(p.Result),"RestoreReview_NoCoverageBetweenKeepsThePair");
        p=Pair(after:(f,_,r)=>f.Add("Otra restauración",Fixture.Op("map.restore",new JsonObject{["Instruction"]="map3ds.gen7.add-nurse.restore",["RestoresInstance"]=r.InstanceId,["RestoresKey"]=H('8')},
            coverage:"none",potential:"none",pre:[new("record",map+"#11",H('6'))]),[other]));
        check(Kept(p.Result,p.Edit)&&Valid(p.Result),"RestoreReview_LaterRestorationOfTheRestorationKeepsThePair");
        p=Pair(after:(f,e,_)=>f.Add("Otra restauración",Fixture.Op("map.restore",new JsonObject{["Instruction"]="map3ds.gen7.add-nurse.restore",["RestoresInstance"]=e.InstanceId,["RestoresKey"]=H('8')},
            coverage:"none",potential:"none",pre:[new("record",map+"#11",H('6'))]),[other]));
        check(Kept(p.Result,p.Edit)&&Valid(p.Result),"RestoreReview_LaterRestorationOfTheEditKeepsThePair");
        p=Pair(after:(f,_,_)=>f.Add("Después, sin descripción",null,[map]));
        check(Simplified(p.Result),"RestoreReview_LaterUndescribedEntryCannotNameEitherIdentity");
    }
}
