using System.IO;

/// <summary>
/// Each runner process works in its own temporary folder (TMP and TEMP point to <c>%TEMP%\DR-Tests\p&lt;pid&gt;</c>), so the checks that count
/// the runner's staging folders (<c>ProfileStage.*</c>, Legacy_StagesRemoved) never see those of another run in parallel. The folder is removed
/// at the end only when it is empty: whatever a suite leaves there stays for inspection.
/// A child the runner starts (<c>--interrupt-transaction-races</c> and similar) inherits <c>DR_TESTS_TEMP</c> and works in its parent's folder,
/// so paths under the parent's temporary folder stay under its own; only the process that created the folder cleans it.
/// </summary>
internal static class PrivateTemp
{
    internal const string Variable="DR_TESTS_TEMP";
    internal static string? Folder {get;private set;}
    internal static void Use()
    {
        if(Folder is not null)return;
        if(Environment.GetEnvironmentVariable(Variable) is {Length:>0} inherited&&Directory.Exists(inherited))
        {
            Environment.SetEnvironmentVariable("TMP",inherited);Environment.SetEnvironmentVariable("TEMP",inherited);
            Folder=inherited;
            return;
        }
        string folder=Path.Combine(Path.GetTempPath(),"DR-Tests","p"+Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);
        Environment.SetEnvironmentVariable("TMP",folder);Environment.SetEnvironmentVariable("TEMP",folder);
        Environment.SetEnvironmentVariable(Variable,folder);
        Folder=folder;
        AppDomain.CurrentDomain.ProcessExit+=(_,_)=>{try{if(!Directory.EnumerateFileSystemEntries(folder).Any())Directory.Delete(folder);}catch(IOException){}catch(UnauthorizedAccessException){}};
    }
}
