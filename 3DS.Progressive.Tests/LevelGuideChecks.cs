using System.IO;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Services;

/// <summary>
/// P2.2-G «Guía de niveles»: composition per family (story order, absent parts, Totems, caps), the project reader on synthetic
/// projects (no species, moves or items; no byte, history or seed changed) and its file rules. Synthetic only: no ROM, not in game.
/// </summary>
internal static class LevelGuideChecks
{
    private static readonly DateTime Now=new(2026,12,18,10,30,0);
    private static readonly LevelGuideCaps NoCaps=new(false,["No hay topes de nivel del jugador instalados en este proyecto."]);

    // Synthetic levels: a milestone of window s ends at 10+3s; everyone else at 5+(id%40). Slot 0 is the highest (ace ≠ max).
    private static int[] Levels(int id,int? stage)=>stage is {} s?[12+3*s,9,10+3*s]:[6+id%40,4,5+id%40];

    private static LevelGuideSource Source(string family,string? title,bool trainers=true,bool statics=true,LevelGuideCaps? caps=null,Func<int,string>? name=null)
    {
        var model=LevelGuide.Model(family);
        var stageOf=new Dictionary<int,int>();
        for(int s=0;s<model.Stages.Count;s++)foreach(int id in model.Stages[s].Trainers)stageOf[id]=s;
        var all=model.Stages.SelectMany(s=>s.Trainers).Concat(model.Important).Concat(model.Boss).Distinct();
        var data=all.ToDictionary(id=>id,id=>new LevelGuideTrainer(id,name?.Invoke(id)??"Rival"+id,name is null?"Clase"+id%3:"Clase",Levels(id,stageOf.TryGetValue(id,out int s)?s:null)));
        var levels=model.Totems.Concat(model.PostgameTotems).Concat(model.Ceiling is null?[]:[model.Ceiling]).ToDictionary(t=>t.Entry,t=>20+t.Entry%30);
        return new(family,title,trainers?data:null,trainers?null:"tabla de entrenadores ilegible",statics?levels:null,statics?null:"sin encuentros estáticos",caps??NoCaps);
    }

    private static string Section(string text,string start,string? end)
    {
        int a=text.IndexOf(start,StringComparison.Ordinal);if(a<0)return "";
        int b=end is null?-1:text.IndexOf(end,a,StringComparison.Ordinal);return b<0?text[a..]:text[a..b];
    }

    internal static void Run(Action<bool,string> check)
    {
        var header=new LevelGuideHeader("Perfil aplicado","OF-03 · prueba","2026.12-of04","0123456789ABCDEF");
        foreach(string family in new[]{"XY","ORAS","SM","USUM"})
        {
            var model=LevelGuide.Model(family);
            string text=LevelGuide.Compose(Source(family,null),header,Now,"9.9.9-test");
            string hitos=Section(text,"1. HITOS","2. ENTRENADORES"),important=Section(text,"2. ENTRENADORES","3. TÓTEMS"),totems=Section(text,"3. TÓTEMS","4. TOPES");
            // 1. Milestones: every window that ends at a trainer, numbered in story order, with ace and maximum.
            var windows=model.Stages.Select((s,i)=>(s,i)).Where(x=>x.s.Trainers.Length>0).ToArray();
            int at=-1;bool ordered=true;
            for(int n=0;n<windows.Length;n++)
            {
                int found=hitos.IndexOf($"{n+1,2}. {windows[n].s.Name}",StringComparison.Ordinal);
                ordered&=found>at;at=found;
            }
            check(windows.Length>=4&&ordered,"Guide_"+family+"_MilestonesInStoryOrder");
            var (first,index)=windows[0];
            check(first.Trainers.All(id=>hitos.Contains($"[#{id}] · as Nv. {10+3*index} · máx. Nv. {12+3*index}",StringComparison.Ordinal)),"Guide_"+family+"_MilestoneAceIsTheLastSlotAndMaxTheHighest");
            // 2. Important trainers and bosses: under the window the chronology places them, never the milestones again.
            var milestones=model.Stages.SelectMany(s=>s.Trainers).ToHashSet();
            var placed=model.Important.Concat(model.Boss).Where(id=>!milestones.Contains(id)&&model.Points.TryGetValue(id,out var p)&&p.Stage<model.Stages.Count).ToArray();
            bool underItsWindow=placed.All(id=>
            {
                var p=model.Points[id];string head="Antes de: "+model.Stages[p.Stage].Name;
                string next=Enumerable.Range(p.Stage+1,model.Stages.Count-p.Stage-1).Select(s=>"Antes de: "+model.Stages[s].Name).FirstOrDefault(h=>important.Contains(h,StringComparison.Ordinal))??"Después del campeón";
                return Section(important,head,next).Contains("#"+id,StringComparison.Ordinal);
            });
            check(placed.Length>0&&underItsWindow,"Guide_"+family+"_ImportantTrainersUnderTheirStoryWindow");
            check(milestones.All(id=>!important.Contains($"#{id} ",StringComparison.Ordinal)&&!important.Contains($"#{id}]",StringComparison.Ordinal)),"Guide_"+family+"_MilestonesAreNotRepeatedAsImportant");
            var approximate=placed.Where(id=>!model.Points[id].Walkthrough).ToArray();
            check(approximate.Length==0?!important.Contains("≈",StringComparison.Ordinal)
                :important.Contains("≈: la cronología sitúa",StringComparison.Ordinal)&&approximate.All(id=>important.Split('\n').Any(line=>line.Contains("≈ ",StringComparison.Ordinal)&&line.Contains("#"+id,StringComparison.Ordinal)))&&
                    placed.Where(id=>model.Points[id].Walkthrough).All(id=>important.Split('\n').Where(line=>line.Contains("#"+id+" ",StringComparison.Ordinal)||line.Contains("#"+id+"]",StringComparison.Ordinal)).All(line=>!line.Contains("≈ ",StringComparison.Ordinal)||line.Contains(" #",StringComparison.Ordinal))),
                "Guide_"+family+"_LevelPlacedTrainersAreMarkedApproximate");
            var loose=model.Important.Concat(model.Boss).Where(id=>!milestones.Contains(id)&&!model.Points.ContainsKey(id)).ToArray();
            check(loose.Length==0?!important.Contains("Sin lugar en la cronología",StringComparison.Ordinal)
                :Section(important,"Sin lugar en la cronología",null) is var l&&loose.All(id=>l.Contains("#"+id,StringComparison.Ordinal)),"Guide_"+family+"_UnplacedTrainersAreSaidNotInvented");
            // 3. Totems: none in Gen 6; SM says where its order comes from; USUM in story order with Ultra Necrozma apart.
            switch(family)
            {
                case "XY" or "ORAS":
                    check(totems.Contains("no tienen tótems",StringComparison.Ordinal)&&!totems.Contains("[estático",StringComparison.Ordinal),"Guide_"+family+"_SaysItHasNoTotems");break;
                case "SM":
                    check(totems.Contains("la cronología de Sol y Luna no sitúa a los tótems",StringComparison.Ordinal)&&totems.Contains("Prueba de Liam · Sol [estático 4] · Nv. 24",StringComparison.Ordinal)&&
                        totems.Contains("Prueba de Liam · Luna [estático 9]",StringComparison.Ordinal)&&!totems.Contains("Ultra Necrozma",StringComparison.Ordinal),"Guide_SM_TotemsWithTheirSourceAndNoCeiling");break;
                case "USUM":
                    var order=model.Totems.Select(t=>totems.IndexOf($"{t.Name}",StringComparison.Ordinal)).ToArray();
                    check(order.All(i=>i>=0)&&order.Zip(order.Skip(1)).All(x=>x.First<=x.Second)&&totems.IndexOf("Combate de techo",StringComparison.Ordinal)>order.Max()&&
                        Section(totems,"Combate de techo","Después del campeón").Contains("Ultra Necrozma [estático 160] · Nv. 30",StringComparison.Ordinal),"Guide_USUM_TotemsInStoryOrderAndTheCeilingApart");
                    check(hitos.Contains("están en la parte 3",StringComparison.Ordinal),"Guide_USUM_MilestonesPointToTheTotems");break;
            }
            // Header and caps line.
            check(text.StartsWith("GUÍA DE NIVELES",StringComparison.Ordinal)&&text.Contains("Perfil: OF-03 · prueba · catálogo oficial 2026.12-of04",StringComparison.Ordinal)&&
                text.Contains("Semilla maestra: 0123456789ABCDEF",StringComparison.Ordinal)&&text.Contains("Generado: 18/12/2026 10:30 · aplicación 9.9.9-test",StringComparison.Ordinal)&&
                Section(text,"4. TOPES",null).Contains("No hay topes",StringComparison.Ordinal),"Guide_"+family+"_HeaderAndAbsentCaps");
            // P2.4: a Batch guide also names the seed of its ROM; any other guide has no such line.
            string batchGuide=LevelGuide.Compose(Source(family,null),header with {RomSeed="13579"},Now,"t");
            check(batchGuide.Contains("Semilla maestra: 0123456789ABCDEF\r\nSemilla de esta ROM: 13579",StringComparison.Ordinal)||batchGuide.Contains("Semilla maestra: 0123456789ABCDEF\nSemilla de esta ROM: 13579",StringComparison.Ordinal),
                "Guide_"+family+"_BatchGuideNamesItsRomSeed");
            check(!text.Contains("Semilla de esta ROM",StringComparison.Ordinal),"Guide_"+family+"_NoRomSeedOutsideABatch");
            // Absent parts: a part that cannot be read says so and the others are still written.
            string broken=LevelGuide.Compose(Source(family,null,trainers:false,statics:false),header,Now,"t");
            check(Section(broken,"1. HITOS","2. ENTRENADORES").Contains("No disponible en este proyecto: tabla de entrenadores ilegible",StringComparison.Ordinal)&&
                Section(broken,"2. ENTRENADORES","3. TÓTEMS").Contains("No disponible",StringComparison.Ordinal)&&
                (family is "XY" or "ORAS"?Section(broken,"3. TÓTEMS","4. TOPES").Contains("no tienen tótems",StringComparison.Ordinal):Section(broken,"3. TÓTEMS","4. TOPES").Contains("No disponible en este proyecto: sin encuentros estáticos",StringComparison.Ordinal))&&
                broken.Contains("4. TOPES",StringComparison.Ordinal),"Guide_"+family+"_AbsentPartsAreReportedAndTheRestKept");
        }
        // Variants of one battle (same place, name and class) are one line with every number.
        var usum=LevelGuide.Model("USUM");
        var pair=usum.Important.Where(id=>usum.Points.ContainsKey(id)).GroupBy(id=>usum.Points[id]).First(g=>g.Count()>=2).Take(2).ToArray();
        string variants=LevelGuide.Compose(Source("USUM",null,name:id=>pair.Contains(id)?"Tilo":"Rival"+id),header,Now,"t");
        check(variants.Split('\n').Count(l=>l.Contains("#"+pair[0],StringComparison.Ordinal)&&l.Contains("#"+pair[1],StringComparison.Ordinal))==1,"Guide_VariantsShareOneLine");
        // Title: the first trial of the other edition is left out.
        string um=LevelGuide.Compose(Source("USUM","UM"),header,Now,"t"),sun=LevelGuide.Compose(Source("SM","S"),header,Now,"t");
        check(um.Contains("Juego: Pokémon Ultra Luna",StringComparison.Ordinal)&&um.Contains("[estático 9]",StringComparison.Ordinal)&&!um.Contains("[estático 4]",StringComparison.Ordinal)&&
            um.Contains("Tótem del postgame [estático 231]",StringComparison.Ordinal)&&!um.Contains("[estático 229]",StringComparison.Ordinal)&&
            sun.Contains("[estático 4]",StringComparison.Ordinal)&&!sun.Contains("[estático 9]",StringComparison.Ordinal),"Guide_TitleKeepsOnlyItsOwnFirstTrial");
        string manual=LevelGuide.Compose(Source("XY","X"),LevelGuideHeader.Manual,Now,"t"),user=LevelGuide.Compose(Source("XY","Y"),new("Perfil aplicado","Mío"),Now,"t");
        check(manual.Contains("Generada desde: Exportación manual",StringComparison.Ordinal)&&manual.Contains("Perfil: no indicado",StringComparison.Ordinal)&&manual.Contains("Semilla maestra: no consta",StringComparison.Ordinal)&&
            user.Contains("Perfil: Mío · perfil de usuario",StringComparison.Ordinal)&&user.Contains("no aplica",StringComparison.Ordinal),"Guide_HeaderForManualAndUserProfiles");

        // Installed caps, formatted from the patches' own readers.
        var xy=LevelGuide.XyCaps(Gen6XYPlayerCapsPatch.State.Installed,[15,22,30,33,36,41,47,57,64,70]);
        check(xy.Installed&&xy.Lines.Count==11&&xy.Lines[1].Contains("0 medallas",StringComparison.Ordinal)&&xy.Lines[1].Contains("Violeta",StringComparison.Ordinal)&&xy.Lines[1].EndsWith("tope Nv. 15",StringComparison.Ordinal)&&
            xy.Lines[10].Contains("Alto Mando vencido",StringComparison.Ordinal)&&xy.Lines[10].EndsWith("tope Nv. 70",StringComparison.Ordinal),"Caps_XYOneLinePerBadgeCount");
        check(!LevelGuide.XyCaps(Gen6XYPlayerCapsPatch.State.Original,null).Installed&&LevelGuide.XyCaps(Gen6XYPlayerCapsPatch.State.Partial,null).Lines[0].Contains("a medias",StringComparison.Ordinal),"Caps_XYOriginalAndPartial");
        var table=LevelCapTable.Default();
        var installed=LevelGuide.UsumCaps(new JsonObject{["status"]="installed",["checkpoints"]=DefinitivePlayerLevelCaps.Checkpoints(table)});
        check(installed.Installed&&installed.Lines.Count==table.Entries.Count+1&&installed.Lines[1].Contains($"tope Nv. {table.Entries[0].Cap,3}",StringComparison.Ordinal)&&
            installed.Lines[1].Contains("hasta: ",StringComparison.Ordinal),"Caps_USUMOneLinePerCheckpointInOrder");
        check(LevelGuide.UsumCaps(new JsonObject{["status"]="not-detected"}).Lines[0].StartsWith("No hay topes",StringComparison.Ordinal)&&
            LevelGuide.UsumCaps(new JsonObject{["status"]="unsupported",["detail"]="Battle.cro no está"}).Lines[0].Contains("Battle.cro no está",StringComparison.Ordinal),"Caps_USUMAbsentOrUnreadable");
        string withCaps=LevelGuide.Compose(Source("XY","X",caps:xy),header,Now,"t");
        check(Section(withCaps,"4. TOPES",null).Contains("Alto Mando vencido",StringComparison.Ordinal),"Caps_InstalledCapsInTheGuide");

        // The project reader, on synthetic projects of the four families.
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS,GameVersion.SM,GameVersion.USUM})
            ReadProject(check,version);

        // File rules.
        string root=Path.Combine(Path.GetTempPath(),"DR-guide-"+Guid.NewGuid().ToString("N"));
        try
        {
            check(LevelGuide.ProjectPath(root)==Path.Combine(Path.GetFullPath(root),"level-caps.txt")&&
                LevelGuide.BatchPath(Path.Combine(root,"out","lote_03.3ds"))==Path.Combine(Path.GetFullPath(root),"out","lote_03_level-caps.txt"),"File_NamesBesideTheProjectAndBesideEachRom");
            Directory.CreateDirectory(root);string path=Path.Combine(root,"g.txt");
            LevelGuide.Write("Guía ñ · Nv. 5\n",path);LevelGuide.Write("Guía ñ · Nv. 6\n",path);
            byte[] bytes=File.ReadAllBytes(path);
            check(System.Text.Encoding.UTF8.GetString(bytes)=="Guía ñ · Nv. 6\n"&&!(bytes.Length>=3&&bytes[0]==0xEF)&&Directory.GetFiles(root).Length==1,"File_Utf8ReplacedWithoutLeftovers");
        }
        finally{try{Directory.Delete(root,true);}catch(IOException){}}
    }

    private static Dictionary<string,string> Snapshot(string root)=>Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories)
        .ToDictionary(p=>Path.GetRelativePath(root,p),p=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))),StringComparer.OrdinalIgnoreCase);

    /// <summary>Writes a trainer table where every trainer has the levels of <see cref="Levels"/>, species «Slaking» and items/moves no guide line may name.</summary>
    private static void Trainers(Fixture f,int count,Func<int,int[]> levels)
    {
        int gen=f.Game.Generation,o=f.Game.ORAS?4:0;
        byte[][] headers=new byte[count][],teams=new byte[count][];
        for(int id=0;id<count;id++)
        {
            int[] team=id==0?[]:levels(id);
            byte[] h=new byte[20+o];h[3+o]=(byte)team.Length;h[12+o]=0x01;
            if(gen==7)BitConverter.GetBytes((ushort)20).CopyTo(h,0);else if(f.Game.ORAS){h[0]=3;BitConverter.GetBytes((ushort)20).CopyTo(h,2);}else{h[0]=3;h[1]=20;}
            byte[] data=new byte[team.Length*(gen==7?32:18)];
            for(int i=0;i<team.Length;i++)
            {
                if(gen==7)
                {
                    var p=new pk3DS.Core.Structures.TrainerPoke7(new byte[32]){Species=289,Level=team[i],Item=999,Nature=1};p.Moves=[998,997,996,995];p.Write().CopyTo(data,i*32);
                }
                else
                {
                    int at=i*18;BitConverter.GetBytes((ushort)team[i]).CopyTo(data,at+2);BitConverter.GetBytes((ushort)289).CopyTo(data,at+4);BitConverter.GetBytes((ushort)999).CopyTo(data,at+8);
                    for(int n=0;n<4;n++)BitConverter.GetBytes((ushort)(998-n)).CopyTo(data,at+10+n*2);
                }
            }
            headers[id]=h;teams[id]=data;
        }
        f.WriteGarc(Path.Combine(f.Game.RomFS,f.Game.GetGARCFileName("trdata")),headers,f.Game.GetGARCReference("trdata"));
        f.WriteGarc(Path.Combine(f.Game.RomFS,f.Game.GetGARCFileName("trpoke")),teams,f.Game.GetGARCReference("trpoke"));
    }

    private static void ReadProject(Action<bool,string> check,GameVersion version)
    {
        using var f=new Fixture(version);
        string family=LevelGuide.Family(f.Session);
        var model=LevelGuide.Model(family);
        int count=model.Stages.SelectMany(s=>s.Trainers).Concat(model.Important).Concat(model.Boss).Max()+1;
        var stageOf=new Dictionary<int,int>();
        for(int s=0;s<model.Stages.Count;s++)foreach(int id in model.Stages[s].Trainers)stageOf[id]=s;
        Trainers(f,count,id=>Levels(id,stageOf.TryGetValue(id,out int s)?s:null));
        if(f.Game.Generation==7)
        {
            // encounterstatic: gifts, statics (level 20+index%30 in byte 3), two unused and trades.
            byte[] statics=new byte[260*EncounterStatic7Size];
            for(int i=0;i<260;i++){BitConverter.GetBytes((ushort)289).CopyTo(statics,i*EncounterStatic7Size);statics[i*EncounterStatic7Size+3]=(byte)(20+i%30);}
            f.WriteGarc(Path.Combine(f.Game.RomFS,f.Game.GetGARCFileName("encounterstatic")),[[],statics,[],[],[]],f.Game.GetGARCReference("encounterstatic"));
        }
        var before=Snapshot(f.Root);string journal=System.Text.Json.JsonSerializer.Serialize(f.Session.History.Read());
        string text=LevelGuide.Build(f.Session,new("Perfil aplicado","Prueba",null,"00000000000000AB"));
        var first=model.Stages.First(s=>s.Trainers.Length>0);int index=model.Stages.ToList().IndexOf(first);
        check(text.Contains($"Entry{first.Trainers[0]} (Entry20) [#{first.Trainers[0]}] · as Nv. {10+3*index} · máx. Nv. {12+3*index}",StringComparison.Ordinal),"Project_"+family+"_LevelsReadFromTheProject");
        check(!text.Contains("Slaking",StringComparison.Ordinal)&&!text.Contains("Entry999",StringComparison.Ordinal)&&Enumerable.Range(995,4).All(m=>!text.Contains("Entry"+m,StringComparison.Ordinal))&&!text.Contains(" @ ",StringComparison.Ordinal),
            "Project_"+family+"_NoSpeciesMovesOrItems");
        if(family is "SM" or "USUM")
            check(Section(text,"3. TÓTEMS","4. TOPES") is var t&&model.Totems.All(x=>t.Contains($"[estático {x.Entry}] · Nv. {20+x.Entry%30}",StringComparison.Ordinal)||(x.Title is not null&&!t.Contains($"[estático {x.Entry}]",StringComparison.Ordinal))),
                "Project_"+family+"_TotemLevelsReadFromTheStaticTable");
        check(Section(text,"4. TOPES",null).Split('\n').Length>=2,"Project_"+family+"_CapsPartIsAlwaysWritten");
        CrossCheck(f.Session,text,check,"Project_"+family+"_CrossCheckAgainstTheRawTables");
        string? error=LevelGuide.TryWrite(f.Session,LevelGuideHeader.Manual,LevelGuide.ProjectPath(f.Root));
        var after=Snapshot(f.Root);
        check(error is null&&after.Count==before.Count+1&&before.All(p=>after.GetValueOrDefault(p.Key)==p.Value)&&after.ContainsKey("level-caps.txt")&&
            System.Text.Json.JsonSerializer.Serialize(f.Session.History.Read())==journal,"Project_"+family+"_OnlyTheGuideIsWrittenAndTheHistoryIsUntouched");
        string guide=LevelGuide.ProjectPath(f.Root);
        check(!guide.StartsWith(Path.GetFullPath(f.Game.RomFS),StringComparison.OrdinalIgnoreCase)&&!guide.StartsWith(Path.GetFullPath(f.Game.ExeFS),StringComparison.OrdinalIgnoreCase)&&
            !GlobalTemplateApplication.Snapshot(f.Session).Keys.Any(k=>k.EndsWith("level-caps.txt",StringComparison.OrdinalIgnoreCase)),"Project_"+family+"_GuideOutsideRomFSExeFSAndTheRomContent");
        check(LevelGuide.TryWrite(f.Session,LevelGuideHeader.Manual,Path.Combine(f.Root,"no-existe","x","guia.txt")) is {Length:>0},"Project_"+family+"_AFailureIsReportedNotThrown");
    }
    private const int EncounterStatic7Size=0x38;

    /// <summary>
    /// Real projects: every level the guide prints is compared with the trainer and static tables decoded directly from the saved GARCs
    /// (pk3DS.Core structures, not the editor the guide uses). Returns the number of lines compared.
    /// </summary>
    internal static int CrossCheck(GameProjectSession session,string text,Action<bool,string> check,string title)
    {
        var config=session.GameConfiguration;
        byte[][] Files(string name)=>new GARC.MemGARC(File.ReadAllBytes(Path.Combine(config.RomFS,config.GetGARCFileName(name)))).Files;
        var trdata=Files("trdata");var trpoke=Files("trpoke");
        int[] Team(int id)=>config.Generation==7?new pk3DS.Core.Structures.TrainerData7(trdata[id],trpoke[id]).Pokemon.Select(p=>p.Level).ToArray()
            :new pk3DS.Core.Structures.TrainerData6(trdata[id],trpoke[id],config.ORAS).Team.Select(p=>(int)p.Level).ToArray();
        int compared=0;var wrong=new List<string>();
        foreach(System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text,@"\[#(\d+)\] · as Nv\. (\d+) · máx\. Nv\. (\d+)"))
        {
            int id=int.Parse(m.Groups[1].Value);var team=Team(id);compared++;
            if(team.Length==0||team[^1]!=int.Parse(m.Groups[2].Value)||team.Max()!=int.Parse(m.Groups[3].Value))wrong.Add(m.Value+" ≠ "+string.Join("/",team));
        }
        foreach(System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text,@"\[(#\d+(?: #\d+)*)\] · as Nv\. (\d+)(?:–(\d+) según variante)?(?: · máx\. Nv\. (\d+))?"))
        {
            var ids=m.Groups[1].Value.Split(' ').Select(x=>int.Parse(x[1..])).ToArray();var teams=ids.Select(Team).ToArray();compared++;
            int lo=int.Parse(m.Groups[2].Value),hi=m.Groups[3].Success?int.Parse(m.Groups[3].Value):lo;
            var aces=teams.Select(t=>t[^1]).ToArray();int max=teams.Max(t=>t.Max());
            if(aces.Min()!=lo||aces.Max()!=hi||(m.Groups[4].Success?max!=int.Parse(m.Groups[4].Value):max!=hi))wrong.Add(m.Value+" ≠ "+string.Join(" ; ",teams.Select(t=>string.Join("/",t))));
        }
        if(config.Generation==7)
        {
            byte[] statics=Files("encounterstatic")[1];
            foreach(System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text,@"\[estático (\d+)\] · Nv\. (\d+)"))
            {
                int entry=int.Parse(m.Groups[1].Value);compared++;
                if(statics[entry*EncounterStatic7Size+3]!=int.Parse(m.Groups[2].Value))wrong.Add(m.Value+" ≠ "+statics[entry*EncounterStatic7Size+3]);
            }
        }
        check(compared>0&&wrong.Count==0,title+": "+compared+" guide lines match the tables decoded from the saved GARCs"+(wrong.Count==0?"":" — "+string.Join(" | ",wrong.Take(8))));
        return compared;
    }
}
