#nullable enable
using System;
using System.Collections.Generic;

namespace pk3DS.Core;

/// <summary>What the message files of the Switch games hold, by their name in the game.</summary>
public static class TextTitles
{
    private static readonly Dictionary<string, string> Known = new(StringComparer.Ordinal)
    {
        ["monsname"] = "Nombres de Pokémon", ["wazaname"] = "Nombres de movimientos", ["wazainfo"] = "Descripciones de movimientos", ["itemname"] = "Nombres de objetos",
        ["itemname_plural"] = "Nombres de objetos en plural", ["iteminfo"] = "Descripciones de objetos", ["tokusei"] = "Nombres de habilidades", ["tokuseiinfo"] = "Descripciones de habilidades",
        ["trname"] = "Nombres de entrenadores", ["trainers_name"] = "Nombres de entrenadores", ["trtype"] = "Clases de entrenador", ["trainers_type"] = "Clases de entrenador",
        ["trmsg"] = "Frases de entrenadores", ["trainers_message"] = "Frases de entrenadores", ["trainers_msg"] = "Frases de entrenadores", ["typename"] = "Tipos", ["seikaku"] = "Naturalezas",
        ["place_name"] = "Lugares", ["place_name_indirect"] = "Lugares", ["fld_areaname"] = "Lugares", ["zkn_form"] = "Formas", ["zkn_type"] = "Categorías de la Pokédex",
        ["zukan_comment_A"] = "Descripciones de la Pokédex 1", ["zukan_comment_B"] = "Descripciones de la Pokédex 2", ["pokedex_diamond"] = "Descripciones de la Pokédex (Diamante)", ["pokedex_pearl"] = "Descripciones de la Pokédex (Perla)",
        ["btl_std"] = "Mensajes de combate", ["btl_set"] = "Mensajes de combate", ["btl_attack"] = "Mensajes de movimientos", ["bag"] = "Bolsa", ["ribbon"] = "Cintas", ["option"] = "Opciones", ["options"] = "Opciones",
        ["tips"] = "Consejos", ["report"] = "Guardar la partida", ["box"] = "Cajas", ["tower_trname"] = "Entrenadores de la Torre Batalla", ["characters"] = "Personajes",
    };
    public static string Of(string file)
    {
        string name = file;
        foreach (string prefix in new[] { "ss_", "dp_", "dlp_" })
            if (name.StartsWith(prefix, StringComparison.Ordinal))
                name = name[prefix.Length..];
        return Known.TryGetValue(name, out string? title) ? title : name.StartsWith("scenario", StringComparison.Ordinal) ? "Historia y diálogos" : "";
    }
}
