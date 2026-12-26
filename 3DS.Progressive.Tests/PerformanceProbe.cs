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
}
