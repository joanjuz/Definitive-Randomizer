using System.IO;

/// <summary>
/// Each runner process works in its own temporary folder (TMP and TEMP point to <c>%TEMP%\DR-Tests\p&lt;pid&gt;</c>), so the checks that count
/// the runner's staging folders (<c>ProfileStage.*</c>, Legacy_StagesRemoved) never see those of another run in parallel. The folder is removed
/// at the end only when it is empty: whatever a suite leaves there stays for inspection.
/// </summary>
internal static class PrivateTemp
{
    internal static string? Folder {get;private set;}
    internal static void Use()
    {
        if(Folder is not null)return;
        string folder=Path.Combine(Path.GetTempPath(),"DR-Tests","p"+Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);
        Environment.SetEnvironmentVariable("TMP",folder);Environment.SetEnvironmentVariable("TEMP",folder);
        Folder=folder;
        AppDomain.CurrentDomain.ProcessExit+=(_,_)=>{try{if(!Directory.EnumerateFileSystemEntries(folder).Any())Directory.Delete(folder);}catch(IOException){}catch(UnauthorizedAccessException){}};
    }
}
