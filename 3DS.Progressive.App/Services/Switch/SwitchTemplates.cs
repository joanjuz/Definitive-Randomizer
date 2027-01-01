using System.IO;
using pk3DS.Core.NX;
using pk3DS.Core.Structures;
namespace ThreeDS.Progressive.Services.Switch;

/// <summary>The CSV templates of 3DS for Sword/Shield.</summary>
internal static class SwitchTemplates
{
    internal static readonly string[] Types=["Normal","Lucha","Volador","Veneno","Tierra","Roca","Bicho","Fantasma","Acero","Fuego","Agua","Planta","Eléctrico","Psíquico","Hielo","Dragón","Siniestro","Hada"];
    private static readonly Dictionary<string,string> Labels=new(MoveField.All.Select(f=>KeyValuePair.Create(f.Local,f.Label)))
        {["Type"]="Tipo",["Category"]="Categoría",["Power"]="Potencia",["Accuracy"]="Precisión",["PP"]="PP",["Priority"]="Prioridad"};

    internal static TemplateEdits Moves(SwordShieldProject project,string path,IReadOnlySet<int>? scope=null)
    {
        if(string.IsNullOrWhiteSpace(path))throw new ArgumentException("Elige el CSV que quieres aplicar.");
        var cells=project.ReadData(SwordShieldDataSection.Moves).ToDictionary(c=>(c.Entry,c.Field));string Name(int m){try{return project.MoveName(m);}catch(Exception e)when(e is ArgumentException or InvalidDataException or IndexOutOfRangeException or KeyNotFoundException){return "#"+m;}}
        var rows=MoveTemplates.LoadMovePatches(Path.GetFullPath(path),Enumerable.Range(0,827).Select(Name).ToArray()).Where(r=>scope is null||scope.Contains(r.Move)||!cells.ContainsKey((r.Move,"Tipo"))).ToArray();
        if(!rows.Any(r=>cells.ContainsKey((r.Move,"Tipo"))))throw new InvalidDataException("No hay filas del template dentro del alcance elegido.");
        return CellTemplates.Moves(rows,(move,local)=>cells.TryGetValue((move,Labels[local]),out var c)?new(c.Key,c.Value,c.Min,c.Max):null,Name,Types,cells.Values.Where(c=>c.Field==Labels["Effect"]).Max(c=>c.Value));
    }

    /// <summary>Base stats by the entry of the Pokémon table, so a form has its own row. The edits are «entry:field».</summary>
    internal static TemplateEdits Stats(SwordShieldProject project,string path)
    {
        var entries=project.Entries.Where(e=>e.Present&&e.Species>0).ToDictionary(e=>e.Index);string[] names=new string[2048];Array.Fill(names,"");
        foreach(var e in entries.Values.Where(e=>e.Form==0&&e.Index<names.Length))names[e.Index]=e.Name;
        var rows=PokemonStatTemplates.Load(Path.GetFullPath(path),names);if(rows.Length==0)throw new InvalidDataException("El template no contiene estadísticas.");
        SwordShieldField Field(string stat)=>stat switch{"HP"=>SwordShieldField.HP,"ATK"=>SwordShieldField.Attack,"DEF"=>SwordShieldField.Defense,"SPA"=>SwordShieldField.SpecialAttack,"SPD"=>SwordShieldField.SpecialDefense,_=>SwordShieldField.Speed};
        return CellTemplates.Stats(rows,(entry,stat)=>entries.TryGetValue(entry,out var e)?new(entry+":"+Field(stat),e.Values[(int)Field(stat)],1,255):null,entry=>entries[entry].Name,entries.ContainsKey);
    }
}
