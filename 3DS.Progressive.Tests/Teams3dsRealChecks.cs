using System.IO;
using pk3DS.Core.CTR;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>Trainers with several teams, on a copy of a real 3DS game: tables, code, editing, a second randomization, history and profile.</summary>
internal static class Teams3dsRealChecks
{
    internal static void Run(string game,Func<GameProjectSession> copy,Action<bool,string> check)
    {
        string tag=game+" · teams: ";var project=copy();string family=GameCodeTweaksService.FamilyOf(project)!;
        GameProjectSession Open(GameProjectSession p)=>GameProjectSession.Open(p.ProjectRoot,false);
        string Archive(GameProjectSession p,string name)=>Path.Combine(p.GameConfiguration.RomFS,p.GameConfiguration.GetGARCReference(name).Reference);
        byte[][] Table(GameProjectSession p,string name)=>new GARC.MemGARC(File.ReadAllBytes(Archive(p,name))).Files;
        string Hash(GameProjectSession p)=>string.Join("|",new[]{Archive(p,"trdata"),Archive(p,"trpoke"),GameCodeTweaksService.CodePath(p)}.Select(f=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))));
        var editor=new GameTrainerService(project);var options=EditorValues.Flatten(editor.RandomOptions);
        check(editor.SeveralTeams&&options.GetValueOrDefault("TeamVariants")==1,tag+"the option is offered");
        int entries=editor.Entries.Count;int[] all=[..editor.Entries.Select(e=>e.Id)];string clean=Hash(project);byte[] code=File.ReadAllBytes(GameCodeTweaksService.CodePath(project));
        options["CHK_RandomPKM"]=0;options["TeamVariants"]=2;bool refused=false;try{editor.Preview(options,all);}catch(ArgumentException){refused=true;}
        check(refused,tag+"without random species it is refused");
        options["CHK_RandomPKM"]=1;options["TeamVariants"]=3;var proposal=editor.Preview(options,all);check(Hash(project)==clean,tag+"the preview writes nothing");
        editor.Apply(proposal);project=Open(project);editor=new(project);var others=editor.OtherTeams();var owners=others.Values.GroupBy(o=>o.Owner).ToArray();
        check(owners.Length>=20&&owners.All(g=>g.Count()==2)&&editor.Entries.Count==entries+others.Count&&others.Keys.Min()==entries+1,tag+$"{owners.Length} trainers with three teams, {entries} entries of the game");
        Dictionary<string,int> Values(int id)=>EditorValues.Flatten(editor.Read(id));
        int[] Species(int id){var v=Values(id);return [..Enumerable.Range(0,v["Count"]).Select(i=>v[$"P{i}.Species"])];}
        int[] Levels(int id){var v=Values(id);return [..Enumerable.Range(0,v["Count"]).Select(i=>v[$"P{i}.Level"])];}
        int different=others.Count(o=>!Species(o.Key).SequenceEqual(Species(o.Value.Owner)));
        check(different>others.Count*9/10&&others.All(o=>Values(o.Key)["Class"]==Values(o.Value.Owner)["Class"]||options.GetValueOrDefault("CHK_RandomClass")==1)&&others.All(o=>Levels(o.Key).Length>0&&Levels(o.Key).Max()==Levels(o.Value.Owner).Max()),tag+$"{different} of {others.Count} teams are different, with the same highest level");
        byte[] now=File.ReadAllBytes(GameCodeTweaksService.CodePath(project));int[] changed=[..Enumerable.Range(0,code.Length/4).Where(i=>!code.AsSpan(i*4,4).SequenceEqual(now.AsSpan(i*4,4)))];
        check(TrainerTeams3ds.Read(family,now)==true&&code.Length==now.Length&&changed.Length is >20 and <=27,tag+changed.Length+" words of code.bin");
        if(Environment.GetEnvironmentVariable("MECHANICS_KEEP") is {Length:>0} keep)
        {
            File.WriteAllBytes(Path.Combine(keep,game+"-teams-code.bin"),now);
            using var rows=new BinaryWriter(File.Create(Path.Combine(keep,game+"-teams-trdata.bin")));foreach(var h in Table(project,"trdata")){byte[] fixedSize=new byte[24];h.CopyTo(fixedSize,0);rows.Write(fixedSize);}
        }
        // A trainer without other teams is as in the same randomization without the option.
        var single=copy();var alone=new GameTrainerService(single);var plain=new Dictionary<string,int>(options){["TeamVariants"]=1};
        int seed=77;alone.Apply(alone.Preview(plain,all,RngContext.Legacy(seed,RngContext.GlobalUtilRand)));
        var twin=copy();var several=new GameTrainerService(twin);several.Apply(several.Preview(options,all,RngContext.Legacy(seed,RngContext.GlobalUtilRand)));
        var (ta,tb)=(Table(single,"trpoke"),Table(twin,"trpoke"));check(ta.Length==entries+1&&Enumerable.Range(0,ta.Length).All(i=>ta[i].AsSpan().SequenceEqual(tb[i])),tag+"the first team of every trainer is the one it would have without the option");
        // By hand, a second randomization and the history.
        int extra=others.Keys.Max(),boss=others[extra].Owner;var edit=Values(extra);edit["P0.Level"]=37;editor.Save(extra,edit);editor=new(project=Open(project));check(Values(extra)["P0.Level"]==37&&editor.OtherTeams().Count==others.Count,tag+"another team is edited by hand");
        var second=new Dictionary<string,int>(options){["TeamVariants"]=1};var had=Species(extra);editor.Apply(editor.Preview(second,[boss]));editor=new(project=Open(project));
        check(editor.OtherTeams().Count==others.Count&&!Species(extra).SequenceEqual(had),tag+"randomizing the trainer again also changes its other teams");
        string last=Hash(project);var profile=ProfileV2FromHistory.FromProject(project.History,new(DateTime.UtcNow,"teams",AppVersion:"1.1.0-preview.12"));
        var target=copy();var plan=ProfileRunner.Plan(profile.Document,target,new());check(plan.Executable&&extra>entries,tag+$"team {extra}: the profile of its history can run "+string.Join(" | ",plan.Problems.Select(p=>p.Code+": "+p.Message)));
        ProfileRunner.ExecuteAsync(plan,target).GetAwaiter().GetResult();check(Hash(Open(target))==last,tag+"the profile gives the same files");
        if(project.GameConfiguration.XY){var classes=new GameXYTrainerClassService(project);check(classes.Preview() is not null,tag+"the classes can still be restored");}
    }
}
