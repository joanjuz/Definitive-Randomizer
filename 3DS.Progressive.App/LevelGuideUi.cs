using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace ThreeDS.Progressive;

/// <summary>The notice that follows a generated level guide: it offers to open the file. Under automated checks nothing opens.</summary>
internal static class LevelGuideUi
{
    internal static void Notice(Window? owner,string title,string message,string? details,string? guide)
    {
        if(guide is null){StudioDialog.Notice(owner,title,message,details);return;}
        if(StudioDialog.AutomatedChecks)return;
        var dialog=StudioDialog.Create(owner,title,message,details,"i","Abrir guía de niveles",true);
        dialog.CancelButton.Content="Cerrar";
        if(dialog.ShowDialog()==true)Open(guide);
    }

    internal static void Open(string path)
    {
        try{Process.Start(new ProcessStartInfo{FileName=path,UseShellExecute=true});}
        catch(Exception ex) when(ex is Win32Exception or IOException or InvalidOperationException){StudioDialog.Notice(null,"Guía de niveles","No se pudo abrir el archivo.",path);}
    }
}
