using System.IO;
using System.Text.Json.Nodes;
using pk3DS.Core.NDS;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Nds;

/// <summary>
/// <c>--nds-boundless-real &lt;ROM de Boundless Black 2&gt; &lt;carpeta nueva&gt;</c>: opens the romhack, runs every randomizer, exports, reopens and checks that
/// nothing points outside the lists of the game, that the new content takes part and that the recipe repeats the ROM. The source is only read.
/// </summary>
internal static class NdsBoundlessReal
{
    internal static void Run(string rom,string output,Action<bool,string> check)
    {
        output=Path.GetFullPath(output);if(Directory.Exists(output))throw new IOException("Use a new output folder.");Directory.CreateDirectory(output);
        string source=NdsMatrixProbe.Sha(rom),first=Path.Combine(output,"a.nds"),second=Path.Combine(output,"b.nds");
        JsonObject recipe;Dictionary<NdsSection,NdsCell[]> before=[];
        using(var project=NdsProject.Open(rom,false))
        {
            var own=project.Species;
            check(project.Identity.Profile.GameCode=="IMWE"&&project.IsRomhack&&own.Max==1085&&own.All.Count()==1025,"Boundless: opens as a romhack with its 1025 species");
            Console.WriteLine("No disponible: "+string.Join(" · ",project.Unavailable.Select(p=>p.Key+": "+p.Value)));
            foreach(var section in Enum.GetValues<NdsSection>())
                if(project.SectionProblem(section) is null)before[section]=[..project.Read(section)];
            Valid(project,before,"original",check);
            // Every species as a starter: its graphics are where they are expected.
            var bad=new List<int>();var all=own.All.ToArray();
            for(int i=0;i+2<all.Length;i+=3)
                try{project.PreviewRandom("Iniciales",new(1){Starters=Gen5StarterMode.Custom,CustomStarters=[all[i],all[i+1],all[i+2]]});}
                catch(Exception e)when(e is InvalidDataException or ArgumentException){bad.Add(all[i]);Console.WriteLine(e.Message);}
            check(bad.Count==0,"Boundless: any species can be a starter "+string.Join(",",bad.Take(9)));
            // Tweaks: each one either works or says why, without touching the draft.
            foreach(var property in typeof(NdsTweakOptions).GetProperties().Where(p=>p.PropertyType==typeof(bool)&&p.CanWrite))
            {
                var options=new NdsTweakOptions{Seed=1};property.SetValue(options,true);string result;
                try
                {
                    var made=project.PreviewTweaks(options).Result;result=made.Changes.Count+" cambios";
                    foreach(var (id,bytes) in made.Overlays){using var original=NdsRom.Open(rom);result+=$" · overlay {id}: {original.ReadOverlay(id).Zip(bytes).Count(p=>p.First!=p.Second)} bytes";}
                }
                catch(Exception e)when(e is InvalidDataException or ArgumentException or NotSupportedException){result="no: "+e.Message;}
                Console.WriteLine($"Ajuste {property.Name}: {result}");
                if(property.Name is "RunWithoutRunningShoes" or "GuaranteedCatch" or "DisableLowHpMusic")check(result.StartsWith("1 cambios",StringComparison.Ordinal),"Boundless: "+property.Name+" finds its code");
            }
            var doubles=project.PreviewTrainers("Combates dobles",new(1),new NdsTrainerOptions(1){MinTeamSize=2,DoubleChance=100}).Result;
            using(var original=NdsRom.Open(rom))
                check(doubles.Overlays.Keys.SequenceEqual([36])&&original.ReadOverlay(36).Zip(doubles.Overlays[36]).Count(p=>p.First!=p.Second) is >0 and <24,"Boundless: double battles change a few bytes of the field overlay");
            check(project.Allows(Gen5Feature.Tutors)&&project.Allows(Gen5Feature.Doubles)&&project.Allows(Gen5Feature.Shops),"Boundless: tutors, double battles and shops are available");
            NdsMatrixProbe.Randomize(project,20261223);recipe=project.CaptureGlobal();project.Export(first);
        }
        using(var again=NdsProject.Open(rom,false)){again.ApplyGlobal((JsonObject)recipe.DeepClone(),newSeeds:false);again.Export(second);}
        check(NdsMatrixProbe.Sha(first)==NdsMatrixProbe.Sha(second),"Boundless: the recipe repeats the ROM byte by byte");
        check(NdsMatrixProbe.Sha(rom)==source,"Boundless: the source ROM is unchanged");
        using(var made=NdsProject.Open(first,false))
        {
            // Once the starters, the tutors or the double battles change, their overlays are no longer the known ones, as in every other game.
            var after=before.Keys.Where(s=>made.SectionProblem(s) is null).ToDictionary(s=>s,s=>made.Read(s).ToArray());check(before.Keys.Except(after.Keys).All(s=>s is NdsSection.Starters or NdsSection.Tutors or NdsSection.MoveLists),"Boundless: every other section opens again");
            Valid(made,after,"randomized",check);
            foreach(var section in new[]{NdsSection.Encounters,NdsSection.Trainers,NdsSection.Evolutions,NdsSection.Statics,NdsSection.Trades})
            {
                int[] species=[..after[section].Where(c=>c.Kind==NdsValueKind.Species&&c.Value>0).Select(c=>c.Value).Distinct()];
                Console.WriteLine($"{section}: {species.Length} especies, {species.Count(s=>s>649)} posteriores a Teselia");
                check(species.Any(s=>s>649),$"Boundless: {section} uses later species");
            }
            foreach(var (section,kind) in new[]{(NdsSection.Learnsets,NdsValueKind.Move),(NdsSection.EggMoves,NdsValueKind.Move),(NdsSection.Trainers,NdsValueKind.Move),(NdsSection.Pokemon,NdsValueKind.Ability)})
            {
                int original=kind==NdsValueKind.Move?559:255;int[] ids=[..after[section].Where(c=>c.Kind==kind).Select(c=>c.Value).Distinct()];
                check(ids.Any(i=>i>original),$"Boundless: {section} uses {ids.Count(i=>i>original)} later {(kind==NdsValueKind.Move?"moves":"abilities")} of {ids.Length}");
            }
            var a=before[NdsSection.Statics];var b=after[NdsSection.Statics].ToDictionary(c=>c.Key);
            Console.WriteLine($"Estáticos: {a.Count(c=>c.Local=="Species")} entradas; {string.Join(", ",a.Where(c=>c.Local=="Species").Take(12).Select(c=>c.EntryName))}…");
        }
        // Files that change: only the tables of the sections and the two overlays.
        using var old=NdsRom.Open(rom);using var now=NdsRom.Open(first);
        string[] changed=[..old.Files.Where(f=>f.Path.Length>0&&!old.ReadFile(f.Path).AsSpan().SequenceEqual(now.ReadFile(f.Path))).Select(f=>f.Path)];
        Console.WriteLine("Archivos cambiados: "+string.Join(", ",changed));
        var paths=Gen5Profile.All.Single(p=>p.GameCode=="IMWE").Files.Values.Select(v=>v.Path).ToHashSet();
        check(changed.All(p=>paths.Contains(p)||p is "overlay/0316" or "overlay/0036"),"Boundless: only the tables of the profile and the overlays of the starters and the tutors change");
    }

    /// <summary><c>--nds-boundless-batch &lt;ROM&gt; &lt;carpeta nueva&gt;</c>: a profile of every randomizer and two Batches of two ROMs.</summary>
    internal static void Batch(string rom,string output,Action<bool,string> check,Action<Action,string> reject)
    {
        output=Path.GetFullPath(output);if(Directory.Exists(output))throw new IOException("Use a new output folder.");Directory.CreateDirectory(output);
        string source=NdsMatrixProbe.Sha(rom);using var project=NdsProject.Open(rom,false);NdsMatrixProbe.Randomize(project,20261223);
        NdsBoundlessChecks.Profiles(project,rom,output,check,reject);check(NdsMatrixProbe.Sha(rom)==source,"Boundless: the source ROM is unchanged");
    }

    /// <summary>
    /// <c>--nds-boundless-officials &lt;ROM&gt; &lt;carpeta nueva&gt; &lt;OF-xx[,OF-xx…]&gt;</c>: each official profile adapted from White 2, alone and with each add-on, on a twin
    /// of the project; the default selection is applied, exported and read again.
    /// </summary>
    internal static void Officials(string rom,string output,string[] keys,Action<bool,string> check)
    {
        output=Path.GetFullPath(output);if(Directory.Exists(output))throw new IOException("Use a new output folder.");Directory.CreateDirectory(output);
        var catalog=OfficialCatalogResources.Current.Catalog??throw new InvalidDataException("No official catalog.");string source=NdsMatrixProbe.Sha(rom);
        foreach(string key in keys)
        {
            using var project=NdsProject.Open(rom,false);var s=NdsProfiles.Select(catalog,key,"BB2",[]);const ulong master=20261224;
            check(s.Document.Target.Family=="BB2"&&s.Warnings[0]==NdsProfiles.BoundlessNotice&&ProfileV2.Read(ProfileV2.Write(s.Document)).Id==s.Document.Id,key+": a document of its own for Boundless");
            foreach(var addon in s.Profile.Addons.Where(a=>a.Families.Contains("W2")))
            {
                var with=NdsProfiles.Select(catalog,key,"BB2",[addon.Key]);var made=NdsProfiles.Plan(project,with.Document,master,with.Selection);
                check(made.Changes>0&&with.Addons.SequenceEqual([addon.Key]),$"{key} + {addon.Key}: {made.Operations} operations, {made.Changes} changes");
            }
            var plan=NdsProfiles.Plan(project,s.Document,master,s.Selection);
            check(plan.Recipe.ToJsonString()==NdsProfiles.Plan(project,s.Document,master,s.Selection).Recipe.ToJsonString(),key+": the same master gives the same recipe");
            NdsProfiles.Apply(project,plan);string path=Path.Combine(output,key+".nds");project.Export(path);
            using(var again=NdsProject.Open(path,false))
            {
                var sections=Enum.GetValues<NdsSection>().Where(x=>again.SectionProblem(x) is null).ToDictionary(x=>x,x=>again.Read(x).ToArray());
                Valid(again,sections.Where(x=>x.Value.Length>0).ToDictionary(),key,check);
            }
            File.Delete(path);
        }
        check(NdsMatrixProbe.Sha(rom)==source,"Boundless: the source ROM is unchanged");
    }

    private static void Valid(NdsProject project,IReadOnlyDictionary<NdsSection,NdsCell[]> cells,string label,Action<bool,string> check)
    {
        foreach(var (section,list) in cells)
        {
            var bad=list.Where(c=>c.Kind switch
            {
                NdsValueKind.Species=>c.Value!=0&&!project.Species.Exists(c.Value),
                NdsValueKind.Move=>c.Value!=0&&(c.Value>=project.MoveNames.Count||project.MoveNames[c.Value].Trim('-').Length==0),
                NdsValueKind.Ability=>c.Value!=0&&(c.Value>=project.AbilityNames.Count||project.AbilityNames[c.Value].Trim('-').Length==0),
                NdsValueKind.Type=>c.Value>=project.TypeNames.Count,
                NdsValueKind.Item=>c.Value>=project.ItemNames.Count,
                _=>false,
            }).ToArray();
            check(list.Length>0&&bad.Length==0,$"Boundless {label} · {section}: {list.Length} values inside the lists of the game "+string.Join("; ",bad.Take(6).Select(c=>c.EntryName+" "+c.Field+" "+c.Value)));
        }
    }
}
