using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using pk3DS.Core.NX;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Switch;

/// <summary>
/// <c>--swsh-official-real &lt;extracción&gt; &lt;salida nueva&gt; [OF-xx,…]</c>: the official profiles of the build applied to a real extraction
/// (read-only), alone and with every compatible add-on, exported and analysed: only expected files, the same master repeats the mod, kept
/// species, BST rows, trainer levels and move power, level caps, legal moves, Metronome, Dynamax and patches. Files, not gameplay.
/// </summary>
internal static class SwitchOfficialProbe
{
    private sealed record Mon(int Trainer,int Slot,int Species,int Form,int Level,int[] Moves,int Item,bool Gmax,bool Dmax);

    internal static int Run(string root,string destination,string? only)
    {
        int failures=0,checks=0;var gate=new object();void Check(bool ok,string name,string detail=""){lock(gate){checks++;Console.WriteLine((ok?"PASS ":"FAIL ")+name+(detail.Length>0?": "+detail:""));if(!ok)failures++;}}
        if(Directory.Exists(destination)&&Directory.EnumerateFileSystemEntries(destination).Any())throw new IOException("El destino debe estar vacío: "+destination);
        Directory.CreateDirectory(destination);
        if(OfficialCatalogResources.Current.Catalog is not {} catalog)throw new IOException("Catálogo no disponible: "+OfficialCatalogResources.Current.Error);
        var clean=SwordShieldProject.Open(root);string game=SwitchProfiles.GameOf(clean.Identity.TitleId),source=Path.Combine(root,"romfs");
        var keys=only?.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)??SwitchOfficialAuthoring.Profiles.Select(p=>p.Key).ToArray();

        // Categories of the documents against the names of this edition.
        var ids=Directory.GetFiles(Path.Combine(source,"bin/trainer/trainer_poke"),"*.bin").Select(f=>int.Parse(Path.GetFileNameWithoutExtension(f).Split('_').Last())).Order().ToArray();
        Check(ids.Where(i=>clean.TrainerKind(i).StartsWith("Jefes",StringComparison.Ordinal)).SequenceEqual(SwitchOfficialAuthoring.Bosses)&&
            ids.Where(i=>clean.TrainerKind(i).StartsWith("Importantes",StringComparison.Ordinal)).SequenceEqual(SwitchOfficialAuthoring.Important),game+" trainer categories");
        var before=Teams(p=>File.ReadAllBytes(Path.Combine(source,p)));
        Check(SwitchOfficialAuthoring.Milestones.All(m=>m.Trainers.All(t=>before.Where(x=>x.Trainer==t).Max(x=>x.Level)==m.Cap)),game+" story milestones");

        foreach(string key in keys)
        {
            string label=game+" "+key;var clock=System.Diagnostics.Stopwatch.StartNew();
            var profile=catalog.Manifest.Profiles.Single(p=>p.Key==key);
            var addons=profile.Addons.Where(a=>a.Families.Contains(SwitchProfiles.Family)).Select(a=>a.Key).ToArray();
            (string Folder,SwordShieldProject Project,OfficialSelection Selection,string Stamp) Apply(string name,string[] chosen,ulong master,SwitchModLayout layout=SwitchModLayout.Ryujinx,bool export=true)
            {
                var s=SwitchProfiles.Select(catalog,key,clean.Identity,chosen);var p=SwordShieldProject.Open(root);
                p.ApplyGlobal(SwitchProfiles.Preview(p,s.Document,master,selection:s.Selection));
                string folder=Path.Combine(destination,key+"-"+name);if(!export)return (folder,p,s,"");p.Export(folder,layout);return (folder,p,s,Stamp(folder));
            }
            // The default selection (and its repetition), each add-on on its own and every add-on together; the runtime removal exports for Atmosphère.
            // Escudo shares the trainer, Pokémon and event files with Espada, so there the add-ons run together only.
            var every=addons.Where(a=>a!="no-runtime").ToArray();
            var jobs=new List<Action>
            {
                ()=>
                {
                    var main=Apply("default",[],20261222);var again=Apply("again",[],20261222);
                    Check(main.Stamp==again.Stamp&&main.Project.RevisionHash==again.Project.RevisionHash,label+" same master, same mod");Directory.Delete(again.Folder,true);
                    Files(main,"default");Rules(main,"default",[]);
                    Check(Apply("other",[],20261223,export:false).Project.RevisionHash!=main.Project.RevisionHash,label+" another master, another mod");
                },
            };
            void Job(string name,string[] chosen,SwitchModLayout layout=SwitchModLayout.Ryujinx)=>jobs.Add(()=>
            {
                var run=Apply(name,chosen,20261222,layout);Files(run,name);Rules(run,name,chosen);
                if(name=="no-runtime")Check(!Directory.GetFiles(run.Folder,"*",SearchOption.AllDirectories).Any(f=>Path.GetFileName(f) is "subsdk9" or "main.npdm" or "config.toml"),label+" "+name+" leaves no runtime module");
                Directory.Delete(run.Folder,true);
            });
            if(game=="SW")foreach(string a in every)Job(a,[a]);
            if(addons.Contains("no-runtime"))Job("no-runtime",["no-runtime"],SwitchModLayout.Atmosphere);
            Job("all",every);
            Parallel.ForEach(jobs,new ParallelOptions{MaxDegreeOfParallelism=4},job=>job());
            Console.WriteLine($"{label}: {clock.Elapsed.TotalSeconds:0} s, complementos {string.Join(", ",addons)}.");

            void Files((string Folder,SwordShieldProject Project,OfficialSelection Selection,string Stamp) run,string name)
            {
                string romfs=Directory.GetDirectories(run.Folder,"romfs",SearchOption.AllDirectories).Single();
                var written=Directory.GetFiles(romfs,"*",SearchOption.AllDirectories).Select(f=>Path.GetRelativePath(romfs,f).Replace('\\','/')).ToArray();
                var types=run.Selection.Document.Operations.Where(o=>run.Selection.Selection.Contains(o.Id)).ToArray();
                var allowed=types.SelectMany(Expected).ToHashSet();
                var unexpected=written.Where(w=>!File.Exists(Path.Combine(source,w))||!allowed.Any(w.StartsWith)).ToArray();
                Check(unexpected.Length==0,label+" "+name+" only expected files",written.Length+" archivos; "+string.Join(" ",unexpected.Take(3)));
                var outside=Directory.GetFiles(run.Folder,"*",SearchOption.AllDirectories).Where(f=>!f.StartsWith(romfs,StringComparison.Ordinal)).Select(f=>Path.GetFileName(f)).ToArray();
                bool ips=types.Any(o=>o.Type is "nx.runtime.trade-any" or "nx.runtime.affection"),runtime=SwitchProfiles.NeedsRuntime(run.Selection.Document,run.Selection.Selection);
                Check(outside.Any(f=>f.EndsWith(".ips",StringComparison.OrdinalIgnoreCase))==ips&&outside.Contains("subsdk9")==runtime,label+" "+name+" executable files",string.Join(" ",outside));
            }

            void Rules((string Folder,SwordShieldProject Project,OfficialSelection Selection,string Stamp) run,string name,string[] chosen)
            {
                string romfs=Directory.GetDirectories(run.Folder,"romfs",SearchOption.AllDirectories).Single();
                byte[] F(string p)=>File.ReadAllBytes(File.Exists(Path.Combine(romfs,p))?Path.Combine(romfs,p):Path.Combine(source,p));
                var after=Teams(F);string at=label+" "+name;var table=new SwordShieldPersonalTable(F(SwordShieldDataEditor.PersonalPath));
                var entries=table.Entries().GroupBy(e=>(e.Species,e.Form)).ToDictionary(g=>g.Key,g=>g.First());
                int Bst(int species,int form)=>(entries.TryGetValue((species,form),out var e)?e:entries[(species,0)]).BST;
                bool Rare(int s)=>SwordShieldEvolutions.IsLegend(s)||SwordShieldEvolutions.IsMythical(s);
                var original=before.ToDictionary(m=>(m.Trainer,m.Slot));
                bool kept=key is "OF-01"||key=="OF-06"&&!chosen.Contains("random-species");
                var slots=after.Where(m=>original.ContainsKey((m.Trainer,m.Slot))).ToArray();
                if(kept)Check(slots.All(m=>original[(m.Trainer,m.Slot)] is var o&&(o.Species,o.Form,o.Level)==(m.Species,m.Form,m.Level))&&slots.Length==before.Length,at+" trainers keep species, form and level",slots.Length+" ranuras");
                else Check(slots.Count(m=>original[(m.Trainer,m.Slot)].Species!=m.Species)>slots.Length*9/10,at+" trainers get random species");
                if(!kept&&key!="OF-07")Check(after.All(m=>!Rare(m.Species)),at+" no legendary trainers Pokémon",string.Join(" ",after.Where(m=>Rare(m.Species)).Take(5)));
                if(chosen.Contains("no-dynamax"))Check(after.All(m=>!m.Gmax&&!m.Dmax),at+" trainers without Dynamax");
                else Check(after.Any(m=>m.Dmax),at+" trainers keep Dynamax");
                // The moves of a new species are its own: level-up list, TMs/TRs, or the declared exceptions of the engine.
                var learn=SwordShieldLearnsets.ReadAll(F(SwordShieldDataEditor.LearnPath));byte[] personal=F(SwordShieldDataEditor.PersonalPath);
                int foreign=0,moves=0;
                foreach(var m in after)
                {
                    int entry=(entries.TryGetValue((m.Species,m.Form),out var e)?e:entries[(m.Species,0)]).Index;
                    var own=learn[entry].Select(x=>x.Move).Concat(SwordShieldMachines.Compatible(personal,entry)).ToHashSet();
                    foreach(int v in m.Moves.Where(v=>v>0)){moves++;if(!own.Contains(v))foreign++;}
                }
                if(!kept)Check(foreign*100<=moves*3,at+" trainer moves belong to their species",foreign+"/"+moves+" ajenos");
                bool quick=key is "OF-01" or "OF-03" or "OF-04" or "OF-05" or "OF-06";
                Check(entries.Values.Where(e=>e.Species!=0).All(e=>e.Values[(int)SwordShieldField.HatchCycles]==1)==quick,at+(quick?" eggs hatch in one cycle":" keeps the hatch cycles"));
                if(key=="OF-08")
                {
                    Check(learn.Values.All(l=>l.Count==0||l.Count==1&&l[0]==new SwordShieldLearnMove(118,1)),at+" every Pokémon only learns Metronome");
                    Check(after.All(m=>m.Moves.All(v=>v is 0 or 118)&&m.Moves.Contains(118)),at+" every trainer Pokémon only has Metronome",after.Count(m=>m.Moves.Any(v=>v is not (0 or 118)))+" con otros");
                }
                var curve=key switch{"OF-03" or "OF-06"=>OfficialCatalogAuthoring.Standard,"OF-04"=>OfficialCatalogAuthoring.Soft,"OF-05"=>OfficialCatalogAuthoring.Hard,_=>null};
                if(curve is not null)
                {
                    (int Min,int Max)[] rows=curve.Bst?.Select(b=>(b.MinBst,b.MaxBst)).ToArray()??[(180,320),(220,380),(280,450),(320,500),(380,560),(420,680)];
                    (int Min,int Max) Row(int level)=>rows[Math.Min((level-1)/10,5)];
                    var wild=run.Project.ReadWorld(false).GroupBy(c=>(c.Member,c.Region)).SelectMany(Wild).ToArray();
                    var out1=wild.Where(w=>entries[(w.Species,0)].BST is var b&&(b<Row(w.Level).Min||b>Row(w.Level).Max)).ToArray();
                    Check(wild.Length>1000&&out1.Length==0,at+" wild BST inside its row",wild.Length+" ranuras, "+out1.Length+" fuera "+string.Join(" ",out1.Take(3)));
                    Check(wild.All(w=>!Rare(w.Species)),at+" no legendary wild Pokémon");
                    if(key!="OF-06")
                    {
                        int evolve=key=="OF-05"?35:45;
                        var out2=after.Where(m=>m.Level<evolve&&entries[(m.Species,0)].BST is var b&&(b<Row(m.Level).Min||b>Row(m.Level).Max)).ToArray();
                        Check(out2.Length==0,at+" trainer BST inside its row below level "+evolve,out2.Length+" fuera "+string.Join(" ",out2.Take(3)));
                        var power=new TrainerMovePowerFilter(OfficialCatalogAuthoring.PowerTable(curve),SwordShieldMovePower.MoveData(Directory.GetFiles(Path.Combine(source,"bin/pml/waza")).ToDictionary(f=>"bin/pml/waza/"+Path.GetFileName(f),f=>F("bin/pml/waza/"+Path.GetFileName(f)))));
                        Check(after.All(m=>m.Moves.Where(v=>v>0).All(v=>power.Allows(v,m.Level))),at+" move power inside its row");
                        var strong=learn.Values.SelectMany(l=>l).Where(m=>power.IsDamaging(m.Move)&&power.NominalPower(m.Move) is >1 and var n&&n>power.RangeFor(Math.Max(1,m.Level)).MaxPower).ToArray();
                        Check(strong.Length==0,at+" level-up power inside its row",strong.Length+" fuera "+string.Join(" ",strong.Take(3)));
                        int Cap(int c)=>key=="OF-05"?SwitchOfficialAuthoring.Boosted(c):c;int Ace(int t)=>after.Where(m=>m.Trainer==t).Max(m=>m.Level);
                        Check(SwitchOfficialAuthoring.Milestones.All(m=>m.Trainers.All(t=>Ace(t)==Cap(m.Cap))),at+" leader levels",string.Join(",",SwitchOfficialAuthoring.Milestones.Select(m=>Ace(m.Trainers[0]))));
                        // Every placed trainer stays below the leader that closes its window.
                        var story=TrainerStoryProfile.Load("SWSH")!;var milestones=story.Stages.SelectMany(s=>s.Milestones).ToHashSet();
                        var placed=after.Select(m=>m.Trainer).Distinct().Where(t=>story.Points.TryGetValue(t,out var p)&&p.Stage<story.Stages.Count&&!milestones.Contains(t)).ToArray();
                        var over=placed.Where(t=>Ace(t)>=Cap(story.Stages[story.Points[t].Stage].BaseCap)&&t is not (189 or 190)).ToArray();
                        Check(placed.Length>100&&over.Length==0,at+" trainers stay below the next leader",placed.Length+" entrenadores; "+string.Join(" ",over.Select(t=>t+":"+Ace(t))));
                    }
                }
                if(SwitchProfiles.NeedsRuntime(run.Selection.Document,run.Selection.Selection))
                {
                    string config=File.ReadAllText(Directory.GetFiles(run.Folder,"config.toml",SearchOption.AllDirectories).Single());
                    int leader(int[] t)=>t.Max(x=>after.Where(m=>m.Trainer==x).Max(m=>m.Level));
                    var caps=run.Project.PokeFeurCurrent!.StoryCaps;
                    Check(caps.Take(8).SequenceEqual(SwitchOfficialAuthoring.Milestones.Take(8).Select(m=>leader(m.Trainers)))&&caps[8]==leader([149,189,190]),at+" level caps follow the leaders",string.Join(",",caps));
                    Check(run.Project.PokeFeurCurrent.ExpMultiplier==(key=="OF-04"?1.5:1)&&config.Contains(string.Join(", ",caps))|config.Contains(string.Join(",",caps)),at+" runtime configuration",Regex.Match(config,"(?m)^.*(cap|exp).*$").Value.Trim());
                }
            }
        }
        Console.WriteLine($"Completed {checks} official Sword/Shield profile checks on {game} ({string.Join(", ",keys)}): {failures} failures. Files, not gameplay.");
        return failures==0?0:1;
    }

    /// <summary>The areas each operation may write.</summary>
    private static string[] Expected(ProfileV2Operation op)
    {
        var p=op.Config["parameters"]!;
        switch(op.Type)
        {
            case "nx.personal.random":return ["bin/pml/personal/"];
            case "nx.data.random":
                return (SwordShieldDataSection)p["Section"]!.GetValue<int>() switch
                {
                    SwordShieldDataSection.Moves=>["bin/pml/waza/"],SwordShieldDataSection.Learnsets=>["bin/pml/waza_oboe/"],SwordShieldDataSection.EggMoves=>["bin/pml/tamagowaza/"],
                    SwordShieldDataSection.Evolutions=>["bin/pml/evolution/"],SwordShieldDataSection.Machines=>["bin/pml/personal/"],SwordShieldDataSection.Shops=>["bin/appli/shop/"],
                    SwordShieldDataSection.Gifts=>["bin/script_event_data/add_poke.bin",SwordShieldGameplay.PlacementPath],SwordShieldDataSection.Statics=>["bin/script_event_data/event_encount_data.bin"],
                    SwordShieldDataSection.Trades=>["bin/script_event_data/field_trade.bin"],var s=>throw new InvalidDataException("Sección sin área: "+s),
                };
            case "nx.gameplay.random":
                bool On(string k)=>p[k] is {} v&&(v.GetValueKind()!=System.Text.Json.JsonValueKind.True&&v.GetValueKind()!=System.Text.Json.JsonValueKind.False||v.GetValue<bool>());
                return [..On("Trainers")?["bin/trainer/"]:Array.Empty<string>(),..On("VisibleEncounters")||On("Raids")||On("RaidRewards")?[SwordShieldGameplay.EncountersPath]:Array.Empty<string>(),
                    ..On("VisibleItems")||On("FieldTms")?[SwordShieldGameplay.PlacementPath]:Array.Empty<string>(),..On("Adventures")?[SwordShieldAdventureOptions.Path]:Array.Empty<string>()];
            case "nx.runtime.trade-any":return ["bin/script_event_data/field_trade.bin"];
            default:return [];
        }
    }
    private static Mon[] Teams(Func<string,byte[]> read)
    {
        var list=new List<Mon>();
        for(int id=0;id<437;id++)
        {
            byte[] d=read($"bin/trainer/trainer_poke/trainer_poke_{id:000}.bin");
            // Trainer 0 is an empty record.
            for(int s=0;s<d.Length/32;s++)
            {
                if(BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(s*32+12))==0)continue;
                var m=d.AsSpan(s*32,32);int U(ReadOnlySpan<byte> x,int o)=>BinaryPrimitives.ReadUInt16LittleEndian(x[o..]);
                list.Add(new(id,s,U(m,12),U(m,14),U(m,10),[U(m,18),U(m,20),U(m,22),U(m,24)],U(m,16),m[9]!=0,(m[0x1F]&0x80)!=0));
            }
        }
        return [..list];
    }
    /// <summary>The slots of one encounter region with its minimum level, the one the engine uses.</summary>
    private static IEnumerable<(int Species,int Level,string Where)> Wild(IGrouping<(int,string),SwordShieldWorldCell> region)
    {
        var level=region.FirstOrDefault(c=>c.Field=="Nivel mínimo");if(level is null)yield break;
        foreach(var c in region.Where(c=>c.Field=="Especie"&&c.Value>0))yield return (c.Value,level.Value,region.Key.Item2+" "+c.Group);
    }
    private static string Stamp(string folder)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",Directory.GetFiles(folder,"*",SearchOption.AllDirectories)
        .Select(f=>(Name:Path.GetRelativePath(folder,f).Replace('\\','/'),f)).Where(x=>x.Name.Contains("romfs/")||x.Name.Contains("exefs")||x.Name.Contains("config.toml")).OrderBy(x=>x.Name,StringComparer.Ordinal)
        .Select(x=>x.Name+" "+Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(x.f))))))));
}
