using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using Button=System.Windows.Controls.Button;
using HorizontalAlignment=System.Windows.HorizontalAlignment;
using ThreeDS.Progressive.Services;

namespace ThreeDS.Progressive;

/// <summary>
/// The step a plan with «Iconos de mentas» is missing on a computer that never installed them: the 21 pinned images. A profile never downloads
/// anything by itself; this button does, only when the user presses it, with the same source, checks and folder as the mint editors.
/// </summary>
internal static class MintIconDownloadButton
{
    internal static bool Needed(IEnumerable<string?> types)=>
        types.Contains("patch.nature-mints-icons")&&!ProfileNatureMintIconsExecutor.Available(UsumMintIconSources.All);
    internal static Button Create(Action<string> status,Action done)
    {
        var button=new Button{Content="Descargar iconos de mentas",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,8,0,4),Name="DownloadMintIcons",
            ToolTip="Descarga las 21 imágenes de PokéAPI, comprueba cada una y vuelve a planificar. No escribe en el proyecto."};
        button.Click+=async(_,_)=>
        {
            button.IsEnabled=false;status("Descargando las 21 imágenes de los iconos de mentas…");
            try{_=await UsumMintIconDownload.LoadAsync(UsumMintIconDownload.DefaultCache);}
            catch(Exception e)when(e is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException)
            {status("No se pudieron descargar los iconos de mentas: "+e.Message+" Puedes desmarcar ese paso: las mentas funcionan igual.");button.IsEnabled=true;return;}
            done();
        };
        return button;
    }
}
