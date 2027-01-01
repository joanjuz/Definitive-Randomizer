using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core.NX;
namespace ThreeDS.Progressive.Services.Switch;
internal sealed record SwitchRecipeAction(string Kind,JsonElement Parameters);
internal sealed record SwitchPersonalEdit(int Entry,string Field,int Value);
internal sealed record SwitchDataReplay(SwordShieldDataSection Section,SwordShieldDataOptions? Options,IReadOnlyList<SwordShieldDataEdit>? Edits,IReadOnlyList<int>? Scope);
internal sealed record SwitchWorldEdit(string Region,string Group,string Field,int Value);
/// <summary>Level Up view saves: personal entry → [move, level] pairs, the whole list.</summary>
internal sealed record SwitchLearnsetReplay(IReadOnlyDictionary<int,int[][]> Sets);
internal sealed record SwitchWorldReplay(bool Items,IReadOnlyList<SwitchWorldEdit> Edits)
{
    /// <summary>The same edits by region, "group|field=value" separated by ";": thousands of them fit in a profile. Null in the recipes the app records.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyDictionary<string,string>? Compact {get;init;}
    internal static SwitchWorldReplay Pack(bool items,IEnumerable<SwitchWorldEdit> edits)=>new(items,[]){Compact=edits.GroupBy(e=>e.Region).ToDictionary(g=>g.Key,g=>string.Join(";",g.Select(e=>e.Group+"|"+e.Field+"="+e.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))))};
    internal IReadOnlyList<SwitchWorldEdit> All()=>Compact is null?Edits:[..Edits,..Compact.SelectMany(r=>r.Value.Split(';').Select(text=>
    {
        int bar=text.IndexOf('|'),equal=text.LastIndexOf('=');
        if(bar<1||equal<bar+2||!int.TryParse(text.AsSpan(equal+1),System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int value))throw new InvalidDataException("Cambio del mundo no válido: "+r.Key);
        return new SwitchWorldEdit(r.Key,text[..bar],text[(bar+1)..equal],value);
    }))];
}
internal sealed record SwitchGlobalPreview(Guid Owner,string InputRevision,string ResultRevision,SwordShieldProject Staged,int Actions,int Changes,long InputEpoch,JsonObject AppliedRecipe);
internal sealed partial class SwordShieldProject
{
    private long _mutationEpoch;
    private readonly List<SwitchRecipeAction> _recipeJournal=new();
    internal int OperationCount=>_recipeJournal.Count;
    private void AppendRecipe(SwitchRecipeAction action){_recipeJournal.Add(action);_mutationEpoch++;}
    private static SwitchRecipeAction RecipeAction<T>(string kind,T value)=>new(kind,JsonSerializer.SerializeToElement(value));
    private void RecordPersonal(SwordShieldEditPreview preview)=>AppendRecipe(preview.RandomOptions is {} random?RecipeAction("personal.random",random):RecipeAction("personal.manual",preview.Changes.Select(c=>new SwitchPersonalEdit(c.Entry,c.Field,c.After)).ToArray()));
    private SwitchRecipeAction CaptureDataAction(SwordShieldDataPreview preview)
    {
        if(preview.Tables is {} tables)return RecipeAction(tables.Kind,tables.Values);
        if(preview.Learnsets is {} sets)return RecipeAction("learnset.manual",new SwitchLearnsetReplay(sets.ToDictionary(p=>p.Key,p=>p.Value.Select(m=>new[]{m.Move,m.Level}).ToArray())));
        var map=preview.Options is null?ReadData(preview.Section).ToDictionary(c=>(c.Resource,c.Location,c.Field),c=>c.Key):null;var edits=map is null?null:preview.Result.Changes.Select(c=>new SwordShieldDataEdit(map[(c.Resource,c.Location,c.Field)],c.After)).ToArray();
        return RecipeAction(preview.Options is null?"data.manual":"data.random",new SwitchDataReplay(preview.Section,preview.Options,edits,preview.Scope));
    }
    private SwitchRecipeAction CaptureGameplayAction(SwordShieldGameplayPreview preview)
    {
        var o=preview.Options;if(o.Trainers||o.VisibleEncounters||o.HiddenEncounters||o.VisibleItems||o.HiddenItems||o.FieldTms||o.Raids is not null||o.RaidRewards is not null||o.WildLevelPercent is not (null or 100)||o.Adventures is not null)return RecipeAction("gameplay.random",o);
        bool items=preview.Result.Changes.All(c=>c.Resource==SwordShieldGameplay.PlacementPath);var rows=ReadWorld(items).ToDictionary(c=>(c.Resource,c.Region+" · "+c.Group,c.Field));var edits=preview.Result.Changes.Select(change=>{var row=rows[(change.Resource,change.Location,change.Field)];return new SwitchWorldEdit(row.Region,row.Group,row.Field,change.After);}).ToArray();return RecipeAction("world.manual",new SwitchWorldReplay(items,edits));
    }
    internal JsonObject CaptureGlobal()
    {
        RequireEditable();VerifySource();if(SurpriseEnabled)throw new NotSupportedException("Retira el prototipo nativo antiguo antes de crear una receta global.");
        // Manual overrides follow randomization; runtime derives caps from the final teams.
        int Phase(SwitchRecipeAction a)=>a.Kind.StartsWith("runtime.")?2:a.Kind.EndsWith(".manual")?1:0;
        int Module(SwitchRecipeAction a)
        {
            if(a.Kind=="personal.random")return 1;if(a.Kind=="tutors.random")return 3;
            if(a.Kind=="data.random"){var section=a.Parameters.Deserialize<SwitchDataReplay>()!.Section;return section switch{SwordShieldDataSection.Moves=>0,SwordShieldDataSection.Evolutions=>2,SwordShieldDataSection.Learnsets or SwordShieldDataSection.EggMoves or SwordShieldDataSection.MoveLists=>3,SwordShieldDataSection.Machines=>4,SwordShieldDataSection.Statics or SwordShieldDataSection.Gifts or SwordShieldDataSection.Trades=>5,SwordShieldDataSection.Items or SwordShieldDataSection.Pickup=>7,SwordShieldDataSection.Shops=>8,_=>9};}
            if(a.Kind=="gameplay.random")return a.Parameters.Deserialize<SwordShieldGameplayOptions>()!.Trainers?9:6;return 0;
        }
        var actions=_recipeJournal.OrderBy(Phase).ThenBy(a=>Phase(a)==0?Module(a):0).Select(a=>(JsonNode?)JsonSerializer.SerializeToNode(a)).ToArray();if(actions.Length==0)throw new InvalidOperationException("El historial no contiene operaciones reproducibles.");
        return new JsonObject { ["Format"]="DefinitiveRandomizer.SwitchGlobal",["Version"]=1,["Name"]="Global Template · Espada/Escudo",["TitleId"]=Identity.TitleId,["BuildId"]=Identity.BuildId,["RuntimeProvider"]=_recipeJournal.Any(a=>a.Kind=="runtime.options")?PokeFeurPackage.Commit:null,["Actions"]=new JsonArray(actions)};
    }
    internal static JsonObject ReadGlobal(string path)
    {if(new FileInfo(path).Length>16_000_000)throw new InvalidDataException("Template demasiado grande.");return JsonNode.Parse(File.ReadAllText(path),documentOptions:new JsonDocumentOptions{MaxDepth=64}) as JsonObject??throw new InvalidDataException("Template inválido.");}
    private IReadOnlyList<SwitchRecipeAction> ValidateGlobal(JsonObject document)
    {
        if(document["Format"]?.GetValue<string>()!="DefinitiveRandomizer.SwitchGlobal"||document["Version"]?.GetValue<int>()!=1)throw new InvalidDataException("Se requiere un Global Template de Switch v1. Las recetas de 3DS no se convierten automáticamente.");
        if(document["TitleId"]?.GetValue<string>()!=Identity.TitleId||document["BuildId"]?.GetValue<string>()!=Identity.BuildId)throw new InvalidDataException("El juego o Build ID del template no coincide.");
        if(document["Actions"] is not JsonArray array||array.Count is <1 or >10000)throw new InvalidDataException("Lista de acciones inválida.");var result=new List<SwitchRecipeAction>();int phase=0;
        foreach(var node in array){var action=node?.Deserialize<SwitchRecipeAction>()??throw new InvalidDataException("Acción vacía.");if(action.Kind is not ("personal.random" or "personal.manual" or "data.random" or "data.manual" or "learnset.manual" or "tables.layout" or "tables.manual" or "gameplay.random" or "world.manual" or "text.manual" or "tutors.random" or "tutors.manual" or "runtime.options" or "runtime.remove" or "runtime.affection" or "runtime.trainer-bag" or "runtime.trade-any" or "runtime.type-chart" or "runtime.code-tweaks"))throw new NotSupportedException("Acción no soportada: "+action.Kind);int next=action.Kind.StartsWith("runtime.")?2:action.Kind.EndsWith(".manual")?1:0;if(next<phase)throw new InvalidDataException("Orden inválido: randomización, cambios manuales y finalmente runtime.");if(action.Kind=="runtime.options"){var options=action.Parameters.Deserialize<PokeFeurOptions>()??throw new InvalidDataException("Faltan opciones del runtime.");options.ValidateFeatureAvailability();}phase=next;result.Add(action);}if(result.Any(a=>a.Kind=="runtime.options")&&document["RuntimeProvider"]?.GetValue<string>()!=PokeFeurPackage.Commit)throw new InvalidDataException("La versión del runtime del template no coincide con el módulo integrado.");return result;
    }
    private int ChangeCount=>_history.Count+_dataHistory.Sum(h=>h.Changes.Count)+_textHistory.Sum(h=>h.Changes.Count)+_tutorHistory.Sum(h=>h.Changes.Count)+_gameplayHistory.Sum(h=>h.Changes.Count)+_pokeHistory.Sum(h=>h.Changes.Count)+_affectionHistory.Count+_trainerBagHistory.Count+_tradeAnyHistory.Count+_codeTweaksHistory.Count;
    private void CopyStateTo(SwordShieldProject target)
    {
        if(!string.Equals(target.Root,Root,StringComparison.OrdinalIgnoreCase)||target.SourceHash!=SourceHash||target.Identity.BuildId!=Identity.BuildId)throw new InvalidOperationException("El origen cambió durante la preparación de la sesión aislada.");
        target.OwnCopy=OwnCopy;target._mutationEpoch=_mutationEpoch;target._draft=(byte[])_draft.Clone();
        void Map(Dictionary<string,byte[]> source,Dictionary<string,byte[]> output){output.Clear();foreach(var p in source)output.Add(p.Key,(byte[])p.Value.Clone());}
        Map(_gameplayOriginal,target._gameplayOriginal);Map(_gameplayDraft,target._gameplayDraft);Map(_pokeDraft,target._pokeDraft);Map(_surpriseDraft,target._surpriseDraft);
        target._dependencies.Clear();foreach(var p in _dependencies)target._dependencies.Add(p.Key,p.Value);
        target._history.Clear();target._history.AddRange(_history);target._randomizations.Clear();target._randomizations.AddRange(_randomizations);target._dataHistory.Clear();target._dataHistory.AddRange(_dataHistory);target._gameplayHistory.Clear();target._gameplayHistory.AddRange(_gameplayHistory);target._pokeHistory.Clear();target._pokeHistory.AddRange(_pokeHistory);target._surpriseHistory.Clear();target._surpriseHistory.AddRange(_surpriseHistory);target._recipeJournal.Clear();target._recipeJournal.AddRange(_recipeJournal);
        CopyAffectionTo(target);CopyTrainerBagTo(target);CopyTradeAnyTo(target);CopyTypeChartTo(target);CopyTutorsTo(target);CopyCodeTweaksTo(target);target._textHistory.Clear();target._textHistory.AddRange(_textHistory);target.PokeFeurCurrent=PokeFeurCurrent;target._pokeCaps=_pokeCaps;target._pokeProfileChecked=_pokeProfileChecked;target._surpriseSourceChecked=_surpriseSourceChecked;target._trainerPaths=_trainerPaths?.ToArray();target._dataListings.Clear();foreach(var p in _dataListings)target._dataListings.Add(p.Key,p.Value.ToArray());
    }
    private SwitchRecipeAction Replay(SwitchRecipeAction action,CancellationToken token,bool keepSeeds=false)
    {
        T Read<T>(){try{return action.Parameters.Deserialize<T>(new JsonSerializerOptions{UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow})??throw new InvalidDataException("Parámetros incompletos: "+action.Kind);}catch(JsonException ex){throw new InvalidDataException("Parámetros incompatibles en "+action.Kind+": "+ex.Message,ex);}}
        // A Profile V2 run brings the seeds it derived (dr-seed-1): they are kept. A Global Template replay draws new ones.
        if(!keepSeeds)switch(action.Kind)
        {
            case "personal.random":action=RecipeAction(action.Kind,Read<SwordShieldRandomOptions>() with{Seed=SwitchSeed.New32()});break;
            case "data.random":var data=Read<SwitchDataReplay>();if(data.Options is null)throw new InvalidDataException("Faltan opciones de randomización.");action=RecipeAction(action.Kind,data with{Options=data.Options with{Seed=SwitchSeed.New32()}});break;
            case "data.manual":if(Read<SwitchDataReplay>().Options is not null)throw new InvalidDataException("Una acción manual no puede contener randomización.");break;
            case "gameplay.random":action=RecipeAction(action.Kind,Read<SwordShieldGameplayOptions>() with{Seed=SwitchSeed.New32()});break;
            case "runtime.options":action=RecipeAction(action.Kind,Read<PokeFeurOptions>() with{Seed=SwitchSeed.New64()});break;
            case "tutors.random":action=RecipeAction(action.Kind,Read<SwitchTutorRandomReplay>() with{Seed=SwitchSeed.New32()});break;
            case "runtime.type-chart":action=RecipeAction(action.Kind,Read<SwitchTypeChartReplay>() with{Seed=SwitchSeed.New32()});break;
        }
        switch(action.Kind)
        {
            case "personal.random":var personal=PreviewRandom(Read<SwordShieldRandomOptions>());Apply(personal);action=RecipeAction(action.Kind,personal.RandomOptions!);break;
            case "personal.manual":Apply(PreviewPersonalEdits(Read<SwitchPersonalEdit[]>()));break;
            case "data.random":case "data.manual":var data=Read<SwitchDataReplay>();var dataPreview=PreviewData(data.Section,data.Edits,data.Options,data.Scope);ApplyData(dataPreview);action=RecipeAction(action.Kind,data with{Options=dataPreview.Options,Scope=dataPreview.Scope});break;
            case "learnset.manual":var learnsets=Read<SwitchLearnsetReplay>();if(learnsets.Sets.Values.Any(list=>list.Any(m=>m.Length!=2)))throw new InvalidDataException("Lista de Level Up inválida.");
                ApplyData(PreviewLearnsets(learnsets.Sets.ToDictionary(p=>p.Key,p=>(IReadOnlyList<SwordShieldLearnMove>)p.Value.Select(m=>new SwordShieldLearnMove(m[0],m[1])).ToArray())));break;
            case "tables.layout":case "tables.manual":ApplyData(PreviewTables(action.Kind,Read<SwordShieldTableValues>()));break;
            case "gameplay.random":ApplyGameplay(PreviewGameplay(Read<SwordShieldGameplayOptions>()));break;
            case "world.manual":var world=Read<SwitchWorldReplay>();var worldRows=ReadWorld(world.Items).ToDictionary(c=>(c.Region,c.Group,c.Field));ApplyGameplay(PreviewWorld(world.Items,world.All().Select(e=>new SwordShieldDataEdit(worldRows[(e.Region,e.Group,e.Field)].Key,e.Value)).ToArray()));break;
            case "text.manual":var texts=Read<SwitchTextReplay>();ChangeTextCore(texts.File,texts.Lines);break;
            case "tutors.random":RandomizeTutorsCore(Read<SwitchTutorRandomReplay>());break;
            case "tutors.manual":SetTutors(Read<SwitchTutorManualReplay>().Moves,null);break;
            case "runtime.options":var runtime=PreviewPokeFeur(PokeFeurPackage.BuiltIn(Identity.TitleId),Read<PokeFeurOptions>());ApplyPokeFeur(runtime);action=RecipeAction(action.Kind,runtime.Options);break;
            case "runtime.remove":RemovePokeFeur();break;
            case "runtime.affection":SetAffectionRemoved(Read<SwitchAffectionReplay>().Removed);break;
            case "runtime.trainer-bag":SetTrainerBagHidden(Read<SwitchTrainerBagReplay>().Hidden);break;
            case "runtime.type-chart":ChangeTypeChart(Read<SwitchTypeChartReplay>());break;
            case "runtime.code-tweaks":SetCodeTweaksCore(Read<SwitchCodeTweaks>());break;
            case "runtime.trade-any":SetTradesAcceptAny(Read<SwitchTradeAnyReplay>().Enabled);break;
        }
        return action;
    }
    internal SwitchGlobalPreview PreviewGlobal(JsonObject document,CancellationToken token=default,bool keepSeeds=false)
    {
        RequireEditable();VerifySource();if(SurpriseEnabled)throw new NotSupportedException("Retira el prototipo nativo antiguo antes de aplicar Global Template.");var actions=ValidateGlobal((JsonObject)document.DeepClone());string input=RevisionHash;long epoch=_mutationEpoch;int before=ChangeCount;var staged=Open(Root);CopyStateTo(staged);var applied=(JsonObject)document.DeepClone();var nodes=(JsonArray)applied["Actions"]!;for(int i=0;i<actions.Count;i++){token.ThrowIfCancellationRequested();var executed=staged.Replay(actions[i],token,keepSeeds);((JsonObject)nodes[i]!)["Parameters"]=JsonSerializer.SerializeToNode(executed.Parameters);}staged.VerifySource();return new(_id,input,staged.RevisionHash,staged,actions.Count,staged.ChangeCount-before,epoch,applied);
    }
    internal void ApplyGlobal(SwitchGlobalPreview preview)=>Guarded(()=>ApplyGlobalCore(preview));
    private void ApplyGlobalCore(SwitchGlobalPreview preview)
    {RequireEditable();VerifySource();if(preview.Owner!=_id||preview.InputRevision!=RevisionHash||preview.InputEpoch!=_mutationEpoch||_surpriseHistory.Count!=preview.Staged._surpriseHistory.Count||preview.ResultRevision!=preview.Staged.RevisionHash)throw new InvalidOperationException("La vista previa global quedó desactualizada.");preview.Staged.VerifySource();preview.Staged.CopyStateTo(this);_mutationEpoch++;}
    internal string GlobalHistorySummary(SwordShieldProject? before=null)=>string.Join("\n",_history.Skip(before?._history.Count??0).Select(c=>$"Pokémon #{c.Entry} · {c.Field}: {c.Before} → {c.After}").Concat(_dataHistory.Skip(before?._dataHistory.Count??0).SelectMany(h=>h.Changes.Select(c=>$"{h.Section} · {c.Location} · {c.Field}: {c.Before} → {c.After}"))).Concat(_textHistory.Skip(before?._textHistory.Count??0).SelectMany(h=>h.Changes.Select(c=>$"Textos · {h.File} · línea {c.Line}: {c.Before} → {c.After}"))).Concat(_gameplayHistory.Skip(before?._gameplayHistory.Count??0).SelectMany(h=>h.Changes.Select(c=>$"{c.Location} · {c.Field}: {c.Before} → {c.After}"))).Concat(_pokeHistory.Skip(before?._pokeHistory.Count??0).SelectMany(h=>h.Changes.Select(c=>$"Runtime · {c.Parameter}: {c.Before} → {c.After}"))).Concat(_gameplayHistory.Skip(before?._gameplayHistory.Count??0).SelectMany(h=>(h.Warnings??Array.Empty<string>()).Select(w=>"Aviso · "+w))));
}
