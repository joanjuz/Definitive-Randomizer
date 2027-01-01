using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>The controls of the engines whose option set is dynamic (trainers, wild encounters), checked against their own catalog.</summary>
internal static class ProfileControls
{
    private static readonly string[] RangeFields=["MinLevel","MaxLevel","MinBST","MaxBST","FullRandom"];
    /// <summary>Progressive BST keys are <c>BST.i.field</c>: consecutive ranges from 0, each with its five fields.</summary>
    internal static string? RangeProblem(IEnumerable<string> keys)
    {
        var ranges=new Dictionary<int,HashSet<string>>();
        foreach(string key in keys.Where(k=>k.StartsWith("BST.",StringComparison.Ordinal)))
        {
            var part=key.Split('.');
            if(part.Length!=3||!int.TryParse(part[1],NumberStyles.None,CultureInfo.InvariantCulture,out int index)||index>999||
               index.ToString(CultureInfo.InvariantCulture)!=part[1]||!RangeFields.Contains(part[2]))return "Rango BST mal escrito: «"+key+"».";
            if(!ranges.TryGetValue(index,out var fields))ranges[index]=fields=new(StringComparer.Ordinal);
            fields.Add(part[2]);
        }
        for(int i=0;i<ranges.Count;i++)
            if(!ranges.TryGetValue(i,out var fields)||fields.Count!=RangeFields.Length)return "Los rangos BST deben ser consecutivos desde 0 y completos: falta algo del rango "+i+".";
        return null;
    }
    /// <summary>Every control is one of the catalog, every field of the catalog is there and every value is in its range.</summary>
    internal static string? CatalogProblem(IReadOnlyDictionary<string,int> controls,IEnumerable<EditorField> catalog,IReadOnlyCollection<string> optional)
    {
        var fields=catalog.ToDictionary(f=>f.Key,StringComparer.Ordinal);
        if(controls.Keys.FirstOrDefault(k=>!fields.ContainsKey(k)) is {} unknown)return "Opción no reconocida por el motor en este juego: «"+unknown+"». No se ignora.";
        if(fields.Keys.FirstOrDefault(k=>!controls.ContainsKey(k)&&!optional.Contains(k)&&!LaterOptions.Is(k)) is {} missing)return "Falta la opción «"+missing+"».";
        return controls.FirstOrDefault(c=>c.Value<fields[c.Key].Min||c.Value>fields[c.Key].Max) is {Key:{} key}?
            "«"+key+"» debe estar entre "+fields[key].Min+" y "+fields[key].Max+".":null;
    }
}

/// <summary>
/// Whether what an engine really ran with is what the operation asked for. Equal values are equal however they are written; apart
/// from that, only these normalizations are accredited (docs/contracts/PROFILE_V2.md):
/// <list type="bullet">
/// <item>a scope listing every record becomes <c>All</c>, and its order does not count;</item>
/// <item>Level Up exclusions are a set; a record without <c>ScalePowerByLevel</c> ran with it off;</item>
/// <item>trainer controls recorded before Progressive Move Power get their two switches from the restored template;</item>
/// <item>a template is the same when its JSON is, an absent member meaning the same as a null one;</item>
/// <item>the classification of a hand edit (<c>Classification</c>, <c>RequiresPreconditions</c>, <c>AfterRandom</c>) describes the
/// history it was captured on, not what it writes;</item>
/// <item>a recorded draw reproduced under its own identity is <c>explicit</c> instead of <c>derived</c>: the same seeds;</item>
/// <item>a CRO operation without the integrity marker ran with the historical behaviour (<c>legacy</c>); the mode may be declared
/// in the operation (<c>cro</c>) instead of its configuration;</item>
/// <item>the files a USUM relearner changed name ExeFS code as «code.bin» or «.code.bin»: one resource (P1.4-D4-B).</item>
/// </list>
/// Returns what differs, or null.
/// </summary>
internal static class ProfileEquivalence
{
    internal static string? Difference(string type,JsonObject declared,JsonObject effective,IReadOnlyDictionary<string,byte[]> declaredContents,
        IReadOnlyDictionary<string,byte[]> effectiveContents,string? cro=null)
    {
        var a=(JsonObject)declared.DeepClone();var b=(JsonObject)effective.DeepClone();
        if(a["Scope"] is JsonArray&&b["Scope"] is JsonValue all&&all.GetValueKind()==JsonValueKind.String&&all.GetValue<string>()=="All")a["Scope"]="All";
        Set(a,"Scope");Set(b,"Scope");
        if(type.StartsWith("level-up-moves.",StringComparison.Ordinal))
        {
            Set(a,"Exclusions");Set(b,"Exclusions");
            if(a["Settings"] is JsonObject settings&&settings["ScalePowerByLevel"] is null&&b["Settings"]?["ScalePowerByLevel"] is JsonValue power&&power.GetValueKind()==JsonValueKind.False)
                settings["ScalePowerByLevel"]=false;
        }
        Provenance(a);Provenance(b);
        if(type=="record.edit"){Manual(a);Manual(b);}
        if(type=="patch.move-relearner"){CodeNames(a);CodeNames(b);}
        LegacyMarker(a,b,cro);
        // P1.4-D4-C: the add-ons whose installer keeps the marker in its parameters (and Player Level Caps also in its settings): no marker is
        // legacy there too, or the mode the operation declares. Only those types and members; every other executor keeps the top-level rule.
        if(NestedMarkers.TryGetValue(type,out var members))
            foreach(string key in members)if(a[key] is JsonObject inner&&b[key] is JsonObject actual)LegacyMarker(inner,actual,cro);
        if(type=="trainers.randomize"&&a["Controls"] is JsonObject controls&&b["Controls"] is JsonObject ran)
            foreach(string key in ProfileTrainersExecutor.HistoricalControls)
                if(controls[key] is null&&ran[key] is {} value)controls[key]=value.DeepClone();
        // The contents each side used, compared by what they say.
        foreach(var (sha,bytes) in declaredContents)
        {
            if(effectiveContents.ContainsKey(sha))continue;
            var same=effectiveContents.Where(e=>!declaredContents.ContainsKey(e.Key)&&SameDocument(bytes,e.Value)).Select(e=>e.Key).FirstOrDefault();
            if(same is null)return "plantilla o contenido incorporado";
            Replace(a,sha,same);
        }
        if(effectiveContents.Count!=declaredContents.Count)return "lista de contenidos incorporados";
        return Compare(a,b,"") is {} path?"configuración («"+path+"»)":null;
    }

    /// <summary>The members of a configuration where an accredited add-on records its CRO marker (P1.4-D4-C).</summary>
    internal static readonly IReadOnlyDictionary<string,string[]> NestedMarkers=new Dictionary<string,string[]>(StringComparer.Ordinal)
    {
        ["patch.player-level-caps"]=["Parameters","Settings"],["patch.persistent-items"]=["Parameters"],["patch.mega-ability-sync"]=["Parameters"],["patch.code-tweaks"]=["Parameters"],
    };
    /// <summary>INTEG-CRO-04: an operation recorded without the CRO marker ran with the legacy mode (or the declared one).</summary>
    private static void LegacyMarker(JsonObject a,JsonObject b,string? cro)
    {
        if(a["CroIntegrity"] is null&&b["CroIntegrity"] is JsonValue mode&&mode.GetValueKind()==JsonValueKind.String&&mode.GetValue<string>()==(cro??CroPreventiveIntegrity.Legacy))
            a["CroIntegrity"]=mode.DeepClone();
    }

    private static void Provenance(JsonObject config)
    {
        void Edit(JsonNode? node)
        {
            if(node is JsonObject o&&o["Action"] is JsonValue action&&action.GetValueKind()==JsonValueKind.String&&action.GetValue<string>()=="manual")
                foreach(string key in new[]{"Classification","RequiresPreconditions","AfterRandom"})o.Remove(key);
        }
        Edit(config["ManualAfter"]);Edit(config["ManualBeforeRules"]);
        if(config["Steps"] is JsonArray steps)foreach(var step in steps)Edit(step);
        if(config["Draws"] is JsonArray draws)foreach(var draw in draws)if(draw?["Derivation"] is JsonObject derivation)derivation.Remove("Mode");
    }
    /// <summary>
    /// A manual edit (P1.4-D1): its classification is provenance, and each <c>Previous</c> is evidence of the state it was made over,
    /// never a value it writes. What it writes (records, fields, values, rows, positions, bits) must be the same.
    /// </summary>
    private static void Manual(JsonObject config)
    {
        foreach(string key in new[]{"Classification","RequiresPreconditions","AfterRandom"})config.Remove(key);
        void Strip(JsonNode? node)
        {
            if(node is JsonObject o){if(o["Edits"] is JsonArray edits)foreach(var e in edits.OfType<JsonObject>())e.Remove("Previous");foreach(var (_,v) in o)Strip(v);}
            else if(node is JsonArray a)foreach(var item in a)Strip(item);
        }
        Strip(config);
    }
    /// <summary>
    /// P1.4-D4-B: the relearner records the files it changed by the name its project gives them; ExeFS code is one resource whether a project
    /// names it «code.bin» or «.code.bin». Only that name is normalized; the list and its order still count.
    /// </summary>
    private static void CodeNames(JsonObject config)
    {
        if(config["Parameters"] is JsonObject p&&p["ModifiedFiles"] is JsonValue v&&v.TryGetValue(out string? list))
            p["ModifiedFiles"]=string.Join(",",list.Split(',').Select(n=>ProjectFileNames.IsCode(n)?"code.bin":n));
    }
    private static void Set(JsonObject o,string key)
    {
        if(o[key] is JsonArray a&&a.All(n=>n is JsonValue v&&v.GetValueKind()==JsonValueKind.Number))
            o[key]=new JsonArray(a.Select(n=>decimal.Parse(n!.ToJsonString(),NumberStyles.Float,CultureInfo.InvariantCulture)).Distinct().Order().Select(n=>(JsonNode)JsonValue.Create(n)!).ToArray());
    }
    private static void Replace(JsonNode node,string sha,string with)
    {
        if(node is JsonObject o)
            foreach(var (key,value) in o.ToArray())
            {
                if(value is JsonValue v&&v.GetValueKind()==JsonValueKind.String&&v.GetValue<string>()==sha)o[key]=with;
                else if(value is not null)Replace(value,sha,with);
            }
        else if(node is JsonArray a)foreach(var item in a)if(item is not null)Replace(item,sha,with);
    }
    private static bool SameDocument(byte[] left,byte[] right)
    {
        try
        {
            var options=new JsonDocumentOptions{AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip,MaxDepth=64};
            return Compare(JsonNode.Parse(Encoding.UTF8.GetString(left).TrimStart('\uFEFF'),null,options),JsonNode.Parse(Encoding.UTF8.GetString(right).TrimStart('\uFEFF'),null,options),"") is null;
        }
        catch(Exception e)when(e is JsonException or ArgumentException){return false;}
    }
    /// <summary>The first path where two JSON values differ, or null. Numbers by value; an absent member equals a null one.</summary>
    private static string? Compare(JsonNode? a,JsonNode? b,string path)
    {
        if(a is null||b is null)return a is null&&b is null?null:path;
        if(a is JsonObject x&&b is JsonObject y)
            return x.Select(p=>p.Key).Union(y.Select(p=>p.Key),StringComparer.Ordinal).Select(k=>Compare(x[k],y[k],path.Length==0?k:path+"."+k)).FirstOrDefault(d=>d is not null);
        if(a is JsonArray m&&b is JsonArray n)
            return m.Count!=n.Count?path:m.Select((item,i)=>Compare(item,n[i],path+"["+i+"]")).FirstOrDefault(d=>d is not null);
        if(a.GetValueKind()!=b.GetValueKind())return path;
        if(a.GetValueKind()==JsonValueKind.Number)
            return decimal.TryParse(a.ToJsonString(),NumberStyles.Float,CultureInfo.InvariantCulture,out var p)&&decimal.TryParse(b.ToJsonString(),NumberStyles.Float,CultureInfo.InvariantCulture,out var q)&&p==q?null:path;
        return a.ToJsonString()==b.ToJsonString()?null:path;
    }
}
