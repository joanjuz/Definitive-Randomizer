using System.IO;
using pk3DS.Core.Structures;
namespace ThreeDS.Progressive.Services;

/// <summary>One value of a game that a template may change.</summary>
internal sealed record TemplateCell(string Key,int Value,int Min,int Max);

/// <summary>What a template asks of a game: the values to write and, apart, what this game cannot take.</summary>
internal sealed class TemplateEdits
{
    internal Dictionary<string,int> Edits {get;}=[];
    internal List<string> Notes {get;}=[];
    internal void Set(TemplateCell? cell,int value,string name,string field)
    {
        if(cell is null)return;
        if(value<cell.Min||value>cell.Max){Notes.Add($"{name} · {field}: este juego no admite el valor {value}.");return;}
        if(value==cell.Value)Edits.Remove(cell.Key);else Edits[cell.Key]=value;
    }
}

/// <summary>
/// The 3DS templates of moves, evolutions and stats for DS, Sword/Shield, Brilliant Diamond and Shining Pearl. A template only says which
/// values to write: the game writes them as a manual edit, so its history, recipe and profile keep them. What a game does not have (a move
/// that came later, the Fairy type, a mechanic that lives in the 3DS code) is left out and said.
/// </summary>
internal static class CellTemplates
{
    private static readonly (string Local,string Label)[] Basic=[("Type","tipo"),("Category","categoría"),("Power","potencia"),("Accuracy","precisión"),("PP","PP"),("Priority","prioridad")];
    // Diamond, Pearl, Platinum, HeartGold and SoulSilver keep other numbers for the same things.
    private static readonly int[] Gen4Categories=[2,0,1],Gen4Targets=[0,512,256,1024,8,4,32,16,-1,2,64,128,32,1];
    private static readonly Dictionary<int,int> Gen4Flags=new(){[0]=0,[3]=1,[4]=2,[5]=3,[6]=4};

    internal static TemplateEdits Moves(IEnumerable<MoveTemplates.MovePatchRow> rows,Func<int,string,TemplateCell?> cell,Func<int,string> name,string[] types,int maxEffect,bool gen4=false)
    {
        var result=new TemplateEdits();
        // Diamond has the unknown type at 9, so Fire and the ones after it are one number later there.
        string[] shared=gen4?[..types.Where((_,i)=>i!=9)]:types;var applier=new MoveTemplateApplier(7,shared);
        var missing=new List<string>();int mechanics=0,descriptions=0,z=0;var effectless=new List<string>();
        foreach(var row in rows)
        {
            if(cell(row.Move,"Power") is null){missing.Add(row.Move.ToString(System.Globalization.CultureInfo.InvariantCulture));continue;}
            if(row.KingShieldAttackMinusOne||!string.IsNullOrWhiteSpace(row.BattlePatch)&&!row.BattlePatch.Equals("None",StringComparison.OrdinalIgnoreCase))mechanics++;
            if(!string.IsNullOrWhiteSpace(row.InGameDescription))descriptions++;
            byte[] before=new byte[0x28];int Now(string local)=>cell(row.Move,local)?.Value??0;
            for(int i=0;i<Basic.Length;i++)before[i switch{0=>0,1=>2,_=>i+1}]=unchecked((byte)To3ds(Basic[i].Local,Now(Basic[i].Local)));
            foreach(var f in MoveField.All)if(!gen4)f.Write(before,Now(f.Local));
            byte[] after=(byte[])before.Clone();applier.Apply(after,row);if(after[0x1E]!=0||after[0x1F]!=0||after[0x20]!=0||after[0x21]!=0)z++;
            for(int i=0;i<Basic.Length;i++)
            {
                int at=i switch{0=>0,1=>2,_=>i+1};if(before[at]==after[at])continue;
                int value=From3ds(Basic[i].Local,i==5?unchecked((sbyte)after[at]):after[at]);result.Set(cell(row.Move,Basic[i].Local),value,name(row.Move),Basic[i].Label);
            }
            bool lost=false;
            foreach(var f in MoveField.All)
            {
                int value=f.Read(after);if(value==f.Read(before)&&!(gen4&&f.Local=="Effect"&&row.Effect.HasValue))continue;
                if(f.Local=="Effect"&&value>maxEffect){result.Notes.Add($"{name(row.Move)} · {f.Label}: este juego no tiene la secuencia {value}.");continue;}
                if(gen4&&(f.Local.EndsWith("Percent",StringComparison.Ordinal)||f.Local=="Flinch"))continue;
                if(gen4&&!Gen4(f,ref value)){lost=true;continue;}
                string local=gen4&&f.IsFlag?"Flag"+Gen4Flags[f.Shift]:f.Local;
                var target=cell(row.Move,local);if(target is null){result.Notes.Add($"{name(row.Move)} · {f.Label}: este juego no tiene ese dato.");continue;}
                result.Set(target,value,name(row.Move),f.Label);
            }
            // One chance for whatever the effect does.
            if(gen4&&(row.InflictChance??row.Flinch??row.UserStatChance??row.TargetStatChance??row.Stat1Chance) is {} chance)result.Set(cell(row.Move,"InflictPercent"),chance,name(row.Move),"probabilidad de efecto");
            if(gen4&&(row.ClearFlags||row.UnsetFlags is {Length:>0}))
            {
                byte[] all=new byte[0x28];foreach(var f in MoveField.All.Where(f=>f.IsFlag))f.Write(all,1);applier.Apply(all,row);
                foreach(var f in MoveField.All.Where(f=>f.IsFlag&&f.Read(all)==0&&Gen4Flags.ContainsKey(f.Shift)))result.Set(cell(row.Move,"Flag"+Gen4Flags[f.Shift]),0,name(row.Move),f.Label);
            }
            if(lost)effectless.Add(name(row.Move));
        }
        if(missing.Count>0)result.Notes.Add($"Movimientos que no están en este juego: {string.Join(", ",missing)}.");
        if(effectless.Count>0)result.Notes.Add("En este juego los golpes, el estado, el retroceso y los cambios de estadísticas de un movimiento los decide su «Secuencia de efecto»: esas columnas no se aplican a "+string.Join(", ",effectless)+".");
        if(mechanics>0)result.Notes.Add($"{mechanics} filas piden además una mecánica del código de combate de 3DS, que aquí no existe: solo se aplican sus datos.");
        if(z>0)result.Notes.Add("Los efectos Z solo existen en Sol/Luna y Ultra.");
        if(descriptions>0)result.Notes.Add($"{descriptions} filas traen una descripción nueva: escríbela en «Textos», aquí no se cambia.");
        return result;

        int To3ds(string local,int value)=>!gen4?value:local switch{"Type"=>value==9?255:value>9?value-1:value,"Category"=>Array.IndexOf(Gen4Categories,value),"Accuracy"=>value==0?101:value,_=>value};
        int From3ds(string local,int value)=>!gen4?value:local switch{"Type"=>value>=9?value+1:value,"Category"=>value is >=0 and <=2?Gen4Categories[value]:value,"Accuracy"=>value==101?0:value,_=>value};
        static bool Gen4(MoveField f,ref int value)
        {
            if(f.IsFlag)return Gen4Flags.ContainsKey(f.Shift);
            if(f.Local=="Target"){value=value<Gen4Targets.Length?Gen4Targets[value]:-1;return value>=0;}
            return f.Local=="Effect";
        }
    }

    /// <summary>Adds or updates routes and keeps the others, as the 3DS template. <paramref name="slots"/> is how many a species has.</summary>
    internal static TemplateEdits Evolutions(IEnumerable<EvolutionTemplates.Row> rows,Func<int,string,TemplateCell?> cell,Func<int,string> name,int slots,Func<int,int> method,Func<int,bool> present)
    {
        var result=new TemplateEdits();var missing=new List<string>();
        foreach(var group in rows.GroupBy(r=>r.Source))
        {
            var state=Enumerable.Range(0,slots).Where(i=>cell(group.Key,$"E{i}.Method") is not null).Select(i=>(Method:cell(group.Key,$"E{i}.Method")!.Value,Param:cell(group.Key,$"E{i}.Param")!.Value,Species:cell(group.Key,$"E{i}.Species")!.Value)).ToArray();
            foreach(var row in group)
            {
                string route=$"{Name(row.Source)} → {Name(row.Target)}";
                if(state.Length==0||!present(row.Source)||!present(row.Target)){missing.Add(route);continue;}
                int way=method(row.Method);if(way<0||way>cell(group.Key,"E0.Method")!.Max){result.Notes.Add($"{route}: este juego no tiene el método {row.Method}.");continue;}
                if(row.Form>0){result.Notes.Add(route+": este juego no guarda la forma de la evolución.");continue;}
                int param=row.Argument>0?row.Argument:row.Level;
                int slot=Array.FindIndex(state,e=>e.Species==row.Target&&e.Method==way&&(row.Method!=8||e.Param==param));if(slot<0)slot=Array.FindIndex(state,e=>e.Method==0);
                if(slot<0)throw new InvalidDataException($"{Name(row.Source)} ya tiene sus {state.Length} rutas ocupadas. No se sobrescribió ninguna evolución.");
                state[slot]=(way,param,row.Target);
            }
            for(int i=0;i<state.Length;i++)
            {
                result.Set(cell(group.Key,$"E{i}.Method"),state[i].Method,Name(group.Key),"método");result.Set(cell(group.Key,$"E{i}.Param"),state[i].Param,Name(group.Key),"parámetro");
                result.Set(cell(group.Key,$"E{i}.Species"),state[i].Species,Name(group.Key),"especie");
            }
        }
        if(missing.Count>0)result.Notes.Add("Evoluciones con especies que no están en este juego: "+string.Join(", ",missing)+".");
        return result;
        string Name(int species)=>name(species) is {Length:>0} n?n:"#"+species;
    }

    /// <summary>
    /// Base stats by species. The number of a form is another one in each game, so a table only reaches the forms of the game it was made for.
    /// </summary>
    internal static TemplateEdits Stats(IEnumerable<PokemonStatTemplates.PokemonStatPatchRow> rows,Func<int,string,TemplateCell?> cell,Func<int,string> name,Func<int,bool> allowed)
    {
        var result=new TemplateEdits();var missing=new List<int>();
        foreach(var row in rows)
        {
            if(!allowed(row.Entry)||cell(row.Entry,"HP") is null){missing.Add(row.Entry);continue;}
            foreach(var (field,value) in new[]{("HP",row.HP),("ATK",row.ATK),("DEF",row.DEF),("SPA",row.SPA),("SPD",row.SPD),("SPE",row.SPE)})if(value is {} v)result.Set(cell(row.Entry,field),v,name(row.Entry),field);
        }
        if(missing.Count>0)result.Notes.Add("Pokémon o formas que no se aplican en este juego: "+string.Join(", ",missing)+".");
        return result;
    }
}
