using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using pk3DS.Core.Modding.Research;
using pk3DS.Core.Randomizers;

namespace ThreeDS.Progressive.Services;

// Official profile catalog manifest (docs/contracts/OFFICIAL_CATALOG.md). An application contract, not part of Profile V2: every
// document it lists is an ordinary Profile V2 document read with the strict reader. Every object is closed.
internal sealed record OfficialCatalogManifest(string Format,int Version,string CatalogVersion,string AppVersion,OfficialProfileEntry[] Profiles);
internal sealed record OfficialProfileEntry(string Key,string Name,OfficialFamilyEntry[] Families,OfficialAddon[] Addons);
/// <summary>
/// <see cref="Status"/>: <c>complete</c> or <c>reduced</c> (D-07), with the pieces the family lacks in <see cref="Missing"/>. <see cref="Warnings"/>
/// (format 2, P2.2-J): what the user must know of the default selection in this family, such as the Gen7 drafts that keep their recorded seed
/// (H-01); absent or null means none.
/// </summary>
internal sealed record OfficialFamilyEntry(string Family,string Status,string[] Missing,OfficialDocumentEntry[] Documents,string[]? Warnings=null);
/// <summary>One document and the project titles that select it. Operation identities are those of the document.</summary>
internal sealed record OfficialDocumentEntry(string File,string Sha256,string[] Titles,string[] Default,OfficialAddonOperations[] Addons,OfficialVariantSlot[] Variants);
internal sealed record OfficialAddonOperations(string Addon,string[] Operations);
/// <summary>A precomposed variant slot (D-05): <see cref="Base"/> runs unless an option's add-on set is chosen; base and options exclude each other.</summary>
internal sealed record OfficialVariantSlot(string Base,OfficialVariant[] Options);
internal sealed record OfficialVariant(string[] Addons,string Operation);
internal sealed record OfficialAddon(string Key,string Name,string[] Families,string[] Conflicts,string[] Warnings);

internal sealed class OfficialCatalogException(string code,string message):IOException(message)
{
    internal string Code=>code;
}

/// <summary>What <see cref="OfficialCatalog.Select(string,string,ulong?,IReadOnlyCollection{string})"/> chose: the document and the operation identities to run, in document order.</summary>
internal sealed record OfficialSelection(OfficialProfileEntry Profile,OfficialFamilyEntry Family,OfficialDocumentEntry Entry,ProfileV2Document Document,
    string? Title,IReadOnlyList<string> Addons,IReadOnlyList<string> Selection,IReadOnlyList<string> Warnings)
{
    internal bool Reduced=>Family.Status==OfficialCatalog.Reduced;
}

/// <summary>
/// Loads an official catalog as read-only resources (D-11), checks every SHA-256, the application version (D-12), the per-title rules (D-03 c)
/// and the precomposed variants (D-05), and chooses the document and the selection for a family and title. Pure: it reads only the bytes it
/// is given (or the files of one folder) and the NCCH header of a project; it never writes and never runs anything.
/// </summary>
internal sealed class OfficialCatalog
{
    internal const string Format="definitive-randomizer-official-catalog",ManifestFile="official-profiles.json",Complete="complete",Reduced="reduced";
    /// <summary>2 since P2.2-J (family <c>warnings</c>). A catalog belongs to one application version (D-12), so only this format is read.</summary>
    internal const int Version=2;
    private const string IdNamespace="definitive-randomizer-official-catalog-1";

    /// <summary>
    /// Title IDs already identified in the code (X/Y: Persistent Items and the move reminder; OR/AS: Rare Candy; US/UM: DGD and mints).
    /// Sun and Moon are absent on purpose: D-03 gives SM one document, so no selection needs their title.
    /// </summary>
    internal static readonly IReadOnlyDictionary<ulong,(string Family,string Title)> Titles=new Dictionary<ulong,(string,string)>
    {
        [Gen6MoveReminderProfile.XTitleId]=("XY","X"),[0x0004000000055E00UL]=("XY","Y"),
        [RareCandyMultiUsePatch.OmegaRubyTitleId]=("ORAS","OR"),[RareCandyMultiUsePatch.AlphaSapphireTitleId]=("ORAS","AS"),
        [0x00040000001B5000UL]=("USUM","US"),[0x00040000001B5100UL]=("USUM","UM"),
        [Switch.SwitchProfiles.TitleIdOf("SW")]=(Switch.SwitchProfiles.Family,"SW"),[Switch.SwitchProfiles.TitleIdOf("SH")]=(Switch.SwitchProfiles.Family,"SH"),
    };
    /// <summary>Operation types whose recorded result depends on the title inside the family (10 §3): a document with one serves one title.</summary>
    private static readonly IReadOnlyDictionary<string,IReadOnlyDictionary<string,string[]>> TitleBound=new Dictionary<string,IReadOnlyDictionary<string,string[]>>
    {
        ["XY"]=new Dictionary<string,string[]>{["patch.player-level-caps"]=["X","Y"],["patch.persistent-items"]=["X","Y"]},
        ["ORAS"]=new Dictionary<string,string[]>{["patch.rare-candy"]=["OR"]},
    };

    private static readonly Regex Key=new("^OF-[0-9]{2}$",RegexOptions.CultureInvariant);
    private static readonly Regex AddonKey=new("^[a-z0-9][a-z0-9-]{0,47}$",RegexOptions.CultureInvariant);
    private static readonly Regex FileName=new("^[A-Za-z0-9][A-Za-z0-9._-]{0,99}$",RegexOptions.CultureInvariant);

    internal OfficialCatalogManifest Manifest {get;}
    private readonly Dictionary<string,ProfileV2Document> _documents;
    private readonly ProfileOperationRegistry _registry;

    private OfficialCatalog(OfficialCatalogManifest manifest,Dictionary<string,ProfileV2Document> documents,ProfileOperationRegistry registry)
    {Manifest=manifest;_documents=documents;_registry=registry;}

    internal IReadOnlyDictionary<string,ProfileV2Document> Documents=>_documents;

    /// <summary>The running application's version, without the <c>+commit</c> suffix of the informational version.</summary>
    internal static string CurrentAppVersion
    {
        get
        {
            string? v=typeof(OfficialCatalog).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ??typeof(OfficialCatalog).Assembly.GetName().Version?.ToString();
            return v is null?"0":v.Split('+')[0];
        }
    }

    /// <summary>Deterministic identity: the first 16 bytes of SHA-256 over the namespace and the parts, as an RFC 9562 version 8 GUID.</summary>
    internal static string Id(params string[] parts)
    {
        byte[] hash=SHA256.HashData(Encoding.UTF8.GetBytes(IdNamespace+"\n"+string.Join("\n",parts)));
        byte[] b=hash[..16];b[6]=(byte)(b[6]&0x0F|0x80);b[8]=(byte)(b[8]&0x3F|0x80);
        return new Guid(b,bigEndian:true).ToString("D");
    }
    internal static string ProfileId(string key,string file)=>Id(key,"profile",file);
    internal static string OperationId(string key,string slot)=>Id(key,"operation",slot);

    // ---- loading ---------------------------------------------------------------------------------------------------

    /// <summary>Loads the manifest and its documents from one folder, read-only.</summary>
    internal static OfficialCatalog Load(string folder,string? appVersion=null,ProfileOperationRegistry? registry=null)
    {
        string manifest=Path.Combine(folder,ManifestFile);
        if(!File.Exists(manifest))throw Fail("manifest-missing","Falta "+ManifestFile+".");
        return Load(File.ReadAllBytes(manifest),name=>
        {
            string path=Path.Combine(folder,name);
            if(!File.Exists(path))return null;
            if(new FileInfo(path).Length>ProfileV2.MaxBytes)throw Fail("document-too-large","El documento "+name+" supera 4 MiB.");
            return File.ReadAllBytes(path);
        },appVersion,registry);
    }

    /// <summary>Loads a manifest and resolves each document by its file name through <paramref name="read"/> (null when absent).</summary>
    internal static OfficialCatalog Load(byte[] manifest,Func<string,byte[]?> read,string? appVersion=null,ProfileOperationRegistry? registry=null)
    {
        registry??=ProfileOperationRegistry.Default;appVersion??=CurrentAppVersion;
        var m=Parse(manifest);
        if(m.AppVersion!=appVersion)
            throw Fail("catalog-version",$"El catálogo es de la versión {m.AppVersion} y la aplicación es la {appVersion}: cada versión trae su catálogo (D-12). Sus perfiles se tratan como perfiles de usuario.");
        var documents=new Dictionary<string,ProfileV2Document>(StringComparer.Ordinal);
        Unique(m.Profiles.Select(p=>p.Key),"perfil");
        foreach(var profile in m.Profiles)
        {
            if(!Key.IsMatch(profile.Key))throw Fail("entry-invalid","Clave de perfil no válida: "+profile.Key+" (OF-xx).");
            Text(profile.Name,1,120,"nombre de "+profile.Key);
            if(profile.Families.Length==0)throw Fail("entry-invalid",profile.Key+" no declara ninguna familia.");
            Unique(profile.Families.Select(f=>f.Family),"familia de "+profile.Key);
            CheckAddons(profile);
            foreach(var family in profile.Families)
                CheckFamily(profile,family,read,documents,registry);
        }
        var catalog=new OfficialCatalog(m,documents,registry);
        // Every default selection and every add-on on its own must be a valid selection of its document.
        foreach(var profile in m.Profiles)
            foreach(var family in profile.Families)
                foreach(var entry in family.Documents)
                {
                    catalog.Resolve(profile,family,entry,null,[]);
                    foreach(var addon in profile.Addons.Where(a=>a.Families.Contains(family.Family)))
                        catalog.Resolve(profile,family,entry,null,[addon.Key]);
                }
        return catalog;
    }

    private static OfficialCatalogManifest Parse(byte[] bytes)
    {
        if(bytes.LongLength>ProfileV2.MaxBytes)throw Fail("too-large","El manifiesto supera 4 MiB.");
        ReadOnlyMemory<byte> data=bytes.AsMemory(bytes.Length>=3&&bytes[0]==0xEF&&bytes[1]==0xBB&&bytes[2]==0xBF?3:0);
        try
        {
            using var parsed=JsonDocument.Parse(data,new JsonDocumentOptions{MaxDepth=64});
            if(parsed.RootElement.ValueKind!=JsonValueKind.Object)throw Fail("json-invalid","El manifiesto no es un objeto JSON.");
            if(HistoryExtensionFile.HasDuplicates(parsed.RootElement))throw Fail("duplicate-property","El manifiesto repite una propiedad JSON.");
            var root=parsed.RootElement;
            if(!root.TryGetProperty("format",out var f)||f.ValueKind!=JsonValueKind.String||f.GetString()!=Format)throw Fail("format-unknown","No es un manifiesto de catálogo oficial.");
            if(!root.TryGetProperty("version",out var v)||v.ValueKind!=JsonValueKind.Number||!v.TryGetInt32(out int version)||version!=Version)
                throw Fail("version-unsupported","Versión de manifiesto no admitida: esta aplicación lee la versión "+Version+".");
        }
        catch(JsonException){throw Fail("json-invalid","El manifiesto no es JSON válido.");}
        OfficialCatalogManifest? m;
        try{m=JsonSerializer.Deserialize<OfficialCatalogManifest>(data.Span,ProfileV2.Options);}
        catch(Exception e)when(e is JsonException or NotSupportedException or InvalidOperationException or ArgumentException)
        {throw Fail("schema","El manifiesto no cumple el esquema: "+e.Message);}
        if(m is null)throw Fail("schema","Manifiesto vacío.");
        Text(m.CatalogVersion,1,40,"versión del catálogo");Text(m.AppVersion,1,40,"versión de la aplicación");
        return m;
    }

    private static void CheckAddons(OfficialProfileEntry profile)
    {
        Unique(profile.Addons.Select(a=>a.Key),"complemento de "+profile.Key);
        var families=profile.Families.Select(f=>f.Family).ToHashSet(StringComparer.Ordinal);
        foreach(var a in profile.Addons)
        {
            string where=profile.Key+"/"+a.Key;
            if(!AddonKey.IsMatch(a.Key))throw Fail("addon-invalid","Clave de complemento no válida: "+where+".");
            Text(a.Name,1,120,"nombre de "+where);
            if(a.Families.Length==0||a.Families.Any(f=>!families.Contains(f)))throw Fail("addon-invalid",where+" debe aplicarse a familias del perfil.");
            Unique(a.Families,"familia de "+where);Unique(a.Conflicts,"conflicto de "+where);
            foreach(string w in a.Warnings)Text(w,1,400,"aviso de "+where);
            foreach(string other in a.Conflicts)
            {
                var o=profile.Addons.FirstOrDefault(x=>x.Key==other);
                if(o is null||other==a.Key)throw Fail("addon-invalid",where+" declara un conflicto con un complemento desconocido: "+other+".");
                if(!o.Conflicts.Contains(a.Key))throw Fail("addon-invalid","El conflicto entre "+a.Key+" y "+other+" de "+profile.Key+" debe declararse en los dos sentidos.");
            }
        }
    }

    private static void CheckFamily(OfficialProfileEntry profile,OfficialFamilyEntry family,Func<string,byte[]?> read,Dictionary<string,ProfileV2Document> documents,
        ProfileOperationRegistry registry)
    {
        string where=profile.Key+"/"+family.Family;
        // A family belongs to one platform: 3ds (XY, ORAS, SM, USUM) or switch (SWSH).
        string? platform=ProfileV2.Platforms.FirstOrDefault(p=>p.Value.ContainsKey(family.Family)).Key;
        if(platform is null)throw Fail("entry-invalid","Familia desconocida: "+where+".");
        var spec=ProfileV2.Platforms[platform][family.Family];
        if(family.Status==Complete&&family.Missing.Length!=0||family.Status==Reduced&&family.Missing.Length==0||family.Status is not (Complete or Reduced))
            throw Fail("reduced-invalid",where+": «complete» no lleva piezas ausentes y «reduced» las enumera (D-07).");
        foreach(string piece in family.Missing)Text(piece,1,200,"pieza ausente de "+where);
        Unique(family.Warnings??[],"aviso de "+where);
        foreach(string warning in family.Warnings??[])Text(warning,1,400,"aviso de "+where);
        if(family.Documents.Length==0)throw Fail("entry-invalid",where+" no tiene documentos.");
        // Titles: every title of the family selects exactly one document.
        var served=family.Documents.SelectMany(d=>d.Titles).ToArray();
        if(family.Documents.Any(d=>d.Titles.Length==0)||served.Any(t=>!spec.Games.Contains(t))||served.Length!=served.Distinct().Count()||served.Length!=spec.Games.Length)
            throw Fail("titles-coverage",where+": los títulos "+string.Join(", ",spec.Games)+" deben repartirse entre sus documentos una sola vez cada uno.");
        var loaded=new List<(OfficialDocumentEntry Entry,ProfileV2Document Doc)>();
        foreach(var entry in family.Documents)
        {
            string name=entry.File;
            if(!FileName.IsMatch(name)||!name.EndsWith(ProfileV2.Extension,StringComparison.Ordinal))throw Fail("entry-invalid","Nombre de documento no válido: "+name+".");
            if(documents.ContainsKey(name))throw Fail("entry-invalid","El documento "+name+" figura dos veces en el catálogo.");
            if(!ProfileV2.IsUpperHash(entry.Sha256))throw Fail("entry-invalid","SHA-256 no válido para "+name+" (64 hexadecimales en mayúsculas).");
            byte[] bytes=read(name)??throw Fail("document-missing","Falta el documento "+name+".");
            if(bytes.LongLength>ProfileV2.MaxBytes)throw Fail("document-too-large","El documento "+name+" supera 4 MiB.");
            string sha=Convert.ToHexString(SHA256.HashData(bytes));
            if(sha!=entry.Sha256)throw Fail("document-altered","La huella de "+name+" no coincide con el manifiesto: el recurso está alterado o no es el publicado.");
            ProfileV2Document doc;
            try{doc=ProfileV2.Read(bytes,registry);}
            catch(ProfileV2Exception e){throw Fail("document-invalid","El lector estricto rechaza "+name+" ("+e.Code+"): "+e.Message);}
            if(doc.Target.Platform!=platform||doc.Target.Family!=family.Family||!doc.Target.Games.SequenceEqual(spec.Games))
                throw Fail("document-target",name+" debe declarar la familia "+family.Family+" con todos sus títulos: el título lo elige el manifiesto.");
            if(doc.Seed.Scheme!=DrSeed.Scheme||doc.Seed.Policy!=ProfileV2.PerRun)
                throw Fail("seed-policy",name+" debe usar semilla dr-seed-1 «per-run» (D-02); fijarla es una acción del usuario.");
            if(doc.Id!=ProfileId(profile.Key,name))throw Fail("profile-id","La identidad de "+name+" no es la determinista del catálogo.");
            CheckSelection(profile,family,entry,doc);
            documents.Add(name,doc);loaded.Add((entry,doc));
        }
        CheckTitlePolicy(where,family,loaded);
    }

    /// <summary>D-03 (c), with the scope of 10 §4.</summary>
    private static void CheckTitlePolicy(string where,OfficialFamilyEntry family,List<(OfficialDocumentEntry Entry,ProfileV2Document Doc)> loaded)
    {
        string Why(string why)=>where+": "+why+" (D-03).";
        switch(family.Family)
        {
            case "USUM" when loaded.Any(l=>l.Entry.Titles.Length!=1):
                throw Fail("title-policy",Why("Ultra Sol y Ultra Luna llevan un documento cada uno"));
            case "SM" when loaded.Count!=1:
                throw Fail("title-policy",Why("Sol y Luna comparten un solo documento"));
            case Switch.SwitchProfiles.Family when loaded.Count!=1:
                throw Fail("title-policy",Why("Espada y Escudo comparten un solo documento"));
        }
        if(!TitleBound.TryGetValue(family.Family,out var bound))return;
        bool any=false;
        foreach(var (entry,doc) in loaded)
            foreach(var op in doc.Operations.Where(o=>bound.ContainsKey(o.Type)))
            {
                any=true;
                if(entry.Titles.Length!=1||!bound[op.Type].Contains(entry.Titles[0]))
                    throw Fail("title-policy",Why(entry.File+" lleva "+op.Type+", que depende del título: solo admite "+string.Join(" o ",bound[op.Type])+" y un documento por título"));
            }
        if(!any&&loaded.Count!=1)throw Fail("title-policy",Why("solo se separa por título si algún documento lleva "+string.Join(" o ",bound.Keys)));
    }

    private static void CheckSelection(OfficialProfileEntry profile,OfficialFamilyEntry family,OfficialDocumentEntry entry,ProfileV2Document doc)
    {
        string name=entry.File;
        var ids=doc.Operations.ToDictionary(o=>o.Id,StringComparer.Ordinal);
        void Known(IEnumerable<string> list,string what)
        {
            foreach(string id in list)if(!ids.ContainsKey(id))throw Fail("entry-invalid",name+": "+what+" nombra una operación que el documento no contiene ("+id+").");
        }
        if(entry.Default.Length==0)throw Fail("entry-invalid",name+": la selección por defecto está vacía.");
        Unique(entry.Default,"operación por defecto de "+name);Known(entry.Default,"la selección por defecto");
        var applicable=profile.Addons.Where(a=>a.Families.Contains(family.Family)).Select(a=>a.Key).ToHashSet(StringComparer.Ordinal);
        Unique(entry.Addons.Select(a=>a.Addon),"complemento de "+name);
        foreach(var a in entry.Addons)
        {
            if(!applicable.Contains(a.Addon))throw Fail("addon-invalid",name+": el complemento "+a.Addon+" no es del perfil o no se aplica a "+family.Family+".");
            if(a.Operations.Length==0)throw Fail("addon-invalid",name+": el complemento "+a.Addon+" no tiene operaciones.");
            Unique(a.Operations,"operación de "+a.Addon+" en "+name);Known(a.Operations,"el complemento "+a.Addon);
            if(a.Operations.FirstOrDefault(entry.Default.Contains) is {} both)throw Fail("addon-invalid",name+": la operación "+both+" de "+a.Addon+" ya está en la selección por defecto.");
        }
        var variantOps=new HashSet<string>(StringComparer.Ordinal);
        foreach(var slot in entry.Variants)
        {
            Known([slot.Base],"una variante");
            // P2.4: the base is a default operation or an operation of an add-on; then every option names that add-on with others.
            string? owner=entry.Addons.FirstOrDefault(a=>a.Operations.Contains(slot.Base))?.Addon;
            if(!entry.Default.Contains(slot.Base)&&owner is null)throw Fail("variant-invalid",name+": la base "+slot.Base+" de una variante debe estar en la selección por defecto o en un complemento.");
            if(owner is not null&&slot.Options.Any(o=>!o.Addons.Contains(owner)||o.Addons.Length<2))
                throw Fail("variant-invalid",name+": las opciones de la variante de "+slot.Base+" deben nombrar "+owner+" y otro complemento.");
            if(slot.Options.Length==0)throw Fail("variant-invalid",name+": la variante de "+slot.Base+" no tiene opciones.");
            var combos=new HashSet<string>(StringComparer.Ordinal);
            foreach(var option in slot.Options)
            {
                Known([option.Operation],"una variante");
                if(option.Addons.Length==0||option.Addons.Any(k=>!applicable.Contains(k))||option.Addons.Distinct().Count()!=option.Addons.Length)
                    throw Fail("variant-invalid",name+": la opción "+option.Operation+" debe nombrar complementos aplicables, sin repetir.");
                if(!combos.Add(string.Join(",",option.Addons.Order(StringComparer.Ordinal))))
                    throw Fail("variant-invalid",name+": la combinación "+string.Join("+",option.Addons)+" de la variante de "+slot.Base+" aparece dos veces.");
                if(entry.Default.Contains(option.Operation)||entry.Addons.Any(a=>a.Operations.Contains(option.Operation)))
                    throw Fail("variant-invalid",name+": la opción "+option.Operation+" no puede estar en la selección por defecto ni ser una operación independiente.");
            }
            var members=slot.Options.Select(o=>o.Operation).Prepend(slot.Base).ToArray();
            foreach(string op in members)if(!variantOps.Add(op))throw Fail("variant-invalid",name+": la operación "+op+" figura en dos variantes.");
            for(int i=0;i<members.Length;i++)
                for(int j=i+1;j<members.Length;j++)
                    if(!ids[members[i]].Conflicts.Contains(members[j])&&!ids[members[j]].Conflicts.Contains(members[i]))
                        throw Fail("variant-not-exclusive",name+": las variantes "+members[i]+" y "+members[j]+" deben declararse incompatibles en «conflicts» (D-05).");
        }
        // Every add-on that applies to the family must do something in each of its documents.
        foreach(string key in applicable)
            if(!entry.Addons.Any(a=>a.Addon==key)&&!entry.Variants.Any(s=>s.Options.Any(o=>o.Addons.Contains(key))))
                throw Fail("addon-invalid",name+": el complemento "+key+" se aplica a "+family.Family+" pero el documento no tiene operaciones para él.");
    }

    // ---- selection -------------------------------------------------------------------------------------------------

    /// <summary>What an official profile leaves out in a game enlarged with USUM Expansion.</summary>
    internal const string ExpandedNotice="USUM Expansion (beta): añade las generaciones 8 y 9 y no instala Mega Ability Sync, el recordador de movimientos ni los intercambios que aceptan cualquier Pokémon, que no son compatibles con el mod.";
    /// <summary>What the Expansion does not admit: it stores abilities in nine bits and keeps its own code where the relearner and the trade wrapper go.</summary>
    private static readonly string[] NotInExpansion=["patch.mega-ability-sync","patch.move-relearner","trades.accept-any"];
    /// <summary>
    /// Installers whose recorded preconditions are hashes of the original texts, items and CRO, which the mod replaces. Each one checks by
    /// itself every signature and free area it needs before writing, so only the recorded hashes leave.
    /// </summary>
    private static readonly string[] SelfChecked=["patch.persistent-items","patch.nature-mints","patch.rare-candy","patch.player-level-caps"];
    /// <summary>
    /// Whether an operation adapted by <see cref="ForExpansion"/> relies on the checks of its installer instead of recorded hashes: only those
    /// four types, only for an enlarged game, and only when it declares no precondition at all. The report records the bytes it found.
    /// </summary>
    internal static bool InstallerChecks(ProfileV2Operation o)=>ProfilePortable.Unconditional(o)||
        o.Preconditions.Length==0&&SelfChecked.Contains(o.Type)&&o.Requires.Contains(GameProjectSession.ExpandedSpeciesCapability);
    /// <summary>
    /// The selection for a game enlarged with USUM Expansion. The mod keeps the trainers, encounters and statics of the game, so the measured
    /// levels and caps hold; only what the mod does not admit leaves and the generations 8 and 9 join wherever the profile draws species by
    /// generation. Operations keep their identities. The document gets its own identity and hash: saved, it is a user profile.
    /// </summary>
    internal static OfficialSelection ForExpansion(OfficialSelection s)
    {
        var gone=s.Document.Operations.Where(o=>NotInExpansion.Contains(o.Type)).Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
        string[] Kept(string[] ids)=>ids.Where(i=>!gone.Contains(i)).ToArray();
        // The wild template repeats its generations inside: it is written as the encounter editor of an enlarged game writes it.
        var renamed=new Dictionary<string,string>(StringComparer.Ordinal);var embedded=new Dictionary<string,ProfileV2Content>(s.Document.Embedded,StringComparer.Ordinal);
        foreach(string sha in s.Document.Operations.Where(o=>o.Type=="encounters.randomize").SelectMany(o=>o.Embedded).Distinct())
        {
            if(s.Document.Embedded[sha].Text is not {} text)continue;
            string wide=Regex.Replace(text,"(\r?\n *)\"g7\": (true|false),","$0$1\"g8\": $2,$1\"g9\": $2,",RegexOptions.CultureInvariant);
            if(wide==text)continue;
            string now=ProjectHistory.Hash(Encoding.UTF8.GetBytes(wide));renamed[sha]=now;embedded.Remove(sha);embedded[now]=s.Document.Embedded[sha] with{Text=wide};
        }
        ProfileV2Operation Adapt(ProfileV2Operation o)
        {
            var config=(JsonObject)o.Config.DeepClone();
            foreach(var (section,prefix) in new[]{("Options","G"),("Controls","CHK_G")})
                if(config[section] is JsonObject options&&options[prefix+"7"] is {} seven)
                    foreach(string generation in new[]{"8","9"})options[prefix+generation]=seven.DeepClone();
            if(config["TemplateSha256"]?.GetValue<string>() is {} template&&renamed.TryGetValue(template,out var changed))config["TemplateSha256"]=changed;
            return o with{Config=config,Embedded=o.Embedded.Select(e=>renamed.GetValueOrDefault(e,e)).ToArray(),
                // The hashes of static.crr follow from the CRO of each game: an enlarged one always has others. The one of the whole Shop.cro is the
                // state the tutors leave before the shops, and here they teach new moves; the shop editor checks the structure it writes.
                Preconditions=SelfChecked.Contains(o.Type)?[]:o.Preconditions.Where(p=>!p.Ref.StartsWith("RomFS/.crr/static.crr",StringComparison.Ordinal)&&!(p.Kind=="file"&&p.Ref=="RomFS/Shop.cro")).ToArray(),
                Requires=[..o.Requires,GameProjectSession.ExpandedSpeciesCapability],After=Kept(o.After),Conflicts=Kept(o.Conflicts),
                DependsOn=o.DependsOn is null?null:Kept(o.DependsOn) is {Length:>0} rest?rest:null};
        }
        var document=ProfileV2.Seal(s.Document with{Id=Id(s.Profile.Key,"usum-expansion",s.Entry.File),Embedded=embedded,Operations=s.Document.Operations.Where(o=>!gone.Contains(o.Id)).Select(Adapt).ToArray()});
        return s with{Document=document,Selection=s.Selection.Where(i=>!gone.Contains(i)).ToArray(),Warnings=[ExpandedNotice,..s.Warnings]};
    }
    /// <summary>The title of a project from its NCCH header, as the installers already read it; null when absent, ambiguous or not identified.</summary>
    internal static ulong? TitleIdOf(GameProjectSession session)
    {
        try{return RareCandyMultiUsePatch.ReadTitleId(File.ReadAllBytes(Gen6MintRuntimeDependencies.Header(session.ProjectRoot,"ncchheader.bin","HeaderNCCH0.bin","HeaderNCCH.bin")));}
        catch(Exception e)when(e is InvalidDataException or IOException or UnauthorizedAccessException){return null;}
    }

    /// <summary>Chooses for a project: its family (as <see cref="ProfileRunner"/> identifies it) and its title.</summary>
    internal OfficialSelection Select(string key,GameProjectSession session,IReadOnlyCollection<string> addons)=>
        SelectFor(key,ProfileTarget.Of(session).Family,session,addons);
    /// <summary>The same for a family already identified, adapted when the project is a USUM enlarged with the Expansion.</summary>
    internal OfficialSelection SelectFor(string key,string family,GameProjectSession session,IReadOnlyCollection<string> addons)
    {
        var s=Select(key,family,TitleIdOf(session),addons);
        return session.GameConfiguration.Limits.Expanded?ForExpansion(s):s;
    }

    internal OfficialSelection Select(string key,string family,ulong? titleId,IReadOnlyCollection<string> addons)
    {
        var profile=Manifest.Profiles.FirstOrDefault(p=>p.Key==key)??throw Fail("profile-unknown","El catálogo no tiene el perfil "+key+".");
        var fam=profile.Families.FirstOrDefault(f=>f.Family==family)??throw Fail("family-unsupported",key+" no está disponible para "+family+".");
        string? title=null;
        if(titleId is {} id)
        {
            if(!Titles.TryGetValue(id,out var known))title=null;
            else if(known.Family!=family)throw Fail("title-mismatch",$"El Title ID {id:X16} es de {known.Family}, no de {family}.");
            else title=known.Title;
        }
        OfficialDocumentEntry entry;
        if(fam.Documents.Length==1)entry=fam.Documents[0];
        else
        {
            if(title is null)throw Fail("title-unknown",key+" tiene un documento por título en "+family+" y no se pudo identificar el título del proyecto por su cabecera NCCH.");
            entry=fam.Documents.Single(d=>d.Titles.Contains(title));
        }
        return Resolve(profile,fam,entry,title,addons);
    }

    private OfficialSelection Resolve(OfficialProfileEntry profile,OfficialFamilyEntry family,OfficialDocumentEntry entry,string? title,IReadOnlyCollection<string> addons)
    {
        var chosen=addons.Distinct(StringComparer.Ordinal).ToArray();
        foreach(string k in chosen)
        {
            var a=profile.Addons.FirstOrDefault(x=>x.Key==k)??throw Fail("addon-unknown",profile.Key+" no tiene el complemento "+k+".");
            if(!a.Families.Contains(family.Family))throw Fail("addon-inapplicable","El complemento "+k+" no se aplica a "+family.Family+".");
            if(a.Conflicts.FirstOrDefault(chosen.Contains) is {} other)throw Fail("addons-conflict","Los complementos "+k+" y "+other+" son incompatibles.");
        }
        var selected=new HashSet<string>(entry.Default,StringComparer.Ordinal);
        foreach(var a in entry.Addons.Where(a=>chosen.Contains(a.Addon)))selected.UnionWith(a.Operations);
        foreach(var slot in entry.Variants)
        {
            // P2.4: a variant of an add-on operation counts only when that add-on is chosen, and only with another add-on of its options.
            string? owner=entry.Addons.FirstOrDefault(a=>a.Operations.Contains(slot.Base))?.Addon;
            if(owner is not null&&!chosen.Contains(owner))continue;
            var mine=chosen.Where(k=>slot.Options.Any(o=>o.Addons.Contains(k))).Order(StringComparer.Ordinal).ToArray();
            if(mine.Length==0||owner is not null&&mine.SequenceEqual([owner]))continue;
            var option=slot.Options.FirstOrDefault(o=>o.Addons.Order(StringComparer.Ordinal).SequenceEqual(mine))
                ??throw Fail("variant-missing","El catálogo no tiene la variante "+string.Join("+",mine)+" de "+slot.Base+" en "+entry.File+".");
            selected.Remove(slot.Base);selected.Add(option.Operation);
        }
        var doc=_documents[entry.File];
        var ordered=doc.Operations.Where(o=>selected.Contains(o.Id)).Select(o=>o.Id).ToArray();
        if(ProfileV2.SelectionProblem(doc,ordered,_registry) is {} problem)
            throw Fail("selection-invalid",entry.File+" con "+(chosen.Length==0?"la selección por defecto":string.Join("+",chosen))+": "+problem);
        var warnings=profile.Addons.Where(a=>chosen.Contains(a.Key)).SelectMany(a=>a.Warnings).ToList();
        // Order: the reduced state first, then the warnings of the default selection in this family, then those of the add-ons chosen.
        warnings.InsertRange(0,family.Warnings??[]);
        if(family.Status==Reduced)warnings.Insert(0,profile.Name+" está reducido en "+(Nds.NdsProfiles.IsFamily(family.Family)?Nds.NdsProfiles.NameOf(family.Family):family.Family)+". Falta: "+string.Join("; ",family.Missing)+".");
        return new(profile,family,entry,doc,title,chosen,ordered,warnings);
    }

    /// <summary>The catalog entry of a document, or null: a document this catalog does not list (another version, edited) is a user profile (D-12).</summary>
    internal (OfficialProfileEntry Profile,OfficialDocumentEntry Entry)? Official(ProfileV2Document document)
    {
        foreach(var p in Manifest.Profiles)
            foreach(var f in p.Families)
                foreach(var e in f.Documents)
                    if(_documents[e.File].Integrity.DocumentSha256==document.Integrity.DocumentSha256)return (p,e);
        return null;
    }

    // ---- helpers ---------------------------------------------------------------------------------------------------

    private static OfficialCatalogException Fail(string code,string message)=>new(code,message);
    private static void Text(string? text,int min,int max,string field)
    {
        if(text is null||text.Length<min||text.Length>max||string.IsNullOrWhiteSpace(text)||text.Any(char.IsControl))
            throw Fail("entry-invalid","Texto no válido: "+field+".");
    }
    private static void Unique(IEnumerable<string> values,string what)
    {
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(string v in values)if(!seen.Add(v))throw Fail("entry-invalid","Repetido: "+what+" «"+v+"».");
    }
}

/// <summary>What the application loaded of its official catalog: the catalog, or the reason it is not available (one line for the manager).</summary>
internal sealed record OfficialCatalogState(OfficialCatalog? Catalog,string? Code,string? Error)
{
    /// <summary>The catalog was made for another application version (D-12): nothing of it can run.</summary>
    internal bool OtherVersion=>Code=="catalog-version";
}

/// <summary>
/// The official catalog shipped inside the application (P2.2-D): <c>profiles/official/*</c> embedded byte for byte as read-only resources
/// (D-11) and loaded with <see cref="OfficialCatalog.Load(byte[],Func{string,byte[]},string,ProfileOperationRegistry)"/>, which checks every
/// SHA-256 and the application version. A failure never stops the application: <see cref="Load"/> returns the reason instead.
/// </summary>
internal static class OfficialCatalogResources
{
    internal const string Prefix="ThreeDS.Progressive.OfficialCatalog.";
    private static readonly Lazy<OfficialCatalogState> Shipped=new(()=>Load());

    /// <summary>The catalog of this build, loaded once.</summary>
    internal static OfficialCatalogState Current=>Shipped.Value;

    /// <summary>The names of the embedded files, without the prefix.</summary>
    internal static IReadOnlyList<string> Names=>typeof(OfficialCatalogResources).Assembly.GetManifestResourceNames()
        .Where(n=>n.StartsWith(Prefix,StringComparison.Ordinal)).Select(n=>n[Prefix.Length..]).Order(StringComparer.Ordinal).ToArray();

    /// <summary>The bytes of one embedded file, or null when the build does not carry it.</summary>
    internal static byte[]? Read(string name)
    {
        using var stream=typeof(OfficialCatalogResources).Assembly.GetManifestResourceStream(Prefix+name);
        if(stream is null)return null;
        if(stream.Length>ProfileV2.MaxBytes)throw new OfficialCatalogException("document-too-large","El recurso "+name+" supera 4 MiB.");
        using var copy=new MemoryStream((int)stream.Length);stream.CopyTo(copy);return copy.ToArray();
    }

    /// <summary>Loads the embedded catalog for <paramref name="appVersion"/> (the running version when null).</summary>
    internal static OfficialCatalogState Load(string? appVersion=null,ProfileOperationRegistry? registry=null)
    {
        try
        {
            byte[] manifest=Read(OfficialCatalog.ManifestFile)??throw new OfficialCatalogException("manifest-missing","Esta compilación no incluye el catálogo oficial.");
            return new(OfficialCatalog.Load(manifest,Read,appVersion,registry),null,null);
        }
        catch(OfficialCatalogException e){return new(null,e.Code,e.Message);}
        catch(Exception e)when(e is IOException or InvalidDataException or JsonException or ProfileV2Exception or ArgumentException or InvalidOperationException or NotSupportedException)
        {return new(null,"load-failed",e.Message);}
    }
}
