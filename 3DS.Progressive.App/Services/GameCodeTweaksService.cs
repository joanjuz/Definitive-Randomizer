using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// The small rule changes of the 3DS games that live in code (<see cref="CodeTweaks3ds"/>): instant text, no affection in battle, no Bag against
/// trainers, endless items and the experience of battles; the quick Pokémon Center, which is a script (<see cref="NurseScript3ds"/>); and what the capsule and the trades do not tell, which are texts (<see cref="GameSecretTexts"/>). One operation of the history changes any of them, on or off, and records only those.
/// </summary>
public sealed class GameCodeTweaksService:IProjectEditor
{
    internal const string ActionId="3ds.code-tweaks",Center="QuickCenter";
    internal static readonly (string Key,string Name)[] Fields=
    [
        (CodeTweaks3ds.Text,"Texto instantáneo"),(CodeTweaks3ds.Affection,"Quitar la mecánica de afecto en combate"),(CodeTweaks3ds.Bag,"Sin mochila contra entrenadores"),(CodeTweaks3ds.Fast,"Combates más rápidos"),
        (CodeTweaks3ds.Candy,"Caramelo Raro que no se gasta"),(CodeTweaks3ds.Repel,"Repelentes que no se gastan"),(CodeTweaks3ds.Cure,"Curas que no se gastan"),(CodeTweaks3ds.Exp,"Experiencia de los combates (%)"),(Center,"Centro Pokémon rápido"),
        (CodeTweaks3ds.Single,"Compra única en tiendas especiales"),(CodeTweaks3ds.Nurse,"La enfermera pone motes y recuerda movimientos"),
        (CodeTweaks3ds.Obey,"Los Pokémon intercambiados siempre obedecen"),
        (GameSecretTexts.Ability,"La Cápsula Habilidad no dice la habilidad nueva"),(GameSecretTexts.Trades,"Los intercambios no dicen qué Pokémon recibes")
    ];
    /// <summary>The items without limit of the single purchase, in the parameters: «50,79», or empty.</summary>
    internal const string UnlimitedKey=CodeTweaks3ds.Unlimited;
    internal static IEnumerable<string> Keys=>Fields.Select(f=>f.Key);
    /// <summary>The ones this game has here: in Gen7 the single purchase is in the shops and the obedience, beside the Mega forms.</summary>
    internal static IEnumerable<(string Key,string Name)> FieldsOf(string family)=>Fields.Where(f=>(f.Key!=CodeTweaks3ds.Single||Gen6SinglePurchase.Supports(family))&&(f.Key!=CodeTweaks3ds.Obey||CodeTweaks3ds.HasObedience(family)));
    internal static bool SupportsObedience(GameProjectSession project)=>CodeTweaks3ds.HasObedience(FamilyOf(project));
    internal static bool SupportsSinglePurchase(GameProjectSession project)=>Gen6SinglePurchase.Supports(FamilyOf(project));
    private readonly GameProjectSession _project;private readonly string _code,_battle,_scripts;private byte[] _codeHash,_battleHash,_scriptsHash;private readonly Guid _owner=Guid.NewGuid();
    private readonly string _family;
    internal static string? FamilyOf(GameProjectSession project){var c=project.GameConfiguration;return c.XY?"XY":c.ORAS?"ORAS":c.SM?"SM":c.USUM?"USUM":null;}
    internal static bool Supports(GameProjectSession project)=>CodeTweaks3ds.Supports(FamilyOf(project));
    internal static string CodePath(GameProjectSession project)=>GamePlayerLevelCapService.Find(project.GameConfiguration.ExeFS,"code.bin",false);
    internal static string BattlePath(GameProjectSession project)=>GamePlayerLevelCapService.Find(project.GameConfiguration.RomFS,GamePersistentItemsService.CroOf(project.GameConfiguration),true);
    internal static string ScriptsPath(GameProjectSession project)=>Path.Combine([project.GameConfiguration.RomFS,..NurseScript3ds.Archive(FamilyOf(project)!).Split('/')]);
    public GameCodeTweaksService(GameProjectSession project)
    {
        _project=project;_family=FamilyOf(project)??throw new NotSupportedException("Este juego no tiene estas mecánicas de código.");
        _code=CodePath(project);_battle=BattlePath(project);_codeHash=SHA256.HashData(File.ReadAllBytes(_code));_battleHash=SHA256.HashData(File.ReadAllBytes(_battle));
        // Without that archive only the quick Pokémon Center is missing.
        _scripts=ScriptsPath(project);_scriptsHash=File.Exists(_scripts)?SHA256.HashData(File.ReadAllBytes(_scripts)):[];
    }
    // Every language is read only when one of these is asked about.
    private GameSecretTexts? _texts;private GameSecretTexts Texts=>_texts??=new(_project,_family);
    private byte[] Scripts()=>_scriptsHash.Length==0?[]:GarcTransaction.ReadUnchanged(_scripts,_scriptsHash);
    public string Title=>"Mecánicas de código";
    public IReadOnlyList<RecordEntry> Entries=>[new(1,"Mecánicas de código")];
    public int MostExperience=>CodeTweaks3ds.MostExperience(_family);
    public IReadOnlyList<EditorGroup> RandomOptions=>[new("Mecánicas de código",[..FieldsOf(_family).Select(f=>f.Key==CodeTweaks3ds.Exp?new EditorField(f.Key,f.Name,100,CodeTweaks3ds.LeastExperience,MostExperience):new EditorField(f.Key,f.Name,0,0,1))])];
    /// <summary>What is on now and what cannot be changed, with the reason.</summary>
    /// <param name="texts">With the two that are texts, which take the longest to read.</param>
    public (IReadOnlyDictionary<string,int> Now,IReadOnlyDictionary<string,string> Blocked) State(bool texts=true)
    {
        var (now,blocked)=CodeTweaks3ds.Read(_family,GarcTransaction.ReadUnchanged(_code,_codeHash),GarcTransaction.ReadUnchanged(_battle,_battleHash));
        bool? quick=NurseScript3ds.Read(_family,Scripts());var why=new Dictionary<string,string>(blocked);var values=Values(now,quick==true);
        if(!Gen6SinglePurchase.Supports(_family)){why.Remove(CodeTweaks3ds.Single);values.Remove(CodeTweaks3ds.Single);}
        if(!CodeTweaks3ds.HasObedience(_family)){why.Remove(CodeTweaks3ds.Obey);values.Remove(CodeTweaks3ds.Obey);}
        if(quick is null)why[Center]="El guion de la enfermera no es el del juego: otra herramienta lo cambió, o es otra revisión.";
        if(texts)
        {
            var (kept,missing)=Texts.State();foreach(var (key,value) in kept)values[key]=value;foreach(var (key,reason) in missing)why[key]=reason;
        }
        return (values,why);
    }
    /// <summary>The items without limit that the project has now.</summary>
    internal string Unlimited=>Gen6SinglePurchase.Supports(_family)?Gen6SinglePurchase.Read(_family,GarcTransaction.ReadUnchanged(_code,_codeHash))?.Unlimited??"":"";
    private static Dictionary<string,int> Values(CodeTweaks t,bool quick)=>new(StringComparer.Ordinal)
    {
        [CodeTweaks3ds.Single]=t.SinglePurchase?1:0,
        [CodeTweaks3ds.Text]=t.InstantText?1:0,[CodeTweaks3ds.Affection]=t.NoAffection?1:0,[CodeTweaks3ds.Bag]=t.NoTrainerBag?1:0,[CodeTweaks3ds.Fast]=t.FastBattles?1:0,
        [CodeTweaks3ds.Candy]=t.EndlessCandy?1:0,[CodeTweaks3ds.Repel]=t.EndlessRepel?1:0,[CodeTweaks3ds.Cure]=t.EndlessCure?1:0,[CodeTweaks3ds.Exp]=t.Experience,[Center]=quick?1:0,[CodeTweaks3ds.Nurse]=t.NurseHelp?1:0,[CodeTweaks3ds.Obey]=t.TradesObey?1:0,
    };
    private static CodeTweaks From(IReadOnlyDictionary<string,int> v,string unlimited)=>new()
    {
        SinglePurchase=v.GetValueOrDefault(CodeTweaks3ds.Single)==1,Unlimited=v.GetValueOrDefault(CodeTweaks3ds.Single)==1?unlimited:"",
        InstantText=v[CodeTweaks3ds.Text]==1,NoAffection=v[CodeTweaks3ds.Affection]==1,NoTrainerBag=v[CodeTweaks3ds.Bag]==1,FastBattles=v[CodeTweaks3ds.Fast]==1,
        EndlessCandy=v[CodeTweaks3ds.Candy]==1,EndlessRepel=v[CodeTweaks3ds.Repel]==1,EndlessCure=v[CodeTweaks3ds.Cure]==1,Experience=v[CodeTweaks3ds.Exp],NurseHelp=v[CodeTweaks3ds.Nurse]==1,TradesObey=v.GetValueOrDefault(CodeTweaks3ds.Obey)==1,
    };
    public IReadOnlyList<EditorGroup> Read(int id)
    {
        if(id!=1)throw new ArgumentException("Registro inválido.");
        var now=State().Now;return [new("Estado",[..RandomOptions[0].Fields.Select(f=>f with{Value=now[f.Key]})])];
    }
    public EditorProposal Preview(IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope)
    {
        if(scope.Count!=1||scope[0]!=1)throw new ArgumentException("Registro inválido.");
        return Change(options);
    }
    /// <summary>The changes over what the project has now: only the keys given; the others stay as they are.</summary>
    /// <param name="unlimited">The items without limit of the single purchase; null leaves the list of the project.</param>
    internal EditorProposal Change(IReadOnlyDictionary<string,int> wanted,string? unlimited=null)
    {
        byte[] code=GarcTransaction.ReadUnchanged(_code,_codeHash),battle=GarcTransaction.ReadUnchanged(_battle,_battleHash),scripts=Scripts();
        bool texts=wanted.Keys.Any(GameSecretTexts.IsText);var (now,why)=State(texts);var next=new Dictionary<string,int>(now,StringComparer.Ordinal);
        foreach(var (key,value) in wanted){if(!next.ContainsKey(key))throw new ArgumentException("Opción desconocida: "+key);next[key]=value;}
        EditorValues.Validate([..RandomOptions.Select(g=>g with{Fields=[..g.Fields.Where(f=>next.ContainsKey(f.Key))]})],next);
        string had=Unlimited,list=unlimited is null?had:Gen6SinglePurchase.Text(Gen6SinglePurchase.Parse(unlimited));bool single=next.GetValueOrDefault(CodeTweaks3ds.Single)==1;
        if(!single){if(unlimited is {Length:>0})throw new ArgumentException("Activa también la compra única: los objetos sin límite son para ella.");list="";}
        var (newCode,newBattle)=CodeTweaks3ds.Apply(_family,code,battle,From(next,list));
        byte[] newScripts=now[Center]==next[Center]?scripts:NurseScript3ds.Apply(_family,scripts,next[Center]==1);
        var changed=FieldsOf(_family).Where(f=>next.ContainsKey(f.Key)&&now[f.Key]!=next[f.Key]).ToArray();bool listed=single&&list!=had;
        var parameters=new Dictionary<string,string>{["ActionId"]=ActionId};
        foreach(var f in changed)parameters[f.Key]=next[f.Key].ToString(CultureInfo.InvariantCulture);
        foreach(var f in changed.Where(f=>GameSecretTexts.IsText(f.Key)))
            if(why.TryGetValue(f.Key,out string? reason))throw new InvalidDataException(reason);
            else if(f.Key==GameSecretTexts.Trades&&next[f.Key]==0)throw new ArgumentException(GameSecretTexts.OneWay);
        static string Say(string key,int value)=>key==CodeTweaks3ds.Exp?value+" %":value==1?"Sí":"No";
        var changes=changed.Select((f,i)=>new BatchChange(i+1,"Mecánicas de código",f.Name,Say(f.Key,now[f.Key]),Say(f.Key,next[f.Key]))).ToList();
        if(single&&(listed||changed.Any(f=>f.Key==CodeTweaks3ds.Single)))parameters[UnlimitedKey]=list;
        if(listed)changes.Add(new(changes.Count+1,"Mecánicas de código","Objetos sin límite en la compra única",Names(had),Names(list)));
        var files=new List<FileChange>();IReadOnlyList<(string Path,byte[] Fingerprint)> dependencies=[];
        if(changes.Count==0)return new(_owner,Title,0,[new(_code,code,code),new(_battle,battle,battle)],[],parameters);
        // The file that does not change is still what the result was computed over.
        if(!code.AsSpan().SequenceEqual(newCode))files.Add(new(_code,code,newCode));else dependencies=[(_code,_codeHash)];
        if(!battle.AsSpan().SequenceEqual(newBattle))
        {
            var integrity=CroPreventiveIntegrity.Prepare(_battle,_project.GameConfiguration.RomFS,battle,CroIntegrity.Rebuild(newBattle),changes.Count+1);
            foreach(var (k,v) in integrity.Parameters)parameters[k]=v;
            files.AddRange(integrity.Files);changes.AddRange(integrity.Changes);dependencies=[..dependencies,..integrity.Dependencies];
        }
        else dependencies=[..dependencies,(_battle,_battleHash)];
        if(!scripts.AsSpan().SequenceEqual(newScripts))files.Add(new(_scripts,scripts,newScripts));
        if(changed.Any(f=>GameSecretTexts.IsText(f.Key)))
        {
            bool Changes(string key)=>changed.Any(f=>f.Key==key);
            var (made,read)=Texts.Change(Changes(GameSecretTexts.Ability)?next[GameSecretTexts.Ability]==1:null,Changes(GameSecretTexts.Trades));
            files.AddRange(made);dependencies=[..dependencies,..read];
        }
        return new(_owner,"Cambiar mecánicas de código",0,files,changes,parameters,dependencies);
    }
    private string Names(string list)=>list.Length==0?"Ninguno":string.Join(", ",Gen6SinglePurchase.Parse(list).Select(i=>i<_project.ItemNames.Count?_project.ItemNames[i]:"#"+i));
    /// <summary>What the special shops that take money sell now, for the list of items without limit.</summary>
    internal static IReadOnlyList<int> SoldOnce(GameProjectSession project)
    {
        return [..GameMart6Service.Inventories(project).Skip(Gen6SinglePurchase.FirstShop).SelectMany(s=>s).Where(i=>i is >0 and <Gen6SinglePurchase.MostItems&&!GameMart6Service.IsProtectedItem(i)).Distinct().Order()];
    }
    public void Save(int id,IReadOnlyDictionary<string,int> values)
    {
        using var manual=ManualOperationScope.Record(this,id,values);var proposal=Preview(values,[id]);CroPreventiveIntegrity.Mark(proposal.Parameters);Apply(proposal);
    }
    public void Apply(EditorProposal proposal)
    {
        if(proposal.Owner!=_owner)throw new InvalidOperationException("Propuesta de otra sesión.");
        if(proposal.Changes.Count==0)return;
        foreach(var (path,fingerprint) in proposal.Dependencies)GarcTransaction.ReadUnchanged(path,fingerprint);
        if(proposal.Files.Any(f=>f.Path==_battle))CroPreventiveIntegrity.Verify(_battle,proposal.Parameters,proposal.Dependencies);
        foreach(var file in proposal.Files)GarcTransaction.ReadUnchanged(file.Path,file.Fingerprint);
        _project.History.Commit(proposal.Files,Title,proposal.Action,proposal.Changes,proposal.Parameters);
        _codeHash=SHA256.HashData(File.ReadAllBytes(_code));_battleHash=SHA256.HashData(File.ReadAllBytes(_battle));
        if(_scriptsHash.Length!=0)_scriptsHash=SHA256.HashData(File.ReadAllBytes(_scripts));
        _texts=null;var now=State(proposal.Parameters.Keys.Any(GameSecretTexts.IsText)).Now;
        if(proposal.Parameters.TryGetValue(UnlimitedKey,out string? free)&&free!=Unlimited||FieldsOf(_family).Any(f=>proposal.Parameters.TryGetValue(f.Key,out string? v)&&v!=now[f.Key].ToString(CultureInfo.InvariantCulture)))throw new InvalidDataException("No coincide la relectura de las mecánicas de código.");
    }
}
