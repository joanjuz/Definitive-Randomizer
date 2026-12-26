using System.IO;
using System.Reflection;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// The last safety net: an error no screen handled is written to %LOCALAPPDATA%\3DS-Progressive\logs\errors.log and explained, instead of
/// closing the program without a word. Nothing leaves the computer. Saves are transactions, so an interrupted one leaves the project
/// as it was. An error that keeps coming back closes the program as before.
/// </summary>
internal sealed class UnexpectedErrors(string file,Func<DateTime>? clock=null)
{
    internal const int Limit=3;
    internal static readonly TimeSpan Window=TimeSpan.FromSeconds(20);
    internal static string DefaultPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"3DS-Progressive","logs","errors.log");
    private readonly Func<DateTime> _now=clock??(()=>DateTime.Now);
    private readonly Queue<DateTime> _recent=new();
    private readonly object _gate=new();
    internal string FilePath=>file;
    /// <summary>Whether the program can go on: false when memory ran out or the errors repeat.</summary>
    internal bool CanContinue(Exception error)
    {
        if(error is OutOfMemoryException or AccessViolationException)return false;
        lock(_gate)
        {
            var now=_now();_recent.Enqueue(now);
            while(now-_recent.Peek()>Window)_recent.Dequeue();
            return _recent.Count<=Limit;
        }
    }
    /// <summary>Appends the error; false when it could not be written.</summary>
    internal bool Log(string source,Exception error)
    {
        try
        {
            lock(_gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                if(File.Exists(file)&&new FileInfo(file).Length>1024*1024)File.Move(file,file+".old",true);
                string version=typeof(UnexpectedErrors).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion??"?";
                File.AppendAllText(file,$"{_now():yyyy-MM-dd HH:mm:ss}\t{version}\t{source}{Environment.NewLine}{error}{Environment.NewLine}{Environment.NewLine}");
            }
            return true;
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){return false;}
    }
    internal string Describe(Exception error,bool logged)=>
        "La acción no se completó por un error que el programa no esperaba:\n\n"+error.Message+
        "\n\nLo que ya estaba guardado no cambia. Si vuelve a pasar, cierra el programa y ábrelo de nuevo."+
        (logged?"\n\nEl detalle está en este archivo, por si quieres enviarlo al avisar del fallo (puede contener rutas de tu equipo):\n"+file:"");
}
