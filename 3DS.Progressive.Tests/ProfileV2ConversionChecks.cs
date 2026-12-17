using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Services;

/// <summary>
/// Synthetic checks of the Profile V2 conversions (P1.4-B): Global Template v1 (classic and ordered) and Profile V1 into Profile V2, the
/// legacy shared stream and its seeds (xy-v1 against the historical Batch function), embedded contents, CRO/CRR markers, coverage, the
/// export to Global Template v1 and document round trips. No ROM, no project, nothing executed.
/// </summary>
internal static class ProfileV2ConversionChecks
{
    private static readonly DateTime Now=new(2026,12,8,12,0,0,DateTimeKind.Utc);
    private static readonly ProfileV2ConversionOptions Options=new(Now,AppVersion:"1.1.0-preview.5");
    private const string Csv="Move,Power\n1,40\n",Stats="Species,HP\n1,120\n";
    private static readonly byte[] Binary=[0xFF,0xFE,0x00,0x41,0x80,0x81];
    private static string Sha(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    private static string Sha(string text)=>Sha(Encoding.UTF8.GetBytes(text));
    private static int Generation(string game)=>game is "XY" or "ORAS"?6:7;
    private static JsonObject Action(string id,JsonObject? parameters=null)=>new(){["Id"]=id,["Parameters"]=parameters??new JsonObject()};

    private static JsonObject Record(string key,bool preventive=false)
    {
        var payload=new JsonObject{["Editor"]="GameTrainerService",["Id"]=3,["Values"]=new JsonObject{["Level"]=12,["Count"]=1}};
        if(preventive)payload[CroPreventiveIntegrity.Key]=CroPreventiveIntegrity.Preventive;
        return new JsonObject{["Kind"]="record",["Key"]=key,["Target"]="trainer:3",["Payload"]=payload};
    }
    private static JsonObject TemplateCsv(string key,string csv=Csv)=>new()
    {
        ["Kind"]=TemplateApplicationHistory.Kind,["Key"]=key,
        ["Payload"]=new JsonObject{["Format"]=TemplateApplicationHistory.Format,["TemplateKind"]=TemplateApplicationHistory.Moves,["Scope"]="All",
            ["Settings"]=new JsonObject{["Mode"]="Balance"},["Csv"]=csv,["Source"]=new JsonObject{["FileName"]="moves.csv",["Sha256"]=Sha(csv)}},
    };
    private static JsonObject Batch(string key,byte[] csv)=>new()
    {
        ["Kind"]=HistoryOperationCapture.BatchKind,["Key"]=key,
        ["Payload"]=new JsonObject{["Format"]=HistoryOperationCapture.Format,["Scope"]="All",["Action"]="PersonalModify",["Settings"]=new JsonObject{["Percent"]=10},
            ["Template"]=new JsonObject{["FileName"]="stats.csv",["Sha256"]=Sha(csv),["CsvBase64"]=Convert.ToBase64String(csv)}},
    };
    private static JsonObject Editor(string key,int seed)=>new()
    {
        ["Kind"]=HistoryOperationCapture.EditorKind,["Key"]=key,
        ["Payload"]=new JsonObject{["Format"]=HistoryOperationCapture.Format,["Scope"]="All",["Module"]="Entrenadores",["Options"]=new JsonObject{["Seed"]=seed,["Level"]=5}},
    };
    private static JsonObject Personal(int entry,string field,string after)=>new()
        {["Kind"]="personal",["Entry"]=entry,["Field"]=field,["Before"]="1",["After"]=after,["Language"]=-1};

    /// <summary>A Global Template v1 as the application writes it.</summary>
    private static JsonObject Gt(string game,JsonArray actions,JsonArray? operations=null,JsonArray? entries=null,JsonObject? app=null,JsonArray? assets=null,JsonArray? rand=null,string? family=null)
    {
        string manualGame=family??game;
        var root=new JsonObject
        {
            ["Version"]=1,["ActionCoverageVersion"]=8,["Name"]="Receta "+game,["Game"]=game,["Generation"]=Generation(manualGame),["SavedUtc"]="2026-12-01T10:00:00.0000000Z",
            ["RandSettings"]=rand??new JsonArray(),["Trainer"]=null,["Wild"]=null,["LevelCaps"]=null,["Actions"]=actions,["Assets"]=assets??new JsonArray(),
        };
        if(operations is not null||entries is not null||app is not null)
        {
            app??=new JsonObject();
            if(operations is not null||entries is not null)
                app["ManualEdits"]=new JsonObject{["Version"]=2,["Game"]=manualGame,["Generation"]=Generation(manualGame),["Entries"]=entries??new JsonArray(),
                    ["Operations"]=operations??new JsonArray(),["MissingHistoryPayloads"]=new JsonArray()};
            root["ProgressiveApp"]=app;
        }
        return root;
    }
    private static JsonObject Classic(string game)=>Gt(game,
        new JsonArray(Action("trainers.randomize",new JsonObject{["Level"]=10,["Nested"]=new JsonObject{["Rate"]=0.5}}),Action("moves.randomize"),Action(ManualEditTemplate.ActionId)),
        new JsonArray(Record("record:a",preventive:true),TemplateCsv("template-csv:1"),TemplateCsv("template-csv:2"),Record("record:b")),
        new JsonArray(Personal(1,"HP","61")),app:new JsonObject{["Gen7MintItems"]=new JsonObject{["Version"]=1,["Include"]=false},["Trades"]=new JsonObject{["Mode"]="x"}},
        rand:new JsonArray(new JsonObject{["Module"]="Trainers",["Values"]=new JsonObject{["A"]=1}}));
    private static byte[] Bytes(JsonNode node)=>Encoding.UTF8.GetBytes(node.ToJsonString());
    private static ProfileV2Conversion FromGt(JsonNode node,ProfileV2ConversionOptions? options=null)=>ProfileV2Converter.FromGlobalTemplate(Bytes(node),options??Options);
    private static JsonObject Cfg(ProfileV2Operation op)=>op.Config;
    private static string Canon(JsonNode? node)=>node is null?"null":HistoryCanonical.JsonSha256(node);

    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        void Code(string code,string name,Action action)
        {
            string? got=null;
            try{action();}catch(ProfileV2Exception e){got=e.Code;}
            check(got==code,name+(got==code?"":" (obtenido: "+(got??"sin error")+")"));
        }
        ClassicByFamily(check);
        Seeds(check,Code);
        OperationsOnly(check,Code);
        Sequences(check,Code);
        ProfileV1(check,Code);
        Contents(check,Code);
        Cro(check,Code);
        Coverage(check);
        Export(check,Code);
        Review(check,Code);
        LegacyRules(check,Code);
        Documents(check,Code);
        Independence(check);
    }

    private static void ClassicByFamily(Action<bool,string> check)
    {
        foreach(var game in new[]{"XY","ORAS","SM","USUM"})
        {
            var result=FromGt(Classic(game));var d=result.Document;var ops=d.Operations;
            check(ops.Select(o=>o.Type).SequenceEqual([ProfileOperationRegistry.LegacyBlock,ProfileOperationRegistry.LegacyValues,
                ProfileOperationRegistry.LegacyManual,ProfileOperationRegistry.LegacyManual,ProfileOperationRegistry.LegacyManual,ProfileOperationRegistry.LegacyManual]),
                game+"_Classic_BlockThenManualPhaseInOrder");
            var block=ops[0];
            check(Cfg(block)["actions"]!.AsArray().Select(a=>a!["id"]!.GetValue<string>()).SequenceEqual(["trainers.randomize","moves.randomize",ManualEditTemplate.ActionId])&&
                Cfg(block)["actions"]![0]!["parameters"]!["Nested"]!["Rate"]!.ToJsonString()=="0.5",game+"_Classic_ActionsKeepTheirParameters");
            check(Canon(Cfg(block)["randSettings"])==Canon(Classic(game)["RandSettings"])&&Cfg(block)["recipe"]!["ProgressiveApp"]!["Trades"]!["Mode"]!.GetValue<string>()=="x"&&
                Cfg(block)["recipe"]!["ProgressiveApp"]!["Gen7MintItems"] is JsonObject,game+"_Classic_NativeSettingsKept");
            var keys=ops.Skip(2).Select(o=>Cfg(o)["operation"]!["Key"]!.GetValue<string>()).ToArray();
            check(keys.SequenceEqual(["record:a","template-csv:1","template-csv:2","record:b"]),game+"_Classic_KeysAndRepetitionsKept");
            check(ops.Skip(1).All(o=>o.DependsOn is [var b]&&b==block.Id&&Cfg(o)["step"]!.GetValue<int>()==0&&Cfg(o)["phase"]!.GetValue<string>()=="base")&&Cfg(block)["step"]!.GetValue<int>()==0,
                game+"_Classic_ManualPhaseDependsOnTheBlock");
            check(ops.All(o=>o.Rng.Mode==ProfileOperationRegistry.RngShared&&o.Rng.Seed is null),game+"_Classic_OneSharedStream");
            check(d.Seed.Scheme==(game=="XY"?ProfileV2.XySeed:ProfileV2.LegacySeed)&&d.Seed.Policy==ProfileV2.PerRun&&d.Seed.Master is null,game+"_Classic_SeedScheme");
            check(d.Reproduction.Potential=="rules"&&ops.All(o=>o.Reproduction.Potential=="rules"),game+"_Classic_AtMostRulesWithoutSeed");
            check(d.Target.Family==game&&d.Target.Generation==Generation(game)&&d.Provenance.SourceFormat=="gt-v1"&&d.Provenance.SourceSha256==Sha(Bytes(Classic(game)))&&
                d.Name=="Receta "+game&&d.Provenance.SourceCreatedUtc=="2026-12-01T10:00:00.0000000Z"&&d.CreatedUtc=="2026-12-01T10:00:00Z",game+"_Classic_TargetAndProvenance");
            check(ops.All(o=>o.Requires.Contains("game:"+game.ToLowerInvariant()))&&ops.All(o=>ProfileV2.Status(o).Executable&&!ProfileV2.Status(o).Verified),game+"_Classic_RequirementsExecutableNotVerified");
            check(ops[2].Section=="manual.record"&&ops[3].Section=="manual.template-csv"&&ops[1].Section=="manual.personal-fields",game+"_Classic_Sections");
        }
    }

    private static void Seeds(Action<bool,string> check,Action<string,string,Action> code)
    {
        // xy-v1 against the historical Batch function itself (Gen6MintExecutionContract.SeedForRom), and frozen vectors of that behaviour.
        foreach(int seed in new[]{0,1,1234,int.MaxValue})
            foreach(int index in new[]{0,1,2,7,1000})
            {
                string json="{\"Game\":\"XY\",\"Actions\":[{\"Id\":\"rng.seed\",\"Parameters\":{\"value\":\""+seed+"\"}}]}";
                check(ProfileV2Legacy.RunSeed(new(ProfileV2.XySeed,ProfileV2.Fixed,seed.ToString()),index,-77)==Gen6MintExecutionContract.SeedForRom(json,index,-77),$"XyV1_MatchesHistoricalSeries_{seed}_{index}");
            }
        var frozen=new Dictionary<(int,int),int>{[(1234,0)]=1234,[(1234,1)]=506953355,[(1234,2)]=1013905476,[(1234,1000)]=145981306,[(int.MaxValue,1)]=506952120,[(0,1000)]=145980072};
        foreach(var ((seed,index),expected) in frozen)
            check(ProfileV2Legacy.RunSeed(new(ProfileV2.XySeed,ProfileV2.Fixed,seed.ToString()),index,0)==expected,$"XyV1_FrozenVector_{seed}_{index}");
        foreach(int generated in new[]{int.MinValue,-1,0,5,int.MaxValue})
        {
            check(ProfileV2Legacy.RunSeed(new(ProfileV2.XySeed,ProfileV2.PerRun),3,generated)==Gen6MintExecutionContract.SeedForRom("{\"Game\":\"XY\",\"Actions\":[]}",3,generated),"XyV1_PerRunLikeBatch_"+generated);
            // legacy-int32 keeps every Int32, negatives included: never folded to a positive value.
            check(ProfileV2Legacy.RunSeed(new(ProfileV2.LegacySeed,ProfileV2.PerRun),3,generated)==generated&&
                  Gen6MintExecutionContract.SeedForRom("{\"Game\":\"USUM\",\"Actions\":[]}",3,generated)==generated,"LegacyInt32_KeepsSign_"+generated);
        }
        check(ProfileV2Legacy.RunSeed(new(ProfileV2.XySeed,ProfileV2.PerRun),0,-1)>=0,"XyV1_PerRunNonNegative");

        // The seed of a recipe: rng.seed of X/Y is the fixed xy-v1 master; spelled as text or number, kept literally in the block.
        foreach(var (name,value,master) in new[]{("Text",(JsonNode)"1234","1234"),("Number",(JsonNode)1234,"1234"),("LeadingZeros",(JsonNode)"007","7"),("Max",(JsonNode)"2147483647","2147483647")})
        {
            var gt=Gt("XY",new JsonArray(Action("rng.seed",new JsonObject{["value"]=value}),Action("trainers.randomize")));
            var d=FromGt(gt).Document;
            check(d.Seed==new ProfileV2Seed(ProfileV2.XySeed,ProfileV2.Fixed,master)&&d.Reproduction.Potential=="seeded"&&
                Cfg(d.Operations[0])["actions"]![0]!["parameters"]!["value"]!.ToJsonString()==value.ToJsonString(),"XyV1_FixedFromRngSeed_"+name);
        }
        foreach(var (name,value) in new[]{("Negative",(JsonNode)"-5"),("NegativeNumber",(JsonNode)(-5)),("Signed",(JsonNode)"+5"),("Spaces",(JsonNode)" 5"),("TooBig",(JsonNode)"2147483648"),("Missing",(JsonNode)"")})
            code("seed-invalid","XyV1_InvalidRngSeedRefused_"+name,()=>FromGt(Gt("XY",new JsonArray(Action("rng.seed",new JsonObject{["value"]=value}),Action("trainers.randomize")))));
        // Outside a recipe of Game XY, Batch never used rng.seed: legacy-int32 per run, the action kept, a note given.
        var usum=FromGt(Gt("USUM",new JsonArray(Action("rng.seed",new JsonObject{["Seed"]=-1234}),Action("trainers.randomize"))));
        check(usum.Document.Seed==new ProfileV2Seed(ProfileV2.LegacySeed,ProfileV2.PerRun)&&Cfg(usum.Document.Operations[0])["actions"]![0]!["parameters"]!["Seed"]!.GetValue<int>()==-1234&&
            usum.Notes.Any(n=>n.Contains("rng.seed")),"LegacyInt32_RngSeedOutsideXyKeptNotUsed");
        var any=FromGt(Gt("ANY",new JsonArray(Action("rng.seed",new JsonObject{["value"]="5"}),Action("trainers.randomize")),family:"XY"),Options with {Family="XY"});
        check(any.Document.Seed.Scheme==ProfileV2.LegacySeed&&any.Document.Target.Family=="XY","LegacyInt32_AnyRecipeInXyIsNotTheXySeries");
        code("family-required","Family_AnyNeedsFamily",()=>FromGt(Gt("ANY",new JsonArray(Action("trainers.randomize")),family:"XY")));
        code("family-incompatible","Family_Mismatch",()=>FromGt(Classic("SM"),Options with {Family="USUM"}));
        // A per-operation editor seed recorded in a payload (negative) travels literally: the conversion never normalizes it.
        var negative=FromGt(Gt("USUM",new JsonArray(Action(ManualEditTemplate.ActionId)),new JsonArray(Editor("editor-action:1",-123456)))).Document;
        check(Cfg(negative.Operations[0])["operation"]!["Payload"]!["Options"]!["Seed"]!.GetValue<int>()==-123456,"LegacyInt32_NegativePayloadSeedKept");
    }

    private static void OperationsOnly(Action<bool,string> check,Action<string,string,Action> code)
    {
        foreach(var game in new[]{"XY","USUM"})
        {
            var r=FromGt(Gt(game,new JsonArray(Action(ManualEditTemplate.ActionId)),new JsonArray(Record("record:a"),Editor("editor-action:1",7)),new JsonArray(Personal(1,"HP","61"))));
            var ops=r.Document.Operations;
            check(ops.All(o=>o.Type!=ProfileOperationRegistry.LegacyBlock)&&ops.Length==3&&ops.All(o=>o.DependsOn is null),game+"_OperationsOnly_NoEmptyBlock");
            check(r.Document.Seed.Scheme==(game=="XY"?ProfileV2.XySeed:ProfileV2.LegacySeed)&&r.Notes.Any(n=>n.Contains("SavedUtc")),game+"_OperationsOnly_SeedAndNotes");
        }
        code("empty-recipe","Empty_NoActionsNoOperations",()=>FromGt(Gt("USUM",new JsonArray())));
        code("empty-recipe","Empty_OperationsNotSelected",()=>FromGt(Gt("USUM",new JsonArray(),new JsonArray(Record("record:a")))));
        code("legacy-settings-without-actions","OperationsOnly_SettingsWithoutActions",()=>FromGt(Gt("USUM",new JsonArray(Action(ManualEditTemplate.ActionId)),new JsonArray(Record("record:a")),
            rand:new JsonArray(new JsonObject{["Module"]="x"}))));
        // P1.7: NativeOnly is the mark of a complete native recipe (Preview 4 saved it on manual-only recipes): a boolean, nothing to lose.
        foreach(bool native in new[]{true,false})
        {
            var marked=FromGt(Gt("USUM",new JsonArray(Action(ManualEditTemplate.ActionId)),new JsonArray(Record("record:a")),app:new JsonObject{["NativeOnly"]=native}));
            check(marked.Document.Operations.Length==1&&marked.Notes.Any(n=>n.Contains("NativeOnly",StringComparison.Ordinal)),"OperationsOnly_NativeOnlyMarkAccepted_"+native);
        }
        code("legacy-settings-without-actions","OperationsOnly_NativeOnlyNotBooleanRefused",()=>FromGt(Gt("USUM",new JsonArray(Action(ManualEditTemplate.ActionId)),new JsonArray(Record("record:a")),
            app:new JsonObject{["NativeOnly"]=new JsonObject{["Trades"]=1}})));
        code("legacy-settings-without-actions","OperationsOnly_NativeNodeWithoutActions",()=>FromGt(Gt("USUM",new JsonArray(Action(ManualEditTemplate.ActionId)),new JsonArray(Record("record:a")),
            app:new JsonObject{["Trades"]=new JsonObject()})));
        // Operations the recipe does not select stay inert data of the block, never runnable operations.
        var inert=FromGt(Gt("USUM",new JsonArray(Action("trainers.randomize")),new JsonArray(Record("record:a"))));
        check(inert.Document.Operations.Length==1&&Cfg(inert.Document.Operations[0])["recipe"]!["ProgressiveApp"]!["ManualEdits"]!["Operations"] is JsonArray{Count:1}&&
            inert.Notes.Any(n=>n.Contains("inertes")),"Inert_UnselectedOperationsNotRunnable");
    }

    internal static JsonObject Ordered(bool withSeed=false)
    {
        var actions=new JsonArray(Action("trainers.randomize"),Action(ManualEditTemplate.ActionId),Action(RecipeSequence.Marker));
        if(withSeed)actions.Insert(0,Action("rng.seed",new JsonObject{["value"]="99"}));
        var steps=new JsonArray(
            new JsonObject{["Kind"]="operations",["Keys"]=new JsonArray("batch:1","template-csv:1")},
            new JsonObject{["Kind"]="actions"},
            new JsonObject{["Kind"]="operations",["Keys"]=new JsonArray("batch:2")},
            new JsonObject{["Kind"]="operations",["Keys"]=new JsonArray("template-csv:2","editor-action:1")});
        return Gt("XY",actions,new JsonArray(Batch("batch:1",Encoding.UTF8.GetBytes(Stats)),TemplateCsv("template-csv:1"),Record("record:base"),Batch("batch:2",Encoding.UTF8.GetBytes(Stats)),
            TemplateCsv("template-csv:2","Move,Power\n2,50\n"),Editor("editor-action:1",-9)),app:new JsonObject{[RecipeSequence.Node]=new JsonObject{["Version"]=1,["Steps"]=steps}});
    }

    private static void Sequences(Action<bool,string> check,Action<string,string,Action> code)
    {
        var d=FromGt(Ordered()).Document;var ops=d.Operations;
        string Key(ProfileV2Operation o)=>o.Type==ProfileOperationRegistry.LegacyBlock?"block":Cfg(o)["operation"]!["Key"]!.GetValue<string>();
        check(ops.Select(Key).SequenceEqual(["batch:1","template-csv:1","block","record:base","batch:2","template-csv:2","editor-action:1"]),"Sequence_EffectiveOrderKept");
        check(ops.Select(o=>Cfg(o)["step"]!.GetValue<int>()).SequenceEqual([0,0,1,1,2,3,3]),"Sequence_StepsKeepEachManualPhase");
        check(ops.Where(o=>o.Type==ProfileOperationRegistry.LegacyManual).Select(o=>Cfg(o)["phase"]!.GetValue<string>()).SequenceEqual(["sequence","sequence","base","sequence","sequence","sequence"])&&
            ops[3].DependsOn is [var b]&&b==ops[2].Id&&ops[0].DependsOn is null&&ops[4].DependsOn is null,"Sequence_PhasesBeforeInsideAfterBlock");
        check(!Cfg(ops[2])["actions"]!.AsArray().Any(a=>a!["id"]!.GetValue<string>()==RecipeSequence.Marker)&&Cfg(ops[2])["recipe"]!["ProgressiveApp"]![RecipeSequence.Node] is null,
            "Sequence_MarkerBecomesProfileOrder");
        check(ops.Count(o=>o.Type==ProfileOperationRegistry.LegacyManual&&Cfg(o)["operation"]!["Kind"]!.GetValue<string>()==HistoryOperationCapture.BatchKind)==2,"Sequence_RepeatedBatchNotDeduplicated");
        var broken=Ordered();broken["ProgressiveApp"]![RecipeSequence.Node]!["Steps"]![2]!["Keys"]![0]="batch:missing";
        code("sequence-invalid","Sequence_BrokenReference",()=>FromGt(broken));
        var repeated=Ordered();repeated["ProgressiveApp"]![RecipeSequence.Node]!["Steps"]![2]!["Keys"]![0]="batch:1";
        code("sequence-invalid","Sequence_RepeatedReference",()=>FromGt(repeated));
        var noMarker=Ordered();noMarker["Actions"]!.AsArray().RemoveAt(2);
        code("sequence-invalid","Sequence_MarkerMissing",()=>FromGt(noMarker));
        var markerOnly=Classic("USUM");markerOnly["Actions"]!.AsArray().Add(Action(RecipeSequence.Marker));
        code("sequence-invalid","Sequence_MarkerWithoutSequence",()=>FromGt(markerOnly));
        var version=Ordered();version["ProgressiveApp"]![RecipeSequence.Node]!["Version"]=2;
        code("sequence-invalid","Sequence_UnknownVersion",()=>FromGt(version));
        var step=Ordered();step["ProgressiveApp"]![RecipeSequence.Node]!["Steps"]!.AsArray().Add(new JsonObject{["Kind"]="actions"});
        code("sequence-invalid","Sequence_ActionsTwice",()=>FromGt(step));
        var unknown=Ordered();unknown["ProgressiveApp"]!["ManualEdits"]!["Operations"]!.AsArray().Add(new JsonObject{["Kind"]="future-kind",["Key"]="future:1",["Payload"]=new JsonObject()});
        code("recipe-invalid","Sequence_UnknownOperationKind",()=>FromGt(unknown));
        // rng.seed seeds the run even when the sequence has no step for the recipe's actions: that case is refused, not approximated.
        var seedOnly=Gt("USUM",new JsonArray(Action("rng.seed",new JsonObject{["value"]="1"}),Action(ManualEditTemplate.ActionId),Action(RecipeSequence.Marker)),new JsonArray(Record("record:a")),
            app:new JsonObject{[RecipeSequence.Node]=new JsonObject{["Version"]=1,["Steps"]=new JsonArray(new JsonObject{["Kind"]="operations",["Keys"]=new JsonArray("record:a")})}});
        code("sequence-unrepresentable","Sequence_SeedWithoutActionsStep",()=>FromGt(seedOnly));
        var fixedSeed=FromGt(Ordered(withSeed:true)).Document;
        check(fixedSeed.Seed==new ProfileV2Seed(ProfileV2.XySeed,ProfileV2.Fixed,"99")&&fixedSeed.Operations.All(o=>o.Reproduction.Potential=="seeded"),"Sequence_FixedXySeedIsSeeded");
    }

    private static JsonObject V1(JsonObject recipe,Action<JsonObject>? edit=null)
    {
        var root=new JsonObject
        {
            ["format"]=ShareableProfile.Format,["version"]=1,["name"]="Perfil compartido",["author"]="Autora",["description"]="Dos\nlíneas",["createdUtc"]="2026-11-30T09:00:00Z",
            ["generator"]=new JsonObject{["name"]="Definitive Randomizer",["version"]="1.1.0.3"},["target"]=new JsonObject{["platform"]="3ds",["game"]="USUM",["generation"]=7},
            ["sections"]=new JsonArray(
                new JsonObject{["id"]="actions/trainers",["kind"]="actions",["title"]="Entrenadores",["summary"]="",["requires"]=new JsonArray("game:usum")},
                new JsonObject{["id"]="manual/record",["kind"]="manual-operations",["title"]="",["summary"]="",["requires"]=new JsonArray("game:usum","capability:extra-check")},
                new JsonObject{["id"]="manual/template-csv",["kind"]="manual-operations",["title"]="",["summary"]="",["requires"]=new JsonArray("game:usum")},
                new JsonObject{["id"]="manual/personal-fields",["kind"]="manual-values",["title"]="",["summary"]="",["requires"]=new JsonArray("game:usum")}),
            ["dependencies"]=new JsonArray(),["omitted"]=new JsonArray(new JsonObject{["what"]="text",["count"]=2,["reason"]="Textos editados: incluyen texto del juego."}),
            ["coverage"]="partial",["recipe"]=recipe,["recipeSha256"]=Sha(Bytes(recipe)),
        };
        edit?.Invoke(root);
        return root;
    }
    private static JsonObject V1Recipe()=>Gt("USUM",new JsonArray(Action("trainers.randomize",new JsonObject{["Level"]=3}),Action(ManualEditTemplate.ActionId)),
        new JsonArray(Record("record:a",preventive:true),TemplateCsv("template-csv:1")),new JsonArray(Personal(4,"HP","90")));

    private static void ProfileV1(Action<bool,string> check,Action<string,string,Action> code)
    {
        var source=Bytes(V1(V1Recipe()));
        var r=ProfileV2Converter.FromProfileV1(source,Options);var d=r.Document;
        check(d.Name=="Perfil compartido"&&d.Author=="Autora"&&d.Description=="Dos\nlíneas"&&d.CreatedUtc=="2026-11-30T09:00:00Z"&&
            d.Provenance==new ProfileV2Provenance("profile-v1",Sha(source),null,"Definitive Randomizer 1.1.0.3","2026-11-30T09:00:00Z"),"ProfileV1_MetadataAndProvenance");
        check(d.Target.Family=="USUM"&&d.Operations.Select(o=>o.Type).SequenceEqual([ProfileOperationRegistry.LegacyBlock,ProfileOperationRegistry.LegacyValues,ProfileOperationRegistry.LegacyManual,ProfileOperationRegistry.LegacyManual]),
            "ProfileV1_RecipeConvertedLikeAGlobalTemplate");
        check(d.Operations[2].Requires.SequenceEqual(["game:usum","capability:extra-check"])&&d.Operations[3].Requires.SequenceEqual(["game:usum"]),"ProfileV1_SectionRequirementsKept");
        check(d.Coverage.Level=="partial"&&d.Coverage.Omitted.Any(o=>o.What=="text (2)"&&o.Reason.Contains("texto del juego")),"ProfileV1_OmissionsKept");
        check(d.Operations[2].Cro?.Mode==CroPreventiveIntegrity.Preventive&&d.Operations[3].Cro is null,"ProfileV1_CroMarkersKept");
        var partial=ProfileV2Converter.FromProfileV1(Bytes(V1(V1Recipe(),n=>n["omitted"]=new JsonArray())),Options).Document;
        check(partial.Coverage.Omitted.Any(o=>o.What=="profile-v1"),"ProfileV1_DeclaredPartialStaysPartial");
        var altered=V1(V1Recipe());altered["recipe"]!["Name"]="Otra";
        code("recipe-altered","ProfileV1_AlteredRecipeRefused",()=>ProfileV2Converter.FromProfileV1(Bytes(altered),Options));
        code("version-unsupported","ProfileV1_VersionTwoNotConvertedHere",()=>ProfileV2Converter.FromProfileV1(Bytes(V1(V1Recipe(),n=>n["version"]=2)),Options));
        code("profile-v1-invalid","ProfileV1_SectionsMustMatch",()=>ProfileV2Converter.FromProfileV1(Bytes(V1(V1Recipe(),n=>n["sections"]!.AsArray().RemoveAt(0))),Options));
        var foreign=V1Recipe();foreign["ProgressiveApp"]!["ManualEdits"]!["Operations"]!.AsArray().Add(new JsonObject{["Kind"]="resources",["Key"]="res:1",["Payload"]=new JsonObject{["Files"]=new JsonArray()}});
        code("profile-v1-invalid","ProfileV1_ForeignOperationRefusedByItsReader",()=>ProfileV2Converter.FromProfileV1(Bytes(V1(foreign,n=>((JsonArray)n["sections"]!).Add(new JsonObject{["id"]="manual/resources",["kind"]="manual-operations"}))),Options));
        code("format-unknown","ProfileV1_GlobalTemplateIsNotAProfile",()=>ProfileV2Converter.FromProfileV1(Bytes(V1Recipe()),Options));
        code("format-unknown","GlobalTemplate_ProfileIsNotAGlobalTemplate",()=>FromGt(V1(V1Recipe())));
        // Requirements Profile V2 cannot express are reported, never dropped.
        code("requires-unrepresentable","ProfileV1_RequirementWithoutRepresentation",()=>ProfileV2Converter.FromProfileV1(Bytes(V1(V1Recipe(),n=>n["sections"]![1]!["requires"]!.AsArray().Add("Raro:X"))),Options));
    }

    private static void Contents(Action<bool,string> check,Action<string,string,Action> code)
    {
        string text="Species,HP\n1,120\n";byte[] textBytes=Encoding.UTF8.GetBytes(text);
        JsonObject Asset(string name,string? content=null,byte[]? binary=null,string? sha=null)
        {
            var a=new JsonObject{["FileName"]=name,["Sha256"]=sha??Sha(binary??Encoding.UTF8.GetBytes(content??"")),["Role"]="pokemon-stats"};
            if(content is not null)a["Content"]=content;
            if(binary is not null)a["ContentBase64"]=Convert.ToBase64String(binary);
            return a;
        }
        JsonObject Recipe(JsonArray assets)=>Gt("USUM",new JsonArray(Action("personal.modify-all"),Action(ManualEditTemplate.ActionId)),
            new JsonArray(Batch("batch:1",textBytes),Batch("batch:2",Binary),TemplateCsv("template-csv:1",text)),assets:assets,
            app:new JsonObject{["MasterBatches"]=new JsonObject{["Personal"]=new JsonObject{["ActionId"]="personal.modify-all",["Settings"]=new JsonObject{["TemplatePath"]="stats.csv"},
                ["Template"]=new JsonObject{["FileName"]="stats.csv",["Sha256"]=Sha(text),["Csv"]=text}}}});
        var recipe=Recipe(new JsonArray(Asset("stats.csv",text),Asset("table.bin",binary:Binary),Asset("lista.txt",sha:new string('A',64))));
        var d=FromGt(recipe).Document;
        // Identical bytes are stored once (asset, Batch snapshot, Batch operation and template), operations never.
        check(d.Embedded.Count==2&&d.Embedded[Sha(textBytes)].Encoding is null&&d.Embedded[Sha(textBytes)].Text==text&&
            d.Embedded[Sha(Binary)].Encoding==ProfileV2.Base64&&d.Embedded[Sha(Binary)].Text==Convert.ToBase64String(Binary),"Contents_DeduplicatedBySha256");
        check(d.Operations.Count(o=>o.Type==ProfileOperationRegistry.LegacyManual)==3&&d.Operations[0].Embedded.SequenceEqual([Sha(textBytes),Sha(Binary)])&&
            d.Operations[1].Embedded.SequenceEqual([Sha(textBytes)])&&d.Operations[3].Embedded.SequenceEqual([Sha(textBytes)]),"Contents_EachOperationNamesItsContents");
        string json=JsonSerializer.Serialize(d,ProfileV2.Options);
        check(!json.Contains("1,120",StringComparison.Ordinal)||json.Split("1,120").Length==2,"Contents_NoContentLeftInConfigs");
        check(d.Operations[0].Coverage.Omitted.Single().What=="dependency:lista.txt"&&d.Coverage.Level=="partial","Contents_MissingDependencyStatedNotResolved");
        check(ProfileV2Legacy.ContentReference(Cfg(d.Operations[0])["assets"]![0]!["Content"] as JsonObject)==Sha(textBytes),"Contents_ReferenceReplacesTheField");
        code("content-altered","Contents_AlteredAssetRefused",()=>FromGt(Recipe(new JsonArray(Asset("stats.csv",text,sha:Sha("otro"))))));
        var badBase64=Recipe(new JsonArray(Asset("x.bin",binary:Binary)));badBase64["Assets"]![0]!["ContentBase64"]="%%%";
        code("content-invalid","Contents_InvalidBase64Refused",()=>FromGt(badBase64));
        // The reader checks every embedded content: altered, non-canonical or text disguised as Base64.
        JsonObject Doc()=>JsonNode.Parse(ProfileV2.Write(d))!.AsObject();
        var tampered=Doc();tampered["embedded"]![Sha(textBytes)]!["text"]="Species,HP\n1,121\n";
        code("document-altered","Contents_TamperedEmbeddedText",()=>ProfileV2.Read(Bytes(tampered)));
        var reseal=d with {Embedded=new(d.Embedded){[Sha(textBytes)]=new("text/csv",Convert.ToBase64String(textBytes),ProfileV2.Base64)}};
        code("embedded-invalid","Contents_TextStoredAsBase64Refused",()=>ProfileV2.Write(reseal));
        var unknown=d with {Embedded=new(d.Embedded){[Sha(Binary)]=new("text/plain",Convert.ToBase64String(Binary),"base32")}};
        code("embedded-invalid","Contents_UnknownEncodingRefused",()=>ProfileV2.Write(unknown));
        var raw=d with {Operations=d.Operations.Select((o,i)=>i==0?o with {Config=Edit(o.Config,c=>c["assets"]![1]!["ContentBase64"]=Convert.ToBase64String(Binary))}:o).ToArray()};
        code("not-portable","Contents_RawBase64InConfigRefused",()=>ProfileV2.Write(raw));
        var dangling=d with {Operations=d.Operations.Select((o,i)=>i==0?o with {Embedded=[Sha(textBytes)]}:o).ToArray()};
        code("embedded-missing","Contents_ReferenceNotDeclared",()=>ProfileV2.Write(dangling));
        // P1.7: an asset without content found by the caller (next to the imported file) with the same SHA-256 is incorporated; the identities
        // keep coming from the source bytes, and a file with other bytes, a path or no SHA-256 is never used.
        string lista="a\nb\n";
        var requested=new List<string>();
        byte[]? Finder(string name,string sha){requested.Add(name);return name=="lista.txt"?Encoding.UTF8.GetBytes(lista):name=="otro.txt"?Encoding.UTF8.GetBytes("distinto"):null;}
        var withFolder=Recipe(new JsonArray(Asset("stats.csv",text),Asset("lista.txt",sha:Sha(lista)),Asset("otro.txt",sha:new string('B',64)),Asset("falta.txt",sha:new string('C',64))));
        var bare=FromGt(withFolder);
        var found=FromGt(withFolder,Options with {Asset=Finder});
        check(found.Document.Id==bare.Document.Id&&found.Document.Operations.Select(o=>o.Id).SequenceEqual(bare.Document.Operations.Select(o=>o.Id))&&
              found.Document.Provenance.SourceSha256==bare.Document.Provenance.SourceSha256,"Contents_FolderAssetKeepsIdentities");
        check(found.Document.Embedded.ContainsKey(Sha(lista))&&found.Document.Operations[0].Coverage.Omitted.Select(o=>o.What).SequenceEqual(["dependency:otro.txt","dependency:falta.txt"])&&
              bare.Document.Operations[0].Coverage.Omitted.Length==3&&found.Notes.Count(n=>n.Contains("lista.txt",StringComparison.Ordinal))==1,"Contents_FolderAssetIncorporatedOnlyWithItsSha256");
        check(!requested.Contains("stats.csv"),"Contents_FolderNotAskedForEmbeddedAssets");
        // 4 MiB: a recipe whose content does not fit is refused with its largest parts; nothing is dropped.
        string big=new('x',4*1024*1024);
        code("too-large","Contents_FourMiBLimit",()=>FromGt(Recipe(new JsonArray(Asset("big.txt",big)))));
    }
    private static JsonObject Edit(JsonObject config,Action<JsonObject> edit){var copy=(JsonObject)config.DeepClone();edit(copy);return copy;}

    private static void Cro(Action<bool,string> check,Action<string,string,Action> code)
    {
        var d=FromGt(Classic("USUM")).Document;
        check(d.Operations[2].Cro==new ProfileV2CroIntegrity(ProfileV2.CroScheme,CroPreventiveIntegrity.Preventive)&&
            Cfg(d.Operations[2])["operation"]!["Payload"]![CroPreventiveIntegrity.Key]!.GetValue<string>()=="preventive","Cro_PreventiveMarkerKeptWhereRecorded");
        check(d.Operations[5].Cro is null&&Cfg(d.Operations[5])["operation"]!["Payload"]![CroPreventiveIntegrity.Key] is null&&d.Operations[0].Cro is null,"Cro_NoMarkerStaysLegacy");
        var unknown=Gt("USUM",new JsonArray(Action(ManualEditTemplate.ActionId)),new JsonArray(new JsonObject{["Kind"]="typechart",["Key"]="typechart:1",["Payload"]=new JsonObject{[CroPreventiveIntegrity.Key]="repair"}}));
        code("cro-invalid","Cro_UnknownMarkerRefused",()=>FromGt(unknown));
        code("cro-invalid","Cro_ModeMustMatchMarker",()=>ProfileV2.Write(d with {Operations=d.Operations.Select((o,i)=>i==2?o with {Cro=null}:o).ToArray()}));
        code("cro-invalid","Cro_NoSilentUpgrade",()=>ProfileV2.Write(d with {Operations=d.Operations.Select((o,i)=>i==5?o with {Cro=new(ProfileV2.CroScheme,CroPreventiveIntegrity.Preventive)}:o).ToArray()}));
        check(ProfileV2.Read(ProfileV2.Write(d with {Operations=d.Operations.Select((o,i)=>i==5?o with {Cro=new(ProfileV2.CroScheme,CroPreventiveIntegrity.Legacy)}:o).ToArray()})).Operations[5].Cro?.Mode=="legacy",
            "Cro_ExplicitLegacyAccepted");
        code("cro-invalid","Cro_PreventiveBlockNotInGlobalTemplate",()=>ProfileV2.Write(d with {Operations=d.Operations.Select((o,i)=>i==0?o with {Cro=new(ProfileV2.CroScheme,CroPreventiveIntegrity.Preventive)}:o).ToArray()}));
    }

    private static void Coverage(Action<bool,string> check)
    {
        var gt=Classic("USUM");
        gt["ProgressiveApp"]!["HistoryCoverage"]=new JsonObject{["Version"]=1,["Notes"]=new JsonArray("Restauración de mapa: no se incluyó.")};
        gt["ProgressiveApp"]!["ManualEdits"]!["Operations"]!.AsArray().Add(new JsonObject{["Kind"]="resources",["Key"]="res:1",["Payload"]=new JsonObject{["Files"]=new JsonArray()}});
        gt["ProgressiveApp"]!["ManualEdits"]!["Entries"]!.AsArray().Add(new JsonObject{["Kind"]="gametext",["Entry"]=1,["Field"]="Línea 0",["Before"]="a",["After"]="b",["Language"]=2});
        gt["ProgressiveApp"]!["Profile"]=new JsonObject{["Name"]="x"};
        var r=FromGt(gt);var d=r.Document;
        check(d.Coverage.Level=="partial"&&d.Coverage.Omitted.Any(o=>o.What=="historial (1)")&&d.Coverage.Omitted.Any(o=>o.What=="resources (1)")&&d.Coverage.Omitted.Any(o=>o.What=="text (1)"),
            "Coverage_HistoricalAndNewOmissionsExplicit");
        check(!d.Operations.Any(o=>Cfg(o)["operation"]?["Kind"]?.GetValue<string>()=="resources")&&d.Operations.Single(o=>o.Type==ProfileOperationRegistry.LegacyValues).Config["entries"]!.AsArray().Count==1,
            "Coverage_NotPortableContentNeverCarried");
        check(r.Notes.Any(n=>n.Contains("ProgressiveApp.Profile")),"Coverage_DroppedProvenanceStated");
        check(d.Operations.All(o=>o.Reproduction.Potential!="exact")&&d.Verifications.Length==0,"Coverage_NeverExactFromAConversion");
    }

    internal static string[] Plan(string json)
    {
        // What runs, in order: steps of the sequence (or the classic single step) with their operations and the recipe's actions.
        var root=JsonNode.Parse(json)!.AsObject();
        var ops=(root["ProgressiveApp"]?["ManualEdits"]?["Operations"] as JsonArray??[]).ToDictionary(o=>o!["Key"]!.GetValue<string>(),o=>Canon(o));
        var actions=root["Actions"]!.AsArray().Select(a=>a!["Id"]!.GetValue<string>()+"="+Canon(a["Parameters"])).Where(a=>!a.StartsWith(RecipeSequence.Marker,StringComparison.Ordinal)).Order(StringComparer.Ordinal);
        var steps=root["ProgressiveApp"]?[RecipeSequence.Node]?["Steps"] as JsonArray??[new JsonObject{["Kind"]="actions"}];
        var listed=steps.Where(s=>s!["Kind"]!.GetValue<string>()=="operations").SelectMany(s=>s!["Keys"]!.AsArray().Select(k=>k!.GetValue<string>())).ToHashSet();
        return steps.Select(s=>s!["Kind"]!.GetValue<string>()=="operations"?"ops:"+string.Join(",",s["Keys"]!.AsArray().Select(k=>ops[k!.GetValue<string>()])):
            "actions:"+string.Join(",",actions)+"|"+string.Join(",",ops.Where(o=>!listed.Contains(o.Key)).Select(o=>o.Value))).ToArray();
    }
    private static string Semantic(ProfileV2Operation o)=>o.Type+"|"+o.Rng.Mode+"|"+o.Cro?.Mode+"|"+o.Section+"|"+string.Join(",",o.Requires)+"|"+string.Join(",",o.Embedded)+"|"+Canon(o.Config)+"|"+(o.DependsOn is null?"":"block");

    private static void Export(Action<bool,string> check,Action<string,string,Action> code)
    {
        foreach(var game in new[]{"XY","ORAS","SM","USUM"})
        {
            var source=Classic(game);var d=FromGt(source).Document;
            string json=ProfileV2Converter.ToGlobalTemplate(d);
            var expected=JsonNode.Parse(GlobalTemplateDocument.Parse(source.ToJsonString(),game,Generation(game)).ToJson())!;
            check(Canon(JsonNode.Parse(json))==Canon(expected),game+"_Export_ClassicIsTheSameRecipe");
            var again=FromGt(JsonNode.Parse(json)!).Document;
            check(again.Operations.Select(Semantic).SequenceEqual(d.Operations.Select(Semantic))&&again.Seed==d.Seed&&again.Embedded.Keys.Order().SequenceEqual(d.Embedded.Keys.Order()),
                game+"_Export_RoundTripKeepsSemantics");
        }
        foreach(var (name,source) in new[]{("Ordered",Ordered()),("OrderedFixedSeed",Ordered(withSeed:true)),
            ("OperationsOnly",Gt("USUM",new JsonArray(Action(ManualEditTemplate.ActionId)),new JsonArray(Record("record:a"),Editor("editor-action:1",3)),new JsonArray(Personal(1,"HP","61"))))})
        {
            var d=FromGt(source).Document;string json=ProfileV2Converter.ToGlobalTemplate(d);
            check(Plan(json).SequenceEqual(Plan(source.ToJsonString())),name+"_Export_SameExecutionPlan");
            var again=FromGt(JsonNode.Parse(json)!).Document;
            check(again.Operations.Select(Semantic).SequenceEqual(d.Operations.Select(Semantic))&&again.Seed==d.Seed,name+"_Export_RoundTripKeepsSemantics");
        }
        var contents=FromGt(Gt("USUM",new JsonArray(Action("personal.modify-all"),Action(ManualEditTemplate.ActionId)),new JsonArray(Batch("batch:1",Binary)),
            assets:new JsonArray(new JsonObject{["FileName"]="a.bin",["Sha256"]=Sha(Binary),["ContentBase64"]=Convert.ToBase64String(Binary)}))).Document;
        var exported=JsonNode.Parse(ProfileV2Converter.ToGlobalTemplate(contents))!;
        check(exported["Assets"]![0]!["ContentBase64"]!.GetValue<string>()==Convert.ToBase64String(Binary)&&
            exported["ProgressiveApp"]!["ManualEdits"]!["Operations"]![0]!["Payload"]!["Template"]!["CsvBase64"]!.GetValue<string>()==Convert.ToBase64String(Binary),"Export_ContentsRestoredWithTheirBytes");
        // Not representable: refused with the reason, never degraded.
        code("export-not-representable","Export_DrSeedProfileRefused",()=>ProfileV2Converter.ToGlobalTemplate(ProfileV2.Read(ProfileV2.Write(ProfileV2Checks.Sample()))));
        var v1=ProfileV2Converter.FromProfileV1(Bytes(V1(V1Recipe())),Options).Document;
        code("export-not-representable","Export_RequirementWithoutGlobalTemplateFormRefused",()=>ProfileV2Converter.ToGlobalTemplate(v1));
        var text=FromGt(Gt("USUM",new JsonArray(Action("personal.modify-all"),Action(ManualEditTemplate.ActionId)),new JsonArray(TemplateCsv("template-csv:1"))))
            .Document;
        var swapped=text with {Embedded=new(){[Sha(Csv)]=text.Embedded[Sha(Csv)]}};
        check(ProfileV2Converter.ToGlobalTemplate(swapped).Contains("1,40",StringComparison.Ordinal),"Export_TextContentRestoredAsText");
    }

    private static ProfileV2Document With(ProfileV2Document d,int index,Func<ProfileV2Operation,ProfileV2Operation> edit)=>
        d with {Operations=d.Operations.Select((o,i)=>i==index?edit(o):o).ToArray()};

    /// <summary>Precisions of the coordinator's review (P1.4-B).</summary>
    private static void Review(Action<bool,string> check,Action<string,string,Action> code)
    {
        // 1. Content references at any depth of the block (action parameters, RandSettings) are restored with their bytes.
        var deep=Gt("USUM",new JsonArray(Action("trainers.randomize",new JsonObject{["Level"]=4,["Template"]=new JsonObject{["TemplateCSV"]=Csv}}),Action("moves.randomize")),
            rand:new JsonArray(new JsonObject{["Module"]="Moves",["Values"]=new JsonObject{["CsvBase64"]=Convert.ToBase64String(Binary)}}));
        var deepDoc=FromGt(deep).Document;var block=Cfg(deepDoc.Operations[0]);
        check(block["actions"]![0]!["parameters"]!["Template"]!["TemplateCSV"]![ProfileV2Legacy.ReferenceKey]!.GetValue<string>()==Sha(Csv)&&
            block["randSettings"]![0]!["Values"]!["CsvBase64"]![ProfileV2Legacy.ReferenceKey]!.GetValue<string>()==Sha(Binary)&&
            deepDoc.Operations[0].Embedded.Order().SequenceEqual(new[]{Sha(Csv),Sha(Binary)}.Order()),"Review_ReferencesInParametersAndRandSettings");
        string deepJson=ProfileV2Converter.ToGlobalTemplate(deepDoc);
        check(Canon(JsonNode.Parse(deepJson))==Canon(JsonNode.Parse(GlobalTemplateDocument.Parse(deep.ToJsonString(),"USUM",7).ToJson()))&&
            !deepJson.Contains(ProfileV2Legacy.ReferenceKey,StringComparison.Ordinal),"Review_Export_ParametersAndRandSettingsRestored");
        var classic=FromGt(Classic("USUM")).Document;
        string csvSha=Sha(Csv);
        ProfileV2Document Referencing(int index,Action<JsonObject> place)=>With(classic,index,o=>o with {Config=Edit(o.Config,place),Embedded=o.Embedded.Append(csvSha).Distinct().ToArray()});
        var reference=new JsonObject{[ProfileV2Legacy.ReferenceKey]=csvSha};
        code("config-invalid","Review_ValuesNeverCarryContents",()=>ProfileV2.Write(Referencing(1,c=>c["entries"]![0]!["Content"]=reference.DeepClone())));
        code("config-invalid","Review_ReferenceOutsideContentFieldRefused",()=>ProfileV2.Write(Referencing(0,c=>c["actions"]![0]!["parameters"]!["Other"]=reference.DeepClone())));
        code("config-invalid","Review_ReferenceInArrayRefused",()=>ProfileV2.Write(Referencing(0,c=>c["randSettings"]!.AsArray().Add(reference.DeepClone()))));
        check(ProfileV2.Read(ProfileV2.Write(Referencing(0,c=>c["actions"]![0]!["parameters"]!["Csv"]=reference.DeepClone()))) is var placed&&
            !ProfileV2Converter.ToGlobalTemplate(placed).Contains(ProfileV2Legacy.ReferenceKey,StringComparison.Ordinal),"Review_Export_NoInternalReferenceLeft");

        // 2. Strict representability.
        code("export-not-representable","Review_Export_GameSubsetRefused",()=>ProfileV2Converter.ToGlobalTemplate(ProfileV2.Read(ProfileV2.Write(classic with {Target=classic.Target with {Games=["UM"]}}))));
        code("export-not-representable","Review_Export_MintRequirementNotEnforcedRefused",
            ()=>ProfileV2Converter.ToGlobalTemplate(ProfileV2.Read(ProfileV2.Write(With(classic,0,o=>o with {Requires=o.Requires.Append("patch:nature-mints").ToArray()})))));
        var mints=Classic("USUM");mints["ProgressiveApp"]!["Gen7MintItems"]!["Include"]=true;
        var mintDoc=FromGt(mints).Document;
        check(mintDoc.Operations[0].Requires.Contains("patch:nature-mints")&&
            Canon(JsonNode.Parse(ProfileV2Converter.ToGlobalTemplate(mintDoc)))==Canon(JsonNode.Parse(GlobalTemplateDocument.Parse(mints.ToJsonString(),"USUM",7).ToJson())),"Review_Export_EnforcedMintRequirementKept");
        code("export-not-representable","Review_Export_EnforcedRequirementDroppedRefused",
            ()=>ProfileV2Converter.ToGlobalTemplate(ProfileV2.Read(ProfileV2.Write(With(mintDoc,0,o=>o with {Requires=o.Requires.Where(r=>r!="patch:nature-mints").ToArray()})))));
        code("export-not-representable","Review_Export_DocumentOmissionRefused",
            ()=>ProfileV2Converter.ToGlobalTemplate(ProfileV2.Read(ProfileV2.Write(classic with {Coverage=new("partial",[new("mapas","no incluidos")])}))));
        var gt=Classic("USUM");
        gt["ProgressiveApp"]!["ManualEdits"]!["Operations"]!.AsArray().Add(new JsonObject{["Kind"]="resources",["Key"]="res:1",["Payload"]=new JsonObject{["Files"]=new JsonArray()}});
        code("export-not-representable","Review_Export_PortabilityOmissionRefused",()=>ProfileV2Converter.ToGlobalTemplate(FromGt(gt).Document));
        var history=Classic("USUM");history["ProgressiveApp"]!["HistoryCoverage"]=new JsonObject{["Version"]=1,["Notes"]=new JsonArray("Restauración de mapa: no se incluyó.")};
        var historyDoc=FromGt(history).Document;
        check(historyDoc.Coverage.Level=="partial"&&JsonNode.Parse(ProfileV2Converter.ToGlobalTemplate(historyDoc))!["ProgressiveApp"]!["HistoryCoverage"]!["Notes"]!.AsArray().Count==1,
            "Review_Export_HistoricalCoverageKeptInTheRecipe");
        var dependency=FromGt(Gt("USUM",new JsonArray(Action("personal.modify-all")),assets:new JsonArray(new JsonObject{["FileName"]="stats.csv",["Sha256"]=Sha(Csv)}))).Document;
        check(dependency.Operations[0].Coverage.Omitted.Any(o=>o.What=="dependency:stats.csv")&&
            JsonNode.Parse(ProfileV2Converter.ToGlobalTemplate(dependency))!["Assets"]![0]!["FileName"]!.GetValue<string>()=="stats.csv","Review_Export_DependencyKeptInTheRecipe");
        code("legacy-order","Review_ValuesBeforeTheirPhaseOperations",()=>ProfileV2.Write(classic with {Operations=[classic.Operations[0],classic.Operations[2],classic.Operations[1],..classic.Operations[3..]]}));
        var order=JsonNode.Parse(ProfileV2Converter.ToGlobalTemplate(classic))!["ProgressiveApp"]!["ManualEdits"]!;
        check(order["Operations"]!.AsArray().Select(o=>o!["Key"]!.GetValue<string>()).SequenceEqual(["record:a","template-csv:1","template-csv:2","record:b"])&&
            order["Entries"]!.AsArray().Count==1,"Review_Export_EffectiveOrderKept");

        // 3. Seeds and provenance. Game ANY is legacy-int32 even in an X/Y project, and never becomes xy-v1 by losing its frame:
        // the engine refuses manual edits in an ANY recipe, so a manual-only ANY recipe is refused as it is, and a blockless X/Y profile is xy-v1.
        var anyBlock=Gt("ANY",new JsonArray(Action("trainers.randomize")),family:"XY");anyBlock["Generation"]=6;
        var anyDoc=FromGt(anyBlock,Options with {Family="XY"}).Document;
        check(anyDoc.Seed==new ProfileV2Seed(ProfileV2.LegacySeed,ProfileV2.PerRun)&&Cfg(anyDoc.Operations[0])["recipe"]!["Game"]!.GetValue<string>()=="ANY"&&
            JsonNode.Parse(ProfileV2Converter.ToGlobalTemplate(anyDoc))!["Game"]!.GetValue<string>()=="ANY","Review_AnyInXyStaysLegacyInt32");
        code("recipe-invalid","Review_AnyManualOnlyRefusedAsTheEngineDoes",()=>FromGt(Gt("ANY",new JsonArray(Action(ManualEditTemplate.ActionId)),new JsonArray(Record("record:a")),family:"XY"),Options with {Family="XY"}));
        var xyOnly=FromGt(Gt("XY",new JsonArray(Action(ManualEditTemplate.ActionId)),new JsonArray(Record("record:a")))).Document;
        check(xyOnly.Seed==new ProfileV2Seed(ProfileV2.XySeed,ProfileV2.PerRun)&&JsonNode.Parse(ProfileV2Converter.ToGlobalTemplate(xyOnly))!["Game"]!.GetValue<string>()=="XY",
            "Review_XyWithoutBlockStaysXy");
        code("seed-invalid","Review_XyWithoutBlockNeverLegacyInt32",()=>ProfileV2.Write(xyOnly with {Seed=new(ProfileV2.LegacySeed,ProfileV2.PerRun)}));
        // Determinism covers the bytes and the options: the operations do not depend on the clock, the document does.
        var later=FromGt(Classic("USUM"),Options with {UtcNow=Now.AddDays(1)}).Document;
        check(later.Integrity.OperationsSha256==classic.Integrity.OperationsSha256&&later.ModifiedUtc!=classic.ModifiedUtc&&
            later.Integrity.DocumentSha256!=classic.Integrity.DocumentSha256&&FromGt(Classic("USUM")).Document.Integrity==classic.Integrity,"Review_DeterminismDependsOnOptions");
    }

    private static void LegacyRules(Action<bool,string> check,Action<string,string,Action> code)
    {
        var d=FromGt(Ordered(withSeed:true)).Document;var ops=d.Operations;
        ProfileV2Document With(params ProfileV2Operation[] list)=>d with {Operations=list};
        code("order-incompatible","Legacy_ManualPhaseBeforeBlock",()=>ProfileV2.Write(With(ops[0],ops[1],ops[3],ops[2],ops[4],ops[5],ops[6])));
        code("legacy-order","Legacy_StepGoesBack",()=>ProfileV2.Write(With(ops[0],ops[1],ops[2],ops[3],ops[5],ops[4],ops[6]) with {Operations=[ops[0],ops[1],ops[2],ops[3],ops[5] with {Config=Edit(ops[5].Config,c=>c["step"]=2)},ops[4] with {Config=Edit(ops[4].Config,c=>c["step"]=1)},ops[6]]}));
        var second=ops[2] with {Id=ops[2].Id.Replace(ops[2].Id[..8],"00000000",StringComparison.Ordinal)};
        code("legacy-invalid","Legacy_OneBlock",()=>ProfileV2.Write(With(ops[0],ops[1],ops[2],second,ops[3],ops[4],ops[5],ops[6])));
        var foreign=new ProfileV2Operation(ops[0].Id.Replace(ops[0].Id[..8],"11111111",StringComparison.Ordinal),"machines.compatibility","machines.compatibility@1","Otra",new JsonObject(),new("none"),[],["game:xy"],[],[],[],
            new("complete",[]),new("exact"),"");
        code("legacy-mixed","Legacy_NoMixedOperations",()=>ProfileV2.Write(With([..ops,foreign])));
        code("seed-invalid","Legacy_XyRecipeKeepsXySeries",()=>ProfileV2.Write(d with {Seed=new(ProfileV2.LegacySeed,ProfileV2.PerRun)}));
        code("seed-invalid","Legacy_FixedSeedIsTheRngSeed",()=>ProfileV2.Write(d with {Seed=new(ProfileV2.XySeed,ProfileV2.Fixed,"100")}));
        code("seed-invalid","Legacy_PerRunWithRngSeed",()=>ProfileV2.Write(d with {Seed=new(ProfileV2.XySeed,ProfileV2.PerRun)}));
        var dupKey=ops[4] with {Config=Edit(ops[4].Config,c=>c["operation"]!["Key"]="batch:1")};
        code("operation-duplicate","Legacy_KeysUnique",()=>ProfileV2.Write(With(ops[0],ops[1],ops[2],ops[3],dupKey,ops[5],ops[6])));
        var withAfter=ops[4] with {After=[ops[2].Id]};
        code("legacy-invalid","Legacy_OnlyBlockDependency",()=>ProfileV2.Write(With(ops[0],ops[1],ops[2],ops[3],withAfter,ops[5],ops[6])));
        var block=ops[2];
        code("config-invalid","Block_OnlyManualPhaseIsEmpty",()=>ProfileV2.Write(With(ops[0],ops[1],block with {Config=Edit(block.Config,c=>c["actions"]=new JsonArray(new JsonObject{["id"]=ManualEditTemplate.ActionId,["parameters"]=new JsonObject()}))},ops[3],ops[4],ops[5],ops[6])));
        code("config-invalid","Block_MarkerIsNotAnAction",()=>ProfileV2.Write(With(ops[0],ops[1],block with {Config=Edit(block.Config,c=>c["actions"]!.AsArray().Add(new JsonObject{["id"]=RecipeSequence.Marker,["parameters"]=new JsonObject()}))},ops[3],ops[4],ops[5],ops[6])));
        code("config-invalid","Block_P14aShapeRefused",()=>ProfileV2.Write(With(ops[0],ops[1],block with {Config=Edit(block.Config,c=>c["actions"]=new JsonArray("trainers.randomize"))},ops[3],ops[4],ops[5],ops[6])));
        code("config-invalid","Block_RecipeDoesNotRepeatActions",()=>ProfileV2.Write(With(ops[0],ops[1],block with {Config=Edit(block.Config,c=>c["recipe"]!["Actions"]=new JsonArray())},ops[3],ops[4],ops[5],ops[6])));
        code("config-invalid","Manual_UnknownPhase",()=>ProfileV2.Write(With(ops[0] with {Config=Edit(ops[0].Config,c=>c["phase"]="later")},ops[1],ops[2],ops[3],ops[4],ops[5],ops[6])));
        var sample=ProfileV2Checks.Sample();
        code("rng-invalid","Legacy_SharedNeedsLegacySeed",()=>ProfileV2.Write(sample with {Operations=sample.Operations.Select((o,i)=>i==5?o with {Rng=new(ProfileOperationRegistry.RngShared)}:o).ToArray()}));
        code("legacy-invalid","Legacy_StepOnlyInLegacyStream",()=>ProfileV2.Write(sample with {Operations=sample.Operations.Select((o,i)=>i==5?o with {Config=Edit(o.Config,c=>c["step"]=0)}:o).ToArray()}));
        code("rng-invalid","Legacy_SharedHasNoOwnSeed",()=>ProfileV2.Write(With(ops[0] with {Rng=new(ProfileOperationRegistry.RngShared,RngContext.Legacy(1,RngContext.GlobalUtilRand).Describe())},ops[1],ops[2],ops[3],ops[4],ops[5],ops[6])));
        bool threw=false;try{ProfileV2.Resolve(d,ops[0]);}catch(InvalidOperationException){threw=true;}
        check(threw,"Legacy_SharedOperationHasNoIndependentGenerator");
        check(ProfileOperationRegistry.Default.Find(ProfileOperationRegistry.LegacyManual) is {MaxPotential:"seeded",Executable:true}&&
              ProfileOperationRegistry.Default.Find(ProfileOperationRegistry.LegacyValues) is {MaxPotential:"seeded",Executable:true},"Legacy_TypesRegisteredWithExecutor");
    }

    private static void Documents(Action<bool,string> check,Action<string,string,Action> code)
    {
        var source=Bytes(Ordered(withSeed:true));
        var a=ProfileV2Converter.FromGlobalTemplate(source,Options).Document;var b=ProfileV2Converter.FromGlobalTemplate(source,Options).Document;
        check(ProfileV2.Write(a).AsSpan().SequenceEqual(ProfileV2.Write(b)),"Document_ConversionIsDeterministic");
        var other=ProfileV2Converter.FromGlobalTemplate(Bytes(Classic("XY")),Options).Document;
        check(other.Id!=a.Id&&other.Operations.Select(o=>o.Id).Intersect(a.Operations.Select(o=>o.Id)).Count()==0,"Document_IdentitiesDependOnTheSource");
        var read=ProfileV2.Read(ProfileV2.Write(a));
        check(ProfileV2.Write(read).AsSpan().SequenceEqual(ProfileV2.Write(a))&&read.Integrity==a.Integrity,"Document_WriteReadRoundTrip");
        var copy=ProfileV2.Duplicate(read,Guid.Parse("5f0c2a1e-0000-4000-8000-000000000001"),"Copia",Now);
        check(copy.Operations.Select(o=>o.Id).SequenceEqual(read.Operations.Select(o=>o.Id))&&copy.Seed==read.Seed&&copy.Integrity.OperationsSha256==read.Integrity.OperationsSha256,"Document_DuplicateKeepsTheStream");
        check(ProfileV2.Write(a).Length<=ProfileV2.MaxBytes&&read.Embedded.Keys.All(k=>read.Operations.Any(o=>o.Embedded.Contains(k))),"Document_PortableAndWithinLimit");
        var tampered=JsonNode.Parse(ProfileV2.Write(a))!.AsObject();tampered["operations"]![3]!["config"]!["operation"]!["Payload"]!["Values"]!["Level"]=99;
        code("fingerprint-altered","Document_TamperedOperationRefused",()=>ProfileV2.Read(Bytes(tampered)));
        var local=Classic("USUM");local["Actions"]![0]!["Parameters"]!["TemplatePath"]="C:\\Users\\alguien\\stats.csv";
        code("not-portable","Document_LocalPathRefused",()=>FromGt(local));
        var dup=Encoding.UTF8.GetString(Bytes(Classic("USUM"))).Replace("\"Version\":1,","\"Version\":1,\"Version\":1,",StringComparison.Ordinal);
        code("duplicate-property","Document_DuplicatePropertyIsAmbiguous",()=>ProfileV2Converter.FromGlobalTemplate(Encoding.UTF8.GetBytes(dup),Options));
        code("json-invalid","Document_NotJson",()=>ProfileV2Converter.FromGlobalTemplate(Encoding.UTF8.GetBytes("{"),Options));
        var bom=new byte[]{0xEF,0xBB,0xBF}.Concat(Bytes(Classic("SM"))).ToArray();
        check(ProfileV2Converter.FromGlobalTemplate(bom,Options).Document.Operations.Length==6,"Document_BomAccepted");
        code("name-invalid","Document_InvalidNameNeedsAnother",()=>FromGt(Edit(Classic("SM"),r=>r["Name"]=new string('n',121))));
        check(FromGt(Edit(Classic("SM"),r=>r["Name"]=new string('n',121)),Options with {Name="Corto"}).Document.Name=="Corto","Document_NameOverride");
    }

    /// <summary>The conversion never reads the files a recipe names nor writes anywhere: an asset on disk with the same name is not embedded.</summary>
    private static void Independence(Action<bool,string> check)
    {
        string folder=Path.Combine(Path.GetTempPath(),"dr-p14b-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        string previous=Environment.CurrentDirectory;
        try
        {
            File.WriteAllText(Path.Combine(folder,"stats.csv"),Stats);File.WriteAllText(Path.Combine(folder,"recipe.json"),"{}");
            var before=Directory.GetFiles(folder,"*",SearchOption.AllDirectories).Select(f=>f+"|"+Sha(File.ReadAllBytes(f))+"|"+File.GetLastWriteTimeUtc(f).Ticks).Order().ToArray();
            Environment.CurrentDirectory=folder;
            var gt=Gt("USUM",new JsonArray(Action("personal.modify-all")),assets:new JsonArray(new JsonObject{["FileName"]="stats.csv",["Sha256"]=Sha(Stats)}));
            var d=FromGt(gt).Document;
            check(d.Embedded.Count==0&&d.Operations[0].Coverage.Omitted.Single().What=="dependency:stats.csv","Independence_LocalFileNeverRead");
            _=ProfileV2Converter.ToGlobalTemplate(d);
            var after=Directory.GetFiles(folder,"*",SearchOption.AllDirectories).Select(f=>f+"|"+Sha(File.ReadAllBytes(f))+"|"+File.GetLastWriteTimeUtc(f).Ticks).Order().ToArray();
            check(before.SequenceEqual(after),"Independence_NothingWritten");
        }
        finally{Environment.CurrentDirectory=previous;Directory.Delete(folder,true);}
    }
}
