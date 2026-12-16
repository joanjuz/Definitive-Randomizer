using System.IO;
using System.Security.Cryptography;
using ThreeDS.Progressive.Models;
using pk3DS.Core.Modding.Research;
namespace ThreeDS.Progressive.Services;
/// <summary>«Habilidades especiales · Disfraz en otras especies» (Ultra Sun / Ultra Moon). Writes Battle.cro and static.crr.</summary>
public sealed class GameDisguiseUnlockService:IProjectEditor
{
    internal const string Entry="Permitir Disfraz en otras especies";
    private readonly GameProjectSession _project;private readonly string _battlePath,_crrPath;private readonly string? _ncchPath;
    private byte[] _battleHash,_crrHash;private readonly Guid _owner=Guid.NewGuid();
    public string Title=>"Habilidades especiales · Disfraz";
    public IReadOnlyList<RecordEntry> Entries=>[new(1,Entry)];
    internal const string RepairKey="RepairIntegrity";
    private static readonly AsyncLocal<bool> RecordedRepair=new();
    /// <summary>
    /// P1.4-D4-D: the run of a Profile V2 operation that recorded this installer's authorized repair (RepairIntegrity=1 with its details). Only
    /// that executor opens it, after checking the record; recipes and Batch still never repair. The repair itself is unchanged.
    /// </summary>
    internal static IDisposable AuthorizeRecordedRepair(){bool previous=RecordedRepair.Value;RecordedRepair.Value=true;return new Release(previous);}
    private sealed class Release(bool previous):IDisposable{public void Dispose()=>RecordedRepair.Value=previous;}
    public IReadOnlyList<EditorGroup> RandomOptions=>[new("Disfraz",[new("Enable","1 = permitir · 0 = solo Mimikyu. Un Pokémon con Disfraz anula el primer golpe una vez por combate, sin cambiar de forma; no asigna la habilidad a nadie",1,0,1)]),
        new("Integridad CRO/CRR",[new(RepairKey,"1 = si los hashes de Battle.cro o su entrada en static.crr están desactualizados, repararlos en esta misma operación (se muestra en la vista previa; no acredita código desconocido) · 0 = no reparar",0,0,1)])];
    public GameDisguiseUnlockService(GameProjectSession project)
    {
        if(!project.GameConfiguration.USUM)throw new NotSupportedException("Disfraz en otras especies solo está disponible para Ultra Sol y Ultra Luna.");
        _project=project;var config=project.GameConfiguration;
        _battlePath=GamePlayerLevelCapService.Find(config.RomFS,"Battle.cro",true);
        _crrPath=Path.Combine(config.RomFS,".crr","static.crr");
        _ncchPath=new[]{"ncchheader.bin","HeaderNCCH0.bin","HeaderNCCH.bin"}.Select(n=>Path.Combine(project.ProjectRoot,n)).FirstOrDefault(File.Exists);
        foreach(var path in new[]{_battlePath,_crrPath})if(!File.Exists(path))throw new FileNotFoundException("Falta "+Path.GetFileName(path)+".");
        _battleHash=SHA256.HashData(File.ReadAllBytes(_battlePath));_crrHash=SHA256.HashData(File.ReadAllBytes(_crrPath));
        var assessed=Assess(File.ReadAllBytes(_battlePath),File.ReadAllBytes(_crrPath));
        if(!assessed.Inspection.Report.CanApply)throw new InvalidDataException("No se modificó ningún archivo. "+Explain(assessed));
    }
    /// <summary>What the installer consults when no repair is involved (P1.4-D4-B): Battle.cro, static.crr and the NCCH header.</summary>
    internal IReadOnlyList<string> Consulted=>[_battlePath,_crrPath,..new[]{_ncchPath}.OfType<string>()];
    /// <summary>The CRO inventory other than Battle.cro, read for the integrity plan; their fingerprints become proposal dependencies.</summary>
    private string[] OtherCroPaths()=>Directory.GetFiles(Path.GetDirectoryName(_battlePath)!)
        .Where(p=>Path.GetExtension(p).Equals(".cro",StringComparison.OrdinalIgnoreCase)&&!Path.GetFullPath(p).Equals(Path.GetFullPath(_battlePath),StringComparison.OrdinalIgnoreCase))
        .Select(Path.GetFullPath).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    private (string Path,byte[] Data)[] OtherCros()=>OtherCroPaths().Select(p=>(p,File.ReadAllBytes(p))).ToArray();
    /// <summary>
    /// The patch state of the files as they are, or, when only their integrity fails and it is repairable, of the repaired bytes.
    /// The full inspection (title, code windows, hooks, conflicts) always runs again on the bytes that would be written.
    /// </summary>
    private sealed record Assessment(MultitypeUnlockInspection Inspection,CroIntegrityPlan? Plan,(string Path,byte[] Data)[] Others);
    private Assessment Assess(byte[] battle,byte[] crr)
    {
        var direct=Inspect(battle,crr);
        if(direct.State!=MultitypeUnlockState.NotAccredited||TitleId() is not (DisguiseUnlockPatch.UltraSunTitleId or DisguiseUnlockPatch.UltraMoonTitleId))return new(direct,null,[]);
        var others=OtherCros();
        var plan=CroIntegrityAssist.Plan("Battle.cro",battle,others.Select(o=>o.Data).ToArray(),crr,others.Select(o=>Path.GetFileName(o.Path)).ToArray());
        if(plan.Status!=CroIntegrityStatus.Repairable)return new(direct,plan,others);
        var repaired=Inspect(plan.Cro,plan.Crr);
        return repaired.State is MultitypeUnlockState.Original or MultitypeUnlockState.Installed?new(repaired,plan,others):new(repaired,plan with {Status=CroIntegrityStatus.Unrepairable,Summary="la integridad CRO/CRR está desactualizada, pero repararla no basta: el bloqueo anterior no es de integridad."},others);
    }
    private static string Explain(Assessment a)=>GamePlayerLevelCapService.Describe(a.Inspection.Report)+
        (a.Plan is {Status:CroIntegrityStatus.Unrepairable} p?" Integridad: "+p.Summary:"");
    private ulong? TitleId()=>RareCandyMultiUsePatch.ReadTitleId(_ncchPath is null?null:File.ReadAllBytes(_ncchPath));
    private MultitypeUnlockInspection Inspect(byte[] battle,byte[] crr)=>DisguiseUnlockPatch.Inspect(TitleId(),battle,crr);
    public IReadOnlyList<EditorGroup> Read(int id)
    {
        if(id!=1)throw new ArgumentException("Registro inválido.");
        var state=Assess(GarcTransaction.ReadUnchanged(_battlePath,_battleHash),GarcTransaction.ReadUnchanged(_crrPath,_crrHash)).Inspection.State;
        return[new("Estado",[new("Enable","Disfraz permitido en otras especies",state==MultitypeUnlockState.Installed?1:0,0,1)])];
    }
    public EditorProposal Preview(IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope)
    {
        // Record saves and recipes older than the integrity option carry only «Enable»: they never repair.
        var values=new Dictionary<string,int>(options);values.TryAdd(RepairKey,0);
        EditorValues.Validate(RandomOptions,values);
        if(!scope.Contains(1)||scope.Any(i=>i!=1))throw new ArgumentException("Selecciona «"+Entry+"».");
        bool enable=values["Enable"]==1,repair=values[RepairKey]==1;
        // Recipes replay without dialogs: the assisted repair is not reproduced from them until profiles integrate it (P1.4).
        if(repair&&HistoryCapture.IsSuppressed&&!RecordedRepair.Value)throw new InvalidDataException("No se modificó ningún archivo. La reparación asistida de integridad CRO/CRR no se reproduce desde recetas ni Batch; aplícala desde el instalador.");
        byte[] battle=GarcTransaction.ReadUnchanged(_battlePath,_battleHash),crr=GarcTransaction.ReadUnchanged(_crrPath,_crrHash);
        var parameters=new Dictionary<string,string>{{"ActionId","usum.disguise-unlock"},{"Enable",enable?"1":"0"}};
        string action=enable?"Permitir Disfraz en otras especies":"Restaurar Disfraz solo para Mimikyu";
        var assessed=Assess(battle,crr);var plan=assessed.Plan is {Status:CroIntegrityStatus.Repairable} p?p:null;
        if(!assessed.Inspection.Report.CanApply)throw new InvalidDataException("No se modificó ningún archivo. "+Explain(assessed));
        bool reached=assessed.Inspection.State==(enable?MultitypeUnlockState.Installed:MultitypeUnlockState.Original);
        if(reached&&plan is null)return new(_owner,action,0,[],[],parameters);
        if(plan is not null&&!repair)
            throw new InvalidDataException("No se modificó ningún archivo. "+(reached?"Disfraz ya está "+(enable?"instalado":"retirado")+", pero ":"")+plan.Summary+" Activa «Integridad CRO/CRR» (1) para repararla en esta misma operación y revisa la vista previa.");
        byte[] sourceBattle=plan?.Cro??battle,sourceCrr=plan?.Crr??crr;
        // Already in the requested state with stale integrity: the authorized repair is the whole proposal, the code is not touched.
        var output=reached?new DisguiseUnlockFiles(sourceBattle,sourceCrr):enable?DisguiseUnlockPatch.Install(TitleId(),sourceBattle,sourceCrr):DisguiseUnlockPatch.Remove(TitleId(),sourceBattle,sourceCrr);
        if(reached)action="Reparar integridad CRO/CRR · Disfraz ya "+(enable?"instalado":"retirado");
        var dependencies=new List<(string,byte[])>();
        if(_ncchPath is not null)dependencies.Add((_ncchPath,SHA256.HashData(File.ReadAllBytes(_ncchPath))));
        var changes=reached?new List<BatchChange>{new(1,"Battle.cro · 4 comprobaciones de Disfraz","Especies con Disfraz","Sin cambios de código","Sin cambios de código")}:
            new List<BatchChange>{new(1,"Battle.cro · 4 comprobaciones de Disfraz","Especies con Disfraz",enable?"Solo Mimikyu":"Cualquier especie",enable?"Cualquier especie":"Solo Mimikyu"),
             new(2,"static.crr","Entrada de Battle.cro","Hash anterior","Hash nuevo (lista ordenada)")};
        if(plan is not null)
        {
            // The repair is valid only for this exact CRO inventory: any change to another CRO voids the proposal.
            foreach(var (path,data) in assessed.Others)dependencies.Add((path,SHA256.HashData(data)));
            foreach(var (key,value) in RepairParameters(battle,plan,assessed.Others.Length+1,reached))parameters[key]=value;
            int id=3;
            foreach(string resource in plan.Repairs)changes.Add(new(id++,"Integridad CRO/CRR · "+resource,"Reparación previa en la misma operación","Desactualizado","Recalculado"));
            changes.Add(new(id,"Integridad CRO/CRR · alcance","Inventario comprobado",assessed.Others.Length+1+" CRO; todos acreditados salvo Battle.cro",
                "Solo hashes; Disfraz se volvió a comprobar sobre los bytes reparados (título, huellas de código, enlaces, conflictos)"));
        }
        return new(_owner,action,0,[new FileChange(_battlePath,battle,output.Battle),new FileChange(_crrPath,crr,output.Crr)],changes,parameters,dependencies);
    }
    /// <summary>
    /// The authorization record of an assisted repair, as the installer writes it: what <see cref="CroIntegrityAssist.Plan"/> repaired (Battle.cro's
    /// inline hashes, its static.crr entry or both), Battle.cro's header before and after (the same when only static.crr was stale), the CRO
    /// inventory and whether the repair was the whole proposal.
    /// </summary>
    internal static IReadOnlyList<(string Key,string Value)> RepairParameters(byte[] battle,CroIntegrityPlan plan,int inventory,bool alone)
    {
        var values=new List<(string,string)>{(RepairKey,"1"),("IntegrityRepair",string.Join(" | ",plan.Repairs)),
            ("IntegrityBattleHeader",CroIntegrityAssist.Header(battle)+" -> "+CroIntegrityAssist.Header(plan.Cro)),
            ("IntegrityInventory",inventory.ToString(System.Globalization.CultureInfo.InvariantCulture))};
        if(alone)values.Add(("IntegrityOnly","1"));
        return values;
    }
    /// <summary>Record saves and their recipes never repair: the integrity option is cleared whatever the caller sends.</summary>
    public void Save(int id,IReadOnlyDictionary<string,int> values)
    {
        var record=values.Where(p=>p.Key!=RepairKey).ToDictionary(p=>p.Key,p=>p.Value);
        using var manual=ManualOperationScope.Record(this,id,record);Apply(Preview(new Dictionary<string,int>(record){[RepairKey]=0},[id]));
    }
    public void Apply(EditorProposal proposal)
    {
        if(proposal.Owner!=_owner)throw new InvalidOperationException("Propuesta de otra sesión.");
        foreach(var (path,fingerprint) in proposal.Dependencies)GarcTransaction.ReadUnchanged(path,fingerprint);
        if(proposal.Parameters.ContainsKey("IntegrityRepair"))
        {
            var expected=proposal.Dependencies.Select(d=>Path.GetFullPath(d.Path)).Where(p=>Path.GetExtension(p).Equals(".cro",StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase);
            if(!expected.SequenceEqual(OtherCroPaths(),StringComparer.OrdinalIgnoreCase))
                throw new IOException("Cambió la lista de CROs. Genera otra vista previa.");
        }
        if(proposal.Files.Count==0)return;
        foreach(var file in proposal.Files)GarcTransaction.ReadUnchanged(file.Path,file.Fingerprint);
        _project.History.Commit(proposal.Files,Title,proposal.Action,proposal.Changes,proposal.Parameters);
        _battleHash=SHA256.HashData(File.ReadAllBytes(_battlePath));_crrHash=SHA256.HashData(File.ReadAllBytes(_crrPath));
        var target=proposal.Parameters["Enable"]=="1"?MultitypeUnlockState.Installed:MultitypeUnlockState.Original;
        if(Inspect(File.ReadAllBytes(_battlePath),File.ReadAllBytes(_crrPath)).State!=target)throw new InvalidDataException("La relectura de Disfraz no coincide.");
    }
}
