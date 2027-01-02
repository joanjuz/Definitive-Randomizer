using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// Describes, from what the journal commit already holds, the operations that are not data editors: native mechanics (the
/// instruction, never the patched binary), CSV templates with their own rules, and the edits that stay local (game text,
/// archives and resources), which are recorded only with the reason why they cannot travel.
/// </summary>
internal static class HistoryRegistryCapture
{
    internal const string LocalReason="Contiene texto del juego, recursos o archivos extraídos: es local y no se incorpora a un perfil.";
    private static readonly string[] Games=["XY","ORAS","SM","USUM"];
    private static readonly Dictionary<string,string> Mechanics=new(StringComparer.Ordinal)
    {
        [GameXYPlayerCapsService.ActionId]="patch.player-level-caps",[GameXYPlayerCapsService.OrasActionId]="patch.player-level-caps",
        [Gen6NatureMintService.ActionId]="patch.nature-mints",[Gen6NatureMintService.OrasActionId]="patch.nature-mints",["usum.nature-mints.install"]="patch.nature-mints",
        [Gen6MintIconService.ActionId]="patch.nature-mints-icons",[Gen6MintIconService.OrasActionId]="patch.nature-mints-icons",["usum.nature-mints.icons.install"]="patch.nature-mints-icons",
        [GameGen6PersistentItemsService.ActionId]="patch.persistent-items",[GameGen6MegaAbilitySyncService.ActionId]="patch.mega-ability-sync",
        ["usum.rare-candy-multiuse"]="patch.rare-candy",["oras.rare-candy-multiuse"]="patch.rare-candy",["xy.rare-candy-multiuse"]="patch.rare-candy",[GameCodeTweaksService.ActionId]="patch.code-tweaks",
        ["usum.disguise-unlock"]="patch.disguise",["usum.multitype-unlock"]="patch.multitype",["usum.rks-unlock"]="patch.alpha-system",
        ["opower.edit"]="patch.o-power",["shiny-rate.apply"]="patch.shiny-rate",["shiny-rate.restore"]="patch.shiny-rate",
        ["catchzones.enable"]="patch.catch-zones",["usum.move-relearner"]="patch.move-relearner",
        ["mega-evolution.unlock-from-start"]="patch.mega-unlock",[Gen7Adjustments.ObedienceActionId]="patch.gen7-adjustments",
        [Gen7Adjustments.UltraWarpHintActionId]="patch.gen7-adjustments",[GameXYTrainerClassService.ActionId]="patch.trainer-classes",
    };
    /// <summary>Mechanics whose journal entry carries no action identifier.</summary>
    private static readonly Dictionary<string,string> Modules=new(StringComparer.Ordinal)
    {["Persistent Items · USUM"]="patch.persistent-items",["Persistent Items · SM"]="patch.persistent-items",["Persistent Items · ORAS"]="patch.persistent-items",["Mega Ability Sync · USUM"]="patch.mega-ability-sync"};

    internal static HistoryOperation? Describe(string root,string game,string module,string action,IReadOnlyDictionary<string,string> parameters,
        IReadOnlyList<BatchChange> changes,IReadOnlyList<FileChange> files)
    {
        var capture=Capture(root,game,module,action,parameters,changes,files);
        return capture is null?null:HistoryCapture.Describe(root,capture,files);
    }

    /// <summary>
    /// What <see cref="Describe"/> records, before it becomes a history operation. P1.4-D4-A: a profile executor reads it from a diverted
    /// commit (its run is recorded once, by the runner, so the description itself would be suppressed).
    /// </summary>
    internal static CapturedOperation? Capture(string root,string game,string module,string action,IReadOnlyDictionary<string,string> parameters,
        IReadOnlyList<BatchChange> changes,IReadOnlyList<FileChange> files)
    {
        if(!Games.Contains(game,StringComparer.OrdinalIgnoreCase)||files.Count==0||parameters.ContainsKey("UndoOf"))return null;
        var manual=parameters.TryGetValue("ManualOperation",out var raw)?JsonNode.Parse(raw)!.AsObject():null;
        string kind=manual?["Kind"]?.GetValue<string>()??"";
        return Mechanic(root,game,module,action,parameters,kind,manual,files)??Template(module,action,parameters)??Local(module,action,parameters,changes,kind);
    }

    private static CapturedOperation? Mechanic(string root,string game,string module,string action,IReadOnlyDictionary<string,string> parameters,string kind,JsonObject? manual,IReadOnlyList<FileChange> files)
    {
        string? id=parameters.GetValueOrDefault("ActionId");
        string? type=id is not null&&Mechanics.TryGetValue(id,out var byId)?byId:Modules.GetValueOrDefault(module)??
            kind switch{"playercaps"=>"patch.player-level-caps","crointegrity"=>"patch.cro-integrity","shiny"=>"patch.shiny-rate",_=>null}??
            (action=="Aplicar recetas CRO"?"patch.cro-recipes":null);
        if(type is null)return null;
        string? enable=parameters.GetValueOrDefault("Enable");
        bool removal=id=="shiny-rate.restore"||GameXYPlayerCapsService.IsAction(id)&&enable=="0";
        var values=new JsonObject();
        foreach(var pair in parameters.OrderBy(p=>p.Key,StringComparer.Ordinal))
            if(pair.Key is not ("ActionId" or "ManualOperation" or "Seed" or "SeedPolicy")&&!pair.Value.Contains(root,StringComparison.OrdinalIgnoreCase))values[pair.Key]=pair.Value;
        var config=new JsonObject
        {
            ["Instruction"]=id??action,["State"]=removal?"removed":enable switch{"1"=>"enabled","0"=>"disabled",_=>"applied"},
            ["Requires"]=new JsonObject{["Game"]=game,["Capability"]=type},["Parameters"]=values
        };
        // The effective settings of a mechanic whose journal parameters only summarize them.
        if(manual?["Payload"] is {} payload&&kind is "playercaps" or "crointegrity" or "shiny")config["Settings"]=payload.DeepClone();
        else if(type=="patch.o-power"&&manual?["Payload"] is JsonObject record&&record["Fields"] is JsonArray fields)
            config["Settings"]=new JsonObject{["Record"]=record["Id"]!.DeepClone(),["Values"]=new JsonObject(fields.Select(f=>KeyValuePair.Create(f!.GetValue<string>(),record["Values"]![f.GetValue<string>()]?.DeepClone())))};
        bool recipes=type=="patch.cro-recipes";
        // HOTFIX-02: the authorized integrity repair is recorded (RepairIntegrity and its details are in Parameters), but recipes do not
        // replay it until profiles integrate it (P1.4), so the entry does not claim exact reproduction.
        // P1.4-D4-D: Profile V2 reproduces the Disguise installer's repair when it recorded its authorization (RepairIntegrity=1) and its details;
        // recipes and Batch still do not. Only the complete record the installer writes counts; entries recorded before keep what they said.
        if(type=="patch.disguise"&&parameters.GetValueOrDefault(GameDisguiseUnlockService.RepairKey)=="1"&&
            new[]{"IntegrityRepair","IntegrityBattleHeader","IntegrityInventory"}.All(parameters.ContainsKey))return new(type,config)
        {
            Preconditions=HistoryRecords.Before(root,files),Coverage="complete",Potential="exact",
            Reason="Incluye la reparación asistida de integridad CRO/CRR autorizada en el instalador: la reproduce un perfil (P1.4-D4-D), no las recetas ni Batch."
        };
        if(parameters.ContainsKey("IntegrityRepair"))return new(type,config)
        {
            Preconditions=HistoryRecords.Before(root,files),Coverage="partial",Potential="none",
            Reason="Incluye una reparación asistida de integridad CRO/CRR autorizada en el instalador; las recetas no la reproducen todavía (P1.4)."
        };
        return new(type,config)
        {
            Preconditions=HistoryRecords.Before(root,files),Coverage=recipes?"none":"complete",Potential=recipes?"none":"exact",
            Reason=recipes?"Las recetas CRO son archivos externos con bytes del juego: no se incorporan.":null
        };
    }

    /// <summary>A CSV template applied from an editor, with the portable content the Global Template already uses.</summary>
    internal static CapturedOperation? Template(string module,string action,IReadOnlyDictionary<string,string> parameters)
    {
        var entry=new HistoryEntry(Guid.NewGuid(),DateTimeOffset.UtcNow,module,action,[],new Dictionary<string,string>(parameters),[]);
        if(!TemplateApplicationHistory.IsTemplateEntry(entry))return null;
        var missing=new List<string>();var operation=TemplateApplicationHistory.Capture(entry,missing);
        if(operation?["Payload"] is not JsonObject payload)
            return new("template.csv",new JsonObject{["TemplateKind"]=parameters.GetValueOrDefault("TemplateKind")??""}){Coverage="none",Potential="none",Reason="El historial no conserva el contenido del CSV."};
        var config=(JsonObject)payload.DeepClone();var embedded=new List<byte[]>();
        if(config["Csv"]?.GetValue<string>() is {} text)embedded.Add(Encoding.UTF8.GetBytes(text));
        else if(config["CsvBase64"]?.GetValue<string>() is {} base64)embedded.Add(Convert.FromBase64String(base64));
        foreach(string key in new[]{"Csv","CsvBase64","HistoryEntry","AppliedUtc"})config.Remove(key);
        bool complete=embedded.Count>0||config["LegacyDefault"] is null;
        return new("template.csv",config){Embedded=embedded,Coverage=complete?"complete":"partial",Potential=complete?"exact":"rules",
            Reason=complete?null:"Usa el CSV incluido con la aplicación, que no se incorpora."};
    }

    private static CapturedOperation? Local(string module,string action,IReadOnlyDictionary<string,string> parameters,IReadOnlyList<BatchChange> changes,string kind)
    {
        string? type=module is "Historia y textos"?action=="Randomizar diálogos protegidos"?"text.randomize":"text.edit":
            module=="Diálogos de intercambios"?"text.edit":module=="GARC Shuffler"?"garc.shuffle":
            module=="SMDH"||module.StartsWith("Animaciones de título",StringComparison.Ordinal)||module.StartsWith("Pantallas de título",StringComparison.Ordinal)||kind=="resources"?"resource.replace":
            module=="Restauración"&&action=="Restaurar archivos seleccionados"?"local.restore":null;
        if(type is null)return null;
        // Counts and identifiers only: no text, no values of the change, no content.
        var config=new JsonObject{["Local"]=true,["Module"]=module,["Changes"]=changes.Count};
        foreach(string key in new[]{"Bank","Language","Languages"})if(parameters.TryGetValue(key,out var value))config[key]=value;
        var rng=OperationTypeRegistry.Get(type).Kind==OperationTypeRegistry.Random&&int.TryParse(parameters.GetValueOrDefault("PreviewSeed"),out int seed)?RngContext.Legacy(seed,RngContext.LocalRandom):null;
        return new(type,config){Rng=rng,Coverage="none",Potential="none",Reason=LocalReason};
    }
}
