using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>
/// Read-only timings of a real 3DS extraction: opening it, loading each editor and preparing a randomization with a fixed seed. The
/// SHA-256 of every prepared file is printed, so two builds can be compared: an optimization must not change a single byte.
/// </summary>
internal static class PerformanceProbe
{
    internal static void Run(string root,string? only)
    {
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        var watch=Stopwatch.StartNew();
        var session=GameProjectSession.Open(root,false);
        Console.WriteLine($"TIEMPO abrir {watch.ElapsedMilliseconds} ms");
        foreach(var (key,_,create) in GlobalEditorTemplateBridge.Editors(session))
        {
            if(only is not null&&!only.Split(',').Contains(key))continue;
            long allocated=GC.GetTotalAllocatedBytes();watch.Restart();
            IProjectEditor editor;
            try{editor=create();}
            catch(Exception e)when(e is InvalidDataException or NotSupportedException or IOException){Console.WriteLine($"{key}: {e.Message}");continue;}
            Console.WriteLine($"TIEMPO {key} cargar {watch.ElapsedMilliseconds} ms · {(GC.GetTotalAllocatedBytes()-allocated)>>20} MB reservados");
            var options=EditorValues.Flatten(editor.RandomOptions);int[] scope=editor.Entries.Select(e=>e.Id).ToArray();
            allocated=GC.GetTotalAllocatedBytes();watch.Restart();
            EditorProposal proposal;OperationSeeds.Fixed=20261226;
            try{proposal=editor.Preview(options,scope);}
            catch(Exception e)when(e is InvalidDataException or NotSupportedException or IOException or InvalidOperationException or ArgumentException){Console.WriteLine($"{key}: {e.Message}");continue;}
            finally{OperationSeeds.Fixed=null;}
            Console.WriteLine($"TIEMPO {key} preparar {watch.ElapsedMilliseconds} ms · {(GC.GetTotalAllocatedBytes()-allocated)>>20} MB reservados · {proposal.Changes.Count} cambios");
            foreach(var file in proposal.Files.OrderBy(f=>f.Path,StringComparer.Ordinal))
                Console.WriteLine($"HASH {key} {Path.GetRelativePath(root,file.Path)} {Convert.ToHexString(SHA256.HashData(file.Proposed()))}");
        }
        if(only is null||only.Split(',').Contains("Map"))
        {
            long allocated=GC.GetTotalAllocatedBytes();watch.Restart();
            try{var map=ThreeDS.Progressive.Map3dsEditorView.CreateBackend(session);Console.WriteLine($"TIEMPO Map abrir {watch.ElapsedMilliseconds} ms · {(GC.GetTotalAllocatedBytes()-allocated)>>20} MB reservados · {map.GetType().Name}");}
            catch(Exception e)when(e is NotSupportedException or InvalidDataException or IOException){Console.WriteLine($"Map: {e.Message}");}
        }
        Process.GetCurrentProcess().Refresh();
        Console.WriteLine($"TIEMPO memoria máxima {Process.GetCurrentProcess().PeakWorkingSet64>>20} MB");
    }
    /// <summary>
    /// Opens the main window out of sight as a person would (the background loads included) and measures, for each section, how long it
    /// takes and the longest time the window stops answering.
    /// </summary>
    internal static void Window(string root)
    {
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            try
            {
                var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();
                System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
                ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;
                var main=new ThreeDS.Progressive.MainWindow{Left=-20000,Top=-20000,Width=1500,Height=950,ShowInTaskbar=false,ShowActivated=false,WindowStartupLocation=System.Windows.WindowStartupLocation.Manual};
                main.Show();main.LoadProject(GameProjectSession.Open(root,false));
                ThreeDS.Progressive.StudioDialog.AutomatedChecks=false;
                var clock=Stopwatch.StartNew();double last=0,longest=0;
                var pulse=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Send){Interval=TimeSpan.FromMilliseconds(5)};
                pulse.Tick+=(_,_)=>{double now=clock.Elapsed.TotalMilliseconds;longest=Math.Max(longest,now-last);last=now;};pulse.Start();
                var open=typeof(ThreeDS.Progressive.MainWindow).GetMethod("OpenSectionAsync",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
                main.Dispatcher.InvokeAsync(async()=>
                {
                    try
                    {
                        foreach(string section in new[]{"Trainers","StaticEncounters","Evolutions","EggMoves","Encounters","FieldItems","MapEditor3ds"})
                        {
                            await Task.Delay(50);longest=0;last=clock.Elapsed.TotalMilliseconds;double start=last;
                            await (Task)open.Invoke(main,[section])!;
                            await main.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                            double now=clock.Elapsed.TotalMilliseconds;
                            Console.WriteLine($"VENTANA {section} {now-start:0} ms · sin responder como mucho {Math.Max(longest,now-last):0} ms · {main.SectionHost.Content?.GetType().Name}");
                        }
                    }
                    catch(Exception e){failure=e;}
                    finally{ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;pulse.Stop();main.Dispatcher.InvokeShutdown();}
                });
                System.Windows.Threading.Dispatcher.Run();
            }
            catch(Exception e){failure=e;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();
        if(!thread.Join(TimeSpan.FromSeconds(90)))throw new TimeoutException("La ventana no terminó de abrir las secciones.");
        if(failure is not null)throw failure;
    }
}
