using System.IO;
using pk3DS.Core.NDS;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Bdsp;
using ThreeDS.Progressive.Services.Nds;
using ThreeDS.Progressive.Services.Switch;

/// <summary>The CSV templates of 3DS on a real DS game, Sword/Shield, Brilliant Diamond or Shining Pearl.</summary>
internal static partial class GameTemplateChecks
{
    private const string MoveCsv="Move,Type,Category,Power,Accuracy,PP,Priority,HitMin,HitMax,Recoil,Heal,CriticalStage,Flinch,Targeting,Inflict,InflictChance,UserStat,UserStatChange,UserStatChance,SetFlags,UnsetFlags,BattlePatch,InGameDescription\n"
        +"1,Hielo,Especial,91,,12,-2,2,5,-25,,1,30,All Foes,Burn,20,Ataque,2,40,Sound,MakesContact,,\n"
        +"14,,,,101,15,,,,,,,,,,,,,,,,,Nueva\n"
        +"605,Hada,Especial,95,100,5,,,,,,,,,,,,,,,,,\n"
        +"9999,,,95,100,5,,,,,,,,,,,,,,,,,\n";
    private const string EvolutionCsv="Source,Target,Method,Level,Argument,Form\n4,25,Level,17,,-1\n1,2,Level,12,,-1\n25,26,UsedItem,,80,-1\n1,2000,Level,5,,-1\n";
    private const string StatCsv="Entry,HP,ATK,DEF,SPA,SPD,SPE\n1,120,110,100,90,80,\n1300,5,,,,,\n";

    internal static void Real(string path,Action<bool,string> check)
    {
        string folder=Path.Combine(Path.GetTempPath(),"game-template-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        string File_(string name,string text){string p=Path.Combine(folder,name);File.WriteAllText(p,text);return p;}
        try
        {
            string moves=File_("moves.csv",MoveCsv.Replace("9999","900")),evolutions=File_("evolutions.csv",EvolutionCsv.Replace("1,2000,Level,5,,-1\n","")),stats=File_("stats.csv",StatCsv);
            if(path.EndsWith(".nds",StringComparison.OrdinalIgnoreCase)){using var ds=NdsProject.Open(path,false);Session(ds,ds.Game+": ",moves,evolutions,stats,()=>NdsProject.Open(path,false),ds.Reset,check);}
            else if(BdspProjectAt(path)){using var bdsp=BdspSession.Open(path,null);Session(bdsp,bdsp.Game+": ",moves,evolutions,stats,()=>BdspSession.Open(path,null),()=>{while(bdsp.Undo()){}},check);}
            else if(File.Exists(Path.Combine(path,"exefs/main.npdm")))Sword(path,moves,check);
            else Ctr(path,check);
        }
        finally{Directory.Delete(folder,true);}
    }
    private static bool BdspProjectAt(string path)=>pk3DS.Core.BDSP.BdspProject.LooksLike(path);
    private static string Refused(Action a){try{a();return "";}catch(Exception e)when(e is ArgumentException or InvalidDataException){return e.Message;}}

    private static void Session(NdsSession p,string game,string moves,string evolutions,string stats,Func<NdsSession> again,Action undo,Action<bool,string> check)
    {
        Dictionary<string,int> Now(NdsSection s)=>p.Read(s).ToDictionary(c=>c.Key,c=>c.Value);
        (EditorProposal Made,Dictionary<string,int> Before,Dictionary<string,int> After,NdsRecordEditor Editor) Run(NdsSection s,string csv,int[]? scope=null)
        {
            var editor=new NdsRecordEditor(p,s);var before=Now(s);var made=editor.PreviewTemplate(csv,scope??editor.Entries.Select(e=>e.Id).ToArray());
            check(Now(s).SequenceEqual(before),game+s+" preview changes nothing");editor.Apply(made);return (made,before,Now(s),editor);
        }
        string Notes(EditorProposal e)=>e.Parameters.GetValueOrDefault("Warnings","");
        bool gen4=p.Generation==4,ds=p.GameCode.Length==4;
        var m=Run(NdsSection.Moves,moves);int V(string k)=>m.After["1:"+k];
        check(p.TypeNames[V("Type")]==p.TypeNames[gen4?15:14]&&V("Power")==91&&V("PP")==12&&V("Priority")==-2&&V("Category")==(gen4?1:2),$"{game}type, category, power, PP and priority of a move {m.Made.Changes.Count}");
        check(gen4?V("InflictPercent")==20&&V("Target")==4&&V("Flag0")==0&&V("Accuracy")==m.Before["1:Accuracy"]&&m.After["14:Accuracy"]==0
            :V("HitMin")==2&&V("HitMax")==5&&V("Recoil")==-25&&V("CritStage")==1&&V("Flinch")==30&&V("Target")==5&&V("Inflict")==4&&V("InflictPercent")==20&&V("Stat1")==1&&V("Stat1Stage")==2&&V("Stat1Percent")==40&&V("Flag0")==0&&V("Flag8")==1&&m.After["14:Accuracy"]==101,game+"effects, hits, target and properties");
        var touched=m.Before.Keys.Where(k=>m.After[k]!=m.Before[k]).Select(k=>k.Split(':')[0]).Distinct().ToArray();
        check(touched.All(t=>t is "1" or "14" or "605")&&(touched.Contains("605")==!ds),game+"no other move changes");
        check(Notes(m.Made).Contains("900")&&Notes(m.Made).Contains("605")==ds&&Notes(m.Made).Contains("descripción")&&Notes(m.Made).Contains("Secuencia de efecto")==gen4,game+"what the game cannot take is said: "+Notes(m.Made).Replace('\n','|'));
        check(new NdsRecordEditor(p,NdsSection.Moves).PreviewTemplate(moves,[1]).Changes.Count==0,game+"the same template twice changes nothing");
        check(Refused(()=>new NdsRecordEditor(p,NdsSection.Moves).PreviewTemplate(moves,[2])).Length>0&&Refused(()=>new NdsRecordEditor(p,NdsSection.Moves).PreviewTemplate("",[1])).Length>0,game+"a scope without rows and a missing file are refused");
        // The balance tables that come with the application are read whole.
        foreach(string csv in new[]{"moves_gen6.csv","moves_gen7.csv"})
        {
            var made=new NdsRecordEditor(p,NdsSection.Moves).PreviewTemplate(Path.Combine(OptionalTemplates.ErisFolder,csv),p.Read(NdsSection.Moves).Select(c=>c.Entry).Distinct().ToArray());
            check(made.Changes.Count>=(csv.Contains("gen6")?26:40),$"{game}{csv} {made.Changes.Count} cambios · {Notes(made).Replace('\n','|')}");
        }
        var e=Run(NdsSection.Evolutions,evolutions);int Way(int s,int target)=>Enumerable.Range(0,7).First(i=>e.After[$"{s}:E{i}.Species"]==target);
        check(e.After[$"4:E{Way(4,25)}.Method"]==4&&e.After[$"4:E{Way(4,25)}.Param"]==17&&e.After[$"1:E{Way(1,2)}.Param"]==12&&Enumerable.Range(0,7).Count(i=>e.After[$"1:E{i}.Species"]>0)==1
            &&e.Before.Where(x=>x.Key.StartsWith("4:",StringComparison.Ordinal)&&x.Value>0&&x.Key.EndsWith("Species",StringComparison.Ordinal)).All(x=>e.After[x.Key]==x.Value),game+"an evolution is added, another updated and the rest stay");
        var stone=p.Read(NdsSection.Evolutions).Where(c=>c.Entry==25&&c.Group==$"Evolución {Enumerable.Range(0,7).Last(i=>e.After[$"25:E{i}.Species"]==26)+1}").ToArray();check(stone[0].Options![stone[0].Value]=="Usar objeto"&&stone[1].Value==80,game+"the method keeps its meaning");
        var shipped=e.Editor.PreviewTemplate(e.Editor.DefaultTemplatePath,e.Editor.Entries.Select(x=>x.Id).ToArray());check(shipped.Changes.Count>20,$"{game}included evolution template: {shipped.Changes.Count} cambios · {Notes(shipped).Replace('\n','|')[..Math.Min(400,Notes(shipped).Length)]}");
        var t=Run(NdsSection.Pokemon,stats);check(new[]{120,110,100,t.Before["1:Stat3"],90,80}.Select((v,i)=>t.After["1:Stat"+i]==v).All(x=>x)&&Notes(t.Made).Contains("1300"),game+"base stats, with an empty cell kept");
        var recipe=p.CaptureGlobal();using(var other=again())
        {
            other.ApplyGlobal(recipe,newSeeds:false);
            check(new[]{NdsSection.Moves,NdsSection.Evolutions,NdsSection.Pokemon}.All(s=>other.Read(s).Select(c=>c.Value).SequenceEqual(p.Read(s).Select(c=>c.Value))),game+"the recipe repeats the three templates");
        }
        undo();check(Now(NdsSection.Moves).SequenceEqual(m.Before)&&Now(NdsSection.Evolutions).SequenceEqual(e.Before)&&Now(NdsSection.Pokemon).SequenceEqual(t.Before),game+"undo brings everything back");
    }

    /// <summary>3DS: the tables that come with the application, on every move and only as data. Sun and Moon take them like the others.</summary>
    private static void Ctr(string root,Action<bool,string> check)
    {
        var session=GameProjectSession.Open(root,false);string game=session.GameName+": ";var service=new GameMoveService(session);int[] all=service.Entries.Select(e=>e.Id).ToArray();
        var made=service.PreviewMoves(BatchAction.MoveBalance,new BatchSettings{TemplatePath=Path.Combine(OptionalTemplates.ErisFolder,$"moves_gen{session.Generation}.csv"),BattlePatches=false,MoveDescriptions=false},all);
        check(made.Changes.Count>30,$"{game}{made.Changes.Count} cambios");
    }

    private static void Sword(string root,string moves,Action<bool,string> check)
    {
        const string game="Espada: ";var project=SwordShieldProject.Open(root);project.UndoEnabled=true;const SwordShieldDataSection s=SwordShieldDataSection.Moves;
        Dictionary<(int,string),int> Now(SwordShieldProject p)=>p.ReadData(s).ToDictionary(c=>(c.Entry,c.Field),c=>c.Value);var before=Now(project);
        var editor=new SwordShieldRecordEditor(project,s);var made=editor.PreviewTemplate(moves,editor.Entries.Select(e=>e.Id).ToArray());editor.Apply(made);var after=Now(project);int V(string f)=>after[(1,f)];
        string notes=made.Parameters.GetValueOrDefault("Warnings","");
        check(V("Tipo")==14&&V("Categoría")==2&&V("Potencia")==91&&V("PP")==12&&V("Prioridad")==-2&&V("Golpes mínimos")==2&&V("Golpes máximos")==5&&V("Estado que provoca")==4&&V("Probabilidad de efecto")==20&&V("Objetivo")==5
            &&V("Etapa de crítico")==1&&V("Estadística 1")==1&&V("Niveles 1")==2&&V("Probabilidad 1")==40&&V("Hace contacto")==0&&V("Es de sonido")==1&&after[(605,"Potencia")]==95,$"{game}a template reaches every field {made.Changes.Count}");
        check(before.Keys.Where(k=>before[k]!=after[k]).All(k=>k.Item1 is 1 or 14 or 605)&&notes.Contains("900")&&notes.Contains("descripción"),game+"no other move changes and the rest is said: "+notes.Replace('\n','|'));
        check(editor.PreviewTemplate(moves,[1]).Changes.Count==0&&Refused(()=>editor.PreviewTemplate(moves,[2])).Length>0,game+"twice changes nothing; a scope without rows is refused");
        foreach(string csv in new[]{"moves_gen6.csv","moves_gen7.csv"}){var all=editor.PreviewTemplate(Path.Combine(OptionalTemplates.ErisFolder,csv),editor.Entries.Select(e=>e.Id).ToArray());check(all.Changes.Count>=(csv.Contains("gen6")?26:40),$"{game}{csv} {all.Changes.Count} cambios · {all.Parameters.GetValueOrDefault("Warnings","").Replace('\n','|')}");}
        var recipe=project.CaptureGlobal();var other=SwordShieldProject.Open(root);var preview=other.PreviewGlobal(recipe,default,true);other.ApplyGlobal(preview);check(Now(other).SequenceEqual(after),game+"the recipe repeats the template");
        project.Undo();check(Now(project).SequenceEqual(before),game+"undo brings everything back");
    }
}
