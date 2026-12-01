using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// External files of a recipe (<c>Assets</c>: balance CSVs, Field Items, trainer item and moveset lists). A recipe saved
/// now carries each file's content (<c>Content</c> or <c>ContentBase64</c>, checked against <c>Sha256</c>), so it runs
/// without the files of the computer that saved it. The engine reads them from a frozen root built here.
/// </summary>
internal static class RecipeDependencies
{
    internal static IEnumerable<string> Folders(GlobalTemplateDocument document,string? projectRoot)=>
        new[]{Path.GetDirectoryName(document.SourcePath)??"",AppContext.BaseDirectory,Path.GetDirectoryName(BatchRomExecution.RunnerPath)!,projectRoot??""}
        .Where(r=>r.Length>0).SelectMany(root=>new[]{root,Path.Combine(root,"custom_balance_templates"),Path.Combine(root,"Templates")});

    internal static byte[]? Embedded(JsonObject asset)
    {
        byte[]? bytes=asset["Content"]?.GetValue<string>() is {} text?Encoding.UTF8.GetBytes(text):asset["ContentBase64"]?.GetValue<string>() is {} b64?Convert.FromBase64String(b64):null;
        if(bytes is null)return null;
        if(!Convert.ToHexString(SHA256.HashData(bytes)).Equals(asset["Sha256"]?.GetValue<string>(),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("El contenido incorporado de "+asset["FileName"]+" no coincide con su SHA-256.");
        return bytes;
    }
    internal static bool HasEmbedded(GlobalTemplateDocument document)=>document.Section("Assets") is JsonArray a&&a.OfType<JsonObject>().Any(x=>x["Content"] is not null||x["ContentBase64"] is not null);

    /// <summary>Copies into each asset the content of the same file (same SHA-256) found locally. Nothing is invented.</summary>
    internal static void Embed(GlobalTemplateDocument document,string? projectRoot=null)
    {
        if(document.Section("Assets") is not JsonArray assets)return;
        var folders=Folders(document,projectRoot).ToArray();bool changed=false;
        foreach(var asset in assets.OfType<JsonObject>())
        {
            if(asset["Content"] is not null||asset["ContentBase64"] is not null)continue;
            string name=asset["FileName"]?.GetValue<string>()??"",sha=asset["Sha256"]?.GetValue<string>()??"";
            if(name.Length==0||sha.Length==0)continue;
            string? found=OptionalTemplates.FindAsset(folders,name,sha);
            if(found is null||!OptionalTemplates.Sha256(found).Equals(sha,StringComparison.OrdinalIgnoreCase))continue;
            byte[] bytes=File.ReadAllBytes(found);string? text=null;
            try{text=new UTF8Encoding(false,true).GetString(bytes);}catch(DecoderFallbackException){}
            if(text is not null&&Encoding.UTF8.GetBytes(text).AsSpan().SequenceEqual(bytes))asset["Content"]=text;else asset["ContentBase64"]=Convert.ToBase64String(bytes);
            changed=true;
        }
        if(changed)document.SetSection("Assets",assets);
    }

    /// <summary>
    /// Builds the dependency root the engine reads (custom_balance_templates and Templates of the installation, then each
    /// asset at its name and canonical role). An asset is taken from the same file on disk or else from its embedded copy.
    /// </summary>
    internal static void Prepare(GlobalTemplateDocument document,GameProjectSession project,string root)
    {
        var folders=Folders(document,project.ProjectRoot).ToArray();
        foreach(string folder in new[]{"custom_balance_templates","Templates"})
        {
            string target=Path.Combine(root,folder);Directory.CreateDirectory(target);
            foreach(string sourceFolder in new[]{Path.Combine(Path.GetDirectoryName(BatchRomExecution.RunnerPath)!,folder),Path.Combine(AppContext.BaseDirectory,folder)}.Where(Directory.Exists))
                foreach(string file in Directory.EnumerateFiles(sourceFolder))File.Copy(file,Path.Combine(target,Path.GetFileName(file)),true);
        }
        if(document.Section("Assets") is not JsonArray assets)return;
        foreach(var entry in assets.OfType<JsonObject>())
        {
            string name=entry["FileName"]?.GetValue<string>()??"";if(name.Length==0)continue;
            string target=Path.GetFullPath(Path.Combine(root,name));
            if(!target.StartsWith(Path.GetFullPath(root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Asset fuera de la carpeta de receta.");
            string? sha=entry["Sha256"]?.GetValue<string>();
            string? source=OptionalTemplates.FindAsset(folders,name,sha);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            // The same file wins; otherwise the copy that travels in the recipe; a different file only with a warning (as before).
            if(source is not null&&sha is not null&&OptionalTemplates.Sha256(source).Equals(sha,StringComparison.OrdinalIgnoreCase))File.Copy(source,target,true);
            else if(Embedded(entry) is {} bytes)File.WriteAllBytes(target,bytes);
            else if(source is not null)File.Copy(source,target,true);
            else throw new FileNotFoundException("No se encontró el asset: "+name);
            string? canonical=entry["Role"]?.GetValue<string>() switch
            {
                "move-balance"=>$"custom_balance_templates/moves_gen{project.Generation}.csv",
                "evolution-balance"=>$"custom_balance_templates/evolutions_gen{project.Generation}.csv",
                "pokemon-stats"=>$"custom_balance_templates/pokemon_stats_gen{project.Generation}.csv",
                "trainer-held-items"=>"Templates/trainer_held_items.txt",
                "trainer-better-movesets"=>"Templates/trainer_better_movesets.txt",
                "field-items"=>"custom_balance_templates/field_items.txt",_=>null
            };
            if(project.GameConfiguration.XY)canonical??=name switch{"moves_gen6.csv" or "evolutions_gen6.csv" or "pokemon_stats_gen6.csv"=>"custom_balance_templates/"+name,_=>null};
            if(canonical is not null&&!target.Equals(Path.GetFullPath(Path.Combine(root,canonical)),StringComparison.OrdinalIgnoreCase))File.Copy(target,Path.Combine(root,canonical),true);
        }
    }
}
