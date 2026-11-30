using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

// Experimental, independently pinned XY native code. Admits only known CRO deltas and item prices.
// Do not expose to Global/Batch until gameplay and binary coexistence are qualified.
internal sealed class GameXYExperimentalPlayerCapsService(GameProjectSession project)
{
    internal static readonly string[] Bosses = ["Violeta", "Lino", "Corelia", "Amaro", "Lem", "Valeria", "Ástrid", "Édel", "Alto Mando", "Dianta"];
    internal static readonly int[] Example = [16,30,37,45,47,52,65,78,82,85];
    private static readonly string[] Owned = ["ExeFS/.code.bin", "RomFS/DllBattle.cro", "exheader.bin", "ncchheader.bin", "RomFS/.crr/static.crr", "RomFS/DllField.cro"];
    private const string StockBattleHeaderHash = "24A45A74BEBDE74B039CF1F11113E23C58C79F929FD03A5A4BE3B9ECD43EFAF6", StockItemShape = "8EF431470A5055A9A1FE2A0BD82023CC6165FE5FADD221ECB2EF50E2B6389B96";
    private const string Items = "RomFS/a/2/2/0", Field = "RomFS/DllField.cro";
    private const string FieldOldHeader = "3A73266A53A2AF4C3FC6C29A7E4F33AFE0844E4C202BB481A58BCD34BF0095C07122F27F2D587341DFA86A36B4DD9A3D335B65B8A98FA4D85A5E347B50D65713D7399CEE3765612212AE8568054D6915D5910FBC2D5864B0B4097D32DE7897D501A9DB3017BB26ED472127C99876CA3F07260D4B247BF6C440C3F31E44FA38CB", FieldRepairedSha = "F27298BC26E158087EE0584F4B2A2F89BF17BA48C10FA80ED4DAF00FA9657BE9";
    private const int Start = 0x43BEDC, Size = 284, Table = 272, Bridge = 0xCD380;
    private const string Code = "ExeFS/.code.bin", Battle = "RomFS/DllBattle.cro", Ex = "exheader.bin", Header = "ncchheader.bin", Crr = "RomFS/.crr/static.crr";
    private static readonly (int At, uint Original, int Target)[] Hooks = [(0x33ECCC,0xE3500064U,0x43BEE4), (0x33DFB8,0xE3590064U,0x43BEFC), (0x29D758,0xE3550064U,0x43BF0C)];
    // Exact experimental Y composition, locally audited against stock and mint PR before source installation.
    private static readonly Dictionary<string,(int Size,string Sha)> ExperimentalY = new(StringComparer.Ordinal)
    {
        ["ncchheader.bin"] = (512, "C83D1FAF22DECCF1223F16ABF77219664C1E73F684922D146DA388D9A590B139"),
        ["exheader.bin"] = (2048, "F64B947A13E9B634665E5A4D7D7E7FB7410201871AD091510967BE72A7BEF47C"),
        ["ExeFS/.code.bin"] = (5156864, "338B198BBF5D24F87CC1F8346644B23704835808511D0EB18762FDB736B10FCC"),
        ["RomFS/DllBattle.cro"] = (1040384, "84E125B4DEB74D523DFC742E3A1D46AE3601B5B24A2F9E4D5CF0EA80A7AB7A42"),
        ["RomFS/DllBag.cro"] = (110592, "BD0947324F9F42A701115789DC50FA35B550A1B655F1F460FE771EF463F9FA1D"),
        ["RomFS/DllField.cro"] = (1302528, "0B5F18B487BC214FF6FFD3ED072A3054438928F59C12413B16EAC77E763FCF7B"),
        ["RomFS/static.crs"] = (36864, "598EAA950FEC39DD4D7915257299B4BCECE7E143F3542A31EB5772E7F89FECBD"),
        ["RomFS/.crr/static.crr"] = (8192, "8E0DB728C01E93683D9568831B6D49BD197EEAFE83DCACDC134A631455B984B6"),
        ["RomFS/a/2/2/0"] = (40272, "448016074049645A9C7069E27CFA185C39AE3763E2ED215C21CCC2F805720B84"),
    };
    private static bool MatchesExperimentalY(Dictionary<string,byte[]> source,string title) =>
        title == "0004000000055E00" && source.Count == ExperimentalY.Count &&
        ExperimentalY.All(p=>source.TryGetValue(p.Key,out var data)&&data.Length==p.Value.Size&&Hash(data)==p.Value.Sha);
    private readonly Guid _owner = Guid.NewGuid();
    internal sealed record Snapshot(Dictionary<string,string> Paths, Dictionary<string,byte[]> Current, Dictionary<string,byte[]> Original, int[]? Installed, string Title);
    internal sealed record Proposal(Guid Owner, int[]? Caps, IReadOnlyList<FileChange> Files, IReadOnlyList<(string Path,byte[] Fingerprint)> Dependencies, string Report);
    private static void Check(bool valid, string message) { if (!valid) throw new InvalidDataException(message); }
    private static uint Word(byte[] b,int at) => BitConverter.ToUInt32(b,at);
    private static void Put(byte[] b,int at,uint v) => BitConverter.GetBytes(v).CopyTo(b,at);
    private static string Hash(byte[] b) => Convert.ToHexString(SHA256.HashData(b));
    private static uint Bl(int at,int to) => 0xEB000000U | ((uint)((to-at-8)>>2)&0xFFFFFFU);
    private static Dictionary<string,byte[]> Copy(Dictionary<string,byte[]> d) => d.ToDictionary(p=>p.Key,p=>(byte[])p.Value.Clone(),StringComparer.Ordinal);
    private static byte[] Resource(string name)
    {
        using var stream = typeof(GameXYExperimentalPlayerCapsService).Assembly.GetManifestResourceStream(name) ?? throw new InvalidDataException("Recurso de investigación ausente: "+name);
        using var buffer = new MemoryStream(); stream.CopyTo(buffer); return buffer.ToArray();
    }
    internal static void ValidateCaps(int[] caps)
    {
        Check(caps.Length==10 && caps.All(x=>x is >=1 and <=100),"Se necesitan diez caps enteros de 1 a 100.");
        Check(caps.SequenceEqual(caps.Order()),"Los caps no deben retroceder.");
    }
    private static byte[] Payload(int[] caps)
    {
        ValidateCaps(caps);
        byte[] b=Convert.FromHexString(System.Text.Encoding.ASCII.GetString(Resource("XYExperimentalCaps.Payload")).Trim());
        Check(b.Length==Size && Word(b,0)==0x434C5958U && Word(b,4)==1,"Payload desconocido.");
        for(int i=0;i<10;i++)b[Table+i]=(byte)caps[i]; return b;
    }
    private static void NoLinks(string path)
    {
        for(FileSystemInfo? f=new FileInfo(path);f is not null;f=f is FileInfo file?file.Directory:((DirectoryInfo)f).Parent)
            Check((f.Attributes&FileAttributes.ReparsePoint)==0,"No se admiten enlaces: "+f.FullName);
    }
    private static string ExactFile(string path)
    {
        Check(File.Exists(path),"Falta "+path);
        string[] matches=Directory.GetFiles(Path.GetDirectoryName(path)!).Where(p=>Path.GetFileName(p).Equals(Path.GetFileName(path),StringComparison.OrdinalIgnoreCase)).ToArray();
        Check(matches.Length==1 && Path.GetFileName(matches[0])==Path.GetFileName(path),"Nombre físico incompatible: "+path);
        NoLinks(matches[0]);return matches[0];
    }
    private static string Alias(params string[] choices)
    {
        var found=choices.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        Check(found.Length==1,"Debe existir una sola cabecera/ejecutable: "+string.Join(" / ",choices));return ExactFile(found[0]);
    }
    // All 718 XY item records are 36 bytes. Canonicalize only the two price bytes.
    private static string ItemShape(byte[] b)
    {
        const int count=718, h=28, flen=12+4*count, fat=h+flen, blen=12+16*count, img=fat+blen, data=img+12;
        Check(b.Length==data+36*count && b.AsSpan(0,4).SequenceEqual("CRAG"u8) && Word(b,4)==28 && Word(b,8)==0x0400FEFF && Word(b,12)==4 && Word(b,16)==data && Word(b,20)==b.Length,"Catálogo XY: cabecera GARC incompatible.");
        Check(b.AsSpan(h,4).SequenceEqual("OTAF"u8)&&Word(b,h+4)==flen&&BitConverter.ToUInt16(b,h+8)==count,"Catálogo XY: FATO incompatible.");
        Check(b.AsSpan(fat,4).SequenceEqual("BTAF"u8)&&Word(b,fat+4)==blen&&Word(b,fat+8)==count,"Catálogo XY: FATB incompatible.");
        Check(b.AsSpan(img,4).SequenceEqual("BMIF"u8)&&Word(b,img+4)==12&&Word(b,img+8)==36*count,"Catálogo XY: FIMB incompatible.");
        byte[] normalized=new byte[36*count];
        for(int i=0;i<count;i++)
        {
            int at=fat+12+i*16;
            Check(Word(b,h+12+i*4)==i*16&&Word(b,at)==1&&Word(b,at+4)==i*36&&Word(b,at+8)==(i+1)*36&&Word(b,at+12)==36,"Catálogo XY: registro incompatible ID "+i);
            b.AsSpan(data+i*36,36).CopyTo(normalized.AsSpan(i*36));normalized[i*36]=normalized[i*36+1]=0;
        }
        return Hash(normalized);
    }
    private static string BattleHeader(byte[] b)=>Hash(b.AsSpan(0,0x80).ToArray());
    private static byte[] RegisterHash(byte[] crr,string old,string next)
    {
        int at=checked((int)Word(crr,0x350)),n=checked((int)Word(crr,0x354));
        Check(at>=0x358&&n>0&&checked(at+n*32)<=crr.Length,"Tabla CRR inválida.");
        var hashes=Enumerable.Range(0,n).Select(i=>Convert.ToHexString(crr.AsSpan(at+i*32,32))).ToArray();
        Check(hashes.Count(x=>x==old)==1 && (old==next || !hashes.Contains(next)),"Registro CRR no unívoco.");
        if(old==next)return (byte[])crr.Clone();
        hashes[Array.IndexOf(hashes,old)]=next;Array.Sort(hashes,StringComparer.Ordinal);
        byte[] output=(byte[])crr.Clone();for(int i=0;i<n;i++)Convert.FromHexString(hashes[i]).CopyTo(output,at+i*32);return output;
    }
    private static byte[] Register(byte[] crr,byte[] before,byte[] after)=>RegisterHash(crr,BattleHeader(before),BattleHeader(after));
    private static byte[] RegisterBase(byte[] crr,byte[] before,byte[] after)
    {
        // Inspect has already verified that the only admissible CRR alternatives are stock
        // or a canonical registration of the actual pre-caps CRO. Some known editors leave the stock registration.
        int at=checked((int)Word(crr,0x350)),n=checked((int)Word(crr,0x354));
        Check(at>=0x358&&n>0&&checked(at+n*32)<=crr.Length,"Tabla CRR inválida.");
        var hashes=Enumerable.Range(0,n).Select(i=>Convert.ToHexString(crr.AsSpan(at+i*32,32))).ToArray();
        string actual=BattleHeader(before);
        return RegisterHash(crr,hashes.Contains(actual)?actual:StockBattleHeaderHash,BattleHeader(after));
    }
    private static Dictionary<string,byte[]> Install(Dictionary<string,byte[]> original,int[] caps)
    {
        byte[] payload=Payload(caps);var result=Copy(original);byte[] code=result[Code],cro=result[Battle],ex=result[Ex],header=result[Header];
        Check(code.AsSpan(Start,292).ToArray().All(x=>x==0),"Página ejecutable ocupada.");
        foreach(var h in Hooks){Check(Word(code,h.At)==h.Original,"Instrucción original distinta.");Put(code,h.At,Bl(h.At,h.Target));}
        Check(Word(code,0x29D75C)==0x83A05064U,"Clamp original distinto.");Put(code,0x29D75C,0xE320F000);payload.CopyTo(code,Start);
        Check(CroCodeAllocator.TryCreate(cro,out var allocator,out string error),error);
        var grant=allocator.Allocate(20,"XY Player Level Caps experimental bridge");
        Check(grant.Success&&grant.Offset==Bridge&&allocator.CodeEnd==0xCD37C&&allocator.ExecutablePaddingEnd==0xCE000,"Espacio CRO no acreditado.");
        Check(Word(cro,0x726B8)==0xE3500064U&&cro.AsSpan(Bridge,20).ToArray().All(x=>x==0),"Hook EXP ocupado.");
        uint[] words=[0xE92D5000,0xE59FC004,0xE12FFF3C,0xE8BD9000,0x53BEE4];
        for(int i=0;i<words.Length;i++)Put(cro,Bridge+i*4,words[i]);
        Put(cro,0x726B8,Bl(0x726B8,Bridge));Put(cro,checked((int)Word(cro,0xC8))+4,checked((uint)(Bridge+20)-allocator.CodeStart));
        result[Battle]=CroIntegrity.Rebuild(cro);
        Check(Word(ex,0x10)==0x100000&&Word(ex,0x18)==Start&&Word(ex,0x14)*0x1000==0x43C000,"Mapeo ejecutable no acreditado.");
        Check(Word(header,0x180)==0x400&&header.AsSpan(0x160,32).SequenceEqual(SHA256.HashData(ex.AsSpan(0,0x400))),"Hash exheader original no coincide.");
        Put(ex,0x18,Start+Size);SHA256.HashData(ex.AsSpan(0,0x400)).CopyTo(header,0x160);
        result[Crr]=RegisterBase(original[Crr],original[Battle],result[Battle]);
        if(MatchesExperimentalY(original,BitConverter.ToUInt64(original[Header],0x118).ToString("X16")))
        {
            result[Field]=CroIntegrity.Rebuild(original[Field]);
            Check(Hash(result[Field])==FieldRepairedSha,"Reparación de Campo distinta de la acreditada.");
            result[Crr]=Register(result[Crr],original[Field],result[Field]);
        }
        return result;
    }
    private static Dictionary<string,byte[]> Invert(Dictionary<string,byte[]> current)
    {
        var original=Copy(current);var code=original[Code];var cro=original[Battle];var ex=original[Ex];var header=original[Header];
        foreach(var h in Hooks)Put(code,h.At,h.Original);Put(code,0x29D75C,0x83A05064U);Array.Clear(code,Start,Size);
        Put(cro,0x726B8,0xE3500064U);Array.Clear(cro,Bridge,20);Put(cro,checked((int)Word(cro,0xC8))+4,0xCD1FC);
        original[Battle]=CroIntegrity.Rebuild(cro);Put(ex,0x18,Start);SHA256.HashData(ex.AsSpan(0,0x400)).CopyTo(header,0x160);
        original[Crr]=Register(current[Crr],current[Battle],original[Battle]);
        if(Hash(current[Field])==FieldRepairedSha && BitConverter.ToUInt64(current[Header],0x118)==0x0004000000055E00UL)
        {
            Convert.FromHexString(FieldOldHeader).CopyTo(original[Field],0);
            Check(Hash(original[Field])==ExperimentalY[Field].Sha,"Campo original no coincide con la auditoría.");
            original[Crr]=Register(original[Crr],current[Field],original[Field]);
        }
        return original;
    }
    internal Snapshot Inspect()
    {
        Check(project.GameConfiguration.XY,"Solo Pokémon X/Y.");
        var config=project.GameConfiguration;string root=Path.GetDirectoryName(Path.GetFullPath(config.RomFS))!;
        var paths=new Dictionary<string,string>(StringComparer.Ordinal){[Header]=Alias(Path.Combine(root,"ncchheader.bin"),Path.Combine(root,"HeaderNCCH0.bin")),[Ex]=Alias(Path.Combine(root,"exheader.bin"),Path.Combine(root,"DecryptedExHeader.bin")),[Code]=Alias(Path.Combine(config.ExeFS,".code.bin"),Path.Combine(config.ExeFS,"code.bin"))};
        foreach(string name in new[]{Battle,Crr,"RomFS/DllBag.cro","RomFS/DllField.cro","RomFS/static.crs","RomFS/a/2/2/0"})paths[name]=ExactFile(Path.Combine(config.RomFS,name[6..]));
        var current=paths.ToDictionary(p=>p.Key,p=>File.ReadAllBytes(p.Value),StringComparer.Ordinal);
        string title=BitConverter.ToUInt64(current[Header],0x118).ToString("X16");
        Check(title is "0004000000055D00" or "0004000000055E00","Title ID NCCH no acreditado.");
        Check(BitConverter.ToUInt64(current[Ex],0x200).ToString("X16")==title,"Exheader de otro título.");
        using var doc=JsonDocument.Parse(Resource("XYExperimentalCaps.Profiles"));var pins=doc.RootElement.GetProperty("titles").GetProperty(title).GetProperty("resources");
        void Pin(string name,byte[] bytes){var p=pins.GetProperty(name);Check(bytes.Length==p.GetProperty("size").GetInt32()&&Hash(bytes)==p.GetProperty("sha256").GetString(),"Dependencia no acreditada: "+name);}
        // A recognized installed copy is inverted before authenticating the complete base.
        // Do not skip the original V2 admission for any other ROM or cross-title candidate.
        void ValidateBase(Dictionary<string,byte[]> source)
        {
            if(MatchesExperimentalY(source,title))
            {
                foreach(string name in new[]{Battle,"RomFS/DllBag.cro"})
                    Check(CroIntegrity.Rebuild(source[name]).AsSpan().SequenceEqual(source[name]),"Hashes CRO inválidos: "+name);
                Check(Hash(CroIntegrity.Rebuild(source[Field]))==FieldRepairedSha,"Campo no reproduce la reparación acreditada.");
                Check(Gen6PersistentItemsPatcher.Inspect(source[Battle])!=Gen6PersistentItemsPatcher.State.Partial,"Persistent Items parcial.");
                Check(Register(source[Crr],source[Battle],source[Battle]).AsSpan().SequenceEqual(source[Crr]),"Registro CRO no unívoco.");
                return;
            }
            foreach(var p in source)Check(p.Value.Length==pins.GetProperty(p.Key).GetProperty("size").GetInt32(),"Tamaño incompatible: "+p.Key+". Si cambió el perfil experimental, requiere nueva auditoría.");
            foreach(var p in source.Where(p=>!Owned.Contains(p.Key)&&p.Key!=Items))Pin(p.Key,p.Value);
            Pin(Field,source[Field]);
            Check(ItemShape(source[Items])==StockItemShape,"Catálogo de objetos: cambios distintos de precios. No se acredita compatibilidad.");
            foreach(string name in new[]{Code,Ex,Header})Pin(name,source[name]);
            // Reuse the proven XY shape admission: only type chart, King Shield and both PI gates.
            Check(Gen6PersistentItemsPatcher.Inspect(source[Battle])!=Gen6PersistentItemsPatcher.State.Partial,"Persistent Items parcialmente instalado.");
            byte[] crr=source[Crr];
            if(Hash(crr)!=pins.GetProperty(Crr).GetProperty("sha256").GetString())
                Pin(Crr,RegisterHash(crr,BattleHeader(source[Battle]),StockBattleHeaderHash));
        }
        int[]? installed=null;Dictionary<string,byte[]> original=current;
        Check(current[Code].Length>=Start+Size && current[Battle].Length>=Bridge+20 && current[Ex].Length>=0x400 && current[Header].Length>=0x184,"Recursos truncados.");
        if(Word(current[Code],Start)==0x434C5958U)
        {
            Check(Word(current[Code],Start+4)==1,"Versión de Player Level Caps no acreditada.");
            installed=current[Code].AsSpan(Start+Table,10).ToArray().Select(b=>(int)b).ToArray();ValidateCaps(installed);
            Check(CroIntegrity.Rebuild(current[Battle]).AsSpan().SequenceEqual(current[Battle]),"Hashes CRO instalados inválidos.");
            original=Invert(current);ValidateBase(original);
            var canonical=Install(original,installed);
            foreach(string name in Owned)Check(current[name].AsSpan().SequenceEqual(canonical[name]),"Instalación parcial o ajena: "+name);
        }
        else ValidateBase(original);
        return new(paths,current,original,installed,title);
    }
    internal Proposal Preview(int[]? caps)
    {
        if(caps is not null)ValidateCaps(caps);
        var state=Inspect();var desired=caps is null?state.Original:Install(state.Original,caps);
        var files=Owned.Select(n=>new FileChange(state.Paths[n],state.Current[n],desired[n])).Where(f=>f.Changed).ToArray();
        var deps=state.Paths.Select(p=>(p.Value,SHA256.HashData(state.Current[p.Key]))).ToArray();
        string report=(caps is null?"Retirar prototipo":"Instalar/actualizar prototipo")+" · "+state.Title+"\n"+string.Join("\n",files.Select(f=>Path.GetFileName(f.Path)+": "+Hash(f.Original())+" → "+Hash(f.Proposed())));
        return new(_owner,caps is null?null:(int[])caps.Clone(),files,deps,report);
    }
    internal void Apply(Proposal proposal)
    {
        Check(proposal.Owner==_owner,"Propuesta de otra sesión.");
        var canonical=Preview(proposal.Caps);
        Check(canonical.Files.Count==proposal.Files.Count&&canonical.Files.Zip(proposal.Files).All(p=>p.First.Path==p.Second.Path&&p.First.Fingerprint.AsSpan().SequenceEqual(p.Second.Fingerprint)&&p.First.Proposed().AsSpan().SequenceEqual(p.Second.Proposed())),"Vista previa obsoleta.");
        Check(canonical.Dependencies.Count==proposal.Dependencies.Count&&canonical.Dependencies.Zip(proposal.Dependencies).All(p=>p.First.Path==p.Second.Path&&p.First.Fingerprint.AsSpan().SequenceEqual(p.Second.Fingerprint)),"Dependencias modificadas.");
        var held=new List<FileStream>();
        try
        {
            foreach(var d in canonical.Dependencies.Where(d=>!canonical.Files.Any(f=>f.Path==d.Path)))
            {NoLinks(d.Path);var stream=new FileStream(d.Path,FileMode.Open,FileAccess.Read,FileShare.Read);held.Add(stream);Check(SHA256.HashData(stream).AsSpan().SequenceEqual(d.Fingerprint),"Dependencia modificada: "+d.Path);}
            if(canonical.Files.Count==0)return;
            project.History.Commit(canonical.Files,"Mecánicas y CRO",proposal.Caps is null?"Retirar Player Level Caps XY experimental":"Instalar/actualizar Player Level Caps XY experimental",
                (proposal.Caps??[]).Select((v,i)=>new BatchChange(i,Bosses[i],"Cap","",v.ToString())).ToArray(),new Dictionary<string,string>{{"ActionId","research.xy.player-level-caps.ui"},{"Gameplay","owner-reported-base; exact-Y-composition-local-audit; gameplay-pending"},{"Caps",string.Join(",",proposal.Caps??[])}});
        }
        finally{foreach(var stream in held)stream.Dispose();}
    }
}
