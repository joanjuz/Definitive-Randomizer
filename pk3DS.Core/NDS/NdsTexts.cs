#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>A text file of a game: its key in the recipes, what it holds when it is known, and its lines as the editor shows them.</summary>
public sealed record GameTextBankFile(string Key, string Title, IReadOnlyList<string> Lines);

/// <summary>
/// The texts of the DS games, by hand: names, descriptions and dialogues. A file is «table:number». Only the lines that change are written, each one
/// must read back as it was typed, and no line is added or taken away.
/// </summary>
public static class NdsTexts
{
    public static IReadOnlyList<(string Key, string Label)> Groups(int generation) => generation == 4
        ? [(Gen4Profile.Text, "Todos los textos")]
        : [(Gen5Profile.TextStrings, "Nombres y mensajes"), (Gen5Profile.TextStory, "Historia y diálogos")];

    public static IReadOnlyList<GameTextBankFile> Files(Gen4Data data, string group) => Files(Gen4(group, data.CopyNarc), group, Titles(data.Profile), Read4);
    public static IReadOnlyList<GameTextBankFile> Files(Gen5Data data, string group) => Files(Gen5(group, data.CopyNarc), group, group == Gen5Profile.TextStrings ? Titles(data.Profile) : [], Read5);

    public static Gen5RandomizerResult Write(Gen4Data data, string file, IReadOnlyDictionary<int, string> lines)
    {
        var (group, index) = Split(file);
        return Write(Gen4(group, data.CopyNarc), data.PathOf(group), file, index, lines, Titles(data.Profile).GetValueOrDefault(index), Read4, Gen4Text.Replace);
    }
    public static Gen5RandomizerResult Write(Gen5Data data, string file, IReadOnlyDictionary<int, string> lines)
    {
        var (group, index) = Split(file);
        return Write(Gen5(group, data.CopyNarc), data.PathOf(group), file, index, lines, group == Gen5Profile.TextStrings ? Titles(data.Profile).GetValueOrDefault(index) : null, Read5,
            (bytes, changes) => Gen5Text.Replace(bytes, changes.ToDictionary(p => p.Key, p => Gen5Text.Parse(p.Value))));
    }

    /// <summary>«Archivo 391 · nombres de movimientos», for the history.</summary>
    internal static string Name(string file, string? title) => "Texto " + Split(file).Index.ToString("000", CultureInfo.InvariantCulture) + (title is null ? "" : " · " + title);

    private static IReadOnlyList<string> Read4(byte[] data) => Gen4Text.Read(data);
    private static IReadOnlyList<string> Read5(byte[] data) => [.. Gen5Text.Read(data).Select(Gen5Text.Show)];
    private static Narc Gen4(string group, Func<string, Narc> open) => group == Gen4Profile.Text ? open(group) : throw Unknown(group);
    private static Narc Gen5(string group, Func<string, Narc> open) => group is Gen5Profile.TextStrings or Gen5Profile.TextStory ? open(group) : throw Unknown(group);
    private static ArgumentException Unknown(string group) => new("Este juego no tiene ese grupo de textos: " + group);

    private static (string Group, int Index) Split(string file)
    {
        int colon = file.IndexOf(':');
        return colon > 0 && int.TryParse(file.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int index) ? (file[..colon], index)
            : throw new ArgumentException("Archivo de texto desconocido: " + file);
    }

    private static IReadOnlyList<GameTextBankFile> Files(Narc narc, string group, Dictionary<int, string> titles, Func<byte[], IReadOnlyList<string>> read)
    {
        var files = new List<GameTextBankFile>();
        for (int i = 0; i < narc.Files.Count; i++)
            // Some entries of the archives are empty or not text: they are not shown.
            try { files.Add(new(group + ":" + i.ToString(CultureInfo.InvariantCulture), titles.GetValueOrDefault(i, ""), read(narc.Files[i]))); }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or OverflowException) { }
        return files;
    }

    private static Gen5RandomizerResult Write(Narc narc, string path, string file, int index, IReadOnlyDictionary<int, string> lines, string? title,
        Func<byte[], IReadOnlyList<string>> read, Func<byte[], IReadOnlyDictionary<int, string>, byte[]> replace)
    {
        if (index >= narc.Files.Count)
            throw new ArgumentException("El juego no tiene ese archivo de texto: " + file);
        var before = read(narc.Files[index]);
        if (lines.Keys.FirstOrDefault(l => l < 0 || l >= before.Count, -1) is >= 0 and var bad)
            throw new ArgumentException($"{file} no tiene la línea {bad}.");
        var changed = lines.Where(p => before[p.Key] != p.Value).OrderBy(p => p.Key).ToDictionary(p => p.Key, p => p.Value);
        if (changed.Count == 0)
            return new(new Dictionary<string, byte[]>(), [], new Dictionary<int, byte[]>());
        byte[] made = replace(narc.Files[index], changed);
        var after = read(made);
        for (int i = 0; i < before.Count; i++)
            if (after.Count != before.Count || after[i] != changed.GetValueOrDefault(i, before[i]))
                throw new InvalidDataException("El texto no se puede guardar tal como está escrito: " + changed.GetValueOrDefault(i, before[i]));
        narc.Files[index] = made;
        string name = Name(file, title);
        return new(new Dictionary<string, byte[]> { [path] = narc.Write() }, [.. changed.Select(p => new Gen5Change($"{name} · línea {p.Key}: {Short(before[p.Key])} → {Short(p.Value)}", "Texto", 0, 1))], new Dictionary<int, byte[]>());
    }
    internal static string Short(string text) => "«" + (text.Length > 90 ? text[..90] + "…" : text) + "»";

    private static Dictionary<int, string> Titles(Gen4Profile p) => Known((p.SpeciesNamesText, "nombres de Pokémon"), (p.MoveNamesText, "nombres de movimientos"), (p.MoveDescriptionsText, "descripciones de movimientos"),
        (p.ItemNamesText, "nombres de objetos"), (p.ItemDescriptionsText, "descripciones de objetos"), (p.AbilityNamesText, "nombres de habilidades"), (p.TrainerNamesText, "nombres de entrenadores"),
        (p.TrainerClassesText, "clases de entrenador"), (p.TypeNamesText, "tipos"), (p.DexCategoryText, "categorías de la Pokédex"), (p.StarterScreenText, "elección del inicial"));
    private static Dictionary<int, string> Titles(Gen5Profile p) => Known((p.SpeciesNamesText, "nombres de Pokémon"), (p.MoveNamesText, "nombres de movimientos"), (p.ItemNamesText, "nombres de objetos"),
        (p.AbilityNamesText, "nombres de habilidades"), (p.TrainerNamesText, "nombres de entrenadores"), (p.TrainerClassesText, "clases de entrenador"), (p.TypeNamesText, "tipos"));
    private static Dictionary<int, string> Known(params (int File, string Title)[] files) => files.Where(f => f.File > 0).GroupBy(f => f.File).ToDictionary(g => g.Key, g => g.First().Title);
}
