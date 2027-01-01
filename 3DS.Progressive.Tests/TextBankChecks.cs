using System.IO;
using pk3DS.Core;
using pk3DS.Core.NDS;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Bdsp;
using ThreeDS.Progressive.Services.Nds;
using ThreeDS.Progressive.Services.Switch;

/// <summary>The text editor of DS, Diamond/Pearl and Sword/Shield: every line of the games comes back as it was, and what is typed is what the mod or the ROM has.</summary>
internal static class TextBankChecks
{
    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        foreach(var (codes,name,units) in new[]{(TextCodes.Switch,"Switch",new ushort[]{'a','\n',0x10,1,0xBE00,0x10,1,0xBE01,0x10,3,0x102,0,7,'[','\\',9,0xE08D,0x10}),(TextCodes.Gen5,"Gen5",new ushort[]{'a',0xFFFE,0xF000,0xBE00,0,0xF000,0xBE01,0,0xF000,0x102,2,0,7,'[','\\',9,0xF000})})
        {
            string text=codes.Show(units);check(codes.Parse(text).SequenceEqual(units)&&text.StartsWith("a\\n\\r\\c[VAR 0102(0000,0007)]\\[\\\\[HEX 0009]",StringComparison.Ordinal),"Texts_CodesRoundTrip_"+name+" "+text);
            foreach(string bad in new[]{"[VAR 0102","[COLOR 1]","\\q","a\\","[VAR 01G2]","[HEX 1FFFF]","a\nb","[VAR 1(2]"})reject(()=>codes.Parse(bad),"Texts_Refuses_"+name+"_"+bad.Replace("\n","␤"));
        }
        check(TextTitles.Of("ss_wazaname")=="Nombres de movimientos"&&TextTitles.Of("dp_scenario3")=="Historia y diálogos"&&TextTitles.Of("otro")=="","Texts_KnownTitles");
    }

    /// <summary>The page over texts made for the check: what it lists, searches, saves and refuses.</summary>
    internal static void Ui(Action<bool,string> check)
    {
        void Wait(Task task){var frame=new System.Windows.Threading.DispatcherFrame();task.ContinueWith(_=>frame.Continue=false,TaskScheduler.FromCurrentSynchronizationContext());System.Windows.Threading.Dispatcher.PushFrame(frame);task.GetAwaiter().GetResult();}
        if(SynchronizationContext.Current is null)SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        var data=new Dictionary<string,string[]>{["a:1"]=["Uno","Dos",""],["a:2"]=["Hola [VAR 0100]","Adiós"],["a:3"]=["",""]};var saved=new List<string>();
        var source=new ThreeDS.Progressive.TextBankSource([("a","Primero"),("b","Segundo")],g=>g=="a"?[..data.Select(p=>new GameTextBankFile(p.Key,p.Key=="a:1"?"Números":"",[..p.Value]))]:[],
            (file,lines)=>{if(lines.Values.Any(l=>l.Contains("mal")))throw new InvalidDataException("no");foreach(var (i,text) in lines){data[file][i]=text;saved.Add(file+"|"+i+"|"+text);}return lines.Count;},"Grupo","Códigos.");
        var view=new ThreeDS.Progressive.TextBankView(source);Wait(view.Ready);
        check(view.FileCount==2&&view.Rows.Select(r=>r.Value).SequenceEqual(["Uno","Dos",""])&&!view.HasPendingChanges&&view.ConfirmLeave(),"TextBankUi_OpensTheFirstFileAndHidesTheEmptyOnes");
        view.Rows[1].Value="Two";check(view.HasPendingChanges&&view.Save()&&saved.SequenceEqual(["a:1|1|Two"])&&!view.HasPendingChanges&&view.StatusText.StartsWith("1 línea guardada"),"TextBankUi_SavesOnlyTheChangedLine");
        view.Rows[0].Value="mal";check(!view.Save()&&view.HasPendingChanges&&data["a:1"][0]=="Uno"&&view.StatusText.Contains("no"),"TextBankUi_ARefusedLineStaysToBeCorrected");view.Rows[0].Value="Uno";
        check(view.Find("hola")==1&&view.Find("nadie")==0&&view.Find("Two")==1&&view.OpenLine("a:2",1)&&view.Rows.Count==2&&!view.OpenLine("a:9",0),"TextBankUi_SearchesEveryFileAndOpensTheLine");
        Wait(view.SelectGroupAsync(1));check(view.FileCount==0&&view.Rows.Count==0&&!view.Save(),"TextBankUi_AGroupWithoutTexts");Wait(view.SelectGroupAsync(0));check(view.FileCount==2&&view.Rows[1].Value=="Two","TextBankUi_BackToTheFirstGroup");
    }

    internal static void Real(string path,Action<bool,string> check)
    {
        if(path.EndsWith(".nds",StringComparison.OrdinalIgnoreCase))Ds(path,check);
        else if(File.Exists(Path.Combine(path,"exefs/main.npdm"))&&Directory.Exists(Path.Combine(path,"romfs/bin/message")))Sword(path,check);
        else Bdsp(path,check);
    }

    private static void Ds(string rom,Action<bool,string> check)
    {
        using var project=NdsProject.Open(rom,false);string game=project.Game+": ";
        foreach(var (group,_) in project.TextGroups)
        {
            var files=project.TextFiles(group);int lines=0;var wrong=new List<string>();
            foreach(var file in files.Where((f,i)=>f.Title.Length>0||i%7==0))
            {
                // Every line with something in it changes and reads back as typed.
                var edits=file.Lines.Select((l,i)=>(l,i)).Where(x=>x.l.Length>0).ToDictionary(x=>x.i,x=>"A"+x.l);if(edits.Count==0)continue;lines+=edits.Count;
                try{if(project.PreviewText(file.Key,edits).Result.Changes.Count!=edits.Count)wrong.Add(file.Key);}catch(Exception e)when(e is InvalidDataException or ArgumentException){wrong.Add(file.Key+" "+e.Message);}
            }
            check(files.Count>200&&lines>1000&&wrong.Count==0,$"{game}{group}: {files.Count} files, {lines} lines come back {string.Join(" | ",wrong.Take(4))}");
        }
        string first=project.TextGroups[0].Key;var names=project.TextFiles(first).Single(f=>f.Title=="nombres de movimientos");string before=names.Lines[33];int size=names.Lines.Count;
        project.Apply(project.PreviewText(names.Key,new Dictionary<int,string>{[33]="Golpazo"}));var now=project.TextFiles(first).Single(f=>f.Key==names.Key);
        check(now.Lines[33]=="Golpazo"&&now.Lines.Count==size&&now.Lines.Where((l,i)=>i!=33).SequenceEqual(names.Lines.Where((l,i)=>i!=33))&&project.History[^1].Changes.Count==1&&project.Describe(project.History[^1].Changes[0]).Contains(before+"» → «Golpazo"),game+"one name changes: "+project.Describe(project.History[^1].Changes[0]));
        check(project.PreviewText(names.Key,new Dictionary<int,string>{[33]="Golpazo"}).Result.Changes.Count==0,game+"the same text is not a change");
        string Reject(string file,int line,string text){try{project.PreviewText(file,new Dictionary<int,string>{[line]=text});return "";}catch(Exception e)when(e is ArgumentException or InvalidDataException){return e.Message;}}
        check(Reject(names.Key,99999,"x")!=""&&Reject("Nada:3",0,"x")!=""&&Reject(first+":99999",0,"x")!=""&&Reject(names.Key,33,"\\x12")!="",game+"unknown lines, files and codes are refused");
        string folder=Path.Combine(Path.GetTempPath(),"nds-texts-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        try
        {
            string made=Path.Combine(folder,"a.nds"),again=Path.Combine(folder,"b.nds");project.Export(made);var profile=NdsProfiles.FromRecipe(project.CaptureGlobal(),"Textos",DateTime.UtcNow);
            using(var other=NdsProject.Open(rom,false)){NdsProfiles.Apply(other,NdsProfiles.Plan(other,profile,5));other.Export(again);}
            check(profile.Operations.Single().Type=="nds.text"&&File.ReadAllBytes(made).AsSpan().SequenceEqual(File.ReadAllBytes(again)),game+"the profile gives the same ROM");
            using var open=NdsProject.Open(made,true);check(open.MoveNames[33]=="Golpazo",game+"the new ROM has the new name");
        }
        finally{Directory.Delete(folder,true);}
    }

    private static void Bdsp(string root,Action<bool,string> check)
    {
        var p=BdspSession.Open(root,null);string game=p.Game+": ";
        foreach(string language in new[]{"spanish","jpn_kanji"})
        {
            var files=p.TextFiles(language);var edited=p.Clean();int lines=0;var wrong=new List<string>();
            foreach(var file in files)
            {
                var edits=file.Lines.Select((l,i)=>(l,i)).Where(x=>x.l.Length>0).ToDictionary(x=>x.i,x=>"A"+x.l);if(edits.Count==0)continue;lines+=edits.Count;
                try{edited.Apply(edited.PreviewText(file.Key,edits));edited.Apply(edited.PreviewText(file.Key,edits.ToDictionary(e=>e.Key,e=>e.Value[1..])));}catch(Exception e)when(e is InvalidDataException or ArgumentException){wrong.Add(file.Key+" "+e.Message);}
            }
            // Written back as they were: the same lines again, and almost every line with the same words inside.
            var back=edited.TextFiles(language);check(files.Count>60&&lines>10000&&wrong.Count==0&&back.Zip(files).All(x=>x.First.Lines.SequenceEqual(x.Second.Lines)),$"{game}{language}: {files.Count} files, {lines} lines come back {string.Join(" | ",wrong.Take(4))}");
        }
        var names=p.TextFiles("spanish").Single(f=>f.Key=="spanish_ss_wazaname");var species=p.TextFiles("spanish").Single(f=>f.Key=="spanish_ss_monsname");
        p.Apply(p.PreviewText(names.Key,new Dictionary<int,string>{[33]="Golpazo"}));p.Apply(p.PreviewText(species.Key,new Dictionary<int,string>{[1]="Bulba"}));
        string story=p.TextFiles("spanish").Where(f=>f.Title=="Historia y diálogos").SelectMany(f=>f.Lines.Select((l,i)=>(f.Key,l,i))).First(x=>x.l.Contains("[TAG 0]")&&x.l.Contains("\\r")) is var s?s.Key+"|"+s.i:"";var at=story.Split('|');
        p.Apply(p.PreviewText(at[0],new Dictionary<int,string>{[int.Parse(at[1])]="Hola, [TAG 0].\\nEsto es <color=#FF0000FF>rojo</color>.[WAIT 0.5]\\rFin."}));
        string Reject(string file,int line,string text){try{p.PreviewText(file,new Dictionary<int,string>{[line]=text});return "";}catch(Exception e)when(e is ArgumentException or InvalidDataException){return e.Message;}}
        check(Reject(names.Key,33,"[TAG 9]")!=""&&Reject(names.Key,99999,"x")!=""&&Reject("spanish_nada",0,"x")!=""&&Reject("x",0,"x")!="",game+"unknown data, lines and files are refused");
        string folder=Path.Combine(Path.GetTempPath(),"bdsp-texts-"+Guid.NewGuid().ToString("N"));
        try
        {
            p.Export(folder,false);var read=BdspSession.Open(root,null).OpenOver(folder);
            check(read.TextFiles("spanish").Single(f=>f.Key==at[0]).Lines[int.Parse(at[1])].StartsWith("Hola, [TAG 0].\\nEsto es <color=#FF0000FF>rojo</color>.[WAIT 0.5]\\rFin.",StringComparison.Ordinal)&&read.TextFiles("spanish").Single(f=>f.Key==names.Key).Lines[33]=="Golpazo"&&read.TextFiles("spanish").Single(f=>f.Key==species.Key).Lines[1]=="Bulba",game+"the mod has the new lines");
            var profile=NdsProfiles.FromRecipe(p.CaptureGlobal(),"Textos",DateTime.UtcNow);var other=p.Clean();NdsProfiles.Apply(other,NdsProfiles.Plan(other,profile,5));var a=p.Data.ChangedFiles();var b=other.Data.ChangedFiles();
            check(profile.Operations.All(o=>o.Type=="bdsp.text")&&a.Count==2&&a.Count==b.Count&&a.All(x=>x.Value.AsSpan().SequenceEqual(b[x.Key])),game+"the profile gives the same mod");
        }
        finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
        while(p.Undo()){}check(!p.HasChanges&&p.Data.ChangedFiles().Count==0,game+"undo takes them away");
    }

    private static void Sword(string root,Action<bool,string> check)
    {
        var project=SwordShieldProject.Open(root);string game=project.Identity.Game+": ";project.UndoEnabled=true;
        // Writing every line again gives the same bytes: the format is the one of the game, in all the languages.
        int files=0,lines=0;var wrong=new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.ForEach(Directory.GetFiles(Path.Combine(root,"romfs/bin/message"),"*.dat",SearchOption.AllDirectories).Where(f=>new DirectoryInfo(Path.GetDirectoryName(f)!).Name is "common" or "script"),new(){MaxDegreeOfParallelism=4},f=>
        {
            byte[] data=File.ReadAllBytes(f);var read=SwordShieldText.Lines(data);Interlocked.Increment(ref files);Interlocked.Add(ref lines,read.Count);
            try{if(!SwordShieldText.Replace(data,read.Select((l,i)=>(l,i)).ToDictionary(x=>x.i,x=>x.l)).AsSpan().SequenceEqual(data)||!SwordShieldText.Replace(data,new Dictionary<int,string>()).AsSpan().SequenceEqual(data))wrong.Add(Path.GetFileName(f));}catch(InvalidDataException e){wrong.Add(Path.GetFileName(f)+" "+e.Message);}
        });
        check(files>5000&&wrong.IsEmpty,$"{game}{files} files, {lines} lines keep their bytes {string.Join(" | ",wrong.Take(4))}");
        var spanish=project.TextFiles("Spanish");var names=spanish.Single(f=>f.Key=="Spanish/common/wazaname");string before=project.RevisionHash,old=names.Lines[33];
        check(project.TextGroups.Count==10&&spanish.Count>900&&project.ChangeText(names.Key,new Dictionary<int,string>{[33]=old})==0&&project.RevisionHash==before,game+spanish.Count+" files in Spanish; the same text is not a change");
        int changed=project.ChangeText(names.Key,new Dictionary<int,string>{[33]="Golpazo",[1]=names.Lines[1]});var talk=spanish.First(f=>f.Key.Contains("/script/")&&f.Lines.Any(l=>l.Contains("[VAR")));int line=talk.Lines.ToList().FindIndex(l=>l.Contains("[VAR"));
        project.ChangeText(talk.Key,new Dictionary<int,string>{[line]=talk.Lines[line]+"\\rFin."});
        string Reject(string file,int l,string text){try{project.ChangeText(file,new Dictionary<int,string>{[l]=text});return "";}catch(Exception e)when(e is ArgumentException or InvalidDataException){return e.Message;}}
        check(changed==1&&project.TextHistory.Count==2&&Reject("../x/y",0,"x")!=""&&Reject("Spanish/common/../a",0,"x")!=""&&Reject("Spanish/common/nada",0,"x")!=""&&Reject(names.Key,99999,"x")!=""&&Reject(names.Key,1,"[VAR")!=""&&project.TextHistory.Count==2,game+"one line changes; unknown files, lines and codes are refused");
        string temp=Path.Combine(Path.GetTempPath(),"swsh-texts-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            project.Export(Path.Combine(temp,"mod"),SwitchModLayout.Ryujinx);string romfs=Path.Combine(temp,"mod/romfs/bin/message");
            var made=SwordShieldText.Lines(File.ReadAllBytes(Path.Combine(romfs,names.Key+".dat")));check(Directory.GetFiles(romfs,"*",SearchOption.AllDirectories).Length==2&&made[33]=="Golpazo"&&made.Where((l,i)=>i!=33).SequenceEqual(names.Lines.Where((l,i)=>i!=33))&&SwordShieldText.Lines(File.ReadAllBytes(Path.Combine(romfs,talk.Key+".dat")))[line].EndsWith("\\rFin."),game+"the mod has only the two files, with the new lines");
            var recipe=project.CaptureGlobal();var profile=SwitchProfiles.FromRecipe(recipe,"Textos",DateTime.UtcNow);var other=SwordShieldProject.Open(root);other.ApplyGlobal(other.PreviewGlobal(recipe,keepSeeds:true));
            check(profile.Operations.Count(o=>o.Type=="nx.text.manual")==2&&other.RevisionHash==project.RevisionHash&&other.TextHistory.Count==2,game+"the recipe and Profile V2 repeat them");
            check(ThreeDS.Progressive.SwitchHistoryView.BuildGroups(project).Count(g=>g.Title.Contains("Textos del juego"))==2,game+"the history names them");
        }
        finally{Directory.Delete(temp,true);}
        project.ChangeText(names.Key,new Dictionary<int,string>{[33]=old});check(!project.TextFiles("Spanish").Single(f=>f.Key==names.Key).Lines.Contains("Golpazo")&&project.CurrentFile("bin/message/"+names.Key+".dat") is null,game+"the original line leaves the file as it was");
        project.Undo();project.Undo();project.Undo();check(!project.HasChanges&&project.RevisionHash==before&&project.TextHistory.Count==0,game+"undo takes them away");
    }
}
