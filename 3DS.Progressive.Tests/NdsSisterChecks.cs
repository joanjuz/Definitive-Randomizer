using System.IO;
using System.Security.Cryptography;
using pk3DS.Core.NDS;
using ThreeDS.Progressive;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Nds;

/// <summary>Pearl, SoulSilver and Black 2: their profiles come from a measured sister and take the official profiles of that game.</summary>
internal static class NdsSisterChecks
{
    private static readonly (string Code,string Sister,string Game,string Family)[] Pairs=[("APAE","ADAE","P","D"),("IPGS","IPKE","SS","HG"),("IRES","IRDO","B2","W2")];

    internal static void Run(Action<bool,string> check)
    {
        foreach(var (code,sister,game,family) in Pairs)
        {
            var identity=NdsIdentity.Profiles.Single(p=>p.GameCode==code);
            check(NdsProfiles.GameOf(code)==game&&NdsProfiles.CodeOf(game)==code&&NdsProfiles.OfficialFamily(game)==family&&NdsProfiles.StoryKeyOf(game)==NdsProfiles.StoryKeyOf(family)&&NdsProfiles.NameOf(game)!=game,"Sister_"+game+"_HasItsOwnFamily");
            check(NdsStaticsData.ByGame[code]==NdsStaticsData.ByGame[sister],"Sister_"+game+"_KeepsTheScriptedEncounters");
            if(identity.Generation==4)
            {
                var own=Gen4Profile.All.Single(p=>p.GameCode==code);var other=Gen4Profile.All.Single(p=>p.GameCode==sister);
                check(own.Version==identity.Version&&own.Game!=other.Game&&own.Arm9Crc32!=other.Arm9Crc32&&own.Files[Gen4Profile.WildPokemon].Path!=other.Files[Gen4Profile.WildPokemon].Path
                    &&own.Files.Keys.ToHashSet().SetEquals(other.Files.Keys)&&own.Files[Gen4Profile.TrainerData]==other.Files[Gen4Profile.TrainerData],"Sister_"+game+"_HasItsOwnEncountersAndCode");
                check(Gen4EventProfile.For(code,identity.Version) is {} map&&map.Arm9Crc32==own.Arm9Crc32&&Gen4EventProfile.For(code,identity.Version+1) is null,"Sister_"+game+"_MapEditorOnlyForItsRevision");
            }
            else
            {
                var own=Gen5Profile.All.Single(p=>p.GameCode==code);var other=Gen5Profile.All.Single(p=>p.GameCode==sister);
                check(own is {Black:true,Sequel:true,Hack:false,Game:"Negro 2"}&&own.Files[Gen5Profile.WildPokemon].Crc32!=other.Files[Gen5Profile.WildPokemon].Crc32&&own.TutorOffset!=other.TutorOffset
                    &&own.Files[Gen5Profile.TrainerData]==other.Files[Gen5Profile.TrainerData],"Sister_"+game+"_HasItsOwnEncountersAndCode");
                check(Gen5MapProfile.For(code,0) is not null&&Gen5BuildingProfile.For(code,0) is not null&&Gen5MapProfile.For(code,1) is null,"Sister_"+game+"_MapEditorOnlyForItsRevision");
            }
            var catalog=OfficialCatalogResources.Current.Catalog!;var officials=NdsProfilesView.OfficialsOf(OfficialCatalogResources.Current,game);
            check(officials.Count>0&&officials.Count==NdsProfilesView.OfficialsOf(OfficialCatalogResources.Current,family).Count,"Sister_"+game+"_HasEveryOfficialProfile");
            foreach(var s in officials)
            {
                var source=NdsProfiles.Select(catalog,s.Profile.Key,family,[]);
                check(s.Document.Target.Family==game&&s.Document.Id!=source.Document.Id&&s.Selection.SequenceEqual(source.Selection)&&s.Warnings.SequenceEqual(source.Warnings)
                    &&ProfileV2.Read(ProfileV2.Write(s.Document)).Integrity==s.Document.Integrity,"Sister_"+game+"_"+s.Profile.Key+"_IsItsOwnDocument");
                check(NdsProfiles.ToRecipe(s.Document,code,5,0,s.Selection)["Operations"]!.ToJsonString()==NdsProfiles.ToRecipe(source.Document,sister,5,0,source.Selection)["Operations"]!.ToJsonString(),"Sister_"+game+"_"+s.Profile.Key+"_RunsTheSameOperations");
                foreach(var addon in s.Profile.Addons.Where(a=>a.Families.Contains(family)))check(NdsProfiles.Select(catalog,s.Profile.Key,game,[addon.Key]).Selection.Except(s.Selection).Any(),"Sister_"+game+"_"+s.Profile.Key+"_Accepts_"+addon.Key);
            }
            bool refused=false;try{NdsProfiles.ToRecipe(officials[0].Document,sister,1);}catch(ProfileV2Exception e){refused=e.Code=="family-incompatible";}
            check(refused,"Sister_"+game+"_ProfilesDoNotCross");
        }
    }

    /// <summary><c>--nds-sister-probe</c>: the map editor on the real ROM. One edit is exported and undone; the restored ROM is the original.</summary>
    internal static void Probe(string output,string source,Action<bool,string> check)
    {
        if(Directory.Exists(output))throw new IOException("Usa una carpeta nueva de salida.");Directory.CreateDirectory(output);
        string Sum(string path){using var stream=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(stream));}
        string hash=Sum(source),built=Path.Combine(output,"eventos.nds"),restored=Path.Combine(output,"restaurada.nds"),copy=Path.Combine(output,"copia.nds");File.Copy(source,copy);
        using(var project=NdsProject.Open(copy,false))
        {
            string game=NdsProfiles.GameOf(project.Identity.Profile.GameCode);var events=project.Events;var data=events.Data;string T(string n)=>"SisterReal_"+game+"_"+n;
            check(project.Identity.KnownDump&&Pairs.Any(p=>p.Game==game),T("IsTheMeasuredDump"));
            var all=data.Maps.GroupBy(m=>m.EventFile).SelectMany(g=>data.Events(g.First().Id)).ToList();var warps=all.Where(e=>e.Kind==PlatinumEventKind.Warp).ToList();
            int lost=warps.Count(w=>w.Anchor!=PlatinumEventFields.DynamicAnchor&&!data.WarpTargetExists(w.Destination,w.Anchor));
            check(warps.Count>1000&&lost<=5&&data.Maps.All(m=>data.Layout(m.Id).MapId==m.Id)&&data.Maps.Select(m=>m.Name).Distinct().Count()>50,T("EveryMapOpens ")+$"{data.Maps.Count} mapas, {warps.Count} warps, {lost} sin destino");
            var terrain=project.LoadTerrain();var assets=project.LoadMapAssets();check(terrain.Terrain is not null&&assets.Assets is not null,T("TerrainAndGraphics ")+terrain.Item2+assets.Item2);
            if(project.Identity.Profile.Generation==4)check(project.LoadProps().Props is not null,T("Props"));
            var map=data.Maps.First(m=>data.Events(m.Id).Any(e=>e.Kind==PlatinumEventKind.Npc&&e.Type==0&&e.Movement==0&&e.EditLock is null&&!e.IsGroundItem&&e.Script<7000));
            var npc=data.Events(map.Id).First(e=>e.Kind==PlatinumEventKind.Npc&&e.Type==0&&e.Movement==0&&e.EditLock is null&&!e.IsGroundItem&&e.Script<7000);
            string save=Path.Combine(output,"uno.ndsevents.json");events.Save(events.Preview(map.Id,npc.Index,new(npc.X,npc.Y,npc.Direction==1?0:1)),save);project.EventChanged();project.Export(built);
            using(var rebuilt=NdsProject.Open(built,false))check(rebuilt.Events.Data.Bytes().SequenceEqual(events.Data.Bytes()),T("AnEditedNpcIsReadBack ")+map.Name);
            using(var before=NdsRom.Open(copy))using(var after=NdsRom.Open(built))
            {
                var changed=before.Files.Where(f=>!before.ReadFile(f).SequenceEqual(after.ReadFile(f.Path))).Select(f=>f.Path).ToArray();check(changed.Length==1,T("OnlyTheEventsChange ")+string.Join(" ",changed));
            }
            using(var reopened=NdsProject.Open(save,false)){reopened.Events.Save(reopened.Events.PreviewUndo(),Path.Combine(output,"dos.ndsevents.json"));reopened.EventChanged();reopened.Export(restored);}
            check(Sum(restored)==hash,T("UndoGivesTheOriginalRom"));
        }
        // A randomized ROM opens again as a modified one, with its code options still recognised.
        string random=Path.Combine(output,"aleatoria.nds");
        using(var project=NdsProject.Open(copy,false))
        {
            string code=project.Identity.Profile.GameCode;var s=NdsProfiles.Select(OfficialCatalogResources.Current.Catalog!,"OF-03",NdsProfiles.GameOf(code),[]);
            NdsProfiles.Apply(project,NdsProfiles.Plan(project,s.Document,3,s.Selection));project.Export(random);
            using var read=NdsProject.Open(random,true);check(read.Trainers().Zip(project.Trainers()).All(p=>p.First.Team.Select(m=>(m.Species,m.Level)).SequenceEqual(p.Second.Team.Select(m=>(m.Species,m.Level)))),"SisterReal_"+code+"_ARandomizedRomIsReadBack");
        }
        foreach(string path in new[]{copy,built,restored,random})File.Delete(path);
        check(Sum(source)==hash,"SisterReal_SourceUnchanged");
    }

    /// <summary>
    /// <c>--nds-stack-probe</c>: applies a profile one operation at a time, then the adjustments that stack steps of their own, and after each one looks for
    /// tables that went back to the original ROM. A value can return by chance; most of a table cannot.
    /// </summary>
    internal static void Stack(string source,string profile,Action<bool,string> check)
    {
        using var project=NdsProject.Open(source,false);string game=NdsProfiles.GameOf(project.Identity.Profile.GameCode);var s=NdsProfiles.Select(OfficialCatalogResources.Current.Catalog!,profile,game,[]);
        Dictionary<string,int> Snapshot()
        {
            var all=new Dictionary<string,int>();
            foreach(var section in Enum.GetValues<NdsSection>())
            {
                IReadOnlyList<NdsCell> cells;try{cells=project.Read(section);}catch(Exception e) when(e is InvalidOperationException or NotSupportedException or ArgumentException){continue;}
                foreach(var c in cells)all[section+"/"+(section==NdsSection.FieldItems&&c.Group.Contains("ocult",StringComparison.OrdinalIgnoreCase)?"ocultos":"")+"/"+c.Key]=c.Value;
            }
            return all;
        }
        var original=Snapshot();var before=original;var touched=new HashSet<string>();int steps=0;
        void Look(string name)
        {
            var after=Snapshot();var lost=new List<string>();
            foreach(var g in before.Where(p=>original.TryGetValue(p.Key,out int o)&&o!=p.Value).GroupBy(p=>p.Key[..p.Key.LastIndexOf('/')]))
            {
                int all=g.Count(),back=g.Count(p=>after.GetValueOrDefault(p.Key,-1)==original[p.Key]);touched.Add(g.Key);
                if(back*2>all)lost.Add($"{g.Key} {back}/{all}");
            }
            steps++;check(lost.Count==0,$"Stack_{game}_{profile}_{steps}_{name} {string.Join("; ",lost)}");before=after;
        }
        var recipe=NdsProfiles.Plan(project,s.Document,3,s.Selection).Recipe;
        foreach(var operation in recipe["Operations"]!.AsArray())
        {
            var one=(System.Text.Json.Nodes.JsonObject)recipe.DeepClone();one["Operations"]=new System.Text.Json.Nodes.JsonArray(operation!.DeepClone());
            project.ApplyGlobal(one,newSeeds:false);Look(operation["Action"]?.ToString()??"operación");
        }
        project.Apply(project.PreviewRandom("Tiendas",new Gen5RandomizerOptions(8){Shops=Gen5ItemMode.Shuffle}));Look("Tiendas");
        project.Apply(project.PreviewTweaks(new NdsTweakOptions{CheapRareCandy=true}));Look("Caramelo Raro");
        project.Apply(project.PreviewRandom("Niveles salvajes",new Gen5RandomizerOptions(9){WildLevelPercent=10}));Look("Niveles salvajes");
        project.Apply(project.PreviewRandom("Niveles de entrenadores",new Gen5RandomizerOptions(9){TrainerLevelPercent=10}));Look("Niveles de entrenadores");
        check(touched.Count>=8,"Stack_"+game+"_LooksAtManyTables "+string.Join(", ",touched));
    }
}
