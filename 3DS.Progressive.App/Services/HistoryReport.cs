using System.Text.Json.Nodes;

namespace ThreeDS.Progressive.Services;

internal sealed partial record HistoryExtensionSnapshot
{
    /// <summary>
    /// A composed application is complete only while its single closing record names, in order and exactly once, every part of the
    /// application that still applies, and every part it names still applies. Parts it omits, repeats, does not know or that belong to
    /// another application, a second closing record or records of another block keep it incomplete: the closing record never vouches for
    /// a subset of itself. Returns null for an application that is not a composed block.
    /// </summary>
    internal bool? BlockComplete(string applicationId)
    {
        bool block=Links.Values.Any(l=>l.Op is {} op&&op.ApplicationId==applicationId&&op.Config["Block"] is not null);
        if(!block)return null;
        var effective=Effective().Where(e=>e.Operation.ApplicationId==applicationId).ToArray();
        if(effective.Length==0||effective.Select(e=>Text(e.Operation.Config,"Block")).Distinct().Count()!=1||Text(effective[0].Operation.Config,"Block") is null)return false;
        var closing=effective.Where(e=>Text(e.Operation.Config,"Role")==HistoryBlock.Complete).ToArray();
        if(closing.Length!=1||closing[0].Entry.Id!=effective[^1].Entry.Id||closing[0].Operation.Config["Parts"] is not JsonArray parts)return false;
        if(effective[..^1].Any(e=>Text(e.Operation.Config,"Role") is not (HistoryBlock.Start or HistoryBlock.Part)))return false;
        var declared=new List<string>();
        foreach(var part in parts)
        {
            if(Text(part) is not {} text||!Guid.TryParse(text,out var id))return false;
            declared.Add(id.ToString("D"));
        }
        return declared.SequenceEqual(effective[..^1].Select(e=>e.Entry.Id.ToString("D")));
    }
    private static string? Text(JsonObject config,string key)=>Text(config[key]);
    private static string? Text(JsonNode? node)=>node is JsonValue value&&value.TryGetValue<string>(out var text)?text:null;
    private static bool Counts(HistoryEntry e)=>!e.Parameters.ContainsKey("UndoOf")&&
        // Rows of a Global Template belong to its application.
        !(e.Parameters.ContainsKey("GlobalApplication")&&!e.Parameters.ContainsKey("GlobalTemplateSnapshot"));

    /// <summary>
    /// Coverage of what still applies: complete only when every effective entry has a fully described operation. One that
    /// cannot travel (a restoration, a local edit, an undescribed entry, an incomplete block) keeps the whole from being
    /// complete; nothing is simplified away.
    /// </summary>
    internal string Coverage()=>EffectiveHistory.Entries(Document.Entries).Where(Counts).All(Covered)?"complete":"partial";
    private bool Covered(HistoryEntry entry)
    {
        if(!Links.TryGetValue(entry.Id,out var link)||link.Op is not {} op)
            // The record of a studio template use adds nothing when its commits carry the block.
            return entry.Files.Count==0&&entry.Parameters.ContainsKey("RecordTemplateUse");
        if(op.Embedded.Any(UnavailableBlobs.Contains))return false;
        return BlockComplete(op.ApplicationId) is {} complete?complete:op.Coverage=="complete";
    }

    /// <summary>Plain diagnostics of the extension, for the history view and the export.</summary>
    internal IReadOnlyList<string> Report()
    {
        var lines=new List<string>();
        var entries=EffectiveHistory.Entries(Document.Entries).Where(Counts).ToArray();
        if(State is HistoryExtensionState.Absent&&Document.Entries.Count==0)return lines;
        lines.Add("Cobertura de Historial V3: "+(Coverage()=="complete"?"completa.":"parcial."));
        foreach(var group in Diagnostics.Where(d=>!d.Informational).GroupBy(d=>d.Message))lines.Add(group.Key+(group.Count()>1?$" ({group.Count()} veces)":""));
        int undescribed=entries.Count(e=>!Links.ContainsKey(e.Id)&&!(e.Files.Count==0&&e.Parameters.ContainsKey("RecordTemplateUse")));
        if(undescribed>0)lines.Add($"{undescribed} entradas sin operación registrada en Historial V3 (anteriores o no descritas).");
        var operations=entries.Where(e=>Links.TryGetValue(e.Id,out var l)&&l.Op is not null).Select(e=>Links[e.Id].Op!).ToArray();
        foreach(var group in operations.Where(o=>o.Coverage!="complete"&&o.Config["Block"] is null).GroupBy(o=>o.Reason??"Sin motivo registrado."))
            lines.Add($"{group.Count()} operaciones sin cobertura completa: {group.Key}");
        int incomplete=operations.Where(o=>o.Config["Block"] is not null).Select(o=>o.ApplicationId).Distinct().Count(id=>BlockComplete(id)==false);
        if(incomplete>0)lines.Add($"{incomplete} templates compuestos incompletos: no se pueden reproducir enteros.");
        return lines;
    }
}
