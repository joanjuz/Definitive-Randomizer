using System.IO;
using System.Text.Json.Nodes;
using pk3DS.Core.NDS;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>Wild Pokémon of the 3DS games: one replacement of each species by map or by place, and no evolution before its level.</summary>
internal static class WildAreaChecks
{
    internal static void Stages(Action<bool,string> check)
    {
        var s=new NdsStages([(1,2,16),(2,3,32),(25,26,null),(172,25,null),(63,64,16),(64,65,null),(133,134,null),(133,135,null)],0);
        check(s.NotBefore(3,40)==3&&s.NotBefore(3,20)==2&&s.NotBefore(3,5)==1&&s.NotBefore(65,35)==64&&s.NotBefore(65,36)==65,"Wild3ds stages: the level of each evolution");
        check(s.NotBefore(25,2)==25&&s.NotBefore(26,35)==25&&s.NotBefore(26,36)==26&&s.NotBefore(134,24)==133&&s.NotBefore(134,25)==134,"Wild3ds stages: babies and evolutions without a level");
        check(s.Middle(1)==2&&s.Middle(2)==2&&s.Middle(133)==133,"Wild3ds stages: the middle of a line");
    }

    /// <summary>Only reads: every proposal is looked at and none is applied.</summary>
    internal static void Real(string root,Action<bool,string> check)
    {
        Stages(check);
        var session=GameProjectSession.Open(root,false);string game=session.GameName+" ";var editor=new GameEncounterService(session);bool gen7=session.Generation==7;
        int[] ids=[..editor.Entries.Select(e=>e.Id)];var before=ids.ToDictionary(id=>id,id=>editor.Read(id).SelectMany(g=>g.Fields).ToDictionary(f=>f.Key));
        var numbers=before[ids[0]].Values.First(f=>f.Key.EndsWith("Species",StringComparison.Ordinal)).Choices!.ToDictionary(c=>c.Display,c=>c.Id);
        var start=EditorValues.Flatten(editor.RandomOptions);
        Dictionary<string,int> With(params (string Key,int Value)[] set){var o=new Dictionary<string,int>(start);foreach(var (k,v) in set)o[k]=v;return o;}
        (EditorProposal Proposal,Dictionary<int,Dictionary<string,int>> After) Made(IReadOnlyDictionary<string,int> options,int seed=77)
        {
            var made=editor.Preview(options,ids,seed);var after=before.ToDictionary(p=>p.Key,p=>p.Value.ToDictionary(f=>f.Key,f=>f.Value.Value));
            foreach(var c in made.Changes)after[c.Id][c.Key!]=numbers.TryGetValue(c.After,out int n)?n:int.Parse(c.After);
            return (made,after);
        }
        byte[] Bytes(EditorProposal p)=>[..p.Files.SelectMany(f=>f.Proposed())];
        // The options of before give what they gave.
        var older=start.Where(p=>!GameEncounterService.Later.Contains(p.Key)).ToDictionary(p=>p.Key,p=>p.Value);
        check(Bytes(Made(older).Proposal).AsSpan().SequenceEqual(Bytes(Made(start).Proposal)),game+"wild: an older recipe is completed with the new options off");
        IEnumerable<(int Id,string Slot,int From,int To,int Form,int Level)> Slots(Dictionary<int,Dictionary<string,int>> after)=>ids.SelectMany(id=>before[id].Values.Where(f=>f.Key.EndsWith("Species",StringComparison.Ordinal)&&f.Value>0)
            .Select(f=>{string k=f.Key[..^7];return (id,k,f.Value,after[id][f.Key],after[id][k+"Form"],Math.Max(1,after[id][gen7?"Max":k+"Max"]));}));
        int Kinds(IEnumerable<IGrouping<string,(int Id,string Slot,int From,int To,int Form,int Level)>> areas)=>areas.Max(g=>g.Select(s=>(s.To,s.Form)).Distinct().Count());
        string Map((int Id,string Slot,int From,int To,int Form,int Level) s)=>editor.AreaOf(s.Id).Map+"/"+s.From;string Place((int Id,string Slot,int From,int To,int Form,int Level) s)=>editor.AreaOf(s.Id).Place+"/"+s.From;
        var free2=Made(start);var pool=new pk3DS.Core.Randomizers.SpeciesRandomizer(session.GameConfiguration){G1=true,G2=true,G3=true,G4=true,G5=true,G6=true,G7=gen7,L=false,E=false,rBST=false}.GetAllowedSpeciesPool().ToHashSet();
        // A slot that the game leaves out or this version does not know keeps what it had.
        var free=Slots(Made(start).After).ToArray();check(Kinds(free.GroupBy(Map))>1,game+"wild: by slot, a species has several replacements in a map");
        foreach(var (area,key) in new (int,Func<(int Id,string Slot,int From,int To,int Form,int Level),string>)[]{(1,Map),(2,Place)}.Where(a=>!gen7||a.Item1==1))
            foreach(bool progressive in new[]{false,true})
            {
                var options=With(("WildArea",area),("Progressive",progressive?1:0),("UniquePerTable",1));var made=Made(options);var slots=Slots(made.After).ToArray();var known=slots.Where(s=>numbers.ContainsValue(s.From)).ToArray();
                check(Kinds(known.GroupBy(key))==1&&known.Count(s=>s.From!=s.To)>known.Length*9/10,$"{game}wild: one replacement by {(area==1?"map":"place")}{(progressive?", with strength by level":"")} ({known.GroupBy(key).Count()} species in areas, {known.Length} slots)");
                check(Bytes(Made(options).Proposal).AsSpan().SequenceEqual(Bytes(made.Proposal)),$"{game}wild: the same seed repeats it ({area}, {progressive})");
            }
        {
            var options=With(("WildArea",3));var made=Made(options);var slots=Slots(made.After).Where(s=>numbers.ContainsValue(s.From)).ToArray();
            check(Kinds(slots.GroupBy(s=>s.From.ToString()))==1&&slots.Count(s=>s.From!=s.To)>slots.Length*9/10,$"{game}wild: one replacement in the whole game ({slots.GroupBy(s=>s.From).Count()} species)");
            check(Bytes(Made(options).Proposal).AsSpan().SequenceEqual(Bytes(made.Proposal)),game+"wild: the same seed repeats it (whole game)");
            int Different(Dictionary<int,Dictionary<string,int>> after)=>Slots(after).Select(s=>s.To).Distinct().Count();
            foreach(int progressive in new[]{0,1})
            {
                var all=Made(With(("CatchEmAll",1),("Progressive",progressive)));int most=Math.Min(Enumerable.Range(1,session.GameConfiguration.MaxSpeciesID).Count(x=>!Legend(x)),Slots(all.After).Count());
                check(Different(all.After)>=most&&Different(all.After)>=Different(Made(With(("Progressive",progressive))).After),$"{game}wild: every allowed species appears ({Different(all.After)} of {most}; progressive {progressive})");
            }
            bool Legend(int x)=>pool is not null&&!pool.Contains(x);
            double Themed(Dictionary<int,Dictionary<string,int>> after)=>Slots(after).Where(s=>s.From!=s.To).GroupBy(s=>s.Id).Average(g=>Enumerable.Range(0,18).Max(t=>g.Count(s=>session.GameConfiguration.Personal[s.To].Types.Contains(t))/(double)g.Count()));
            double themed=Themed(Made(With(("WildThemes",1))).After),mixed=Themed(free2.After);
            check(themed>.97&&themed>mixed+.2,$"{game}wild: one type by table ({themed:P0} of each table, {mixed:P0} without the option)");
        }
        if(!gen7)
        {
            var slots=Slots(Made(With(("WildArea",1),("SplitMethods",1))).After).ToArray();check(Kinds(slots.GroupBy(Map)) is >1 and <=3,game+"wild: land, water and fishing apart have up to three");
        }
        var stages=EvolutionStages3ds.Read(session.GameConfiguration,0);
        foreach(int area in new[]{0,1})
            foreach(int scale in new[]{100,150})
            {
                var slots=Slots(Made(With(("NoEarly",1),("WildArea",area),("ModifyLevel",1),("LevelScale",scale))).After).ToArray();var early=slots.Where(s=>s.From!=s.To&&stages.NotBefore(s.To,s.Level)!=s.To).ToArray();
                check(early.Length==0,$"{game}wild: nothing evolves too early ({area}, {scale} %) {string.Join(", ",early.Take(4))}");
            }
        check(free.Count(s=>stages.NotBefore(s.To,s.Level)!=s.To)>50,game+"wild: without the option there are early evolutions");
    }

    /// <summary>Trainers: the stage of their Pokémon by level and which ones have double battles. Only reads.</summary>
    internal static void Trainers(string root,Action<bool,string> check)
    {
        var session=GameProjectSession.Open(root,false);string game=session.GameName+" ";var editor=new GameTrainerService(session);
        int[] ids=[..editor.Entries.Select(e=>e.Id)];var before=ids.ToDictionary(id=>id,id=>editor.Read(id).SelectMany(g=>g.Fields).ToDictionary(f=>f.Key));
        var species=before.Values.SelectMany(r=>r.Values).First(f=>f.Key=="P0.Species").Choices!.GroupBy(c=>c.Display).ToDictionary(g=>g.Key,g=>g.First().Id);
        var start=EditorValues.Flatten(editor.RandomOptions);string[] keys=ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerLogicHost.StageKeys;
        check(keys.All(start.ContainsKey)&&start[keys[0]]==0&&start[keys[1]]==0&&start[keys[3]]==0,game+"trainers: the options are there and off");
        Dictionary<string,int> With(params (string Key,int Value)[] set){var o=new Dictionary<string,int>(start);foreach(var (k,v) in set)o[k]=v;return o;}
        EditorProposal Made(IReadOnlyDictionary<string,int> options)=>editor.Preview(options,ids,RngContext.ForOperation(77,new Guid(1,2,3,4,5,6,7,8,9,10,11)));
        byte[] Bytes(EditorProposal p)=>[..p.Files.SelectMany(f=>f.Proposed())];
        (int Id,int Species,int Level)[] Team(EditorProposal made)
        {
            var after=before.ToDictionary(p=>p.Key,p=>p.Value.Where(f=>f.Key.EndsWith(".Species",StringComparison.Ordinal)||f.Key.EndsWith(".Level",StringComparison.Ordinal)).ToDictionary(f=>f.Key,f=>f.Value.Value));
            foreach(var c in made.Changes.Where(c=>c.Key is {} k&&k.StartsWith('P')&&(k.EndsWith(".Species",StringComparison.Ordinal)||k.EndsWith(".Level",StringComparison.Ordinal))))
                after[c.Id][c.Key!]=species.TryGetValue(c.After,out int n)?n:int.TryParse(c.After,out n)?n:0;
            return [..after.SelectMany(t=>t.Value.Where(f=>f.Key.EndsWith(".Species",StringComparison.Ordinal)&&f.Value>0&&t.Value.ContainsKey(f.Key[..^7]+"Level")).Select(f=>(t.Key,f.Value,t.Value[f.Key[..^7]+"Level"])))];
        }
        int[] Doubled(EditorProposal made)=>[..made.Changes.Where(c=>c.Key=="Mode"&&c.After.Contains("Doble",StringComparison.Ordinal)).Select(c=>c.Id)];
        var plain=Made(start);var older=Made(start.Where(p=>!keys.Contains(p.Key)).ToDictionary(p=>p.Key,p=>p.Value));
        check(Bytes(plain).AsSpan().SequenceEqual(Bytes(older))&&plain.Parameters!["Controls"]==older.Parameters!["Controls"]&&!plain.Parameters["TrainerTemplate"].Contains("Stages",StringComparison.Ordinal),game+"trainers: off, the result and the recipe are those of before");
        // Without Mega Evolutions, that keep the species of their stone.
        (string,int)[] basis=[("CHK_RandomPKM",1),("CHK_ForceFullyEvolved",0),("CHK_StoryMEvos",0),("CHK_ReplaceMega",0),("CHK_RandomMegaForm",0),("CHK_LevelCaps",0)];basis=[..basis.Where(b=>start.ContainsKey(b.Item1))];
        var stages=EvolutionStages3ds.Read(session.GameConfiguration,0);int Early(EditorProposal p)=>Team(p).Count(m=>stages.NotBefore(m.Species,m.Level)!=m.Species);
        int free=Early(Made(With(basis)));var options=With([..basis,(keys[0],1)]);var staged=Made(options);int left=Early(staged);
        check(free>50&&left==0,$"{game}trainers: no evolution before its level ({free} without the option, {left} with it)");
        check(Bytes(Made(options)).AsSpan().SequenceEqual(Bytes(staged))&&staged.Parameters!["TrainerTemplate"].Contains("NoEarlyEvolutions",StringComparison.Ordinal),game+"trainers: the same seed repeats it and the recipe has it");
        int First(EditorProposal p)=>Team(p).Count(m=>m.Level>=30&&stages.Middle(m.Species)!=m.Species);
        int babies=First(Made(With(basis)));int none=First(Made(With([..basis,(keys[1],1),(keys[2],30)])));check(babies>20&&none==0,$"{game}trainers: the middle stage from level 30 ({babies} without the option, {none} with it)");
        // Which trainers: the groups share nothing and together they are everyone.
        int[][] sets=[..Enumerable.Range(0,4).Select(who=>Doubled(Made(With([..basis,("CHK_RandomDoubleBattles",1),("NUD_DoubleBattleChance",100),(keys[3],who)]))))];
        check(sets.All(s=>s.Length>0)&&sets[1].Except(sets[2]).Count()==0&&sets[2].Length>sets[1].Length&&!sets[2].Intersect(sets[3]).Any()&&sets[2].Union(sets[3]).Order().SequenceEqual(sets[0].Order()),
            $"{game}trainers: double battles in all ({sets[0].Length}), bosses ({sets[1].Length}), with important ones ({sets[2].Length}) and the rest ({sets[3].Length})");
        // «6 Pokémon» of the cap table, with the option for every important trainer off; «Máx. 3» goes first where the engine has it.
        {
            string clean=plain.Parameters!["TrainerTemplate"];editor.RestoreOptions(clean);var rows=editor.GetRuleRows();
            int Size(int id)=>before[id]["Count"].Value;
            // The levels of the slots in use, by trainer.
            Dictionary<int,int[]> Levels(EditorProposal p)
            {
                var values=before.ToDictionary(t=>t.Key,t=>t.Value.Where(f=>f.Key=="Count"||f.Key.EndsWith(".Level",StringComparison.Ordinal)).ToDictionary(f=>f.Key,f=>f.Value.Value));
                foreach(var c in p.Changes)if(c.Key is {} k&&values[c.Id].ContainsKey(k))values[c.Id][k]=int.Parse(c.After);
                return values.ToDictionary(t=>t.Key,t=>Enumerable.Range(0,t.Value["Count"]).Select(i=>t.Value[$"P{i}.Level"]).ToArray());
            }
            foreach(var r in rows){r.CapUse=r.Six=r.Max3=false;}
            var marked=rows.Where(r=>r.Group=="Boss"&&Size(r.Id) is >1 and <6).Take(8).ToArray();foreach(var r in marked){r.CapUse=r.Six=true;r.Cap=37;}
            editor.UpdateRuleRows(rows,true);string recipe=editor.CaptureOptions(EditorValues.Flatten(editor.RandomOptions));
            (string,int)[] caps=[..basis.Where(b=>b.Item1!="CHK_LevelCaps"),("CHK_LevelCaps",1),("CHK_6PKM",0)];var made=Made(With(caps));var sizes=Levels(made);
            editor.RestoreOptions(clean);var normal=Levels(Made(With(caps))).ToDictionary(t=>t.Key,t=>t.Value.Length);
            check(marked.Length>3&&marked.All(r=>sizes[r.Id].Length==6&&sizes[r.Id].All(level=>level==37))&&sizes.All(t=>marked.Any(r=>r.Id==t.Key)||t.Value.Length==normal[t.Key])&&marked.All(r=>normal[r.Id]<6),
                $"{game}trainers: six Pokémon only for the {marked.Length} marked in the cap table");
            // «Máx. 3»: the strongest one stays, also when «6 Pokémon» is marked; the others keep their team.
            editor.RestoreOptions(clean);var table=editor.GetRuleRows();foreach(var r in table){r.CapUse=r.Six=r.Max3=false;}
            var big=table.Where(r=>Size(r.Id)>3&&!before[r.Id].Values.Any(v=>v.Key=="BattleType"&&v.Value==4)).Take(8).ToArray();foreach(var r in big){r.CapUse=r.Max3=true;r.Six=r==big[0];r.Cap=37;}
            editor.UpdateRuleRows(table,true);var small=Levels(Made(With(caps)));editor.RestoreOptions(clean);
            check(big.Length>3&&big.All(r=>small[r.Id].Length==3)&&small.All(t=>big.Any(r=>r.Id==t.Key)||t.Value.Length==normal[t.Key]),$"{game}trainers: three Pokémon only for the {big.Length} marked in the cap table");
            check(recipe.Contains("SixTeam",StringComparison.Ordinal)&&!clean.Contains("SixTeam",StringComparison.Ordinal),game+"trainers: the recipe has it only when it is on");
            editor.RestoreOptions(recipe);check(editor.GetRuleRows().Where(r=>r.Six).Select(r=>r.Id).Order().SequenceEqual(marked.Select(r=>r.Id).Order()),game+"trainers: the recorded table brings it back");
        }
        editor.RestoreOptions(staged.Parameters!["TrainerTemplate"]);check(EditorValues.Flatten(editor.RandomOptions)[keys[0]]==1,game+"trainers: the recorded recipe turns it on in the editor");
        editor.RestoreOptions(plain.Parameters!["TrainerTemplate"]);check(EditorValues.Flatten(editor.RandomOptions)[keys[0]]==0,game+"trainers: and an older one turns it off");
    }

    /// <summary>Sword/Shield: stages by level in trainers and wild Pokémon, one replacement by zone and which trainers have double battles.</summary>
    internal static void SwordShield(string root,bool shield,Action<bool,string> check)
    {
        string R(string relative)=>Path.Combine(root,"romfs",relative.Replace('/',Path.DirectorySeparatorChar));
        byte[] personal=File.ReadAllBytes(R(SwordShieldDataEditor.PersonalPath));var source=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        foreach(var (folder,pattern) in new[]{("bin/trainer/trainer_poke","*.bin"),("bin/trainer/trainer_data","*.bin"),("bin/pml/evolution","evo_*.bin")})
            foreach(string f in Directory.GetFiles(R(folder),pattern))source[folder+"/"+Path.GetFileName(f)]=File.ReadAllBytes(f);
        source[SwordShieldGameplay.EncountersPath]=File.ReadAllBytes(R(SwordShieldGameplay.EncountersPath));
        var table=new SwordShieldPersonalTable(personal);var stages=new SwordShieldStages(SwordShieldDataEditor.Read(SwordShieldDataSection.Evolutions,source,personal),table,0);
        check(stages.NotBefore(812,0,40)==(812,0)&&stages.NotBefore(812,0,20)==(811,0)&&stages.NotBefore(812,0,5)==(810,0)&&stages.Middle(810,0)==(811,0)&&stages.Middle(812,0)==(812,0),"Swsh stages: the level of each evolution");
        check(stages.NotBefore(78,1,10)==(77,1)&&stages.NotBefore(78,0,10)==(77,0)&&stages.NotBefore(862,0,10)==(263,1),"Swsh stages: Galar forms go back to their own line");
        var forms=new SwordShieldFormOptions(true,true,false);
        SwordShieldGameplayResult Made(SwordShieldGameplayOptions o)=>SwordShieldGameplay.Generate(source,personal,shield,o);
        bool Same(SwordShieldGameplayResult a,SwordShieldGameplayResult b){var x=a.Files();var y=b.Files();return x.Count==y.Count&&x.All(p=>y.TryGetValue(p.Key,out var other)&&p.Value.AsSpan().SequenceEqual(other));}
        // Trainers.
        (int Species,int Form,int Level)[] Team(SwordShieldGameplayResult r){var files=r.Files();return [..source.Keys.Where(k=>k.StartsWith("bin/trainer/trainer_poke/",StringComparison.Ordinal)).Select(k=>files.GetValueOrDefault(k)??source[k]).SelectMany(d=>Enumerable.Range(0,d.Length/32).Select(i=>d.AsSpan(i*32,32).ToArray()))
            .Select(m=>((int)BitConverter.ToUInt16(m,12),(int)BitConverter.ToUInt16(m,14),(int)BitConverter.ToUInt16(m,10)))];}
        SwordShieldGameplayOptions Trainers(SwordShieldTrainerExtras extras,SwordShieldTrainerOptions? rules=null)=>new(21,Trainers:true,SimilarBst:false){TrainerExtras=extras,Forms=forms,TrainerRules=rules??new()};
        bool Early((int Species,int Form,int Level) m)=>stages.NotBefore(m.Species,m.Form,m.Level)!=(m.Species,m.Form);bool First((int Species,int Form,int Level) m)=>m.Level>=30&&stages.Middle(m.Species,m.Form)!=(m.Species,m.Form);
        var plain=Team(Made(Trainers(new())));var late=Made(Trainers(new(){NoEarlyEvolutions=true}));var middle=Team(Made(Trainers(new(){MiddleLevel=30})));
        check(plain.Count(Early)>20&&!Team(late).Any(Early),$"Swsh trainers: no evolution before its level ({plain.Count(Early)} without the option)");check(Same(late,Made(Trainers(new(){NoEarlyEvolutions=true}))),"Swsh trainers: the same seed repeats it");
        check(plain.Count(First)>20&&!middle.Any(First),$"Swsh trainers: the middle stage from level 30 ({plain.Count(First)} without the option)");
        var final=Team(Made(Trainers(new(ForceFullyEvolved:true,EvolveLevel:1){NoEarlyEvolutions=true})));check(final.SequenceEqual(Team(Made(Trainers(new(ForceFullyEvolved:true,EvolveLevel:1))))),"Swsh trainers: a forced final evolution stays");
        int[] Doubled(SwordShieldGameplayResult r)=>[..r.Changes.Where(c=>c.Field=="Combate doble").Select(c=>int.Parse(c.Location.Split('#')[1]))];
        var every=Doubled(Made(Trainers(new(),new(){DoubleBattleChance=100})));int[] half=[..every.Where((_,i)=>i%2==0)];
        check(every.Length>50&&Doubled(Made(Trainers(new(),new(){DoubleBattleChance=100,DoubleScope=half}))).SequenceEqual(half),$"Swsh trainers: double battles only in the chosen ones ({half.Length} of {every.Length})");
        // Wild Pokémon, read back with the editor of the zones.
        (string Zone,int From,int To,int Form,int Level)[] Wild(SwordShieldGameplayResult r)
        {
            byte[] old=source[SwordShieldGameplay.EncountersPath],now=r.Files()[SwordShieldGameplay.EncountersPath];var a=new SwitchGfPack(old);var b=new SwitchGfPack(now);var rows=new List<(string,int,int,int,int)>();
            foreach(string prefix in new[]{"encount_symbol_","encount_"})
            {
                string member=prefix+(shield?"t":"k")+".bin";var x=new SwitchFlatBuffer(a.Read(a.Find(member)));var y=new SwitchFlatBuffer(b.Read(b.Find(member)));
                foreach(int zone in x.Tables(x.Root,1,true))foreach(int sub in x.Tables(zone,1,true))foreach(int e in x.Tables(sub,2,true))
                {
                    int at=x.Field(e,1),form=x.Field(e,2,1),min=x.Field(sub,0,1),max=x.Field(sub,1,1);if(at<0||x.I32(at)<=0||form<0)continue;
                    rows.Add((x.U64(x.Field(zone,0,8)).ToString("X16"),x.I32(at),y.I32(at),y.Data[form],Math.Max(min<0?1:y.Data[min],max<0?1:y.Data[max])));
                }
            }
            return [..rows];
        }
        SwordShieldGameplayOptions Zone(int area,bool early,bool progressive=false)=>new(33,VisibleEncounters:true,HiddenEncounters:true,SimilarBst:false){Forms=forms,WildArea=area,NoEarlyWildEvolutions=early,ProgressiveBst=progressive};
        int Kinds((string Zone,int From,int To,int Form,int Level)[] rows)=>rows.GroupBy(r=>(r.Zone,r.From)).Max(g=>g.Select(r=>(r.To,r.Form)).Distinct().Count());
        var free=Wild(Made(Zone(0,false)));check(Kinds(free)>1,"Swsh wild: by slot, a species has several replacements in a zone");
        foreach(bool progressive in new[]{false,true}){var made=Made(Zone(1,false,progressive));var rows=Wild(made);check(Kinds(rows)==1&&rows.Count(r=>r.From!=r.To)>rows.Length*9/10,$"Swsh wild: one replacement by zone{(progressive?", with strength by level":"")} ({rows.Length} slots)");check(Same(made,Made(Zone(1,false,progressive))),"Swsh wild: the same seed repeats it");}
        {
            SwordShieldGameplayOptions Any(int area,bool all,bool themes,bool progressive=false)=>Zone(area,false,progressive) with{WildCatchEmAll=all,WildTypeThemes=themes};
            var game=Made(Any(3,false,false));var rows=Wild(game);check(rows.GroupBy(r=>r.From).All(g=>g.Select(r=>(r.To,r.Form)).Distinct().Count()==1)&&game.Changes.Where(c=>c.Field=="Especie").GroupBy(c=>c.Before).All(g=>g.Select(c=>c.After).Distinct().Count()==1)&&Same(game,Made(Any(3,false,false))),$"Swsh wild: one replacement in the whole game ({game.Changes.Where(c=>c.Field=="Especie").Select(c=>c.Before).Distinct().Count()} species)");
            int most=table.Entries().Where(e=>e.Present&&e.Form==0).Select(e=>e.Species).Distinct().Count();
            foreach(bool progressive in new[]{false,true}){var whole=Made(Any(0,true,false,progressive));int Count(SwordShieldGameplayResult p)=>p.Changes.Where(c=>c.Field=="Especie").Select(c=>c.After).Distinct().Count();int seen=Count(whole),fit=Math.Min(most,whole.Changes.Count(c=>c.Field=="Especie")),before=Count(Made(Any(0,false,false,progressive)));check(seen>=before&&seen>=fit*98/100,$"Swsh wild: every species appears ({seen} of {most} in {fit} slots, {before} without the option; progressive {progressive})");}
            double Themed((string Zone,int From,int To,int Form,int Level)[] r)=>r.GroupBy(x=>x.Zone).Average(g=>Enumerable.Range(0,18).Max(t=>g.Count(x=>{var e=table.Read(x.To);return e.Values[(int)SwordShieldField.Type1]==t||e.Values[(int)SwordShieldField.Type2]==t;})/(double)g.Count()));
            double themed=Themed(Wild(Made(Any(0,false,true)))),mixed=Themed(free);check(themed>.97&&themed>mixed+.2,$"Swsh wild: one type by zone ({themed:P0}, {mixed:P0} without the option)");
        }
        bool Soon((string Zone,int From,int To,int Form,int Level) r)=>stages.NotBefore(r.To,r.Form,r.Level)!=(r.To,r.Form);
        foreach(int area in new[]{0,1}){var rows=Wild(Made(Zone(area,true)));check(!rows.Any(Soon),$"Swsh wild: nothing evolves too early ({area}; {free.Count(Soon)} without the option)");}
        check(free.Count(Soon)>50,"Swsh wild: without the option there are early evolutions");
        check(!new[]{"WildArea","NoEarly","MiddleLevel","DoubleScope","CatchEmAll","TypeThemes"}.Any(System.Text.Json.JsonSerializer.Serialize(new SwordShieldGameplayOptions(1){TrainerExtras=new()}).Contains),"Swsh recipes say nothing of the new options while they are off");
    }

    internal static void Compatibility(GameEncounterService editor,Action<bool,string> check,string name)
    {
        var options=EditorValues.Flatten(editor.RandomOptions);var plain=JsonNode.Parse(editor.CaptureOptions(options))!;
        check(plain["noEarlyEvolutions"] is null&&plain["replacementArea"] is null,name+" Wild template says nothing of the new options while they are off");
        options["NoEarly"]=1;options["WildArea"]=1;string json=editor.CaptureOptions(options);
        editor.RestoreOptions(json);var back=EditorValues.Flatten(editor.RandomOptions);check(back["NoEarly"]==1&&back["WildArea"]==1,name+" Wild template keeps them when they are on");
        bool refused=false;try{editor.RestoreOptions(json.Replace("\"replacementArea\": 1","\"replacementArea\": 2"));}catch(InvalidDataException){refused=true;}
        check(refused,name+" Wild template refuses an unknown area");editor.RestoreOptions(plain.ToJsonString());
    }
}
