using System.IO;
using System.Text;
using System.Text.Json.Nodes;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// One effective Global Template application as a single legacy block: the recipe that ran, its order and seed, under the
/// original shared random stream. The embedded snapshot is filtered like a shareable profile: texts, resources and local
/// paths stay out, and whatever stays out is stated.
/// </summary>
internal static class HistoryGlobalCapture
{
    internal static CapturedOperation Describe(GlobalTemplateDocument template,int seed,string projectRoot,string game,int generation)
    {
        var config=new JsonObject
        {
            ["Name"]=template.Name,["TemplateSha256"]=template.Sha256,["Seed"]=seed,["RandomSemantics"]="legacy-shared-stream",
            ["Actions"]=new JsonArray(template.Actions.Select(a=>(JsonNode)JsonValue.Create(a)!).ToArray())
        };
        var omitted=new JsonArray();var embedded=new List<byte[]>();
        void Omit(string what,int count,string reason)=>omitted.Add(new JsonObject{["What"]=what,["Count"]=count,["Reason"]=reason});
        try
        {
            var copy=GlobalTemplateDocument.Parse(template.ToJson(),game,generation,template.SourcePath);
            RecipeDependencies.Embed(copy,projectRoot);
            if(copy.Section("Assets") is JsonArray assets)
            {
                int binary=0,absent=0;
                foreach(var asset in assets.OfType<JsonObject>())
                {
                    if(asset.Remove("ContentBase64"))binary++;
                    else if(asset["Content"] is null)absent++;
                    asset.Remove("Directory");
                }
                copy.SetSection("Assets",assets);
                if(binary>0)Omit("assets",binary,"Recursos binarios: no se incorporan.");
                if(absent>0)Omit("assets",absent,"Dependencias cuyo contenido no está disponible.");
            }
            foreach(var left in ShareableProfile.Strip(copy))Omit(left.What,left.Count,left.Reason);
            ShareableProfile.RejectLocalPaths(JsonNode.Parse(copy.ToJson()),"recipe",projectRoot);
            byte[] snapshot=Encoding.UTF8.GetBytes(copy.ToJson());
            embedded.Add(snapshot);config["SnapshotSha256"]=ProjectHistory.Hash(snapshot);
            config["Sections"]=new JsonArray(JsonNode.Parse(copy.ToJson())!.AsObject().Select(p=>(JsonNode)JsonValue.Create(p.Key)!).ToArray());
        }
        catch(Exception ex)when(ex is InvalidDataException or IOException or System.Text.Json.JsonException or InvalidOperationException or ArgumentException)
        {
            // Applying the recipe never fails because of its description.
            embedded.Clear();Omit("recipe",1,"La receta no se pudo incorporar: "+ex.Message.Replace(projectRoot,"…",StringComparison.OrdinalIgnoreCase));
        }
        config["Omitted"]=omitted;
        bool complete=embedded.Count>0&&omitted.Count==0;
        return new("global-template.apply",config)
        {
            Rng=RngContext.Legacy(seed,RngContext.GlobalUtilRand),Embedded=embedded,
            Coverage=complete?"complete":embedded.Count>0?"partial":"none",Potential=embedded.Count>0?"seeded":"none",
            Reason=complete?HistoryCapture.SharedGenerator:"Parte de la receta no puede incorporarse; el detalle está en la configuración."
        };
    }
}
