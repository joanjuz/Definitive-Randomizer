using System.IO;
using System.Security.Cryptography;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// The mints of Omega Ruby and Alpha Sapphire. Same routine, items and texts as X/Y; the game is recognised by its title, the native functions the
/// routine reaches and its DllBag.cro (with «Caramelos Raros personalizados» or without it), so the data other editors change does not matter.
/// </summary>
internal sealed partial class Gen6NatureMintService
{
    internal const string OrasActionId="oras.nature-mints.install";

    /// <summary>The bytes a free item slot has in both pairs of games, without its price: anything else is somebody's item.</summary>
    private static byte[] FreeSlot(int item)
    {
        byte[] row=new byte[36];
        if(item is 622 or 623){row[8]=0x1f;row[9]=2;row[15]=0xff;}
        else if(item is not(113 or 114 or 115 or 126))row[13]=2;
        return row;
    }

    private Gen6MintPreview PrepareOras()
    {
        var (state,report,files,snapshots,profile)=ReadOras(project);
        if(state is not (Gen6MintNativeState.Original or Gen6MintNativeState.Installed))return new(state,report,null);
        if(state==Gen6MintNativeState.Installed)return new(state,report+"\n21 mentas verificadas; los demás datos del proyecto se conservan.",null);
        if(!allowExperimental)return new(state,"Las mentas se pueden instalar.",null);
        var proposal=new EditorProposal(_owner,"Instalar 21 mentas",0,files,
            Gen6NatureMintCatalog.ExperimentalItemMap.Items.Select(m=>new BatchChange(m.ItemId,"Menta "+m.NatureId,"Naturaleza real","Sin handler",m.NatureId.ToString())),
            new Dictionary<string,string>{{"ActionId",OrasActionId},{"Profile",profile.Id},{"Semantics","RealNature"}},
            snapshots.Select(p=>(p.Key,SHA256.HashData(p.Value))));
        return new(state,"Se pueden instalar las 21 mentas. No reparte objetos ni toca partidas guardadas.\n"+
            string.Join("\n",files.Select(f=>Path.GetRelativePath(project.ProjectRoot,f.Path))),proposal);
    }

    /// <summary>What the pools of shops and field items ask for before offering the mints: installed here, and the files that say so.</summary>
    internal static Gen6MintInstallation CaptureOras(GameProjectSession project)
    {
        var (state,report,_,snapshots,profile)=ReadOras(project);
        if(state!=Gen6MintNativeState.Installed)throw new InvalidDataException(state==Gen6MintNativeState.Original?"Primero instala las mentas en Mecánicas.":report);
        var fingerprints=snapshots.Select(p=>(p.Key,Hash:SHA256.HashData(p.Value))).ToArray();
        return new(profile.TitleId,Gen6NatureMintCatalog.ExperimentalItemMap,fingerprints.ToDictionary(p=>p.Key,p=>Convert.ToHexString(p.Hash),StringComparer.OrdinalIgnoreCase),
            ()=>{foreach(var (path,hash) in fingerprints)GarcTransaction.ReadUnchanged(path,hash);});
    }

    private static (Gen6MintNativeState State,string Report,List<FileChange> Files,Dictionary<string,byte[]> Snapshots,Gen6MintNativeProfile Profile) ReadOras(GameProjectSession project)
    {
        var config=project.GameConfiguration;
        var snapshots=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        byte[] Read(string path)
        {
            path=Path.GetFullPath(path);UsumMintItemPolicy.CheckPath(project,path);
            if(!snapshots.TryGetValue(path,out byte[]? data))snapshots.Add(path,data=File.ReadAllBytes(path));
            return data;
        }
        byte[] ncch=Read(Gen6MintRuntimeDependencies.Header(project.ProjectRoot,"ncchheader.bin","HeaderNCCH0.bin","HeaderNCCH.bin"));
        ulong title=RareCandyMultiUsePatch.ReadTitleId(ncch)??0;
        var profile=OrasNatureMints.Profile(title);
        var files=new List<FileChange>();
        (Gen6MintNativeState,string,List<FileChange>,Dictionary<string,byte[]>,Gen6MintNativeProfile) Result(Gen6MintNativeState s,string text)=>(s,text,files,snapshots,profile);
        OrasNatureMints.RequireNative(Read(Gen6MintRuntimeDependencies.CodePath(project)),title);
        string bagPath=Path.Combine(config.RomFS,"DllBag.cro");byte[] bag=Read(bagPath);
        var native=Gen6NatureMintPatch.Inspect(bag,profile);
        if(native.State is not (Gen6MintNativeState.Original or Gen6MintNativeState.Installed))return Result(native.State,native.Report);
        bool installed=native.State==Gen6MintNativeState.Installed;
        var items=Gen6NatureMintCatalog.ExperimentalItemMap.Items;
        string itemPath=Path.Combine(config.RomFS,config.GetGARCReference("item").Reference);byte[] itemSource=Read(itemPath);
        byte[][] rows=new GARC.MemGARC(itemSource).Files;
        if(rows.Length!=OrasNatureMints.ItemCount||rows.Any(r=>r.Length!=36))throw new InvalidDataException("La tabla de objetos no es la de Rubí Omega y Zafiro Alfa.");
        foreach(var item in items)
        {
            // The price is the user's: it can be edited before and after.
            if(!rows[item.ItemId].AsSpan(2).SequenceEqual((installed?ItemRecord():FreeSlot(item.ItemId)).AsSpan(2)))
                throw new InvalidDataException(installed?$"La menta {item.ItemId} tiene propiedades modificadas.":$"El hueco de objeto {item.ItemId} ya está ocupado.");
            if(!installed)rows[item.ItemId]=ItemRecord();
        }
        if(!installed)files.Add(new(itemPath,itemSource,GarcTransaction.Build(itemSource,config.GetGARCReference("item"),rows)));
        for(int language=0;language<8;language++)
        {
            var reference=config.GetGARCReference("gametext").GetRelativeGARC(language);
            string path=Path.Combine(config.RomFS,reference.Reference);byte[] source=Read(path);
            byte[][] banks=new GARC.MemGARC(source).Files;
            string[] Lines(int bank)=>new TextFile(config,banks[bank],config.RemapCharacters).Lines;
            if(banks.Length<=OrasNatureMints.MessageBank)throw new InvalidDataException("Los textos del juego no son los de Rubí Omega y Zafiro Alfa.");
            string[] natures=Lines(OrasNatureMints.NatureBank);
            if(natures.Length!=26)throw new InvalidDataException("Banco de naturalezas incompatible.");
            // The names are written in the same order in both pairs: with branch, single, plural, short and description.
            for(int k=0;k<6;k++)
            {
                int bank=k==5?OrasNatureMints.MessageBank:OrasNatureMints.FirstItemBank+k;
                string[] before=Lines(bank);
                if(before.Length!=(k<5?OrasNatureMints.ItemCount:OrasNatureMints.MessageId+(installed?1:0)))throw new InvalidDataException($"El banco de textos {bank} tiene {before.Length} filas.");
                if(!installed&&k==1&&items.Where(i=>i.ItemId is not (622 or 623)).Select(i=>before[i.ItemId]).Distinct().Count()!=1)
                    throw new InvalidDataException("Uno de los huecos de objeto de las mentas ya tiene nombre.");
                string[] next=k==5?[..before.Take(OrasNatureMints.MessageId),Message(language)]:(string[])before.Clone();
                if(k<5)foreach(var item in items)next[item.ItemId]=k==4?Description(item.NatureId,language):Name(item.NatureId,natures,language,95+k);
                // Once installed, the user may have renamed them with the text editor; only the message is part of the patch.
                if(installed)continue;
                banks[bank]=UsumMintTextRows.Patch(config,banks[bank],next);
            }
            if(!installed)files.Add(new(path,source,GarcTransaction.Build(source,reference,banks,preserveRecordSize:false)));
        }
        string crrPath=Path.Combine(config.RomFS,".crr","static.crr");byte[] crr=Read(crrPath);
        string[] inventory=Directory.GetFiles(config.RomFS).Where(p=>Path.GetExtension(p).Equals(".cro",StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToArray();
        byte[] nextBag=installed?bag:Gen6NatureMintPatch.Prepare(bag,profile);
        byte[][] images=inventory.Select(p=>Path.GetFullPath(p).Equals(Path.GetFullPath(bagPath),StringComparison.OrdinalIgnoreCase)?nextBag:CroIntegrity.Rebuild(Read(p))).ToArray();
        if(!installed)
        {
            files.Add(new(bagPath,bag,nextBag));
            for(int i=0;i<images.Length;i++)
                if(!Path.GetFullPath(inventory[i]).Equals(Path.GetFullPath(bagPath),StringComparison.OrdinalIgnoreCase)&&!images[i].AsSpan().SequenceEqual(Read(inventory[i])))files.Add(new(inventory[i],Read(inventory[i]),images[i]));
            byte[] nextCrr=CroIntegrity.RebuildCrr(crr,images);
            if(!nextCrr.AsSpan().SequenceEqual(crr))files.Add(new(crrPath,crr,nextCrr));
        }
        foreach(var (path,data) in snapshots)GarcTransaction.ReadUnchanged(path,SHA256.HashData(data));
        return Result(native.State,native.Report);
    }
}
