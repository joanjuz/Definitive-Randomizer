using System.IO;
using System.Text.Json.Nodes;
using pk3DS.Core;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using static ProfileSecondaryChecks;

/// <summary>
/// The two runner changes the official catalog needs (P2.2-C), on synthetic projects:
/// <list type="bullet">
/// <item><c>pickup.randomize</c> without <c>Rates</c>/<c>Rows</c> keeps the project's rows and probabilities and only draws the items; with
/// them nothing changes.</item>
/// <item>The mints pickup, field items and shops need are checked right before their unit when an earlier selected unit is
/// <c>patch.nature-mints</c>; otherwise when planning.</item>
/// </list>
/// </summary>
internal static class OfficialCatalogRuntimeChecks
{
    internal static async Task Run(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS,GameVersion.SM,GameVersion.USUM})await Pickup(check,version);
        await PickupKeepsProjectTable(check);
        await DeferredMints(check);
        RealCatalog(check);
    }

    /// <summary>The folder of the catalog in the repository: from the runner's folder or the working folder upwards.</summary>
    internal static string? CatalogFolder()
    {
        foreach(string start in new[]{AppContext.BaseDirectory,Directory.GetCurrentDirectory()})
            for(var dir=new DirectoryInfo(start);dir is not null;dir=dir.Parent)
            {
                string folder=Path.Combine(dir.FullName,"profiles","official");
                if(File.Exists(Path.Combine(folder,OfficialCatalog.ManifestFile)))return folder;
            }
        return null;
    }

    /// <summary>
    /// The real catalog (P2.2-C, OF-03; P2.2-I, the eight profiles of 2026.12-of05): it loads with the strict reader and its SHA-256; every
    /// document has a deterministic identity, a per-run seed, is under 4 MiB, without game content and with derived seeds; OF-03 keeps its
    /// P2.2-F calibration; Soft and Hard carry their BST rows and Move Power tables; OF-04 and OF-05 carry Player Level Caps only in X/Y and
    /// USUM; the reduced families name their pieces; every title selects its document. Plans and applications on real extractions are the
    /// evidence of the authoring tool and of the manager, outside the repository.
    /// </summary>
    private static void RealCatalog(Action<bool,string> check)
    {
        string? folder=CatalogFolder();
        check(folder is not null,"Real catalog: profiles/official is found");
        if(folder is null)return;
        var catalog=OfficialCatalog.Load(folder);
        var profiles=OfficialCatalogAuthoring.Profiles;
        // The 3DS families come from 2026.12-of09; the catalog is versioned by its last families, Nintendo DS; Sword/Shield and DS are checked by their own authoring.
        SwitchOfficialAuthoring.Check(check);NdsOfficialAuthoring.Check(check);
        check(catalog.Manifest.CatalogVersion==NdsOfficialAuthoring.CatalogVersion&&catalog.Manifest.Profiles.Select(p=>p.Key).SequenceEqual(profiles.Select(p=>p.Key)),
            "Real catalog: "+NdsOfficialAuthoring.CatalogVersion+" with "+string.Join(", ",profiles.Select(p=>p.Key))+" ("+string.Join(", ",catalog.Manifest.Profiles.Select(p=>p.Key))+")");
        // P2.2-K (D-06): Soft below Standard and Standard below Hard in every BST row.
        (int Min,int Max)[] standard=[(180,320),(220,380),(280,450),(320,500),(380,560),(420,680)];
        check(OfficialCatalogAuthoring.Soft.Bst!.Zip(standard).All(x=>x.First.MinBst<=x.Second.Min&&x.First.MaxBst<x.Second.Max)&&
            OfficialCatalogAuthoring.Hard.Bst!.Zip(standard).All(x=>x.First.MinBst>x.Second.Min&&x.First.MaxBst>x.Second.Max),"Real catalog: Soft below Standard below Hard in the six BST rows");
        foreach(var profile in profiles)
        {
            var entry=catalog.Manifest.Profiles.SingleOrDefault(p=>p.Key==profile.Key);
            if(entry is not null)entry=entry with{Families=[..entry.Families.Where(f=>SwitchOfficialAuthoring.Published(f.Family))],
                Addons=[..entry.Addons.Select(a=>a with{Families=[..a.Families.Where(SwitchOfficialAuthoring.Published)]}).Where(a=>a.Families.Length>0)]};
            check(entry is not null&&entry.Name==profile.Name&&entry.Families.Select(f=>f.Family).SequenceEqual(["XY","ORAS","SM","USUM"])&&
                entry.Families.All(f=>f.Status==profile.Families[f.Family].Status&&f.Missing.SequenceEqual(profile.Families[f.Family].Missing))&&
                entry.Families.SelectMany(f=>f.Documents).Select(d=>d.File).SequenceEqual(profile.Docs.Select(d=>d.File)),
                "Real catalog: "+profile.Key+" "+profile.Name+" with its documents and the status of XY, ORAS, SM and USUM");
            // P2.2-J: the add-ons and the warnings of the default selection per family.
            check(entry is not null&&entry.Addons.Select(a=>(a.Key,a.Name,string.Join(",",a.Families),string.Join("|",a.Warnings))).SequenceEqual(profile.Addons.Select(a=>(a.Key,a.Name,string.Join(",",a.Families),string.Join("|",a.Warnings))))&&
                entry.Families.All(f=>(f.Warnings??[]).SequenceEqual(profile.FamilyWarnings.GetValueOrDefault(f.Family)??[])),
                "Real catalog: "+profile.Key+" add-ons ("+string.Join(", ",profile.Addons.Select(a=>a.Key))+") and family warnings");
            foreach(var doc in profile.Docs)Document(check,folder,catalog,profile,doc,entry!.Families.SelectMany(f=>f.Documents).Single(e=>e.File==doc.File));
            foreach(var (title,id) in Ids)
                check(catalog.Select(profile.Key,profile.Docs.Single(d=>d.Titles.Contains(title)).Family,id,[]).Entry.File==profile.Docs.Single(d=>d.Titles.Contains(title)).File,
                    "Real catalog: "+profile.Key+" title "+title+" selects its document");
        }
    }
    private static readonly (string Title,ulong Id)[] Ids=[("X",0x0004000000055D00UL),("Y",0x0004000000055E00UL),("OR",0x000400000011C400UL),("AS",0x000400000011C500UL),
        ("S",0x0004000000164800UL),("M",0x0004000000175E00UL),("US",0x00040000001B5000UL),("UM",0x00040000001B5100UL)];

    private static void Document(Action<bool,string> check,string folder,OfficialCatalog catalog,OfficialCatalogAuthoring.Profile profile,OfficialCatalogAuthoring.Doc doc,OfficialDocumentEntry entry)
    {
        string path=Path.Combine(folder,doc.File);
        var full=catalog.Documents[doc.File];
        // The checks of each profile are on its default selection; the add-ons are checked apart.
        var d=full with {Operations=full.Operations.Where(o=>entry.Default.Contains(o.Id)).ToArray()};
        Addons(check,full,entry,profile,doc);
        bool gen7=doc.Family is "SM" or "USUM";
        check(new FileInfo(path).Length<ProfileV2.MaxBytes&&d.Id==OfficialCatalog.ProfileId(profile.Key,doc.File)&&d.Seed.Policy==ProfileV2.PerRun&&catalog.Official(full) is not null&&
            d.Generator.Version==profile.GeneratorOf(doc.Family)&&d.Description==OfficialCatalogAuthoring.Description(profile,doc),
            doc.File+": under 4 MiB, deterministic identity, per-run seed, generator "+profile.GeneratorOf(doc.Family)+", its description, listed by the catalog");
        check(OfficialCatalogAuthoring.ContentFindings(full) is {Count:0},doc.File+": configuration, identities, fingerprints and positions only "+string.Join(" | ",OfficialCatalogAuthoring.ContentFindings(full)));
        // H-01: only the Gen7 TM, tutor and shop drafts keep their recorded seed.
        check(full.Operations.All(o=>o.Rng.Mode!=ProfileOperationRegistry.RngExplicit||gen7&&o.Type is "machines.randomize" or "tutors.randomize" or "shops.randomize")&&full.Operations.All(o=>o.Type!="pickup.randomize"||o.Config["Rates"] is null&&o.Config["Rows"] is null),
            doc.File+": derived seeds and pickup without Rates or Rows");
        var types=d.Operations.Select(o=>o.Type).ToHashSet();
        check(types.Contains("evolutions.remove-trade"),doc.File+": no trade evolutions");
        ProfileV2Operation? Op(string type)=>d.Operations.SingleOrDefault(o=>o.Type==type);
        switch(profile.Key)
        {
            case "OF-03":
                check(doc.Family!="USUM"||types.Contains("patch.move-relearner")&&Op("statics.totem-level-caps")?.Config["Rules"] is JsonArray {Count:1} rules&&
                    rules[0]!["Id"]!.GetValue<int>()==162&&rules[0]!["LevelCap"]!.GetValue<int>()==53,doc.File+": USUM with the relearner and one totem cap, Ribombee (static 162) at 53");
                check(doc.Family=="USUM"||!types.Contains("statics.totem-level-caps"),doc.File+": no totem caps outside USUM");
                Curve(check,path,d,doc,OfficialCatalogAuthoring.Standard);
                break;
            case "OF-04" or "OF-05":
                Curve(check,path,d,doc,profile.Key=="OF-04"?OfficialCatalogAuthoring.Soft:OfficialCatalogAuthoring.Hard);
                check(types.Contains("patch.player-level-caps")==(doc.Family is "XY" or "USUM"),doc.File+": Player Level Caps only in X/Y and USUM");
                if(types.Contains("patch.player-level-caps"))Caps(check,Op("patch.player-level-caps")!,doc,profile.Key=="OF-05");
                check(types.Contains("patch.catch-zones")==(doc.Family is "XY" or "ORAS"),doc.File+": Catch Zones only in Gen6");
                check(types.Contains("patch.rare-candy")==(doc.Family=="USUM"||doc.Source=="OR")&&types.Contains("patch.persistent-items")==(doc.Family is "XY" or "USUM"),
                    doc.File+": Rare Candy and Persistent Items where they are supported");
                break;
            case "OF-01" or "OF-06":
                var controls=Op("trainers.randomize")?.Config["Controls"];
                check(controls?["CHK_RandomPKM"]?.GetValue<int>()==0&&controls["CB_Moves"]?.GetValue<int>()==0&&controls["CHK_BetterMovesets"]?.GetValue<int>()==1,
                    doc.File+": trainers keep their species and get Better Movesets (D-10)");
                check(profile.Key=="OF-01"||Op("encounters.randomize")?.Config["Options"]?["Progressive"]?.GetValue<int>()==1,doc.File+": OF-06 has Progressive wild encounters");
                check(profile.Key=="OF-01"||types.Contains("shops.presets")==(doc.Family is "XY" or "ORAS"),doc.File+": OF-06 sells Rare Candy and EV items in Gen6 shops");
                break;
            case "OF-02" or "OF-07":
                check(types.Contains("machines.randomize")&&types.Contains("trainers.randomize")&&types.Contains("encounters.randomize"),doc.File+": random TMs, trainers and wild encounters");
                check(types.Contains("tutors.randomize")==(doc.Family is "ORAS" or "USUM"),doc.File+": random tutors in ORAS and USUM");
                check(!gen7||d.Description.Contains("(H-01)",StringComparison.Ordinal)&&catalog.Select(profile.Key,doc.Family,OfficialCatalog.Titles.Where(t=>t.Value.Title==doc.Titles[0]).Select(t=>(ulong?)t.Key).FirstOrDefault(),[]) is var chosen&&chosen.Warnings.Any(w=>w.Contains("(H-01)",StringComparison.Ordinal)),
                    doc.File+": the description and the manifest warn that Gen7 drafts keep their recorded seed (H-01)");
                check(profile.Key=="OF-02"||types.Contains("moves.randomize")&&types.Contains("personal.randomize")&&types.Contains("evolutions.randomize"),doc.File+": OF-07 randomizes moves, Pokémon and evolutions");
                break;
            case "OF-09" or "OF-10":
                // P2.4: OF-01 or OF-07 with the inverse type chart as the last default operation.
                check(d.Operations.Last() is {Type:"record.edit"} chart&&chart.Config["Kind"]?.GetValue<string>()=="typechart",doc.File+": the inverse type chart is the last operation");
                break;
            case "OF-08":
                check(types.Contains("moves.metronome")&&types.Contains("level-up-moves.metronome")&&Op("trainers.randomize")?.Config["Controls"]?["CB_Moves"]?.GetValue<int>()==3&&
                    Op("trainers.randomize")?.Config["Controls"]?["CHK_RandomPKM"]?.GetValue<int>()==1&&types.Contains("encounters.randomize"),doc.File+": Metronome moves over random species");
                break;
        }
        check(profile.Key is "OF-03" or "OF-04" or "OF-05"||!File.ReadAllText(path).Contains("\\u0022StoryGuard\\u0022:true",StringComparison.Ordinal),doc.File+": no story guard outside the progressive profiles");
    }

    /// <summary>
    /// The player's caps. OF-04 carries the aces of the clean game; OF-05, those the trainer engine gives each boss at +10 % (P2.2-K, checked by the
    /// authoring against the applied trainers). In USUM a trial never caps above the next boss in either of them (P2.3 for OF-04).
    /// </summary>
    private static void Caps(Action<bool,string> check,ProfileV2Operation op,OfficialCatalogAuthoring.Doc doc,bool scaled)
    {
        int[] caps=doc.Family=="XY"?op.Config["Parameters"]!["Caps"]!.GetValue<string>().Split(',').Select(int.Parse).ToArray():
            op.Config["Settings"]!["Table"]!["Entries"]!.AsArray().Select(e=>e!["Cap"]!.GetValue<int>()).ToArray();
        // X/Y: the aces at the engine's rounding (truncated). USUM: the story guard also moves Guzma, Lusamine and Gladion.
        int[] expected=doc.Family=="XY"?GameXYPlayerCapsService.OriginalAces.Select(a=>scaled?(int)(a*1.10m):a).ToArray():
            scaled?[14,17,24,26,29,30,40,42,46,48,48,59,60,60,60,60,62,62,62,62,66]:[14,16,24,26,28,28,40,41,41,44,47,59,60,60,60,60,60,60,60,60,60];
        check(caps.SequenceEqual(expected),doc.File+": player caps "+(scaled?"equal to the +10 % aces":"of the clean game")+" ("+string.Join(", ",caps)+")");
    }

    /// <summary>P2.2-J: what each add-on adds in the document, or the variant it composes (D-05).</summary>
    private static void Addons(Action<bool,string> check,ProfileV2Document d,OfficialDocumentEntry entry,OfficialCatalogAuthoring.Profile profile,OfficialCatalogAuthoring.Doc doc)
    {
        string[] Types(string addon)=>entry.Addons.SingleOrDefault(a=>a.Addon==addon)?.Operations.Select(id=>d.Operations.Single(o=>o.Id==id).Type).ToArray()??[];
        var applicable=profile.Addons.Where(a=>a.Families.Contains(doc.Family)).Select(a=>a.Key).ToArray();
        // Every combination the manifest allows keeps its recorded preconditions: no add-on changes bytes a later operation records,
        // unless that one is its own variant or the two add-ons are incompatible.
        var addonOf=entry.Addons.SelectMany(a=>a.Operations.Select(id=>(id,a.Addon))).Concat(entry.Variants.SelectMany(v=>v.Options.Select(o=>(o.Operation,o.Addons[0]))))
            .ToDictionary(x=>x.Item1,x=>x.Item2,StringComparer.Ordinal);
        var clashes=OfficialCatalogAuthoring.Clashes(d.Operations,addonOf,entry.Variants,k=>profile.Addons.Single(a=>a.Key==k).Conflicts).ToArray();
        check(clashes.Length==0,doc.File+": no add-on breaks a precondition another selection records "+string.Join(" | ",clashes));
        check(entry.Addons.Select(a=>a.Addon).Concat(entry.Variants.SelectMany(v=>v.Options.SelectMany(o=>o.Addons))).Distinct().Order(StringComparer.Ordinal).SequenceEqual(applicable.Order(StringComparer.Ordinal)),
            doc.File+": operations for every add-on of "+doc.Family+" ("+string.Join(", ",applicable)+")");
        foreach(string key in applicable)
        {
            var types=Types(key);
            bool ok=key switch
            {
                "catch-zones"=>types.SequenceEqual(["patch.catch-zones"]),
                "shiny-boost"=>types.SequenceEqual(["patch.shiny-rate"])&&d.Operations.Single(o=>o.Type=="patch.shiny-rate").Config["Settings"]?["Rerolls"]?.GetValue<int>()==4,
                "player-level-caps"=>types.SequenceEqual(["patch.player-level-caps"]),
                "gen7-machines-shops"=>types.Contains("machines.randomize")&&types.Contains("shops.randomize")&&types.Contains("tutors.randomize")==(doc.Family=="USUM"),
                "qol" when doc.Family=="USUM"=>types.Length>0&&entry.Variants.Any(v=>d.Operations.Single(o=>o.Id==v.Base).Type=="tutors.randomize"&&v.Options.Single().Addons.SequenceEqual(["qol"]))&&
                    types.Contains("patch.persistent-items"),
                "qol"=>types.Length>0&&types.All(t=>t.StartsWith("patch.",StringComparison.Ordinal))&&types.Contains("patch.persistent-items")==(doc.Family is "XY" or "USUM"),
                // P2.4: the inverse type chart, alone and last.
                "inverse"=>types.SequenceEqual(["record.edit"])&&d.Operations.Last(o=>entry.Addons.Single(a=>a.Addon==key).Operations.Contains(o.Id)||entry.Default.Contains(o.Id)) is var last&&
                    last.Config["Kind"]?.GetValue<string>()=="typechart",
                "random-species"=>entry.Variants.Count(v=>v.Options.Any(o=>o.Addons.SequenceEqual(["random-species"])))==1&&d.Operations.Single(o=>o.Id==entry.Variants[0].Options[0].Operation) is var v&&v.Type=="trainers.randomize"&&
                    v.Config["Controls"]?["CHK_RandomPKM"]?.GetValue<int>()==1&&v.Config["Controls"]?["CHK_BST"]?.GetValue<int>()==1&&v.Conflicts.Contains(entry.Variants[0].Base),
                _=>false,
            };
            check(ok,doc.File+": add-on "+key+" ("+string.Join(", ",types)+")");
        }
    }

    /// <summary>A progressive curve: wild and trainer BST rows, level-up caps with its Move Power table, the same table in the trainer template, and the Gen7 story guard.</summary>
    private static void Curve(Action<bool,string> check,string path,ProfileV2Document d,OfficialCatalogAuthoring.Doc doc,OfficialCatalogAuthoring.Curve curve)
    {
        var rows=curve.Bst is null?new[]{("3",320,500),("4",380,560),("5",420,680)}:curve.Bst.Select((b,i)=>(i.ToString(),b.MinBst,b.MaxBst)).ToArray();
        bool Rows(JsonObject? o)=>o is not null&&rows.All(r=>o["BST."+r.Item1+".MinBST"]?.GetValue<int>()==r.Item2&&o["BST."+r.Item1+".MaxBST"]?.GetValue<int>()==r.Item3);
        check(Rows(d.Operations.Single(o=>o.Type=="encounters.randomize").Config["Options"]?.AsObject())&&Rows(d.Operations.Single(o=>o.Type=="trainers.randomize").Config["Controls"]?.AsObject()),
            doc.File+": wild and trainer BST rows of the "+curve.Name+" curve");
        var table=OfficialCatalogAuthoring.PowerTable(curve);
        check(d.Operations.Single(o=>o.Type=="level-up-moves.randomize").Config["Settings"]?["PowerCaps"] is JsonArray caps&&
            ThreeDS.Progressive.Services.LevelUpPowerCaps.FromJson(caps).SequenceEqual(table),doc.File+": level-up moves capped with the "+curve.Name+" Move Power table");
        var trainers=d.Operations.Single(o=>o.Type=="trainers.randomize");
        var template=trainers.Config["TemplateSha256"]?.GetValue<string>() is {} sha&&d.Embedded.TryGetValue(sha,out var content)?JsonNode.Parse(content.Text):null;
        var ranges=template?["MovePower"]?["Ranges"]?.AsArray().Select(r=>new pk3DS.Core.Randomizers.TrainerMovePowerRange(r!["MinLevel"]!.GetValue<int>(),r["MaxLevel"]!.GetValue<int>(),r["MinPower"]!.GetValue<int>(),r["MaxPower"]!.GetValue<int>())).ToArray();
        check(ranges is not null&&ranges.SequenceEqual(table),doc.File+": the trainer template carries the "+curve.Name+" Move Power table");
        bool gen7=doc.Family is "SM" or "USUM";
        // The trainer template is embedded as text: the field appears escaped in the document.
        check(File.ReadAllText(path).Contains("\\u0022StoryGuard\\u0022:true",StringComparison.Ordinal)==gen7,doc.File+": the story guard only in Gen7");
    }

    private static void SetupPickup(Fixture f){ModuleChecks.CreateArchives(f);HistoryCaptureChecks.SetupPickup(f);}
    private static ProfileV2Document Without(ProfileV2Document d,params string[] keys)=>Configure(d,c=>{foreach(string k in keys)c.Remove(k);});

    private static async Task Pickup(Action<bool,string> check,GameVersion version)
    {
        string label="Pickup "+version+": ";
        using var a=Project(version,SetupPickup);using var b=Project(version,SetupPickup);using var c=Project(version,SetupPickup);using var r=Project(version,SetupPickup);
        {var e=new GamePickupService(Open(a));e.Apply(e.Preview(e.Randomize(e.Read(),Seed(41))));}
        var recorded=FromHistory(Open(a));
        check(recorded.Operations.Length==1&&recorded.Operations[0].Config["Rates"] is JsonArray&&recorded.Operations[0].Config["Rows"] is not null,label+"the history still records Rows and Rates");
        var (code,message)=await Try(recorded,b);
        check(code is null&&Same(Files(Open(a)),Files(Open(b))),label+"a document with Rates gives the bytes of the recorded run ["+(code??"ran")+" "+message+"]"+Differs(Files(Open(a)),Files(Open(b))));
        var bare=Without(recorded,"Rates","Rows");
        check(ProfileV2.Read(ProfileV2.Write(bare)).Operations[0].Config["Rates"] is null,label+"a document without Rates and Rows is valid Profile V2");
        (code,message)=await Try(bare,c);
        check(code is null&&Same(Files(Open(a)),Files(Open(c))),label+"without Rates and Rows the project keeps its table and only the items are drawn ["+(code??"ran")+" "+message+"]"+Differs(Files(Open(a)),Files(Open(c))));
        var before=Files(Open(r));string journal=HistorySha(Open(r));
        (code,_)=await Try(Without(recorded,"Rates"),r);
        check(code=="config-invalid"&&Same(before,Files(Open(r)))&&journal==HistorySha(Open(r)),label+"Rows without Rates is refused ["+(code??"ran")+"]");
        (code,_)=await Try(Configure(bare,o=>o["ManualItems"]=new JsonArray(new JsonObject{["Row"]=new GamePickupService(Open(r)).Read().Count,["Item"]=1})),r);
        check(code=="executor-incompatible"&&Same(before,Files(Open(r)))&&journal==HistorySha(Open(r)),label+"without Rates a manual item is checked against the project's rows ["+(code??"ran")+"]");
    }

    /// <summary>Gen7: a project whose probabilities differ from the ones the profile was recorded with keeps its own.</summary>
    private static async Task PickupKeepsProjectTable(Action<bool,string> check)
    {
        using var a=Project(GameVersion.USUM,SetupPickup);using var b=Project(GameVersion.USUM,SetupPickup);
        {var e=new GamePickupService(Open(a));e.Apply(e.Preview(e.Randomize(e.Read(),Seed(43))));}
        var recorded=FromHistory(Open(a));
        // Other probabilities in the target project, as a hand edit would leave them.
        {var e=new GamePickupService(Open(b));var rows=e.Read();rows[0].Rates=[40,40,40,40,40,40,40,40,40,40];rows[1].Rates=[60,60,60,60,60,60,60,60,60,60];e.Apply(e.Preview(rows));}
        var own=new GamePickupService(Open(b)).Read().Select(x=>x.Rates.ToArray()).ToArray();
        var (code,message)=await Try(Without(recorded,"Rates","Rows"),b);
        var after=new GamePickupService(Open(b)).Read();var drawn=new GamePickupService(Open(a)).Read();
        check(code is null&&after.Count==own.Length&&after.Select((x,i)=>x.Rates.SequenceEqual(own[i])).All(x=>x),"Pickup USUM: without Rates the project's own probabilities are kept ["+(code??"ran")+" "+message+"]");
        check(code is null&&after.Select(x=>x.Item).SequenceEqual(drawn.Select(x=>x.Item)),"Pickup USUM: the items are the ones the same seed draws");
        (code,message)=await Try(recorded,b);
        check(code is null&&new GamePickupService(Open(b)).Read().Select((x,i)=>x.Rates.SequenceEqual(drawn[i].Rates)).All(x=>x),"Pickup USUM: with Rates the recorded probabilities are written, as before ["+(code??"ran")+" "+message+"]");
    }

    /// <summary>The three units that may need the mints, each recorded after the mint installer on a synthetic USUM project.</summary>
    private static IEnumerable<(string Label,string Type,Action<Fixture> Setup,Action<GameProjectSession> Apply)> MintUnits()
    {
        yield return ("pickup","pickup.randomize",f=>{ProfileAddonChecks.Mints(f);HistoryCaptureChecks.SetupPickup(f);},
            s=>{var e=new GamePickupService(s){MintInclusion=true};e.Apply(e.Preview(e.Randomize(e.Read(),Seed(44))));});
        yield return ("field items","field-items.randomize",f=>{FieldItems7Setup(f);ProfileAddonChecks.Mints(f);},
            s=>{var e=new GameFieldItemsService(s){MintInclusion=true};var o=Options(e,("ExcludeKey",1));
                e.Apply(Enumerable.Range(11,64).Select(n=>e.Preview(o,All(e),Seed(n))).First(p=>p.Changes.Count>0));});
        yield return ("shops","shops.randomize",MintsAndShop,
            s=>{var e=new GameMartService(s){MintInclusion=true};e.RandomizeShops(false,false,true,45,Pool);e.Apply(e.Prepare());});
    }

    /// <summary>The USUM shop of <see cref="UsumShopSetup"/> and the mints of <see cref="ProfileAddonChecks.Mints"/>, with static.crr crediting Bag.cro and Shop.cro as <see cref="ProfileAddonChecks.MintsInventory"/> does.</summary>
    private static void MintsAndShop(Fixture f)
    {
        UsumShopSetup(f);
        byte[] shop=File.ReadAllBytes(Path.Combine(f.Game.RomFS,"Shop.cro"));
        ProfileAddonChecks.Mints(f);
        File.WriteAllBytes(Path.Combine(f.Game.RomFS,"Shop.cro"),shop);
        byte[] bag=File.ReadAllBytes(Path.Combine(f.Game.RomFS,"Bag.cro"));
        byte[] crr=new byte[0x400];BitConverter.GetBytes(0x380).CopyTo(crr,0x350);BitConverter.GetBytes(2).CopyTo(crr,0x354);
        File.WriteAllBytes(Path.Combine(f.Game.RomFS,".crr","static.crr"),CroIntegrity.RebuildCrr(crr,[bag,shop]));
    }

    private static async Task DeferredMints(Action<bool,string> check)
    {
        bool fail=false;
        using var scope=ProfileAddonSeam.Use(new(Mints:bytes=>fail?throw new InvalidDataException("Ejecutable no reconocido (prueba)."):ProfileAddonChecks.SyntheticMintIdentity(bytes)));
        foreach(var (name,type,setup,apply) in MintUnits())
        {
            string label="Mints "+name+": ";
            using var a=Project(GameVersion.USUM,setup);
            {var s=Open(a);var m=new UsumNatureMintService(s,ProfileAddonChecks.SyntheticMintIdentity);m.Apply(m.Inspect());}
            apply(Open(a));
            var d=FromHistory(Open(a));
            check(d.Operations.Select(o=>o.Type).SequenceEqual(["patch.nature-mints",type])&&Mints(d.Operations[1]),label+"the profile installs the mints and then uses them ("+string.Join(", ",d.Operations.Select(o=>o.Type))+")");
            if(d.Operations.Length!=2)continue;
            var unit=d.Operations[1];

            using(var b=Project(GameVersion.USUM,setup))
            {
                var plan=ProfileRunner.Plan(d,Open(b),new());
                check(plan.Executable,label+"it plans on a project without mints when the profile installs them earlier"+Why(plan));
                var (code,message)=await Try(d,b);
                check(code is null&&Same(Files(Open(a)),Files(Open(b))),label+"it applies with the bytes of the two editors ["+(code??"ran")+" "+message+"]"+Differs(Files(Open(a)),Files(Open(b))));
            }
            using(var c=Project(GameVersion.USUM,setup))
            {
                var before=Files(Open(c));
                var alone=With(d,unit with {After=[],DependsOn=null});
                var plan=ProfileRunner.Plan(alone,Open(c),new());
                check(!plan.Executable&&plan.Problems.Any(p=>p.Code=="executor-incompatible"),label+"without the installer earlier in the plan, it is still refused when planning"+Why(plan));
                plan=ProfileRunner.Plan(d,Open(c),new(){Selection=[unit.Id]});
                check(!plan.Executable&&plan.Problems.Any(p=>p.Code is "executor-incompatible" or "selection-invalid"),label+"with the installer in the profile but not selected, it is refused when planning"+Why(plan));
                check(Same(before,Files(Open(c))),label+"planning writes nothing");
            }
            foreach(var (when,expected,what) in new[]{("replanned",(string?)null,"the installation fails"),("unit","executor-incompatible","the mints are not there after the installer")})
                using(var g=Project(GameVersion.USUM,setup))
                {
                    var before=Files(Open(g));string journal=HistorySha(Open(g));string? code=null;
                    var s=Open(g);
                    try
                    {
                        var plan=ProfileRunner.Plan(d,s,new(){Probe=p=>{if(p==when)fail=true;}});
                        await ProfileRunner.ExecuteAsync(plan,s);
                    }
                    catch(ProfileRunException e){code=e.Code;}
                    finally{fail=false;}
                    check((expected is null?code is not null:code==expected)&&Same(before,Files(Open(g)))&&journal==HistorySha(Open(g)),label+"when "+what+", the unit writes nothing ["+(code??"ran")+"]");
                }
        }
    }

    private static bool Mints(ProfileV2Operation op)=>op.Config["IncludeMints"] is {} m?m.GetValue<bool>():
        op.Config["Steps"] is JsonArray steps&&steps.Any(s=>s?["IncludeMints"] is {} x&&x.GetValue<bool>());
}
