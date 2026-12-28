using ThreeDS.Progressive;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;


/// <summary>
/// The texts of the application do not name other programs, internal components or engines, and address the user as «tú».
/// Read from the compiled assemblies: the strings of the code and the XAML resources.
/// </summary>
internal static class UiTextChecks
{
    private static readonly string[] Forbidden=
    [
        "Universal Pokémon Randomizer","Universal Randomizer","UPR-ZX","UPR-FVX","WikiDex","Bulbapedia","pk3DS vanilla","pk3DS original","vanilla de pk3DS","originales de pk3DS","original de pk3DS",
        "como en pk3DS","editor original","motor original","motor vanilla","motor de pk3DS","motor pk3DS","interfaz WPF","CAFE.asm","validado por el usuario","validados por el usuario",
        "continuás","querés","podés","tenés","elegí ","hacé ","guardá ","seleccioná "
    ];
    // Stored in projects, histories or profiles, or compared with them: they are identifiers and do not change.
    private static readonly HashSet<string> Identifiers=new(StringComparer.Ordinal)
    {
        "UPR-ZX","UPR-ZX Gen7 + Progressive","Evoluciones · motor original",
        // Columns and notes of the trainer reports of the first editor, which the application does not show.
        "BulbapediaPart"
    };
    private static readonly string[] Reports=["No trainer levels were changed.","Positive caps are exact fixed levels."];

    internal static void Run(Action<bool,string> check)
    {
        var found=new List<string>();int texts=0;
        foreach(var assembly in new[]{typeof(ThreeDS.Progressive.App).Assembly,typeof(pk3DS.Core.GameConfig).Assembly})
        {
            byte[] bytes=File.ReadAllBytes(assembly.Location);using var pe=new PEReader(new MemoryStream(bytes));var reader=pe.GetMetadataReader();
            for(var handle=MetadataTokens.UserStringHandle(1);!handle.IsNil;handle=reader.GetNextHandle(handle))
            {
                string text=reader.GetUserString(handle);texts++;
                if(!Identifiers.Contains(text)&&!Reports.Any(text.Contains)&&Forbidden.FirstOrDefault(f=>text.Contains(f,StringComparison.OrdinalIgnoreCase)) is {} word)found.Add($"«{word}» · {text}");
            }
            // Compiled XAML keeps its texts in UTF-8.
            if(assembly.GetManifestResourceNames().FirstOrDefault(n=>n.EndsWith(".g.resources",StringComparison.Ordinal)) is not {} name)continue;
            using var stream=assembly.GetManifestResourceStream(name)!;var xaml=new MemoryStream();stream.CopyTo(xaml);
            check(xaml.ToArray().AsSpan().IndexOf("Randomizar"u8)>=0,"UiTexts_TheXamlIsRead");
            foreach(string word in Forbidden)if(xaml.ToArray().AsSpan().IndexOf(Encoding.UTF8.GetBytes(word))>=0)found.Add($"«{word}» · XAML");
        }
        foreach(string text in found)Console.WriteLine("TEXTO: "+text);
        check(texts>10000,$"UiTexts_TheStringsAreRead {texts}");
        check(found.Count==0,$"UiTexts_NoOtherProgramsInternalsOrVoseo {found.Count}");
        check(RecordEditorView.InSentence("Pokémon")=="Pokémon"&&RecordEditorView.InSentence("Entrenadores")=="entrenadores"&&RecordEditorView.InSentence("MT y MO · Gen6")=="MT y MO · Gen6"
            &&RecordEditorView.InSentence("Encuentros estáticos")=="encuentros estáticos","UiTexts_TitlesInsideASentence");
    }
}
