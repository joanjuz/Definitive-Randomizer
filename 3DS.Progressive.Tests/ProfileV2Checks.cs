using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Services;

/// <summary>Synthetic checks of the Profile V2 infrastructure (P1.4-A): model, strict reader and writer, integrity, registry. No ROM, no project.</summary>
internal static class ProfileV2Checks
{
    private const string Csv="Move,Power\n1,40\n";
    private static readonly string CsvSha=ProfileV2.ContentSha256(Csv);
    private static readonly string Hash64=new('A',64);
    private static string G(int n)=>new Guid(n,0x0BCD,0x0F01,[0xAA,0xEE,0,0,0,0,0,1]).ToString("D");

    private static ProfileV2Operation Op(int n,string type,string mode,string potential,JsonObject? config=null,HistoryRngRecord? seed=null)=>
        new(G(n),type,OperationTypeRegistry.Find(type)?.Algorithm??type+"@1","Operación "+n,config??new JsonObject{["scope"]="All"},new(mode,seed),
            [],[],[],[],[],new("complete",[]),new(potential),"");

    /// <summary>Every kind of operation the contract describes, two of the same type among them. Deterministic: fixed identities and dates.</summary>
    internal static ProfileV2Document Sample()
    {
        var drSeed=RngContext.ForOperation(12345678901234567890UL,Guid.Parse(G(900))).Describe();
        var ops=new[]
        {
            Op(1,"moves.randomize","derived","exact",new JsonObject{["power"]=true,["scope"]="All",["note"]="C:\\texto libre"}),
            Op(2,"template.csv","none","exact") with {Embedded=[CsvSha]},
            Op(3,"trainers.randomize","explicit","seeded",seed:RngContext.Legacy(-5,RngContext.GlobalUtilRand).Describe()),
            Op(4,"trainers.randomize","explicit","seeded",seed:drSeed) with {After=[G(1)],Requires=["game:usum"]},
            Op(5,"map.nurse","none","exact") with {Preconditions=[new("record","a/0/1/2#15",Hash64)]},
            Op(6,ProfileOperationRegistry.LegacyBlock,"explicit","seeded",LegacyConfig(),RngContext.Legacy(int.MinValue,RngContext.GlobalUtilRand).Describe())
                with {Cro=new(ProfileV2.CroScheme,CroPreventiveIntegrity.Legacy)},
            Op(7,"record.edit","none","rules",new JsonObject{["path"]="a/0/1/6",["values"]=new JsonArray(1,2)})
                with {Cro=new(ProfileV2.CroScheme,CroPreventiveIntegrity.Preventive),Coverage=new("partial",[new("Fila reordenada","after-random por archivo")]),Section="manual"},
        };
        return ProfileV2.Seal(new(ProfileV2.Format,ProfileV2.Version,G(100),"Perfil de prueba","Autor","Descripción\ncon dos líneas","2026-12-08T10:00:00Z","2026-12-08T10:00:00Z",
            new("Definitive Randomizer","1.1.0-preview.5"),new("3ds","USUM",7,["US","UM"]),new("1.1.0-preview.5",[]),new(DrSeed.Scheme,ProfileV2.Fixed,"18446744073709551615"),
            ops,new(){[CsvSha]=new("text/csv",Csv)},new("partial",[new("Textos del juego","Locales: no viajan en un perfil")]),new("none"),new("profile-v2"),[],
            new("","","")));
    }
    private static JsonObject LegacyConfig()=>new()
    {
        ["engine"]=ProfileOperationRegistry.LegacyBlockEngine,["actions"]=new JsonArray(Action("moves.randomize"),Action("trainers.randomize")),
        ["randSettings"]=new JsonArray(new JsonObject{["Level"]=10}),["masterBatches"]=new JsonObject(),["rngSemantics"]=ProfileOperationRegistry.LegacySharedStream,
        ["recipe"]=new JsonObject{["Version"]=1,["Game"]="USUM",["Generation"]=7},["assets"]=new JsonArray(),
    };
    private static JsonObject Action(string id)=>new(){["id"]=id,["parameters"]=new JsonObject()};
    /// <summary>Recomputes only fingerprints and hashes, so a wrong derived value (coverage, potential, algorithms) survives to the reader.</summary>
    private static ProfileV2Document Reseal(ProfileV2Document d)
    {
        var ops=d.Operations.Select(o=>o with {Fingerprint=ProfileV2.Fingerprint(o)}).ToArray();
        var r=d with {Operations=ops};
        return r with {Integrity=new(ProfileV2.Canonical,ProfileV2.OperationsSha256(ops),ProfileV2.DocumentSha256(r))};
    }
    private static byte[] Raw(ProfileV2Document d)=>JsonSerializer.SerializeToUtf8Bytes(d,ProfileV2.Options);
    private static byte[] Bytes(JsonNode node)=>Encoding.UTF8.GetBytes(node.ToJsonString());
    private static JsonObject Node(ProfileV2Document d)=>JsonNode.Parse(Raw(d))!.AsObject();
    private static ProfileV2Document With(Func<ProfileV2Operation,ProfileV2Operation> change,int index)
    {
        var d=Sample();var ops=d.Operations.ToArray();ops[index]=change(ops[index]);return d with {Operations=ops};
    }

    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        void Code(string code,string name,Action action)
        {
            string? got=null;
            try{action();}catch(ProfileV2Exception e){got=e.Code;}
            check(got==code,name+(got==code?"":" (obtenido: "+(got??"sin error")+")"));
        }
        // A semantic defect: rejected by the writer and, sealed by hand, by the reader.
        void Bad(string code,string name,ProfileV2Document d)
        {
            Code(code,name+"_Write",()=>ProfileV2.Write(d));
            Code(code,name+"_Read",()=>ProfileV2.Read(Raw(ProfileV2.Seal(d))));
        }
        // A wrong derived value: only a hand-made document can carry it.
        void Forged(string code,string name,ProfileV2Document d)=>Code(code,name,()=>ProfileV2.Read(Raw(Reseal(d))));

        RoundTrip(check);
        Canonicalization(check,Code);
        Tampering(Code);
        Seeds(check,reject,Bad,Code);
        Identities(check,Bad);
        Order(check,Bad);
        Versions(Bad,Forged,Code);
        Size(check,Code);
        CoverageAndReproduction(check,Bad,Forged);
        UnknownFields(check,Code,Bad);
        Portability(Bad,check);
        Registry(check,Bad);
        NoProjectWrites(check,reject);
    }

    private static void RoundTrip(Action<bool,string> check)
    {
        var d=Sample();byte[] bytes=ProfileV2.Write(d);var back=ProfileV2.Read(bytes);
        check(ProfileV2.Write(back).AsSpan().SequenceEqual(bytes),"RoundTrip_BytesIdentical");
        check(back.Operations.Select(o=>o.Id).SequenceEqual(d.Operations.Select(o=>o.Id))&&back.Operations.Length==7,"RoundTrip_OrderAndRepeatedTypesKept");
        check(back.Operations[0].Config["note"]!.GetValue<string>()=="C:\\texto libre"&&back.Operations[2].Rng.Seed!.Seed32==-5,"RoundTrip_ConfigAndNegativeLegacySeed");
        check(back.Operations[5].Rng.Seed!.Seed32==int.MinValue&&back.Operations[6].Cro!.Mode==CroPreventiveIntegrity.Preventive,"RoundTrip_LegacyBlockAndCroMode");
        check(back.Embedded[CsvSha].Text==Csv&&back.Coverage.Level=="partial"&&back.Reproduction.Potential=="rules","RoundTrip_EmbeddedCoverageReproduction");
        check(back.Compatibility.Algorithms.Count==6&&back.Compatibility.Algorithms["trainers.randomize"]==1,"RoundTrip_AlgorithmSummary");
        check(back.Integrity==d.Integrity&&ProfileV2.Read(bytes).Integrity==back.Integrity,"RoundTrip_ReadingTwiceCreatesNothing");
    }

    private static void Canonicalization(Action<bool,string> check,Action<string,string,Action> code)
    {
        var d=Sample();var node=Node(d);
        // Reversed property order everywhere, no indentation and escaped non-ASCII: the same document.
        static JsonNode? Reverse(JsonNode? n)=>n switch
        {
            JsonObject o=>new JsonObject(o.Reverse().Select(p=>KeyValuePair.Create(p.Key,Reverse(p.Value?.DeepClone())))),
            JsonArray a=>new JsonArray(a.Select(i=>Reverse(i?.DeepClone())).ToArray()),
            _=>n?.DeepClone(),
        };
        var reordered=ProfileV2.Read(Encoding.UTF8.GetBytes(Reverse(node)!.ToJsonString(new JsonSerializerOptions{WriteIndented=false})));
        check(reordered.Integrity==d.Integrity,"Canonical_PropertyOrderAndIndentationIgnored");
        string escaped=Encoding.UTF8.GetString(Raw(d)).Replace("Descripción","Descripci\\u00F3n",StringComparison.Ordinal);
        check(ProfileV2.Read(Encoding.UTF8.GetBytes(escaped)).Integrity==d.Integrity,"Canonical_EscapingIgnored");
        check(ProfileV2.Read([0xEF,0xBB,0xBF,..Raw(d)]).Integrity==d.Integrity,"Canonical_Utf8BomAccepted");
        // Absent and explicit null optional values are the same document.
        node["operations"]![0]!["section"]=null;
        check(ProfileV2.Read(Bytes(node)).Integrity==d.Integrity,"Canonical_ExplicitNullEqualsAbsent");
        check(ProfileV2.Seal(Sample()).Integrity==d.Integrity&&Sample().Integrity==d.Integrity,"Canonical_StableAcrossRuns");
        // Frozen vector of drc-json-1 over the sample: a change here is a new canonical encoding, never a silent one.
        check(d.Integrity.Canonical=="drc-json-1","Canonical_Tag");
        // P1.4-B changed the sample's block (configuration schema 2), not the encoding: the P1.4-A sample, sealed now, keeps its vector.
        check(d.Integrity.OperationsSha256=="D75A65B97625F9F5F00E1D16449C4FF138FB758A1760BB1F9215F9E69A343C7D"&&
              d.Integrity.DocumentSha256=="58DF8622F1E249FFE5A79C198E0C52C1B355CBCE70BA36AC9A58F6D491CBCC79","Canonical_FrozenVector");
        var p14a=Sample();var p14aOps=p14a.Operations.ToArray();
        p14aOps[5]=p14aOps[5] with {Config=new JsonObject{["engine"]=ProfileOperationRegistry.LegacyBlockEngine,["actions"]=new JsonArray("moves","trainers"),
            ["randSettings"]=new JsonObject{["Level"]=10},["masterBatches"]=new JsonObject(),["rngSemantics"]=ProfileOperationRegistry.LegacySharedStream}};
        var p14aSealed=ProfileV2.Seal(p14a with {Operations=p14aOps});
        check(p14aSealed.Integrity.OperationsSha256=="405055AC91FB4202E82AB1D9A6D02AB3F3B0CE91B8FE8396690AFD33E73E0390"&&
              p14aSealed.Integrity.DocumentSha256=="584F921D0975F2D8343D655EC6407971F3665A7C9460DF0988C8751F9245E84B","Canonical_P14aVectorUnchanged");
        // Number spelling is literal in drc-json-1: 10 and 10.0 are different configurations.
        var number=Node(d);number["operations"]![5]!["config"]!["randSettings"]![0]!["Level"]=JsonNode.Parse("10.0");
        code("fingerprint-altered","Canonical_NumberSpellingCounts",()=>ProfileV2.Read(Bytes(number)));
    }

    private static void Tampering(Action<string,string,Action> code)
    {
        var d=Sample();
        var a=Node(d);a["operations"]![0]!["config"]!["power"]=false;
        code("fingerprint-altered","Tamper_OperationConfig",()=>ProfileV2.Read(Bytes(a)));
        var b=Node(d);b["operations"]![2]!["rng"]!["seed"]!["seed32"]=-6;
        code("fingerprint-altered","Tamper_OperationSeed",()=>ProfileV2.Read(Bytes(b)));
        var c=Node(d);var first=c["operations"]![0]!.DeepClone();c["operations"]![0]=c["operations"]![1]!.DeepClone();c["operations"]![1]=first;
        code("operations-altered","Tamper_OperationOrder",()=>ProfileV2.Read(Bytes(c)));
        var e=Node(d);e["operations"]![0]!["title"]="Otro";e["operations"]![0]!["fingerprint"]=ProfileV2.Fingerprint(d.Operations[0] with {Title="Otro"});
        code("operations-altered","Tamper_OperationWithItsOwnFingerprint",()=>ProfileV2.Read(Bytes(e)));
        var f=Node(d);f["name"]="Otro";
        code("document-altered","Tamper_Document",()=>ProfileV2.Read(Bytes(f)));
        var g=Node(d);g["embedded"]![CsvSha]!["text"]=Csv+"2,50\n";
        code("document-altered","Tamper_EmbeddedText",()=>ProfileV2.Read(Bytes(g)));
        var altered=d with {Embedded=new(){[CsvSha]=new("text/csv",Csv+"2,50\n")}};
        code("embedded-altered","Tamper_EmbeddedResealed",()=>ProfileV2.Read(Raw(ProfileV2.Seal(altered))));
        code("embedded-altered","Tamper_EmbeddedWrite",()=>ProfileV2.Write(altered));
        var h=Node(d);h["integrity"]!["canonical"]="drc-json-2";
        code("integrity-unknown","Tamper_CanonicalTag",()=>ProfileV2.Read(Bytes(h)));
        var i=Node(d);i["integrity"]!["documentSha256"]=d.Integrity.DocumentSha256.ToLowerInvariant();
        code("integrity-invalid","Tamper_HashSpelling",()=>ProfileV2.Read(Bytes(i)));
    }

    private static void Seeds(Action<bool,string> check,Action<Action,string> reject,Action<string,string,ProfileV2Document> bad,Action<string,string,Action> code)
    {
        foreach(var m in new[]{"0","1","18446744073709551615"})
            check(ProfileV2.Read(ProfileV2.Write(Sample() with {Seed=new(DrSeed.Scheme,ProfileV2.Fixed,m)})).Seed.Master==m,"Seed_UInt64Limit_"+m);
        foreach(var m in new[]{"18446744073709551616","-1","007","1e3"," 1",""})
            bad("seed-invalid","Seed_MasterRejected_"+m,Sample() with {Seed=new(DrSeed.Scheme,ProfileV2.Fixed,m)});
        var number=Node(Sample());number["seed"]!["master"]=JsonNode.Parse("18446744073709551615");
        code("schema","Seed_JsonNumberRejected",()=>ProfileV2.Read(Bytes(number)));
        bad("seed-invalid","Seed_PerRunWithMaster",Sample() with {Seed=new(DrSeed.Scheme,ProfileV2.PerRun,"5")});
        bad("seed-invalid","Seed_FixedWithoutMaster",Sample() with {Seed=new(DrSeed.Scheme,ProfileV2.Fixed)});
        bad("seed-invalid","Seed_UnknownPolicy",Sample() with {Seed=new(DrSeed.Scheme,"sometimes","5")});
        // xy-v1 and legacy-int32 (P1.4-B) describe a converted recipe's shared stream: never on a USUM profile of new operations.
        bad("seed-invalid","Seed_XyOutsideXY",Sample() with {Seed=new(ProfileV2.XySeed,ProfileV2.Fixed,"5")});
        bad("seed-invalid","Seed_LegacyInt32Fixed",Sample() with {Seed=new(ProfileV2.LegacySeed,ProfileV2.Fixed,"-5")});
        bad("rng-invalid","Seed_LegacyStreamWithDerived",Sample() with {Seed=new(ProfileV2.LegacySeed,ProfileV2.PerRun)});
        bad("seed-invalid","Seed_UnknownScheme",Sample() with {Seed=new("dr-seed-2",ProfileV2.Fixed,"5")});

        var d=Sample();
        foreach(int seed in new[]{int.MinValue,-1,0,int.MaxValue})
        {
            var legacy=ProfileV2.Read(ProfileV2.Write(With(o=>o with {Rng=new("explicit",RngContext.Legacy(seed,RngContext.LocalRandom).Describe())},2)));
            check(ProfileV2.Resolve(legacy,legacy.Operations[2])!.Seed32==seed,"Seed_LegacyInt32Kept_"+seed);
        }
        // Derived seeds depend on the identity and the master, never on the position.
        var op=d.Operations[0];ulong master=ulong.MaxValue;
        int expected=DrSeed.ToSeed32(DrSeed.ForOperation(master,Guid.Parse(op.Id)));
        check(ProfileV2.Resolve(d,op)!.Seed32==expected,"Seed_DerivedFromIdentity");
        var inserted=ProfileV2.Seal(d with {Operations=[Op(50,"moves.randomize","derived","exact"),..d.Operations]});
        check(ProfileV2.Resolve(inserted,inserted.Operations[1])!.Seed32==expected&&ProfileV2.Resolve(inserted,inserted.Operations[0])!.Seed32!=expected,"Seed_InsertionKeepsOtherSeeds");
        check(ProfileV2.Resolve(d,d.Operations[1]) is null,"Seed_NoneHasNoRng");
        var explicitSeed=ProfileV2.Resolve(d,d.Operations[3])!;
        check(explicitSeed.Mode==RngContext.ExplicitMode&&explicitSeed.Seed32==d.Operations[3].Rng.Seed!.Seed32,"Seed_ExplicitReproducesRecord");
        var perRun=ProfileV2.Seal(d with {Seed=new(DrSeed.Scheme,ProfileV2.PerRun)});
        ProfileV2.Write(perRun);
        reject(()=>ProfileV2.Resolve(perRun,perRun.Operations[0]),"Seed_PerRunNeedsRunMaster");
        check(ProfileV2.Resolve(perRun,perRun.Operations[0],7UL,2)!.Seed32==DrSeed.ToSeed32(DrSeed.ForOperation(DrSeed.ForRom(7,2),Guid.Parse(op.Id))),"Seed_PerRunRomDerivation");
        reject(()=>ProfileV2.Resolve(d,op,5UL),"Seed_FixedRefusesAnotherMaster");
        // Identical explicit seeds in two operations are allowed: distinct identities never promise distinct seeds.
        ProfileV2.Write(With(o=>o with {Rng=d.Operations[2].Rng},3));
        check(true,"Seed_EqualEffectiveSeedsAllowed");
        var forged=d.Operations[3].Rng.Seed! with {Seed32=d.Operations[3].Rng.Seed!.Seed32^1};
        bad("rng-invalid","Seed_ForgedDerivation",With(o=>o with {Rng=new("explicit",forged)},3));
        bad("rng-invalid","Seed_DerivedWithRecord",With(o=>o with {Rng=new("derived",d.Operations[2].Rng.Seed)},0));
        bad("rng-invalid","Seed_ExplicitWithoutRecord",With(o=>o with {Rng=new("explicit")},2));
        bad("rng-invalid","Seed_RandomWithoutRng",With(o=>o with {Rng=new("none")},0));
        bad("rng-invalid","Seed_DeterministicWithSeed",With(o=>o with {Rng=new("derived")},1));
        bad("rng-invalid","Seed_UnknownMode",With(o=>o with {Rng=new("random")},0));
    }

    private static void Identities(Action<bool,string> check,Action<string,string,ProfileV2Document> bad)
    {
        var d=Sample();
        bad("operation-duplicate","Identity_DuplicateOperation",With(o=>o with {Id=G(1)},1));
        bad("identity-invalid","Identity_UpperCaseGuid",With(o=>o with {Id=G(1).ToUpperInvariant()},0));
        bad("identity-invalid","Identity_EmptyGuid",With(o=>o with {Id=Guid.Empty.ToString("D")},0));
        bad("identity-invalid","Identity_Profile",d with {Id="perfil"});
        var copy=ProfileV2.Duplicate(d,Guid.Parse(G(200)),"Copia",new DateTime(2026,12,9,0,0,0,DateTimeKind.Utc));
        ProfileV2.Write(copy);
        check(copy.Id==G(200)&&copy.Provenance.DuplicatedFrom==d.Id&&copy.Integrity.OperationsSha256==d.Integrity.OperationsSha256&&
              copy.Integrity.DocumentSha256!=d.Integrity.DocumentSha256,"Identity_DuplicateKeepsOperationsAndSeeds");
        check(ProfileV2.Resolve(copy,copy.Operations[0])!.Seed32==ProfileV2.Resolve(d,d.Operations[0])!.Seed32,"Identity_DuplicateSameDerivedSeed");
        // The copy shares nothing mutable: editing its configurations, arrays and dictionaries leaves the original and its hashes intact.
        var before=Raw(d);var integrity=d.Integrity;
        check(!ReferenceEquals(copy.Operations,d.Operations)&&!ReferenceEquals(copy.Operations[0].Config,d.Operations[0].Config)&&
              !ReferenceEquals(copy.Embedded,d.Embedded),"Identity_DuplicateNewInstances");
        copy.Operations[0].Config["power"]=false;copy.Operations[0].Config["added"]=1;
        ((JsonObject)copy.Operations[5].Config["randSettings"]![0]!)["Level"]=99;((JsonArray)copy.Operations[5].Config["actions"]!).Add(Action("statics.randomize"));
        ((JsonArray)copy.Operations[6].Config["values"]!)[0]=7;
        copy.Operations[3].Requires[0]="game:xy";copy.Operations[3].After[0]=G(2);copy.Operations[4].Preconditions[0]=new("record","b",Hash64);
        copy.Operations[6].Coverage.Omitted[0]=new("Otro","otro");copy.Operations[1].Embedded[0]=Hash64;
        copy.Operations[0]=copy.Operations[1];copy.Target.Games[0]="X";copy.Coverage.Omitted[0]=new("Otro","otro");
        copy.Embedded.Clear();copy.Compatibility.Algorithms["x"]=9;
        check(before.AsSpan().SequenceEqual(Raw(d))&&d.Integrity==integrity&&ProfileV2.OperationsSha256(d.Operations)==integrity.OperationsSha256&&
              ProfileV2.DocumentSha256(d)==integrity.DocumentSha256&&ProfileV2.Read(ProfileV2.Write(d)).Integrity==integrity,"Identity_DuplicateIndependent");
        bad("provenance-invalid","Identity_DuplicatedFromItself",d with {Provenance=new("profile-v2",DuplicatedFrom:d.Id)});
        var app=ProfileV2.Application(d,5);
        check(app.Source=="profile"&&app.ProfileId==d.Id&&app.ProfileOperationsSha256==d.Integrity.OperationsSha256&&HistoryExtensionFile.Valid(app),"Identity_ApplicationUsesProfileIdentity");
    }

    private static void Order(Action<bool,string> check,Action<string,string,ProfileV2Document> bad)
    {
        var d=Sample();var ops=d.Operations.ToArray();(ops[0],ops[1])=(ops[1],ops[0]);
        var swapped=ProfileV2.Seal(d with {Operations=ops});
        check(swapped.Integrity.OperationsSha256!=d.Integrity.OperationsSha256&&ProfileV2.Read(ProfileV2.Write(swapped)).Operations[0].Id==G(2),"Order_SignificantAndKept");
        bad("order-incompatible","Order_AfterLaterOperation",With(o=>o with {After=[G(5)]},3));
        bad("reference-missing","Order_AfterMissing",With(o=>o with {After=[G(77)]},3));
        bad("reference-invalid","Order_AfterSelf",With(o=>o with {After=[G(4)]},3));
        bad("reference-invalid","Order_AfterRepeated",With(o=>o with {After=[G(1),G(1)]},3));
        var cyc=d.Operations.ToArray();cyc[0]=cyc[0] with {After=[G(4)]};
        bad("dependency-cycle","Order_Cycle",d with {Operations=cyc});
        bad("reference-missing","Order_ConflictMissing",With(o=>o with {Conflicts=[G(78)]},0));
        var conflict=ProfileV2.Seal(With(o=>o with {Conflicts=[G(2)]},0));
        ProfileV2.Write(conflict);
        check(ProfileV2.SelectionProblem(conflict,[G(1),G(2)]) is not null&&ProfileV2.SelectionProblem(conflict,[G(1),G(3)]) is null&&
              ProfileV2.SelectionProblem(conflict,[G(99)]) is not null,"Order_ConflictSelection");
        // dependsOn is a mandatory dependency; after only orders. Both point backwards.
        var dep=ProfileV2.Seal(With(o=>o with {DependsOn=[G(1)],After=[]},3));
        check(ProfileV2.Read(ProfileV2.Write(dep)).Operations[3].DependsOn!.SequenceEqual([G(1)]),"Order_DependsOnRoundTrip");
        check(!Encoding.UTF8.GetString(Raw(d)).Contains("dependsOn"),"Order_DependsOnAbsentWhenNone");
        bad("order-incompatible","Order_DependsOnLater",With(o=>o with {DependsOn=[G(5)]},3));
        bad("reference-missing","Order_DependsOnMissing",With(o=>o with {DependsOn=[G(77)]},3));
        bad("reference-invalid","Order_DependsOnSelf",With(o=>o with {DependsOn=[G(4)]},3));
        bad("reference-invalid","Order_DependsOnEmpty",With(o=>o with {DependsOn=[]},3));
        bad("reference-invalid","Order_DependsOnAlsoAfter",With(o=>o with {DependsOn=[G(1)]},3));
        bad("reference-invalid","Order_DependsOnAlsoConflict",With(o=>o with {DependsOn=[G(2)],Conflicts=[G(2)]},3));
        bad("reference-invalid","Order_OperationPreconditionInProfile",With(o=>o with {Preconditions=[new("operation",G(1),null)]},3));
        var cyc2=d.Operations.ToArray();cyc2[0]=cyc2[0] with {DependsOn=[G(4)]};
        bad("dependency-cycle","Order_DependsOnCycle",d with {Operations=cyc2});
        // Partial selections: an excluded after lapses; an excluded mandatory dependency is reported, transitively, never added silently.
        check(ProfileV2.SelectionProblem(d,[G(4)]) is null&&ProfileV2.SelectionProblem(d,[G(3),G(4)]) is null,"Selection_AfterExcludedLapses");
        check(ProfileV2.SelectionProblem(dep,[G(4)]) is {} why&&why.Contains(G(1))&&ProfileV2.SelectionProblem(dep,[G(1),G(4)]) is null,"Selection_DependencyRequired");
        var chain=ProfileV2.Seal(With(o=>o with {DependsOn=[G(4)]},4));chain=ProfileV2.Seal(chain with {Operations=[..chain.Operations[..3],chain.Operations[3] with {DependsOn=[G(1)],After=[]},..chain.Operations[4..]]});
        check(ProfileV2.SelectionProblem(chain,[G(4),G(5)]) is not null&&ProfileV2.SelectionProblem(chain,[G(1),G(5)]) is not null&&
              ProfileV2.SelectionProblem(chain,[G(1),G(4),G(5)]) is null&&ProfileV2.SelectionProblem(chain,[G(1)]) is null,"Selection_DependencyTransitive");
        check(ProfileV2.SelectionProblem(dep,[..dep.Operations.Select(o=>o.Id)]) is null,"Selection_FullProfile");
        // Type-level dependencies and conflicts come from the registry: the order is validated, never changed.
        var custom=new ProfileOperationRegistry(ProfileOperationRegistry.Default.All.Select(c=>c.Id switch
        {
            "trainers.randomize"=>c with {MustRunAfter=["statics.randomize"],Conflicts=["moves.randomize"]},_=>c,
        }));
        var late=ProfileV2.Seal(d with {Operations=[..d.Operations,Op(60,"statics.randomize","derived","seeded")]});
        try{ProfileV2.Write(late,custom);check(false,"Order_TypeDependency");}
        catch(ProfileV2Exception e){check(e.Code=="order-incompatible","Order_TypeDependency");}
        var early=ProfileV2.Seal(d with {Operations=[Op(60,"statics.randomize","derived","seeded"),..d.Operations]});
        check(ProfileV2.Read(ProfileV2.Write(early,custom),custom).Operations[0].Type=="statics.randomize","Order_TypeDependencySatisfied");
        check(ProfileV2.SelectionProblem(d,[G(1),G(3)],custom) is not null&&ProfileV2.SelectionProblem(d,[G(1),G(3)]) is null,"Order_TypeConflictSelection");
    }

    private static void Versions(Action<string,string,ProfileV2Document> bad,Action<string,string,ProfileV2Document> forged,Action<string,string,Action> code)
    {
        var d=Sample();
        foreach(var version in new[]{"1","3","0","2.5","\"2\""})
        {
            var n=Node(d);n["version"]=JsonNode.Parse(version);
            code("version-unsupported","Version_"+version,()=>ProfileV2.Read(Bytes(n)));
        }
        var f=Node(d);f["format"]="definitive-randomizer-template";
        code("format-unknown","Version_Format",()=>ProfileV2.Read(Bytes(f)));
        bad("algorithm-unknown","Version_FutureAlgorithm",With(o=>o with {Algo="moves.randomize@2"},0));
        bad("algorithm-unknown","Version_PaddedAlgorithm",With(o=>o with {Algo="moves.randomize@01"},0));
        bad("algorithm-unknown","Version_OtherTypeAlgorithm",With(o=>o with {Algo="template.csv@1"},0));
        bad("type-unknown","Version_UnknownType",With(o=>o with {Type="moves.reroll",Algo="moves.reroll@1"},0));
        forged("compatibility-invalid","Version_AlgorithmSummary",d with {Compatibility=new("1.1.0-preview.5",new(){["moves.randomize"]=1})});
    }

    private static void Size(Action<bool,string> check,Action<string,string,Action> code)
    {
        string text(int size)=>"a,b\n"+new string('x',size);
        ProfileV2Document big(int size)
        {
            string t=text(size),sha=ProfileV2.ContentSha256(t);
            return With(o=>o with {Embedded=[sha]},1) with {Embedded=new(){[sha]=new("text/csv",t)}};
        }
        check(ProfileV2.Read(ProfileV2.Write(big(3*1024*1024))).Embedded.Count==1,"Size_ThreeMiBAccepted");
        try{ProfileV2.Write(big(ProfileV2.MaxBytes));check(false,"Size_WriteOverLimit");}
        catch(ProfileV2Exception e){check(e.Code=="too-large"&&e.Message.Contains("contenido",StringComparison.Ordinal)&&e.Message.Contains("No se ha retirado nada",StringComparison.Ordinal),"Size_WriteOverLimitNamesCause");}
        byte[] padded=[..Raw(Sample()),..Enumerable.Repeat((byte)' ',ProfileV2.MaxBytes)];
        code("too-large","Size_ReadOverLimit",()=>ProfileV2.Read(padded));
    }

    private static void CoverageAndReproduction(Action<bool,string> check,Action<string,string,ProfileV2Document> bad,Action<string,string,ProfileV2Document> forged)
    {
        var d=Sample();
        // Independent axes: a complete profile can be «rules»; a partial operation can still be «exact» on what it covers.
        var complete=ProfileV2.Seal(d with {Operations=d.Operations.Select(o=>o with {Coverage=new("complete",[])}).ToArray(),Coverage=new("complete",[])});
        check(complete.Coverage.Level=="complete"&&complete.Reproduction.Potential=="rules","Coverage_CompleteWithRules");
        var partialExact=ProfileV2.Seal(With(o=>o with {Coverage=new("partial",[new("Bloque","Motivo")])},0));
        ProfileV2.Write(partialExact);
        check(partialExact.Coverage.Level=="partial"&&partialExact.Operations[0].Reproduction.Potential=="exact","Coverage_PartialWithExact");
        bad("coverage-invalid","Coverage_PartialWithoutOmissions",With(o=>o with {Coverage=new("partial",[])},0));
        bad("coverage-invalid","Coverage_CompleteWithOmissions",With(o=>o with {Coverage=new("complete",[new("x","y")])},0));
        bad("coverage-invalid","Coverage_OmissionWithoutReason",With(o=>o with {Coverage=new("partial",[new("x"," ")])},0));
        bad("coverage-invalid","Coverage_UnknownLevel",With(o=>o with {Coverage=new("none",[])},0));
        forged("coverage-invalid","Coverage_ClaimedComplete",d with {Coverage=new("complete",d.Coverage.Omitted)});
        forged("reproduction-invalid","Reproduction_ClaimedExact",d with {Reproduction=new("exact")});
        bad("reproduction-invalid","Reproduction_AboveType",With(o=>o with {Reproduction=new("exact")},2));
        bad("reproduction-invalid","Reproduction_Unknown",With(o=>o with {Reproduction=new("verified")},0));
        // A declared verification is a claim: it never credits a reproduction.
        var claim=new ProfileV2Verification("exact",HistoryExtensionFile.NcsdExclusions,d.Integrity.OperationsSha256,"5",0,Hash64,Hash64,"2026-12-08T11:00:00Z");
        var claimed=ProfileV2.Read(ProfileV2.Write(d with {Verifications=[claim]}));
        check(claimed.Verifications.Length==1&&claimed.Operations.All(o=>!ProfileV2.Status(o).Verified),"Reproduction_ClaimNeverCredits");
        bad("verification-invalid","Reproduction_ClaimOtherExclusions",d with {Verifications=[claim with {Exclusions="none"}]});
        bad("verification-invalid","Reproduction_ClaimNotExact",d with {Verifications=[claim with {Level="seeded"}]});
    }

    private static void UnknownFields(Action<bool,string> check,Action<string,string,Action> code,Action<string,string,ProfileV2Document> bad)
    {
        var d=Sample();
        void Extra(string name,Action<JsonObject> add){var n=Node(d);add(n);code("schema","Unknown_"+name,()=>ProfileV2.Read(Bytes(n)));}
        Extra("Root",n=>n["extra"]=1);
        Extra("RootCase",n=>n["Name"]="x");
        Extra("Operation",n=>n["operations"]![0]!["instanceId"]=G(5));
        Extra("Rng",n=>n["operations"]![0]!["rng"]!["generator"]="a");
        Extra("Seed",n=>n["operations"]![2]!["rng"]!["seed"]!["extra"]=1);
        Extra("Target",n=>n["target"]!["revision"]=1);
        Extra("Missing",n=>n.Remove("provenance"));
        Extra("NullRequired",n=>n["name"]=null);
        var dup=Encoding.UTF8.GetString(Raw(d)).Replace("\"name\": \"Perfil de prueba\",","\"name\": \"Perfil de prueba\",\n  \"name\": \"Otro\",",StringComparison.Ordinal);
        code("duplicate-property","Unknown_DuplicateProperty",()=>ProfileV2.Read(Encoding.UTF8.GetBytes(dup)));
        code("json-invalid","Unknown_NotJson",()=>ProfileV2.Read(Encoding.UTF8.GetBytes("{\"format\":")));
        code("json-invalid","Unknown_NotObject",()=>ProfileV2.Read(Encoding.UTF8.GetBytes("[]")));
        // Open configurations keep unknown keys verbatim (they count in the fingerprint); the closed block schema refuses them.
        var open=ProfileV2.Read(ProfileV2.Write(With(o=>o with {Config=new JsonObject{["future"]=new JsonObject{["x"]=1}}},0)));
        check(open.Operations[0].Config["future"]!["x"]!.GetValue<int>()==1,"Unknown_OpenConfigKept");
        var block=LegacyConfig();block["extra"]=1;
        bad("config-invalid","Unknown_ClosedConfig",With(o=>o with {Config=block},5));
        var noBatches=LegacyConfig();noBatches.Remove("masterBatches");
        bad("config-invalid","Block_MissingField",With(o=>o with {Config=noBatches},5));
        var repeated=LegacyConfig();repeated["actions"]=new JsonArray(Action("moves.randomize"),Action("MOVES.randomize"));
        bad("config-invalid","Block_RepeatedAction",With(o=>o with {Config=repeated},5));
        var engine=LegacyConfig();engine["engine"]="global-template-v2";
        bad("config-invalid","Block_UnknownEngine",With(o=>o with {Config=engine},5));
        var kind=LegacyConfig();kind["actions"]="moves";
        bad("config-invalid","Block_WrongKind",With(o=>o with {Config=kind},5));
        bad("cro-invalid","Cro_OnTypeWithoutModes",With(o=>o with {Cro=new(ProfileV2.CroScheme,CroPreventiveIntegrity.Legacy)},0));
        bad("cro-invalid","Cro_UnknownMode",With(o=>o with {Cro=new(ProfileV2.CroScheme,"repair")},6));
        bad("cro-invalid","Cro_UnknownScheme",With(o=>o with {Cro=new("cro-integrity-2",CroPreventiveIntegrity.Legacy)},6));
    }

    private static void Portability(Action<string,string,ProfileV2Document> bad,Action<bool,string> check)
    {
        foreach(var type in new[]{"text.edit","text.randomize","garc.shuffle","resource.replace","local.restore","map.restore","patch.cro-recipes","global-template.apply"})
            bad("not-portable","Portable_Type_"+type,With(o=>Op(1,type,OperationTypeRegistry.Find(type)!.Kind==OperationTypeRegistry.Random?"derived":"none","none"),0));
        foreach(var key in new[]{"contentBase64","Bytes","restoreBlob","projectRoot","romPath"})
            bad("not-portable","Portable_Key_"+key,With(o=>o with {Config=new JsonObject{["nested"]=new JsonArray(new JsonObject{[key]="x"})}},0));
        foreach(var path in new[]{"C:\\juegos\\rom","\\\\servidor\\x","/home/a","..\\a","a/../b","~/a"})
            bad("not-portable","Portable_Path_"+path,With(o=>o with {Config=new JsonObject{["filePath"]=path}},6));
        bad("not-portable","Portable_PreconditionPath",With(o=>o with {Preconditions=[new("file","D:\\x\\romfs\\a",Hash64)]},4));
        string bin="data",sha=ProfileV2.ContentSha256(bin);
        bad("not-portable","Portable_BinaryMedia",With(o=>o with {Embedded=[sha]},1) with {Embedded=new(){[sha]=new("application/octet-stream",bin)}});
        // Legitimate text that merely looks like a path is not rejected: validation follows the schema, not a text search.
        var text=ProfileV2.Read(ProfileV2.Write(Sample() with {Description="Copiar a C:\\Juegos para probar"}));
        check(text.Description.Contains("C:\\",StringComparison.Ordinal)&&text.Operations[0].Config["note"] is not null,"Portable_FreeTextAccepted");
        bad("embedded-missing","Embedded_Missing",With(o=>o with {Embedded=[Hash64]},1));
        bad("embedded-orphan","Embedded_Orphan",Sample() with {Embedded=new(){[CsvSha]=new("text/csv",Csv),[ProfileV2.ContentSha256("b")]=new("text/csv","b")}});
        bad("embedded-invalid","Embedded_LowerCaseKey",With(o=>o with {Embedded=[CsvSha.ToLowerInvariant()]},1) with {Embedded=new(){[CsvSha.ToLowerInvariant()]=new("text/csv",Csv)}});
        bad("target-unsupported","Target_Nds",Sample() with {Target=new("nds","Gen4",4,["D"])});
        // Switch is a platform since SWSH-009, but the 3DS operations do not exist there.
        bad("family-incompatible","Target_SwitchWith3dsOperations",Sample() with {Target=new("switch","SWSH",8,["SW"])});
        bad("target-unsupported","Target_SwitchUnknownFamily",Sample() with {Target=new("switch","LGPE",7,["P"])});
        bad("target-unsupported","Target_WrongGeneration",Sample() with {Target=new("3ds","USUM",6,["US","UM"])});
        bad("target-unsupported","Target_ForeignGame",Sample() with {Target=new("3ds","USUM",7,["US","M"])});
        bad("target-unsupported","Target_GameOrder",Sample() with {Target=new("3ds","USUM",7,["UM","US"])});
        bad("family-incompatible","Family_TutorsInSM",With(o=>Op(1,"tutors.randomize","derived","seeded"),0) with {Target=new("3ds","SM",7,["S","M"])});
        bad("family-incompatible","Family_GameRequirement",With(o=>o with {Requires=["game:xy"]},3));
        bad("requires-invalid","Requires_Format",With(o=>o with {Requires=["Patch:X"]},3));
        bad("precondition-invalid","Map_WithoutPreconditions",With(o=>o with {Preconditions=[]},4));
        bad("precondition-invalid","Map_PreconditionWithoutHash",With(o=>o with {Preconditions=[new("record","a/0/1/2#15",null)]},4));
        bad("text-invalid","Text_EmptyName",Sample() with {Name=" "});
        bad("text-invalid","Text_ControlInName",Sample() with {Name="a\u0001"});
        bad("text-invalid","Text_ModifiedBeforeCreated",Sample() with {ModifiedUtc="2026-12-07T00:00:00Z"});
        bad("operations-empty","Operations_Empty",Sample() with {Operations=[],Embedded=[]});
    }

    private static void Registry(Action<bool,string> check,Action<string,string,ProfileV2Document> bad)
    {
        var registry=ProfileOperationRegistry.Default;
        check(OperationTypeRegistry.All.All(t=>registry.Find(t.Id)?.Type==t),"Registry_ExtendsHistoryRegistry");
        check(registry.Find(ProfileOperationRegistry.LegacyBlock) is {Kind:OperationTypeRegistry.Random} b&&OperationTypeRegistry.Find(b.Id) is null,"Registry_LegacyBlockProfileOnly");
        // P1.4-C2, C3 and C4: the legacy types, the main randomizers and the secondary editors have an executor; every other type still has none.
        bool Runs(string type)=>ProfileV2Legacy.IsLegacyType(type)||Profile3dsExecutors.Every.Contains(type)||type.StartsWith("nx.",StringComparison.Ordinal)||type.StartsWith("nds.",StringComparison.Ordinal)||type.StartsWith("bdsp.",StringComparison.Ordinal);
        check(registry.All.All(c=>c.Executable==Runs(c.Id)&&c.Executor==(c.Executable?ProfileOperationRegistry.ExecutorAvailable:ProfileOperationRegistry.ExecutorNone)),
            "Registry_ExecutorsOnlyForImplementedTypes");
        check(registry.All.All(c=>c.Platforms.SetEquals(c.Id.StartsWith("nx.",StringComparison.Ordinal)||c.Id.StartsWith("bdsp.",StringComparison.Ordinal)?["switch"]:c.Id.StartsWith("nds.",StringComparison.Ordinal)?["nds"]:["3ds"])),"Registry_3dsTypesAndSwitchNxTypes");
        check(registry.All.All(c=>ProfileOperationRegistry.Rank(c.MaxPotential)>=0&&(c.Kind==OperationTypeRegistry.Random)==(c.RngModes.Contains("derived")||c.RngModes.Contains("shared"))),"Registry_ContractsConsistent");
        var d=Sample();
        foreach(var op in d.Operations)
        {
            var s=ProfileV2.Status(op);
            check(s.Known&&s.ConfigValid&&s.Executable==Runs(op.Type)&&!s.Verified&&s.Potential==op.Reproduction.Potential,"Registry_Status_"+op.Type+"_"+op.Id[..8]);
        }
        var unknown=ProfileV2.Status(d.Operations[0] with {Type="moves.reroll",Algo="moves.reroll@1"});
        check(!unknown.Known&&!unknown.ConfigValid&&!unknown.Executable,"Registry_StatusUnknown");
        var invalid=ProfileV2.Status(d.Operations[5] with {Config=new JsonObject()});
        check(invalid.Known&&!invalid.ConfigValid,"Registry_StatusInvalidConfig");
        var required=new ProfileOperationRegistry(registry.All.Select(c=>c.Id=="moves.randomize"?c with {Capabilities=["capability:moves-table"]}:c));
        try{ProfileV2.Write(d,required);check(false,"Registry_RequiredCapability");}
        catch(ProfileV2Exception e){check(e.Code=="requires-invalid","Registry_RequiredCapability");}
        ProfileV2.Write(With(o=>o with {Requires=["capability:moves-table"]},0),required);
        check(true,"Registry_RequiredCapabilityDeclared");
    }

    private static void NoProjectWrites(Action<bool,string> check,Action<Action,string> reject)
    {
        string root=Path.Combine(Path.GetTempPath(),"profile-v2-"+Guid.NewGuid().ToString("N"));
        string project=Path.Combine(root,"project"),output=Path.Combine(root,"out");
        try
        {
            Directory.CreateDirectory(Path.Combine(project,"romfs","a"));
            File.WriteAllBytes(Path.Combine(project,"romfs","a","0"),[1,2,3]);
            File.WriteAllText(Path.Combine(project,"3ds-progressive-history.json"),"{}");
            string Snapshot(string dir)=>string.Join("|",Directory.EnumerateFileSystemEntries(dir,"*",SearchOption.AllDirectories).Order(StringComparer.Ordinal)
                .Select(p=>p+"="+(File.Exists(p)?Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))):"dir")));
            string before=Snapshot(project);
            var d=Sample();
            string path=Path.Combine(output,"perfil"+ProfileV2.Extension);
            ProfileV2.Save(d,path);
            var loaded=ProfileV2.Load(path);
            ProfileV2.Write(loaded);
            check(Snapshot(project)==before,"Files_ProjectUntouched");
            check(Directory.GetFiles(output).Select(Path.GetFileName).SequenceEqual(["perfil"+ProfileV2.Extension]),"Files_OnlyTheProfileWritten");
            check(loaded.Integrity==d.Integrity,"Files_SaveLoad");
            reject(()=>ProfileV2.Save(d,Path.Combine(output,"perfil.json")),"Files_ExtensionRequired");
            var invalid=Sample() with {Name=""};
            try{ProfileV2.Save(invalid,Path.Combine(output,"malo"+ProfileV2.Extension));}catch(ProfileV2Exception){}
            check(!File.Exists(Path.Combine(output,"malo"+ProfileV2.Extension))&&!File.Exists(Path.Combine(output,"malo"+ProfileV2.Extension+".tmp")),"Files_InvalidNotWritten");
        }
        finally{try{Directory.Delete(root,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
}
