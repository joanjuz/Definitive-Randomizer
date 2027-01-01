using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using pk3DS.Core.BDSP;
using pk3DS.Core.Maps;
using pk3DS.Core.NDS;
using ThreeDS.Progressive;
using ThreeDS.Progressive.Services.Bdsp;
using ThreeDS.Progressive.Services.Nds;

/// <summary>The map editor of Brilliant Diamond and Shining Pearl on a real extraction, which is only read: what it shows, each kind of change, the mod, the recipe and the analysis.</summary>
internal static class BdspMapChecks
{
    internal static void Run(BdspSession game,string output,Action<bool,string> C)
    {
        var p=game.Clean();var maps=new BdspMapBackend(p.Data);
        C(maps.Zones.Count>600,"Maps_Zones "+maps.Zones.Count);
        int people=0,blocked=0,outside=0,warps=0,triggers=0;
        foreach(var z in maps.Zones)
        {
            var events=maps.ZoneEvents(z.Id);people+=events.Count(e=>e.Kind==MapEventKind.Npc);outside+=events.Count(e=>e.Kind==MapEventKind.Npc&&!e.Placed);warps+=events.Count(e=>e.Kind==MapEventKind.Warp);triggers+=events.Count(e=>e.Kind==MapEventKind.Trigger);
            var ground=p.Data.Ground(z.Id)!;blocked+=events.Count(e=>e.Kind==MapEventKind.Npc&&e.Placed&&p.Data.GroundAt(ground,(int)e.X,(int)e.Y)is{} c&&c/1000==178);
            if(maps.Layout(z.Id).Blocks.Count(b=>b>=0)==0)C(false,"Maps_EmptyZone "+z.Name);
        }
        // Where the people are says whether the ground is read the right way round.
        C(people>2500&&outside<people/20&&blocked<people/20&&warps>700&&triggers>50,$"Maps_Events {people} visibles, {outside} fuera del suelo, {blocked} sobre vacío, {warps} entradas, {triggers} activadores");
        string first=Print(p);
        // One of each: a trainer that looks to another side and further, somebody who moves, a nurse and ground with wild Pokémon in a zone that has none.
        var watcher=maps.Zones.SelectMany(z=>maps.ZoneEvents(z.Id).Select(e=>(Zone:z.Id,Event:e,View:maps.View(z.Id,e.Kind,e.Index)))).First(x=>x.View is{Sight:>0,FacingWritable:true}&&x.Event.Label.StartsWith("Entrenador",StringComparison.Ordinal));
        double turned=(watcher.View!.Facing+90)%360;
        C(maps.ValidateView(watcher.Zone,watcher.Event.Kind,watcher.Event.Index,turned,7).Allowed&&!maps.ValidateView(watcher.Zone,watcher.Event.Kind,watcher.Event.Index,45,7).Allowed&&!maps.ValidateView(watcher.Zone,watcher.Event.Kind,watcher.Event.Index,turned,99).Allowed,"Maps_LooksAreChecked");
        void Apply(IReadOnlyDictionary<string,int> edits){p.Apply(p.PreviewEdits(NdsSection.Maps,edits));maps=new BdspMapBackend(p.Data);}
        Apply(maps.Look(watcher.Zone,watcher.Event.Index,turned,7));
        C(maps.View(watcher.Zone,watcher.Event.Kind,watcher.Event.Index) is{Sight:7} v&&v.Facing==turned,"Maps_ATrainerLooks "+watcher.Event.Label);
        var (zone,who,to)=maps.Zones.SelectMany(z=>maps.ZoneEvents(z.Id).Where(e=>e.Kind==MapEventKind.Npc).SelectMany(e=>new[]{(1,0),(0,1),(-1,0),(0,-1)}.Select(d=>(z.Id,e,((int)e.X+d.Item1,(int)e.Y+d.Item2))))).First(x=>maps.ValidateMove(x.Id,x.e.Kind,x.e.Index,x.Item3.Item1,x.Item3.Item2).Allowed);
        Apply(maps.Move(zone,who.Index,to.Item1,to.Item2));var moved=maps.ZoneEvents(zone)[who.Index];
        C(moved.X==to.Item1&&moved.Y==to.Item2&&moved.Label==who.Label,"Maps_SomebodyMoves "+who.Label);
        var wall=Cells(maps,zone).First(c=>p.Data.Blocks(p.Data.GroundAt(p.Data.Ground(zone)!,c.X,c.Y)!.Value));
        C(!maps.ValidateMove(zone,MapEventKind.Npc,who.Index,wall.X,wall.Y).Allowed&&Refused(()=>maps.Move(zone,who.Index,wall.X,wall.Y)),"Maps_NobodyStandsOnAWall");
        // Jubilife City: outside, without wild Pokémon.
        const int city=0;
        var free=maps.PaintableCells(city).Where(c=>maps.ValidateAddNurse(city,c.X,c.Y,180).Allowed).Take(5).ToArray();
        int before=maps.ZoneEvents(city).Count(e=>e.Kind==MapEventKind.Npc);
        Apply(maps.Nurse(city,free[0].X,free[0].Y,180));
        C(maps.ZoneEvents(city).Count(e=>e.Kind==MapEventKind.Npc)==before+1&&maps.ZoneEvents(city).Single(e=>e.Label=="Enfermera añadida") is var nurse&&nurse.X==free[0].X&&nurse.Y==free[0].Y&&!maps.ValidateAddNurse(city,free[0].X,free[0].Y,0).Allowed,"Maps_ANurseIsAdded "+city);
        C(maps.RequiresTableSource(city)&&!maps.ValidateCatchCells(city,free[1..],null).Allowed,"Maps_AZoneWithoutWildPokemonNeedsThem");
        int source=maps.EncounterSources[0].Id;Apply(maps.Paint(city,free[1..],source));
        C(maps.HasEncounterTable(city)&&maps.EncounterCells(city).Order().SequenceEqual(free[1..].Order())&&!maps.PaintableCells(city).Contains(free[1]),"Maps_ACatchZone");
        C(p.Read(NdsSection.Encounters).Count>game.Read(NdsSection.Encounters).Count,"Maps_TheCopiedWildPokemonCanBeEdited");
        var route=maps.Zones.First(z=>maps.HasEncounterTable(z.Id)&&z.Id!=city&&maps.EncounterCells(z.Id).Count>50&&maps.PaintableCells(z.Id).Count>50);var some=maps.PaintableCells(route.Id).Take(3).ToArray();
        Apply(maps.Paint(route.Id,some,null));C(some.All(c=>maps.EncounterCells(route.Id).Contains(c)),"Maps_ARouteGetsMore "+route.Name);
        var shared=maps.Zones.First(z=>p.Data.Ground(z.Id)!.Shared);C(maps.PaintableCells(shared.Id).Count==0&&Refused(()=>p.PreviewEdits(NdsSection.Maps,new Dictionary<string,int>{[shared.Id+":T5.5"]=2})),"Maps_SharedGroundIsNotPainted");
        C(Refused(()=>p.PreviewEdits(NdsSection.Maps,new Dictionary<string,int>{["0:Q1.1"]=1}))&&Refused(()=>p.PreviewEdits(NdsSection.Maps,new Dictionary<string,int>{["0:X#1.X"]=1})),"Maps_UnknownKeysAreRefused");
        // The mod has the changes, and its recipe and its analysis give the same.
        string made=Print(p),folder=Path.Combine(output,"mod");p.Export(folder,false);var read=game.OpenOver(folder);
        string back=Print(read),still=Print(game);C(back==made&&still==first,"Maps_TheModReadsAsTheProject"+Where(back,made)+Where(still,first));
        var again=game.Clean();again.ApplyGlobal(BdspSession.ReadGlobal(Path.Combine(folder,BdspSession.RecipeName)),false);C(Same(again,p),"Maps_TheRecipeGivesTheSameFiles");
        using(var analysis=new NdsRomAnalysis(game.Clean(),folder))
        {
            var part=analysis.Run().Parts.Single(x=>x.Key=="maps");var copy=game.Clean();foreach(var op in part.Exact)copy.Apply(copy.Replay(op));
            C(part.Excluded.Count==0&&Print(copy)==made,$"Maps_TheAnalysisRepeatsThem {part.Values} {string.Join(" | ",part.Excluded.Take(3))}");
        }
        p.Undo();C(!new BdspMapBackend(p.Data).EncounterCells(route.Id).Contains(some[0]),"Maps_Undo");
        // The page: a change from the panel goes to the history.
        int records=p.History.Count;var view=new Map3dsEditorView(new BdspMapBackend(p.Data),Map3dsMover.For(p,()=>{}));Directory.CreateDirectory(output);
        foreach(int show in new[]{route.Id,city,zone})
        {
            view.ShowZone(show);Layout(view,1440,900);view.Canvas.Fit();Layout(view,1440,900);
            if(show==city){view.ShowNursePanel();view.NurseX!.Text=free[4].X.ToString();view.NurseY!.Text=free[4].Y.ToString();view.PreviewNurse();Layout(view,1440,900);}
            var image=new RenderTargetBitmap(1440,900,96,96,PixelFormats.Pbgra32);image.Render(view);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using var file=File.Create(Path.Combine(output,$"mapa-{show}.png"));png.Save(file);
        }
        view.ShowZone(watcher.Zone);var item=(System.Windows.Controls.ListBoxItem)view.EventList.Items[watcher.Event.Index];view.EventList.SelectedItem=item;Layout(view,1440,900);
        view.ViewSight!.Text="3";C(view.PreviewView((MapEventView)item.Tag)&&view.SaveView()&&p.History.Count==records+1&&p.History[^1].Action.StartsWith("Mapas · ",StringComparison.Ordinal),"Maps_ThePanelSavesInTheHistory "+view.Status.Text);
    }

    private static IEnumerable<(int X,int Y)> Cells(BdspMapBackend maps,int zone){var l=maps.Layout(zone);for(int b=0;b<l.Blocks.Count;b++)if(l.Blocks[b]>=0)for(int i=0;i<1024;i++)yield return(b%l.Width*32+i%32,b/l.Width*32+i/32);}
    private static string Print(BdspSession p)
    {
        var maps=new BdspMapBackend(p.Data);
        return string.Join(",",p.Read(NdsSection.Maps).Select(c=>c.Key+"="+c.Value))+string.Join(",",p.Read(NdsSection.Encounters).Select(c=>c.Key+"="+c.Value))+string.Join("|",maps.Zones.Where(z=>!p.Data.Ground(z.Id)!.Shared).Select(z=>z.Id+":"+maps.EncounterCells(z.Id).Count));
    }
    private static string Where(string a,string b){if(a==b)return "";int i=0;while(i<Math.Min(a.Length,b.Length)&&a[i]==b[i])i++;return $" [{a[Math.Max(0,i-60)..Math.Min(a.Length,i+40)]} / {b[Math.Max(0,i-60)..Math.Min(b.Length,i+40)]}]";}
    private static bool Same(BdspSession a,BdspSession b){var (x,y)=(a.Data.ChangedFiles(),b.Data.ChangedFiles());return x.Count==y.Count&&x.All(f=>y.TryGetValue(f.Key,out var o)&&o.AsSpan().SequenceEqual(f.Value));}
    private static bool Refused(Action a){try{a();return false;}catch(Exception e)when(e is ArgumentException or InvalidOperationException){return true;}}
    private static void Layout(FrameworkElement content,double w,double h){content.Measure(new System.Windows.Size(w,h));content.Arrange(new Rect(0,0,w,h));content.UpdateLayout();UiPump.Idle();content.UpdateLayout();UiPump.Idle();}
}
