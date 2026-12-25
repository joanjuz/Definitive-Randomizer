using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using pk3DS.Core;
using pk3DS.Core.NDS;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Nds;

/// <summary>
/// Audit of the randomizers of a romhack through the entry points of the interface, with fixed seeds.
/// <list type="bullet">
/// <item><c>--mod-audit-options</c>: every option of every randomizer is changed alone over the defaults and over «everything on»; an option that
/// changes nothing in both is reported, and a combination that fails is shown with its message.</item>
/// <item><c>--mod-audit-apply</c>: applies a plan (section → options) in order on a copy and writes the values of every table before and after as
/// JSON, for a checker that shares no code with the randomizers.</item>
/// </list>
/// The source is only read.
/// </summary>
internal static class ModRandomAudit
{
    internal static readonly Guid Identity=new("5f0c7a0e-1d2b-4c3a-9e8f-20261224aaaa");
    private sealed record Unit(string Name,IReadOnlyList<EditorField> Fields,Func<IReadOnlyDictionary<string,int>,(string Signature,int Changes,Action Apply)> Preview,Func<object> Dump);

    internal static void Options(string source,string output,string? only,string? fixedOptions=null)
    {
        // Section.Key=value: the base of both runs, so an option that needs another one can be judged.
        var forced=(fixedOptions??"").Split(',',StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Split('=')).ToDictionary(x=>x[0],x=>int.Parse(x[1]));
        // Section/Every=n: one of every n entries, for sections that take long.
        using var game=new Game(source,output){Every=forced.Where(p=>p.Key.EndsWith("/Every",StringComparison.Ordinal)).Select(p=>p.Value).DefaultIfEmpty(1).Max()};var options=new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
        foreach(var unit in game.Units().Where(u=>only is null||only.Split(',').Contains(u.Name)))
        {
            Console.WriteLine("=== "+unit.Name);
            var defaults=unit.Fields.ToDictionary(f=>f.Key,f=>f.Value);
            // «Everything on»: every switch, except the ones that replace the draw by a constant.
            var all=unit.Fields.ToDictionary(f=>f.Key,f=>f is {Min:0,Max:1}&&!Constant(f.Key)?1:f.Value);
            foreach(var f in unit.Fields)if(forced.TryGetValue(unit.Name+"/"+f.Key,out int v))defaults[f.Key]=all[f.Key]=v;
            string First(Dictionary<string,int> o){try{var made=unit.Preview(o);return made.Signature;}catch(Exception e){return "ERROR "+Root(e);}}
            string a=First(defaults),b=First(all);Console.WriteLine($"defaults {a}\nall {b}");
            // Section/From=a,Section/To=b: options a to b (from 0), to share a long section among several runs.
            int from=forced.GetValueOrDefault(unit.Name+"/From"),to=forced.GetValueOrDefault(unit.Name+"/To",unit.Fields.Count-1);
            foreach(var field in unit.Fields.Skip(from).Take(to-from+1))
            {
                int Other(int now)=>field is {Min:0,Max:1}?1-now:field.Choices is {Count:>1} c?c.First(x=>x.Id!=now).Id:now==field.Max?Math.Max(field.Min,(field.Min+field.Max)/2):Math.Min(field.Max,now+Math.Max(1,(field.Max-now)/2));
                string x=First(new(defaults){[field.Key]=Other(defaults[field.Key])}),y=First(new(all){[field.Key]=Other(all[field.Key])});
                string result=x.StartsWith("ERROR",StringComparison.Ordinal)||y.StartsWith("ERROR",StringComparison.Ordinal)?"FALLA "+(x.StartsWith("ERROR",StringComparison.Ordinal)?x:"")+" | "+(y.StartsWith("ERROR",StringComparison.Ordinal)?y:""):x==a&&y==b?"SIN EFECTO":"ok";
                Console.WriteLine($"{result} · {field.Key} [{field.Min}..{field.Max}={field.Value}] «{field.Label}»"+(result=="ok"?$" ({(x!=a?"defaults":"")}{(y!=b?" all":"")})":""));
            }
        }
    }
    private static bool Constant(string key)=>key.Contains("etronome",StringComparison.Ordinal)||key is "EveryLevel" or "EvolveEveryLevel"||key.EndsWith("FullRandom",StringComparison.Ordinal);
    private static string Root(Exception e){while(e is TargetInvocationException or AggregateException&&e.InnerException is {} inner)e=inner;return e.GetType().Name+": "+e.Message.Split('\n')[0];}

    /// <summary>The plan is a JSON array of {"unit":…,"options":{…},"all":bool}; missing options keep the defaults of the interface.</summary>
    internal static void Apply(string source,string output,string plan,ulong seed)
    {
        using var game=new Game(source,output);var serializer=new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
        void Write(string name)
        {
            foreach(var unit in game.Units())File.WriteAllText(Path.Combine(output,name+"-"+unit.Name+".json"),JsonSerializer.Serialize(unit.Dump(),serializer));
            File.WriteAllText(Path.Combine(output,name+"-names.json"),JsonSerializer.Serialize(game.Names(),serializer));
        }
        Write("before");int step=0;
        foreach(var node in JsonDocument.Parse(File.ReadAllText(plan)).RootElement.EnumerateArray())
        {
            string name=node.GetProperty("unit").GetString()!;var unit=game.Units().Single(u=>u.Name==name);game.Seed=seed+(ulong)++step*7919;
            bool all=node.TryGetProperty("all",out var every)&&every.GetBoolean();
            var options=unit.Fields.ToDictionary(f=>f.Key,f=>all&&f is {Min:0,Max:1}&&!Constant(f.Key)?1:f.Value);
            if(node.TryGetProperty("options",out var own))foreach(var p in own.EnumerateObject()){if(!options.ContainsKey(p.Name)&&!p.Name.StartsWith("Rule.",StringComparison.Ordinal))throw new ArgumentException(name+": unknown option "+p.Name);options[p.Name]=p.Value.GetInt32();}
            var clock=System.Diagnostics.Stopwatch.StartNew();
            try{var made=unit.Preview(options);made.Apply();Console.WriteLine($"{name}: {made.Changes} cambios [{clock.ElapsedMilliseconds} ms]");}
            catch(Exception e){Console.WriteLine($"FALLA {name}: {Root(e)}\n{e.StackTrace?.Split('\n').FirstOrDefault()}");}
            File.WriteAllText(Path.Combine(output,"options-"+step+"-"+name+".json"),JsonSerializer.Serialize(options,serializer));
        }
        Write("after");game.Finish();
    }

    private sealed class Game : IDisposable
    {
        private readonly NdsProject? _ds;private readonly string _copy;private readonly string _output;private GameProjectSession? _session;
        internal ulong Seed{get;set;}=20261224;
        internal int Every{get;init;}=1;
        private int[] Scope(IEnumerable<RecordEntry> entries)=>[..entries.Where((_,i)=>i%Every==0).Select(e=>e.Id)];
        internal Game(string source,string output)
        {
            _output=Path.GetFullPath(output);if(Directory.Exists(_output))throw new IOException("Use a new output folder.");Directory.CreateDirectory(_output);_copy=Path.Combine(_output,"A");
            if(File.Exists(source))_ds=NdsProject.Open(source,false);
            else{DeterministicMatrixProbe.Light(source,_copy);DeterministicMatrixProbe.Repair(_copy);DeterministicMatrixProbe.Use(_copy);}
        }
        internal IEnumerable<Unit> Units()=>_ds is not null?Ds():Usum();
        internal object Names()
        {
            if(_ds is {} p)return new{Species=p.SpeciesNames,Moves=p.MoveNames,Items=p.ItemNames,Abilities=p.AbilityNames,Types=p.TypeNames,Dex=Enumerable.Range(0,p.Species.Max+1).Select(p.Species.Dex).ToArray()};
            var s=_session!;var c=s.GameConfiguration;return new{Species=c.GetText(TextName.SpeciesNames),Moves=c.GetText(TextName.MoveNames),Items=s.ItemNames,Abilities=c.GetText(TextName.AbilityNames),Types=s.Types,
                Empty=c.Limits.EmptyMoves,Unused=c.Limits.UnusedAbilities,Megas=c.Limits.MegaForms.Select(m=>new[]{m.Species,m.Form}),Z=pk3DS.Core.Legal.Z_Moves,Held=c.Info.HeldItems.Select(i=>(int)i)};
        }
        internal void Finish(){_ds?.Export(Path.Combine(_output,"after.nds"));}
        public void Dispose()=>_ds?.Dispose();

        private IEnumerable<Unit> Ds()
        {
            foreach(var section in Enum.GetValues<NdsSection>())
            {
                if(_ds!.SectionProblem(section) is {} problem){Console.WriteLine(section+": "+problem);continue;}
                var editor=new NdsRecordEditor(_ds,section);var fields=editor.RandomOptions.SelectMany(g=>g.Fields).ToArray();if(fields.Length==0)continue;
                yield return new(section.ToString(),fields,o=>
                {
                    editor.FixedSeed=(uint)Seed;var made=editor.Preview(o,Scope(editor.Entries));
                    return (Hash(made.Changes.Select(c=>c.Name+"|"+c.Field+"|"+c.After)),made.Changes.Count,()=>editor.Apply(made));
                },()=>_ds.Read(section).Select(c=>new{c.Entry,c.EntryName,c.Local,c.Value,Kind=c.Kind.ToString()}).ToArray());
            }
        }

        private GameProjectSession Open()=>_session=GameProjectSession.Open(_copy,false);
        private IEnumerable<Unit> Usum()
        {
            var s=Open();
            (string,int,Action) Result(EditorProposal p,Action<EditorProposal> apply)=>(Hash(p.Changes.Select(c=>c.Id+"|"+c.Field+"|"+c.Key+"|"+c.After)),p.Changes.Count,()=>apply(p));
            Unit Editor(string name,IProjectEditor e)=>new(name,[..e.RandomOptions.SelectMany(g=>g.Fields)],o=>{OperationSeeds.Fixed=Seed;return Result(e.Preview(o,Scope(e.Entries)),e.Apply);},
                ()=>e.Entries.Select(x=>new{x.Id,x.Name,Values=EditorValues.Flatten(e.Read(x.Id))}).ToArray());
            if(s.Generation==6)
            {
                yield return Editor("Evolutions",new GameEvolutionService(s));
                yield return Editor("Trainers",new GameTrainerService(s));
                yield return Editor("Marts",new GameMart6Service(s));
                yield break;
            }
            // The switches and numbers of «Randomizar Pokémon» and «Randomizar movimientos», by the properties the view fills in.
            EditorField[] Batch(params string[] names)=>[..names.Select(n=>{var p=typeof(BatchSettings).GetProperty(n)!;return p.PropertyType==typeof(bool)?new EditorField(n,n,0,0,1):new EditorField(n,n,n=="Deviation"?25:50,0,100);})];
            BatchSettings Settings(IReadOnlyDictionary<string,int> o){var made=new BatchSettings();foreach(var (k,v) in o){var p=typeof(BatchSettings).GetProperty(k)!;p.SetValue(made,p.PropertyType==typeof(bool)?v==1:(object)(decimal)v);}return made;}
            yield return new("Personal",Batch("Stats","Shuffle","Deviation","Types","SingleTypeChance","Abilities","WonderGuard","BanTraps","Items","Catch","Eggs","SameEggChance","Tms","TypeTutors","SpecialTutors"),o=>
            {
                var p=s.PreviewPersonal(BatchAction.PersonalRandomize,Settings(o),[..s.Entries.Select(e=>e.Index)],RngContext.ForOperation(Seed,ModRandomAudit.Identity));
                return (Hash(p.CopyRecords().Select(Convert.ToHexString)),p.Changes.Count,()=>s.ApplyPersonalPreview(p));
            },()=>s.Entries.Select(e=>e.Index).ToArray());
            var m=new GameMoveService(s);
            yield return new("Moves",Batch("MoveTypes","MoveCategories"),o=>
            {
                var p=m.PreviewMoves(BatchAction.MoveRandomize,Settings(o),[..m.Entries.Select(e=>e.Id)],RngContext.ForOperation(Seed,ModRandomAudit.Identity));
                return (Hash(p.CopyRecords().Select(Convert.ToHexString)),p.Changes.Count,()=>m.ApplyMovePreview(p));
            },()=>s.GameConfiguration.Moves.Select((x,i)=>new{Id=i,x.Type,x.Category,x.Power,x.Accuracy,x.PP}).ToArray());
            var l=new GameLevelUpService(s);EditorField Flag(string k,int v=0)=>new(k,k,v,0,1);
            yield return new("LevelUp",[Flag("AllowHms"),Flag("BiasByType"),new("StabPercent","",15,0,100),Flag("Expand"),new("ExpandTo","",25,1,100),Flag("StartWithFour"),Flag("Spread"),new("SpreadTo","",79,1,100),Flag("ExcludeFixedDamage",1),Flag("ScalePowerByLevel"),Flag("PowerCaps")],o=>
            {
                bool B(string k)=>o[k]==1;var made=l.PrepareSeededRandomization(new LevelUpRandomSettings(B("AllowHms"),B("BiasByType"),o["StabPercent"],B("Expand"),o["ExpandTo"],B("StartWithFour"),B("Spread"),o["SpreadTo"],B("ExcludeFixedDamage"),B("ScalePowerByLevel"))
                    {PowerCaps=B("PowerCaps")?pk3DS.Core.Randomizers.TrainerMovePowerTable.Default:null},RngContext.ForOperation(Seed,ModRandomAudit.Identity));
                return (Convert.ToHexString(SHA256.HashData(made.Output))[..16],made.Changes.Count,()=>l.ApplyRandomization(made));
            },()=>s.Entries.Select(e=>new{Id=e.Index,e.Name,Moves=l.Read(e.Index).Select(r=>new[]{r.Level,r.Move})}).ToArray());
            yield return Editor("EggMoves",new GameEggMoveService(s));
            yield return Editor("Evolutions",new GameEvolutionService(s));
            yield return Editor("Encounters",new GameEncounterService(s));
            yield return Editor("Statics",new GameStaticEncounterService(s));
            yield return Editor("Trainers",new GameTrainerService(s));
            yield return Editor("FieldItems",new GameFieldItemsService(s));
            yield return new("Machines",[],o=>
            {
                var e=new GameMachineTutorService(s);OperationSeeds.Fixed=Seed;e.RandomizeMachines();return (Hash(e.Machines.Select(x=>x.MoveId.ToString())),e.Machines.Count,()=>e.SaveMachines());
            },()=>new GameMachineTutorService(s).Machines.Select(x=>x.MoveId).ToArray());
            yield return new("Tutors",[],o=>
            {
                var e=new GameMachineTutorService(s);OperationSeeds.Fixed=Seed;e.RandomizeTutorMoves(RngContext.ForOperation(Seed,ModRandomAudit.Identity));return (Hash(e.Tutors.Select(x=>x.MoveId.ToString())),e.Tutors.Count,()=>e.ApplyTutorEdits(e.PreviewTutorEdits()));
            },()=>new GameMachineTutorService(s).Tutors.Select(x=>new[]{x.MoveId,x.Price}).ToArray());
            yield return new("Marts",[Flag("RandomRegular",1),Flag("RandomBP",1),Flag("Candies"),Flag("Vitamins"),Flag("FreeMega"),Flag("BanCapsule"),Flag("SpecialsOnly"),Flag("ProtectX",1)],o=>
            {
                bool B(string k)=>o[k]==1;var e=new GameMartService(s);var made=NativeGen7MartBridge.Prepare(e,new(B("RandomRegular"),B("RandomBP"),B("Candies"),B("Vitamins"),B("FreeMega"),B("BanCapsule"),B("SpecialsOnly"),B("ProtectX")),RngContext.ForOperation(Seed,ModRandomAudit.Identity));
                return (Convert.ToHexString(SHA256.HashData(made.Output))[..16]+(made.ItemOutput is null?"":Convert.ToHexString(SHA256.HashData(made.ItemOutput))[..16]),made.Changes.Count,()=>e.Apply(made));
            },()=>new GameMartService(s) is {} shops?shops.RegularShops.Concat(shops.BpShops).Select(x=>new{x.Name,x.IsBP,Rows=x.Rows.Select(r=>new[]{r.ItemId,r.Price})}).ToArray():[]);
            yield return new("Pickup",[],o=>
            {
                var e=new GamePickupService(s);OperationSeeds.Fixed=Seed;var made=e.Preview(e.Randomize(e.Read()));return Result(made,e.Apply);
            },()=>new GamePickupService(s).Read());
        }
        private static string Hash(IEnumerable<string> lines){var text=new StringBuilder();foreach(string line in lines)text.Append(line).Append('\n');return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..16];}
    }
}
