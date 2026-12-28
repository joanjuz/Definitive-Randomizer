#nullable enable
using System.Collections.Generic;
using System.Linq;
using pk3DS.Core.NDS;

namespace pk3DS.Core.NX;

/// <summary>From which level each species and form is to be expected, by the evolutions the project has now (the rules of <see cref="NdsStages"/>).</summary>
public sealed class SwordShieldStages
{
    private readonly NdsStages _stages;
    private readonly Dictionary<(int Species,int Form),int> _index;
    private readonly Dictionary<int,(int Species,int Form)> _entry;

    public SwordShieldStages(IReadOnlyList<SwordShieldDataCell> evolutions,SwordShieldPersonalTable table,uint seed)
    {
        // Only what the game has: a line that is cut here is not of three stages.
        var present=table.Entries().Where(e=>e.Species>0).ToArray();
        _index=present.GroupBy(e=>(e.Species,e.Form)).ToDictionary(g=>g.Key,g=>g.First().Index);
        _entry=_index.ToDictionary(p=>p.Value,p=>p.Key);
        _stages=new(evolutions.GroupBy(c=>(c.Entry,c.Slot)).OrderBy(g=>g.Key.Entry).ThenBy(g=>g.Key.Slot).Select(g=>(From:g.Key.Entry,Cells:g.ToDictionary(c=>c.Field,c=>c.Value)))
            .Where(e=>_entry.ContainsKey(e.From)&&e.Cells.GetValueOrDefault("Método")>0)
            .Select(e=>(e.From,To:Index(e.Cells.GetValueOrDefault("Especie"),e.Cells.GetValueOrDefault("Forma")),Level:e.Cells.GetValueOrDefault("Nivel") is >0 and <=100 and var level?level:(int?)null)).Where(e=>e.To>0),seed);
    }
    private int Index(int species,int form)=>_index.TryGetValue((species,form),out int own)?own:_index.GetValueOrDefault((species,0));

    public (int Species,int Form) NotBefore(int species,int form,int level)=>Moved(species,form,i=>_stages.NotBefore(i,level));
    public (int Species,int Form) Middle(int species,int form)=>Moved(species,form,_stages.Middle);
    private (int Species,int Form) Moved(int species,int form,System.Func<int,int> move)
    {
        int at=Index(species,form);
        // A form that only looks different evolves as the first one.
        if(!_stages.Knows(at))at=Index(species,0);
        int to=move(at);return to==at?(species,form):_entry[to];
    }
}
