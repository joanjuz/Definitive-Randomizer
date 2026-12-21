using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Switch;

/// <summary>
/// SWSH-010: end-to-end run on a real extraction (read-only). Every engine with the parity options, captured as a recipe,
/// exported as a Profile V2, run as a two-ROM profile Batch, then the produced files are analysed. The recorded recipe of ROM 1
/// is replayed and must give the same bytes. Not gameplay.
/// </summary>
internal static class SwitchEndToEndProbe
{
    internal static int Run(string root,string destination)
    {
        int failures=0;void Check(bool ok,string name,string detail=""){Console.WriteLine((ok?"PASS ":"FAIL ")+name+(detail.Length>0?": "+detail:""));if(!ok)failures++;}
        if(Directory.Exists(destination)&&Directory.EnumerateFileSystemEntries(destination).Any())throw new IOException("El destino debe estar vacío: "+destination);
        Directory.CreateDirectory(destination);
        var project=SwordShieldProject.Open(root);bool shield=project.Identity.TitleId==SwitchProfiles.ShieldTitle;
        project.Apply(project.PreviewRandom(new SwordShieldRandomOptions(11,true,true,Stats:true)));
        var forms=new SwordShieldFormOptions();
        string csv=SwitchEvolutionTemplateRealChecks.Csv();
        string Name(Func<int,string> f,int i){try{return f(i);}catch(Exception ex) when (ex is ArgumentException or InvalidDataException or IndexOutOfRangeException or KeyNotFoundException){return "";}}
        var species=Enumerable.Range(0,899).Select(i=>Name(project.SpeciesName,i)).ToArray();var items=Enumerable.Range(0,1608).Select(i=>Name(project.ItemName,i)).ToArray();
        var routes=EvolutionTemplates.Load(csv,species,items,8).Select(r=>new SwordShieldEvolutionRoute(r.Source,r.Target,r.Method,r.Level,r.Argument,r.Form)).ToArray();
        project.ApplyData(project.PreviewData(SwordShieldDataSection.Evolutions,null,new SwordShieldDataOptions(12){EvolutionTemplate=routes}));
        foreach(var section in new[]{SwordShieldDataSection.Learnsets,SwordShieldDataSection.Moves,SwordShieldDataSection.Machines,SwordShieldDataSection.Shops,SwordShieldDataSection.Trades})
            project.ApplyData(project.PreviewData(section,null,new SwordShieldDataOptions(13)));
        var events=new SwordShieldEventOptions(SimilarBst:true){Forms=forms,ProtectStoryLegends=true};
        foreach(var section in new[]{SwordShieldDataSection.Statics,SwordShieldDataSection.Gifts})project.ApplyData(project.PreviewData(section,null,new SwordShieldDataOptions(14){Event=events}));
        project.ApplyGameplay(project.PreviewGameplay(new SwordShieldGameplayOptions(15,true,true,true,true,true){ProgressiveBst=true,Forms=forms,Raids=new(),RaidRewards=new(true,true),WildLevelPercent=120,Adventures=new(),TrainerExtras=new SwordShieldTrainerExtras(){NoGigantamax=true,NoDynamax=true},MovePower=SwordShieldMovePowerOptions.Default with{GuaranteeOffensive=true}}));
        var recipe=project.CaptureGlobal();var profile=SwitchProfiles.FromRecipe(recipe,"E2E SWSH",DateTime.UtcNow);
        var kinds=profile.Operations.Select(o=>o.Type).ToArray();
        Check(kinds.Contains("nx.personal.random")&&kinds.Count(k=>k=="nx.data.random")>=8&&kinds.Contains("nx.gameplay.random"),"E2E_ProfileHasEveryEngine",string.Join(",",kinds.GroupBy(k=>k).Select(g=>g.Key+"×"+g.Count())));
        string profilePath=Path.Combine(destination,"e2e.drprofile.json");File.WriteAllBytes(profilePath,ProfileV2.Write(profile));var reread=ProfileV2.Read(File.ReadAllBytes(profilePath));
        string batch=Path.Combine(destination,"batch");Directory.CreateDirectory(batch);
        var outputs=SwitchProfiles.Batch(SwordShieldProject.Open(root),reread,20261221,2,batch,"e2e",SwitchModLayout.Ryujinx);
        Dictionary<string,string> Mod(string folder){var romfs=Directory.GetDirectories(folder,"romfs",SearchOption.AllDirectories).Single();return Directory.GetFiles(romfs,"*",SearchOption.AllDirectories).ToDictionary(f=>Path.GetRelativePath(romfs,f).Replace('\\','/'),f=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))),StringComparer.Ordinal);}
        var mods=outputs.Select(o=>Mod(o.Folder)).ToArray();string source=Path.Combine(root,"romfs");
        foreach(var (mod,i) in mods.Select((m,i)=>(m,i)))
        {
            var unknown=mod.Keys.Where(p=>!File.Exists(Path.Combine(source,p))).ToArray();
            var same=mod.Where(p=>File.Exists(Path.Combine(source,p.Key))&&Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(source,p.Key))))==p.Value).Select(p=>p.Key).ToArray();
            var groups=string.Join(", ",mod.Keys.GroupBy(p=>string.Join("/",p.Split('/').Take(3))).OrderBy(g=>g.Key,StringComparer.Ordinal).Select(g=>g.Key+" "+g.Count()));
            Check(unknown.Length==0,$"E2E_Rom{i}_OnlyFilesOfTheGame",unknown.Take(3).Aggregate("",(a,b)=>a+" "+b));
            Check(same.Length==0,$"E2E_Rom{i}_EveryFileChanges",same.Length+" iguales: "+string.Join(" ",same.Take(3)));
            Check(mod.Keys.Any(p=>p.StartsWith("bin/pml/personal/"))&&mod.Keys.Any(p=>p.StartsWith("bin/pml/evolution/"))&&mod.Keys.Any(p=>p.StartsWith("bin/trainer/"))&&mod.ContainsKey(SwordShieldGameplay.EncountersPath)&&mod.ContainsKey(SwordShieldGameplay.PlacementPath),$"E2E_Rom{i}_EveryAreaWritten",groups);
            Check(!Directory.GetFiles(outputs[i].Folder,"*",SearchOption.AllDirectories).Any(f=>f.Contains("exefs",StringComparison.OrdinalIgnoreCase)),$"E2E_Rom{i}_NoExeFs");
            Check(File.Exists(Path.Combine(outputs[i].Folder,"switch-recipe-applied.json")),$"E2E_Rom{i}_RecipeRecorded");
        }
        Check(!mods[0].OrderBy(p=>p.Key).SequenceEqual(mods[1].OrderBy(p=>p.Key)),"E2E_TwoRomsDiffer");
        // Data checks on ROM 0.
        string romfs0=Directory.GetDirectories(outputs[0].Folder,"romfs",SearchOption.AllDirectories).Single();byte[] F(string p)=>File.Exists(Path.Combine(romfs0,p))?File.ReadAllBytes(Path.Combine(romfs0,p)):File.ReadAllBytes(Path.Combine(source,p));
        var pokes=Directory.GetFiles(Path.Combine(romfs0,"bin/trainer/trainer_poke")).Select(File.ReadAllBytes).SelectMany(b=>Enumerable.Range(0,b.Length/32).Select(n=>b.AsSpan(n*32,32).ToArray())).ToArray();
        Check(pokes.Length>1000&&pokes.All(p=>p[9]==0&&(p[0x1F]&0x80)==0),"E2E_TrainersWithoutGigantamaxOrDynamax",pokes.Length+" Pokémon");
        // Progressive Move Power through the project: every explicit move inside the row of the final level.
        var moveFilter=new pk3DS.Core.Randomizers.TrainerMovePowerFilter(pk3DS.Core.Randomizers.TrainerMovePowerTable.Default,SwordShieldMovePower.MoveData(Directory.GetFiles(Path.Combine(source,"bin/pml/waza")).ToDictionary(f=>"bin/pml/waza/"+Path.GetFileName(f),f=>F("bin/pml/waza/"+Path.GetFileName(f)))));
        Check(pokes.All(p=>Enumerable.Range(0,4).Select(i=>(int)BitConverter.ToUInt16(p,0x12+i*2)).Where(v=>v>0).All(v=>moveFilter.Allows(v,BitConverter.ToUInt16(p,0x0A))))&&pokes.Count(p=>BitConverter.ToUInt16(p,0x12)>0)>pokes.Length/2,"E2E_MovePowerThroughTheProject",pokes.Count(p=>Enumerable.Range(0,4).Select(i=>(int)BitConverter.ToUInt16(p,0x12+i*2)).Where(v=>v>0).Any(v=>!moveFilter.Allows(v,BitConverter.ToUInt16(p,0x0A))))+" fuera de rango; "+pokes.Count(p=>BitConverter.ToUInt16(p,0x12)>0)+"/"+pokes.Length+" con movimientos");
        var pack=new SwitchGfPack(F(SwordShieldGameplay.EncountersPath));var nest=new SwitchFlatBuffer(pack.Read(pack.Find(SwordShieldRaidOptions.Member)));
        var raids=nest.Tables(nest.Root,0,true).SelectMany(t=>nest.Tables(t,2,true)).Select(e=>{int g=nest.Field(e,5,1);return g<0?0:nest.Data[g];}).ToArray();
        Check(raids.Length>500&&raids.All(g=>g==0),"E2E_RaidsWithoutGigantamax",raids.Length+" entradas");
        // C11 through the project: rewards without Exp. Candies, and the Dynamax Adventures table exported.
        var rewardItems=SwordShieldRaidRewardOptions.Members.SelectMany(m=>{var r=new SwitchFlatBuffer(pack.Read(pack.Find(m)));return r.Tables(r.Root,0,true).SelectMany(t=>r.Tables(t,1,true)).Select(e=>{int a=r.Field(e,1);return a<0?0:r.I32(a);});}).ToArray();
        Check(rewardItems.Length>400&&!rewardItems.Any(SwordShieldRaidRewardOptions.IsExpCandy),"E2E_RaidRewardsWithoutExpCandies",rewardItems.Length+" objetos");
        Check(File.Exists(Path.Combine(romfs0,SwordShieldAdventureOptions.Path))&&!F(SwordShieldAdventureOptions.Path).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(source,SwordShieldAdventureOptions.Path))),"E2E_DynamaxAdventuresExported");
        var evo=F(SwordShieldEvolutionTemplate.PathOf(64));
        Check(Enumerable.Range(0,9).Any(s=>BitConverter.ToUInt16(evo,s*8)==4&&BitConverter.ToUInt16(evo,s*8+4)==65),"E2E_EvolutionTemplateKadabraByLevel");
        // Replaying the recipe recorded with ROM 1 gives the same bytes.
        var applied=JsonNode.Parse(File.ReadAllText(Path.Combine(outputs[1].Folder,"switch-recipe-applied.json")))!.AsObject();
        var replay=SwordShieldProject.Open(root);replay.ApplyGlobal(replay.PreviewGlobal(applied,keepSeeds:true));string again=Path.Combine(destination,"replay");replay.Export(again,SwitchModLayout.Ryujinx);
        var replayed=Mod(again);var diff=mods[1].Keys.Union(replayed.Keys).Where(k=>!mods[1].TryGetValue(k,out var a)||!replayed.TryGetValue(k,out var b)||a!=b).ToArray();
        Check(diff.Length==0,"E2E_RecordedRecipeReproducesRom1",diff.Length+" distintos: "+string.Join(" ",diff.Take(3)));
        Console.WriteLine($"Completed SWSH end-to-end probe ({(shield?"Escudo":"Espada")}): {failures} failures. Files, not gameplay.");
        return failures==0?0:1;
    }
}
