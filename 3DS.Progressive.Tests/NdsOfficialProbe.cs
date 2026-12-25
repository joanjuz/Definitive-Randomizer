using System.IO;
using System.Security.Cryptography;
using pk3DS.Core.NDS;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Bdsp;
using ThreeDS.Progressive.Services.Nds;

/// <summary>Real check of the DS official profiles on a clean ROM (read only): each one is applied in memory; OF-03 also goes through a Batch.</summary>
internal static class NdsOfficialProbe
{
    internal static int Run(string rom,string output,string? only)
    {
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        if(Directory.Exists(output)&&Directory.EnumerateFileSystemEntries(output).Any())throw new IOException("La salida debe estar vacía.");
        Directory.CreateDirectory(output);var clock=System.Diagnostics.Stopwatch.StartNew();int checks=0,failures=0;
        void Check(bool ok,string name){checks++;if(!ok)failures++;Console.WriteLine((ok?"PASS ":"FAIL ")+name+" ["+clock.Elapsed.TotalSeconds.ToString("0")+" s]");}
        var catalog=OfficialCatalog.Load(OfficialCatalogRuntimeChecks.CatalogFolder()!);
        using var original=Open(rom);string code=original.GameCode,game=NdsProfiles.GameOf(code);
        var keys=NdsOfficialAuthoring.Profiles.Where(d=>d.Game==NdsProfiles.OfficialFamily(game)&&(only is null||only.Split(',').Contains(d.Key))).Select(d=>d.Key).ToArray();
        var bst=Bst(original);var story=TrainerStoryProfile.Load(NdsProfiles.StoryKeyOf(game))!;
        Dictionary<int,int> Aces(NdsSession p)=>p.Trainers().Where(t=>t.Team.Count>0).ToDictionary(t=>t.Id,t=>t.Team.Max(m=>m.Level));
        var before=Aces(original);Check(NdsProfiles.LevelGuide(original).Count==story.Stages.Count,game+"_TheChronologyMatchesTheRom");
        NdsSession Made(OfficialSelection s,ulong master){var p=original.Clean();p.ApplyGlobal(NdsProfiles.ToRecipe(s.Document,code,master,0,s.Selection),newSeeds:false);return p;}
        foreach(string key in keys)
        {
            var s=NdsProfiles.Select(catalog,key,game,[]);using var made=Made(s,1);
            string empty=string.Join(", ",made.History.Where(o=>o.Changes.Count==0).Select(o=>o.Action));Check(empty.Length==0&&made.History.Count==s.Selection.Count,key+"_EveryOperationChangesTheRom "+empty);
            var trainers=made.Trainers();var team=trainers.SelectMany(t=>t.Team).ToArray();
            Check(team.All(m=>m.Species is >0&&m.Level is >=1 and <=100),key+"_TeamsAreValid");
            var learn=made.ReadAllLearnsets();bool random=key is not ("OF-01" or "OF-06" or "OF-09");
            if(random)
            {
                int same=original.Trainers().Zip(trainers).Sum(p=>p.First.Team.Zip(p.Second.Team).Count(m=>m.First.Species==m.Second.Species));Check(same<team.Length/10,key+"_TrainersHaveNewSpecies "+same+" de "+team.Length);
                // No move of the original species is left: without improved movesets, every move is one the new species learns at its level.
                if(key is "OF-02" or "OF-07" or "OF-10"){int foreign=team.Sum(m=>m.Moves.Count(v=>v>0&&!learn[m.Species].Any(l=>l.Move==v&&l.Level<=m.Level)));Check(foreign==0,key+"_TrainersUseTheirOwnMoves "+foreign);}
                Check(team.All(m=>m.Moves.Any(v=>v>0)),key+"_EveryTrainerPokemonHasMoves");
            }
            if(key=="OF-08")Check(team.All(m=>m.Moves.All(v=>v is 0 or 118))&&learn.Where(l=>bst.ContainsKey(l.Key)).All(l=>l.Value.All(m=>m.Move==118)),key+"_OnlyMetronome");
            if(key=="OF-06")Check(original.Trainers().Zip(trainers).All(p=>p.First.Team.Zip(p.Second.Team).All(m=>m.First.Species==m.Second.Species)),key+"_KeepsTheSpecies");
            if(key is "OF-03" or "OF-04" or "OF-05")
            {
                var curve=key=="OF-03"?OfficialCatalogAuthoring.Standard:key=="OF-04"?OfficialCatalogAuthoring.Soft:OfficialCatalogAuthoring.Hard;
                var aces=Aces(made);int Cap(int stage)=>story.Stages[stage].Milestones.Where(aces.ContainsKey).Min(id=>aces[id]);
                foreach(string line in NdsProfiles.LevelGuide(made))Console.WriteLine("    "+line);
                for(int i=0;i<story.Stages.Count;i++)
                {
                    int want=curve.LevelBoost==0?story.Stages[i].Milestones.Min(id=>before[id]):SwitchOfficialAuthoring.Boosted(story.Stages[i].BaseCap);Check(Cap(i)==want,$"{key}_Boss_{i+1} {Cap(i)} (previsto {want})");
                }
                var over=story.Points.Where(p=>p.Value.Stage<story.Stages.Count&&aces.ContainsKey(p.Key)&&!story.IsMilestone(p.Key)&&aces[p.Key]>Cap(p.Value.Stage)).Select(p=>p.Key+":"+aces[p.Key]).ToArray();
                Check(over.Length==0,key+"_NobodyIsAboveTheNextBoss "+string.Join(" ",over.Take(10)));
                var ranges=curve.Bst?.Select(b=>(b.MinBst,b.MaxBst)).ToArray()??[(180,320),(220,380),(280,450),(320,500),(380,560),(420,680)];
                int evolve=key=="OF-05"?35:45;
                // Forced evolutions and Pokémon added to reach six keep the strength of their base; the rest must be inside the row of its level.
                var free=team.Where(m=>m.Level<evolve).ToArray();int outside=free.Count(m=>{var (lo,hi)=ranges[Math.Min(5,(m.Level-1)/10)];return bst[m.Species]<lo||bst[m.Species]>hi;});
                // Level-up lists and trainers stay under the power of their level, and the lists grow.
                var table=OfficialCatalogAuthoring.PowerTable(curve);var power=made.Read(NdsSection.Moves).Where(c=>c.Local=="Power").ToDictionary(c=>c.Entry,c=>c.Value);
                bool Strong(int move,int level)=>NdsMovePower.Scalable(move,power.GetValueOrDefault(move))&&NdsMovePower.Effective(move,power[move])>NdsMovePower.Cap(table,level);
                int listed=learn.Where(l=>bst.ContainsKey(l.Key)).Sum(l=>l.Value.Count(m=>Strong(m.Move,m.Level))),used=team.Sum(m=>m.Moves.Count(v=>v>0&&Strong(v,m.Level)));
                Check(listed==0&&used==0,$"{key}_MovePowerFollowsTheCurve {listed} en listas, {used} en equipos");
                Check(outside<=free.Length/20,$"{key}_TrainerBstFollowsTheCurve {outside} fuera de {free.Length}");
            }
            if(key is not ("OF-07" or "OF-10"))Check(original.Read(NdsSection.Pokemon).Zip(made.Read(NdsSection.Pokemon)).All(p=>p.First.Value==p.Second.Value),key+"_PokemonDataStays");
            using var again=Made(s,1);using var other=Made(s,2);string a=Print(made),b=Print(again),c=Print(other);Check(a==b,key+"_SameSeedSameTables");if(random)Check(a!=c,key+"_NewSeedNewTables");
            foreach(string addon in s.Profile.Addons.Where(x=>x.Families.Contains(NdsProfiles.OfficialFamily(game))).Select(x=>x.Key)){using var with=Made(NdsProfiles.Select(catalog,key,game,[addon]),1);Check(Print(with)!=a,key+"_Addon_"+addon);}
            if(key!="OF-03")continue;
            var roms=NdsProfiles.Batch(original,s.Document,77,2,output,"lote",s);string[] sums=[..roms.Select(Sum)];
            Check(sums[0]!=sums[1]&&File.Exists(Path.Combine(output,"lote-lote.json"))&&!original.HasChanges,"Batch_TwoDifferentRomsAndAReport");
            using(NdsSession read=original is BdspSession both?both.OpenOver(roms[1]):NdsProject.Open(roms[1],true)){using var expected=original.Clean();expected.ApplyGlobal(NdsProfiles.ToRecipe(s.Document,code,77,1,s.Selection),newSeeds:false);string differ=string.Join(" | ",Enum.GetValues<NdsSection>().Where(x=>read.SectionProblem(x) is null).Select(x=>(x,d:read.Read(x).ToDictionary(c=>c.Key,c=>c.Value),e:expected.Read(x).ToDictionary(c=>c.Key,c=>c.Value))).Where(x=>x.d.Count==0||x.d.Any(c=>!x.e.TryGetValue(c.Key,out int v)||v!=c.Value)).Select(x=>x.x+" "+x.d.Count+"/"+x.e.Count+" "+string.Join(",",x.d.Where(c=>!x.e.TryGetValue(c.Key,out int v)||v!=c.Value).Take(5).Select(c=>c.Key+"="+c.Value+"≠"+(x.e.TryGetValue(c.Key,out int v)?v:-1)))));
                // Read as a romhack, a changed ROM leaves out what is in code (hidden items): every value it shows must be the expected one.
                Check(differ.Length==0,"Batch_TheSecondRomIsItsOwnRun "+differ);}
            foreach(string path in roms)if(Directory.Exists(path))Directory.Delete(path,true);else File.Delete(path);
        }
        Console.WriteLine($"Completed {checks} DS official profile checks on {game}, {failures} failures.");return failures==0?0:1;
    }
    /// <summary><c>--nds-official-batch</c>: ROMs of one official profile, to play them. The source is only read and nothing is replaced.</summary>
    internal static int Batch(string rom,string folder,string key,string name,int count,string master,string[] addons)
    {
        Console.OutputEncoding=System.Text.Encoding.UTF8;Directory.CreateDirectory(folder);
        using var project=Open(rom);var s=NdsProfiles.Select(OfficialCatalog.Load(OfficialCatalogRuntimeChecks.CatalogFolder()!),key,NdsProfiles.GameOf(project.GameCode),addons);
        foreach(string path in NdsProfiles.Batch(project,s.Document,DrSeed.Parse(master),count,folder,name,s))Console.WriteLine(path+" "+Sum(path));
        return 0;
    }
    private static NdsSession Open(string source)=>Directory.Exists(source)?BdspSession.Open(source,null):NdsProject.Open(source,false);
    private static string Sum(string path)=>NdsProfiles.Sum(path);
    private static Dictionary<int,int> Bst(NdsSession p)=>p.Read(NdsSection.Pokemon).Where(c=>c.Local.StartsWith("Stat",StringComparison.Ordinal)).GroupBy(c=>c.Entry).ToDictionary(g=>g.Key,g=>g.Sum(c=>c.Value));
    /// <summary>Every table the editors read, as text; the operations of the history are part of it only when they are tweaks (code).</summary>
    /// <param name="readable">The ROM whose sections are compared: one already changed is read as a romhack, without those in code.</param>
    private static string Print(NdsSession p,NdsSession? readable=null)
    {
        using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach(var section in Enum.GetValues<NdsSection>())if((readable??p).SectionProblem(section) is null)foreach(var c in p.Read(section))sha.AppendData(System.Text.Encoding.UTF8.GetBytes(c.Key+"="+c.Value+";"));
        foreach(var o in p.History.Where(o=>o.Recipe["Kind"]?.GetValue<string>()=="Tweaks"))sha.AppendData(System.Text.Encoding.UTF8.GetBytes(o.Recipe.ToJsonString()));
        return Convert.ToHexString(sha.GetHashAndReset());
    }
}
