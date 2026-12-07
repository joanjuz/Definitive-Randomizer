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
