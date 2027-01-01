using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

internal sealed record GuidedModule(string Key,string Title,string Description);
internal sealed class GuidedChoice(GuidedModule module)
{
    internal GuidedModule Module {get;}=module;
    internal bool Selected {get;set;}
    internal IReadOnlyList<EditorGroup>? Groups {get;set;}
    internal Dictionary<string,int> Values {get;set;}=[];
    internal IProjectEditor? Editor {get;set;}
}

/// <summary>The sections the guided randomization offers for the open game and their options, those of each editor.</summary>
internal abstract class GuidedPlan
{
    internal abstract string Game {get;}
    internal abstract IReadOnlyList<GuidedChoice> Choices {get;}
    internal GuidedChoice Get(string key)=>Choices.Single(choice=>choice.Module.Key==key);
    /// <summary>Reads the section; null when its options need no reading.</summary>
    internal abstract IProjectEditor? CreateEditor(string key,CancellationToken cancellationToken=default);
    internal abstract void Initialize(string key,IProjectEditor? editor=null);
    /// <summary>Whether the chosen options change something.</summary>
    internal abstract bool Acts(GuidedChoice choice);
    /// <summary>An option of the full page that the guide leaves out.</summary>
    internal virtual bool Hides(GuidedChoice choice,EditorGroup group,EditorField? field=null)=>false;
    internal virtual IReadOnlyList<MoveChoice> Offered(GuidedChoice choice,EditorField field)=>field.Choices!;
    internal virtual string? Hint(string key)=>null;
    /// <summary>How the summary writes a value.</summary>
    internal string Shown(EditorField field,int value)=>field.Choices?.FirstOrDefault(item=>item.Id==value)?.Name??(field.Min==0&&field.Max==1?value==1?"Sí":"No":(value/(decimal)field.Scale).ToString(System.Globalization.CultureInfo.InvariantCulture));

    protected static EditorField Flag(string key,string title,bool value=false)=>new(key,title,value?1:0,0,1);
    protected static IReadOnlyList<EditorGroup> LevelUpGroups(int moves,int most)=>[new("Aprendizajes",[Flag("CHK_HMs","Permitir MO / HM"),Flag("CHK_STAB","Sesgo por tipo (STAB)"),new("NUD_STAB","STAB (%)",15,0,100),Flag("CHK_NoFixedDamage","Excluir movimientos de daño fijo",true),Flag("CHK_ScalePower","Escalar potencia según el nivel")]),
        new("Cantidad y niveles",[Flag("CHK_Expand","Expandir cantidad de movimientos"),new("NUD_Moves","Cantidad de movimientos",moves,Math.Min(moves,25),most),Flag("CHK_4MovesLvl1","Comenzar con 4 movimientos"),Flag("CHK_Spread","Distribuir niveles uniformemente"),new("NUD_Level","Nivel final",79,1,100)])];
}

/// <summary>
/// Games whose changes stack on the open project (DS, Brilliant Diamond, Shining Pearl, Sword and Shield): each chosen section is randomized
/// as its own page would do it, in an order where every section finds the ones it depends on already changed.
/// </summary>
internal abstract class SessionGuidedPlan:GuidedPlan
{
    internal sealed record Step(string Title,int Changes,string? Problem);
    protected const string LevelUp="LevelUp";
    protected abstract ILevelUpSource Learnsets();
    /// <summary>How many operations the project has, and taking back the ones after a point when a section fails.</summary>
    internal abstract int Operations {get;}
    internal override bool Acts(GuidedChoice choice)=>choice.Values.GetValueOrDefault("Enabled",1)==1||choice.Values.Any(v=>v.Value==1&&v.Key is "Sanity" or "Follow" or "TutorSanity" or "TutorFollow");
    internal override void Initialize(string key,IProjectEditor? editor=null)
    {
        var choice=Get(key);if(choice.Groups is not null)return;
        choice.Editor=editor??CreateEditor(key);
        if(choice.Editor is {Entries.Count:0})throw new InvalidOperationException("Esta sección no tiene nada que randomizar en el juego abierto.");
        choice.Groups=choice.Editor?.RandomOptions??Special(key);choice.Values=EditorValues.Flatten(choice.Groups);
        // The full page waits for its switch; choosing the section here is that switch.
        if(choice.Values.ContainsKey("Enabled"))choice.Values["Enabled"]=1;
    }
    protected virtual IReadOnlyList<EditorGroup> Special(string key)=>key==LevelUp?LevelUpGroups(Math.Min(25,Learnsets().MaxMoves),Learnsets().MaxMoves):throw new InvalidOperationException("Sección guiada no admitida: "+key);
    /// <summary>Applies one section that has no page of its own; returns how many changes it made.</summary>
    protected virtual int RunSpecial(GuidedChoice choice)
    {
        int V(string key)=>choice.Values.GetValueOrDefault(key);bool On(string key)=>V(key)==1;var source=Learnsets();
        var preview=source.PrepareRandomization(new LevelUpRandomSettings(On("CHK_HMs"),On("CHK_STAB"),V("NUD_STAB"),On("CHK_Expand"),V("NUD_Moves"),On("CHK_4MovesLvl1"),On("CHK_Spread"),V("NUD_Level"),On("CHK_NoFixedDamage"),On("CHK_ScalePower")));
        if(preview.Changes.Count>0)source.ApplyRandomization(preview);return preview.Changes.Count;
    }
    /// <summary>Runs the chosen sections in order. It stops at the first one that fails: the ones before it stay in the history.</summary>
    internal IReadOnlyList<Step> Run(Action<string,double>? progress=null)
    {
        var steps=new List<Step>();var chosen=Choices.Where(c=>c.Selected&&Acts(c)).ToArray();
        for(int i=0;i<chosen.Length;i++)
        {
            var choice=chosen[i];progress?.Invoke(choice.Module.Title,100.0*i/chosen.Length);
            try
            {
                if(choice.Groups is null)throw new InvalidOperationException("Falta revisar las opciones de "+choice.Module.Title+".");
                int changes;
                if(choice.Editor is null)changes=RunSpecial(choice);
                else
                {
                    var editor=CreateEditor(choice.Module.Key)!;var proposal=editor.Preview(choice.Values,editor.Entries.Select(e=>e.Id).ToArray());
                    changes=proposal.Changes.Count;if(changes>0)editor.Apply(proposal);
                }
                steps.Add(new(choice.Module.Title,changes,null));
            }
            catch(Exception e) when(e is ArgumentException or InvalidOperationException or System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException){steps.Add(new(choice.Module.Title,0,e.Message));break;}
        }
        return steps;
    }
}
