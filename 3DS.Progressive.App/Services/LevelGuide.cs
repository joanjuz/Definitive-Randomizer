using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using pk3DS.Core.Modding.Research;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Services.ProgressiveLegacy;
using Stage=ThreeDS.Progressive.Services.ProgressiveLegacy.SMTE.USUMTrainerStoryStage;

namespace ThreeDS.Progressive.Services;

/// <summary>A trainer as the guide reads it from the project: name, class and team levels in slot order.</summary>
internal sealed record LevelGuideTrainer(int Id,string Name,string Class,int[] Levels);

/// <summary>
/// Who asked for the guide: the profile applied (name, official catalog version, master seed) or a manual export. <see cref="Addons"/>: the
/// names of the official add-ons chosen (P2.2-J), shown beside the profile; null for a user profile.
/// </summary>
internal sealed record LevelGuideHeader(string Origin,string? Profile=null,string? Catalog=null,string? Master=null)
{
    internal IReadOnlyList<string>? Addons {get;init;}
    /// <summary>A profile-based Batch (P2.4): the seed of this ROM, <c>S_i</c>, beside the batch master; null outside a Batch.</summary>
    internal string? RomSeed {get;init;}
    /// <summary>The header of an official selection: its add-ons by name, or «ninguno».</summary>
    internal static LevelGuideHeader ForOfficial(string origin,OfficialSelection s,string catalog,string? master)=>
        new(origin,s.Document.Name,catalog,master){Addons=s.Addons.Select(k=>s.Profile.Addons.FirstOrDefault(a=>a.Key==k)?.Name??k).ToArray()};
    internal static LevelGuideHeader Manual=>new("Exportación manual");
}

/// <summary>Player Level Caps as they are in the game: one line per cap, or why there are none.</summary>
internal sealed record LevelGuideCaps(bool Installed,IReadOnlyList<string> Lines);

/// <summary>Everything the guide reads from a project. Each reader may be null when that part cannot be read; the guide says so.</summary>
internal sealed record LevelGuideSource(string Family,string? Title,IReadOnlyDictionary<int,LevelGuideTrainer>? Trainers,string? TrainerProblem,
    IReadOnlyDictionary<int,int>? Statics,string? StaticProblem,LevelGuideCaps Caps);

/// <summary>
/// «Guía de niveles» (P2.2-G): the levels a player needs to plan a run (Nuzlocke, caps), read from the project as it is now. Milestones,
/// important trainers and bosses, Totems and the installed Player Level Caps, in story order where the game's chronology gives one.
/// Read-only: it writes a text file outside RomFS/ExeFS and never touches the game, the history, the seeds or Profile V2. It names
/// battles and trainers only: no species, moves or items.
/// </summary>
internal static class LevelGuide
{
    internal const string FileName="level-caps.txt";
    /// <summary>Where the profile manager keeps the guide: the project root, beside RomFS and ExeFS, never inside them.</summary>
    internal static string ProjectPath(string projectRoot)=>Path.Combine(Path.GetFullPath(projectRoot),FileName);
    /// <summary>Batch: <c>&lt;rom without extension&gt;_level-caps.txt</c> beside each ROM.</summary>
    internal static string BatchPath(string romFile)=>Path.Combine(Path.GetDirectoryName(Path.GetFullPath(romFile))!,Path.GetFileNameWithoutExtension(romFile)+"_"+FileName);

    // ---- story models -----------------------------------------------------------------------------------------------------

    /// <summary>One window of a game's chronology: it ends at its milestone trainers and/or its milestone statics (Totems).</summary>
    internal sealed record StoryStage(string Name,int[] Trainers,int[] Statics);
    internal sealed record StoryTotem(int Entry,string Name,int Stage,string? Title=null);
    internal sealed record StoryModel(string Family,string Source,IReadOnlyList<StoryStage> Stages,IReadOnlyDictionary<int,(int Stage,int Order,bool Walkthrough)> Points,
        IReadOnlySet<int> Important,IReadOnlySet<int> Boss,IReadOnlyList<StoryTotem> Totems,string TotemNote,StoryTotem? Ceiling,IReadOnlyList<StoryTotem> PostgameTotems);

    private static readonly (ulong Id,string Title)[] SunMoon=[(0x0004000000164800UL,"S"),(0x0004000000175E00UL,"M")];
    internal static string TitleName(string family,string? title)=>title switch
    {
        "X"=>"Pokémon X","Y"=>"Pokémon Y","OR"=>"Pokémon Rubí Omega","AS"=>"Pokémon Zafiro Alfa","S"=>"Pokémon Sol","M"=>"Pokémon Luna",
        "US"=>"Pokémon Ultra Sol","UM"=>"Pokémon Ultra Luna",_=>"Pokémon "+ShareableProfile.GameTitle(family)+" (edición no identificada)",
    };

    private static StoryModel FromProfile(string family,string key,int[] important,int[] boss,IReadOnlyList<StoryTotem> totems,string totemNote)
    {
        var p=TrainerStoryProfile.Load(key)??throw new InvalidDataException("Falta la cronología "+key+".");
        return new(family,"cronología "+key+" (TrainerStoryProfile v"+p.Version+")",p.Stages.Select(s=>new StoryStage(s.Name,s.Milestones.ToArray(),[])).ToArray(),
            p.Points.ToDictionary(x=>x.Key,x=>(x.Value.Stage,x.Value.Order,x.Value.FromWalkthrough)),important.ToHashSet(),boss.ToHashSet(),totems,totemNote,null,[]);
    }

    // Sun/Moon Totems, file 1 of encounterstatic, in the order of the trials. The SM chronology does not place them among the trainers.
    private static readonly StoryTotem[] SunMoonTotems=
    [
        new(4,"Prueba de Liam",-1,"S"),new(9,"Prueba de Liam",-1,"M"),new(14,"Prueba de Nereida",-1),new(19,"Prueba de Kiawe",-1),
        new(24,"Prueba de Lulú",-1),new(33,"Prueba de Chris",-1),new(39,"Prueba de Zarala",-1),new(45,"Prueba del Gran Cañón de Poni",-1),
    ];

    // USUM: the audited table of the trainer engine (USUMTrainerStoryPoints and its milestones), window by window.
    private static readonly (Stage Stage,string Name)[] UsumStages=
    [
        (Stage.StartToFirstTotem,"Prueba de Liam"),(Stage.FirstTotemToHala,"Kahuna Kaudan"),(Stage.HalaToAraquanid,"Prueba de Nereida"),
        (Stage.AraquanidToMarowak,"Prueba de Kiawe"),(Stage.MarowakToLurantis,"Prueba de Lulú"),(Stage.LurantisToOlivia,"Kahuna Mayla"),
        (Stage.OliviaToTogedemaru,"Prueba de Chris"),(Stage.TogedemaruToMimikyu,"Prueba de Zarala"),(Stage.MimikyuToNanu,"Kahuna Denio"),
        (Stage.NanuToKommoo,"Prueba del Gran Cañón de Poni"),(Stage.KommooToUltraNecrozma,"Ultra Necrozma"),(Stage.UltraNecrozmaToRibombee,"Prueba de Mina"),
        (Stage.RibombeeToHapu,"Kahuna Hela"),(Stage.HapuToLeague,"Alto Mando"),(Stage.League,"Campeonato"),
    ];

    private static StoryModel Usum()
    {
        var stages=UsumStages.Select(s=>new StoryStage(s.Name,SMTE.USUMRegularScalingMilestoneTrainerIDs.GetValueOrDefault(s.Stage)??[],
            SMTE.USUMRegularScalingMilestoneStaticEntryIDs.GetValueOrDefault(s.Stage)??[])).ToArray();
        var totems=new List<StoryTotem>();StoryTotem? ceiling=null;
        foreach(var (stage,name) in UsumStages)
            foreach(int entry in SMTE.USUMRegularScalingMilestoneStaticEntryIDs.GetValueOrDefault(stage)??[])
            {
                var totem=new StoryTotem(entry,name,(int)stage,entry switch{4=>"US",9=>"UM",_=>null});
                if(stage==Stage.KommooToUltraNecrozma)ceiling=totem;else totems.Add(totem);
            }
        return new("USUM","tabla auditada de historia USUM (USUMAccessStoryPoints)",stages,
            SMTE.USUMAccessStoryPoints.ToDictionary(x=>x.Key,x=>((int)x.Value.Stage,x.Value.Order,true)),
            SMTE.UPRZXImportantTrainers_USUM.ToHashSet(),SMTE.UPRZXBossTrainers_USUM.ToHashSet(),totems,
            "En el orden de la historia (ventanas de la tabla USUM).",ceiling,[new(229,"Tótem del postgame",(int)Stage.Postgame,"US"),new(231,"Tótem del postgame",(int)Stage.Postgame,"UM")]);
    }

    internal static StoryModel Model(string family)=>family switch
    {
        "XY"=>FromProfile("XY","XY.v3",RSTE.UPRZXImportantTrainers_XY,RSTE.UPRZXBossTrainers_XY,[],"X e Y no tienen tótems."),
        "ORAS"=>FromProfile("ORAS","ORAS.v2",RSTE.UPRZXImportantTrainers_ORAS,RSTE.UPRZXBossTrainers_ORAS,[],"Rubí Omega y Zafiro Alfa no tienen tótems."),
        "SM"=>FromProfile("SM","SM.v2",SMTE.UPRZXImportantTrainers_SM,SMTE.UPRZXBossTrainers_SM,SunMoonTotems,
            "Orden de las pruebas según la tabla de encuentros estáticos: la cronología de Sol y Luna no sitúa a los tótems entre los entrenadores."),
        "USUM"=>Usum(),
        _=>throw new NotSupportedException("La guía de niveles solo admite X/Y, Rubí Omega/Zafiro Alfa, Sol/Luna y Ultra Sol/Ultra Luna."),
    };

    // ---- composition (pure) -------------------------------------------------------------------------------------------------

    private static string Ace(int[] levels)=>levels.Length==0?"sin equipo":$"as Nv. {levels[^1]}";
    private static string TrainerLabel(LevelGuideTrainer t)=>t.Class.Length>0&&!string.Equals(t.Class,t.Name,StringComparison.OrdinalIgnoreCase)?$"{t.Name} ({t.Class})":t.Name;

    /// <summary>The guide's text. Pure: everything comes from <paramref name="source"/>; nothing is read or written.</summary>
    internal static string Compose(LevelGuideSource source,LevelGuideHeader header,DateTime now,string appVersion)
    {
        var model=Model(source.Family);
        var text=new StringBuilder();
        text.AppendLine("GUÍA DE NIVELES · DEFINITIVE RANDOMIZER");
        text.AppendLine("Juego: "+TitleName(source.Family,source.Title)+" · familia "+ShareableProfile.GameTitle(source.Family));
        text.AppendLine("Generada desde: "+header.Origin);
        text.AppendLine("Perfil: "+(header.Profile is null?"no indicado":header.Profile+(header.Catalog is null?" · perfil de usuario":" · catálogo oficial "+header.Catalog)));
        if(header.Addons is {} addons)text.AppendLine("Complementos: "+(addons.Count==0?"ninguno":string.Join(", ",addons)));
        text.AppendLine("Semilla maestra: "+(header.Master??(header.Profile is null?"no consta (la guía se generó a mano)":"no aplica: el perfil no usa semilla maestra")));
        if(header.RomSeed is {Length:>0} romSeed)text.AppendLine("Semilla de esta ROM: "+romSeed);
        text.AppendLine($"Generado: {now:dd/MM/yyyy HH:mm} · aplicación {appVersion}");
        text.AppendLine("Niveles leídos del proyecto tal como está ahora. Solo niveles y nombres de combate: sin especies, movimientos ni objetos.");
        text.AppendLine("As: nivel del último Pokémon del equipo. Máx.: nivel más alto del equipo. [#n]: número del entrenador en el juego.");
        text.AppendLine("Orden de historia: "+model.Source+".");

        void Part(string title,Action<StringBuilder> body)
        {
            text.AppendLine().AppendLine(new string('=',72)).AppendLine(title.ToUpperInvariant()).AppendLine(new string('=',72));
            var part=new StringBuilder();
            try{body(part);text.Append(part);}
            catch(Exception ex) when(ex is not OutOfMemoryException){text.AppendLine("No disponible en este proyecto: "+ex.Message);}
        }
        IReadOnlyDictionary<int,LevelGuideTrainer> Trainers()=>source.Trainers??throw new InvalidDataException(source.TrainerProblem??"no se pudieron leer los entrenadores.");

        var milestones=model.Stages.SelectMany(s=>s.Trainers).ToHashSet();
        Part("1. Hitos (líderes, kahunas, Alto Mando y campeón)",part=>
        {
            var trainers=Trainers();int n=0;
            foreach(var stage in model.Stages)
            {
                if(stage.Trainers.Length==0)continue;
                part.AppendLine($"{++n,2}. {stage.Name}");
                foreach(int id in stage.Trainers)
                    part.AppendLine(trainers.TryGetValue(id,out var t)&&t.Levels.Length>0
                        ?$"      {TrainerLabel(t)} [#{id}] · {Ace(t.Levels)} · máx. Nv. {t.Levels.Max()}"
                        :$"      [#{id}] sin equipo en este proyecto");
            }
            if(model.Family=="USUM")part.AppendLine("Las pruebas con tótem y Ultra Necrozma, que la tabla USUM también usa como hitos, están en la parte 3.");
        });

        Part("2. Entrenadores importantes y jefes",part=>
        {
            var trainers=Trainers();
            var rows=model.Important.Concat(model.Boss).Distinct().Where(id=>!milestones.Contains(id)&&trainers.TryGetValue(id,out var t)&&t.Levels.Length>0)
                .Select(id=>(Trainer:trainers[id],Kind:model.Boss.Contains(id)?"Jefe":"Importante",Point:model.Points.TryGetValue(id,out var p)?p:((int Stage,int Order,bool Walkthrough)?)null)).ToArray();
            if(rows.Length==0){part.AppendLine("Este proyecto no tiene entrenadores importantes ni jefes con equipo.");return;}
            if(rows.Any(r=>r.Point is {Walkthrough:false}))
                part.AppendLine("≈: la cronología sitúa a este entrenador por su nivel original, no por el recorrido de la historia; su lugar es aproximado.");
            void Lines(IEnumerable<(LevelGuideTrainer Trainer,string Kind,(int Stage,int Order,bool Walkthrough)? Point)> group)
            {
                // Variants of one battle (by starter, by version) share place, name and class: one line.
                foreach(var same in group.GroupBy(r=>(Order:r.Point?.Order??r.Trainer.Id,r.Trainer.Name,r.Trainer.Class,r.Kind)).OrderBy(g=>g.Key.Order).ThenBy(g=>g.Min(r=>r.Trainer.Id)))
                {
                    var items=same.OrderBy(r=>r.Trainer.Id).ToArray();
                    var aces=items.Select(r=>r.Trainer.Levels[^1]).Distinct().Order().ToArray();
                    int max=items.Max(r=>r.Trainer.Levels.Max());
                    string ids=string.Join(" ",items.Select(r=>"#"+r.Trainer.Id));
                    string ace=aces.Length==1?$"as Nv. {aces[0]}":$"as Nv. {aces[0]}–{aces[^1]} según variante";
                    string mark=items.Any(r=>r.Point is {Walkthrough:false})?"≈ ":"";
                    part.AppendLine($"      {mark}{same.Key.Kind}: {TrainerLabel(items[0].Trainer)} [{ids}] · {ace}"+(max>aces[^1]?$" · máx. Nv. {max}":""));
                }
            }
            for(int s=0;s<model.Stages.Count;s++)
            {
                var inStage=rows.Where(r=>r.Point?.Stage==s).ToArray();
                if(inStage.Length==0)continue;
                part.AppendLine("Antes de: "+model.Stages[s].Name);Lines(inStage);
            }
            var after=rows.Where(r=>r.Point is {} p&&p.Stage>=model.Stages.Count).ToArray();
            if(after.Length>0){part.AppendLine("Después del campeón (postgame)");Lines(after);}
            var loose=rows.Where(r=>r.Point is null).ToArray();
            if(loose.Length>0)
            {
                part.AppendLine("Sin lugar en la cronología: la cronología de este juego no los sitúa; van por número, sin orden de historia.");
                Lines(loose.Select(r=>r with {Point=null}));
            }
        });

        Part("3. Tótems",part=>
        {
            if(model.Totems.Count==0&&model.Ceiling is null){part.AppendLine(model.TotemNote);return;}
            var statics=source.Statics??throw new InvalidDataException(source.StaticProblem??"no se pudieron leer los encuentros estáticos.");
            bool Here(StoryTotem t)=>t.Title is null||source.Title is null||t.Title==source.Title;
            string Version(StoryTotem t)=>t.Title is null||source.Title is not null?"":" · "+TitleName(model.Family,t.Title).Replace("Pokémon ","",StringComparison.Ordinal);
            string Line(StoryTotem t)=>statics.TryGetValue(t.Entry,out int level)?$"      {t.Name}{Version(t)} [estático {t.Entry}] · Nv. {level}":$"      {t.Name}{Version(t)} [estático {t.Entry}] · no está en este proyecto";
            part.AppendLine(model.TotemNote);
            foreach(var t in model.Totems.Where(Here))part.AppendLine(Line(t));
            if(model.Ceiling is {} top)
            {
                part.AppendLine("Combate de techo (fuera de la escala de tótems):");
                part.AppendLine(Line(top));
            }
            var post=model.PostgameTotems.Where(Here).ToArray();
            if(post.Length>0){part.AppendLine("Después del campeón (postgame):");foreach(var t in post)part.AppendLine(Line(t));}
        });

        Part("4. Topes de nivel del jugador (Player Level Caps)",part=>{foreach(string line in source.Caps.Lines)part.AppendLine(line);});
        return text.ToString();
    }

    // ---- reading the project ------------------------------------------------------------------------------------------------

    internal static string AppVersion()
    {
        string v=typeof(LevelGuide).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ??typeof(LevelGuide).Assembly.GetName().Version?.ToString(3)??"?";
        int plus=v.IndexOf('+');return plus>0?v[..plus]:v;
    }

    internal static string Family(GameProjectSession project)
    {
        var c=project.GameConfiguration;
        return c.XY?"XY":c.ORAS?"ORAS":c.SM?"SM":c.USUM?"USUM":throw new NotSupportedException("La guía de niveles solo admite juegos de 3DS de sexta y séptima generación.");
    }

    internal static string? Title(GameProjectSession project,string family)
    {
        ulong? id=OfficialCatalog.TitleIdOf(project);
        if(id is null)return null;
        if(OfficialCatalog.Titles.TryGetValue(id.Value,out var known))return known.Family==family?known.Title:null;
        foreach(var (sm,title) in SunMoon)if(sm==id&&family=="SM")return title;
        return null;
    }

    /// <summary>Reads what the guide needs from the saved project. Never writes; each part that cannot be read is reported, not thrown.</summary>
    internal static LevelGuideSource Read(GameProjectSession project)
    {
        string family=Family(project);var model=Model(family);
        IReadOnlyDictionary<int,LevelGuideTrainer>? trainers=null;string? trainerProblem=null;
        try{trainers=new GameTrainerService(project).Teams(model.Stages.SelectMany(s=>s.Trainers).Concat(model.Important).Concat(model.Boss));}
        catch(Exception ex) when(ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException or UnauthorizedAccessException or KeyNotFoundException)
        {trainerProblem=ex.Message;}
        IReadOnlyDictionary<int,int>? statics=null;string? staticProblem=null;
        var entries=model.Totems.Concat(model.PostgameTotems).Concat(model.Ceiling is null?[]:[model.Ceiling]).Select(t=>t.Entry).Distinct().ToArray();
        if(entries.Length>0)
        {
            try
            {
                var service=new GameStaticEncounterService(project);var levels=new Dictionary<int,int>();
                foreach(int entry in entries)
                {
                    int record;try{record=service.RecordId(1,entry);}catch(InvalidOperationException){continue;}
                    var level=service.Read(record).SelectMany(g=>g.Fields).FirstOrDefault(f=>f.Key=="Level");
                    if(level is not null)levels[entry]=level.Value;
                }
                statics=levels;
            }
            catch(Exception ex) when(ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException or UnauthorizedAccessException or KeyNotFoundException)
            {staticProblem=ex.Message;}
        }
        return new(family,Title(project,family),trainers,trainerProblem,statics,staticProblem,Caps(project,family));
    }

    /// <summary>Player Level Caps as installed in the saved files, with the readers the patches already have. Never throws.</summary>
    internal static LevelGuideCaps Caps(GameProjectSession project,string family)
    {
        try
        {
            switch(family)
            {
                case "XY":
                {
                    var config=project.GameConfiguration;
                    byte[] code=File.ReadAllBytes(Gen6MintRuntimeDependencies.CodePath(project));
                    byte[] exheader=File.ReadAllBytes(Gen6MintRuntimeDependencies.Header(project.ProjectRoot,"exheader.bin","DecryptedExHeader.bin","ExHeader.bin"));
                    string cro=Path.Combine(config.RomFS,"DllBattle.cro");
                    if(!File.Exists(cro))return new(false,[NoCaps+" (falta DllBattle.cro)"]);
                    var state=Gen6XYPlayerCapsPatch.Inspect(code,File.ReadAllBytes(cro),exheader,out int[]? caps);
                    return XyCaps(state,caps);
                }
                case "ORAS":
                {
                    var read=new GameXYPlayerCapsService(project).Inspect();return XyCaps(read.State,read.Caps,true);
                }
                case "SM" or "USUM":
                {
                    var streams=new List<FileStream>();
                    try
                    {
                        string title=OfficialCatalog.TitleIdOf(project)?.ToString("X16")??"";
                        return UsumCaps(DefinitivePlayerLevelCaps.Build(project.GameConfiguration,title,streams));
                    }
                    finally{foreach(var s in streams)s.Dispose();}
                }
                default:
                    return new(false,["Player Level Caps no está disponible para "+ShareableProfile.GameTitle(family)+" en esta aplicación: no hay topes instalados."]);
            }
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {return new(false,["No se pudo leer Player Level Caps: "+ex.Message]);}
    }

    private const string NoCaps="No hay topes de nivel del jugador instalados en este proyecto.";

    /// <summary>X/Y: the caps table read by the patch's own inspector (one cap per badge count).</summary>
    internal static LevelGuideCaps XyCaps(Gen6XYPlayerCapsPatch.State state,int[]? caps,bool oras=false)
    {
        var points=GameXYPlayerCapsService.PointsOf(oras);
        if(state==Gen6XYPlayerCapsPatch.State.Partial)return new(false,["Player Level Caps está instalado a medias: los topes no se pueden leer. Deshazlo desde el historial."]);
        if(state==Gen6XYPlayerCapsPatch.State.Original||caps is null)return new(false,[NoCaps]);
        var lines=new List<string>{"Instalado ("+(oras?"OR/AS":"X/Y")+"). El tope depende de las medallas y se aplica a la experiencia y al Caramelo Raro."};
        for(int i=0;i<caps.Length&&i<points.Length;i++)
            lines.Add($"  {(i<8?$"{i} medalla{(i==1?"":"s")}":i==8?"8 medallas":"Alto Mando vencido"),-20} · hasta {points[i].Label,-11} · tope Nv. {caps[i]}");
        return new(true,lines);
    }

    /// <summary>Ultra Sol / Ultra Luna: the <c>playerLevelCaps</c> block of Definitive Game Data, as the Tracker export reads it.</summary>
    internal static LevelGuideCaps UsumCaps(System.Text.Json.Nodes.JsonObject block)
    {
        string status=(string?)block["status"]??"";
        if(status!="installed")
            return new(false,[status switch
            {
                "not-detected"=>NoCaps,
                "legacy-format"=>"Player Level Caps está instalado con un formato anterior: vuelve a instalarlo para leer los topes.",
                _=>"No se pudieron leer los topes instalados ("+status+")"+((string?)block["detail"] is {Length:>0} d?": "+d:"."),
            }]);
        var lines=new List<string>{"Instalado (Ultra Sol / Ultra Luna). Cada tope rige hasta que se cumple su condición; se aplica a la experiencia y al Caramelo Raro."};
        foreach(var point in block["checkpoints"]!.AsArray())
        {
            string label=(string?)point!["label"]??"condición sin etiqueta en el catálogo";
            lines.Add($"  {(int)point["order"]!,2}. tope Nv. {(int)point["cap"]!,3} · hasta: {label}");
        }
        return new(true,lines);
    }

    /// <summary>«Exportar guía de niveles»: the history keeps the identity of the last profile applied, not its name or its seed.</summary>
    internal static LevelGuideHeader ManualHeader(GameProjectSession project)
    {
        try
        {
            var last=project.History.Read().Entries.Where(e=>e.Parameters.ContainsKey(ProjectHistory.ProfileApplicationKey)).OrderByDescending(e=>e.Time).FirstOrDefault();
            if(last is not null&&last.Parameters.GetValueOrDefault("ProfileId") is {Length:>0} id)
                return new($"Exportación manual · último perfil aplicado según el historial: {id} ({last.Time.LocalDateTime:dd/MM/yyyy HH:mm})");
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException){}
        return LevelGuideHeader.Manual;
    }

    /// <summary>What <see cref="Follow"/> did: the guide written (<see cref="Path"/>), removed, or why neither.</summary>
    internal sealed record FollowResult(string? Path,bool Removed,string? Error,string Message);

    /// <summary>
    /// P2.2-J: after an application of the history is undone or redone, the guide beside the project follows the history. With a profile
    /// application still in force it is written again from the project as it is now, naming the most recent one (its profile and seed as the
    /// history keeps them; the add-ons are not recorded); with none in force it is removed, so it never keeps the levels of an undone profile.
    /// A failure here never fails the undo or the redo.
    /// </summary>
    internal static FollowResult Follow(GameProjectSession project,OfficialCatalog? catalog,Func<string,string?>? userName=null)
    {
        string path=ProjectPath(project.ProjectRoot);
        try
        {
            var latest=ProfileApplications.List(project,int.MaxValue).Where(a=>a.Applied).OrderByDescending(a=>a.Time).FirstOrDefault();
            if(latest is null)
            {
                bool existed=File.Exists(path);
                if(existed)File.Delete(path);
                return new(null,existed,null,existed?"Guía de niveles retirada: ya no hay ningún perfil aplicado vigente.":"Ningún perfil aplicado sigue vigente: no hay guía de niveles.");
            }
            var official=catalog?.Documents.Values.FirstOrDefault(d=>d.Id==latest.ProfileId);
            string name=official?.Name??userName?.Invoke(latest.ProfileId)??latest.ProfileId;
            string? master=project.History.ReadExtended().Applications.GetValueOrDefault(latest.ApplicationId)?.Master;
            var header=new LevelGuideHeader("Gestor de perfiles · regenerada tras deshacer o rehacer; perfil vigente más reciente ("+latest.Time.LocalDateTime.ToString("dd/MM/yyyy HH:mm")+")",
                name,official is null?null:catalog!.Manifest.CatalogVersion,master);
            string? error=TryWrite(project,header,path);
            return error is null?new(path,false,null,"Guía de niveles regenerada con el estado actual del proyecto: «"+name+"».")
                :new(null,false,error,"No se pudo regenerar la guía de niveles ("+error+").");
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or JsonException)
        {return new(null,false,ex.Message,"No se pudo actualizar la guía de niveles ("+ex.Message+").");}
    }

    internal static string Build(GameProjectSession project,LevelGuideHeader header)=>Compose(Read(project),header,DateTime.Now,AppVersion());

    /// <summary>
    /// Writes the guide (UTF-8) and returns null, or returns the reason it could not: a failure here never fails what asked for it.
    /// The file is replaced only through a temporary file beside it.
    /// </summary>
    internal static string? TryWrite(GameProjectSession project,LevelGuideHeader header,string path)
    {
        try{Write(Build(project,header),path);return null;}
        catch(Exception ex) when(ex is not OutOfMemoryException and not StackOverflowException){return ex.Message;}
    }

    internal static void Write(string text,string path)
    {
        string full=Path.GetFullPath(path),temporary=full+".tmp-"+Guid.NewGuid().ToString("N");
        try{File.WriteAllText(temporary,text,new UTF8Encoding(false));File.Move(temporary,full,true);}
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
}
