using System.IO;
using System.Text.Json.Nodes;
using pk3DS.Core.NDS;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Bdsp;
using ThreeDS.Progressive.Services.Nds;
using ThreeDS.Progressive.Services.Switch;

/// <summary>The template creator on a real DS game, Sword/Shield, Brilliant Diamond or Shining Pearl: its five kinds, its files and its recipe.</summary>
internal static partial class GameTemplateChecks
{
    internal static void Studio(string path,Action<bool,string> check)
    {
        string folder=Path.Combine(Path.GetTempPath(),"game-studio-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        try
        {
            void Ui(TemplateGame game){Exception? failed=null;var thread=new Thread(()=>{try{ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;var app=new ThreeDS.Progressive.App();app.InitializeComponent();Page(game,"Creador: ",check);}catch(Exception e){failed=e;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failed is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw();}
            if(path.EndsWith(".nds",StringComparison.OrdinalIgnoreCase)||BdspProjectAt(path))
            {
                NdsSession Open()=>path.EndsWith(".nds",StringComparison.OrdinalIgnoreCase)?NdsProject.Open(path,false):BdspSession.Open(path,null);
                Dictionary<string,int> Cells(NdsSession p,NdsSection s)=>p.Read(s).Where(c=>s!=NdsSection.FieldItems||c.Kind==NdsValueKind.Item).ToDictionary(c=>c.Key,c=>c.Value);
                using var p=Open();Creator(new NdsTemplateGame(p),p.Game+": ",folder,()=>Cells(p,NdsSection.Shops),()=>Cells(p,NdsSection.FieldItems),()=>p.Read(NdsSection.Moves).Concat(p.Read(NdsSection.Evolutions)).Concat(p.Read(NdsSection.Pokemon)).Select(c=>c.Value).ToArray(),check);
                Ui(new NdsTemplateGame(p));using var other=Open();other.ApplyGlobal(p.CaptureGlobal(),newSeeds:false);
                check(new[]{NdsSection.Shops,NdsSection.FieldItems,NdsSection.Moves,NdsSection.Evolutions,NdsSection.Pokemon}.All(s=>other.Read(s).Select(c=>c.Value).SequenceEqual(p.Read(s).Select(c=>c.Value))),p.Game+": the recipe repeats the five templates");
                var kept=other.Read(NdsSection.FieldItems).Select(c=>c.Value).ToArray();using var batch=Open();batch.ApplyGlobal(p.CaptureGlobal(),newSeeds:true);
                check(!batch.Read(NdsSection.FieldItems).Select(c=>c.Value).SequenceEqual(kept)&&batch.Read(NdsSection.Shops).Select(c=>c.Value).SequenceEqual(p.Read(NdsSection.Shops).Select(c=>c.Value)),p.Game+": another copy gets another deal with the same rules");
                return;
            }
            var sword=SwordShieldProject.Open(path);Dictionary<string,int> Shops(SwordShieldProject p)=>p.ReadData(SwordShieldDataSection.Shops).ToDictionary(c=>c.Key,c=>c.Value);
            Dictionary<string,int> World(SwordShieldProject p)=>p.ReadWorld(true).ToDictionary(c=>c.Key,c=>c.Value);int[] Rest(SwordShieldProject p)=>[..p.ReadData(SwordShieldDataSection.Moves).Concat(p.ReadData(SwordShieldDataSection.Evolutions)).Select(c=>c.Value),..p.Entries.SelectMany(e=>e.Values)];
            Creator(new SwitchTemplateGame(sword),"Espada: ",folder,()=>Shops(sword),()=>World(sword),()=>Rest(sword),check);
            Ui(new SwitchTemplateGame(sword));var again=SwordShieldProject.Open(path);again.ApplyGlobal(again.PreviewGlobal(sword.CaptureGlobal(),default,true));
            check(Shops(again).SequenceEqual(Shops(sword))&&World(again).SequenceEqual(World(sword))&&Rest(again).SequenceEqual(Rest(sword)),"Espada: the recipe repeats the five templates");
        }
        finally{Directory.Delete(folder,true);}
    }

    private static void Creator(TemplateGame game,string title,string folder,Func<Dictionary<string,int>> shops,Func<Dictionary<string,int>> field,Func<int[]> rest,Action<bool,string> check)
    {
        AuthoredTemplate With(string kind,params Dictionary<string,string>[] rows){var d=game.Create(kind);d.Rows=[..rows];game.Prepare(d);game.Canonicalize(d);game.Validate(d);return d;}
        string Id(string key,string label,AuthoredTemplate d)=>game.Choices(key,d)!.First(c=>c.Label.EndsWith(label,StringComparison.OrdinalIgnoreCase)).Value;
        var empty=game.Create("Moves");
        foreach(string kind in new[]{"Moves","Evolutions","Stats","Shops"})
        {
            var d=game.Create(kind);var numeric=game.Columns(kind).Where(c=>game.Choices(c,d) is null).ToArray();
            check(game.Columns(kind).Except(numeric).All(c=>game.Choices(c,d)!.Count>1&&game.Choices(c,d)!.Select(x=>x.Value).Distinct().Count()==game.Choices(c,d)!.Count),$"{title}{kind}: {game.Columns(kind).Count} columnas, {numeric.Length} de número");
        }
        // One of each table; a check leaves the game as it is.
        var before=rest();var native=game.Move(1);
        var moves=With("Moves",new Dictionary<string,string>{["Move"]="1",["Type"]=Id("Type",native.Type==1?"Normal":game.Choices("Type",empty)![2].Label,empty),["Category"]=native.Category.ToString(),["Power"]="77",["PP"]="7"});
        var evolution=With("Evolutions",new(){["Source"]="4",["Target"]="25",["Method"]="8",["Argument"]="80"},new(){["Source"]="1",["Target"]="2",["Method"]="4",["Level"]="12"});
        var stats=With("Stats",new Dictionary<string,string>{["Entry"]="25",["HP"]="99",["SPE"]="101"});
        foreach(var d in new[]{moves,evolution,stats})
        {
            var seen=game.Run(d,1,false);check(seen.Changes.Count>0&&rest().SequenceEqual(before),$"{title}{d.Kind} · comprobar no cambia nada: "+string.Join(" | ",seen.Changes.Take(4).Select(c=>$"{c.Name} {c.Field} {c.Before} → {c.After}")));
            // As a file and back, as CSV and as JSON.
            foreach(string type in new[]{".csv",".json"})
            {
                string file=Path.Combine(folder,d.Kind+type);d.Export(file,game.Columns(d.Kind));var read=game.Import(d.Kind,file);
                check(game.Run(read,1,false).Changes.SequenceEqual(seen.Changes),$"{title}{d.Kind} exporta e importa {type}");
            }
            var done=game.Run(d,1,true);check(done.Changes.SequenceEqual(seen.Changes)&&!rest().SequenceEqual(before)&&game.Run(d,1,false).Changes.Count==0,title+d.Kind+" se aplica y repetirlo no cambia nada");before=rest();
        }
        check(game.Move(1)==(native.Type,native.Category),title+"los valores de partida de un movimiento son los del proyecto abierto");
        // Shops: one place, and the same place twice is refused.
        var sold=shops();var places=game.Choices("Place",game.Create("Shops"))!.Skip(1).ToArray();var place=places.First(c=>sold[c.Value]==17||sold[c.Value]==4);string sells=sold[place.Value]==17?"18":"17";
        var shop=With("Shops",new Dictionary<string,string>{["Place"]=place.Value,["Item"]=sells});var one=game.Run(shop,1,true);
        check(one.Changes.Count==1&&shops()[place.Value]==int.Parse(sells)&&shops().Count(c=>c.Value!=sold[c.Key])==1,$"{title}tiendas: {place.Label} → {one.Changes[0].After}");
        check(Refused(()=>game.Run(With("Shops",new(){["Place"]=place.Value,["Item"]="17"},new(){["Place"]=place.Value,["Item"]="18"}),1,false)).Contains("mismo hueco")&&Refused(()=>game.Run(With("Shops",new Dictionary<string,string>{["Place"]="nada",["Item"]="17"}),1,false)).Length>0,title+"un hueco repetido o desconocido se rechaza");
        string saved=Path.Combine(folder,"shops.json");shop.Export(saved,game.Columns("Shops"));check(game.Run(game.Import("Shops",saved),1,false).Changes.Count==0,title+"el template de tiendas vuelve de su archivo");
        // Field items: only the allowed ones, never a forbidden one.
        var ground=field();int[] allowed=[..game.Catalogue.Where(i=>i.Id is 17 or 23 or 28).Select(i=>i.Id)];check(allowed.Length==3&&game.Catalogue.Count>100&&game.Catalogue.All(i=>i.Name.Length>0),$"{title}{game.Catalogue.Count} objetos en el catálogo");
        var items=game.Create("FieldItems");game.Prepare(items);check(items.Options.Count>0&&items.Options.Keys.All(k=>items.OptionLabels.ContainsKey(k)),title+"las opciones de objetos tienen nombre");
        items.BannedItems=[17];var free=game.Run(items,7,false);check(free.Changes.Count>50&&field().SequenceEqual(ground),$"{title}sin permitidos salen todos menos los prohibidos · {free.Changes.Count} cambios");string banned=game.Catalogue.First(i=>i.Id==17).Name;
        check(!free.Changes.Any(c=>c.After==banned),title+"un objeto prohibido no sale");
        items.AllowedItems=allowed;items.BannedItems=[];string list=Path.Combine(folder,"items.json");items.Export(list);var back=game.Import("FieldItems",list);check(back.AllowedItems.SequenceEqual(allowed)&&back.Options.SequenceEqual(items.Options),title+"el catálogo vuelve de su archivo");
        game.Run(back,7,true);var now=field();check(now.Count(c=>ground[c.Key]!=c.Value)>50&&now.Where(c=>ground[c.Key]!=c.Value).All(c=>allowed.Contains(c.Value)),title+"solo salen los permitidos");
        items.AllowedItems=[17];items.BannedItems=[17];check(Refused(()=>game.Run(items,7,false)).Length>0,title+"un objeto permitido y prohibido a la vez se rechaza");
        string foreign=Path.Combine(folder,"foreign.json");File.WriteAllText(foreign,new JsonObject{["Format"]="DefinitiveRandomizer.FieldItems.v1",["Generation"]=7,["AllowedItems"]=new JsonArray(17)}.ToJsonString());check(Refused(()=>game.Import("FieldItems",foreign)).Contains("otra generación"),title+"el catálogo de otra generación se rechaza");
        // A table written for a 3DS game works here.
        string ctr=Path.Combine(folder,"ctr.json");File.WriteAllText(ctr,new JsonObject{["Format"]="DefinitiveRandomizer.TemplateStudio.v1",["Kind"]="Moves",["Generation"]=7,["Game"]="Pokémon Ultrasol",["Rows"]=new JsonArray(new JsonObject{["Move"]="33",["Power"]="61",["BattlePatch"]="",["ZEffect"]=""})}.ToJsonString());
        var shared=game.Run(game.Import("Moves",ctr),1,false);check(shared.Changes.Count==1&&shared.Changes[0].After=="61",title+"una tabla de movimientos de 3DS sirve");
        foreach(string csv in new[]{"moves_gen6.csv","moves_gen7.csv"}){var made=game.Run(game.Import("Moves",Path.Combine(OptionalTemplates.ErisFolder,csv)),1,false);check(made.Changes.Count>=(csv.Contains("gen6")?26:40),$"{title}{csv} {made.Changes.Count} cambios · {made.Notes.Count} avisos");}
    }

    /// <summary>The page itself, off-screen: rows, choices and the two buttons.</summary>
    private static void Page(TemplateGame game,string title,Action<bool,string> check)
    {
        const System.Reflection.BindingFlags F=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;var view=new ThreeDS.Progressive.TemplateStudioView(game);
        T Field<T>(string name)=>(T)typeof(ThreeDS.Progressive.TemplateStudioView).GetField(name,F)!.GetValue(view)!;
        var rows=Field<System.Collections.ObjectModel.ObservableCollection<ThreeDS.Progressive.TemplateStudioRow>>("_rows");var grid=Field<System.Windows.Controls.DataGrid>("_grid");
        typeof(ThreeDS.Progressive.TemplateStudioView).GetMethod("AddRow",F)!.Invoke(view,null);rows[0]["Move"]="1";
        check(rows[0]["Type"]==game.Move(1).Type.ToString()&&rows[0]["Category"]==game.Move(1).Category.ToString()&&grid.Columns.Count==game.Columns("Moves").Count,title+"elegir un movimiento completa su tipo y su categoría");
        check(rows[0].BattleChoices.Count==0&&!grid.Columns.Any(c=>(string)c.Header is "BattlePatch"),title+"no ofrece mecánicas del código de 3DS");
    }
}
