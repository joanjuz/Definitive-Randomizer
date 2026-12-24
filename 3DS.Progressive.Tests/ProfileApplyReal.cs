using System.IO;
using ThreeDS.Progressive.Models;
using System.Security.Cryptography;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Services;

/// <summary>
/// <c>--profile-apply-real</c>: a profile, applied once to a copy of a real X or Y extraction as the manager does (whole selection, a new master
/// seed), and what each declared piece must have left. The source is only read; the copy stays in the new folder.
/// </summary>
internal static class ProfileApplyReal
{
    internal static async Task Run(string profile,string source,string output,Action<bool,string> check)
    {
        output=Path.GetFullPath(output);
        if(Directory.Exists(output))throw new IOException("La carpeta de salida debe ser nueva.");
        var origin=GameProjectSession.Open(source,recoverInterruptedSave:false);
        ProfileBatch.CopyProject(origin,output,ProfileBatch.Origin(origin));
        var d=ProfileV2.Read(File.ReadAllBytes(profile));var project=GameProjectSession.Open(output,recoverInterruptedSave:false);
        var plan=ProfileRunner.Plan(d,project,new());
        check(plan.Executable,"the profile plans on this copy "+string.Join(" | ",plan.Problems.Select(p=>p.Code+": "+p.Message)));
        var report=await ProfileRunner.ExecuteAsync(plan,project);
        check(report.Units.Count==plan.Units.Count,"every operation ran ("+report.Units.Count+")");
        project=GameProjectSession.Open(output,recoverInterruptedSave:false);
        bool Has(string type)=>d.Operations.Any(o=>o.Type==type);
        check(new GameCroIntegrityService(project).Preview(true).Changes.Count==0,"the CRO hashes and static.crr are right at the end");
        if(!project.GameConfiguration.XY)return;
        Console.WriteLine("Semilla maestra "+report.Master+" · objetos de campo "+FieldItems(project));
        if(Has("patch.persistent-items"))check(GameGen6PersistentItemsService.Inspect(project).State.StartsWith("Instalado",StringComparison.Ordinal),"Persistent Items is installed");
        if(Has("patch.mega-ability-sync"))check(GameGen6MegaAbilitySyncService.InspectProject(project).Installed,"Mega Ability Sync is installed");
        if(Has("patch.player-level-caps"))
        {
            var caps=new GameXYPlayerCapsService(project).Inspect().Caps;
            Console.WriteLine("Topes del jugador: "+string.Join(",",caps??[]));
            check(caps is not null,"Player Level Caps is installed");
        }
        if(!Has("patch.nature-mints"))return;
        check(new Gen6NatureMintService(project).Inspect().State==Gen6MintNativeState.Installed,"the mints are installed");
        var ids=Gen6NatureMintCatalog.ExperimentalItemMap.Items.Select(m=>m.ItemId).ToArray();
        var shops=new GameMart6Service(project).ReadAllItems();
        Console.WriteLine("Tiendas con las 21 mentas: "+shops.Count(s=>ids.All(s.Contains))+" · tamaños "+string.Join(",",shops.Select(s=>s.Count())));
        var items=new GameItemService(project);
        Console.WriteLine("Precios: "+string.Join(",",ids.Select(id=>EditorValues.Flatten(items.Read(id))["Price"]).Distinct()));
        Console.WriteLine("Mentas en el suelo: "+GameFieldItems(project).Count(ids.Contains));
    }
    private static int[] GameFieldItems(GameProjectSession project)
    {
        var editor=new GameFieldItems6Service(project);
        return editor.Entries.Select(e=>EditorValues.Flatten(editor.Read(e.Id))).SelectMany(v=>v.Where(p=>p.Key.Contains("Item",StringComparison.Ordinal)).Select(p=>Convert.ToInt32(p.Value))).ToArray();
    }
    private static string FieldItems(GameProjectSession project)=>
        Convert.ToHexString(SHA256.HashData(GameFieldItems(project).SelectMany(BitConverter.GetBytes).ToArray()))[..16];
}
