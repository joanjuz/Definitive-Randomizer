using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows.Forms;
using pk3DS.Core;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services.ProgressiveLegacy;

/// <summary>Uses the complete original trainer flow on cloned arrays. Original windows never open.</summary>
internal sealed class TrainerLogicHost
{
    private const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance|BindingFlags.Static;
    private static readonly object Gate=new();
    private readonly GameConfig _config;
    private readonly byte[][] _headers,_teams;
    private readonly string _work=Path.Combine(Path.GetTempPath(),"progressive-trainer-host-"+Guid.NewGuid().ToString("N"));
    private TrainerRandomizerTemplate? _template;
    internal int SelectedTrainer {get;set;}=1;
    internal TrainerLogicHost(GameConfig config,byte[][] headers,byte[][] teams)
    { _config=config;_headers=headers;_teams=teams; }
    private IDisposable Context()
    {
        Directory.CreateDirectory(_work);
        string templates=Path.Combine(_work,"Templates");Directory.CreateDirectory(templates);
        foreach(string name in new[]{"trainer_held_items.txt","trainer_better_movesets.txt"})
        {
            string source=Path.Combine(InstalledTablesFolder,name),target=Path.Combine(templates,name);
            if(File.Exists(source)&&!File.Exists(target))File.Copy(source,target);
        }
        return Main.Enter(_work,_config);
    }
    private Form CreateOptions()
    {
        TrainerRandomizerTemplateFile.ClearCurrent();
        if(_config.Learnsets is null)_config.InitializeLearnset();
        if(_config.Evolutions is null)_config.InitializeEvos();
        Form form;
        if(_config.Generation==7)form=new SMTE(Clone(_headers),Clone(_teams));
        else
        {
            using var data=new RSTE(Clone(_headers),Clone(_teams));
            var caps=(List<TrainerLevelCapRule>)Call(data,"GetLevelCapCandidates")!;
            form=new TrainerRand(caps);
        }
        if(_template is not null)Call(form,"ApplyTrainerTemplate",_template,false);
        return form;
    }
    internal IReadOnlyList<EditorGroup> Options()=>OnSta(OptionsCore);
    private IReadOnlyList<EditorGroup> OptionsCore()
    {
        lock(Gate)
        {
            using var context=Context();using var form=CreateOptions();
            var root=_config.Generation==7?(Control)Field(form,"Tab_Rand")!:form;
            var controls=Walk(root).ToArray();
            var groups=new Dictionary<string,List<EditorField>>();
            foreach(var control in controls)
            {
                if(_config.Generation==6&&control.Name=="CB_SmartHeldItemMode")continue;
                string group=Group(control);if(!groups.TryGetValue(group,out var fields))groups[group]=fields=[];
                if(control is CheckBox check&&!string.IsNullOrEmpty(check.Name))fields.Add(new(check.Name,Translate(check.Text),check.Checked?1:0,0,1));
                else if(control is NumericUpDown number&&!string.IsNullOrEmpty(number.Name))
                {
                    int scale=(int)Math.Pow(10,number.DecimalPlaces);
                    fields.Add(new(number.Name,NumberLabel(number.Name),checked((int)(number.Value*scale)),checked((int)(number.Minimum*scale)),checked((int)(number.Maximum*scale)),Scale:number.Name is "NUD_Level" or "NUD_LevelBoost"?1:scale));
                }
                else if(control is ComboBox combo&&combo.Items.Count>0&&!string.IsNullOrEmpty(combo.Name))
                    fields.Add(new(combo.Name,ComboLabel(combo.Name),Math.Max(0,combo.SelectedIndex),0,combo.Items.Count-1,
                        combo.Items.Cast<object>().Select((item,i)=>new MoveChoice(i,Translate(item.ToString()??""))).ToArray()));
            }
            foreach(var radios in controls.OfType<RadioButton>().GroupBy(r=>r.Parent))
            {
                var list=radios.ToArray();if(list.Length==0)continue;string group=Group(list[0]);
                if(!groups.TryGetValue(group,out var fields))groups[group]=fields=[];
                fields.Add(new("Radio:"+radios.Key!.Name,string.IsNullOrWhiteSpace(radios.Key.Text)?"Origen de movimientos":Translate(radios.Key.Text),Math.Max(0,Array.FindIndex(list,r=>r.Checked)),0,list.Length-1,
                    list.Select((r,i)=>new MoveChoice(i,Translate(r.Text))).ToArray()));
            }
            var template=CaptureState(form);
            _template=template;
            var result=groups.Where(g=>g.Value.Count>0).Select(g=>new EditorGroup(g.Key,g.Value)).ToList();
            if(template.ProgressiveBST is {Ranges:var ranges})
                result.Add(new("Rangos Progressive BST",ranges.SelectMany((r,i)=>new[]{
                    F($"BST.{i}.MinLevel",$"Rango {i+1} · nivel mínimo",r.MinLevel,1,100),F($"BST.{i}.MaxLevel",$"Rango {i+1} · nivel máximo",r.MaxLevel,1,100),
                    F($"BST.{i}.MinBST",$"Rango {i+1} · BST mínimo",r.MinBST,0,1530),F($"BST.{i}.MaxBST",$"Rango {i+1} · BST máximo",r.MaxBST,0,1530),F($"BST.{i}.FullRandom",$"Rango {i+1} · libre",r.FullRandom?1:0,0,1)}).ToArray(),false));
            // Opciones globales antes accesibles solo en los diálogos Level Caps / Move Rules.
            // Mantener la semántica JSON del template original y su estado al navegar.
            if(template.LevelCaps is { } caps)
                result.Add(new("Política global de Level Caps",[
                    F("GlobalCaps.ApplyPrevious","Escalado progresivo de entrenadores sin cap",caps.ApplyToPreviousTrainers?1:0,0,1),
                    // XY, ORAS and SM: the scaling follows the WikiDex story chronology (USUM always uses its own audited table).
                    ..(_config.Version==GameVersion.USUM?Array.Empty<EditorField>():[F("GlobalCaps.Story","Escalado según la cronología de la historia",caps.StoryScaling??true?1:0,0,1)]),
                    // Templates without a version replay the first chronology.
                    StoryVersions.Field("GlobalCaps.StoryVersion",_config.XY?"XY":"ORAS",caps.StoryScalingVersion??1),
                    ..(_config.XY?[new EditorField("GlobalCaps.CurvePower","Curvatura del escalado dentro de cada etapa (1,60 por defecto)",(int)Math.Round((caps.CurvePower??1.6m)*100),50,400,Scale:100)]:Array.Empty<EditorField>()),
                    F("GlobalCaps.PreviousGap","Separación de nivel con entrenadores anteriores",caps.PreviousTrainerGap,0,20),
                    F("GlobalCaps.ResetUnlisted","Restablecer entrenadores sin reglas",caps.ResetUnlistedTrainers?1:0,0,1)
                ],false));
            // Evolution stages and double battles: each one next to the option it completes.
            void Beside(string key,params EditorField[] more)
            {
                int at=result.FindIndex(g=>g.Fields.Any(f=>f.Key==key));
                if(at>=0)result[at]=result[at] with {Fields=[..result[at].Fields,..more]};
            }
            Beside("CHK_ForceFullyEvolved",F(StageKeys[0],"No usar evoluciones antes de su nivel",template.Stages?.NoEarlyEvolutions==true?1:0,0,1),
                F(StageKeys[1],"Forzar la fase intermedia desde el nivel",template.Stages?.MiddleLevel>0?1:0,0,1),F(StageKeys[2],"Nivel para la fase intermedia",template.Stages?.MiddleLevel is >0 and var middle?middle:25,1,100));
            string species=result.SelectMany(g=>g.Fields).Any(x=>x.Key=="CHK_RandomPKM")?"CHK_RandomPKM":"CHK_TypeTheme";
            if(_config.Generation==7)Beside("CHK_TypeTheme",F(OneTypeKey,"«Un tipo por entrenador»: el mismo para todo el equipo",1,0,1));
            result.Insert(Math.Max(0,result.FindIndex(g=>g.Fields.Any(x=>x.Key==species)))+1,new("Reglas de los equipos",[
                F(TeamKeys[0],"El rival conserva su inicial",template.Stages?.RivalStarter==true?1:0,0,1),F(TeamKeys[1],"Sin repetir especies en un equipo",template.Stages?.NoRepeats==true?1:0,0,1),
                F(TeamKeys[2],"Tipos variados en cada equipo",template.Stages?.DiverseTypes==true?1:0,0,1),F(TeamKeys[3],"Solo especies que salen salvajes en el juego",template.Stages?.LocalSpecies==true?1:0,0,1),
                ..(_config.Generation==7?[F(TeamKeys[4],"Naturalezas al azar",template.Stages?.RandomNatures==true?1:0,0,1),F(TeamKeys[5],"EV al azar (508 puntos)",template.Stages?.RandomEvs==true?1:0,0,1)]:Array.Empty<EditorField>())],false));
            Beside(result.SelectMany(g=>g.Fields).Any(x=>x.Key=="CHK_RandomClass")?"CHK_RandomClass":species,F(ShuffleNamesKey,"Barajar nombres de entrenador",template.Stages?.ShuffleNames==true?1:0,0,1));
            Beside("CHK_RandomDoubleBattles",new EditorField(StageKeys[3],"Combates dobles en",template.Stages?.DoubleFor??0,0,3,
                [new(0,"Todos los entrenadores"),new(1,"Solo jefes"),new(2,"Jefes y entrenadores importantes"),new(3,"Solo entrenadores normales")]));
            // Progressive Move Power: the switch lives with the move options; its table travels in the template (MovePower).
            result.Add(new("Progressive Move Power",[
                F(MovePowerKey,"Progressive Move Power · limitar la potencia de los movimientos según el nivel final",template.MovePower?.Enabled==true?1:0,0,1),
                F(MovePowerGuaranteeKey,"Garantizar al menos un movimiento ofensivo · si un Pokémon se queda sin ataques válidos, se le asigna excepcionalmente un ataque ajeno a su conjunto natural o configurado (respeta la potencia máxima, las exclusiones y las reglas; prioriza STAB y la mejor estadística)",template.MovePower?.GuaranteeOffensive==true?1:0,0,1)],true));
            if(template.TrainerMoveRules is { } moveRules)
                result.Add(new("Política global de reglas de movimientos",[
                    F("GlobalMoves.ResetUnlisted","Restablecer reglas de entrenadores no listados",moveRules.ResetUnlistedTrainers?1:0,0,1)
                ],false));
            if(_config.Generation==6)
            {
                var moves=template.MoveSettings??new();
                result.Add(new("Priorizar mejor estadística",[
                    F("GlobalMoves.StrongStat","Priorizar mejor estadística ofensiva",moves.StrongStat==true?1:0,0,1),
                    F("GlobalMoves.Tolerance","Tolerancia de atacante mixto",moves.StrongStatTolerance??15,0,100),
                    F("GlobalMoves.StrongNormal","Mejor estadística: normales",moves.StrongStatNormalTrainers!=false?1:0,0,1),F("GlobalMoves.StrongImportant","Mejor estadística: importantes",moves.StrongStatImportantTrainers!=false?1:0,0,1),F("GlobalMoves.StrongBoss","Mejor estadística: jefes",moves.StrongStatBosses!=false?1:0,0,1),
                    F("GlobalMoves.BetterNormal","Movimientos mejorados: normales",moves.BetterMovesetsNormalTrainers?1:0,0,1),F("GlobalMoves.BetterImportant","Movimientos mejorados: importantes",moves.BetterMovesetsImportantTrainers?1:0,0,1),F("GlobalMoves.BetterBoss","Movimientos mejorados: jefes",moves.BetterMovesetsBosses?1:0,0,1)
                ],true));
            }
            if(_config.Generation==6)
            {
                var better=result.SelectMany(g=>g.Fields).Where(f=>f.Key is "CHK_BetterMovesets" or "CHK_BetterMovesetsIncludeTMs" or "GlobalMoves.BetterNormal" or "GlobalMoves.BetterImportant" or "GlobalMoves.BetterBoss").ToArray();
                result=result.Select(g=>g with {Fields=g.Fields.Except(better).ToArray()}).Where(g=>g.Fields.Count>0).ToList();
                result.Add(new("Movimientos mejorados",[..better,F("GlobalMoves.IncludeTMs","Incluir MT/MO compatibles",template.MoveSettings?.BetterMovesetsIncludeTMs==true?1:0,0,1),
                    F("GlobalMoves.BetterChance","Probabilidad (%) · −1 = plantilla por niveles (trainer_better_movesets.txt)",template.MoveSettings?.BetterMovesetChance??-1,-1,100)]));
                var m=template.MoveSettings??new();
                result.Add(new("Smart Items",[
                    F("GlobalItems.Smart","Smart Items",m.SmartItems?1:0,0,1),
                    F("GlobalItems.Normal","Entrenadores normales",m.SmartItemsNormalTrainers?1:0,0,1),F("GlobalItems.Important","Entrenadores importantes",m.SmartItemsImportantTrainers?1:0,0,1),F("GlobalItems.Boss","Jefes",m.SmartItemsBosses?1:0,0,1),
                    Quality("GlobalItems.QualityNormal","Calidad · normales",m.SmartItemModeNormalTrainers<0?m.SmartItemMode:m.SmartItemModeNormalTrainers),
                    Quality("GlobalItems.QualityImportant","Calidad · importantes",m.SmartItemModeImportantTrainers<0?m.SmartItemMode:m.SmartItemModeImportantTrainers),
                    Quality("GlobalItems.QualityBoss","Calidad · jefes",m.SmartItemModeBosses<0?m.SmartItemMode:m.SmartItemModeBosses)
                ]));
            }
            var held=result.SelectMany(g=>g.Fields).Where(f=>f.Key.StartsWith("GlobalItems.",StringComparison.Ordinal)||f.Key.StartsWith("CHK_SmartItems",StringComparison.Ordinal)||f.Key.StartsWith("CB_SmartHeldItemMode",StringComparison.Ordinal)||f.Key is "CHK_RandomItems" or "CHK_BanBadItems" or "CHK_ItemClause" or "CHK_SmartHeldItems").ToArray();
            result=result.Select(g=>g with {Fields=g.Fields.Except(held).ToArray()}).Where(g=>g.Fields.Count>0).ToList();
            if(held.Length>0)result.Add(new("Objetos equipados",held));
            int id=SelectedTrainer;
            var existingCap=template.LevelCaps?.Trainers.FirstOrDefault(r=>r.TrainerID==id);
            var existingRule=template.TrainerMoveRules?.Trainers.FirstOrDefault(r=>r.TrainerID==id);
            // Ofrecer la configuración individual aunque el template no tenga reglas previas.
            // El usuario puede crear límites y reglas desde cero para el entrenador seleccionado.
            var cap=existingCap??new TrainerLevelCapTemplateEntry {TrainerID=id,Use=false};
            var rule=template.TrainerMoveRules?.Trainers.FirstOrDefault(r=>r.TrainerID==id)??new TrainerMoveRuleTemplateEntry {TrainerID=id,Use=false};
            string k=$"Rule.{id}.";
            result.Add(new($"Reglas del entrenador #{id:000}",[
                F(k+"CapUse","Aplicar límite individual",cap.Use?1:0,0,1),F(k+"LevelCap","Nivel límite · 0 = Ace dinámico",cap.LevelCap,0,100),
                F(k+"Nerf","Máximo tres Pokémon",cap.NerfTeam?1:0,0,1),F(k+"Mega","Garantizar Mega",cap.Mega?1:0,0,1),F(k+"ZMove","Garantizar movimiento Z",cap.ZMove?1:0,0,1),
                F(k+"MoveUse","Aplicar regla de movimientos",rule.Use?1:0,0,1),
                F(k+"Status","Permitir movimientos de estado",rule.AllowStatusMoves?1:0,0,1),F(k+"EV","EV en las dos stats más fuertes · -1 = conservar",rule.EVs,-1,252)],false));
            if(_config.Generation!=7)result=result.Select(group=>group with {Fields=group.Fields.Where(field=>!field.Key.EndsWith(".ZMove",StringComparison.Ordinal)).ToArray()}).ToList();
            return result;
        }
    }

    // The complete candidate set is computed by the actual pk3DS engine.
    // It carries the UPRZX Important/Boss classification and audited ace level.
    internal IReadOnlyList<TrainerRuleTableRow> RuleRows()=>OnSta(()=>
    {
        lock(Gate)
        {
            using var context=Context();using var form=CreateOptions();
            var candidates=Field(form,"LevelCapRules") as List<TrainerLevelCapRule>??[];
            var template=_template??(TrainerRandomizerTemplate)Call(form,"CaptureTrainerTemplate")!;
            return candidates.Select(c=>
            {
                var cap=template.LevelCaps?.Trainers.FirstOrDefault(x=>x.TrainerID==c.TrainerID);
                var move=template.TrainerMoveRules?.Trainers.FirstOrDefault(x=>x.TrainerID==c.TrainerID);
                return new TrainerRuleTableRow
                {
                    Id=c.TrainerID,Group=c.Group,Trainer=c.Trainer,Ace=c.CurrentAceLevel,
                    CapUse=cap?.Use??c.Enabled,Cap=cap?.LevelCap??c.LevelCap,
                    Max3=cap?.NerfTeam??c.NerfTeam,Six=cap?.SixTeam??c.SixTeam,Mega=cap?.Mega??c.GuaranteeMega,
                    ZMove=cap?.ZMove??c.GuaranteeZMove,SupportsZMoves=_config.Generation==7,
                    MoveUse=move?.Use??true,MinPower=move?.MinMovePower??0,
                    StrongStat=move?.StrongStat??false,Tolerance=move?.MixedTolerance??15,
                    AllowStatus=move?.AllowStatusMoves??true,Better=move?.BetterMovesets??true,
                    SmartItems=move?.SmartItems??true,EVs=move?.EVs??-1
                };
            }).OrderBy(x=>x.Ace).ThenBy(x=>x.Id).ToArray();
        }
    });
    internal string SaveRuleRows(IReadOnlyList<TrainerRuleTableRow> rows,bool caps)
    {
        if(_template is null)throw new InvalidOperationException("No hay configuración de entrenadores cargada.");
        var template=JsonSerializer.Deserialize<TrainerRandomizerTemplate>(JsonSerializer.Serialize(_template))!;
        var known=RuleRows().Select(r=>r.Id).ToHashSet();
        if(rows.Select(r=>r.Id).Distinct().Count()!=rows.Count || rows.Any(r=>!known.Contains(r.Id)))
            throw new ArgumentException("La tabla contiene IDs de entrenadores inválidos o duplicados.");
        template.LevelCaps??=new();template.TrainerMoveRules??=new();
        foreach(var row in rows)
        {
            if(caps)
            {
                var cap=template.LevelCaps.Trainers.FirstOrDefault(r=>r.TrainerID==row.Id);
                if(cap is null){cap=new TrainerLevelCapTemplateEntry{TrainerID=row.Id};template.LevelCaps.Trainers.Add(cap);}
                cap.Use=row.CapUse;cap.LevelCap=row.Cap;cap.NerfTeam=row.Max3;cap.SixTeam=row.Six;
                cap.Mega=row.Mega;if(_config.Generation==7)cap.ZMove=row.ZMove;cap.CurrentAceLevel=row.Ace;
            }
            else
            {
                var move=template.TrainerMoveRules.Trainers.FirstOrDefault(r=>r.TrainerID==row.Id);
                if(move is null){move=new TrainerMoveRuleTemplateEntry{TrainerID=row.Id};template.TrainerMoveRules.Trainers.Add(move);}
                move.Use=row.MoveUse;move.MinMovePower=0;move.StrongStat=false;
                move.MixedTolerance=15;move.AllowStatusMoves=row.AllowStatus;
                move.BetterMovesets=false;move.SmartItems=false;move.EVs=row.EVs;
            }
        }
        TrainerRandomizerTemplateFile.Validate(template,_config.Version.ToString());
        _template=template;
        return JsonSerializer.Serialize(template);
    }
    /// <summary>Not using evolutions early, forcing the middle stage, its level and which trainers double battles are for. Recorded only when used.</summary>
    internal static readonly string[] StageKeys=["GlobalStages.NoEarly","GlobalStages.ForceMiddle","GlobalStages.MiddleLevel","GlobalStages.DoubleFor"];
    /// <summary>Rules of whole teams, natures and EVs: recorded only when used, one by one.</summary>
    internal static readonly string[] TeamKeys=["GlobalTeams.RivalStarter","GlobalTeams.NoRepeats","GlobalTeams.DiverseTypes","GlobalTeams.LocalSpecies","GlobalTeams.RandomNatures","GlobalTeams.RandomEvs",ShuffleNamesKey];
    /// <summary>The names are texts: the service writes them, not the engine.</summary>
    internal const string ShuffleNamesKey="GlobalTeams.ShuffleNames";
    /// <summary>Gen7: missing in runs recorded before it, that drew a type for each Pokémon.</summary>
    internal const string OneTypeKey="GlobalTeams.OneType";
    /// <summary>Builds the rules inside the run, with its own random draws.</summary>
    internal Func<pk3DS.Core.Randomizers.TrainerTeamOptions,pk3DS.Core.Randomizers.TrainerTeamRules>? TeamRules {get;set;}
    internal const string MovePowerKey="GlobalMoves.MovePower";
    internal const string MovePowerGuaranteeKey="GlobalMoves.MovePowerGuarantee";
    /// <summary>Summary of Progressive Move Power in the last run, or null when the option was off.</summary>
    internal string? LastMovePowerReport {get;private set;}
    /// <summary>
    /// The tables installed with the application that the last run read (Gen6 only: Gen7 has none), with the hash of what it read; a null
    /// hash is a read the engine attempted but that could not be accredited (the file could not be read or created).
    /// </summary>
    internal IReadOnlyList<(string Name,string? Sha256)> LastInstalledTables {get;private set;}=[];
    /// <summary>Where the tables installed with the application are (a test seam may point elsewhere).</summary>
    internal static string InstalledTablesFolder {get;set;}=Path.Combine(AppContext.BaseDirectory,"Templates");
    internal const string HeldItemsTable="trainer_held_items.txt",BetterMovesetsTable="trainer_better_movesets.txt";
    /// <summary>
    /// The SHA-256 of what the Gen6 engine would read now as <paramref name="name"/>: the table installed with the application, or the
    /// default one the engine writes (UTF-8 without BOM) when it is not installed. Null for any other name.
    /// </summary>
    internal static string? InstalledTableSha256(string name)
    {
        if(name is not (HeldItemsTable or BetterMovesetsTable))return null;
        string path=Path.Combine(InstalledTablesFolder,name);
        // A table that cannot be read now is unknown evidence, never a failure of the plan.
        byte[] bytes;
        try{bytes=File.Exists(path)?TrainerTableSnapshot.ReadBytes(path):new System.Text.UTF8Encoding(false).GetBytes(name==HeldItemsTable?TrainerHeldItemTemplate.DefaultText:TrainerBetterMovesetTemplate.DefaultText);}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){return null;}
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
    }
    internal IReadOnlyList<pk3DS.Core.Randomizers.TrainerMovePowerRange> MovePowerRanges()
    {
        if(_template is null)_=Options();
        var ranges=_template?.MovePower?.ToRanges();
        return ranges is {Count:>0}?ranges:pk3DS.Core.Randomizers.TrainerMovePowerTable.Default;
    }
    /// <summary>Replaces the table and keeps the switch as it was. An invalid table is rejected with every problem found.</summary>
    internal void SetMovePowerRanges(IReadOnlyList<pk3DS.Core.Randomizers.TrainerMovePowerRange> ranges)
    {
        var errors=pk3DS.Core.Randomizers.TrainerMovePowerTable.Validate(ranges);
        if(errors.Count>0)throw new ArgumentException(string.Join(Environment.NewLine,errors));
        if(_template is null)_=Options();
        var template=JsonSerializer.Deserialize<TrainerRandomizerTemplate>(JsonSerializer.Serialize(_template))!;
        var settings=pk3DS.Core.Randomizers.TrainerMovePowerSettings.Create(template.MovePower?.Enabled==true,ranges,template.MovePower?.GuaranteeOffensive==true);
        template.MovePower=settings.IsEmptyDefault?null:settings;
        TrainerRandomizerTemplateFile.Validate(template,_config.Version.ToString());_template=template;
    }
    internal string Capture(IReadOnlyDictionary<string,int> options)=>OnSta(()=>CaptureCore(options));
    private string CaptureCore(IReadOnlyDictionary<string,int> options)
    {
        lock(Gate){using var context=Context();using var form=CreateOptions();Configure(form,options);_template=CaptureState(form);return JsonSerializer.Serialize(_template);}
    }
    private TrainerRandomizerTemplate CaptureState(Form form)
    {
        var result=(TrainerRandomizerTemplate)Call(form,"CaptureTrainerTemplate")!;
        // Legacy forms capture only enabled candidates and Gen6 omits some rule
        // metadata. The WPF rule editors own the complete imported/authored lists.
        // Keep those lists; Configure updates the selected rule explicitly below.
        if(_template?.LevelCaps is { } caps&&result.LevelCaps is { } currentCaps)
        {
            currentCaps.Trainers=JsonSerializer.Deserialize<List<TrainerLevelCapTemplateEntry>>(JsonSerializer.Serialize(caps.Trainers))!;
            currentCaps.ResetUnlistedTrainers=caps.ResetUnlistedTrainers;
        }
        if(_template?.TrainerMoveRules is { } moves&&result.TrainerMoveRules is { } currentMoves)
        {
            currentMoves.Trainers=JsonSerializer.Deserialize<List<TrainerMoveRuleTemplateEntry>>(JsonSerializer.Serialize(moves.Trainers))!;
            currentMoves.ResetUnlistedTrainers=moves.ResetUnlistedTrainers;
        }
        return result;
    }
    internal void Restore(string json)
    {
        var template=JsonSerializer.Deserialize<TrainerRandomizerTemplate>(json,new JsonSerializerOptions{PropertyNameCaseInsensitive=true,Converters={new System.Text.Json.Serialization.JsonStringEnumConverter()}})??throw new InvalidDataException("Template de entrenadores vacío.");
        TrainerRandomizerTemplateFile.Validate(template,_config.Version.ToString());_template=template;
    }
    /// <summary>The legacy run: <see cref="Util.ReseedRand"/> with <paramref name="seed"/>, the shared generator stays reseeded.</summary>
    internal (byte[][] Headers,byte[][] Teams) Run(IReadOnlyDictionary<string,int> options,int seed){NotHoldingGenerator();return OnSta(()=>RunCore(options,seed,null));}
    /// <summary>
    /// A run inside the scope <paramref name="scope"/> opens on the engine thread (a scope ends on the thread that opened it): the
    /// engines are constructed inside it, and the outer generator and static states come back afterwards, also after an exception.
    /// </summary>
    internal (byte[][] Headers,byte[][] Teams) Run(IReadOnlyDictionary<string,int> options,Func<RngScope> scope){NotHoldingGenerator();return OnSta(()=>RunCore(options,0,scope));}
    /// <summary>
    /// The engine takes the generator on its own STA thread. A caller on another thread that holds it would wait for that thread
    /// forever: it is refused instead.
    /// </summary>
    private static void NotHoldingGenerator()
    {
        if(Thread.CurrentThread.GetApartmentState()!=ApartmentState.STA&&RngScope.HeldByCurrentThread)
            throw new InvalidOperationException("El motor de entrenadores no puede esperar a su hilo mientras este hilo retiene el generador aleatorio.");
    }
    private (byte[][] Headers,byte[][] Teams) RunCore(IReadOnlyDictionary<string,int> options,int seed,Func<RngScope>? scope)
    {
        // The generator before Gate, the order of every path that takes both: the scope of a dr-seed-1 operation, or the
        // generator held exclusively by the legacy run (same seed, same shared flow).
        using IDisposable generator=scope?.Invoke()??RngScope.Exclusive();
        lock(Gate)
        {
            using var context=Context();
            _=Capture(options);
            byte[][] headers=Clone(_headers),teams=Clone(_teams);
            WinFormsUtil.Messages.Clear();
            TrainerRandomizerTemplateFile.ClearCurrent();
            if(scope is null)Util.ReseedRand(seed);
            ClearMoveCaches();
            LastMovePowerReport=null;SMTE.LastMovePowerDiagnostics=null;RSTE.LastMovePowerDiagnostics=null;
            LastInstalledTables=[];RSTE.rTrainerHeldItemTemplate=null;RSTE.rTrainerBetterMovesetTemplate=null;
            try
            {
            var team=_template?.Stages?.Team is {Active:true} rules?(TeamRules??throw new InvalidOperationException("Faltan los datos de las reglas de equipo."))(rules):null;
            RSTE.rTeam=SMTE.TeamRules=team;SMTE.OneTypeByTeam=options.GetValueOrDefault(OneTypeKey)==1;
            if(_config.Generation==7)
            {
                using var engine=new SMTE(headers,teams);Configure(engine,options);
                TrainerEngineHooks.Invoke(engine,"B_Randomize_Click");
            }
            else
            {
                TrainerEngineHooks.Configure=f=>Configure(f,options);
                try {using var engine=new RSTE(headers,teams);TrainerEngineHooks.Invoke(engine,"B_Randomize_Click");}
                finally {TrainerEngineHooks.Configure=_=>{};}
            }
            }
            finally
            {
                RSTE.rTeam=SMTE.TeamRules=null;SMTE.OneTypeByTeam=false;
                LastMovePowerReport=(_config.Generation==7?SMTE.LastMovePowerDiagnostics:RSTE.LastMovePowerDiagnostics)?.Summary();
                if(_config.Generation!=7)
                {
                    var tables=new List<(string,string?)>();
                    if(RSTE.rTrainerHeldItemTemplate is {FromTable:true} held)tables.Add((HeldItemsTable,held.SourceSha256));
                    if(RSTE.rTrainerBetterMovesetTemplate is {FromTable:true} better)tables.Add((BetterMovesetsTable,better.SourceSha256));
                    LastInstalledTables=tables;
                }
            }
            return(headers,teams);
        }
    }
    private void Configure(Form form,IReadOnlyDictionary<string,int> values)
    {
        if(_template is not null)Call(form,"ApplyTrainerTemplate",_template,false);
        foreach(var pair in values)
        {
            var control=Walk(form).FirstOrDefault(c=>c.Name==pair.Key);
            if(control is CheckBox check)check.Checked=pair.Value==1;
            else if(control is NumericUpDown number)
            {decimal value=pair.Value/(decimal)Math.Pow(10,number.DecimalPlaces);if(value<number.Minimum||value>number.Maximum)throw new ArgumentException("Fuera de rango: "+NumberLabel(pair.Key));number.Value=value;}
            else if(control is ComboBox combo)combo.SelectedIndex=pair.Value;
            else if(pair.Key.StartsWith("Radio:"))
            {
                var parent=Walk(form).FirstOrDefault(c=>c.Name==pair.Key[6..]);var radios=parent?.Controls.OfType<RadioButton>().ToArray();
                if(radios is not null&&pair.Value>=0&&pair.Value<radios.Length)radios[pair.Value].Checked=true;
            }
        }
        var template=CaptureState(form);
        if(_config.Generation==6&&values.ContainsKey("GlobalMoves.StrongStat"))
        {
            template.MoveSettings??=new();var m=template.MoveSettings;
            m.BetterMovesetsIncludeTMs=values.GetValueOrDefault("GlobalMoves.IncludeTMs")==1;
            m.StrongStat=values["GlobalMoves.StrongStat"]==1;m.StrongStatTolerance=values["GlobalMoves.Tolerance"];
            m.StrongStatNormalTrainers=values["GlobalMoves.StrongNormal"]==1;m.StrongStatImportantTrainers=values["GlobalMoves.StrongImportant"]==1;m.StrongStatBosses=values["GlobalMoves.StrongBoss"]==1;
            if(values.ContainsKey("GlobalItems.Smart"))
            {
                m.SmartItems=values["GlobalItems.Smart"]==1;m.SmartItemsNormalTrainers=values["GlobalItems.Normal"]==1;m.SmartItemsImportantTrainers=values["GlobalItems.Important"]==1;m.SmartItemsBosses=values["GlobalItems.Boss"]==1;
                m.SmartItemModeNormalTrainers=values["GlobalItems.QualityNormal"];m.SmartItemModeImportantTrainers=values["GlobalItems.QualityImportant"];m.SmartItemModeBosses=values["GlobalItems.QualityBoss"];
            }
            m.BetterMovesetsNormalTrainers=values["GlobalMoves.BetterNormal"]==1;m.BetterMovesetsImportantTrainers=values["GlobalMoves.BetterImportant"]==1;m.BetterMovesetsBosses=values["GlobalMoves.BetterBoss"]==1;
            if(values.TryGetValue("GlobalMoves.BetterChance",out int chance))m.BetterMovesetChance=chance<0?null:chance;
        }
        if(template.LevelCaps is { } caps)
        {
            if(values.TryGetValue("GlobalCaps.ApplyPrevious",out int previous))caps.ApplyToPreviousTrainers=previous==1;
            if(values.TryGetValue("GlobalCaps.Story",out int story))caps.StoryScaling=story==1;
            if(values.TryGetValue("GlobalCaps.StoryVersion",out int storyVersion))caps.StoryScalingVersion=_config.XY||storyVersion>=2?storyVersion:null;
            // Values recorded before these games had versions.
            else if(!_config.XY)caps.StoryScalingVersion=null;
            if(_config.XY&&values.TryGetValue("GlobalCaps.CurvePower",out int curve))caps.CurvePower=curve/100m;
            if(values.TryGetValue("GlobalCaps.PreviousGap",out int gap))caps.PreviousTrainerGap=gap;
            if(values.TryGetValue("GlobalCaps.ResetUnlisted",out int reset))caps.ResetUnlistedTrainers=reset==1;
        }
        // Progressive Move Power: on keeps the current table (the initial one when there is none); off keeps a custom
        // table and stores nothing when the table is the initial one, so a template without the option keeps its JSON.
        if(values.TryGetValue(MovePowerKey,out int movePower))
        {
            var current=template.MovePower;
            if(movePower==1)
            {
                var settings=current?.Clone()??pk3DS.Core.Randomizers.TrainerMovePowerSettings.CreateDefault(true);
                if(settings.Ranges.Count==0)settings=pk3DS.Core.Randomizers.TrainerMovePowerSettings.CreateDefault(true);
                settings.Enabled=true;
                // The guarantee is subordinate: a recorded run without its switch keeps the state the template carries.
                if(values.TryGetValue(MovePowerGuaranteeKey,out int guarantee))settings.GuaranteeOffensive=guarantee==1;
                template.MovePower=settings;
            }
            else if(current is not null)
            {
                current.Enabled=false;current.GuaranteeOffensive=false;template.MovePower=current.IsEmptyDefault?null:current;
            }
        }
        if(StageKeys.All(values.ContainsKey))
        {
            var stages=new TrainerStageSettings{NoEarlyEvolutions=values[StageKeys[0]]==1,MiddleLevel=values[StageKeys[1]]==1?values[StageKeys[2]]:0,DoubleFor=values[StageKeys[3]]};
            template.Stages=stages.IsDefault?null:stages;
        }
        if(TeamKeys.Any(values.ContainsKey))
        {
            bool On(int i)=>values.GetValueOrDefault(TeamKeys[i])==1;var stages=template.Stages??new();
            stages.RivalStarter=On(0);stages.NoRepeats=On(1);stages.DiverseTypes=On(2);stages.LocalSpecies=On(3);stages.RandomNatures=On(4);stages.RandomEvs=On(5);stages.ShuffleNames=On(6);
            template.Stages=stages.IsDefault?null:stages;
        }
        if(template.TrainerMoveRules is { } moveRules &&
            values.TryGetValue("GlobalMoves.ResetUnlisted",out int resetRules))
            moveRules.ResetUnlistedTrainers=resetRules==1;
        var bst=values.Where(p=>p.Key.StartsWith("BST.",StringComparison.Ordinal))
            .GroupBy(p=>int.Parse(p.Key.Split('.')[1])).OrderBy(p=>p.Key).ToArray();
        if(bst.Length>0)
        {
            template.ProgressiveBST??=new ProgressiveBSTTemplate();
            template.ProgressiveBST.Ranges=bst.Select(g=>
            {
                int V(string field)=>g.First(p=>p.Key.EndsWith("."+field,StringComparison.Ordinal)).Value;
                return new ProgressiveBSTTemplateRule
                {
                    MinLevel=V("MinLevel"),MaxLevel=V("MaxLevel"),
                    MinBST=V("MinBST"),MaxBST=V("MaxBST"),FullRandom=V("FullRandom")==1
                };
            }).ToList();
        }
        foreach(int id in values.Keys.Where(k=>k.StartsWith("Rule.")).Select(k=>int.Parse(k.Split('.')[1])).Distinct())
        {
            string k=$"Rule.{id}.";int V(string name)=>values[k+name];
            template.LevelCaps??=new();template.TrainerMoveRules??=new();
            // Actualizar en lugar de reconstruir: se conserva CurrentAceLevel y futuros
            // campos de reglas de templates vanilla/Progressive importados.
            var cap=template.LevelCaps.Trainers.FirstOrDefault(r=>r.TrainerID==id);
            if(cap is null){cap=new TrainerLevelCapTemplateEntry{TrainerID=id};template.LevelCaps.Trainers.Add(cap);}
            cap.Use=V("CapUse")==1;cap.LevelCap=V("LevelCap");cap.NerfTeam=V("Nerf")==1;
            cap.Mega=V("Mega")==1;if(_config.Generation==7)cap.ZMove=V("ZMove")==1;
            var rule=template.TrainerMoveRules.Trainers.FirstOrDefault(r=>r.TrainerID==id);
            if(rule is null){rule=new TrainerMoveRuleTemplateEntry{TrainerID=id};template.TrainerMoveRules.Trainers.Add(rule);}
            rule.Use=V("MoveUse")==1;rule.MinMovePower=0;rule.StrongStat=false;
            rule.MixedTolerance=15;rule.AllowStatusMoves=V("Status")==1;
            rule.BetterMovesets=false;rule.SmartItems=false;rule.EVs=V("EV");
        }
        TrainerRandomizerTemplateFile.Validate(template,_config.Version.ToString());
        _template=template;Call(form,"ApplyTrainerTemplate",template,false);
    }
    private static EditorField Quality(string key,string label,int value)=>new(key,label,value,0,2,[new(0,"Normal"),new(1,"Fuerte"),new(2,"Competitivo")]);
    private static EditorField F(string key,string label,int value,int min,int max)=>new(key,label,value,min,max);
    private static byte[][] Clone(byte[][] source)=>source.Select(r=>(byte[])r.Clone()).ToArray();
    private static object? Field(object obj,string name)=>obj.GetType().GetField(name,Private)?.GetValue(obj);
    private static object? Call(object obj,string name,params object[] args)
    {
        try{return obj.GetType().GetMethod(name,Private)!.Invoke(obj,args);}
        catch(TargetInvocationException ex) when(ex.InnerException is not null)
        {System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();throw;}
    }
    private static IEnumerable<Control> Walk(Control root)
    {yield return root;foreach(Control child in root.Controls)foreach(var item in Walk(child))yield return item;}
    private static string Group(Control control)
    {for(var p=control.Parent;p is not null;p=p.Parent)if(p is GroupBox or TabPage&&!string.IsNullOrWhiteSpace(p.Text))return Translate(p.Text);return "Opciones generales";}
    private static string ComboLabel(string name)=>name switch
    {
        "CB_SmartHeldItemMode"=>"Calidad Smart Items · normales",
        "CB_SmartHeldItemModeImportant"=>"Calidad Smart Items · importantes",
        "CB_SmartHeldItemModeBoss"=>"Calidad Smart Items · jefes",
        "CB_SmartHeldItemModeNormal"=>"Calidad Smart Items · normales",
        "CB_Moves"=>"Movimientos",
        _=>System.Text.RegularExpressions.Regex.Replace(name.Replace("CB_", ""), "([a-z])([A-Z])", "$1 $2").Replace('_',' ')
    };
    private static string NumberLabel(string name)=>name switch
    {
        "NUD_LevelBoost"=>"Nivel (%) · 120 = nivel 20 → 24", "NUD_Level"=>"Nivel (%) · 120 = nivel 20 → 24","NUD_RMin"=>"Pokémon mínimos por equipo","NUD_RMax"=>"Pokémon máximos por equipo",
        "NUD_Shiny"=>"Probabilidad shiny (%)","NUD_Damage"=>"Mínimo de movimientos ofensivos","NUD_STAB"=>"Mínimo de movimientos STAB",
        "NUD_StrongStatTolerance"=>"Tolerancia de atacante mixto","NUD_DoubleBattleChance"=>"Probabilidad de combate doble (%)",
        "NUD_ForceFullyEvolvedLevel"=>"Evolucionar totalmente desde nivel","NUD_LevelPower"=>"Potencia de la curva de niveles",
        "NUD_ForceFullyEvolved"=>"Nivel para la evolución final","NUD_ForceHighPower"=>"Nivel para los ataques potentes","NUD_GiftPercent"=>"Probabilidad de regalo (%)",
        _=>Translate(name.Replace("NUD_","").Replace('_',' '))
    };
    private static string Translate(string text)
    {
        var words=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){["Pokemon"]="Pokémon",["Trainer"]="Entrenadores",["Moves"]="Movimientos",["Rules"]="Reglas",["Level Caps"]="Límites de nivel",["Randomize Pokemon"]="Randomizar especies",["Randomize Class"]="Randomizar clase",["Random Held Items"]="Objetos equipados aleatorios",["Don't Modify"]="Conservar",["Randomize All"]="Randomizar todos",["Level Up Only"]="Solo por nivel",["Metronome"]="Metrónomo",["Normal"]="Normal",["Strong"]="Fuerte",["Competitive"]="Competitivo",["Include TMs"]="Incluir MT",["Max AI"]="IA máxima",["Ban Bad Items"]="Excluir objetos poco útiles",["Item Clause"]="No repetir objetos en el equipo",["Randomize by BST"]="Randomizar por BST",["Progressive BST"]="BST progresivo",["Random Shinies"]="Randomizar shinies",["Random Abilities (1, 2, or Hidden)"]="Randomizar habilidades (1, 2 u oculta)",["Random Trainer Classes"]="Randomizar clases de entrenador",["Double battles"]="Combates dobles",["Multiply PKM Level by"]="Multiplicar nivel (%) · 100 conserva, 120 aumenta 20 %",["Better Movesets"]="Movimientos mejorados",["Strong Stat"]="Priorizar mejor estadística",["Max Trainer AI"]="IA máxima de entrenador"};
        // Labels of the original WinForms options that were still shown in English.
        foreach(var (english,spanish) in new[]{("Event Legends","Legendarios de evento"),("Game Legends","Legendarios del juego"),("Random Pokémon","Randomizar especies"),("Random Pokemon","Randomizar especies"),
            ("Force High-Powered Attacks at Level","Forzar ataques potentes desde el nivel"),("No Fixed Damage Moves (Dragon Rage/Sonic Boom)","Sin movimientos de daño fijo (Furia Dragón, Bomba Sónica)"),
            ("Ensure at least # Damaging Moves","Asegurar un mínimo de movimientos ofensivos"),("Ensure at least # STAB Moves","Asegurar un mínimo de movimientos STAB"),
            ("Ensure Post-Game Mega Evolutions","Asegurar Megaevoluciones del postgame"),("Ensure Story Mega Evolutions","Asegurar Megaevoluciones de la historia"),
            ("6 Pokémon for Important Trainers","6 Pokémon para entrenadores importantes"),("6 Pokemon for Important Trainers","6 Pokémon para entrenadores importantes"),
            ("Random Mega Forms","Formas Mega aleatorias"),("Type Theme Trainers","Un tipo por entrenador"),("Ignore Special Classes","Ignorar clases especiales"),
            ("Force Fully Evolved at Level","Forzar evolución final desde el nivel"),("Max IVs","IV al máximo"),("Important Trainers","Entrenadores importantes"),("Normal Trainers","Entrenadores normales"),
            ("Random double battles","Combates dobles aleatorios"),("Only Single Battles","Solo combates individuales"),("Random After-Battle Gifts","Regalos tras el combate aleatorios"),
            ("Theme Gym Trainers","Entrenadores de gimnasio con un tipo"),("Theme Gym/E4 Only","Solo gimnasios y Alto Mando con un tipo"),("Use Levelup Only","Solo por nivel"),("Metronome Mode","Modo Metrónomo"),
            ("Stats/Moves","Estadísticas y movimientos"),("Trainer class, gifts & AI","Clase, regalos e IA"),("Held items & battle stats","Objetos equipados y estadísticas"),
            ("Movesets","Movimientos"),("Pokémon pool & progression","Especies y progresión"),("Species sources","Origen de las especies")})
            if(string.Equals(text.Trim(),english,StringComparison.OrdinalIgnoreCase))return spanish;
        var generation=System.Text.RegularExpressions.Regex.Match(text.Trim(),@"^Gen (\d)$");
        if(generation.Success)return "Generación "+generation.Groups[1].Value;
        return words.TryGetValue(text.Trim(),out string? value)?value:text.Replace("Normal trainers","Entrenadores normales").Replace("Important trainers","Entrenadores importantes").Replace("Bosses","Jefes");
    }
    private static T OnSta<T>(Func<T> action)
    {
        if(Thread.CurrentThread.GetApartmentState()==ApartmentState.STA)return action();
        T result=default!;Exception? failure=null;
        var thread=new Thread(()=>{try{result=action();}catch(Exception ex){failure=ex;}});
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        return result;
    }
    private static void ClearMoveCaches()
    {
        foreach(var field in typeof(SmartTrainerMovePicker).GetFields(Private))
            if(field.Name.Contains("Cache"))
            {if(field.GetValue(null) is System.Collections.IDictionary cache)cache.Clear();else if(!field.IsInitOnly)field.SetValue(null,null);}
    }
}
