using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using pk3DS.Core.Maps;
using pk3DS.Core.NX;
using ThreeDS.Progressive;
using ThreeDS.Progressive.Services.Switch;

/// <summary>The map editor of Sword and Shield on a real extraction, which is only read: what it shows, each kind of change, the recipe, the analysis and the page.</summary>
internal static class SwitchMapChecks
{
    internal static void Real(string root,string output,Action<bool,string> check)
    {
        var project=SwordShieldProject.Open(root);project.OwnCopy=true;project.UndoEnabled=true;string before=project.RevisionHash;var maps=project.Maps();
        int trainers=0,named=0,people=0,doors=0,onGround=0,walled=0,movable=0;var clock=System.Diagnostics.Stopwatch.StartNew();double slowest=0;string slow="";
        foreach(var zone in maps.Zones)
        {
            double at=clock.Elapsed.TotalSeconds;var events=maps.ZoneEvents(zone.Id);var layout=maps.Layout(zone.Id);double took=clock.Elapsed.TotalSeconds-at;if(took>slowest)(slowest,slow)=(took,zone.Name);
            foreach(var e in events)
            {
                if(e.Label.StartsWith("Entrenador",StringComparison.Ordinal)){trainers++;if(e.Label.Length>15)named++;}
                if(e.Kind==MapEventKind.Warp)doors++;if(e.Kind!=MapEventKind.Npc||!e.Placed)continue;people++;
                int s=layout.BlockCells;uint cell=maps.Cells(layout.BlockAt((int)e.X/s,(int)e.Y/s))!.Cells[(int)e.Y%s*s+(int)e.X%s];if((cell&0xFFFF)!=0)onGround++;if((cell&SwordShieldGround.WallBit)!=0)walled++;
            }
        }
        check(maps.Zones.Count>200&&trainers==91&&named==91&&doors>300&&people>1800,$"Maps_Events {maps.Zones.Count} zonas, {trainers} entrenadores, {people} personajes y objetos, {doors} puertas; la zona más lenta tarda {slowest:0.0} s ({slow})");
        // Where people stand says whether the ground is read the right way round.
        check(onGround>people*8/10&&walled<onGround/4,$"Maps_PeopleStandOnTheGround {onGround} de {people}, {walled} en casillas con pared");
        var cells=project.ReadData(SwordShieldDataSection.Maps);movable=cells.Count(c=>c.Field=="X");check(movable>2000&&cells.Count(c=>c.Field=="Alcance")>85,$"Maps_Cells {cells.Count}, {movable} se mueven");
        void Apply(IReadOnlyList<SwordShieldDataEdit> edits){project.ApplyData(project.PreviewData(SwordShieldDataSection.Maps,edits));maps=project.Maps();}
        // A trainer looks elsewhere and further; somebody moves; one that has a zero coordinate gets a value (the table has to grow).
        var watcher=maps.Zones.SelectMany(z=>maps.ZoneEvents(z.Id).Select(e=>(Zone:z.Id,Event:e,View:maps.View(z.Id,e.Kind,e.Index)))).First(x=>x.View is{Sight:>0,FacingWritable:true});double turned=Math.Round((watcher.View!.Facing+90)%360);
        Apply(maps.Look(watcher.Zone,watcher.Event.Index,turned,9));check(maps.View(watcher.Zone,MapEventKind.Npc,watcher.Event.Index) is{Sight:9} v&&Math.Abs(v.Facing-turned)<1&&!maps.ValidateView(watcher.Zone,MapEventKind.Npc,watcher.Event.Index,turned,99).Allowed,"Maps_ATrainerLooks "+watcher.Event.Label);
        (int Zone,MapEventView Who,int X,int Y) Step(Func<MapEventView,bool> wanted)=>maps.Zones.SelectMany(z=>maps.ZoneEvents(z.Id).Where(e=>e.Kind==MapEventKind.Npc&&wanted(e)).SelectMany(e=>new[]{(2,0),(0,2),(-2,0),(0,-2)}.Select(d=>(z.Id,e,(int)e.X+d.Item1,(int)e.Y+d.Item2)))).First(x=>maps.ValidateMove(x.Id,x.e.Kind,x.e.Index,x.Item3,x.Item4).Allowed);
        foreach(string kind in new[]{"Entrenador","Personaje","Objeto del suelo","Otra posición"})
        {
            var (zone,who,x,y)=Step(e=>e.Label.StartsWith(kind,StringComparison.Ordinal)&&e.Index!=watcher.Event.Index);int others=project.ReadData(SwordShieldDataSection.Maps).Sum(c=>c.Value);
            Apply(maps.Move(zone,who.Index,x,y));var moved=maps.ZoneEvents(zone)[who.Index];check(moved.X==x&&moved.Y==y&&moved.Label==who.Label,$"Maps_Moves {who.Label}: {who.X:0},{who.Y:0} → {x},{y}");
        }
        var still=project.ReadData(SwordShieldDataSection.Maps,null).First(c=>c.Field=="Giro"&&c.Value==0&&c.Key!=cells[0].Key);var pack=project.CurrentFile(SwordShieldGameplay.PlacementPath)!;int items=project.ReadWorld(true).Count;
        Apply([new(still.Key,90)]);check(project.ReadData(SwordShieldDataSection.Maps).Single(c=>c.Key==still.Key).Value==90&&project.CurrentFile(SwordShieldGameplay.PlacementPath)!.Length>pack.Length&&project.ReadWorld(true).Count==items,"Maps_AZeroGetsAValue and the items of the ground are still read");
        var last=maps.Zones[^1];check(!maps.ValidateMove(watcher.Zone,MapEventKind.Npc,watcher.Event.Index,0,0).Allowed&&Refused(()=>project.PreviewData(SwordShieldDataSection.Maps,[new(still.Key+"x",1)]))&&Refused(()=>project.PreviewData(SwordShieldDataSection.Maps,[new(still.Key,9999)])),"Maps_BadPlacesAreRefused");
        // Recipe, mod and analysis.
        string made=project.RevisionHash;var recipe=project.CaptureGlobal();Directory.CreateDirectory(output);string mod=Path.Combine(output,"mod");var exported=project.Export(mod);
        byte[] placed=project.CurrentFile(SwordShieldGameplay.PlacementPath)!;
        using(var analysis=new SwitchRomAnalysis(root,exported.Folder)){var part=analysis.Run().Parts.Single(p=>p.Key=="maps");check(part.Excluded.Count==0&&part.Values>=12,$"Maps_Analysis {part.Values} valores {string.Join(" | ",part.Excluded.Take(3))}");}
        while(project.CanUndo)project.Undo();check(project.RevisionHash==before&&!project.HasChanges,"Maps_Undo");
        project.ApplyGlobal(project.PreviewGlobal(recipe,default,true));check(project.RevisionHash==made&&project.CurrentFile(SwordShieldGameplay.PlacementPath)!.AsSpan().SequenceEqual(placed),"Maps_TheRecipeGivesTheSame");while(project.CanUndo)project.Undo();
        // The page.
        var view=new Map3dsEditorView(project.Maps(),Map3dsMover.For(project,()=>{}));int n=project.DataHistory.Count;
        foreach(var zone in new[]{maps.Zones.First(z=>z.Name.Contains("(a_0101)")),maps.Zones.First(z=>z.Name.Contains("pc0101)")),maps.Zones.First(z=>z.Id==watcher.Zone)})
        {
            view.ShowZone(zone.Id);Layout(view);view.Canvas.Fit();Layout(view);var image=new RenderTargetBitmap(1440,900,96,96,PixelFormats.Pbgra32);image.Render(view);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using var file=File.Create(Path.Combine(output,$"mapa-{zone.Id}.png"));png.Save(file);
        }
        var item=(System.Windows.Controls.ListBoxItem)view.EventList.Items[watcher.Event.Index];view.EventList.SelectedItem=item;Layout(view);view.ViewSight!.Text="3";
        check(view.PreviewView((MapEventView)item.Tag)&&view.SaveView()&&project.DataHistory.Count==n+1,"Maps_ThePanelSavesInTheHistory "+view.Status.Text);
    }
    private static bool Refused(Action a){try{a();return false;}catch(Exception e)when(e is ArgumentException or InvalidOperationException or InvalidDataException){return true;}}
    private static void Layout(FrameworkElement content){content.Measure(new System.Windows.Size(1440,900));content.Arrange(new Rect(0,0,1440,900));content.UpdateLayout();UiPump.Idle();content.UpdateLayout();UiPump.Idle();}
}
