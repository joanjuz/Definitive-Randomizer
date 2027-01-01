#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Buffers.Binary;
using System.Text;

namespace pk3DS.Core.NX;

public sealed record SwordShieldGameplayOptions(uint Seed, bool Trainers=false, bool VisibleEncounters=false, bool HiddenEncounters=false, bool VisibleItems=false, bool HiddenItems=false, bool SimilarBst=true)
{
    public bool FieldTms { get; init; }
    // 3DS trainer randomizer options (null keeps the earlier Switch behaviour, so old recipes replay the same).
    public SwordShieldTrainerExtras? TrainerExtras { get; init; }
    // 3DS species sources (generations, game/event legends) for trainers and encounters. Null = every present species.
    public SwordShieldSpeciesFilter? SpeciesFilter { get; init; }
    // 3DS form options for trainers and encounters (P08). Null = form 0, the earlier behaviour.
    public SwordShieldFormOptions? Forms { get; init; }
    // W08: Max Raid Battles (nest_hole_encount.bin), as pkNX «Randomize Raids». Null = raids untouched.
    public SwordShieldRaidOptions? Raids { get; init; }
    // C11: Max Raid rewards. Null = rewards untouched.
    public SwordShieldRaidRewardOptions? RaidRewards { get; init; }
    // C11: wild levels in percent (visible and hidden tables, inside the world scope), applied before the species so that
    // Progressive BST follows the final level. Null or 100 = levels untouched.
    public int? WildLevelPercent { get; init; }
    /// <summary>1: a wild species has the same replacement in the whole zone, visible or hidden and in every weather; 0: each slot has its own.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public int WildArea { get; init; }
    // Every allowed species appears before any repeats / one type for each zone. Off in earlier recipes.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public bool WildCatchEmAll { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public bool WildTypeThemes { get; init; }
    /// <summary>A wild Pokémon below the level of its evolution is the one it comes from.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public bool NoEarlyWildEvolutions { get; init; }
    /// <summary>The only items the map may give, from a template; null: every common one.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<int>? ItemPool { get; init; }
    // C11: Dynamax Adventures. Null = untouched.
    public SwordShieldAdventureOptions? Adventures { get; init; }
    // 3DS Progressive Move Power (P4): trainer moves limited by power according to the final level. Null = moves untouched.
    public SwordShieldMovePowerOptions? MovePower { get; init; }
    public IReadOnlyList<string>? WorldScope {get;init;}
    public IReadOnlyList<int>? TrainerScope { get; init; }
    public bool FillEmptyEncounters {get;init;}
    public int EmptyMinLevel {get;init;}=1;
    public int EmptyMaxLevel {get;init;}=5;
    public bool ProgressiveBst { get; init; }
    public IReadOnlyList<SwordShieldBstRange> BstRanges { get; init; } = SwordShieldBstRange.Defaults;
    public bool RandomizeTrainerSpecies { get; init; } = true;
    public SwordShieldTrainerOptions TrainerRules { get; init; } = new();
    /// <summary>Trainers with several teams; null leaves the ones there are.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public SwordShieldTeamVariants? TeamVariants { get; init; }
}
public sealed record SwordShieldGameplayChange(string Resource,string Location,string Field,int Before,int After);
public sealed class SwordShieldGameplayResult
{
    private readonly Dictionary<string,byte[]> _files;
    public IReadOnlyList<SwordShieldGameplayChange> Changes { get; }
    public IReadOnlyList<string> Warnings {get;}
    public SwordShieldFieldTmReport? FieldTms { get; init; }
    public int EligibleSlots { get; }
    public int SkippedItems { get; }
    public SwordShieldGameplayResult(Dictionary<string,byte[]> files,List<SwordShieldGameplayChange> changes,int slots,int skipped,IReadOnlyList<string>? warnings=null)
    { Warnings=Array.AsReadOnly((warnings??Array.Empty<string>()).ToArray());_files=files.ToDictionary(p=>p.Key,p=>(byte[])p.Value.Clone());Changes=Array.AsReadOnly(changes.ToArray());EligibleSlots=slots;SkippedItems=skipped; }
    public Dictionary<string,byte[]> Files() => _files.ToDictionary(p=>p.Key,p=>(byte[])p.Value.Clone());
}

/// <summary>Lossless scalar patches, schema references: kwsch/pkNX SWSH (GPL-3.0).</summary>
public static class SwordShieldGameplay
{
    public const string Algorithm="swsh-gameplay-fnv-splitmix-v3";
    internal static bool IsNameBank(string path)=>path.StartsWith("bin/message/",StringComparison.Ordinal)&&path.EndsWith("/common/trname.dat",StringComparison.Ordinal);
    public const string EncountersPath="bin/archive/field/resident/data_table.gfpak";
    public const string PlacementPath="bin/archive/field/resident/placement.gfpak";
    public const string ItemHashesPath="bin/pml/item/item_hash_to_index.dat";
    // Safe SWSH regular, battle, ball, medicine, berry, ingredient and treasure pouches from pkNX Tables8. Excludes key items, TMs/TRs and Dynamax crystals.
    private static readonly HashSet<int> AllowedItems=new() { 1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24,25,26,27,28,29,30,31,32,33,34,35,36,37,38,39,40,41,42,43,45,46,47,48,49,50,51,52,53,54,55,56,57,58,59,60,61,62,63,76,77,79,80,81,82,83,84,85,86,87,88,89,90,91,92,94,106,107,108,109,110,112,116,117,118,119,134,135,136,149,150,151,152,153,154,155,156,157,158,159,160,161,162,163,169,170,171,172,173,174,184,185,186,187,188,189,190,191,192,193,194,195,196,197,198,199,200,201,202,203,204,205,206,207,208,209,210,211,212,213,214,215,217,218,219,220,221,222,223,224,225,228,229,230,231,232,233,234,235,236,237,238,239,240,241,242,243,244,245,246,247,248,249,250,251,252,253,254,255,257,258,259,265,266,267,268,269,270,271,272,273,274,275,276,277,278,279,280,281,282,283,284,285,286,287,288,289,290,291,292,293,294,295,296,297,298,299,300,301,302,303,304,305,306,307,308,309,310,311,312,313,314,315,316,317,318,319,320,321,322,323,324,325,326,485,486,487,488,489,490,491,492,493,494,495,496,497,498,499,500,504,537,538,539,540,541,542,543,544,545,546,547,564,565,566,567,568,569,570,571,576,580,581,582,583,591,639,640,644,645,646,647,648,649,650,686,687,688,708,709,795,796,846,849,851,852,879,880,881,882,883,884,903,904,905,906,907,908,909,910,911,912,913,914,915,916,917,918,919,920,1084,1085,1086,1087,1088,1089,1090,1091,1092,1093,1094,1095,1096,1097,1098,1099,1103,1104,1105,1106,1107,1108,1109,1110,1111,1112,1113,1114,1115,1116,1117,1118,1119,1120,1121,1122,1123,1124,1125,1126,1127,1128,1129,1231,1232,1233,1234,1235,1236,1237,1238,1239,1240,1241,1242,1243,1244,1245,1246,1247,1248,1249,1250,1251,1252,1253,1254,1256,1257,1258,1259,1260,1261,1262,1263,1264,1579,1580,1581,1582,1588,1592,1604,1606 };
    public static bool IsAllowedItem(int id)=>AllowedItems.Contains(id);
    public static SwordShieldGameplayResult Generate(IReadOnlyDictionary<string,byte[]> source,byte[] personal,bool shield,SwordShieldGameplayOptions options,IReadOnlyList<int>? starters=null)
    {
        SwordShieldBattlePolicy.Validate(options);var given=source;
        if(options.TeamVariants is {} variants)source=SwordShieldTeams.With(source,variants,options.TrainerScope);
        var personalTable=new SwordShieldPersonalTable(personal);
        var pool=personalTable.Entries().Where(e=>e.Form==0&&e.Species>0).OrderBy(e=>e.Species).ToArray();
        if(pool.Length==0)throw new InvalidDataException("No hay especies base presentes.");
        // 3DS species sources (generations, game and event legends), when chosen.
        if(options.SpeciesFilter is {} filter){pool=pool.Where(e=>filter.Allows(e.Species)).ToArray();if(pool.Length==0)throw new InvalidDataException("El filtro de generaciones y legendarios no deja especies.");}
        var files=new Dictionary<string,byte[]>(StringComparer.Ordinal);var changes=new List<SwordShieldGameplayChange>();var warnings=new List<string>();int slots=0,skipped=0;
        byte[] Get(string path)=>source.TryGetValue(path,out var data)?data:throw new FileNotFoundException("Falta el recurso de esta sección: "+path);
        int PickSpecies(int before,string key,int level,int type=-1,HashSet<int>? missing=null)
        {
            var original=before>0?personalTable.Read(before):pool[0];var candidates=pool;
            if(options.ProgressiveBst)
            {
                var range=options.BstRanges.Single(r=>level>=r.MinLevel&&level<=r.MaxLevel);
                if(!range.FullRandom)candidates=pool.Where(e=>e.BST>=range.MinBst&&e.BST<=range.MaxBst).ToArray();
                if(candidates.Length==0)throw new InvalidDataException($"Sin especies presentes para nivel {level}, BST {range.MinBst}–{range.MaxBst}.");
            }
            else if(options.SimilarBst && before>0)
            {
                int distance=pool.Min(e=>Math.Abs(e.BST-original.BST));int tolerance=Math.Max(distance,Math.Max(1,original.BST/5));
                candidates=pool.Where(e=>Math.Abs(e.BST-original.BST)<=tolerance).ToArray();
            }
            if(type>=0){var typed=candidates.Where(e=>e.Values[(int)SwordShieldField.Type1]==type||e.Values[(int)SwordShieldField.Type2]==type).ToArray();if(typed.Length>0)candidates=typed;}
            // Species still missing come first; when none has this strength or type, the closest in strength.
            if(missing is not null)
            {
                if(missing.Count==0)missing.UnionWith(pool.Select(e=>e.Species));
                var left=candidates.Where(e=>missing.Contains(e.Species)).ToArray();
                if(left.Length==0){double middle=candidates.Average(e=>e.BST),closest=pool.Where(e=>missing.Contains(e.Species)).Min(e=>Math.Abs(e.BST-middle));left=pool.Where(e=>missing.Contains(e.Species)&&Math.Abs(e.BST-middle)<=closest).ToArray();}
                int one=left[Pick(options.Seed,key,left.Length)].Species;missing.Remove(one);return one;
            }
            return candidates[Pick(options.Seed,key,candidates.Length)].Species;
        }
        var presentForms=personalTable.Entries().GroupBy(e=>(e.Species,e.Form)).ToDictionary(g=>g.Key,g=>g.First());
        // The form of a replacement; Progressive BST also bounds the form, as the 3DS «BST progresivo también en la forma».
        int PickForm(int species,string key,int level)
        {
            Func<SwordShieldPersonalEntry,bool>? fits=null;
            if(options.ProgressiveBst){var range=options.BstRanges.Single(r=>level>=r.MinLevel&&level<=r.MaxLevel);if(!range.FullRandom)fits=e=>e.BST>=range.MinBst&&e.BST<=range.MaxBst;}
            return SwordShieldForms.Pick(species,presentForms,options.Forms,n=>Pick(options.Seed,key+"/form",n),fits);
        }
        void Change(string path,string location,string field,int before,int after){if(before!=after)changes.Add(new(path,location,field,before,after));}
        if(options.Trainers)
        {
            var trainerContext=options.TrainerRules.NeedsMoves||options.TrainerRules.SmartItems?SwordShieldBattlePolicy.Prepare(personal,source,options.TrainerRules):null;
            var paths=source.Keys.Where(p=>p.StartsWith("bin/trainer/trainer_poke/",StringComparison.Ordinal)&&p.EndsWith(".bin",StringComparison.Ordinal)&&!(SwordShieldTeams.IsExtra(p)&&source[p].Length==0)).OrderBy(p=>p,StringComparer.Ordinal).ToArray();
            if(paths.Length==0)throw new InvalidDataException("No se encontraron equipos de entrenadores.");
            int firstGymLevel=options.TrainerRules.DoubleBattleChance>0?FirstGymLevel(Get):0;
            // Story chronology: original aces of every trainer; used only when the bosses are the ones it was built from.
            var originalAces=paths.ToDictionary(p=>int.Parse(Path.GetFileNameWithoutExtension(p).Split('_').Last()),p=>{var d=Get(p);return Enumerable.Range(0,d.Length/32).Select(s=>(int)BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(s*32+10))).DefaultIfEmpty(0).Max();});
            int? OriginalAce(int trainer)=>originalAces.TryGetValue(trainer,out int a)&&a>0?a:null;
            var story=options.TrainerRules.StoryScaling?pk3DS.Core.Randomizers.TrainerStoryProfile.Load("SWSH",options.TrainerRules.StoryVersion):null;
            if(story is not null&&!story.Matches(OriginalAce))story=null;
            var extras=options.TrainerExtras;
            var entryMap=personalTable.Entries().GroupBy(e=>(e.Species,e.Form)).ToDictionary(g=>g.Key,g=>g.First());
            var evolutionMap=extras is {NeedsEvolutions:true}?SwordShieldTrainerRules.EvolutionMap(SwordShieldDataEditor.Read(SwordShieldDataSection.Evolutions,source,personal)):null;
            var stages=extras is {NeedsStages:true}?new SwordShieldStages(SwordShieldDataEditor.Read(SwordShieldDataSection.Evolutions,source,personal),personalTable,options.Seed):null;
            int[] damaging=extras is {NeedsMoves:true}?SwordShieldDataEditor.Read(SwordShieldDataSection.Moves,source,personal).GroupBy(c=>c.Entry).Where(g=>g.Key is not (SwordShieldTrainerRules.DragonRage or SwordShieldTrainerRules.SonicBoom)&&g.First(c=>c.Field=="Categoría").Value!=0&&g.First(c=>c.Field=="Potencia").Value>0).Select(g=>g.Key).Intersect(SwordShieldDataEditor.UsableMoves(source)).OrderBy(m=>m).ToArray():Array.Empty<int>();
            int[] heldItems=AllowedItems.Where(i=>i>16).OrderBy(i=>i).ToArray();
            int[] classPool=extras is {RandomClass:true}?SwordShieldTrainerRules.ClassPool(paths.Select(p=>(int)BinaryPrimitives.ReadUInt16LittleEndian(Get(p.Replace("/trainer_poke/","/trainer_data/",StringComparison.Ordinal).Replace("trainer_poke_","trainer_data_",StringComparison.Ordinal)))),extras.IgnoreSpecialClasses):Array.Empty<int>();
            var powerFilter=options.MovePower is {} power?new pk3DS.Core.Randomizers.TrainerMovePowerFilter(power.Ranges,SwordShieldMovePower.MoveData(source)){GuaranteeOffensive=power.GuaranteeOffensive}:null;
            if(powerFilter is not null&&!source.Keys.Any(k=>k.StartsWith("bin/pml/waza/",StringComparison.Ordinal)))throw new InvalidDataException("Progressive Move Power necesita los datos de movimientos.");
            bool speciesMoves=options.RandomizeTrainerSpecies&&options.TrainerRules.SpeciesMoves;
            byte[]? learnTable=powerFilter is null&&!speciesMoves?null:Get(SwordShieldDataEditor.LearnPath);
            var usableMoves=speciesMoves?SwordShieldDataEditor.UsableMoves(source).ToHashSet():null;
            int? ConfiguredCap(IReadOnlyList<int> milestones)=>milestones.Select(m=>options.TrainerRules.Levels.FirstOrDefault(l=>l.TrainerId==m)?.Level).Where(l=>l is not null).Min();
            if(options.TrainerRules.ShuffleNames is {} renamed)
            {
                string[] banks=[..source.Keys.Where(IsNameBank).Order(StringComparer.Ordinal)];if(banks.Length==0)throw new InvalidDataException("No se encontraron los nombres de los entrenadores.");
                var plan=NameShuffle.Plan([..banks.Select(Get)],renamed.Where(id=>options.TrainerScope?.Contains(id)!=false),options.Seed);
                foreach(string bank in banks){var made=NameShuffle.Rearrange(Get(bank),plan);if(!made.AsSpan().SequenceEqual(Get(bank)))files.Add(bank,made);}
                foreach(var (id,from) in plan.OrderBy(p=>p.Key))Change(banks[0],"Entrenador #"+id,"Nombre",id,from);
            }
            pk3DS.Core.Randomizers.TrainerTeamRules? team=null;
            if(options.RandomizeTrainerSpecies&&extras?.Team is {Active:true} teamOptions)
            {
                var local=teamOptions.LocalSpecies?SwordShieldWorldData.Read(source,false,shield).Where(c=>c.Field=="Especie").Select(c=>c.Value).ToHashSet():[];int draws=0;
                var speciesOf=personalTable.Entries().GroupBy(e=>e.Index).ToDictionary(g=>g.Key,g=>g.First().Species);
                team=new(teamOptions,"SWSH",s=>entryMap.TryGetValue((s,0),out var e)?(e.Values[(int)SwordShieldField.Type1],e.Values[(int)SwordShieldField.Type2]):(-1,-1),local,starters??[],
                    evolutionMap!.Where(e=>speciesOf.GetValueOrDefault(e.Key)>0).SelectMany(e=>e.Value.Where(t=>entryMap.ContainsKey((t.Species,0))).Select(t=>(speciesOf[e.Key],t.Species))),n=>Pick(options.Seed,"team/"+draws++,n));
            }
            var minimum=options.TrainerRules.NeedsMinimum?SwordShieldMovePower.MoveData(source):null;
            var minimumMoves=minimum is null?null:SwordShieldDataEditor.UsableMoves(source).Where(m=>!options.TrainerRules.BannedMoves.Contains(m)&&m!=165).ToHashSet();
            if(minimum is not null)learnTable??=Get(SwordShieldDataEditor.LearnPath);
            foreach(string path in paths)
            {
                int file=int.Parse(Path.GetFileNameWithoutExtension(path).Split('_').Last()),id=SwordShieldTeams.Owner(file);if(options.TrainerScope is not null&&!options.TrainerScope.Contains(id)&&!options.TrainerScope.Contains(file))continue;
                var data=Get(path);var header=Get(path.Replace("/trainer_poke/","/trainer_data/",StringComparison.Ordinal).Replace("trainer_poke_","trainer_data_",StringComparison.Ordinal));
                if(header.Length!=20||data.Length%32!=0||header[3]>6)throw new InvalidDataException("Equipo de entrenador inválido: "+path);
                string headerPath=path.Replace("/trainer_poke/","/trainer_data/",StringComparison.Ordinal).Replace("trainer_poke_","trainer_data_",StringComparison.Ordinal);
                byte[] EditHeader(){if(!files.TryGetValue(headerPath,out var edited)){edited=(byte[])header.Clone();files[headerPath]=edited;}return edited;}
                int count=header[3];if(count==0)continue;
                if(data.Length!=count*32)throw new InvalidDataException("El tamaño del equipo no coincide con trainer_data: "+path);
                // Mandatory early Hop variants can start with only the player starter; their scripts do not guard double battles.
                // Doubles start after the first gym: teams no stronger than the first leader stay single, as the player may still have one Pokémon.
                if(id==file&&id is not (>=4 and <=9)&&options.TrainerRules.DoubleBattleChance>0&&options.TrainerRules.DoubleScope?.Contains(id)!=false&&header[2]==0&&count>=2&&TeamLevel(data,count)>firstGymLevel&&Pick(options.Seed,path+"/double-battle",100)<options.TrainerRules.DoubleBattleChance)
                {
                    EditHeader()[2]=1;Change(headerPath,"Entrenador #"+id,"Combate doble",0,1);
                }
                var originalTeam=data;int theme=extras is {TypeTheme:true}?Pick(options.Seed,path+"/theme",18):-1;
                // «6 Pokémon para entrenadores importantes» (3 in multi battles): new members at the team's average level, without moves (the game uses level-up moves).
                bool six=extras is {SixPokemon:true}&&SwordShieldTrainerRules.Important.Contains(id)||options.TrainerRules.Levels.Any(l=>l.Six&&(l.TrainerId==id||l.TrainerId==149&&id is 189 or 190));
                int target=Math.Min(SwordShieldTrainerRules.TeamTarget(id),six?6:count+(options.TrainerRules.Growth?.FirstOrDefault(g=>g.Trainers.Contains(id))?.Extra??0));
                if(count<target)
                {
                    var grown=new byte[target*32];data.CopyTo(grown,0);
                    int average=(int)Math.Round(Enumerable.Range(0,count).Average(s=>BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(s*32+10))));int last=BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan((count-1)*32+12));
                    for(int s=count;s<target;s++)
                    {
                        var span=grown.AsSpan(s*32,32);data.AsSpan((count-1)*32,32).CopyTo(span);span[9]=0;for(int m=0;m<4;m++)BinaryPrimitives.WriteUInt16LittleEndian(span[(0x12+m*2)..],0);
                        BinaryPrimitives.WriteUInt16LittleEndian(span[0x0A..],(ushort)average);BinaryPrimitives.WriteUInt16LittleEndian(span[0x0C..],(ushort)PickSpecies(last,path+"/extra/"+s,average,theme));BinaryPrimitives.WriteUInt16LittleEndian(span[0x0E..],0);
                    }
                    data=grown;EditHeader()[3]=(byte)target;Change(headerPath,"Entrenador #"+id,"Pokémon del equipo",count,target);count=target;
                }
                var output=(byte[])data.Clone();
                int teamId=id;
                // Trainers without an exact level move along the chronology, keeping the level differences inside the team.
                int? storyShift=story is not null&&!options.TrainerRules.Levels.Any(l=>l.TrainerId==teamId||l.TrainerId==149&&teamId is 189 or 190)
                    &&story.Target(teamId,ConfiguredCap,OriginalAce,options.TrainerRules.StoryGap) is int storyTarget&&OriginalAce(teamId) is int teamAce?storyTarget-teamAce:null;
                for(int i=0;i<count;i++)
                {
                    int at=i*32,before=BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at+12)),form=BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at+14)),level=BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at+10));
                    if(before<1||before>898||level<1||level>100)throw new InvalidDataException("Especie o nivel de entrenador inválido.");
                    int trainerId=id;
                    level=storyShift is int shift?Math.Clamp(level+shift,1,100):SwordShieldBattlePolicy.TrainerLevel(trainerId,level,options.TrainerRules);
                    BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(at+10),(ushort)level);
                    int after=options.RandomizeTrainerSpecies?PickSpecies(before,path+"/"+i,level,theme):before;slots++;string location=$"Equipo {Path.GetFileNameWithoutExtension(path)} · Pokémon {i+1} · nivel {level}";
                    int newForm=options.RandomizeTrainerSpecies?PickForm(after,path+"/"+i,level):form;
                    BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(at+12),(ushort)after);BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(at+14),(ushort)newForm);
                    Change(path,location,"Especie",before,after);Change(path,location,"Forma",form,newForm);
                    Change(path,location,"Nivel",BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at+10)),level);
                    if(options.RandomizeTrainerSpecies&&(before!=after||form!=0)){Change(path,location,"Gigantamax",data[at+9],0);output[at+9]=0;}
                    if(extras is {ForceFullyEvolved:true}&&evolutionMap is not null&&level>=extras.EvolveLevel)
                    {
                        int species=BinaryPrimitives.ReadUInt16LittleEndian(output.AsSpan(at+12)),current=BinaryPrimitives.ReadUInt16LittleEndian(output.AsSpan(at+14));int slot=i;
                        var evolved=SwordShieldTrainerRules.Evolve(species,current,entryMap,evolutionMap,n=>Pick(options.Seed,path+"/"+slot+"/evolve",n));
                        if(evolved!=(species,current)){BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(at+12),(ushort)evolved.Species);BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(at+14),(ushort)evolved.Form);Change(path,location,"Especie",before,evolved.Species);Change(path,location,"Forma",form,evolved.Form);if(output[at+9]!=0){Change(path,location,"Gigantamax",data[at+9],0);output[at+9]=0;}}
                    }
                }
                if(stages is not null)
                    for(int i=0;i<count;i++)
                    {
                        var mon=output.AsSpan(i*32,32);int species=BinaryPrimitives.ReadUInt16LittleEndian(mon[0x0C..]),form=BinaryPrimitives.ReadUInt16LittleEndian(mon[0x0E..]),level=BinaryPrimitives.ReadUInt16LittleEndian(mon[0x0A..]);
                        var staged=(Species:species,Form:form);
                        if(extras!.NoEarlyEvolutions&&!(extras.ForceFullyEvolved&&level>=extras.EvolveLevel))staged=stages.NotBefore(staged.Species,staged.Form,level);
                        if(extras.MiddleLevel>0&&level>=extras.MiddleLevel)staged=stages.Middle(staged.Species,staged.Form);
                        if(staged==(species,form))continue;
                        string where=$"Equipo {Path.GetFileNameWithoutExtension(path)} · Pokémon {i+1} · nivel {level}";Change(path,where,"Especie",species,staged.Species);Change(path,where,"Forma",form,staged.Form);Change(path,where,"Gigantamax",mon[9],0);
                        BinaryPrimitives.WriteUInt16LittleEndian(mon[0x0C..],(ushort)staged.Species);BinaryPrimitives.WriteUInt16LittleEndian(mon[0x0E..],(ushort)staged.Form);mon[9]=0;
                    }
                if(team is not null)
                {
                    team.Start(id);
                    for(int i=0;i<count;i++)
                    {
                        var mon=output.AsMemory(i*32,32);int U(int at)=>BinaryPrimitives.ReadUInt16LittleEndian(mon.Span[at..]);int species=U(0x0C),form=U(0x0E),level=U(0x0A),slot=i,again=0;
                        bool final=extras!.ForceFullyEvolved&&level>=extras.EvolveLevel;var forms=new Dictionary<int,int>{[species]=form};
                        int Staged(int s,int f)
                        {
                            var made=(Species:s,Form:f);
                            if(final&&evolutionMap is not null)made=SwordShieldTrainerRules.Evolve(s,f,entryMap,evolutionMap,n=>Pick(options.Seed,path+"/"+slot+"/evolve/"+again,n));
                            if(stages is not null){if(extras.NoEarlyEvolutions&&!final)made=stages.NotBefore(made.Species,made.Form,level);if(extras.MiddleLevel>0&&level>=extras.MiddleLevel)made=stages.Middle(made.Species,made.Form);}
                            forms[made.Species]=made.Form;return made.Species;
                        }
                        int Again(){again++;int s=PickSpecies(species,path+"/"+slot+"/again/"+again,level,theme);return Staged(s,PickForm(s,path+"/"+slot+"/again/"+again,level));}
                        int chosen=team.Starter(id,i,count,final) is int starter?Staged(starter,0):team.Fit(species,theme,Again,()=>pool.Select(e=>e.Species).ToArray(),s=>entryMap.TryGetValue((s,0),out var e)?e.BST:0);
                        if(chosen==species)continue;
                        int newForm=forms.TryGetValue(chosen,out int known)?known:PickForm(chosen,path+"/"+slot+"/team",level);string where=$"Equipo {Path.GetFileNameWithoutExtension(path)} · Pokémon {i+1} · nivel {level}";
                        Change(path,where,"Especie",species,chosen);Change(path,where,"Forma",form,newForm);Change(path,where,"Gigantamax",mon.Span[9],0);
                        BinaryPrimitives.WriteUInt16LittleEndian(mon.Span[0x0C..],(ushort)chosen);BinaryPrimitives.WriteUInt16LittleEndian(mon.Span[0x0E..],(ushort)newForm);mon.Span[9]=0;
                    }
                }
                if(speciesMoves)SwordShieldBattlePolicy.ApplySpeciesMoves(output,data,teamId,(species,form)=>entryMap.TryGetValue((species,form),out var e)?e.Index:entryMap.TryGetValue((species,0),out var b)?b.Index:null,
                    learnTable!,usableMoves!,options.TrainerRules,(field,slot,before,after)=>Change(path,$"Equipo {Path.GetFileNameWithoutExtension(path)} · Pokémon {slot+1}",field,before,after));
                SwordShieldBattlePolicy.ApplyTrainer(output,data,path,trainerContext,options,(field,slot,before,after)=>Change(path,$"Equipo {Path.GetFileNameWithoutExtension(path)} · Pokémon {slot+1}",field,before,after),warnings.Add);
                if(extras is not null)
                {
                    for(int i=0;i<count;i++)
                    {
                        var mon=output.AsSpan(i*32,32);string where=$"Equipo {Path.GetFileNameWithoutExtension(path)} · Pokémon {i+1}";uint ivBefore=BinaryPrimitives.ReadUInt32LittleEndian(mon[0x1C..]);int abilityBefore=(mon[0]>>4)&3,itemBefore=BinaryPrimitives.ReadUInt16LittleEndian(mon[0x10..]),gmaxBefore=mon[0x09];
                        SwordShieldTrainerRules.Stats(mon,extras,options.TrainerRules.SmartItems,(k,n)=>Pick(options.Seed,k,n),path+"/"+i,heldItems);
                        uint ivAfter=BinaryPrimitives.ReadUInt32LittleEndian(mon[0x1C..]);if((ivBefore&0x3FFFFFFF)!=(ivAfter&0x3FFFFFFF))Change(path,where,"IV",(int)(ivBefore&0x3FFFFFFF),(int)(ivAfter&0x3FFFFFFF));
                        Change(path,where,"Shiny",(int)(ivBefore>>30&1),(int)(ivAfter>>30&1));Change(path,where,"Habilidad",abilityBefore,(mon[0]>>4)&3);Change(path,where,"Objeto",itemBefore,BinaryPrimitives.ReadUInt16LittleEndian(mon[0x10..]));Change(path,where,"Gigantamax",gmaxBefore,mon[0x09]);Change(path,where,"Dinamax",(int)(ivBefore>>31),(int)(ivAfter>>31));
                        if(extras.NoFixedDamage&&damaging.Length>0)for(int m=0;m<4;m++){int move=BinaryPrimitives.ReadUInt16LittleEndian(mon[(0x12+m*2)..]);if(move is not (SwordShieldTrainerRules.DragonRage or SwordShieldTrainerRules.SonicBoom))continue;int replacement=damaging[Pick(options.Seed,path+"/"+i+"/fixed/"+m,damaging.Length)];BinaryPrimitives.WriteUInt16LittleEndian(mon[(0x12+m*2)..],(ushort)replacement);Change(path,where,"Movimiento "+(m+1),move,replacement);}
                    }
                    uint ai=BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(0x0C));
                    if(extras.MaxAI&&(ai|SwordShieldTrainerRules.MaxAiFlags)!=ai){BinaryPrimitives.WriteUInt32LittleEndian(EditHeader().AsSpan(0x0C),ai|SwordShieldTrainerRules.MaxAiFlags);Change(headerPath,"Entrenador #"+id,"IA",(int)ai,(int)(ai|SwordShieldTrainerRules.MaxAiFlags));}
                    int trainerClass=BinaryPrimitives.ReadUInt16LittleEndian(header);
                    if(extras.RandomClass&&id==file&&classPool.Length>0&&!SwordShieldTrainerRules.BlacklistedClasses.Contains(trainerClass)&&!(extras.IgnoreSpecialClasses&&SwordShieldTrainerRules.SpecialClasses.Contains(trainerClass)))
                    {int chosen=classPool[Pick(options.Seed,path+"/class",classPool.Length)];if(chosen!=trainerClass){BinaryPrimitives.WriteUInt16LittleEndian(EditHeader(),(ushort)chosen);Change(headerPath,"Entrenador #"+id,"Clase",trainerClass,chosen);}}
                }
                if(minimum is not null&&options.TrainerRules.MinimumScope?.Contains(id)!=false)
                    for(int i=0;i<count;i++)
                    {
                        var mon=output.AsMemory(i*32,32);int U(int at)=>BinaryPrimitives.ReadUInt16LittleEndian(mon.Span[at..]);int level=U(0x0A);string where=$"Equipo {Path.GetFileNameWithoutExtension(path)} · Pokémon {i+1}";
                        if(!entryMap.TryGetValue((U(0x0C),U(0x0E)),out var entry)&&!entryMap.TryGetValue((U(0x0C),0),out entry))continue;
                        var learned=SwordShieldMovePower.LearnedUpTo(learnTable!,entry.Index,level).Where(minimumMoves!.Contains).ToList();var before=Enumerable.Range(0,4).Select(m=>U(0x12+m*2)).ToArray();
                        var current=before.All(m=>m==0)?SwordShieldMovePower.Natural([..learned]):before;
                        var known=options.TrainerRules.IncludeMachines?learned.Concat(SwordShieldMachines.Compatible(personal,entry.Index,SwordShieldMoveLists.Of(source)).Where(minimumMoves!.Contains)).ToArray():[..learned];int slot=i;
                        bool Attack(int m)=>m>0&&m<minimum.Count&&minimum[m].Category!=0&&minimum[m].Power>1;
                        var after=SwordShieldMinimumMoves.Apply(current,known,minimumMoves!,level,options.TrainerRules.MinAttacks,options.TrainerRules.MinStab,m=>Attack(m)?minimum[m].Power:0,
                            m=>minimum[m].Type==entry.Values[(int)SwordShieldField.Type1]||minimum[m].Type==entry.Values[(int)SwordShieldField.Type2],m=>powerFilter is null||powerFilter.For(level)(m),(k,n)=>Pick(options.Seed,path+"/"+slot+"/minimum/"+k,n));
                        if(after.SequenceEqual(current))continue;
                        for(int m=0;m<4;m++){Change(path,where,"Movimiento "+(m+1),before[m],after[m]);BinaryPrimitives.WriteUInt16LittleEndian(mon.Span[(0x12+m*2)..],(ushort)after[m]);}
                    }
                if(powerFilter is not null)
                {
                    for(int i=0;i<count;i++)
                    {
                        var mon=output.AsSpan(i*32,32);int species=BinaryPrimitives.ReadUInt16LittleEndian(mon[0x0C..]),monForm=BinaryPrimitives.ReadUInt16LittleEndian(mon[0x0E..]),level=BinaryPrimitives.ReadUInt16LittleEndian(mon[0x0A..]);
                        string where=$"Equipo {Path.GetFileNameWithoutExtension(path)} · Pokémon {i+1}";
                        int entry=entryMap.TryGetValue((species,monForm),out var e)?e.Index:entryMap.TryGetValue((species,0),out var b)?b.Index:species;
                        var learned=SwordShieldMovePower.LearnedUpTo(learnTable!,entry,level);
                        var before=new int[4];for(int m=0;m<4;m++)before[m]=BinaryPrimitives.ReadUInt16LittleEndian(mon[(0x12+m*2)..]);
                        // Without moves the game uses the last four learned: the filter works on those, so the table also holds for them.
                        var current=before.All(m=>m==0)?SwordShieldMovePower.Natural(learned):before;
                        int slot=i;var after=powerFilter.Finalize(current,level,learned.Concat(current),1,null,where,c=>c[Pick(options.Seed,path+"/"+slot+"/emergency",c.Count)]);
                        if(after.SequenceEqual(current))continue;
                        for(int m=0;m<4;m++){Change(path,where,"Movimiento "+(m+1),before[m],after[m]);BinaryPrimitives.WriteUInt16LittleEndian(mon[(0x12+m*2)..],(ushort)after[m]);}
                    }
                }
                if(files.TryGetValue(headerPath,out var finalHeader)&&finalHeader.AsSpan().SequenceEqual(header))files.Remove(headerPath);
                if(!output.AsSpan().SequenceEqual(originalTeam))files.Add(path,output);
            }
            SwordShieldTeams.Finish(given,source,files);
            if(powerFilter is not null){powerFilter.ThrowIfBlocked();foreach(string line in powerFilter.Diagnostics.Details.Take(20))warnings.Add("Progressive Move Power: "+line);}
        }
        if(options.VisibleEncounters||options.HiddenEncounters||options.Raids is not null||options.RaidRewards is not null||options.WildLevelPercent is not (null or 100))
        {
            byte[] archive=Get(EncountersPath);var pack=new SwitchGfPack(archive);var members=new Dictionary<int,byte[]>();
            if(options.WildLevelPercent is int percent&&percent!=100)
            {
                if(percent is <1 or >1000)throw new InvalidDataException("Porcentaje de nivel de salvajes fuera de rango.");
                foreach(bool visible in new[]{true,false})
                {
                    string member=(visible?"encount_symbol_":"encount_")+(shield?"t":"k")+".bin";int index=pack.Find(member);
                    if(index<0)throw new InvalidDataException("No se encontró "+member);
                    var fb=new SwitchFlatBuffer(pack.Read(index));int zoneIndex=0;var seen=new HashSet<int>();
                    foreach(int zone in fb.Tables(fb.Root,1,true))
                    {
                        int weather=0;foreach(int sub in fb.Tables(zone,1,true))
                        {
                            if(options.WorldScope is null||options.WorldScope.Contains($"{member}/{zoneIndex}/{weather}"))
                                foreach(var (field,name) in new[]{(0,"Nivel mínimo"),(1,"Nivel máximo")})
                                {
                                    int at=fb.Field(sub,field,1);if(at<0||!seen.Add(at)||fb.Data[at]==0)continue;
                                    int before=fb.Data[at],after=Math.Clamp((int)Math.Round(before*percent/100.0,MidpointRounding.AwayFromZero),1,100);
                                    if(after==before)continue;Change(EncountersPath,$"{member} · zona {zoneIndex} · clima {weather}",name,before,after);fb.Data[at]=(byte)after;
                                }
                            weather++;
                        }
                        zoneIndex++;
                    }
                    members[index]=fb.Data;
                }
            }
            var wildStages=options.NoEarlyWildEvolutions?new SwordShieldStages(SwordShieldDataEditor.Read(SwordShieldDataSection.Evolutions,source,personal),personalTable,options.Seed):null;
            var known=new Dictionary<string,(int Species,int Form)>(StringComparer.Ordinal);
            var missing=options.WildCatchEmAll?new HashSet<int>():null;
            // The first slot of a zone decides: another level would give another species with Progressive BST.
            (int Species,int Form) Wild(int before,string slot,string zone,int level,int highest)
            {
                string key=options.WildArea==0||before==0?slot:options.WildArea==3?$"wild/{before}":$"zone/{zone}/{before}";
                int theme=options.WildTypeThemes&&options.WildArea!=3?Pick(options.Seed,"wildtheme/"+zone,18):-1;
                if(!known.TryGetValue(key,out var chosen)){int species=PickSpecies(before,key,level,theme,missing);known[key]=chosen=(species,PickForm(species,key,level));}
                return wildStages is null?chosen:wildStages.NotBefore(chosen.Species,chosen.Form,Math.Max(level,highest));
            }
            foreach(bool visible in new[]{true,false})
            {
                if(visible?!options.VisibleEncounters:!options.HiddenEncounters)continue;
                string member=(visible?"encount_symbol_":"encount_")+(shield?"t":"k")+".bin";int index=pack.Find(member);
                if(index<0)throw new InvalidDataException("No se encontró "+member);
                var memberData=members.TryGetValue(index,out var scaled)?scaled:pack.Read(index);var fb=new SwitchFlatBuffer(options.FillEmptyEncounters?SwordShieldEncounterExpansion.Materialize(memberData,member,options.WorldScope):memberData);var visited=new HashSet<int>();int zoneIndex=0;
                foreach(int zone in fb.Tables(fb.Root,1,true))
                {
                    int idAt=fb.Field(zone,0,8);string zoneKey=idAt<0?member+"/"+zoneIndex:fb.U64(idAt).ToString("X16");
                    int weather=0;foreach(int sub in fb.Tables(zone,1,true))
                    {
                        if(options.WorldScope is not null&&!options.WorldScope.Contains($"{member}/{zoneIndex}/{weather}")){weather++;continue;}
                        int slot=0;bool filled=false;var encounterRows=fb.Tables(sub,2,true).ToArray();foreach(int entry in encounterRows)
                        {
                            int at=fb.Field(entry,1);if(at>=0&&!visited.Add(at)){slot++;continue;}if(at<0){slot++;continue;}int before=fb.I32(at);if(before==0&&!options.FillEmptyEncounters){slot++;continue;}if(before==0&&(fb.Field(entry,0,1)<0||fb.Field(sub,0,1)<0||fb.Field(sub,1,1)<0)){slot++;continue;}
                            if(before<0||before>898)throw new InvalidDataException("Especie de encuentro fuera de rango.");
                            int minAt=fb.Field(sub,0,1),maxAt=fb.Field(sub,1,1);
                            if(before==0){filled=true;if(fb.Data[minAt]==0&&fb.Data[maxAt]==0){Change(EncountersPath,$"{member} · zona {zoneIndex} · clima {weather}","Nivel mínimo",0,options.EmptyMinLevel);Change(EncountersPath,$"{member} · zona {zoneIndex} · clima {weather}","Nivel máximo",0,options.EmptyMaxLevel);fb.Data[minAt]=(byte)options.EmptyMinLevel;fb.Data[maxAt]=(byte)options.EmptyMaxLevel;}}
                            int level=minAt<0?1:fb.Data[minAt];
                            if(options.ProgressiveBst&&(level<1||level>100||(maxAt>=0&&(fb.Data[maxAt]<level||fb.Data[maxAt]>100))))throw new InvalidDataException("Niveles de encuentro incompatibles con Progressive BST.");
                            var made=Wild(before,$"{member}/{zoneIndex}/{weather}/{slot}",zoneKey,level,maxAt<0?level:fb.Data[maxAt]);int after=made.Species;slots++;
                            string location=$"{member} · zona {zoneIndex} · clima {weather} · ranura {slot}";
                            Change(EncountersPath,location,"Especie",before,after);BinaryPrimitives.WriteInt32LittleEndian(fb.Data.AsSpan(at),after);
                            int formAt=fb.Field(entry,2,1);if(formAt>=0){int newForm=made.Form;Change(EncountersPath,location,"Forma",fb.Data[formAt],newForm);fb.Data[formAt]=(byte)newForm;}slot++;
                        }
                        if(filled)
                        {
                            var active=encounterRows.Where(e=>fb.Field(e,1,4)>=0&&fb.I32(fb.Field(e,1,4))>0&&fb.Field(e,0,1)>=0).ToArray();
                            if(active.Length>100)throw new InvalidDataException("Demasiadas ranuras para repartir probabilidades.");
                            for(int n=0;n<active.Length;n++){int probability=fb.Field(active[n],0,1),value=100/active.Length+(n<100%active.Length?1:0);Change(EncountersPath,$"{member} · zona {zoneIndex} · clima {weather} · ranura {n}","Probabilidad",fb.Data[probability],value);fb.Data[probability]=(byte)value;}
                        }
                        weather++;
                    }
                    zoneIndex++;
                }
                members[index]=fb.Data;
            }
            if(options.Raids is {} raids)
            {
                int nest=pack.Find(SwordShieldRaidOptions.Member);if(nest<0)throw new InvalidDataException("No se encontró "+SwordShieldRaidOptions.Member);
                var fb=new SwitchFlatBuffer(pack.Read(nest));var raidPool=pool.Where(e=>raids.Legends||!SwordShieldEvolutions.IsLegend(e.Species)&&!SwordShieldEvolutions.IsMythical(e.Species)).ToArray();
                if(raidPool.Length==0)throw new InvalidDataException("El filtro no deja especies para las incursiones.");
                int table=0;
                foreach(int nestTable in fb.Tables(fb.Root,0,true))
                {
                    int entryIndex=0;
                    foreach(int entry in fb.Tables(nestTable,2,true))
                    {
                        int at=fb.Field(entry,1);string location=$"Incursión {table} · Pokémon {entryIndex}",key=$"raid/{table}/{entryIndex}";entryIndex++;
                        if(at<0)continue;int before=fb.I32(at);if(before<=0||before>898)continue;
                        var candidates=raidPool;
                        if(raids.SimilarBst){var original=personalTable.Read(before);int distance=raidPool.Min(e=>Math.Abs(e.BST-original.BST));int tolerance=Math.Max(distance,Math.Max(1,original.BST/5));candidates=raidPool.Where(e=>Math.Abs(e.BST-original.BST)<=tolerance).ToArray();}
                        int after=candidates[Pick(options.Seed,key,candidates.Length)].Species;
                        Change(EncountersPath,location,"Especie",before,after);BinaryPrimitives.WriteInt32LittleEndian(fb.Data.AsSpan(at),after);
                        int formAt=fb.Field(entry,2);if(formAt>=0){int newForm=SwordShieldForms.Pick(after,presentForms,options.Forms,n=>Pick(options.Seed,key+"/form",n));Change(EncountersPath,location,"Forma",fb.I32(formAt),newForm);BinaryPrimitives.WriteInt32LittleEndian(fb.Data.AsSpan(formAt),newForm);}
                        // pkNX: «A4» (ability 1, 2 or hidden), random gender, never Gigantamax for a species that may lack it.
                        int abilityAt=fb.Field(entry,4,1);if(abilityAt>=0){Change(EncountersPath,location,"Habilidad",fb.Data[abilityAt],4);fb.Data[abilityAt]=4;}
                        int gmaxAt=fb.Field(entry,5,1);if(gmaxAt>=0){Change(EncountersPath,location,"Gigantamax",fb.Data[gmaxAt],0);fb.Data[gmaxAt]=0;}
                        int genderAt=fb.Field(entry,9,1);if(genderAt>=0){Change(EncountersPath,location,"Género",fb.Data[genderAt],0);fb.Data[genderAt]=0;}
                        slots++;
                    }
                    table++;
                }
                members[nest]=fb.Data;
            }
            if(options.RaidRewards is {} rewards&&(rewards.Randomize||rewards.NoExpCandies))
            {
                int[] trs=Enumerable.Range(SwordShieldRaidRewardOptions.FirstTr,SwordShieldRaidRewardOptions.LastTr-SwordShieldRaidRewardOptions.FirstTr+1).ToArray();
                int[] others=AllowedItems.Where(i=>!SwordShieldRaidRewardOptions.IsTr(i)&&!(rewards.NoExpCandies&&SwordShieldRaidRewardOptions.IsExpCandy(i))).OrderBy(i=>i).ToArray();
                foreach(string member in SwordShieldRaidRewardOptions.Members)
                {
                    int index=pack.Find(member);if(index<0)throw new InvalidDataException("No se encontró "+member);
                    var fb=new SwitchFlatBuffer(pack.Read(index));int table=0;
                    foreach(int rewardTable in fb.Tables(fb.Root,0,true))
                    {
                        int entryIndex=0;
                        foreach(int entry in fb.Tables(rewardTable,1,true))
                        {
                            int at=fb.Field(entry,1);string location=$"{member} · tabla {table} · objeto {entryIndex}",key=$"raid-reward/{member}/{table}/{entryIndex}";entryIndex++;
                            if(at<0)continue;int before=fb.I32(at);if(before<=0)continue;
                            bool candy=rewards.NoExpCandies&&SwordShieldRaidRewardOptions.IsExpCandy(before);
                            if(!rewards.Randomize&&!candy)continue;
                            int[] choices=SwordShieldRaidRewardOptions.IsTr(before)?trs:others;
                            int after=choices[Pick(options.Seed,key,choices.Length)];if(after==before)continue;
                            Change(EncountersPath,location,"Objeto",before,after);BinaryPrimitives.WriteInt32LittleEndian(fb.Data.AsSpan(at),after);
                        }
                        table++;
                    }
                    members[index]=fb.Data;
                }
            }
            var output=pack.Rewrite(members);if(!output.AsSpan().SequenceEqual(archive))files.Add(EncountersPath,output);
        }
        if(options.Adventures is {} adventures)
        {
            string path=SwordShieldAdventureOptions.Path;var fb=new SwitchFlatBuffer(Get(path));byte[] learnTable=Get(SwordShieldDataEditor.LearnPath);
            var byLevel=new Dictionary<int,SwordShieldPersonalEntry[]>();
            var adventurePool=pool.Where(e=>!SwordShieldEvolutions.IsLegend(e.Species)&&!SwordShieldEvolutions.IsMythical(e.Species)).ToArray();
            int[] Moves(int species,int form,int level)=>SwordShieldMovePower.Natural(SwordShieldMovePower.LearnedUpTo(learnTable,presentForms.TryGetValue((species,form),out var e)?e.Index:presentForms.TryGetValue((species,0),out var b)?b.Index:species,level));
            int row=0;
            foreach(int entry in fb.Tables(fb.Root,0,true))
            {
                string location=$"Aventura Dinamax · Pokémon {row}",key=$"adventure/{row}";row++;
                int singleAt=fb.Field(entry,0,1);if(singleAt>=0&&fb.Data[singleAt]!=0)continue;
                int speciesAt=fb.Field(entry,8),levelAt=fb.Field(entry,7),gmaxAt=fb.Field(entry,4),formAt=fb.Field(entry,3,1);
                var moveAt=Enumerable.Range(21,4).Select(f=>fb.Field(entry,f)).ToArray();
                if(speciesAt<0||levelAt<0||moveAt.Any(a=>a<0))continue;
                int before=fb.I32(speciesAt),level=fb.I32(levelAt);if(before<=0||before>898||level is <1 or >100)continue;
                if(!byLevel.TryGetValue(level,out var candidates))byLevel[level]=candidates=adventurePool.Where(e=>Moves(e.Species,0,level).All(m=>m>0)).ToArray();
                if(adventures.SimilarBst&&personalTable.Read(before) is var original){int distance=candidates.Min(e=>Math.Abs(e.BST-original.BST));int tolerance=Math.Max(distance,Math.Max(1,original.BST/5));candidates=candidates.Where(e=>Math.Abs(e.BST-original.BST)<=tolerance).ToArray();}
                if(candidates.Length==0)throw new InvalidDataException("No hay especies para las Aventuras Dinamax.");
                int after=candidates[Pick(options.Seed,key,candidates.Length)].Species;
                int form=formAt<0?0:SwordShieldForms.Pick(after,presentForms,options.Forms,n=>Pick(options.Seed,key+"/form",n));
                if(Moves(after,form,level).Any(m=>m==0))form=0;
                Change(path,location,"Especie",before,after);BinaryPrimitives.WriteInt32LittleEndian(fb.Data.AsSpan(speciesAt),after);
                if(formAt>=0){Change(path,location,"Forma",fb.Data[formAt],form);fb.Data[formAt]=(byte)form;}
                if(gmaxAt>=0){Change(path,location,"Gigantamax",fb.I32(gmaxAt),1);BinaryPrimitives.WriteInt32LittleEndian(fb.Data.AsSpan(gmaxAt),1);}
                int[] moves=Moves(after,form,level);
                for(int m=0;m<4;m++){Change(path,location,"Movimiento "+(m+1),fb.I32(moveAt[m]),moves[m]);BinaryPrimitives.WriteInt32LittleEndian(fb.Data.AsSpan(moveAt[m]),moves[m]);}
                slots++;
            }
            if(!fb.Data.AsSpan().SequenceEqual(Get(path)))files.Add(path,fb.Data);
        }
        if(options.VisibleItems||options.HiddenItems)
        {
            byte[] hashes=Get(ItemHashesPath);if(hashes.Length<4)throw new InvalidDataException("Tabla de objetos truncada.");
            int count=BinaryPrimitives.ReadInt32LittleEndian(hashes);if(count<0||count>100000||hashes.Length!=4+count*16)throw new InvalidDataException("Tabla de hashes de objetos inválida.");
            var map=new Dictionary<ulong,int>();var reverse=new Dictionary<int,ulong>();
            for(int i=0;i<count;i++){int at=4+i*16;ulong hash=BinaryPrimitives.ReadUInt64LittleEndian(hashes.AsSpan(at));int id=BinaryPrimitives.ReadInt32LittleEndian(hashes.AsSpan(at+8));if(id<=0)continue;if(map.TryGetValue(hash,out int previous)&&previous!=id)throw new InvalidDataException("Hash ambiguo de objeto.");map[hash]=id;if(!reverse.ContainsKey(id))reverse[id]=hash;}
            int[] candidates=reverse.Keys.Where(IsAllowedItem).Where(i=>options.ItemPool is null||options.ItemPool.Contains(i)).OrderBy(i=>i).ToArray();if(candidates.Length<2)throw new InvalidDataException("Se necesitan al menos dos objetos comunes seguros para evitar conservar el original.");
            var archive=Get(PlacementPath);var pack=new SwitchGfPack(archive);int names=pack.Find("AreaNameHashTable.tbl");if(names<0)throw new InvalidDataException("No se encontró la tabla de áreas.");
            var members=new Dictionary<int,byte[]>();
            foreach(string area in SwitchGfPack.AreaNames(pack.Read(names)))
            {
                if(options.WorldScope is not null&&!options.WorldScope.Contains(area))continue;
                int index=pack.Find(area+".bin");if(index<0)continue;var fb=new SwitchFlatBuffer(pack.Read(index));bool changed=false;var visited=new HashSet<int>();
                void Replace(int at,string key)
                {
                    if(at<0){skipped++;return;}if(!visited.Add(at))return;ulong hash=fb.U64(at);if(!map.TryGetValue(hash,out int before)||!IsAllowedItem(before)){skipped++;return;}
                    int originalIndex=Array.BinarySearch(candidates,before);
                    int choice=Pick(options.Seed,key,originalIndex<0?candidates.Length:candidates.Length-1);if(originalIndex>=0&&choice>=originalIndex)choice++;
                    int after=candidates[choice];slots++;Change(PlacementPath,key,"Objeto",before,after);
                    if(before!=after){BinaryPrimitives.WriteUInt64LittleEndian(fb.Data.AsSpan(at),reverse[after]);changed=true;}
                }
                int zoneIndex=0;
                foreach(int zone in fb.Tables(fb.Root,0,true))
                {
                    if(options.VisibleItems){int n=0;foreach(int holder in fb.Tables(zone,6))
                    {
                        int item=fb.Table(holder,0);if(item<0)throw new InvalidDataException("Field Item sin datos.");
                        string model=fb.String(item,2);if(model=="bin/field/model/unit_obj/unit_obj_itemred01/unit_obj_itemred01")
                        {var values=fb.Vector(item,6,8);if(values.Length>0)Replace(values[0],$"{area}/zona {zoneIndex}/visible {n}/variante 0");else skipped++;}else skipped++;n++;
                    }}
                    if(options.HiddenItems){int n=0;foreach(int holder in fb.Tables(zone,19))
                    {
                        int item=fb.Table(holder,0);if(item<0)throw new InvalidDataException("Objeto oculto sin datos.");int j=0;
                        foreach(int chance in fb.Tables(item,2))Replace(fb.Field(chance,0,8),$"{area}/zona {zoneIndex}/oculto {n}/variante {j++}");n++;
                    }}
                    zoneIndex++;
                }
                if(changed)members[index]=fb.Data;
            }
            var output=pack.Rewrite(members);if(!output.AsSpan().SequenceEqual(archive))files.Add(PlacementPath,output);
        }
        SwordShieldFieldTmReport? tmReport=null;
        if(options.FieldTms)
        {
            byte[] placement=files.TryGetValue(PlacementPath,out var edited)?edited:Get(PlacementPath);
            var tm=SwordShieldFieldTms.Generate(placement,Get(ItemHashesPath),options.Seed,options.WorldScope,options.Trainers||options.VisibleEncounters||options.HiddenEncounters||options.VisibleItems||options.HiddenItems);
            files[PlacementPath]=tm.Placement;changes.AddRange(tm.Changes);slots+=tm.Report.Eligible;skipped+=tm.Report.Protected;tmReport=tm.Report;
        }
        return new(files,changes,slots,skipped,warnings){FieldTms=tmReport};
    }
    // Trainer 32 is the first gym leader (Milo / Percy) in both Sword and Shield; its level is read from each game's own data.
    public const int FirstGymLeader=32;
    private static int FirstGymLevel(Func<string,byte[]> get)
    {
        string path=$"bin/trainer/trainer_poke/trainer_poke_{FirstGymLeader:000}.bin";
        byte[] team=get(path);int level=team.Length>0&&team.Length%32==0?TeamLevel(team,team.Length/32):0;
        if(level is <1 or >100)throw new InvalidDataException("Equipo del primer líder de gimnasio inválido: "+path);
        return level;
    }
    private static int TeamLevel(byte[] team,int count)
    {
        int level=0;for(int i=0;i<count;i++)level=Math.Max(level,BinaryPrimitives.ReadUInt16LittleEndian(team.AsSpan(i*32+10)));
        return level;
    }
    public static int Pick(uint seed,string key,int count)
    {
        ulong state=SwitchGfPack.NameHash(key)^((ulong)seed<<32);ulong z=unchecked(state+0x9E3779B97F4A7C15);
        z=unchecked((z^(z>>30))*0xBF58476D1CE4E5B9);z=unchecked((z^(z>>27))*0x94D049BB133111EB);z^=z>>31;
        return (int)(z%(uint)count);
    }
}
