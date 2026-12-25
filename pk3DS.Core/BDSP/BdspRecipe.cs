#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace pk3DS.Core.BDSP;

/// <summary>Options and seed of a mod. With the same extraction they give the same files again.</summary>
public sealed record BdspRecipe(int Format, string Game, ulong Seed, BdspOptions Options)
{
    // Raised whenever the same options and seed would give another mod.
    public const int CurrentFormat = 1;
    public const string FileName = "receta-bdsp.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() }, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public string Save() => JsonSerializer.Serialize(this, Json);

    public static BdspRecipe Load(string text)
    {
        BdspRecipe recipe;
        try { recipe = JsonSerializer.Deserialize<BdspRecipe>(text, Json) ?? throw new JsonException(); }
        catch (JsonException e) { throw new InvalidDataException("El archivo no es una receta de Diamante Brillante o Perla Reluciente, o es de una versión más nueva del programa.", e); }
        if (recipe.Options is null || recipe.Options.CustomStarters is null || recipe.Format != CurrentFormat)
            throw new InvalidDataException(recipe.Format > CurrentFormat ? "La receta es de una versión más nueva del programa." : "La receta es de otro formato y no daría el mismo resultado.");
        return recipe;
    }

    /// <summary>The list of changes, one line for each.</summary>
    public string Report(BdspResult result)
    {
        var t = new StringBuilder().AppendLine($"{Game} · semilla {Seed}").AppendLine($"{result.Changes.Count} cambios en {result.Files.Count} archivos").AppendLine();
        foreach (var section in result.Changes.GroupBy(c => c.Section))
        {
            t.AppendLine($"== {section.Key} ({section.Count()}) ==");
            foreach (var c in section)
                t.AppendLine(c.Before == "—" ? $"{c.Where}: {c.After}" : $"{c.Where}: {c.Before} → {c.After}");
            t.AppendLine();
        }
        return t.ToString();
    }

    public static string Instructions(BdspGame game, bool atmosphere) =>
        $"{game.Name} 1.3.0 · mod de datos\r\n\r\n" +
        (atmosphere ? "Copia la carpeta «atmosphere» a la raíz de la tarjeta SD.\r\n"
            : $"En Ryujinx: clic derecho en el juego, «Abrir carpeta de mods», y copia ahí esta carpeta completa (con «romfs» dentro).\r\nID del título: {game.TitleId}\r\n") +
        "Necesita el juego con la actualización 1.3.0. Empieza una partida nueva y no lo combines con otro mod que cambie los mismos archivos.\r\n" +
        $"Para repetir este mismo mod, carga «{FileName}» en el programa.\r\n";
}
