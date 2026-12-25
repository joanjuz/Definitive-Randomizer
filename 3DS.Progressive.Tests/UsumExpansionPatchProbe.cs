using System.IO;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using Legacy=ThreeDS.Progressive.Services.ProgressiveLegacy;

/// <summary>
/// <c>--usum-expansion-patches &lt;extracción USUM&gt; &lt;salida nueva&gt; [solo|juntos]</c>: on a light copy with repaired CROs, what each code patch answers, alone and on top
/// of the ones before it. The source is only read. It reports; it accredits nothing.
/// </summary>
internal static class UsumExpansionPatchProbe
{
    private static readonly (int Move,string Token)[] Battle=
    [
        (588,"Gen7KingShieldMinusOne"),(96,"Gen7MeditateV73"),(108,"Gen7SmokescreenV82"),(587,"Gen7FairyLockAllFairyV11"),(381,"Gen7LuckyChantCritBoost"),(54,"Gen7MistOwnerActiveV5762"),
        (693,"Gen7BrutalSwingSelfConfusionV1"),(273,"Gen7WishPivot"),(171,"Gen7NightmareSleepV76"),(300,"Gen7MudSportFullBlock"),(346,"Gen7WaterSportFullBlock"),
    ];

    internal static void Run(string source,string output,string part="")
    {
        output=Path.GetFullPath(output);if(Directory.Exists(output))throw new IOException("Use a new output folder.");
        DeterministicMatrixProbe.Light(source,output);
        foreach(string file in Directory.GetFiles(source))if(new FileInfo(file).Length<1<<20)File.Copy(file,Path.Combine(output,Path.GetFileName(file)));
        DeterministicMatrixProbe.Repair(output);
        GameProjectSession Open(){DeterministicMatrixProbe.Use(output);return GameProjectSession.Open(output,false);}
        var installs=new List<(string Name,Func<string> Preview,Action? Apply)>
        {
            ("Topes de nivel",()=>{var s=new GamePlayerLevelCapService(Open());return GamePlayerLevelCapService.Describe(s.Capability())+" · "+s.Preview(s.StartingTable()).Files.Count+" archivos";},()=>{var s=new GamePlayerLevelCapService(Open());s.Apply(s.Preview(s.StartingTable()));}),
            Editor("Objetos persistentes",()=>new GamePersistentItemsService(Open())),
            ("Shiny Rate",()=>{var s=new GameShinyRateService(Open());return s.Read()+" · "+s.Preview(8,false).Changes.Count+" cambios";},()=>{var s=new GameShinyRateService(Open());var p=s.Preview(8,false);s.Apply(p.File,p.Changes,false);}),
            ("Recordador",()=>{var s=new GameUsumRelearnerService(Open());var p=s.PrepareAsync(_=>{}).GetAwaiter().GetResult();return string.Join(", ",p.Files.Select(f=>Path.GetFileName(f.Path)))+" · "+p.Report;},
                ()=>{var s=new GameUsumRelearnerService(Open());s.Apply(s.PrepareAsync(_=>{}).GetAwaiter().GetResult());}),
            ("Intercambios abiertos",()=>{var p=new GameStaticEncounterService(Open()).PreviewTradeAcceptAny();return p.Files.Count+" archivos · "+p.Parameters["Patch"];},()=>{var s=new GameStaticEncounterService(Open());s.Apply(s.PreviewTradeAcceptAny());}),
            Editor("Mega Ability Sync",()=>new GameMegaAbilitySyncService(Open())),
            Editor("Multitipo",()=>new GameMultitypeUnlockService(Open())),
            Editor("Sistema Alfa",()=>new GameRksUnlockService(Open())),
            Editor("Disfraz",()=>new GameDisguiseUnlockService(Open())),
            Editor("Caramelos Raros",()=>new GameRareCandyMultiUseService(Open())),
            ("Mentas",()=>{var p=new UsumNatureMintService(Open()).Inspect();return p.Proposal is null?throw new InvalidDataException(p.State+": "+p.Report):p.State+" "+p.Proposal.Changes.Count;},()=>{var s=new UsumNatureMintService(Open());s.Apply(s.Inspect());}),
        };
        if(part!="juntos")foreach(var (name,preview,_) in installs)Report("solo · "+name,preview);
        string cro=Directory.GetFiles(output,"Battle.cro",SearchOption.AllDirectories).Single();byte[] battle=File.ReadAllBytes(cro);
        if(part!="juntos")foreach(var (move,token) in Battle)
            Report("combate · "+token,()=>
            {
                string work=Path.Combine(output,"work-"+move);Directory.CreateDirectory(Path.Combine(work,"RomFS"));Directory.CreateDirectory(Path.Combine(work,"ExeFS"));
                string staged=Path.Combine(work,"RomFS","Battle.cro");File.WriteAllBytes(staged,battle);
                using var context=Legacy.Main.Enter(work);var errors=new List<string>();
                int result=Legacy.CustomBattleEffectPatcher.ApplyExternalPatches(7,[new(){Move=move,BattlePatch=token,KingShieldAttackMinusOne=move==588,Param0x0B=0}],(_,m)=>errors.Add(m));
                return result<0?throw new InvalidDataException(string.Join(" ",errors)):$"{result} cambios · {File.ReadAllBytes(staged).Length-battle.Length} bytes más";
            });
        if(part=="solo")return;
        foreach(var (name,preview,apply) in installs)
        {
            if(!Report("encima · "+name,preview))continue;
            Report("instalar · "+name,()=>{apply!();return "hecho";});
        }
        // Every battle effect over the file that already carries all of the above, and a second time to see that each one recognises itself.
        for(int pass=1;pass<=2;pass++)foreach(var (move,token) in Battle)
            Report($"juntos {pass} · {token}",()=>
            {
                using var context=Legacy.Main.Enter(output);var errors=new List<string>();int size=(int)new FileInfo(cro).Length;
                int result=Legacy.CustomBattleEffectPatcher.ApplyExternalPatches(7,[new(){Move=move,BattlePatch=token,KingShieldAttackMinusOne=move==588,Param0x0B=0}],(_,m)=>errors.Add(m));
                return result<0?throw new InvalidDataException(string.Join(" ",errors)):$"{result} cambios · {new FileInfo(cro).Length-size} bytes más";
            });
        // The effects are written here without the hashes the application refreshes when it applies them.
        DeterministicMatrixProbe.Repair(output);
        foreach(var (name,preview,_) in installs)Report("al final · "+name,preview);
    }

    private static (string,Func<string>,Action?) Editor(string name,Func<IProjectEditor> open)=>(name,()=>open().Preview(new Dictionary<string,int>{["Enable"]=1},[1]).Changes.Count+" cambios",
        ()=>{var e=open();e.Apply(e.Preview(new Dictionary<string,int>{["Enable"]=1},[1]));});

    private static bool Report(string name,Func<string> run)
    {
        try{Console.WriteLine($"SÍ  {name}: {run().ReplaceLineEndings(" ")}");return true;}
        catch(Exception e)when(e is IOException or InvalidDataException or InvalidOperationException or NotSupportedException or ArgumentException or IndexOutOfRangeException)
        {Console.WriteLine($"NO  {name}: {e.GetType().Name} {e.Message.ReplaceLineEndings(" ")}");return false;}
    }
}
