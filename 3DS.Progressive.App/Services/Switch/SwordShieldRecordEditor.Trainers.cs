using System.Globalization;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Models;
namespace ThreeDS.Progressive.Services.Switch;
internal sealed partial class SwordShieldRecordEditor
{
    // Progressive Move Power table of the session (3DS ITrainerMovePowerEditor): edited below the option, kept while the editor lives.
    private IReadOnlyList<pk3DS.Core.Randomizers.TrainerMovePowerRange> _movePowerRanges=pk3DS.Core.Randomizers.TrainerMovePowerTable.Default;
    public IReadOnlyList<pk3DS.Core.Randomizers.TrainerMovePowerRange> GetMovePowerRanges()=>_movePowerRanges;
    public void SetMovePowerRanges(IReadOnlyList<pk3DS.Core.Randomizers.TrainerMovePowerRange> ranges){var errors=pk3DS.Core.Randomizers.TrainerMovePowerTable.Validate(ranges);if(errors.Count>0)throw new ArgumentException(string.Join(" ",errors));_movePowerRanges=ranges.ToArray();}
    public TrainerRuleIdentity TrainerIdentity(int id)=>new(id,_project.TrainerKind(id),_project.TrainerName(id),_cells.Where(c=>c.Entry==id&&c.Field=="Nivel").Max(c=>c.Value));
    internal IReadOnlyDictionary<int,int> CapPreset => DivineSwordCaps.ForTitle(_project.Identity.TitleId);
    private EditorField[] CategoryFields(string prefix)=>new[]{Flag(prefix+"Normal","Normales",true),Flag(prefix+"Important","Importantes",true),Flag(prefix+"Boss","Líderes de gimnasio",true)};
    private bool IsSword=>_project.Identity.TitleId==SwordTitleId;
    private const string SwordTitleId="0100ABF008968000";
    private IReadOnlyList<EditorGroup> TrainerOptions()
    {
        var groups=new List<EditorGroup>
        {
            // The 3DS trainer randomizer (pk3DS SMTE) groups and labels, with the choices that exist in Sword/Shield.
            new("Pokémon y equipos",new[]{Flag("Species","Randomizar especies",true)}.Concat(Enumerable.Range(1,8).Select(g=>Flag("CHK_G"+g,"Generación "+g,true)))
                .Concat(new[]{Flag("CHK_L","Legendarios del juego",true),Flag("CHK_E","Legendarios de evento",true),Flag("CHK_RandomMegaForm","Formas de combate y fusiones aleatorias",false),Flag("CHK_TypeTheme","Un tipo por entrenador",false),Flag("CHK_6PKM","6 Pokémon para entrenadores importantes",false),new EditorField("TeamVariants","Equipos distintos de cada líder, rival y jefe · el juego elige uno en cada combate",1,1,4),
                    Flag("CHK_ForceFullyEvolved","Forzar evolución final desde el nivel",false),new EditorField("NUD_ForceFullyEvolved","Nivel para la evolución final",50,1,100),
                    Flag("GlobalStages.NoEarly","No usar evoluciones antes de su nivel",false),Flag("GlobalStages.ForceMiddle","Forzar la fase intermedia desde el nivel",false),new EditorField("GlobalStages.MiddleLevel","Nivel para la fase intermedia",25,1,100)}).ToArray()),
            new("Reglas de los equipos",new[]{Flag("GlobalTeams.RivalStarter","El rival conserva su inicial",false),Flag("GlobalTeams.NoRepeats","Sin repetir especies en un equipo",false),Flag("GlobalTeams.DiverseTypes","Tipos variados en cada equipo",false),Flag("GlobalTeams.LocalSpecies","Solo especies que salen salvajes en el juego",false)},false),
            new("Estadísticas y movimientos",new[]{Flag("CHK_MaxDiffPKM","IV al máximo",true),Flag("CHK_RandomAbilities","Randomizar habilidades (1, 2 u oculta)",true),Flag("CHK_RandomItems","Objetos equipados aleatorios",true),
                Flag("CHK_NoFixedDamage","Sin movimientos de daño fijo (Furia Dragón, Bomba Sónica)",true),Flag("CHK_RandomShiny","Randomizar shinies",true),new EditorField("NUD_Shiny","Probabilidad shiny (%)",3,0,100)}),
            new("Clase, regalos e IA",new[]{Flag("CHK_MaxAI","IA máxima de entrenador",true),Flag("CHK_RandomClass","Randomizar clases de entrenador",false),Flag("CHK_IgnoreSpecialClass","Ignorar clases especiales",true),Flag("GlobalTeams.ShuffleNames","Barajar nombres de entrenador",false)}),
            new("Dinamax, afecto y mochila",new[]{Flag("CHK_NoGigantamax","Quitar Gigamax a los entrenadores",false),Flag("CHK_NoDynamax","Quitar Dinamax a los entrenadores",false)}
                .Concat(_project.AffectionSupported?new[]{Flag("NoAffection","Quitar la mecánica de afecto en combate (aguantar, curarse, esquivar y críticos por amistad) · parche del ejecutable 1.3.2",_project.AffectionRemoved)}:[])
                .Concat(_project.TrainerBagSupported?new[]{Flag("NoTrainerBag","Sin mochila contra entrenadores, como en la Torre Batalla (contra Pokémon salvajes no cambia) · parche del ejecutable 1.3.2",_project.TrainerBagHidden)}:[]).ToArray()),
            new("Naturalezas y EV",new[]{Flag("CHK_RandomNature","Randomizar naturalezas",false),Flag("CHK_RandomEVs","Randomizar EV (508 en total, máximo 252 por estadística)",false)}),
            // Sword: the story chronology (WikiDex) for trainers without an exact level; Shield keeps the percentage only.
            new("Niveles de entrenadores",new[]{new EditorField("LevelPercent","Nivel de entrenadores (%)",100,1,1000)}.Concat(IsSword
                ?new[]{Flag("StoryScaling","Escalado según la cronología de la historia",true),StoryVersions.Field("StoryVersion","SWSH"),new EditorField("StoryGap","Separación de nivel con el siguiente jefe",2,0,20)}
                :Array.Empty<EditorField>()).ToArray()),
            new("Combates dobles",new[]{new EditorField("DoubleBattleChance","Probabilidad de combate doble (%)",0,0,100),new EditorField("GlobalStages.DoubleFor","Combates dobles en",0,0,3,new[]{new MoveChoice(0,"Todos los entrenadores"),new(1,"Solo líderes de gimnasio"),new(2,"Líderes, rivales y otros jefes"),new(3,"Solo entrenadores normales")})}),
            new("Better Movesets",new[]{Flag("GlobalMoves.Better","Better Movesets",false),Flag("GlobalMoves.IncludeTMs","Incluir MT y TR compatibles",false)}.Concat(CategoryFields("GlobalMoves.Better")).ToArray()),
            new("Ataque más fuerte",new[]{Flag("GlobalMoves.StrongStat","Usar el ataque más fuerte",false),new EditorField("GlobalMoves.Tolerance","Tolerancia mixto",15,0,255)}.Concat(CategoryFields("GlobalMoves.Strong")).ToArray()),
            new("Movimientos y reglas",new[]{Flag("GlobalMoves.Species","Usar los movimientos de la nueva especie · los últimos que aprende a su nivel, si ninguna otra opción los elige",true),Flag("GlobalMoves.Status","Permitir movimientos de estado",true),Flag("GlobalMoves.STAB","Priorizar STAB",true),new EditorField("GlobalMoves.Ban","Movimiento prohibido · 0 = ninguno",0,0,826)}),
            new("Mínimo de ataques",new[]{new EditorField("GlobalMoves.MinAttacks","Asegurar un mínimo de movimientos ofensivos · 0 = sin mínimo",0,0,4),new EditorField("GlobalMoves.MinStab","Asegurar un mínimo de movimientos STAB · 0 = sin mínimo",0,0,4)}.Concat(CategoryFields("GlobalMoves.Minimum")).ToArray(),false),
            new("Pokémon añadidos a los equipos",new[]{new EditorField("ExtraNormal","Pokémon añadidos · normales",0,0,5),new EditorField("ExtraImportant","Pokémon añadidos · importantes",0,0,5),new EditorField("ExtraBoss","Pokémon añadidos · líderes de gimnasio",0,0,5)},false),
            // 3DS P4 (same keys and labels as the Gen6/7 trainer editor; the table below the option is the shared one).
            new("Progressive Move Power",new[]{Flag("GlobalMoves.MovePower","Progressive Move Power · limitar la potencia de los movimientos según el nivel final",false),
                Flag("GlobalMoves.MovePowerGuarantee","Garantizar al menos un movimiento ofensivo · si un Pokémon se queda sin ataques válidos, se le asigna excepcionalmente un ataque ajeno a su conjunto natural (respeta la potencia máxima)",false)}),
            new("Potencia mínima",new[]{new EditorField("GlobalMoves.Power","Potencia mínima · 0 = sin mínimo",0,0,255)}.Concat(CategoryFields("GlobalMoves.Power")).ToArray()),
            new("Objetos equipados",new[]{Flag("GlobalItems.Smart","Smart Items",false)}.Concat(new[]{"Normal","Important","Boss"}.SelectMany((category,index)=>new[]{Flag("GlobalItems."+category,new[]{"Normales","Importantes","Líderes de gimnasio"}[index],true),new EditorField("GlobalItems.Quality"+category,"Calidad · "+new[]{"Normales","Importantes","Líderes de gimnasio"}[index],2,0,2,new[]{new MoveChoice(0,"Normal"),new(1,"Relevantes"),new(2,"Competitivos")})})).ToArray()),
            new("BST progresivo",new[]{Flag("CHK_BST","Especies con BST similar",true),Flag("CHK_ProgressiveBST","Usar rangos Progressive BST por nivel",false)}),
        };
        for(int i=0;i<SwordShieldBstRange.Defaults.Count;i++)
        {
            var range=SwordShieldBstRange.Defaults[i];string key="BST."+i+".";groups.Add(new("Rango "+(i+1),new[]{new EditorField(key+"MinLevel","Nivel mínimo",range.MinLevel,1,100),new EditorField(key+"MaxLevel","Nivel máximo",range.MaxLevel,1,100),new EditorField(key+"MinBST","BST mínimo",range.MinBst,0,1530),new EditorField(key+"MaxBST","BST máximo",range.MaxBst,0,1530),Flag(key+"FullRandom","Full Random",false)}));
        }
        // Explicit Sword story mapping already used by the level-cap runtime. Shield is deliberately not assigned these IDs.
        foreach(int id in Entries.Select(e=>e.Id).Where(id=>!SwordShieldTeams.IsExtra(id)).Where(id=>CapPreset.Count>0?CapPreset.ContainsKey(id):_project.TrainerKind(id)!="Normal"))
        {
            var levels=_cells.Where(c=>c.Entry==id&&c.Field=="Nivel").ToArray();if(levels.Length==0)continue;string key="Rule."+id+".";
            groups.Add(new(_project.TrainerKind(id)+" · "+_project.TrainerName(id)+" · #"+id,new[]{Flag(key+"CapUse","Aplicar nivel exacto",false),new EditorField(key+"LevelCap","Nivel del equipo",levels.Max(c=>c.Value),1,100),Flag(key+"Six","6 Pokémon",false)},false));
        }
        return groups;
    }
    private EditorProposal PreviewTrainers(IReadOnlyDictionary<string,int> values,IReadOnlyList<int> scope)
    {
        EditorValues.Validate(TrainerOptions().Select(g=>g with{Fields=g.Fields.Where(f=>!f.Key.StartsWith("BST.",StringComparison.Ordinal)).ToArray()}),values);
        if(scope.Count==0||scope.Any(id=>!Entries.Any(e=>e.Id==id)))throw new ArgumentException("Alcance de entrenadores inválido.");
        int V(string key,int fallback=0)=>values.GetValueOrDefault(key,fallback);
        var ranges=values.Where(p=>p.Key.StartsWith("BST.",StringComparison.Ordinal)).GroupBy(p=>p.Key.Split('.')[1]).Select(g=>{string key="BST."+g.Key+".";return new SwordShieldBstRange(V(key+"MinLevel"),V(key+"MaxLevel"),V(key+"MinBST"),V(key+"MaxBST"),V(key+"FullRandom")==1);}).ToArray();
        var levels=values.Where(p=>p.Key.StartsWith("Rule.",StringComparison.Ordinal)&&p.Key.EndsWith(".CapUse",StringComparison.Ordinal)&&p.Value==1).Select(p=>{int id=int.Parse(p.Key.Split('.')[1],CultureInfo.InvariantCulture);return new SwordShieldTrainerLevel(id,V("Rule."+id+".LevelCap")){Six=V("Rule."+id+".Six")==1};}).ToArray();
        int[] CategoryScope(string prefix)=>Entries.Select(e=>e.Id).Where(id=>V(prefix+(_project.TrainerKind(id)=="Normal"?"Normal":_project.TrainerKind(id).StartsWith("Jefes",StringComparison.Ordinal)?"Boss":"Important"),1)==1).ToArray();
        uint seed=SwitchSeed.New32()&int.MaxValue;var rules=new SwordShieldTrainerOptions{DoubleBattleChance=V("DoubleBattleChance"),DoubleScope=V("DoubleBattleChance")>0&&V("GlobalStages.DoubleFor") is >0 and var who?Entries.Select(e=>e.Id).Where(id=>{string kind=_project.TrainerKind(id);bool normal=kind=="Normal";return who==1?kind.StartsWith("Jefes",StringComparison.Ordinal):normal==(who==3);}).ToArray():null,BetterMovesets=V("GlobalMoves.Better")==1,IncludeMachines=V("GlobalMoves.IncludeTMs")==1,StrongestAttackStat=V("GlobalMoves.StrongStat")==1,MixedTolerance=V("GlobalMoves.Tolerance"),AllowStatus=V("GlobalMoves.Status")==1,SpeciesMoves=V("GlobalMoves.Species")==1,PreferStab=V("GlobalMoves.STAB")==1,MinMovePower=V("GlobalMoves.Power"),SmartItems=V("GlobalItems.Smart")==1,SmartItemMode=V("GlobalItems.Quality",2),ItemModes=Entries.Select(e=>new SwordShieldTrainerItemMode(e.Id,V("GlobalItems.Quality"+(_project.TrainerKind(e.Id)=="Normal"?"Normal":_project.TrainerKind(e.Id).StartsWith("Jefes",StringComparison.Ordinal)?"Boss":"Important"),V("GlobalItems.Quality",2)))).ToArray(),LevelPercent=V("LevelPercent",100),BannedMoves=V("GlobalMoves.Ban")>0?new[]{V("GlobalMoves.Ban")}:Array.Empty<int>(),Levels=levels,BetterScope=CategoryScope("GlobalMoves.Better"),StrongScope=CategoryScope("GlobalMoves.Strong"),PowerScope=CategoryScope("GlobalMoves.Power"),SmartItemScope=CategoryScope("GlobalItems.")};
        if(V("GlobalMoves.MinAttacks")>0||V("GlobalMoves.MinStab")>0)rules=rules with{MinAttacks=V("GlobalMoves.MinAttacks"),MinStab=V("GlobalMoves.MinStab"),MinimumScope=CategoryScope("GlobalMoves.Minimum") is var who2&&who2.Length==Entries.Count?null:who2};
        var growth=new[]{"Normal","Important","Boss"}.Where(k=>V("Extra"+k)>0).Select(k=>new SwordShieldTeamGrowth(V("Extra"+k),Entries.Select(e=>e.Id).Where(id=>_project.TrainerKind(id) is var kind&&(kind=="Normal"?"Normal":kind.StartsWith("Jefes",StringComparison.Ordinal)?"Boss":"Important")==k).ToArray())).ToArray();
        if(growth.Length>0)rules=rules with{Growth=growth};
        if(V("GlobalTeams.ShuffleNames")==1)rules=rules with{ShuffleNames=Entries.Select(e=>e.Id).Where(id=>_project.TrainerKind(id)=="Normal").ToArray()};
        rules=rules with{StoryScaling=IsSword&&V("StoryScaling")==1,StoryVersion=IsSword&&V("StoryScaling")==1?StoryVersions.Of(V("StoryVersion",1)):0,StoryGap=IsSword?V("StoryGap",2):2};
        // Templates exported before the 3DS trainer options lack these keys: their absence keeps the earlier behaviour.
        bool parity=values.ContainsKey("CHK_MaxDiffPKM");
        var extras=parity?new SwordShieldTrainerExtras(V("CHK_TypeTheme")==1,V("CHK_6PKM")==1,V("CHK_ForceFullyEvolved")==1,V("NUD_ForceFullyEvolved",50),V("CHK_MaxDiffPKM")==1,V("CHK_RandomAbilities")==1,
            V("CHK_RandomItems")==1,V("CHK_NoFixedDamage")==1,V("CHK_MaxAI")==1,V("CHK_RandomShiny")==1,V("NUD_Shiny",3),V("CHK_RandomClass")==1,V("CHK_IgnoreSpecialClass",1)==1){NoGigantamax=V("CHK_NoGigantamax")==1,NoDynamax=V("CHK_NoDynamax")==1,RandomNatures=V("CHK_RandomNature")==1,RandomEvs=V("CHK_RandomEVs")==1,NoEarlyEvolutions=V("GlobalStages.NoEarly")==1,MiddleLevel=V("GlobalStages.ForceMiddle")==1?V("GlobalStages.MiddleLevel",25):0,Team=new pk3DS.Core.Randomizers.TrainerTeamOptions(V("GlobalTeams.NoRepeats")==1,V("GlobalTeams.DiverseTypes")==1,V("GlobalTeams.LocalSpecies")==1,V("GlobalTeams.RivalStarter")==1) is {Active:true} team?team:null}:null;
        var filter=parity?new SwordShieldSpeciesFilter(Enumerable.Range(1,8).Where(g=>V("CHK_G"+g,1)==1).Aggregate(0,(m,g)=>m|1<<g),V("CHK_L",1)==1,V("CHK_E",1)==1):null;
        var config=new SwordShieldGameplayOptions(seed,Trainers:extras is not null||V("Species")==1||V("GlobalMoves.MovePower")==1||rules.NeedsMoves||rules.NeedsMinimum||rules.ShuffleNames is not null||rules.Growth is not null||rules.SmartItems||rules.LevelPercent!=100||rules.Levels.Count>0||rules.DoubleBattleChance>0||rules.StoryScaling,SimilarBst:V("CHK_BST")==1){ProgressiveBst=V("CHK_ProgressiveBST")==1,BstRanges=ranges,RandomizeTrainerSpecies=V("Species")==1,TrainerRules=rules,TrainerScope=scope.ToArray(),TrainerExtras=extras,SpeciesFilter=filter,
            // P08: the 3DS trainer randomizer always draws the form of a new species; the option admits battle forms and fusions.
            Forms=values.ContainsKey("CHK_RandomMegaForm")?new SwordShieldFormOptions(true,true,V("CHK_RandomMegaForm")==1):null,
            MovePower=V("GlobalMoves.MovePower")==1?new SwordShieldMovePowerOptions(_movePowerRanges,V("GlobalMoves.MovePowerGuarantee")==1):null};
        if(V("TeamVariants",1)>1&&!config.RandomizeTrainerSpecies)throw new ArgumentException("Los equipos nuevos salen al azar: para tener varios por entrenador hay que randomizar también las especies.");
        if(V("TeamVariants",1)>1)config=config with{TeamVariants=new SwordShieldTeamVariants(V("TeamVariants"),[..Entries.Select(e=>e.Id).Where(id=>!SwordShieldTeams.IsExtra(id)&&_project.TrainerKind(id)!="Normal"&&scope.Contains(id))]) is {Trainers.Count:>0} several?several:null};
        var data=_project.PreviewGameplay(config);var changes=data.Result.Changes.Select(c=>new BatchChange(0,c.Location,c.Field,c.Before.ToString(CultureInfo.InvariantCulture),c.After.ToString(CultureInfo.InvariantCulture))).ToArray();
        // The affection patch travels with the proposal; it is its own recorded action when applied.
        bool? affection=values.ContainsKey("NoAffection")&&_project.AffectionSupported&&(V("NoAffection")==1)!=_project.AffectionRemoved?V("NoAffection")==1:null;
        if(affection is bool removed)changes=changes.Append(new BatchChange(0,"Ejecutable (exefs/main)","Mecánica de afecto en combate",removed?"Activa":"Quitada",removed?"Quitada":"Activa")).ToArray();
        bool? bag=values.ContainsKey("NoTrainerBag")&&_project.TrainerBagSupported&&(V("NoTrainerBag")==1)!=_project.TrainerBagHidden?V("NoTrainerBag")==1:null;
        if(bag is bool hidden)changes=changes.Append(new BatchChange(0,"Ejecutable (exefs/main)","Mochila contra entrenadores",hidden?"Disponible":"Quitada",hidden?"Quitada":"Disponible")).ToArray();
        var proposal=new EditorProposal(_owner,affection is null?"Randomizar entrenadores":affection.Value?"Randomizar entrenadores · quitar el afecto":"Randomizar entrenadores · restaurar el afecto",(int)seed,Array.Empty<FileChange>(),changes,new Dictionary<string,string>{{"Platform","SWSH"},{"Seed",seed.ToString(CultureInfo.InvariantCulture)},{"Warnings",string.Join("\n",data.Result.Warnings)},{"WarningCount",data.Result.Warnings.Count.ToString(CultureInfo.InvariantCulture)}});_trainerProposals.Add(proposal,data);if(affection is bool pending)_affectionProposals.Add(proposal,new System.Runtime.CompilerServices.StrongBox<bool>(pending));if(bag is bool pendingBag)_bagProposals.Add(proposal,new System.Runtime.CompilerServices.StrongBox<bool>(pendingBag));return proposal;
    }
}
