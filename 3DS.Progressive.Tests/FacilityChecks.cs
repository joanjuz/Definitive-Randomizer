using System.IO;
using pk3DS.Core.NDS;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Bdsp;
using ThreeDS.Progressive.Services.Nds;
using ThreeDS.Progressive.Services.Switch;

/// <summary>The trainers and Pokémon of the battle facilities on a real game: what is read, one edit of each kind, undo, recipe and profile.</summary>
internal static class FacilityChecks
{
    internal static void Real(string path,Action<bool,string> check)
    {
        if(path.EndsWith(".nds",StringComparison.OrdinalIgnoreCase))Ds(path,check);
        else if(File.Exists(Path.Combine(path,"exefs/main.npdm"))&&Directory.Exists(Path.Combine(path,"romfs/bin/field/param/battle_tower")))Sword(path,check);
        else Bdsp(path,check);
    }
    private static string Refused(Action a){try{a();return "";}catch(Exception e)when(e is ArgumentException or InvalidDataException){return e.Message;}}

    private static void Ds(string rom,Action<bool,string> check)
    {
        using var project=NdsProject.Open(rom,false);string game=project.Game+": ";const NdsSection s=NdsSection.Facilities;
        Dictionary<string,NdsCell> Now()=>project.Read(s).ToDictionary(c=>c.Key);
        check(project.SectionProblem(s) is null,game+"the facilities can be edited "+project.SectionProblem(s));var first=Now();
        var facilities=NdsFacility.Of(project.GameCode);var sets=first.Values.Where(c=>c.Local=="Species").ToArray();var trainers=first.Values.Where(c=>c.Local=="Choice0").ToArray();
        check(facilities.Count==(project.GameCode.StartsWith("IRD",StringComparison.Ordinal)?5:1)&&Enumerable.Range(0,facilities.Count).All(f=>sets.Count(c=>c.Entry/10000==f)>=369&&trainers.Count(c=>c.Entry/10000==f)>=68),$"{game}{trainers.Length} trainers and {sets.Length} Pokémon in {facilities.Count} facilities");
        check(first.Values.Where(c=>c.Kind==NdsValueKind.Option&&c.Local.StartsWith("Choice",StringComparison.Ordinal)).All(c=>first.ContainsKey(c.Entry/10000*10000+5000+c.Value+":Species")),game+"every trainer chooses Pokémon that exist");
        check(sets.All(c=>c.Value<project.SpeciesNames.Count)&&first.Values.Where(c=>c.Kind==NdsValueKind.Item).All(c=>c.Value==0||project.ItemNames[c.Value].Length>0)&&trainers.Where(t=>facilities[t.Entry/10000].Names>=0).All(t=>t.EntryName.Split(" · ").Length==3),game+"species, items and names are known: "+trainers[0].EntryName+" / "+trainers.Last(t=>t.Entry<5000).EntryName+" / "+sets[24].EntryName);
        int efforts=sets.Count(c=>Enumerable.Range(0,6).Count(i=>first[c.Entry+":Effort"+i].Value==1) is 2 or 3);check(facilities.Count>1||efforts>sets.Length*8/10,$"{game}{efforts} of {sets.Length} share their effort points between two or three stats");
        // One value of each kind in every facility; the rest of the section stays as it was.
        var edits=new Dictionary<string,int>();
        for(int f=0;f<facilities.Count;f++)
        {
            int set=sets.First(c=>c.Entry/10000==f).Entry,who=trainers.First(c=>c.Entry/10000==f).Entry;
            foreach(var (key,value) in new[]{("Species",25),("Form",0),("Nature",5),("Item",234),("Move1",1),("Move4",2)})edits[set+":"+key]=first[set+":"+key].Value==value?(value==0?0:value+1):value;
            for(int i=0;i<6;i++)edits[set+":Effort"+i]=1-first[set+":Effort"+i].Value;
            edits[who+":Choice0"]=sets.First(c=>c.Entry/10000==f&&c.Entry-f*10000-5000!=first[who+":Choice0"].Value).Entry-f*10000-5000;if(facilities[f].HasClass)edits[who+":Class"]=first[who+":Class"].Value+1;
        }
        project.Apply(project.PreviewEdits(s,edits));var after=Now();var wrong=first.Keys.Where(k=>after[k].Value!=edits.GetValueOrDefault(k,first[k].Value)).ToArray();check(after.Count==first.Count&&wrong.Length==0,game+"only what was edited changes "+string.Join(" ",wrong.Take(4)));
        int empty=Enumerable.Range(0,sets.Max(c=>c.Entry)%5000).FirstOrDefault(i=>!first.ContainsKey(5000+i+":Species"));
        check(Refused(()=>project.PreviewEdits(s,new Dictionary<string,int>{[trainers[0].Entry+":Choice1"]=empty})).Contains("vacío")&&Refused(()=>project.PreviewEdits(s,Enumerable.Range(1,4).ToDictionary(m=>sets[3].Entry+":Move"+m,_=>0))).Contains("movimiento"),game+"an empty Pokémon and one without moves are refused");
        var editor=new NdsRecordEditor(project,s);check(editor.RandomOptions.Count==0&&editor.Entries.Count==first.Values.Select(c=>c.Entry).Distinct().Count()&&editor.Read(sets[0].Entry).Count==3,game+"the page has a record for each trainer and Pokémon");
        string folder=Path.Combine(Path.GetTempPath(),"nds-facility-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        try
        {
            string made=Path.Combine(folder,"a.nds"),again=Path.Combine(folder,"b.nds");project.Export(made);var recipe=project.CaptureGlobal();
            using(var other=NdsProject.Open(rom,false)){other.ApplyGlobal(recipe,newSeeds:false);other.Export(again);}
            check(File.ReadAllBytes(made).AsSpan().SequenceEqual(File.ReadAllBytes(again)),game+"the recipe gives the same ROM");
            using(var open=NdsProject.Open(made,true)){var kept=open.Read(s).ToDictionary(c=>c.Key,c=>c.Value);check(after.All(p=>kept[p.Key]==p.Value.Value),game+"the new ROM has the edits");}
            using(var over=NdsProject.OpenOver(rom,made,out var refused,out _)){var seen=over.Read(s).ToDictionary(c=>c.Key,c=>c.Value);check(!refused.ContainsKey(s)&&after.All(p=>seen[p.Key]==p.Value.Value),game+"the comparison of ROMs sees them");}
        }
        finally{Directory.Delete(folder,true);}
        project.Apply(project.PreviewEdits(s,edits.ToDictionary(e=>e.Key,e=>first[e.Key].Value)));check(Now().All(p=>p.Value.Value==first[p.Key].Value),game+"the original values can be written back");
    }

    private static void Sword(string root,Action<bool,string> check)
    {
        var project=SwordShieldProject.Open(root);const string game="Espada: ";const SwordShieldDataSection s=SwordShieldDataSection.Facilities;
        var rows=project.ReadData(s);var first=rows.ToDictionary(c=>c.Key,c=>c.Value);var sets=rows.Where(c=>c.Field=="Especie").ToArray();
        check(sets.Length==922&&rows.Where(c=>c.Entry<SwordShieldTower.FirstPokemon).Select(c=>c.Entry).Distinct().Count()==177&&sets.All(c=>project.Entries.Any(e=>e.Species==c.Value)),game+"177 trainers and 922 Pokémon");
        string Key(int entry,string field)=>rows.Single(c=>c.Entry==entry&&c.Slot==0&&c.Field==field).Key;
        string before=project.RevisionHash;project.UndoEnabled=true;
        // Form and all the stats at once: the row of the game leaves out most of them.
        int set=SwordShieldTower.FirstPokemon+40,other=SwordShieldTower.FirstPokemon+900;var edits=new Dictionary<string,int>{[Key(set,"Especie")]=52,[Key(set,"Forma")]=2,[Key(set,"Naturaleza")]=0,[Key(set,"Objeto equipado")]=0,[Key(set,"Movimiento 4")]=0,[Key(set,"Movimiento 1")]=1,[Key(set,"IV (iguales en las seis estadísticas)")]=31,[Key(other,"Movimiento 2")]=33,[Key(0,"Pokémon")]=first[Key(0,"Pokémon")]==7?8:7};
        foreach(string stat in new[]{"PS","Ataque","Defensa","Ataque Especial","Defensa Especial","Velocidad"})edits[Key(set,"EV "+stat)]=1-first[Key(set,"EV "+stat)];
        void Edit(IReadOnlyDictionary<string,int> e)=>project.ApplyData(project.PreviewData(s,[..e.Where(p=>project.ReadData(s).Single(c=>c.Key==p.Key).Value!=p.Value).Select(p=>new SwordShieldDataEdit(p.Key,p.Value))]));
        Edit(edits);var after=project.ReadData(s).ToDictionary(c=>c.Key,c=>c.Value);var wrong=first.Keys.Where(k=>after[k]!=edits.GetValueOrDefault(k,first[k])).ToArray();check(wrong.Length==0&&after.Count==first.Count,game+"only what was edited changes "+string.Join(" ",wrong.Take(4)));
        byte[] original=File.ReadAllBytes(Path.Combine(root,"romfs",SwordShieldTower.PokemonPath)),now=project.CurrentFile(SwordShieldTower.PokemonPath)!;
        // What the page does not show is kept in the row that moved.
        var (a,b)=(new SwitchFlatBuffer(original),new SwitchFlatBuffer(now));int[] ra=a.Tables(a.Root,0),rb=b.Tables(b.Root,0);int At(SwitchFlatBuffer x,int row,int f,int w)=>x.Field(row,f,w) is >=0 and var at?w==1?x.Data[at]:x.I32(at):0;
        check(ra.Length==rb.Length&&now.Length-original.Length is >0 and <200&&new[]{3,8,14}.All(f=>At(a,ra[40],f,1)==At(b,rb[40],f,1))&&new[]{11,12,21}.All(f=>At(a,ra[40],f,4)==At(b,rb[40],f,4))&&Enumerable.Range(15,6).All(f=>At(b,rb[40],f,4)==31),$"{game}the row keeps its other values and the file grows {now.Length-original.Length} bytes");
        int size=now.Length;Edit(new Dictionary<string,int>{[Key(set,"Forma")]=1});check(project.CurrentFile(SwordShieldTower.PokemonPath)!.Length==size,game+"a row that moved is edited in its place");project.Undo();
        check(Refused(()=>project.PreviewData(s,[..Enumerable.Range(1,4).Select(m=>new SwordShieldDataEdit(Key(other,"Movimiento "+m),0))])).Contains("movimiento")&&Refused(()=>project.PreviewData(s,[new(Key(other,"Forma"),60)])).Length>0,game+"a Pokémon without moves and a form that does not exist are refused");
        var editor=new SwordShieldRecordEditor(project,s);check(editor.RandomOptions.Count==0&&editor.Entries.Count==177+922&&editor.Read(0).Single().Fields[0].Choices!.Count==922&&editor.Read(set).Count==3&&editor.Entries[3].Name.Split(" · ")[1].Length>0,game+"the page: "+editor.Entries[3].Name+" / "+editor.Entries[177+40].Name);
        var recipe=project.CaptureGlobal();string made=project.RevisionHash;while(project.CanUndo)project.Undo();check(project.RevisionHash==before&&!project.HasChanges,game+"undo leaves the tower as in the game");
        var replay=project.PreviewGlobal(recipe,default,true);project.ApplyGlobal(replay);check(project.RevisionHash==made,game+"the recipe gives the same");var profile=SwitchProfiles.FromRecipe(recipe,"p",DateTime.UtcNow);check(profile.Operations.Count()==1,game+"the edit goes to Profile V2");
        while(project.CanUndo)project.Undo();project.UndoEnabled=false;
    }

    private static void Bdsp(string root,Action<bool,string> check)
    {
            using var p=BdspSession.Open(root,null);string game=p.Game+": ";const NdsSection s=NdsSection.Facilities;var first=p.Read(s).ToDictionary(c=>c.Key);
            var sets=first.Values.Where(c=>c.Local=="MonsNo").ToArray();var teams=first.Values.Where(c=>c.Local=="Choice0").ToArray();
            check(sets.Length==1068&&teams.Count(c=>c.Entry<5000)==1011&&teams.Count(c=>c.Entry is >=5000 and <10000)==992&&first.Values.Count(c=>c.Entry<5000&&c.Local.StartsWith("Choice",StringComparison.Ordinal))==3033,$"{game}{teams.Length} battles and {sets.Length} Pokémon: {teams[0].EntryName} / {teams[^1].EntryName} / {sets[30].EntryName}");
            int set=sets[30].Entry;var edits=new Dictionary<string,int>{[set+":MonsNo"]=25,[set+":Seikaku"]=1,[set+":Item"]=234,[set+":Waza1"]=1,[set+":IsRare"]=1,[set+":TalentAgi"]=3,["0:Choice0"]=30,["0:Trainer0"]=5,["5000:Choice3"]=31};foreach(string f in new[]{"Hp","Atk","Def","SpAtk","SpDef","Agi"})edits[set+":Effort"+f]=f=="Hp"?252:f=="Agi"?252:0;
            p.Apply(p.PreviewEdits(s,edits));var now=p.Read(s).ToDictionary(c=>c.Key,c=>c.Value);var wrong=first.Keys.Where(k=>now[k]!=edits.GetValueOrDefault(k,first[k].Value)).ToArray();
            check(wrong.All(k=>k==set+":Tokusei"||k==set+":FormNo")&&now[set+":Tokusei"]==9&&p.Data.ChangedFiles().Count==1,game+"only what was edited changes, and the new species has its own ability "+string.Join(" ",wrong));
            check(Refused(()=>p.PreviewEdits(s,new Dictionary<string,int>{[set+":EffortAtk"]=252})).Contains("510")&&Refused(()=>p.PreviewEdits(s,Enumerable.Range(1,4).ToDictionary(m=>set+":Waza"+m,_=>0))).Contains("movimiento"),game+"too much effort and no moves are refused");
            var editor=new NdsRecordEditor(p,s);check(editor.RandomOptions.Count==0&&editor.Entries.Count==1011+992+1068&&editor.Read(set).Count==4,game+"the page has a record for each battle and Pokémon");
            var recipe=p.CaptureGlobal();using(var other=BdspSession.Open(root,null)){other.ApplyGlobal(recipe,newSeeds:false);var again=other.Read(s).ToDictionary(c=>c.Key,c=>c.Value);check(now.All(c=>again[c.Key]==c.Value),game+"the recipe gives the same");}
            p.Undo();check(p.Data.ChangedFiles().Count==0&&p.Read(s).All(c=>first[c.Key].Value==c.Value),game+"undo leaves the tower as in the game");
    }
}
