using System.Buffers.Binary;
using System.IO;
using System.Text.Json.Nodes;
using pk3DS.Core.NDS;
using ThreeDS.Progressive;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Nds;

/// <summary>Boundless Black 2 with a synthetic ROM: species ids of its own, abilities above 255, targets with a form, static encounters found by command.</summary>
internal static class NdsBoundlessChecks
{
    private const int Rows=1100,Moves=920,Abilities=414,Items=1179,Scripts=1400,StaticFile=600;
    private static readonly NdsSpeciesSet Own=NdsSpeciesSet.Boundless;

    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        check(Own.Max==1085&&Own.All.Count()==1025&&Own.All.Select(Own.Dex).Order().SequenceEqual(Enumerable.Range(1,1025)),"Boundless_SpeciesMapIsOneToOne");
        check(!Own.Exists(650)&&!Own.Exists(709)&&!Own.Exists(0)&&!Own.Exists(1086)&&Own.Exists(710)&&Own.Dex(710)==656&&Own.Dex(1085)==1025,"Boundless_UnusedRowsAreNotSpecies");
        int Id(int dex)=>Own.All.Single(i=>Own.Dex(i)==dex);
        check(Own.GenerationOf(Id(700))==6&&Own.GenerationOf(Id(722))==7&&Own.GenerationOf(Id(810))==8&&Own.GenerationOf(Id(906))==9&&Own.Generations==9,"Boundless_GenerationsComeFromTheDexNumber");
        check(Own.IsLegendary(Id(716))&&Own.IsLegendary(Id(1007))&&Own.IsMythical(Id(1025))&&!Own.IsMythical(Id(1007))&&!Own.IsLegendary(Id(656)),"Boundless_LegendariesComeFromTheDexNumber");
        check(NdsSpeciesSet.Gen5.All.SequenceEqual(Enumerable.Range(1,649))&&NdsSpeciesSet.Gen4.All.SequenceEqual(Enumerable.Range(1,493)),"Boundless_OriginalGamesKeepTheirSpecies");
        check(Gen5Profile.All.Where(p=>p.GameCode!="IMWE").All(p=>!p.Hack&&!p.EnlargedLists&&p.AbilityHighOffset<0&&p.ExtraEvolutionMethods.Count==0&&p.GraphicsOf(649)==649*20),"Boundless_OriginalProfilesCarryNothingOfIt");

        // The compressors of the hack pad the footer of an overlay past the usual eleven bytes; the console skips what the footer says.
        byte[] plain=[..Enumerable.Range(0,4096).Select(i=>(byte)(i%64<48?i%7:i*31>>3))],packed=pk3DS.Core.CTR.BLZCoder.Compress(plain);
        int footer=packed[^5],encoded=BinaryPrimitives.ReadInt32LittleEndian(packed.AsSpan(packed.Length-8))&0xFFFFFF,extra=BinaryPrimitives.ReadInt32LittleEndian(packed.AsSpan(packed.Length-4));const int pad=16;
        byte[] padded=[..packed.AsSpan(0,packed.Length-8),..new byte[pad],..new byte[8]];
        BinaryPrimitives.WriteInt32LittleEndian(padded.AsSpan(padded.Length-8),encoded+pad|footer+pad<<24);BinaryPrimitives.WriteInt32LittleEndian(padded.AsSpan(padded.Length-4),extra-pad);
        check(pk3DS.Core.CTR.BLZCoder.Decompress(packed).AsSpan().SequenceEqual(plain)&&pk3DS.Core.CTR.BLZCoder.Decompress(padded).AsSpan().SequenceEqual(plain),"Boundless_AnOverlayWithAPaddedFooterIsRead");

        var catalog=OfficialCatalogResources.Current.Catalog!;var officials=NdsProfilesView.OfficialsOf(OfficialCatalogResources.Current,"BB2");
        check(officials.Count==10&&officials.All(s=>s.Document.Target.Family=="BB2"&&s.Warnings[0]==NdsProfiles.BoundlessNotice&&s.Selection.Count>0
            &&s.Document.Operations.All(o=>o.Config["parameters"]?["Options"]?["TypeChart"]?.GetValue<string>() is null or "Keep")&&s.Selection.All(i=>s.Document.Operations.Any(o=>o.Id==i))),"Boundless_EveryOfficialProfileIsAdaptedWithoutTheTypeChart");
        foreach(var s in officials)
        {
            var white=NdsProfiles.Select(catalog,s.Profile.Key,"W2",[]);
            check(white.Document.Id!=s.Document.Id&&white.Document.Target.Family=="W2"&&!white.Warnings.Contains(NdsProfiles.BoundlessNotice)&&ProfileV2.Read(ProfileV2.Write(s.Document)).Integrity==s.Document.Integrity,"Boundless_"+s.Profile.Key+"_IsItsOwnDocument");
            foreach(var addon in s.Profile.Addons.Where(a=>a.Families.Contains("W2")))
                check(NdsProfiles.Select(catalog,s.Profile.Key,"BB2",[addon.Key]).Selection.Count>0,"Boundless_"+s.Profile.Key+"_Accepts_"+addon.Key);
        }

        string temp=Directory.CreateTempSubdirectory("boundless").FullName;
        try
        {
            string rom=Path.Combine(temp,"b.nds"),other=Path.Combine(temp,"other.nds");
            File.WriteAllBytes(rom,Rom());File.WriteAllBytes(other,Rom(swapAnchor:true));
            string source=NdsMatrixProbe.Sha(rom);
            reject(()=>NdsProject.Open(other,false).Dispose(),"Boundless_AnotherSpeciesOrderIsRejected");
            using var project=NdsProject.Open(rom,false);
            check(project.IsRomhack&&project.Identity.Profile.GameCode=="IMWE"&&project.Species.Max==1085,"Boundless_OpensAsARomhackWithoutAsking");
            check(!project.Allows(Gen5Feature.Tutors)&&!project.Allows(Gen5Feature.Doubles)&&!project.Allows(Gen5Feature.Starters),"Boundless_CodeThatIsNotTheExpectedOneTurnsItsOptionsOff");

            string? refusal=null;try{project.PreviewTweaks(new(){Seed=1,TypeChart=NdsTypeChartMode.Inverse});}catch(NotSupportedException e){refusal=e.Message;}
            check(refusal?.Contains("ARM9",StringComparison.Ordinal)==true,"Boundless_TheTypeChartInTheArm9IsRefused");
            var shops=project.Read(NdsSection.Shops);
            check(shops.Where(c=>c.Entry==84).Select(c=>c.Value).SequenceEqual([46,47,49])&&shops.Where(c=>c.Entry==80).All(c=>c.EntryName.EndsWith("fija",StringComparison.Ordinal))&&!shops.Any(c=>c.Entry is >=32 and <80),"Boundless_AddedShopsEndAtTheirMark");
            var stocked=project.PreviewRandom("Tiendas",new(5){Shops=Gen5ItemMode.Random}).Result;var stock=Narc.Read(stocked.Files.Values.Single()).Files;
            check(stock[80].AsSpan().SequenceEqual(AddedShop([770,771],[30000,100000]))&&!stock[84].AsSpan().SequenceEqual(AddedShop([46,47,49],[0,0,0]))&&stock[84].AsSpan(6).SequenceEqual(AddedShop([46,47,49],[0,0,0]).AsSpan(6)),"Boundless_RandomShopsKeepSpecialPricesAndMarks");
            var ranked=project.PreviewRandom("Entrenadores",new(9){Trainers=Gen5SpeciesMode.ProgressiveBst}).Result;
            check(ranked.Changes.Count>0,"Boundless_AProgressiveDrawTakesLevelsPast100");

            int Value(NdsSection s,string local,int entry)=>project.Read(s).Single(c=>c.Entry==entry&&c.Local==local).Value;
            string[] slots=[..project.Read(NdsSection.Pokemon).Where(c=>c.Entry==1&&c.Kind==NdsValueKind.Ability).Select(c=>c.Local)];
            check(Value(NdsSection.Pokemon,slots[0],1)==300&&Value(NdsSection.Pokemon,slots[1],1)==34,"Boundless_AbilitiesUseTheHighByte");
            check(Value(NdsSection.Pokemon,slots[1],2)==34,"Boundless_AHighByteWithoutItsMarkDoesNotCount");
            project.Apply(project.PreviewEdits(NdsSection.Pokemon,new Dictionary<string,int>{["2:"+slots[0]]=281}));
            check(Value(NdsSection.Pokemon,slots[0],2)==281&&Value(NdsSection.Pokemon,slots[1],2)==34&&AsTheGame(project,temp)[2].SequenceEqual([281,34,0]),"Boundless_AHighAbilityIsWrittenWithItsMark");
            check(Value(NdsSection.Evolutions,"E0.Species",1)==2&&Value(NdsSection.Evolutions,"E0.Method",3)==32&&Value(NdsSection.Evolutions,"E0.Method",4)==45,"Boundless_TargetsAreReadWithoutTheirForm");
            check(project.Read(NdsSection.Pokemon).All(c=>c.Entry is <650 or >709),"Boundless_UnusedRowsAreNotEntries");

            var statics=project.Read(NdsSection.Statics);
            var species=statics.Where(c=>c.Local=="Species").ToArray();
            check(species.Select(c=>(c.Value,c.Group)).SequenceEqual([(710,"Combate"),(25,"Regalo"),(1084,"Huevo")]),"Boundless_StaticsAreFoundByTheirCommands");
            check(statics.Where(c=>c.Local.StartsWith("Level")).Select(c=>c.Value).SequenceEqual([75,60,5]),"Boundless_StaticLevels");

            NdsMatrixProbe.Randomize(project,7);
            var valid=project.Species;
            foreach(var section in new[]{NdsSection.Encounters,NdsSection.Trainers,NdsSection.Evolutions,NdsSection.Statics})
                check(project.Read(section).Where(c=>c.Kind==NdsValueKind.Species&&c.Value!=0).All(c=>valid.Exists(c.Value)),$"Boundless_{section}_NeverUsesAnUnusedRow");
            project.Apply(project.PreviewRandom("Salvajes",new(3){Wild=Gen5SpeciesMode.Random}));
            check(project.Read(NdsSection.Encounters).All(c=>c.Kind!=NdsValueKind.Species||c.Value==0||valid.Exists(c.Value))&&project.Read(NdsSection.Encounters).Any(c=>c.Kind==NdsValueKind.Species&&c.Value>649),"Boundless_LaterSpeciesTakePart");
            check(project.Read(NdsSection.Learnsets).Where(c=>c.Kind==NdsValueKind.Move).All(c=>c.Value is not (600 or 601)),"Boundless_UnusedMovesAreNeverDrawn");
            var abilities=project.Read(NdsSection.Pokemon).Where(c=>c.Kind==NdsValueKind.Ability).Select(c=>c.Value).ToArray();
            check(abilities.Any(a=>a>255)&&abilities.All(a=>a is not 310&&a<Abilities),"Boundless_LaterAbilitiesTakePartWithoutUnnamedOnes");
            check(AsTheGame(project,temp).Where((_,s)=>valid.Exists(s)).SelectMany(x=>x).ToHashSet() is var inGame&&!inGame.Contains(25)&&inGame.IsSubsetOf(abilities.Append(0)),"Boundless_TheGameReadsTheAbilitiesThatWereDrawn");
            var floor=project.PreviewRandom("Tiendas",new(5){Shops=Gen5ItemMode.Even}).Result.Changes;
            check(floor.Count>0&&floor.All(c=>c.After is not (113 or 426)),"Boundless_ItemsWithoutNameAreNeverDrawn");
            string a=Path.Combine(temp,"a.nds"),b=Path.Combine(temp,"c.nds");project.Export(a);
            JsonObject recipe=project.CaptureGlobal();
            using(var again=NdsProject.Open(rom,false)){again.ApplyGlobal(recipe,newSeeds:false);again.Export(b);}
            check(NdsMatrixProbe.Sha(a)==NdsMatrixProbe.Sha(b),"Boundless_TheRecipeRepeatsTheRom");
            check(NdsMatrixProbe.Sha(rom)==source,"Boundless_TheSourceIsNotChanged");
            Profiles(project,rom,temp,check,reject);
            int[] machines=[..Enumerable.Range(1,92),15,19,57,70,127,291,93,94,95];machines[14]=200;machines[18]=201;machines[56]=202;machines[69]=203;
            string coded=Path.Combine(temp,"arm9.nds");File.WriteAllBytes(coded,WithArm9(Rom(),machines));
            using(var code=NdsProject.Open(coded,false))
            {
                check(code.Source.MachineMoves.SequenceEqual([..machines[..92],93,94,95,15,19,57,70,127,291]),"Boundless_TheTmListIsFoundInAPackedArm9ThatRepeatsItsStart");
                var learn=code.PreviewData("Level Up",NdsSection.Learnsets,new NdsDataOptions(8){Learnsets=NdsLearnsetMode.Random,AllowHmMoves=false}).Result.Changes;
                check(learn.Count>0&&learn.Where(c=>c.Field.Contains("ovimiento",StringComparison.Ordinal)).All(c=>c.After is not (15 or 19 or 57 or 70 or 127 or 291)),"Boundless_HmMovesStayOutOfTheDraws");
            }
            // Every place that names a static changes at once, and its form goes back to 0.
            using var made=NdsRom.Open(a);var scripts=Narc.Read(made.ReadFile("a/0/5/6")).Files[StaticFile];
            int U16(int at)=>BinaryPrimitives.ReadUInt16LittleEndian(scripts.AsSpan(at));
            check(U16(2)==U16(8)&&U16(8)==U16(18)&&U16(2)!=710&&U16(4)==0,"Boundless_CryAndBattlesKeepTheSameSpecies");
            check(U16(34)!=25&&U16(36)==0&&scripts.Length==StaticScript().Length,"Boundless_TheFormOfAGiftGoesBackToZero");
        }
        finally{Directory.Delete(temp,true);}
    }

    /// <summary>A profile and two Batches; <paramref name="rom"/> is the source of the project.</summary>
    internal static void Profiles(NdsProject project,string rom,string folder,Action<bool,string> check,Action<Action,string> reject)
    {
        var d=NdsProfiles.FromRecipe(project.CaptureGlobal(),"Boundless",DateTime.UtcNow);
        check(d.Target.Family=="BB2"&&NdsProfiles.NameOf("BB2")=="Boundless Black 2","Boundless_AProfileBelongsToItsOwnFamily");
        foreach(string code in new[]{"IRDO","IRBO"})reject(()=>NdsProfiles.ToRecipe(d,code,1),"Boundless_AProfileOfItIsRefusedIn_"+code);
        var foreign=d with{Target=d.Target with{Family="W2",Games=["W2"]}};
        reject(()=>NdsProfiles.ToRecipe(foreign,"IMWE",1),"Boundless_AProfileOfWhite2IsRefusedInIt");
        string one=Directory.CreateDirectory(Path.Combine(folder,"one")).FullName,two=Directory.CreateDirectory(Path.Combine(folder,"two")).FullName;
        var x=NdsProfiles.Batch(project,d,42,2,one,"lote");var y=NdsProfiles.Batch(project,d,42,2,two,"lote");
        check(x.Count==2&&NdsMatrixProbe.Sha(x[0])!=NdsMatrixProbe.Sha(x[1])&&x.Select(NdsMatrixProbe.Sha).SequenceEqual(y.Select(NdsMatrixProbe.Sha)),"Boundless_TheSameMasterRepeatsTheBatch");
        using var again=NdsProject.Open(x[1],false);
        check(again.Read(NdsSection.Encounters).Where(c=>c.Kind==NdsValueKind.Species&&c.Value!=0).All(c=>again.Species.Exists(c.Value)),"Boundless_ARomOfTheBatchOpensAndIsValid");
    }

    /// <summary>Abilities of every row as the code of the romhack reads them: the high byte counts with the mark 42 32 01 at 0x39.</summary>
    private static int[][] AsTheGame(NdsProject project,string folder)
    {
        string path=Path.Combine(folder,Guid.NewGuid().ToString("N")+".nds");project.Export(path);using var made=NdsRom.Open(path);
        return [..Narc.Read(made.ReadFile("a/0/1/6")).Files.Select(p=>p.Length<0x3C?[]:Enumerable.Range(0,3).Select(i=>p[24+i]|(p[0x39]==0x42&&p[0x3A]==0x32&&p[0x3B]==1?p[0x35+i]<<8:0)).ToArray())];
    }

    /// <summary>An ARM9 packed with a padded footer that repeats the start of the TM list before something that is not one.</summary>
    private static byte[] WithArm9(byte[] rom,int[] machines)
    {
        var code=Enumerable.Range(0,0x20000).Select(i=>(byte)(i%64<48?i%7:i*31>>3)).ToArray();
        U16([0x0387,0x0388,..machines]).CopyTo(code,0x18000);U16([0x0387,0x0388,..Enumerable.Range(905,101)]).CopyTo(code,0x1C000);
        byte[] packed=pk3DS.Core.CTR.BLZCoder.Compress(code);int footer=packed[^5],encoded=BinaryPrimitives.ReadInt32LittleEndian(packed.AsSpan(packed.Length-8))&0xFFFFFF,extra=BinaryPrimitives.ReadInt32LittleEndian(packed.AsSpan(packed.Length-4));
        // The whole file is encoded here, so the check of the stored size holds; seventeen bytes of footer in all.
        int pad=17-footer;byte[] stored=[..packed.AsSpan(0,packed.Length-8),..new byte[pad],..new byte[8]];
        BinaryPrimitives.WriteInt32LittleEndian(stored.AsSpan(stored.Length-8),encoded+pad|17<<24);BinaryPrimitives.WriteInt32LittleEndian(stored.AsSpan(stored.Length-4),extra-pad);
        int at=rom.Length-0x10000;byte[] made=[..rom.AsSpan(0,at),..stored,..Enumerable.Repeat((byte)0xFF,0x10000)];
        BinaryPrimitives.WriteInt32LittleEndian(made.AsSpan(0x20),at);BinaryPrimitives.WriteInt32LittleEndian(made.AsSpan(0x2C),stored.Length);BinaryPrimitives.WriteInt32LittleEndian(made.AsSpan(0x80),at+stored.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(made.AsSpan(0x15E),NdsRom.Crc16(made.AsSpan(0,0x15E)));return made;
    }

    private static byte[] U16(params int[] v)=>v.SelectMany(x=>BitConverter.GetBytes((ushort)x)).ToArray();
    // Cry and two battles with the same species; a gift with form 7; an egg; then a battle command with an unused row, which is not one.
    private static byte[] StaticScript()=>U16(0xAB,710,0, 0x174,710,75,1,0x177, 0x174,710,60,1,0x28, 0,0,0x10C,0x8010,25,7,5, 0x10F,0x8010,1084,0, 0x174,700,50,1,0x177,2);

    private static byte[] AddedShop(int[] items,int[] prices){var list=U16([..items,0xFFFF]).ToList();if(list.Count%4!=0)list.AddRange([0,0]);return [..list,..prices.SelectMany(BitConverter.GetBytes)];}

    private static byte[] Rom(bool swapAnchor=false)
    {
        static byte[] Narc(IEnumerable<byte[]> files)=>NdsGen5RandomizerChecks.BuildNarc(files.ToArray());
        static byte[] Text(IEnumerable<string> lines)=>NdsGen5RandomizerChecks.Gen5Message(lines.ToArray());
        var profile=Gen5Profile.All.Single(p=>p.GameCode=="IMWE");
        var names=Enumerable.Range(0,1086).Select(i=>i==0?"-----":"Especie"+i).ToArray();
        foreach(var (id,name) in profile.SpeciesAnchors)names[id]=name;
        if(swapAnchor)(names[710],names[711])=(names[711],names[710]);
        var text=Enumerable.Range(0,490).Select(_=>Array.Empty<byte>()).ToArray();
        text[90]=Text(names);text[382]=Text(["","Ana","Beto"]);text[383]=Text(["Clase"]);text[398]=Text(Enumerable.Range(0,18).Select(i=>"Tipo"+i));
        text[64]=Text(Enumerable.Range(0,Items).Select(i=>i is 113 or 426?"???":"Objeto"+i));text[403]=Text(Enumerable.Range(0,Moves).Select(i=>i is 600 or 601?"-----":"Mov"+i));
        text[374]=Text(Enumerable.Range(0,Abilities).Select(i=>i==310?"--":"Hab"+i));
        int size=NdsRomRecord(profile);
        var stats=Enumerable.Range(0,Rows).Select(s=>
        {
            var p=new byte[size];for(int i=0;i<6;i++)p[i]=(byte)Math.Clamp(s/6+i*7,10,255);p[6]=11;p[7]=3;p[8]=45;p[24]=65;p[25]=34;
            if(s==1){p[24]=300-256;p[0x35]=1;p[0x39]=0x42;p[0x3A]=0x32;p[0x3B]=1;}
            if(s==2){p[24]=90;p[0x36]=1;}
            if(s==709)p[6]=p[7]=231;
            return p;
        });
        byte[] evolution(int method,int parameter,int target)=>[..U16(method,parameter,target),..new byte[36]];
        byte[] header(int flags,int count){var h=new byte[20];h[0]=(byte)flags;h[3]=(byte)count;return h;}
        var wild=new byte[232];wild[0]=20;for(int i=0;i<12;i++){U16(504+i).CopyTo(wild,8+i*4);wild[10+i*4]=3;wild[11+i*4]=4;}
        var scripts=Enumerable.Range(0,Scripts).Select(i=>i==StaticFile?StaticScript():new byte[]{0x13,0xFD});
        var files=new Dictionary<string,byte[]>();
        void Put(string key,IEnumerable<byte[]> content)=>files[profile.Files[key].Path]=Narc(content);
        foreach(string key in profile.Files.Keys)Put(key,[]);
        Put(Gen5Profile.TextStrings,text);Put(Gen5Profile.PokemonStats,stats);Put(Gen5Profile.Scripts,scripts);
        Put(Gen5Profile.Learnsets,Enumerable.Range(0,Rows).Select(_=>U16(33,1,45,3,0xFFFF,0xFFFF)));
        Put(Gen5Profile.Evolutions,Enumerable.Range(0,Rows).Select(s=>s switch{1=>evolution(4,16,2|2<<11),3=>evolution(32,20,5),4=>evolution(45,4128,6),709=>evolution(231,9,60000),_=>new byte[42]}));
        Put(Gen5Profile.Moves,Enumerable.Range(0,Moves).Select(m=>{var d=new byte[36];d[0]=(byte)(m%18);d[2]=(byte)(m%3);d[3]=(byte)(m%5==0?0:40);d[4]=100;d[5]=(byte)(m is 600 or 601?0:20);return d;}));
        Put(Gen5Profile.EggMoves,Enumerable.Range(0,Rows).Select(s=>s==1?U16(2,33,45):U16(0)));
        Put(Gen5Profile.Trades,[NdsGen5RandomizerChecks.Trade(108,4,0x4C,0x5C,25,100,1)]);
        // One more team than trainers, as in the romhack.
        Put(Gen5Profile.TrainerData,[new byte[20],header(0,1),header(0,1)]);
        Put(Gen5Profile.TrainerPokemon,[[],[..U16(0,12,710,0)],[..U16(0,103,20,0)],[..U16(0,15,21,0)]]);
        Put(Gen5Profile.TrainerTextBoxes,[new byte[8]]);Put(Gen5Profile.WildPokemon,[wild]);
        Put(Gen5Profile.ShopItems,Enumerable.Range(0,85).Select(i=>i<32?U16([..Enumerable.Range(0,profile.ShopItemSizes[i]).Select(k=>4+k)]):i switch{80=>AddedShop([770,771],[30000,100000]),84=>AddedShop([46,47,49],[0,0,0]),>80=>AddedShop([4,17],[0,0]),_=>[]}));
        return NdsGen5RandomizerChecks.BuildRom(files,"IMWE");
    }

    // White 2 keeps 76 bytes per species.
    private static int NdsRomRecord(Gen5Profile profile)=>profile.Sequel?76:60;
}
