using ThreeDS.Progressive;
using System.IO;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>
/// The code mechanics of the 3DS games on real files: a small copy of the extraction (the large archives are left empty, the source is only read) gets each
/// one through its editor, is read again, keeps its CRO and CRR right, and the profile made from its history gives the same files on another copy.
/// </summary>
internal static class Mechanics3dsRealChecks
{
    private const long Small=12*1024*1024;
    private static readonly (string Key,string Section,Func<GameProjectSession,IProjectEditor> Open)[] All=
    [
        ("persistent","PersistentItems",s=>new GamePersistentItemsService(s)),
        ("candy","RareCandyMultiUse",s=>new GameRareCandyMultiUseService(s)),
    ];
    internal static void Run(string source,string output,string[] parts,Action<bool,string> check)
    {
        output=Path.GetFullPath(output);if(Directory.Exists(output))throw new IOException("La carpeta de salida debe ser nueva.");
        foreach(string part in parts)if(part is not ("caps" or "relearner" or "purchase" or "mints" or "badges" or "tweaks" or "tweaks-mix" or "secret" or "teams" or "teams-mix")&&All.All(a=>a.Key!=part))throw new ArgumentException("Parte desconocida: "+part);
        string game=Path.GetFileName(Path.TrimEndingDirectorySeparator(source));int n=0;
        GameProjectSession Copy(){string to=Path.Combine(output,"copia"+n++);Thin(source,to);return GameProjectSession.Open(to,false);}
        foreach(var mechanic in All.Where(a=>parts.Length==0||parts.Contains(a.Key)))
        {
            var project=Copy();string tag=game+" · "+mechanic.Key+": ";
            check(ProjectFeatureAvailability.Supports(project,mechanic.Section),tag+"the section is offered");
            var before=Files(project);var editor=mechanic.Open(project);var on=EditorValues.Flatten(editor.RandomOptions);
            var proposal=editor.Preview(on,[1]);check(proposal.Changes.Count>0&&Same(Files(project),before),tag+"the preview writes nothing ("+proposal.Changes.Count+" changes)");
            editor.Apply(proposal);project=GameProjectSession.Open(project.ProjectRoot,false);var after=Files(project);
            check(!Same(after,before)&&EditorValues.Flatten(mechanic.Open(project).Read(1)).All(v=>v.Value==on[v.Key]),tag+"it is read as installed in "+string.Join(", ",after.Where(f=>before[f.Key]!=f.Value).Select(f=>f.Key)));
            if(mechanic.Key=="candy"&&!project.GameConfiguration.ORAS&&project.Generation==6&&Environment.GetEnvironmentVariable("MECHANICS_KEEP") is {Length:>0} keep)
                File.Copy(Path.Combine(project.GameConfiguration.RomFS,"DllBag.cro"),Path.Combine(keep,game+"-candy-DllBag.cro"),true);
            check(mechanic.Open(project).Preview(on,[1]).Changes.Count==0,tag+"installing it again changes nothing");
            check(new GameCroIntegrityService(project).Preview(true).Changes.Count==0,tag+"the CRO hashes and static.crr are right");
            // The profile of its history on a clean copy.
            var profile=ProfileV2FromHistory.FromProject(project.History,new(DateTime.UtcNow,mechanic.Key,AppVersion:"1.1.0-preview.12"));
            var other=Copy();var plan=ProfileRunner.Plan(profile.Document,other,new());check(plan.Executable,tag+"the profile of its history can run "+string.Join(" | ",plan.Problems.Select(p=>p.Code+": "+p.Message)));
            var report=ProfileRunner.ExecuteAsync(plan,other).GetAwaiter().GetResult();check(Same(Files(GameProjectSession.Open(other.ProjectRoot,false)),after),tag+"the profile gives the same files ("+report.Units.Count+" operation)");
            if(mechanic.Key!="persistent")
            {
                var off=on.ToDictionary(v=>v.Key,_=>0);var remover=mechanic.Open(project);remover.Apply(remover.Preview(off,[1]));project=GameProjectSession.Open(project.ProjectRoot,false);
                check(EditorValues.Flatten(mechanic.Open(project).Read(1)).All(v=>v.Value==0)&&new GameCroIntegrityService(project).Preview(true).Changes.Count==0,tag+"it can be removed");
            }
        }
        if((parts.Length==0||parts.Contains("relearner"))&&ProjectFeatureAvailability.Supports(Copy(),"UsumRelearner"))
        {
            var project=Copy();string tag=game+" · relearner: ";var before=Files(project);var service=new GameUsumRelearnerService(project);
            var preview=service.PrepareAsync(_=>{}).GetAwaiter().GetResult();check(preview.Files.Count>0&&Same(Files(project),before),tag+"the preview writes nothing · "+string.Join(", ",preview.Files.Select(f=>Path.GetFileName(f.Path))));
            service.Apply(preview);project=GameProjectSession.Open(project.ProjectRoot,false);var after=Files(project);
            check(new GameUsumRelearnerService(project).PrepareAsync(_=>{}).GetAwaiter().GetResult().Files.Count==0,tag+"it is read as installed");
            var profile=ProfileV2FromHistory.FromProject(project.History,new(DateTime.UtcNow,"relearner",AppVersion:"1.1.0-preview.12"));var other=Copy();
            var plan=ProfileRunner.Plan(profile.Document,other,new());check(plan.Executable,tag+"the profile can run "+string.Join(" | ",plan.Problems.Select(p=>p.Message)));
            ProfileRunner.ExecuteAsync(plan,other).GetAwaiter().GetResult();check(Same(Files(GameProjectSession.Open(other.ProjectRoot,false)),after),tag+"the profile gives the same files");
            RestorePoints.Undo(project.History,project.ProjectRoot,RestorePoints.LatestUndoable(project.History,project.ProjectRoot)!.Id);check(Same(Files(project),before),tag+"undo gives the original files");
        }
        if(parts.Length==0||parts.Contains("badges"))
        {
            var project=Copy();string tag=game+" · badge shop: ";var before=Files(project);var stages=BadgeShopView.Stages(project);var groups=BadgeShopView.Groups(project);int count=stages.Count;
            check(groups.Count==3&&groups.Sum(g=>g.Items.Count)>=20&&groups[0].Items.Count==6&&BadgeShopView.Sold(project) is null,tag+groups.Sum(g=>g.Items.Count)+" products in three groups, none sold at first");
            string first="7,4,-1",second=$"2,4,{count-1}";
            foreach(string wanted in new[]{first,second})
            {
                BadgeShopView.Apply(project,wanted);project=GameProjectSession.Open(project.ProjectRoot,false);int[] badges=pk3DS.Core.BDSP.BdspBadgeShop.Parse(wanted,groups);var now=BadgeShopView.Stages(project);
                check(BadgeShopView.Sold(project)==wanted&&Enumerable.Range(0,count).All(s=>now[s].Take(stages[s].Length).SequenceEqual(stages[s])&&now[s].Skip(stages[s].Length).Order().SequenceEqual(groups.Zip(badges).Where(g=>g.Second>=0&&s>=g.Second).SelectMany(g=>g.First.Items).Order())),tag+"the shops sell "+wanted+" after what they had");
                if(project.Generation==7)check(new GameCroIntegrityService(project).Preview(true).Changes.Count==0,tag+"the CRO hashes and static.crr are right");
            }
            // The rest of the shops, special and BP, as they were.
            string Rest(GameProjectSession p)=>p.Generation==6?string.Join("|",new GameMart6Service(p).ReadAllItems().Skip(count).Select(s=>string.Join(",",s))):new GameMartService(p) is var m?string.Join("|",m.RegularShops.Skip(count).Concat(m.BpShops).Select(s=>string.Join(",",s.Rows.Select(r=>r.ItemId+":"+r.Price)))):"";
            check(Rest(project)==Rest(Copy()),tag+"the other shops are the same");
            int refused=0;foreach(string bad in new[]{"3,4,-1","-1,-1,-1","1,2"})try{BadgeShopView.Apply(project,bad);}catch(ArgumentException){refused++;}check(refused==3&&BadgeShopView.Apply(project,second)=="Las tiendas ya venden eso.",tag+"what cannot be taken away is refused");
            var after=Files(project);var profile=ProfileV2FromHistory.FromProject(project.History,new(DateTime.UtcNow,"badges",AppVersion:"1.1.0-preview.12"));var other=Copy();var plan=ProfileRunner.Plan(profile.Document,other,new());
            check(plan.Executable,tag+"the profile can run "+string.Join(" | ",plan.Problems.Select(p=>p.Message)));ProfileRunner.ExecuteAsync(plan,other).GetAwaiter().GetResult();var played=Files(GameProjectSession.Open(other.ProjectRoot,false));
            var odd=after.Keys.Where(k=>!played.TryGetValue(k,out var v)||!v.Equals(after[k])).ToArray();check(odd.Length==0,tag+"the profile gives the same files "+string.Join(", ",odd));
            if(project.Generation==7)
            {
                // Purchases of one unit over the longer shops, and more products after them.
                var shop=new GameMartService(project);shop.SinglePurchaseSpecials();shop.Apply(shop.Prepare());project=GameProjectSession.Open(project.ProjectRoot,false);string path=Path.Combine(project.GameConfiguration.RomFS,"Shop.cro");var read=Gen7SinglePurchaseStock.Read(File.ReadAllBytes(path));
                shop=new GameMartService(project);shop.RegularShops[0].Rows.Add(new(shop.RegularShops[0].Rows.Count+1,50));shop.Apply(shop.Prepare());project=GameProjectSession.Open(project.ProjectRoot,false);var again=Gen7SinglePurchaseStock.Read(File.ReadAllBytes(path));
                check(read is {Offers.Count:>50}&&again is not null&&again.Offers.SequenceEqual(read.Offers)&&BadgeShopView.Stages(project)[0][^1]==50&&BadgeShopView.Sold(project)==second&&new GameCroIntegrityService(project).Preview(true).Changes.Count==0,tag+"it lives with the single purchase, in any order");
                shop=new GameMartService(project);foreach(var s in shop.RegularShops.Take(count))while(s.Rows.Count>stages[s.Index].Length)s.Rows.RemoveAt(s.Rows.Count-1);shop.Apply(shop.Prepare());project=GameProjectSession.Open(project.ProjectRoot,false);
                check(BadgeShopView.Stages(project).Zip(stages).All(p=>p.First.SequenceEqual(p.Second)),tag+"products can be taken away in the shop editor");
                for(int i=0;i<3;i++)RestorePoints.Undo(project.History,project.ProjectRoot,RestorePoints.LatestUndoable(project.History,project.ProjectRoot)!.Id);
            }
            check(Same(Files(project),after),tag+"undo gives the badge shops back");
            for(int i=0;i<2;i++)RestorePoints.Undo(project.History,project.ProjectRoot,RestorePoints.LatestUndoable(project.History,project.ProjectRoot)!.Id);check(Same(Files(project),before),tag+"undo gives the original files");
        }
        if((parts.Length==0||parts.Contains("purchase"))&&Copy().Generation==7)
        {
            var project=Copy();string tag=game+" · single purchase: ";var before=Files(project);var service=new GameMartService(project);
            service.SinglePurchaseSpecials();ushort free=(ushort)service.RegularShops[8].Rows[0].ItemId;service.SetSinglePurchaseExempt([free]);
            var preview=service.Prepare();check(preview.Changes.Count>0&&Same(Files(project),before),tag+"the preview writes nothing");
            service.Apply(preview);project=GameProjectSession.Open(project.ProjectRoot,false);var after=Files(project);
            string shop=Path.Combine(project.GameConfiguration.RomFS,"Shop.cro");var read=pk3DS.Core.Modding.Research.Gen7SinglePurchaseStock.Read(File.ReadAllBytes(shop))!;
            check(read.Offers.Count>50&&read.ExemptItems.SequenceEqual([free]),tag+"the registry holds "+read.Offers.Count+" offers and the white list");
            if(Environment.GetEnvironmentVariable("MECHANICS_KEEP") is {Length:>0} keep){File.Copy(shop,Path.Combine(keep,game+"-Shop.cro"),true);File.WriteAllText(Path.Combine(keep,game+"-registry.json"),System.Text.Json.JsonSerializer.Serialize(new{read.Location,read.Identity,read.MessageId,Offers=read.Offers,Exempt=read.Exempt.ToArray()}));}
            var again=new GameMartService(project);check(again.HasSinglePurchase&&again.Prepare().Changes.Count==0,tag+"it is read as installed");
            again.RegularShops[9].Rows[0].ItemId=again.RegularShops[8].Rows[1].ItemId;again.Apply(again.Prepare());project=GameProjectSession.Open(project.ProjectRoot,false);
            var grown=pk3DS.Core.Modding.Research.Gen7SinglePurchaseStock.Read(File.ReadAllBytes(shop))!;check(grown.Offers.Count==read.Offers.Count+1&&grown.Offers.Take(read.Offers.Count).SequenceEqual(read.Offers)&&grown.ExemptItems.SequenceEqual([free]),tag+"a later change keeps the saved purchases and adds the new offer");
            RestorePoints.Undo(project.History,project.ProjectRoot,RestorePoints.LatestUndoable(project.History,project.ProjectRoot)!.Id);check(Same(Files(project),after),tag+"undo gives the first state");
            var profile=ProfileV2FromHistory.FromProject(GameProjectSession.Open(project.ProjectRoot,false).History,new(DateTime.UtcNow,"purchase",AppVersion:"1.1.0-preview.12"));
            RestorePoints.Undo(project.History,project.ProjectRoot,RestorePoints.LatestUndoable(project.History,project.ProjectRoot)!.Id);check(Same(Files(project),before),tag+"undo gives the original files");
            var other=Copy();var plan=ProfileRunner.Plan(profile.Document,other,new());check(plan.Executable,tag+"the profile can run "+string.Join(" | ",plan.Problems.Select(p=>p.Message)));
            ProfileRunner.ExecuteAsync(plan,other).GetAwaiter().GetResult();var played=Files(GameProjectSession.Open(other.ProjectRoot,false));
            var odd=after.Keys.Where(k=>!played.TryGetValue(k,out var v)||!v.Equals(after[k])).ToArray();check(odd.Length==0,tag+"the profile gives the same files "+string.Join(", ",odd));
        }
        if((parts.Length==0||parts.Contains("mints"))&&Copy().Generation==7)
        {
            var project=Copy();string tag=game+" · mints: ";var before=Files(project);var service=new UsumNatureMintService(project);
            var preview=service.Inspect();check(preview.State==pk3DS.Core.Modding.Research.UsumMintState.NotInstalled&&preview.Proposal is not null&&Same(Files(project),before),tag+"the preview writes nothing · "+preview.Report);
            service.Apply(preview);project=GameProjectSession.Open(project.ProjectRoot,false);var state=new UsumNatureMintService(project).Inspect();
            check(state.State==pk3DS.Core.Modding.Research.UsumMintState.Installed&&project.ItemNames[114].Contains("Mint")|project.ItemNames[114].Contains("Menta"),tag+"it is read as installed ("+project.ItemNames[114]+") "+state.Report);
            string bag=Path.Combine(project.GameConfiguration.RomFS,"Bag.cro");
            if(Environment.GetEnvironmentVariable("MECHANICS_KEEP") is {Length:>0} keep)File.Copy(bag,Path.Combine(keep,game+"-Bag.cro"),true);
            var icons=new UsumMintIconService(project);var pictures=UsumMintIconDownload.LoadLocal(UsumMintIconDownload.DefaultCache,UsumMintIconSources.All);
            icons.Apply(icons.Prepare(pictures));check(new UsumMintIconService(project).Inspect().State==pk3DS.Core.Modding.Research.UsumMintState.Installed&&new UsumNatureMintService(project).Inspect().State==pk3DS.Core.Modding.Research.UsumMintState.Installed,tag+"the 21 icons are added and read back");
            var marts=new GameMartService(project);marts.RegularShops[8].Rows[0].ItemId=114;marts.Apply(marts.Prepare());project=GameProjectSession.Open(project.ProjectRoot,false);
            check(new GameMartService(project).RegularShops[8].Rows[0].ItemId==114,tag+"a shop sells a mint");
            var candy=new GameRareCandyMultiUseService(project);candy.Apply(candy.Preview(EditorValues.Flatten(candy.RandomOptions),[1]));project=GameProjectSession.Open(project.ProjectRoot,false);
            check(new UsumNatureMintService(project).Inspect().State==pk3DS.Core.Modding.Research.UsumMintState.Installed,tag+"several Rare Candies coexist with the mints");
            var after=Files(project);var profile=ProfileV2FromHistory.FromProject(project.History,new(DateTime.UtcNow,"mints",AppVersion:"1.1.0-preview.12"));
            var other=Copy();var plan=ProfileRunner.Plan(profile.Document,other,new());check(plan.Executable,tag+"the profile can run "+string.Join(" | ",plan.Problems.Select(p=>p.Message)));
            ProfileRunner.ExecuteAsync(plan,other).GetAwaiter().GetResult();var played=Files(GameProjectSession.Open(other.ProjectRoot,false));
            var odd=after.Keys.Where(k=>!played.TryGetValue(k,out var v)||!v.Equals(after[k])).ToArray();check(odd.Length==0,tag+"the profile gives the same files "+string.Join(", ",odd));
            for(int i=0;i<4;i++)RestorePoints.Undo(project.History,project.ProjectRoot,RestorePoints.LatestUndoable(project.History,project.ProjectRoot)!.Id);
            check(Same(Files(project),before),tag+"undo gives the original files");
        }
        if((parts.Length==0||parts.Contains("mints"))&&Copy().Generation==6)Mints6(game,Copy,check);
        if(parts.Length==0||parts.Contains("tweaks"))Tweaks(game,Copy,check);
        if(parts.Length==0||parts.Contains("secret"))Secret(game,Copy,check);
        if(parts.Length==0||parts.Contains("tweaks-mix"))TweaksMixed(game,Copy,check);
        if(parts.Length==0||parts.Contains("teams"))Teams3dsRealChecks.Run(game,Copy,check);
        if(parts.Length==0||parts.Contains("teams-mix"))TeamsMixed(game,Copy,check);
        if(parts.Length==0||parts.Contains("caps"))Caps(game,Copy,check);
        Directory.Delete(output,true);
    }
    /// <summary>Mints of X/Y and OR/AS: install, icons, a shop, together with the other patches of DllBag.cro in both orders, profile and undo.</summary>
    private static void Mints6(string game,Func<GameProjectSession> copy,Action<bool,string> check)
    {
        const Gen6MintNativeState Installed=Gen6MintNativeState.Installed;GameProjectSession Open(GameProjectSession p)=>GameProjectSession.Open(p.ProjectRoot,false);
        void Candy(GameProjectSession p,int on)=>new GameRareCandyMultiUseService(Open(p)).Save(1,new Dictionary<string,int>{["Enable"]=on});
        Gen6MintNativeState State(GameProjectSession p)=>new Gen6NatureMintService(Open(p),true).Inspect().State;
        var project=copy();string tag=game+" · mints: ";var before=Files(project);var service=new Gen6NatureMintService(project,true);
        check(ProjectFeatureAvailability.Supports(project,"Gen6NatureMints"),tag+"the section is offered");
        var preview=service.Inspect();check(preview.State==Gen6MintNativeState.Original&&preview.Proposal is not null&&Same(Files(project),before),tag+"the preview writes nothing · "+preview.Report.Replace('\n',' '));
        service.Apply(preview);project=Open(project);
        check(State(project)==Installed&&(project.ItemNames[114].Contains("Mint")||project.ItemNames[114].Contains("Menta")),tag+"it is read as installed ("+project.ItemNames[114]+")");
        if(Environment.GetEnvironmentVariable("MECHANICS_KEEP") is {Length:>0} keep)File.Copy(Path.Combine(project.GameConfiguration.RomFS,"DllBag.cro"),Path.Combine(keep,game+"-DllBag.cro"),true);
        check(new GameCroIntegrityService(project).Preview(true).Changes.Count==0,tag+"the CRO hashes and static.crr are right");
        var minted=Files(project);
        if(GameRareCandyMultiUseService.Supports(project))
        {
            Candy(project,1);check(State(project)==Installed&&GameRareCandyMultiUseService.InspectProject(Open(project)).State==GameRareCandyMultiUseService.CardState.Installed,tag+"several Rare Candies on top of the mints");
            var both=Files(project);Candy(project,0);check(Same(Files(project),minted),tag+"removing several Rare Candies keeps the mints, byte for byte");
            var reverse=copy();Candy(reverse,1);var second=new Gen6NatureMintService(Open(reverse),true);second.Apply(second.Inspect());check(Same(Files(reverse),both),tag+"the other order gives the same files");
        }
        var icons=new Gen6MintIconService(Open(project));icons.Apply(icons.Prepare(UsumMintIconDownload.LoadLocal(UsumMintIconDownload.DefaultCache,Gen6MintIconService.DefaultSources)));
        check(new Gen6MintIconService(Open(project)).Inspect().State==Installed&&State(project)==Installed,tag+"the 21 icons");
        var shop=new GameMart6Service(Open(project)){Gen6MintInclusion=true};var rows=shop.ReadAllItems();rows[8]=[..rows[8],114];
        var none=EditorValues.Flatten(shop.RandomOptions);foreach(string key in none.Keys.ToArray())if(key is "Randomize" or "Candies" or "EVItems" or "BanCapsule")none[key]=0;
        shop.Apply(shop.PrepareDraft(rows,none,[9],0));project=Open(project);check(new GameMart6Service(project).ReadAllItems()[8].Contains(114),tag+"a shop sells a mint");
        var pool=Gen6MintItemPolicy.AdmitPool(project,[1,2],true).Pool;check(pool.Length==23&&pool.Contains(114),tag+"the random pools can include them");
        var after=Files(project);var profile=ProfileV2FromHistory.FromProject(project.History,new(DateTime.UtcNow,"mints",AppVersion:"1.1.0-preview.12"));
        var other=copy();var plan=ProfileRunner.Plan(profile.Document,other,new());check(plan.Executable,tag+"the profile can run "+string.Join(" | ",plan.Problems.Select(p=>p.Message)));
        ProfileRunner.ExecuteAsync(plan,other).GetAwaiter().GetResult();var played=Files(Open(other));
        var odd=after.Keys.Where(k=>!played.TryGetValue(k,out var v)||!v.Equals(after[k])).ToArray();check(odd.Length==0,tag+"the profile gives the same files "+string.Join(", ",odd));
        for(int i=0;i<2;i++){RestorePoints.Undo(project.History,project.ProjectRoot,RestorePoints.LatestUndoable(project.History,project.ProjectRoot)!.Id);project=Open(project);}
        check(Same(Files(project),minted),tag+"undo gives the mints alone");
    }
    /// <summary>Player Level Caps of Sun / Moon: both files, an edited table, undo and the profile of the history.</summary>
    /// <summary>The small rule changes in code: all of them, one by one, with the other patches in both orders, profile, removal and undo.</summary>
    private static void Tweaks(string game,Func<GameProjectSession> copy,Action<bool,string> check)
    {
        GameProjectSession Open(GameProjectSession p)=>GameProjectSession.Open(p.ProjectRoot,false);
        var project=copy();string tag=game+" · code tweaks: ";var before=Files(project);var service=new GameCodeTweaksService(project);var (now,blocked)=service.State();
        check(now.All(v=>v.Value==(v.Key==CodeTweaks3ds.Exp?100:0))&&blocked.Count==0,tag+"every place holds the original code "+string.Join(" | ",blocked.Select(b=>b.Key+": "+b.Value)));
        // The dialogues of the trades only come back by undoing: they have a part of their own.
        var on=EditorValues.Flatten(service.RandomOptions).ToDictionary(v=>v.Key,v=>v.Key==CodeTweaks3ds.Exp?150:v.Key==GameSecretTexts.Trades?0:1);
        var proposal=service.Preview(on,[1]);check(proposal.Changes.Count>=7&&Same(Files(project),before),tag+"the preview writes nothing ("+proposal.Changes.Count+" changes)");
        service.Apply(proposal);project=Open(project);var after=Files(project);
        check(EditorValues.Flatten(new GameCodeTweaksService(project).Read(1)).All(v=>v.Value==on[v.Key])&&new GameCodeTweaksService(project).Preview(on,[1]).Changes.Count==0,tag+"it is read as installed in "+string.Join(", ",after.Where(f=>before[f.Key]!=f.Value).Select(f=>f.Key)));
        check(new GameCroIntegrityService(project).Preview(true).Changes.Count==0,tag+"the CRO hashes and static.crr are right");
        if(Environment.GetEnvironmentVariable("MECHANICS_KEEP") is {Length:>0} keep)
            foreach(string f in new[]{GameCodeTweaksService.CodePath(project),GameCodeTweaksService.BattlePath(project),GameCodeTweaksService.ScriptsPath(project)})File.Copy(f,Path.Combine(keep,game+"-tweaks-"+Path.GetFileName(f)),true);
        var profile=ProfileV2FromHistory.FromProject(project.History,new(DateTime.UtcNow,"tweaks",AppVersion:"1.1.0-preview.12"));
        var other=copy();var plan=ProfileRunner.Plan(profile.Document,other,new());check(plan.Executable,tag+"the profile can run "+string.Join(" | ",plan.Problems.Select(p=>p.Code+": "+p.Message)));
        ProfileRunner.ExecuteAsync(plan,other).GetAwaiter().GetResult();check(Same(Files(Open(other)),after),tag+"the profile gives the same files");
        // One key at a time: the others stay, and every percentage is read back as it was asked.
        foreach(string key in on.Keys.Where(k=>k!=GameSecretTexts.Trades).ToArray())
        {
            var editor=new GameCodeTweaksService(project);editor.Apply(editor.Change(new Dictionary<string,int>{[key]=key==CodeTweaks3ds.Exp?100:0}));on[key]=key==CodeTweaks3ds.Exp?100:0;
            check(EditorValues.Flatten(new GameCodeTweaksService(Open(project)).Read(1)).All(v=>v.Value==on[v.Key]),tag+"only «"+key+"» goes off");
        }
        check(Same(Files(project),before),tag+"with everything off the files are the original ones");
        if(GameCodeTweaksService.SupportsSinglePurchase(project))
        {
            GameCodeTweaksService Service()=>new(Open(project));void Set(int on,string? list){var s=Service();s.Apply(s.Change(new Dictionary<string,int>{[CodeTweaks3ds.Single]=on},list));}
            var sold=GameCodeTweaksService.SoldOnce(project);string few=string.Join(",",sold.Take(3));
            Set(1,few);check(Service().Unlimited==few&&Service().State().Now[CodeTweaks3ds.Single]==1,tag+"single purchase with items without limit: "+string.Join(", ",sold.Take(3).Select(i=>project.ItemNames[i]))+" of "+sold.Count);
            Set(1,null);check(Service().Unlimited==few,tag+"the list stays when it is not named");
            var made=Files(project);var single=ProfileV2FromHistory.FromProject(Open(project).History,new(DateTime.UtcNow,"single",AppVersion:"1.1.0-preview.12"));var clean=copy();var run=ProfileRunner.Plan(single.Document,clean,new());
            check(run.Executable,tag+"its profile can run "+string.Join(" | ",run.Problems.Select(p=>p.Code+": "+p.Message)));ProfileRunner.ExecuteAsync(run,clean).GetAwaiter().GetResult();check(Same(Files(Open(clean)),made),tag+"its profile gives the same files");
            Set(1,"");check(Service().Unlimited=="",tag+"the list can be emptied");bool no=false;try{Service().Change(new Dictionary<string,int>{[CodeTweaks3ds.Single]=0},few);}catch(ArgumentException){no=true;}check(no,tag+"a list without the single purchase is refused");
            // The shops can grow and change with it on, and it can go off afterwards.
            var mart=new GameMart6Service(Open(project));var values=EditorValues.Flatten(mart.Read(12));mart.Save(12,new Dictionary<string,int>(values){["Item0"]=50});
            check(Service().State().Now[CodeTweaks3ds.Single]==1&&GameMart6Service.Inventories(Open(project))[11][0]==50,tag+"the shops are edited with it on");
            mart=new GameMart6Service(Open(project));mart.Save(12,values);Set(0,null);check(Same(Files(project),before),tag+"and everything goes back to the original files");project=Open(project);
        }
        else check(!CodeTweaksView.For(project).Any(p=>p.Section=="TweakSingle"),tag+"the single purchase stays in the shops");
        string family=GameCodeTweaksService.FamilyOf(project)!;byte[] code=File.ReadAllBytes(GameCodeTweaksService.CodePath(project)),battle=File.ReadAllBytes(GameCodeTweaksService.BattlePath(project));
        int most=CodeTweaks3ds.MostExperience(family);
        check(new[]{10,11,50,99,101,124,125,149,200,249,250,349,350,399,most}.All(p=>CodeTweaks3ds.Read(family,code,CodeTweaks3ds.Apply(family,code,battle,new(){Experience=p}).Battle).Now.Experience==p),tag+"percentages from 10 to "+most+" are read back");
        // Trades obey: one byte, the badges the battle asks for; in Gen7 it is the table of levels of its own action.
        bool obeys=GameCodeTweaksService.SupportsObedience(project);check(obeys==(project.Generation==6)&&CodeTweaksView.For(project).Any(p=>p.Section=="TweakObey")==obeys,tag+"the obedience is offered where it belongs");
        if(obeys)
        {
            byte[] asks=CodeTweaks3ds.Apply(family,code,battle,new(){TradesObey=true}).Battle;int[] places=[..Enumerable.Range(0,battle.Length).Where(i=>battle[i]!=asks[i])];
            check(places.Length==1&&battle[places[0]]==8&&asks[places[0]]==0&&CodeTweaks3ds.Apply(family,code,asks,new()).Battle.SequenceEqual(battle),tag+"trades obey with one byte, and it goes back");
            var odd=(byte[])battle.Clone();odd[places[0]]=6;check(CodeTweaks3ds.Read(family,code,odd).Blocked.Keys.SequenceEqual([CodeTweaks3ds.Obey]),tag+"another number of badges is foreign");
        }
        else{bool no=false;try{CodeTweaks3ds.Apply(family,code,battle,new(){TradesObey=true});}catch(InvalidDataException){no=true;}check(no,tag+"the obedience is refused there");}
        // Foreign code blocks only its own change.
        code[CodeTweaks3ds.TextPlace(family)]^=4;var foreign=CodeTweaks3ds.Read(family,code,battle).Blocked;check(foreign.Keys.Count(k=>(k!=CodeTweaks3ds.Single||Gen6SinglePurchase.Supports(family))&&(k!=CodeTweaks3ds.Obey||obeys))==1&&foreign.ContainsKey(CodeTweaks3ds.Text),tag+"foreign code blocks only its own change");
        bool refused=false;try{CodeTweaks3ds.Apply(family,code,battle,new(){InstantText=true});}catch(InvalidDataException){refused=true;}check(refused&&CodeTweaks3ds.Apply(family,code,battle,new(){NoTrainerBag=true}).Battle.Length==battle.Length,tag+"that change is refused and the others work");
    }
    /// <summary>The same changes with the other patches of those files, before and after them.</summary>
    private static GameProjectSession Open(GameProjectSession p)=>GameProjectSession.Open(p.ProjectRoot,false);
    /// <summary>The capsule that does not tell the ability and the trades that do not tell the Pokémon, in every language: applied, read back, repeated by the profile, undone.</summary>
    private static void Secret(string game,Func<GameProjectSession> copy,Action<bool,string> check)
    {
        var clock=System.Diagnostics.Stopwatch.StartNew();var told=check;check=(ok,n)=>told(ok,n+$" [{clock.Elapsed.TotalSeconds:0.0} s]");
        var project=copy();string tag=game+" · secret: ",family=GameCodeTweaksService.FamilyOf(project)!;var before=Files(project);int languages=pk3DS.Core.SecretNames.Languages(family);
        foreach(string section in new[]{"TweakAbility","TweakTrades"})check(ProjectFeatureAvailability.Supports(project,section)&&CodeTweaksView.Offers(project,section),tag+section+" is offered");
        void Set(string key,int value){var c=new GameCodeTweaksService(Open(project));c.Apply(c.Change(new Dictionary<string,int>{[key]=value}));}
        int Now(string key)=>new GameCodeTweaksService(Open(project)).State().Now[key];string[] Changed()=>[..Files(project).Where(f=>before[f.Key]!=f.Value).Select(f=>f.Key)];
        check(Now(GameSecretTexts.Ability)==0&&Now(GameSecretTexts.Trades)==0,tag+"both are off");
        Set(GameSecretTexts.Ability,1);check(Now(GameSecretTexts.Ability)==1&&Now(GameSecretTexts.Trades)==0&&Changed().Length==languages,tag+"the capsule in "+Changed().Length+" languages");
        Set(GameSecretTexts.Ability,0);check(Same(Files(project),before),tag+"the capsule goes back byte for byte");
        Set(GameSecretTexts.Ability,1);Set(GameSecretTexts.Trades,1);check(Now(GameSecretTexts.Trades)==1&&Changed().Length==languages*2,tag+"the trades in every language");
        bool refused=false;try{Set(GameSecretTexts.Trades,0);}catch(ArgumentException){refused=true;}check(refused,tag+"the names only come back by undoing");
        // The game has the same number of files and lines; only the dialogues of the trades are other ones.
        var other=copy();var story=project.GameConfiguration.GetGARCReference("storytext");int lines=0;bool rest=true;
        for(int l=0;l<languages;l++)
        {
            byte[][] Read(GameProjectSession p)=>new pk3DS.Core.CTR.GARC.MemGARC(File.ReadAllBytes(Path.Combine(p.GameConfiguration.RomFS,story.GetRelativeGARC(l).Reference))).Files;var (was,now)=(Read(other),Read(project));rest&=was.Length==now.Length;
            for(int i=0;i<was.Length;i++)if(!was[i].SequenceEqual(now[i]))
            {
                var (a,b)=(pk3DS.Core.NX.SwordShieldText.Lines(was[i]),pk3DS.Core.NX.SwordShieldText.Lines(now[i]));int changed=Enumerable.Range(0,a.Count).Count(n=>a[n]!=b[n]);lines+=changed;rest&=a.Count==b.Count&&pk3DS.Core.SecretNames.TradeFiles(family).Contains(i)&&changed>0&&pk3DS.Core.TextFile.GetStrings(project.GameConfiguration,now[i]).Length==a.Count;
            }
        }
        check(rest&&lines>=languages*4,tag+"only the trades changed: "+lines+" lines");
        var profile=ProfileV2FromHistory.FromProject(Open(project).History,new(DateTime.UtcNow,"secret",AppVersion:"1.1.0-preview.12"));var plan=ProfileRunner.Plan(profile.Document,other,new());
        check(plan.Executable,tag+"its profile can run "+string.Join(" | ",plan.Problems.Select(p=>p.Code+": "+p.Message)));ProfileRunner.ExecuteAsync(plan,other).GetAwaiter().GetResult();check(Same(Files(Open(other)),Files(project)),tag+"its profile gives the same files");
        project=Open(project);RestorePoints.Undo(project.History,project.ProjectRoot,RestorePoints.LatestUndoable(project.History,project.ProjectRoot)!.Id);check(Now(GameSecretTexts.Trades)==0&&Now(GameSecretTexts.Ability)==1&&Changed().Length==languages,tag+"undo brings the names back");
    }
    /// <summary>Every other patch that shares room in code.bin or the battle module.</summary>
    private static void Others(GameProjectSession p)
    {
        if(p.Generation==6){var c=new Gen6NatureMintService(Open(p),true);c.Apply(c.Inspect());}else{var c=new UsumNatureMintService(Open(p));c.Apply(c.Inspect());}
        if(GameRareCandyMultiUseService.Supports(p)){var c=new GameRareCandyMultiUseService(Open(p));c.Apply(c.Preview(EditorValues.Flatten(c.RandomOptions),[1]));}
        if(GamePersistentItemsService.Supports(p)){var c=new GamePersistentItemsService(Open(p));c.Apply(c.Preview(EditorValues.Flatten(c.RandomOptions),[1]));}
        if(GameXYPlayerCapsService.Supports(p)){var c=new GameXYPlayerCapsService(Open(p));c.Apply(c.Preview(c.Aces));}
        else if(GamePlayerLevelCapService.Supports(p)){var c=new GamePlayerLevelCapService(Open(p));c.Apply(c.Preview(c.StartingTable()));}
    }
    /// <summary>«Accept any Pokémon» shares the end of code.bin in Gen7.</summary>
    private static void Trades(GameProjectSession p){if(p.Generation!=7)return;var c=new GameStaticEncounterService(Open(p));c.Apply(c.PreviewTradeAcceptAny());}
    private static void Every(GameProjectSession p,int value){var c=new GameCodeTweaksService(Open(p));c.Apply(c.Change(EditorValues.Flatten(c.RandomOptions).Keys.Where(k=>k!=GameSecretTexts.Trades).ToDictionary(k=>k,k=>k==CodeTweaks3ds.Exp?value==1?200:100:value)));}
    /// <summary>The routine of the trainers with several teams, before every other patch and after them.</summary>
    private static void TeamsMixed(string game,Func<GameProjectSession> copy,Action<bool,string> check)
    {
        string tag=game+" · teams with the other patches: ";
        void Teams(GameProjectSession p){string path=GameCodeTweaksService.CodePath(p);File.WriteAllBytes(path,TrainerTeams3ds.Install(GameCodeTweaksService.FamilyOf(p)!,File.ReadAllBytes(path)));}
        void Relearner(GameProjectSession p){if(p.Generation!=7)return;var c=new GameUsumRelearnerService(Open(p));c.Apply(c.PrepareAsync(_=>{}).GetAwaiter().GetResult());}
        string FileOf(GameProjectSession p)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(GameCodeTweaksService.CodePath(p))));
        var last=copy();Others(last);Every(last,1);Relearner(last);Trades(last);
        if(Environment.GetEnvironmentVariable("MECHANICS_KEEP") is {Length:>0} keep)File.Copy(GameCodeTweaksService.CodePath(last),Path.Combine(keep,game+"-mix-code.bin"),true);
        Teams(last);var first=copy();Trades(first);Teams(first);Others(first);Every(first,1);Relearner(first);
        check(FileOf(first)==FileOf(last)&&TrainerTeams3ds.Read(GameCodeTweaksService.FamilyOf(last)!,File.ReadAllBytes(GameCodeTweaksService.CodePath(last)))==true,tag+"in either order code.bin is the same");
        if(GameRareCandyMultiUseService.Supports(last))check(GameRareCandyMultiUseService.InspectProject(Open(last)).State==GameRareCandyMultiUseService.CardState.Installed,tag+"several candies still read as installed");
    }
    private static void TweaksMixed(string game,Func<GameProjectSession> copy,Action<bool,string> check)
    {
        var project=copy();var other=copy();string tag=game+" · code tweaks: ";
        Others(project);var patched=Files(project);Every(project,1);var both=Files(project);
        Every(other,1);Others(other);string wrong=Different(other,Files(other),project,both);check(wrong=="",tag+"with several candies, persistent items and level caps, in either order, the files hold the same "+wrong);
        check(new GameCroIntegrityService(Open(project)).Preview(true).Changes.Count==0,tag+"the hashes are right with all of them");
        if(GameRareCandyMultiUseService.Supports(project)){var c=new GameRareCandyMultiUseService(Open(project));c.Apply(c.Preview(new Dictionary<string,int>{["Enable"]=0},[1]));c=new GameRareCandyMultiUseService(Open(project));c.Apply(c.Preview(new Dictionary<string,int>{["Enable"]=1},[1]));check(Same(Files(project),both),tag+"several candies go off and on again and leave the rest");}
        var kept=copy();Others(kept);Every(project,0);wrong=Different(project,Files(project),kept,patched);check(wrong=="",tag+"taking them off leaves the other patches "+wrong);
    }
    private static void Caps(string game,Func<GameProjectSession> copy,Action<bool,string> check)
    {
        var project=copy();string tag=game+" · caps: ";if(GameXYPlayerCapsService.Supports(project)){BadgeCaps(project,copy,tag,check);return;}if(!GamePlayerLevelCapService.Supports(project)){check(!ProjectFeatureAvailability.Supports(project,"PlayerCaps"),tag+"not offered here");return;}
        var before=Files(project);var service=new GamePlayerLevelCapService(project);var level=service.Capability();
        check(level.CanApply&&level.Resources.All(r=>r.State==pk3DS.Core.Modding.Research.PatchResourceState.Original),tag+"both hooks are the original ones: "+level.Summary);
        var table=service.StartingTable();check(table.Entries.SequenceEqual(service.Defaults.Entries)&&table.Validate().Count==0,tag+table.Entries.Count+" story points, "+string.Join(",",table.Entries.Select(e=>e.Cap)));
        service.Apply(service.Preview(table));var after=Files(GameProjectSession.Open(project.ProjectRoot,false));
        check(new GameCroIntegrityService(GameProjectSession.Open(project.ProjectRoot,false)).Preview(true).Changes.Count==0,tag+"the CRO hashes and static.crr are right after "+string.Join(", ",after.Where(f=>before[f.Key]!=f.Value).Select(f=>f.Key)));
        var again=new GamePlayerLevelCapService(GameProjectSession.Open(project.ProjectRoot,false));check(again.StartingTable().Entries.SequenceEqual(table.Entries)&&again.Preview(table).Files.All(f=>!f.Changed),tag+"it is read back and installing it again changes nothing");
        var edited=new pk3DS.Core.Modding.Research.LevelCapTable{Entries=table.Entries.Select((e,i)=>e with{Cap=(byte)Math.Min(100,e.Cap+i)}).ToList()};again.Apply(again.Preview(edited));
        var final=GameProjectSession.Open(project.ProjectRoot,false);check(new GamePlayerLevelCapService(final).StartingTable().Entries.SequenceEqual(edited.Entries),tag+"another table replaces the first one");var done=Files(final);
        if(final.GameConfiguration.SM){bool refused=false;try{new GamePlayerLevelCapService(final).Preview(pk3DS.Core.Modding.Research.LevelCapTable.Default());}catch(InvalidDataException){refused=true;}check(refused,tag+"the table of Ultra Sun / Ultra Moon is refused");}
        var profile=ProfileV2FromHistory.FromProject(final.History,new(DateTime.UtcNow,"caps",AppVersion:"1.1.0-preview.12"));var other=copy();
        var plan=ProfileRunner.Plan(profile.Document,other,new());check(plan.Executable,tag+"the profile can run "+string.Join(" | ",plan.Problems.Select(p=>p.Message)));
        ProfileRunner.ExecuteAsync(plan,other).GetAwaiter().GetResult();check(Same(Files(GameProjectSession.Open(other.ProjectRoot,false)),done),tag+"the profile gives the same files");
        for(int i=0;i<2;i++){RestorePoints.Undo(final.History,final.ProjectRoot,RestorePoints.LatestUndoable(final.History,final.ProjectRoot)!.Id);final=GameProjectSession.Open(final.ProjectRoot,false);}check(Same(Files(GameProjectSession.Open(final.ProjectRoot,false)),before),tag+"undoing twice gives the original files");
    }
    /// <summary>Caps by badges (X/Y, OR/AS): install, update, together with the other patches of the same files, profile, removal and undo.</summary>
    private static void BadgeCaps(GameProjectSession project,Func<GameProjectSession> copy,string tag,Action<bool,string> check)
    {
        GameProjectSession Open(GameProjectSession p)=>GameProjectSession.Open(p.ProjectRoot,false);
        var before=Files(project);var service=new GameXYPlayerCapsService(project);var state=service.Inspect();
        check(state.State==Gen6XYPlayerCapsPatch.State.Original&&ProjectFeatureAvailability.Supports(project,"PlayerCapsXY"),tag+"original state · "+GameXYPlayerCapsService.TitleName(state.Title));
        void Put(GameProjectSession p,int[]? caps){var s=new GameXYPlayerCapsService(p);s.Apply(s.Preview(caps));}
        Put(project,service.Aces);var first=Files(project);
        check(new GameCroIntegrityService(Open(project)).Preview(true).Changes.Count==0,tag+"the CRO hashes and static.crr are right after "+string.Join(", ",first.Where(f=>before[f.Key]!=f.Value).Select(f=>Path.GetFileName(f.Key))));
        var again=new GameXYPlayerCapsService(Open(project));check(again.Inspect().Caps!.SequenceEqual(service.Aces)&&again.Preview(service.Aces).Files.Count==0,tag+"the table is read back and installing it again writes nothing");
        if(GameRareCandyMultiUseService.Supports(project))
        {
            var candy=new GameRareCandyMultiUseService(Open(project));candy.Save(1,new Dictionary<string,int>{["Enable"]=1});
            check(new GameXYPlayerCapsService(Open(project)).Inspect().Caps!.SequenceEqual(service.Aces),tag+"several Rare Candies on top keeps the caps");
            Put(Open(project),null);check(GameRareCandyMultiUseService.InspectProject(Open(project)).State==GameRareCandyMultiUseService.CardState.Installed,tag+"removing the caps keeps several Rare Candies");
            Put(Open(project),service.Aces);new GameRareCandyMultiUseService(Open(project)).Save(1,new Dictionary<string,int>{["Enable"]=0});
            check(Same(Files(project),first),tag+"removing several Rare Candies keeps the caps, byte for byte");
        }
        if(GamePersistentItemsService.Supports(project))
        {
            new GamePersistentItemsService(Open(project)).Save(1,new Dictionary<string,int>{["Enable"]=1});check(new GameXYPlayerCapsService(Open(project)).Inspect().Caps is not null,tag+"persistent items on top keeps the caps");
        }
        int[] edited=[..service.Aces.Select((v,i)=>Math.Min(100,v+i))];Put(Open(project),edited);var final=Open(project);var done=Files(final);
        var profile=ProfileV2FromHistory.FromProject(final.History,new(DateTime.UtcNow,"caps",AppVersion:"1.1.0-preview.12"));var other=copy();
        var plan=ProfileRunner.Plan(profile.Document,other,new());check(plan.Executable,tag+"the profile can run "+string.Join(" | ",plan.Problems.Select(p=>p.Message)));
        ProfileRunner.ExecuteAsync(plan,other).GetAwaiter().GetResult();check(Same(Files(Open(other)),done),tag+"the profile gives the same files");
        check(LevelGuide.Caps(final,final.GameConfiguration.ORAS?"ORAS":"XY") is {Installed:true} guide&&guide.Lines.Any(l=>l.Contains("tope Nv. "+edited[9],StringComparison.Ordinal)),tag+"the level guide reads the caps");
        // Only the last restore points are kept: the removal and its undo are checked instead of the whole chain.
        Put(final,null);final=Open(final);var removed=Files(final);
        check(removed.All(p=>p.Value==before[p.Key]||p.Key.EndsWith("DllBattle.cro",StringComparison.Ordinal)||p.Key.EndsWith("static.crr",StringComparison.Ordinal))&&new GameXYPlayerCapsService(final).Inspect().Caps is null,tag+"removing the caps leaves the original code");
        RestorePoints.Undo(final.History,final.ProjectRoot,RestorePoints.LatestUndoable(final.History,final.ProjectRoot)!.Id);check(Same(Files(final),done),tag+"undoing the removal brings the same files back");
    }
    private static Dictionary<string,string> Files(GameProjectSession p)=>Directory.GetFiles(p.ProjectRoot,"*",SearchOption.AllDirectories).Where(f=>!Path.GetFileName(f).Contains("progressive",StringComparison.OrdinalIgnoreCase)&&new FileInfo(f).Length>0)
        .Where(f=>f.Contains("RomFS",StringComparison.OrdinalIgnoreCase)||f.Contains("ExeFS",StringComparison.OrdinalIgnoreCase)).ToDictionary(f=>Path.GetRelativePath(p.ProjectRoot,f),f=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))));
    /// <summary>The files that are not the same. The mints write the archives of texts too, and each editor orders them in its own way inside: there the lines are compared, one by one.</summary>
    private static string Different(GameProjectSession a,Dictionary<string,string> left,GameProjectSession b,Dictionary<string,string> right)
    {
        string family=GameCodeTweaksService.FamilyOf(a)!;var texts=GameSecretTexts.Paths(a,family).Select(f=>Path.GetRelativePath(a.ProjectRoot,f)).ToHashSet(StringComparer.OrdinalIgnoreCase);var bad=new List<string>();
        foreach(string file in left.Keys.Union(right.Keys).Where(f=>left.GetValueOrDefault(f)!=right.GetValueOrDefault(f)))
        {
            if(!texts.Contains(file)||!left.ContainsKey(file)||!right.ContainsKey(file)){bad.Add(file);continue;}
            byte[][] Read(GameProjectSession p)=>new pk3DS.Core.CTR.GARC.MemGARC(File.ReadAllBytes(Path.Combine(p.ProjectRoot,file))).Files;var (x,y)=(Read(a),Read(b));
            int[] entries=[..Enumerable.Range(0,Math.Max(x.Length,y.Length)).Where(i=>i>=x.Length||i>=y.Length||!x[i].SequenceEqual(y[i])&&!pk3DS.Core.NX.SwordShieldText.Lines(x[i]).SequenceEqual(pk3DS.Core.NX.SwordShieldText.Lines(y[i])))];if(entries.Length>0)bad.Add(file+" ["+string.Join(",",entries)+"]");
        }
        return string.Join(", ",bad);
    }
    private static bool Same(Dictionary<string,string> a,Dictionary<string,string> b)=>a.Count==b.Count&&a.All(f=>b.TryGetValue(f.Key,out var h)&&h==f.Value);
    internal static void Thin(string source,string to)
    {
        foreach(string file in Directory.GetFiles(source).Where(f=>new FileInfo(f).Length<Small&&!Path.GetFileName(f).Contains("history",StringComparison.OrdinalIgnoreCase)))Put(source,file,to);
        foreach(string folder in Directory.GetDirectories(source).Where(d=>Path.GetFileName(d) is var n&&(n.Contains("rom",StringComparison.OrdinalIgnoreCase)||n.Contains("exe",StringComparison.OrdinalIgnoreCase))&&!n.Contains("manual",StringComparison.OrdinalIgnoreCase)))
            foreach(string file in Directory.GetFiles(folder,"*",SearchOption.AllDirectories))Put(source,file,to);
    }
    private static void Put(string source,string file,string to)
    {
        string target=Path.Combine(to,Path.GetRelativePath(source,file));Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if(new FileInfo(file).Length<Small||Path.GetFileName(file).Contains("code",StringComparison.OrdinalIgnoreCase))File.Copy(file,target);else File.WriteAllBytes(target,[]);
        File.SetAttributes(target,FileAttributes.Normal);
    }
}
