using System.IO;
using System.Security.Cryptography;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>The four SHA-256 regions used by vanilla CRO.HashCRO. No RSA signing.</summary>
internal static class CroIntegrity
{
    internal static byte[] Rebuild(byte[] source)
    {
        if(source.Length<0x180||!source.AsSpan(0x80,4).SequenceEqual("CRO0"u8))
            throw new InvalidDataException("Cabecera CRO0 ausente o incompleta.");
        int code=BitConverter.ToInt32(source,0xB0),codeSize=BitConverter.ToInt32(source,0xB4);
        int data=BitConverter.ToInt32(source,0xB8),dataSize=BitConverter.ToInt32(source,0xBC);
        int readOnly=BitConverter.ToInt32(source,0xC0);
        byte[] result=(byte[])source.Clone();
        Write(0,0x80,0x100);Write(0x20,code,codeSize);
        if(data<readOnly)throw new InvalidDataException("Regiones CRO fuera de orden.");
        Write(0x40,readOnly,data-readOnly);Write(0x60,data,dataSize);
        return result;
        void Write(int output,int offset,int size)
        {
            if(offset<0||size<0||(long)offset+size>source.Length||(size>0&&offset<0x180&&output!=0))
                throw new InvalidDataException("Los límites de las regiones CRO no son válidos.");
            SHA256.HashData(source.AsSpan(offset,size)).CopyTo(result,output);
        }
    }
    internal static byte[] RebuildCrr(byte[] source,IReadOnlyList<byte[]> cros)
    {
        if(source.Length<0x358)throw new InvalidDataException("CRR incompleto.");
        int start=BitConverter.ToInt32(source,0x350),count=BitConverter.ToInt32(source,0x354);
        if(count!=cros.Count||count<1||start<0x358||(long)start+32L*count>source.Length)
            throw new InvalidDataException("La cantidad de CROs o los límites de la tabla CRR no coinciden.");
        // Hex ordinal order equals the byte order used by the original hash table.
        string[] hashes=cros.Select(c=>Convert.ToHexString(SHA256.HashData(c.AsSpan(0,0x80))))
            .Order(StringComparer.Ordinal).ToArray();
        byte[] result=(byte[])source.Clone();
        for(int i=0;i<hashes.Length;i++)Convert.FromHexString(hashes[i]).CopyTo(result,start+32*i);
        return result;
    }
}

internal enum CroIntegrityStatus{Correct,Repairable,Unrepairable}
/// <summary>Bytes of one CRO and static.crr as they would be after the integrity repair (unchanged when correct or unrepairable).</summary>
internal sealed record CroIntegrityPlan(CroIntegrityStatus Status,byte[] Cro,byte[] Crr,IReadOnlyList<string> Repairs,string Summary);

/// <summary>
/// Integrity of one CRO that an installer is about to patch: its inline hashes and its static.crr entry. Uses the same engine as
/// «Integridad CRO/CRR». It only classifies hashes: identity, code anchors and compatibility remain the installer's own checks,
/// which must run again on the repaired bytes. The repair is offered only when every other CRO is complete, has inline hashes that
/// match its content and is already credited by static.crr, and the table has exactly one entry per CRO, so the stale entry can only
/// belong to this CRO.
/// </summary>
internal static class CroIntegrityAssist
{
    internal static CroIntegrityPlan Plan(string name,byte[] cro,IReadOnlyList<byte[]> others,byte[] crr,IReadOnlyList<string>? otherNames=null)
    {
        string Other(int i)=>otherNames is not null&&i<otherNames.Count?otherNames[i]:"CRO "+(i+1);
        CroIntegrityPlan Fail(string why)=>new(CroIntegrityStatus.Unrepairable,cro,crr,[],why);
        byte[] repaired;
        try{repaired=CroIntegrity.Rebuild(cro);}catch(InvalidDataException e){return Fail(name+": "+e.Message);}
        if(!CroIntegrity.Rebuild(repaired).AsSpan().SequenceEqual(repaired))return Fail(name+": no coincide la verificación de hashes CRO.");
        if(crr.Length<0x358)return Fail("static.crr incompleto.");
        int start=BitConverter.ToInt32(crr,0x350),count=BitConverter.ToInt32(crr,0x354);
        if(count<1||start<0x358||(long)start+32L*count>crr.Length)return Fail("La tabla de static.crr está fuera de rango.");
        if(count!=others.Count+1)return Fail($"Inventario CRR inválido: static.crr declara {count} módulos y RomFS contiene {others.Count+1} CRO.");
        var table=Enumerable.Range(0,count).Select(i=>Convert.ToHexString(crr,start+32*i,32)).ToHashSet();
        if(table.Count!=count)return Fail("Inventario CRR inválido: static.crr repite entradas.");
        // The table is rebuilt from every header, so every other module must be a consistent CRO, not only present.
        for(int i=0;i<others.Count;i++)
        {
            string? problem;
            try{problem=CroIntegrity.Rebuild(others[i]).AsSpan().SequenceEqual(others[i])?null:"sus hashes internos no corresponden a su contenido";}
            catch(InvalidDataException e){problem=e.Message;}
            if(problem is not null)return Fail($"Inventario CRR inválido: {Other(i)} está incompleto o es inconsistente ({problem}). Revisa la ROM con Integridad CRO/CRR.");
        }
        var credited=others.Select(Header).ToArray();
        if(credited.Distinct().Count()!=credited.Length)return Fail("Inventario CRR inválido: dos CRO comparten cabecera.");
        int foreign=credited.Count(h=>!table.Contains(h));
        if(foreign>0)return Fail($"static.crr tampoco acredita {foreign} CRO más; esta reparación solo cubre {name}. Revisa la ROM con Integridad CRO/CRR.");
        if(credited.Contains(Header(repaired)))return Fail($"Inventario CRR inválido: la cabecera reparada de {name} coincide con la de otro módulo.");
        byte[] newCrr=CroIntegrity.RebuildCrr(crr,[..others,repaired]);
        bool croChanged=!repaired.AsSpan().SequenceEqual(cro),crrChanged=!newCrr.AsSpan().SequenceEqual(crr);
        if(!croChanged&&!crrChanged)return new(CroIntegrityStatus.Correct,cro,crr,[],"Integridad CRO/CRR correcta.");
        var repairs=new List<string>();
        if(croChanged)repairs.Add(name+" · hashes internos SHA-256 (cabecera 0x00–0x7F)");
        if(crrChanged)repairs.Add($"static.crr · entrada de {name} (tabla 0x{start:X}, {count} entradas)");
        return new(CroIntegrityStatus.Repairable,repaired,newCrr,repairs,"Integridad CRO/CRR desactualizada y reparable: "+string.Join("; ",repairs)+".");
    }
    internal static string Header(byte[] cro)=>Convert.ToHexString(SHA256.HashData(cro.AsSpan(0,0x80)));
}

/// <summary>How an installer treats the integrity of the CRO it writes. Legacy: only the CRO (behaviour before HOTFIX-03, kept for older recipes).</summary>
internal enum CroIntegrityMode{Legacy,Preventive}

/// <summary>
/// HOTFIX-03. Preventive integrity for the native installers that write Battle.cro (Player Level Caps, Mega Ability Sync and Persistent
/// Items Gen7). Before writing, <see cref="CroIntegrityAssist.Plan"/> must find the CRO, the rest of the inventory and static.crr correct;
/// then the same plan, run on the installer's output, updates the CRO's inline hashes and its static.crr entry in the same transaction.
/// When the integrity was already stale or not credited before installing, nothing is repaired: the installer writes only the CRO,
/// as before, and the preview and the history say why. Operations recorded before HOTFIX-03 carry no marker and replay as
/// <see cref="CroIntegrityMode.Legacy"/>, so an exact reproduction keeps its historical result.
/// </summary>
internal static class CroPreventiveIntegrity
{
    /// <summary>Marker of the manual operation (recipe) and history parameter. Its absence in a recorded operation means legacy.</summary>
    internal const string Key="CroIntegrity",Preventive="preventive",Legacy="legacy",BeforeKey="CroIntegrityBefore",UpdateKey="CroIntegrityUpdate",InventoryKey="CroIntegrityInventory";
    private static readonly AsyncLocal<CroIntegrityMode?> Slot=new();
    /// <summary>Preventive, unless a recorded operation without the marker is being replayed.</summary>
    internal static CroIntegrityMode Mode=>Slot.Value??CroIntegrityMode.Preventive;
    /// <summary>The mode a recorded operation was made with; an unknown value is refused rather than guessed.</summary>
    internal static CroIntegrityMode Recorded(System.Text.Json.Nodes.JsonObject payload)=>payload[Key]?.GetValue<string>() switch
    {
        null=>CroIntegrityMode.Legacy,Preventive=>CroIntegrityMode.Preventive,
        var other=>throw new InvalidDataException("Modo de integridad CRO/CRR desconocido en la receta: "+other+".")
    };
    /// <summary>Marks the manual operation being recorded (a record save or Player Level Caps) when its proposal was preventive, so its recipe replays the same way.</summary>
    internal static void Mark(IReadOnlyDictionary<string,string> parameters)
    {
        if(parameters.GetValueOrDefault(Key)==Preventive&&ManualOperationScope.Current is {} op&&op["Kind"]?.GetValue<string>() is "record" or "playercaps"&&op["Payload"] is System.Text.Json.Nodes.JsonObject payload)
            payload[Key]=Preventive;
    }
    internal static IDisposable Use(CroIntegrityMode mode){var previous=Slot.Value;Slot.Value=mode;return new Restore(previous);}
    private sealed class Restore(CroIntegrityMode? previous):IDisposable{public void Dispose()=>Slot.Value=previous;}

    internal sealed record Outcome(IReadOnlyList<FileChange> Files,IReadOnlyList<(string Path,byte[] Fingerprint)> Dependencies,
        IReadOnlyDictionary<string,string> Parameters,IReadOnlyList<BatchChange> Changes,string Summary);

    internal static string CrrPath(string romfs)=>Path.Combine(romfs,".crr","static.crr");
    /// <summary>Every CRO next to <paramref name="croPath"/> except itself: the inventory static.crr credits.</summary>
    internal static string[] OtherCroPaths(string croPath)=>Directory.GetFiles(Path.GetDirectoryName(Path.GetFullPath(croPath))!)
        .Where(p=>Path.GetExtension(p).Equals(".cro",StringComparison.OrdinalIgnoreCase)&&!Path.GetFullPath(p).Equals(Path.GetFullPath(croPath),StringComparison.OrdinalIgnoreCase))
        .Select(Path.GetFullPath).Order(StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>
    /// The files to write for an installer that turns <paramref name="before"/> into <paramref name="after"/>, under the current mode.
    /// Throws, with nothing written, only when the integrity was correct and the output could not be credited.
    /// </summary>
    internal static Outcome Prepare(string croPath,string romfs,byte[] before,byte[] after,int firstChangeId)
    {
        string name=Path.GetFileName(croPath);
        var cro=new FileChange(croPath,before,after);
        if(Mode==CroIntegrityMode.Legacy)
            return new([cro],[],new Dictionary<string,string>{{Key,Legacy}},[],"Integridad CRO/CRR: comportamiento heredado de la receta (solo "+name+"; static.crr no se modifica).");
        var parameters=new Dictionary<string,string>{{Key,Preventive}};
        if(!cro.Changed)return new([cro],[],parameters,[],"");
        Outcome Untouched(string state,string why,bool listed=true)
        {
            parameters[BeforeKey]=state;
            string summary="Integridad CRO/CRR ya "+(state=="stale"?"desactualizada":"no acreditada")+" antes de instalar: "+why+
                " Se escribe solo "+name+", como antes; static.crr no se actualiza ni se repara en silencio. Revisa la ROM con «Integridad CRO/CRR».";
            return new([cro],[],parameters,!listed?[]:[new(firstChangeId,"Integridad CRO/CRR · "+name,"Estado previo a la instalación",state=="stale"?"Desactualizada":"No acreditada","Sin actualizar (no se repara)")],summary);
        }
        string crrPath=CrrPath(romfs);
        // Without static.crr there is no table to keep in step: recorded in the history, not listed as a change.
        if(!File.Exists(crrPath))return Untouched("unaccredited","falta .crr/static.crr.",false);
        byte[] crr=File.ReadAllBytes(crrPath);
        var others=OtherCroPaths(croPath).Select(p=>(Path:p,Data:File.ReadAllBytes(p))).ToArray();
        byte[][] otherData=others.Select(o=>o.Data).ToArray();string[] otherNames=others.Select(o=>Path.GetFileName(o.Path)).ToArray();
        var pre=CroIntegrityAssist.Plan(name,before,otherData,crr,otherNames);
        if(pre.Status!=CroIntegrityStatus.Correct)return Untouched(pre.Status==CroIntegrityStatus.Repairable?"stale":"unaccredited",pre.Summary);
        var post=CroIntegrityAssist.Plan(name,after,otherData,crr,otherNames);
        if(post.Status==CroIntegrityStatus.Unrepairable)
            throw new InvalidDataException("No se modificó ningún archivo. No se pudo actualizar la integridad CRO/CRR de "+name+": "+post.Summary);
        // The update may only touch the inline hash header; anything else would be a change the installer did not make.
        if(post.Cro.Length!=after.Length||!post.Cro.AsSpan(0x80).SequenceEqual(after.AsSpan(0x80)))
            throw new InvalidDataException("No se modificó ningún archivo. La actualización de integridad cambiaría "+name+" fuera de sus hashes.");
        var files=new List<FileChange>{new(croPath,before,post.Cro)};var changes=new List<BatchChange>();
        if(!post.Crr.AsSpan().SequenceEqual(crr))
        {
            files.Add(new(crrPath,crr,post.Crr));
            changes.Add(new(firstChangeId,"static.crr","Entrada de "+name,"Hash anterior","Hash nuevo (lista ordenada)"));
        }
        if(post.Repairs.Count>0)
        {
            parameters[UpdateKey]=string.Join(" | ",post.Repairs);
            parameters[InventoryKey]=(others.Length+1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        // The new table is built from every header: any change to another CRO voids the proposal.
        var dependencies=post.Repairs.Count>0?others.Select(o=>(o.Path,SHA256.HashData(o.Data))).ToArray():[];
        return new(files,dependencies,parameters,changes,post.Repairs.Count>0?"Integridad CRO/CRR actualizada en la misma operación: "+string.Join("; ",post.Repairs)+".":"");
    }

    /// <summary>Apply-time check of a preventive update: the other CROs are byte-identical and the inventory is the same list.</summary>
    internal static void Verify(string croPath,IReadOnlyDictionary<string,string> parameters,IEnumerable<(string Path,byte[] Fingerprint)> dependencies)
    {
        if(!parameters.ContainsKey(UpdateKey))return;
        var expected=dependencies.Select(d=>Path.GetFullPath(d.Path)).Where(p=>Path.GetExtension(p).Equals(".cro",StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase);
        if(!expected.SequenceEqual(OtherCroPaths(croPath),StringComparer.OrdinalIgnoreCase))throw new IOException("Cambió la lista de CROs. Genera otra vista previa.");
    }
}

internal sealed class GameCroIntegrityService(GameProjectSession project)
{
    private readonly Guid _owner=Guid.NewGuid();
    private string[] Inventory()=>Directory.GetFiles(project.GameConfiguration.RomFS)
        .Where(p=>Path.GetExtension(p).Equals(".cro",StringComparison.OrdinalIgnoreCase))
        .Order(StringComparer.OrdinalIgnoreCase).ToArray();
    internal EditorProposal Preview(bool updateCrr)
    {
        string[] paths=Inventory();
        if(paths.Length==0)throw new FileNotFoundException("No hay archivos CRO en RomFS.");
        var files=new List<FileChange>();var changes=new List<BatchChange>();int done=0;
        foreach(string path in paths)
        {
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("El archivo CRO debe pertenecer a la carpeta del proyecto.");
            byte[] before=File.ReadAllBytes(path),after=CroIntegrity.Rebuild(before);
            if(!CroIntegrity.Rebuild(after).AsSpan().SequenceEqual(after))
                throw new InvalidDataException("No coincide la verificación de hashes CRO.");
            var file=new FileChange(path,before,after);files.Add(file);
            if(file.Changed)changes.Add(new(++done,Path.GetFileName(path),"Hashes CRO SHA-256",
                Convert.ToHexString(SHA256.HashData(before.AsSpan(0,0x80))),Convert.ToHexString(SHA256.HashData(after.AsSpan(0,0x80)))));
            UiProgress.Count("Calculando hashes CRO",files.Count,paths.Length+(updateCrr?1:0));
        }
        if(updateCrr)
        {
            string path=Path.Combine(project.GameConfiguration.RomFS,".crr","static.crr");
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("El archivo CRR debe pertenecer al proyecto.");
            byte[] before=File.ReadAllBytes(path);
            byte[] after=CroIntegrity.RebuildCrr(before,files.Select(f=>f.Proposed()).ToArray());
            var file=new FileChange(path,before,after);files.Add(file);
            if(file.Changed)changes.Add(new(++done,"static.crr","Tabla de hashes CRR",
                Convert.ToHexString(SHA256.HashData(before)),Convert.ToHexString(SHA256.HashData(after))));
            UiProgress.Count("Tabla CRR verificada",files.Count,files.Count);
        }
        foreach(var file in files)GarcTransaction.ReadUnchanged(file.Path,file.Fingerprint);
        return new(_owner,"Reconstruir hashes CRO"+(updateCrr?" y CRR":""),0,files,changes,
            new Dictionary<string,string>{{"UpdateCRR",updateCrr.ToString()},{"CROCount",paths.Length.ToString()}},
            files.Select(f=>(f.Path,f.Fingerprint)));
    }
    internal void Apply(EditorProposal proposal)
    {
        using var manual=ManualOperationScope.Begin("crointegrity","crointegrity",new{UpdateCRR=bool.Parse(proposal.Parameters["UpdateCRR"])});
        if(proposal.Owner!=_owner)throw new InvalidOperationException("La propuesta pertenece a otro proyecto.");
        string[] expected=proposal.Files.Where(f=>Path.GetExtension(f.Path).Equals(".cro",StringComparison.OrdinalIgnoreCase))
            .Select(f=>f.Path).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        if(!expected.SequenceEqual(Inventory(),StringComparer.OrdinalIgnoreCase))
            throw new IOException("Cambió la lista de CROs. Genera otra vista previa.");
        foreach(var dependency in proposal.Dependencies)GarcTransaction.ReadUnchanged(dependency.Path,dependency.Fingerprint);
        project.History.Commit(proposal.Files,"Herramientas ROM",proposal.Action,proposal.Changes,proposal.Parameters);
    }
}
