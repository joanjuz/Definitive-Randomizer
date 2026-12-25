using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core.Randomizers;

namespace ThreeDS.Progressive.Services;

/// <summary>Options of a profile created from the history. <see cref="ProfileId"/> fixes the profile identity (a new one otherwise).</summary>
internal sealed record ProfileV2HistoryOptions(DateTime UtcNow,string? Name=null,string? Author=null,string? Description=null,Guid? ProfileId=null,string? AppVersion=null);

/// <summary>The sealed profile, what the creation had to state, and the diagnostics of every entry it could not carry (never silent).</summary>
internal sealed record ProfileV2HistoryResult(ProfileV2Document Document,IReadOnlyList<string> Notes,IReadOnlyList<HistoryDiagnostic> Diagnostics);

/// <summary>
/// Creates a Profile V2 from the effective history of a project (P1.4-C1, docs/contracts/PROFILE_V2.md «Creación desde el historial»).
/// Documentary only: it reads the journal, its verified V3 extension and its embedded contents, and builds a document. It never runs,
/// recovers or writes anything, never reads the current tables or the interface, and never reconstructs what the history did not record.
/// <list type="bullet">
/// <item>One profile operation per effective instance, in the history's order: undone entries leave, redone ones come back, repeated ones stay.</item>
/// <item>The recorded seed travels as is (<c>rng.mode: explicit</c>, negative <c>legacy-int32</c> values included); a colliding
/// <c>OperationId</c> gets another identity and keeps its seed.</item>
/// <item>Each Global Template application is an embedded legacy stream with its recorded seed and recipe, between the other operations.</item>
/// <item>A composed template is one operation only when its closing record attests every part; otherwise it is omitted.</item>
/// <item>Whatever cannot travel is an omission with its reason, and the operations that read what it wrote say so.</item>
/// </list>
/// </summary>
internal static class ProfileV2FromHistory
{
    internal const string GlobalTemplateType="global-template.apply";

    /// <summary>From a project's history, read without recovery: an interrupted save is refused and nothing is written.</summary>
    internal static ProfileV2HistoryResult FromProject(ProjectHistory history,ProfileV2HistoryOptions options)
    {
        var (snapshot,blob)=history.ReadExtendedWithoutRecovery();
        return Create(snapshot,blob,options);
    }
    /// <summary>From an exported history with its extension and contents (<see cref="ProjectHistory.TryImportExport"/>).</summary>
    internal static ProfileV2HistoryResult FromImport(HistoryImport import,ProfileV2HistoryOptions options)=>
        Create(import.Extension,sha=>import.Blobs.GetValueOrDefault(sha),options);
    internal static ProfileV2HistoryResult Create(HistoryExtensionSnapshot history,Func<string,byte[]?> blob,ProfileV2HistoryOptions options)=>
        new Builder(history,blob,options).Run();

    private sealed class Builder(HistoryExtensionSnapshot h,Func<string,byte[]?> blob,ProfileV2HistoryOptions options)
    {
        private readonly ProfileOperationRegistry _registry=ProfileOperationRegistry.Default;
        private readonly List<ProfileV2Operation> _ops=[];
        private readonly Dictionary<string,ProfileV2Content> _embedded=new(StringComparer.Ordinal);
        private readonly List<ProfileV2Stream> _streams=[];
        private readonly List<ProfileV2Omission> _omitted=[];
        private readonly List<string> _notes=[];
        private readonly List<HistoryDiagnostic> _diagnostics=[..h.Diagnostics];
        private readonly HashSet<string> _ids=new(StringComparer.Ordinal);
        /// <summary>History instance → profile operation that carries it.</summary>
        private readonly Dictionary<string,string> _instances=new(StringComparer.Ordinal);
        private readonly HashSet<string> _lostInstances=new(StringComparer.Ordinal);
        /// <summary>(Application, recorded <c>OperationId</c>) → profile operation: what mandatory dependencies refer to.</summary>
        private readonly Dictionary<(string Application,string Operation),string> _applied=[];
        /// <summary>Project file → last profile operation that wrote it, and → the last omitted entry that wrote it.</summary>
        private readonly Dictionary<string,string> _writers=new(StringComparer.OrdinalIgnoreCase),_lost=new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Project file → included operation with a limitation that wrote it: readers inherit the limitation (chains).</summary>
        private readonly Dictionary<string,string> _limited=new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Composed applications with another change between their parts: their real order has no representation.</summary>
        private readonly HashSet<string> _interleaved=new(StringComparer.Ordinal);
        private readonly Dictionary<string,List<(HistoryEntry Entry,HistoryOperationRecord Op)>> _parts=new(StringComparer.Ordinal);
        private IReadOnlyList<HistoryEntry> _effective=[];
        /// <summary>Entries of an edit and the local restoration that provably undid it (P1.4-D3): neither travels.</summary>
        private readonly HashSet<Guid> _simplified=[];
        /// <summary>Instances a later local restoration undid without proof that it is safe to leave both out: why.</summary>
        private readonly Dictionary<string,string> _restoredLater=new(StringComparer.Ordinal);
        private string _family="";

        internal ProfileV2HistoryResult Run()
        {
            _family=ProfileV2.Platforms["3ds"].Keys.FirstOrDefault(f=>f.Equals(h.Document.Game,StringComparison.OrdinalIgnoreCase))??
                throw new ProfileV2Exception("target-unsupported","El historial es de "+h.Document.Game+": Profile V2 no lo admite en esta versión.");
            _effective=EffectiveHistory.Entries(h.Document.Entries);
            Interleaved();
            Restorations();
            foreach(var entry in _effective)
            {
                if(_simplified.Contains(entry.Id))continue;
                // An undo or redo is not an operation: its effect is which entries are effective.
                if(entry.Parameters.ContainsKey("UndoOf"))continue;
                // The per-action rows of a Global Template belong to the application on its master entry.
                if(entry.Parameters.ContainsKey("GlobalApplication")&&!entry.Parameters.ContainsKey("GlobalTemplateSnapshot"))continue;
                if(!h.Links.TryGetValue(entry.Id,out var link)||link.Op is not {} op)
                {
                    // The record of a studio template use adds nothing when its commits carry the block.
                    if(entry.Files.Count==0&&entry.Parameters.ContainsKey("RecordTemplateUse"))continue;
                    // «Aplicar economía» was not described before 1.1.0-preview.11: its preset and its items say what it asked for.
                    if(!h.Links.ContainsKey(entry.Id)&&!h.Diagnostics.Any(d=>d.Entry==entry.Id)&&GameItemService.PresetEdit(entry) is {} prices)
                    {
                        HistoryManualCapture.Classify(prices,HistoryManualCapture.Absolute);
                        var rebuilt=HistoryExtensionFile.Rebuilt(entry,"record.edit",prices,
                            "Los precios son los del preset «"+entry.Parameters["Preset"]+"»: esta entrada es anterior a su registro y un precio cambiado a mano no quedó anotado.");
                        Regular(entry,rebuilt,[entry],(JsonObject)prices.DeepClone(),[],[],[]);
                        continue;
                    }
                    Lose(entry,null,"entry-undescribed","Sin operación de Historial V3 válida (entrada anterior a la extensión, sin describir o con su extensión rechazada): no se reconstruye.");
                    continue;
                }
                if(op.Config["Block"] is not null)Composed(entry,op);
                else if(op.Type==GlobalTemplateType)Stream(entry,op);
                else Regular(entry,op,[entry],(JsonObject)op.Config.DeepClone(),op.Dependencies,op.Preconditions,[]);
            }
            // Parts whose closing record never came are already reported by BlockComplete as incomplete.
            if(_ops.Count==0)
            {
                var codes=_diagnostics.Where(d=>!d.Informational).GroupBy(d=>d.Code).Select(g=>g.Key+" ×"+g.Count().ToString(CultureInfo.InvariantCulture));
                bool older=_diagnostics.Any(d=>d.Code=="entry-undescribed");
                throw new ProfileV2Exception("history-nothing-portable","El historial no contiene ninguna operación que un perfil pueda llevar"+
                    (_effective.Count==0?" (no hay entradas vigentes).":codes.Any()?": "+string.Join(", ",codes)+".":" (solo deshacer, rehacer o registros sin operación).")+
                    (older?" Las entradas anteriores a esta versión no describen su operación: crea la receta en «Receta clásica (Global Template)» con «Crear desde historial» (o «Cargar» si es un historial exportado), guárdala e impórtala como perfil.":""));
            }
            return new(Document(),_notes,_diagnostics);
        }

        private ProfileV2Document Document()
        {
            var (generation,games)=ProfileV2.Platforms["3ds"][_family];
            string now=ProfileV2.Utc(options.UtcNow),app=options.AppVersion??typeof(ProfileV2FromHistory).Assembly.GetName().Version?.ToString()??"0";
            string name=(options.Name??"Perfil desde el historial ("+_family+")").Trim();
            if(name.Length is 0 or >120||name.Any(char.IsControl))throw new ProfileV2Exception("name-invalid","El nombre del perfil no es válido (1–120 caracteres): indica otro.");
            // Nothing is derived from a master: every operation keeps its recorded seed, so the profile needs none of its own.
            var d=new ProfileV2Document(ProfileV2.Format,ProfileV2.Version,(options.ProfileId??Guid.NewGuid()).ToString("D"),name,options.Author??"",options.Description??"",now,now,
                new("Definitive Randomizer",app),new("3ds",_family,generation,games),new(app,[]),new(DrSeed.Scheme,ProfileV2.PerRun),_ops.ToArray(),_embedded,
                new(_omitted.Count==0?"complete":"partial",_omitted.ToArray()),new("none"),
                new("history-v3",ProjectHistory.Hash(JsonSerializer.SerializeToUtf8Bytes(h.Document)),null,null,null),[],new("","",""),
                _streams.Count==0?null:_streams.ToArray());
            try{return ProfileV2.Read(ProfileV2.Write(d));}
            catch(ProfileV2Exception e)when(e.Code!="too-large"){throw new ProfileV2Exception(e.Code,"El perfil creado desde el historial no es válido: "+e.Message);}
        }

        // ---- one effective operation --------------------------------------------------------------------------------

        private void Regular(HistoryEntry entry,HistoryOperationRecord op,IReadOnlyList<HistoryEntry> written,JsonObject config,
            IReadOnlyList<HistoryReference> dependencies,IReadOnlyList<HistoryReference> recorded,List<ProfileV2Omission> omissions,IEnumerable<string>? instances=null,string? croMarker=null)
        {
            void Out(string code,string reason){foreach(var e in written)Lose(e,op,code,reason);}
            if(_registry.Find(op.Type) is not {} c){Out("type-unknown","Tipo sin contrato de perfil: "+op.Type+".");return;}
            if(c.NotPortable is {} why){Out("not-portable",why+(op.Reason is {} r?" "+r:""));return;}
            if(op.Coverage=="none"){Out("coverage-none",op.Reason??"Sin cobertura en el historial.");return;}
            if(!c.Families.Contains(_family)){Out("family-incompatible",op.Type+" no existe en "+_family+".");return;}
            if(Contents(op) is not {} contents){Out("content-missing","Un contenido incorporado no está disponible o está alterado: no se sustituye por otro.");return;}
            string[] refs=contents.Select(c=>c.Sha).ToArray();
            string cap=c.MaxPotential;
            ProfileV2Rng rng;
            if(op.Rng is {} seed)
            {
                if(!c.RngModes.Contains(ProfileOperationRegistry.RngExplicit)||!c.SeedSchemes.Contains(seed.Scheme)){Out("rng-unrepresentable","El perfil no puede llevar la semilla registrada de "+op.Type+".");return;}
                rng=new(ProfileOperationRegistry.RngExplicit,seed);
            }
            else if(c.RngModes.Contains(ProfileOperationRegistry.RngNone))rng=new(ProfileOperationRegistry.RngNone);
            else
            {
                // Never invented: the profile gives it a new seed when it runs, and says that the original result is not reproduced.
                rng=new(ProfileOperationRegistry.RngDerived);cap="rules";
                omissions.Add(new("seed","El historial no registró la semilla: al aplicarse recibe una nueva y no reproduce el resultado original."));
            }
            ProfileV2CroIntegrity? cro=null;
            if(c.CroModes.Count>0)
            {
                string? marker=croMarker??entry.Parameters.GetValueOrDefault(CroPreventiveIntegrity.Key)??Text(config["Parameters"]?[CroPreventiveIntegrity.Key])??Text(config["Settings"]?[CroPreventiveIntegrity.Key])??
                    // The capture of an editor, and so the record of an applied profile, keeps the mode in the configuration (INTEG-CRO-04).
                    Text(config[CroPreventiveIntegrity.Key]);
                if(marker is CroPreventiveIntegrity.Preventive or CroPreventiveIntegrity.Legacy)cro=new(ProfileV2.CroScheme,marker);
                else if(marker is not null){Out("cro-invalid","Marcador de integridad CRO/CRR desconocido: "+marker+".");return;}
            }
            // An operation precondition that names an instance carried by the profile is a mandatory dependency between its operations.
            var preconditions=new List<HistoryReference>();var dependsOn=new List<string>();
            foreach(string needed in op.DependsOn??[])
            {
                // A mandatory dependency is never dropped: without it in the profile, the operation does not travel either.
                if(!_applied.TryGetValue((op.ApplicationId,needed),out var dependency)){Out("dependency-unavailable","Depende obligatoriamente de una operación de su aplicación que el perfil no contiene: "+needed+".");return;}
                if(!dependsOn.Contains(dependency))dependsOn.Add(dependency);
            }
            foreach(var p in recorded)
                if(p.Kind=="operation"&&_instances.TryGetValue(p.Ref,out var target)){if(!dependsOn.Contains(target))dependsOn.Add(target);}
                else preconditions.Add(p);
            // P1.4-D1: a manual edit whose meaning does not depend on the structure of its record (the contract says so, never the declared
            // classification) needs none of the records its editor captured, also after a randomization: those fingerprints are evidence
            // of the recorded state (inputs), not conditions. The ones a profile declared (Mandatory) stay conditions.
            HistoryReference[] fingerprints=[];
            if(op.Type=="record.edit"&&!HistoryManualCapture.Structural(config))
            {
                var mandatory=op.Mandatory??[];
                fingerprints=preconditions.Where(p=>p.Kind is "record" or "file"&&!mandatory.Contains(p)).ToArray();
                preconditions.RemoveAll(fingerprints.Contains);
            }
            if(preconditions.Concat(fingerprints).FirstOrDefault(p=>p.Kind is "record" or "file"&&!ProfileV2.PortableRef(p.Ref)) is {} local){Out("not-portable","Una precondición nombra un archivo fuera del proyecto: "+local.Ref+".");return;}
            if(ProfileV2.ConfigProblem(c,config,refs) is {} problem){Out("not-portable",problem);return;}
            var inputs=Inputs(dependencies.Concat(fingerprints),omissions);
            var after=Order(dependencies.Concat(preconditions).Concat(fingerprints),dependsOn,omissions,ref cap);
            // A manual edit made over a randomization that is still in force: the profile keeps that order. A profile application names
            // a randomization of its own application by its OperationId, as DependsOn does (P1.4-D1).
            if(config["AfterRandom"] is JsonArray randoms)
                foreach(var instance in randoms.Select(Text).OfType<string>())
                {
                    if(_instances.TryGetValue(instance,out var random)||_applied.TryGetValue((op.ApplicationId,instance),out random))
                    {if(!dependsOn.Contains(random)&&!after.Contains(random))after.Add(random);}
                    else if(_lostInstances.Contains(instance)){omissions.Add(new("precedente:"+instance,"La edición se hizo sobre una randomización que el perfil omite."));cap="rules";}
                }
            if(op.Coverage=="partial")omissions.Add(new(op.Type,op.Reason??"Cobertura parcial registrada en el historial."));
            // Undone later by a local restoration that cannot be left out with it: kept, but its result is not the final state of the history.
            if(_restoredLater.TryGetValue(op.InstanceId,out var restored))
            {omissions.Add(new("restauracion-local:"+op.InstanceId,"Una restauración local posterior deshace esta edición ("+restored+"): el perfil la conserva, pero su resultado no es el estado final del historial."));cap="rules";}
            string id=Identity(op.OperationId,op.InstanceId);
            string potential=ProfileOperationRegistry.Min([h.Potential(entry),cap,c.MaxPotential]);
            // Only an operation that stays in the profile leaves its contents in it.
            foreach(var (sha,content) in contents)_embedded.TryAdd(sha,content);
            string[] requires=new[]{"game:"+_family.ToLowerInvariant()}.Concat(c.Capabilities).Concat(op.Requires??[]).Distinct(StringComparer.Ordinal).ToArray();
            _applied[(op.ApplicationId,op.OperationId)]=id;
            // The bytes the author's project held are not conditions of an installer that checks the title and the files by itself (ProfilePortable).
            if(op.Type==ProfilePortable.Integrity)preconditions.RemoveAll(p=>p.Kind is "file" or "record");
            else if(_family=="XY"&&ProfilePortable.Admits(op.Type,config)&&preconditions.All(p=>p.Kind is "file" or "record"))
            {
                preconditions.Clear();config=ProfilePortable.Configuration(op.Type,config);
                if(!requires.Contains(ProfilePortable.Capability))requires=[..requires,ProfilePortable.Capability];
            }
            _ops.Add(new(id,op.Type,op.Algo,Title(entry,op.Type),config,rng,refs,requires,after.ToArray(),[],preconditions.ToArray(),
                new(omissions.Count==0?"complete":"partial",omissions.Distinct().ToArray()),new(potential),"",null,cro,dependsOn.Count==0?null:dependsOn.ToArray(),inputs));
            foreach(var instance in instances??[op.InstanceId])_instances[instance]=id;
            Wrote(written,id,omissions.Count>0);
        }

        /// <summary>
        /// A studio template made of several commits: one operation, at its closing record, only while that record attests every part
        /// still in force (<see cref="HistoryExtensionSnapshot.BlockComplete"/>). Its block identity belongs to the history and is not kept.
        /// </summary>
        private void Interleaved()
        {
            var counted=_effective.Where(e=>!e.Parameters.ContainsKey("UndoOf")&&!(e.Parameters.ContainsKey("GlobalApplication")&&!e.Parameters.ContainsKey("GlobalTemplateSnapshot"))&&
                !(e.Files.Count==0&&e.Parameters.ContainsKey("RecordTemplateUse"))).ToArray();
            string? App(HistoryEntry e)=>h.Links.TryGetValue(e.Id,out var l)&&l.Op is {} o&&o.Config["Block"] is not null?o.ApplicationId:null;
            foreach(var app in counted.Select(App).OfType<string>().Distinct())
            {
                int first=Array.FindIndex(counted,e=>App(e)==app),last=Array.FindLastIndex(counted,e=>App(e)==app);
                if(counted[first..(last+1)].Any(e=>App(e)!=app))_interleaved.Add(app);
            }
        }

        /// <summary>
        /// A local map restoration (<c>map.restore</c>) puts back the bytes an edit replaced, from a backup the profile cannot carry. The pair
        /// is left out of the profile only when the history proves that nothing of it remains or was used (P1.4-D3):
        /// <list type="bullet">
        /// <item>the restoration names the edit by its instance (<c>RestoresInstance</c>) and by the fingerprint the edit left (<c>RestoresKey</c>
        /// equal to its <c>ResultKey</c>);</item>
        /// <item>both changed exactly the same files, and each one went back to the bytes it had before the edit (whole-file fingerprints of the
        /// journal), from the bytes the edit left;</item>
        /// <item>no entry between them wrote, read or required those files or the edit, and no later operation requires the edit.</item>
        /// </list>
        /// Otherwise the restoration stays an omission, and the edit it undid travels with a declared limitation. Nothing is deleted.
        /// </summary>
        private void Restorations()
        {
            var list=_effective;
            HistoryOperationRecord? Op(HistoryEntry e)=>h.Links.TryGetValue(e.Id,out var l)?l.Op:null;
            for(int j=0;j<list.Count;j++)
            {
                if(Op(list[j]) is not {Type:"map.restore"} restore||Text(restore.Config["RestoresInstance"]) is not {} instance)continue;
                int i=-1;
                for(int k=j-1;k>=0&&i<0;k--)if(Op(list[k])?.InstanceId==instance)i=k;
                if(i<0||Op(list[i]) is not {} edit||_simplified.Contains(list[i].Id))continue;
                string? why=Proof(list,i,j,edit,restore);
                if(why is not null){_restoredLater[edit.InstanceId]=why;continue;}
                _simplified.Add(list[i].Id);_simplified.Add(list[j].Id);
                string text="«"+Title(list[i],edit.Type)+"» y su restauración local se omiten juntas: el historial acredita que el archivo volvió a sus bytes anteriores y que nada usó la edición.";
                _notes.Add(text);_diagnostics.Add(new("map-restore-simplified",list[j].Id,text,true));
            }
        }
        private string? Proof(IReadOnlyList<HistoryEntry> list,int i,int j,HistoryOperationRecord edit,HistoryOperationRecord restore)
        {
            if(edit.Type=="map.restore"||!edit.Type.StartsWith("map.",StringComparison.Ordinal)||edit.Config["Block"] is not null)return "no restaura una edición de mapas";
            if(Text(edit.Config["ResultKey"]) is not {} result||Text(restore.Config["RestoresKey"])!=result)return "la huella restaurada no es la que dejó la edición";
            // File identities as the project compares them (separators, case, code.bin/.code.bin), never as plain strings.
            static string Id(string reference)=>ProjectFileNames.Identity(File(reference));
            var a=list[i].Files;var b=list[j].Files;
            var files=a.Select(f=>Id(f.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if(a.Count==0||a.Count!=b.Count||!b.All(f=>files.Contains(Id(f.Path))))return "la restauración no cambió los mismos archivos";
            foreach(var f in a)
            {
                var back=b.First(x=>Id(x.Path).Equals(Id(f.Path),StringComparison.OrdinalIgnoreCase));
                if(!back.AfterSha256.Equals(f.BeforeSha256,StringComparison.OrdinalIgnoreCase)||!back.BeforeSha256.Equals(f.AfterSha256,StringComparison.OrdinalIgnoreCase))
                    return "el archivo no volvió a sus bytes anteriores a la edición";
            }
            // The identities the pair would take away: a later operation may name either of them.
            string[] instances=[edit.InstanceId,restore.InstanceId];
            bool Names(HistoryOperationRecord op)=>op.Dependencies.Concat(op.Preconditions).Concat(op.Mandatory??[]).Any(r=>r.Kind=="operation"&&instances.Contains(r.Ref))||
                (op.Config["AfterRandom"] is JsonArray randoms&&randoms.Any(x=>instances.Contains(Text(x))))||
                // R02.1: a restoration names the instance it puts back; that known field, never a search through any JSON property.
                (op.Type=="map.restore"&&instances.Contains(Text(op.Config["RestoresInstance"])))||
                (op.DependsOn??[]).Any(d=>(op.ApplicationId==edit.ApplicationId&&d==edit.OperationId)||(op.ApplicationId==restore.ApplicationId&&d==restore.OperationId));
            bool Reads(HistoryOperationRecord op)=>op.Dependencies.Concat(op.Preconditions).Concat(op.Mandatory??[]).Any(r=>r.Kind!="operation"&&files.Contains(Id(r.Ref)));
            HistoryOperationRecord? Op(HistoryEntry e)=>h.Links.TryGetValue(e.Id,out var l)?l.Op:null;
            for(int k=i+1;k<j;k++)
            {
                if(list[k].Files.Any(f=>files.Contains(Id(f.Path))))return "otra operación entre ambas escribió esos archivos";
                // An entry without its Historial V3 description says nothing about what it read: it may have used the edited map.
                if(Op(list[k]) is not {} between)return "una entrada entre ambas no tiene descripción de Historial V3 y no se puede acreditar que no leyera el mapa";
                // R02.1: a partial or empty description does not list everything the operation read (conservative: no exception).
                if(between.Coverage!="complete")return "una entrada entre ambas tiene una descripción de Historial V3 incompleta (cobertura "+between.Coverage+") y no acredita lo que leyó";
                if(Reads(between))return "otra operación entre ambas leyó esos archivos";
                if(Names(between))return "otra operación entre ambas depende de la edición o de la restauración";
            }
            // Afterwards the files are the ones before the edit, so reading them is harmless; naming either identity is not.
            for(int k=j+1;k<list.Count;k++)
                if(Op(list[k]) is {} later&&Names(later))return "una operación posterior depende de la edición o de la restauración";
            return null;
        }

        private void Composed(HistoryEntry entry,HistoryOperationRecord op)
        {
            if(h.BlockComplete(op.ApplicationId)!=true)
            {
                Lose(entry,op,"block-incomplete","Parte de un template compuesto incompleto (sin cierre vigente o con partes deshechas): no se presenta como completo.");
                return;
            }
            // Never moved to its closing record: another change ran between its parts, and that order has no representation in one operation.
            if(_interleaved.Contains(op.ApplicationId))
            {
                Lose(entry,op,"block-interleaved","Parte de un template compuesto con otras operaciones entre sus partes: su orden real no se puede representar y no se traslada.");
                return;
            }
            if(!_parts.TryGetValue(op.ApplicationId,out var parts))_parts[op.ApplicationId]=parts=[];
            if(Text(op.Config["Role"])!=HistoryBlock.Complete){parts.Add((entry,op));return;}
            var all=parts.Append((Entry:entry,Op:op)).ToArray();
            var config=(JsonObject)op.Config.DeepClone();
            foreach(string key in new[]{"Block","Role","Parts"})config.Remove(key);
            // P1.4-D2 R01: a part's precondition describes the file before THAT part ran. Only one over a file no earlier part wrote is
            // the state the block starts from; one over a file an earlier part changed describes an intermediate state the profile can neither
            // represent nor check, and two that claim the initial state with different fingerprints contradict each other. Never dropped quietly.
            if(BlockPreconditionProblem(all) is {} blocked)
            {
                foreach(var p in all)Lose(p.Entry,p.Op,"block-precondition",blocked);
                return;
            }
            // P1.4-D4-D: the CRO/CRR mode of Gen7 studio shops is the one recorded in the journal (INTEG-CRO-04) by the parts that wrote a CRO or
            // static.crr, and only by them: a part that wrote neither accredits no mode. Never deduced: when those parts carry none, the operation
            // has no mode (and stays blocked); when they disagree, or only some of them carry one, the block is not carried over.
            var native=all.Where(p=>p.Entry.Files.Any(f=>NativeCro(f.Path))).ToArray();
            var marks=native.Select(p=>p.Entry.Parameters.GetValueOrDefault(CroPreventiveIntegrity.Key)).ToArray();
            var modes=marks.OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
            if(modes.Length>1||modes.Length==1&&marks.Any(m=>m is null))
            {
                string why=modes.Length>1?"registran modos de integridad CRO/CRR distintos ("+string.Join(", ",modes)+")":"no registran todas el modo de integridad CRO/CRR («"+modes[0]+"» en unas, ninguno en otras)";
                foreach(var p in all)Lose(p.Entry,p.Op,"cro-invalid","Las partes del template que escribieron un CRO "+why+": no se elige uno.");
                return;
            }
            string? croMarker=modes.Length==1&&op.Type=="template.authored"&&Text(config["TemplateKind"])=="Shops"&&_family is "SM" or "USUM"?modes[0]:null;
            var omissions=new List<ProfileV2Omission>();
            _notes.Add("Template compuesto «"+Title(entry,op.Type)+"»: una operación con sus "+(all.Length-1).ToString(CultureInfo.InvariantCulture)+" partes.");
            Regular(entry,op,all.Select(p=>p.Entry).ToArray(),config,BlockReads(all),
                all.SelectMany(p=>p.Op.Preconditions).DistinctBy(r=>(r.Kind,r.Ref)).ToArray(),omissions,all.Select(p=>p.Op.InstanceId),croMarker);
        }

        private static bool NativeCro(string path)=>System.IO.Path.GetExtension(path).Equals(".cro",StringComparison.OrdinalIgnoreCase)||
            System.IO.Path.GetFileName(path).Equals("static.crr",StringComparison.OrdinalIgnoreCase);
        /// <summary>
        /// P1.4-D4-D R03: the inputs of a composed block are what each part read of the state the block starts from. A part's read of a file an
        /// earlier part wrote is an intermediate state (it was checked when that part ran) and never an initial condition; the first part to read
        /// a file of the initial state gives its fingerprint.
        /// </summary>
        private static HistoryReference[] BlockReads(IReadOnlyList<(HistoryEntry Entry,HistoryOperationRecord Op)> parts)
        {
            var written=new List<string>();var reads=new List<HistoryReference>();
            foreach(var (entry,op) in parts)
            {
                foreach(var r in op.Dependencies)
                {
                    if(r.Kind is "file" or "record"&&written.Any(w=>ProjectFileNames.Same(w,File(r.Ref))))continue;
                    if(reads.All(x=>x.Kind!=r.Kind||!string.Equals(x.Ref,r.Ref,StringComparison.OrdinalIgnoreCase)))reads.Add(r);
                }
                foreach(var f in entry.Files)written.Add(File(f.Path));
            }
            return reads.ToArray();
        }

        private static string? BlockPreconditionProblem(IReadOnlyList<(HistoryEntry Entry,HistoryOperationRecord Op)> parts)
        {
            // R01.1: a precondition describes what a part READ, not everything it wrote, and nothing in the history says which records of a file a
            // part changed. So the write scope is the whole file of each entry the earlier parts committed, compared with the project's own file
            // identity (code.bin and .code.bin are one file, case does not matter).
            var written=new List<string>();
            var initial=new Dictionary<(string,string),string?>();
            foreach(var (entry,op) in parts)
            {
                foreach(var p in op.Preconditions.Where(p=>p.Kind is "file" or "record"))
                {
                    if(written.Any(w=>ProjectFileNames.Same(w,File(p.Ref))))
                        return "Una parte posterior del template compuesto exige el estado de «"+p.Ref+"» después de que una parte anterior modificó ese archivo: esa condición intermedia no se puede representar ni comprobar en el perfil (el historial no acredita qué registros escribió cada parte), y no se traslada el bloque.";
                    var key=(p.Kind,ProjectFileNames.Identity(p.Ref).ToUpperInvariant());
                    if(initial.TryGetValue(key,out var known)&&!string.Equals(known,p.Sha256,StringComparison.OrdinalIgnoreCase))
                        return "Dos partes del template compuesto exigen huellas distintas para «"+p.Ref+"» sobre el estado inicial: las condiciones se contradicen y no se traslada el bloque.";
                    initial[key]=p.Sha256;
                }
                foreach(var f in entry.Files)written.Add(File(f.Path));
            }
            return null;
        }

        /// <summary>
        /// A Global Template application: its embedded recipe converted as in P1.4-B, in its own legacy stream with the recorded seed. Never
        /// rebuilt from the action names; the per-action rows are not operations.
        /// </summary>
        private void Stream(HistoryEntry entry,HistoryOperationRecord op)
        {
            if(op.Coverage=="none"||op.Embedded.Length==0){Lose(entry,op,"coverage-none",op.Reason??"La receta no se incorporó al historial.");return;}
            if(op.Rng is not {Scheme:RngContext.LegacyScheme} seed){Lose(entry,op,"seed-absent","La aplicación no registró su semilla: no se inventa otra.");return;}
            string sha=(Text(op.Config["SnapshotSha256"])??op.Embedded[0]).ToUpperInvariant();
            byte[]? bytes=op.Embedded.Contains(sha,StringComparer.OrdinalIgnoreCase)&&!h.UnavailableBlobs.Contains(sha)?blob(sha):null;
            if(bytes is null||ProjectHistory.Hash(bytes)!=sha){Lose(entry,op,"content-missing","La receta incorporada no está disponible o está alterada: no se reconstruye desde los nombres de las acciones.");return;}
            ProfileV2Converter.RecipeBuild built;bool orderKept;
            try
            {
                var recipe=JsonNode.Parse(new UTF8Encoding(false,true).GetString(bytes),null,new JsonDocumentOptions{MaxDepth=64}) as JsonObject??
                    throw new ProfileV2Exception("recipe-invalid","La receta incorporada no es un objeto JSON.");
                // Read from the captured bytes, before the conversion filters anything.
                orderKept=ManualOrder.Accredited(recipe["ProgressiveApp"]?["ManualEdits"] as JsonObject);
                built=ProfileV2Converter.Build(recipe,_family,"history-v3:"+op.InstanceId);
            }
            catch(ProfileV2Exception e){Lose(entry,op,e.Code,"La receta incorporada no se puede convertir: "+e.Message);return;}
            catch(Exception e)when(e is JsonException or DecoderFallbackException){Lose(entry,op,"recipe-invalid","La receta incorporada no es JSON válido.");return;}
            var ops=built.Operations;
            int carrierAt=Math.Max(0,ops.FindIndex(o=>o.Type==ProfileOperationRegistry.LegacyBlock));
            bool block=ops[carrierAt].Type==ProfileOperationRegistry.LegacyBlock;
            var extra=new List<ProfileV2Omission>(built.Omitted);
            if(op.Config["Omitted"] is JsonArray recorded)
                foreach(var o in recorded.OfType<JsonObject>())
                    extra.Add(new(Text(o["What"])+" ("+(o["Count"]?.ToJsonString()??"?")+")",Text(o["Reason"])??"Omitido al incorporar la receta."));
            // What the profile that applied this stream declared per operation (P1.4-C2): kept, never raised. Not assignable: stated.
            var recordedIds=RecordedIdentities(op.Config,ops.Count);
            var declared=recordedIds is null?null:RecordedDeclared(op.Config,ops.Count);
            bool declaredLost=op.Config[ProfileRunner.ProfileIdentitiesKey]?[ProfileRunner.DeclaredKey] is not null&&declared is null;
            if(op.Coverage=="partial"&&extra.Count==0&&declared is null)extra.Add(new(GlobalTemplateType,op.Reason??"Cobertura parcial registrada en el historial."));
            string cap="seeded";
            if(declaredLost)
            {
                extra.Add(new("limitaciones-perfil","El perfil que aplicó esta receta declaró limitaciones, requisitos o un potencial que no se pueden asignar a sus operaciones: no se acredita más de lo que muestra la receta."));
                cap="rules";
            }
            if(!orderKept&&StripOrderRisk(built.Root) is {} kinds)
            {
                // PV1-STRIP-ORDER: without ManualOrder evidence the recipe may have been captured, or exported before, grouped by kind.
                extra.Add(new("orden-manual","La receta no acredita el orden de sus operaciones manuales de varios tipos ("+kinds+"): pudo agruparse por tipo y el orden original de su fase manual puede no conservarse."));
                cap="rules";
            }
            var after=Order(op.Dependencies.Concat(op.Preconditions),[],extra,ref cap);
            if(!block&&(after.Count>0||op.Preconditions.Length>0))
            {
                // Only the engine block may declare order: a recipe without one keeps its stream, and the order is stated instead.
                after.Clear();
                if(op.Preconditions.Length>0)extra.Add(new("precondiciones","La receta sin bloque del motor no puede declarar las precondiciones registradas."));
            }
            string potential=ProfileOperationRegistry.Min([h.Potential(entry),cap]);
            // A stream applied by the Profile V2 runner (P1.4-C2) records the identities it ran with: they are kept, as any OperationId is.
            string stream=Identity(recordedIds?.Stream??Id(op.InstanceId,"stream"),op.InstanceId);
            if(recordedIds is not null)
            {
                var map=new Dictionary<string,string>(StringComparer.Ordinal);
                for(int i=0;i<ops.Count;i++)map[ops[i].Id]=Identity(recordedIds.Value.Operations[i],op.InstanceId);
                ops=ops.Select(o=>o with {Id=map[o.Id],DependsOn=o.DependsOn?.Select(r=>map.GetValueOrDefault(r,r)).ToArray()}).ToList();
                foreach(var id in map.Values)_ids.Remove(id);
                _notes.Add("Global Template «"+built.Template.Name+"»: conserva las identidades con las que lo aplicó el perfil.");
            }
            var inputs=Inputs(op.Dependencies,extra);
            for(int i=0;i<ops.Count;i++)
            {
                var o=ops[i] with {Rng=new(ProfileOperationRegistry.RngShared,null,stream),Reproduction=new(potential)};
                if(declared?[i] is {} x)
                {
                    var kept=o.Coverage.Omitted.Concat(x.Omitted).Distinct().ToArray();
                    o=o with {Coverage=new(kept.Length==0?"complete":"partial",kept),Requires=o.Requires.Concat(x.Requires).Distinct(StringComparer.Ordinal).ToArray(),
                        Reproduction=new(ProfileOperationRegistry.Min([potential,x.Potential]))};
                }
                if(_ids.Contains(o.Id))throw new InvalidOperationException("Identidad derivada repetida: "+o.Id);
                if(i==carrierAt)
                {
                    var omitted=o.Coverage.Omitted.Concat(extra).Distinct().ToArray();
                    o=o with {Coverage=new(omitted.Length==0?"complete":"partial",omitted),Inputs=inputs,After=after.ToArray(),
                        Preconditions=block?[..op.Preconditions]:[]};
                }
                _ids.Add(o.Id);_ops.Add(o);
                if(recordedIds is not null)_applied[(op.ApplicationId,recordedIds.Value.Operations[i])]=o.Id;
            }
            foreach(var (key,content) in built.Embedded)_embedded.TryAdd(key,content);
            _streams.Add(new(stream,1,ProfileOperationRegistry.LegacyBlockEngine,ProfileOperationRegistry.LegacySharedStream,seed,sha));
            string name=built.Template.Name;
            _notes.Add("Global Template «"+name+"»: "+ops.Count.ToString(CultureInfo.InvariantCulture)+" operaciones en su flujo heredado, con la semilla registrada ("+
                seed.Seed32.ToString(CultureInfo.InvariantCulture)+").");
            foreach(var note in built.Notes)_notes.Add("Global Template «"+name+"»: "+note);
            _instances[op.InstanceId]=ops[carrierAt].Id;
            Wrote([entry],ops[carrierAt].Id,extra.Count>0||ops.Any(o=>o.Coverage.Omitted.Length>0));
        }

        /// <summary>
        /// The kinds of the base-phase manual operations when there are several: earlier versions of Strip left them grouped, so an interleaved
        /// original order cannot be told from the capture. Operations a sequence step names keep their order by key.
        /// </summary>
        private static string? StripOrderRisk(JsonObject recipe)=>ManualOrder.RecipeRisk(recipe);

        // ---- helpers ------------------------------------------------------------------------------------------------

        /// <summary>
        /// The profile identities a runner application recorded (<c>Profile</c>: its embedded stream, if any, and one identity per operation
        /// of the converted recipe, in order), or null when they are absent or do not match the recipe: then they are derived as before.
        /// </summary>
        private static (string? Stream,string[] Operations)? RecordedIdentities(JsonObject config,int count)
        {
            if(config[ProfileRunner.ProfileIdentitiesKey] is not JsonObject p||p["Operations"] is not JsonArray list||list.Count!=count)return null;
            var ids=list.Select(Text).OfType<string>().ToArray();
            if(ids.Length!=count||ids.Any(id=>!ProfileV2.IsId(id))||ids.Distinct(StringComparer.Ordinal).Count()!=count)return null;
            string? stream=Text(p["Stream"]);
            if(stream is not null&&(!ProfileV2.IsId(stream)||ids.Contains(stream)))return null;
            return (stream,ids);
        }

        /// <summary>
        /// What the runner recorded per operation (<c>Profile.Declared</c>): omissions, requirements and potential, one row per operation of
        /// the converted recipe. Null when absent or malformed (the caller then states that it could not be kept).
        /// </summary>
        private static (ProfileV2Omission[] Omitted,string[] Requires,string Potential)[]? RecordedDeclared(JsonObject config,int count)
        {
            if(config[ProfileRunner.ProfileIdentitiesKey]?[ProfileRunner.DeclaredKey] is not JsonArray rows||rows.Count!=count)return null;
            var result=new (ProfileV2Omission[],string[],string)[count];
            for(int i=0;i<count;i++)
            {
                if(rows[i] is not JsonObject row||row["Omitted"] is not JsonArray omitted||row["Requires"] is not JsonArray requires||Text(row["Potential"]) is not {} potential)return null;
                if(ProfileOperationRegistry.Rank(potential)<0)return null;
                var o=omitted.OfType<JsonObject>().Select(x=>(What:Text(x["What"]),Reason:Text(x["Reason"]))).ToArray();
                var r=requires.Select(Text).ToArray();
                if(o.Length!=omitted.Count||o.Any(x=>x.What is null||x.Reason is null)||r.Any(x=>!HistoryExtensionFile.IsRequirement(x)))return null;
                result[i]=(o.Select(x=>new ProfileV2Omission(x.What!,x.Reason!)).ToArray(),r.OfType<string>().ToArray(),potential);
            }
            return result;
        }

        /// <summary>The recorded identity when the profile does not have it yet; otherwise one derived from the instance. Seeds never change.</summary>
        private string Identity(string recorded,string instance)
        {
            if(_ids.Add(recorded))return recorded;
            string id=Id(instance,"op:"+recorded);
            if(!_ids.Add(id))throw new InvalidOperationException("Identidad derivada repetida: "+id);
            _notes.Add("La identidad "+recorded+" ya figuraba en el perfil: la instancia "+instance+" recibe "+id+" y conserva su semilla registrada.");
            return id;
        }
        private static string Id(string instance,string what)
        {
            var bytes=SHA256.HashData(Encoding.UTF8.GetBytes("dr-profile-v2-history\n"+instance+"\n"+what)).AsSpan(0,16).ToArray();
            bytes[7]=(byte)(bytes[7]&0x0F|0x80);bytes[8]=(byte)(bytes[8]&0x3F|0x80);
            return new Guid(bytes).ToString("D");
        }

        /// <summary>The embedded contents of an operation, verified against their SHA-256, or null when one is not available.</summary>
        private List<(string Sha,ProfileV2Content Content)>? Contents(HistoryOperationRecord op)
        {
            var found=new List<(string,ProfileV2Content)>();
            foreach(string recorded in op.Embedded)
            {
                string sha=recorded.ToUpperInvariant();
                byte[]? bytes=h.UnavailableBlobs.Contains(recorded)?null:blob(recorded);
                if(bytes is null||ProjectHistory.Hash(bytes)!=sha)return null;
                found.Add((sha,Content(bytes,op.Type)));
            }
            return found;
        }
        private static ProfileV2Content Content(byte[] bytes,string type)
        {
            if(ProfileV2Legacy.AsText(bytes) is not {} text)return new("text/plain",Convert.ToBase64String(bytes),ProfileV2.Base64);
            try{using var _=JsonDocument.Parse(text);return new("application/json",text);}
            catch(JsonException){return new(type=="template.csv"?"text/csv":"text/plain",text);}
        }

        /// <summary>The fingerprints the run read (exact reproduction evidence, never a requirement). Whatever cannot travel is stated.</summary>
        private static HistoryReference[]? Inputs(IEnumerable<HistoryReference> dependencies,List<ProfileV2Omission> omissions)
        {
            var kept=new List<HistoryReference>();
            foreach(var r in dependencies.DistinctBy(r=>r.Ref,StringComparer.Ordinal))
            {
                bool external=r.Ref.StartsWith("external:",StringComparison.Ordinal)&&r.Ref.Length>9&&r.Ref[9..].IndexOfAny(['/','\\',':'])<0;
                if(r.Kind is "record" or "file"&&r.Sha256 is {Length:64}&&(external||ProfileV2.PortableRef(r.Ref)))kept.Add(r with {Sha256=r.Sha256.ToUpperInvariant()});
                else omissions.Add(new("entrada:"+r.Ref,"Huella de entrada que el perfil no puede llevar."));
            }
            return kept.Count==0?null:kept.ToArray();
        }

        /// <summary>
        /// Order restrictions from what earlier operations of the profile wrote, and the limitation of reading what an omitted one wrote.
        /// Only data flow recorded in the history counts: nothing is inferred from the types.
        /// </summary>
        private List<string> Order(IEnumerable<HistoryReference> touched,IReadOnlyCollection<string> dependsOn,List<ProfileV2Omission> omissions,ref string cap)
        {
            var after=new List<string>();
            foreach(string file in touched.Select(r=>File(r.Ref)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if(_writers.TryGetValue(file,out var writer)&&!dependsOn.Contains(writer)&&!after.Contains(writer))after.Add(writer);
                if(_lost.TryGetValue(file,out var what)){omissions.Add(new("precedente:"+file,"Lo escribió una operación que el perfil omite ("+what+"): esta operación puede depender de ella."));cap="rules";}
                else if(_limited.TryGetValue(file,out var limited)){omissions.Add(new("precedente-limitado:"+file,"Lo escribió una operación del perfil con limitaciones ("+limited+"): su resultado no se reproduce con seguridad."));cap="rules";}
            }
            return after;
        }
        /// <summary>The project file of a reference: a record reference adds <c>#member</c> or <c>@range</c> to it.</summary>
        private static string File(string reference)
        {
            int cut=reference.IndexOfAny(['#','@']);
            return (cut<0?reference:reference[..cut]).Replace('\\','/');
        }
        /// <summary>
        /// Records the writes of an included operation. An earlier omission or limitation is never cleared by a later write: it may still be
        /// in the parts of the file this operation did not touch.
        /// </summary>
        private void Wrote(IEnumerable<HistoryEntry> entries,string id,bool limited)
        {
            foreach(var f in entries.SelectMany(e=>e.Files)){string file=File(f.Path);_writers[file]=id;if(limited)_limited[file]=id;}
        }

        private void Lose(HistoryEntry entry,HistoryOperationRecord? op,string code,string reason)
        {
            string what=Clip("historial:"+entry.Id.ToString("D")+" "+(op?.Type??entry.Module)+" · "+entry.Action,500);
            _omitted.Add(new(what,Clip(reason,500)));
            _diagnostics.Add(new(code,entry.Id,reason));
            if(op is not null)_lostInstances.Add(op.InstanceId);
            foreach(var f in entry.Files)_lost[File(f.Path)]=what;
        }
        private static string Title(HistoryEntry entry,string type)
        {
            string text=new((entry.Action.Length>0?entry.Action:type).Select(ch=>char.IsControl(ch)?' ':ch).ToArray());
            text=text.Trim();
            return Clip(text.Length==0?type:text,200);
        }
        private static string Clip(string text,int max)=>text.Length<=max?text:text[..(max-1)]+"…";
        private static string? Text(JsonNode? node)=>node is JsonValue v&&v.GetValueKind()==JsonValueKind.String?v.GetValue<string>():null;
    }
}
