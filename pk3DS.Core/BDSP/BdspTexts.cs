#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using pk3DS.Core.NDS;

namespace pk3DS.Core.BDSP;

/// <summary>
/// The texts of Brilliant Diamond and Shining Pearl, by hand. A line is a list of words: each one has a text or a value the game fills in, and what
/// happens after it. The editor shows <c>\n</c>, <c>\r</c>, <c>\c</c>, <c>[TAG 0]</c>, <c>[WAIT 0.5]</c> and <c>[CALL 1]</c>.
/// </summary>
public static partial class BdspTexts
{
    private const int Plain = 0, Value = 5, Event = 7;                       // patternID
    private const int NewLine = 1, Wait = 2, Scroll = 3, Clear = 4, Call = 5, End = 7;     // eventID
    [GeneratedRegex("</?(color|size|line-indent)[^<>]*>")] private static partial Regex Markup();

    private static string LanguageOf(string asset) => BdspProject.Languages.Where(l => asset.StartsWith(l + "_", StringComparison.Ordinal)).MaxBy(l => l.Length)
        ?? throw new ArgumentException("Archivo de texto desconocido: " + asset);
    private static string FileOf(BdspTables t, string asset)
    {
        string file = "Message/" + LanguageOf(asset);
        foreach (string f in new[] { file, BdspProject.Names })
            if (t.Has(f) && t.Assets(f).Contains(asset))
                return f;
        throw new ArgumentException("El juego no tiene ese archivo de texto: " + asset);
    }

    internal static IReadOnlyList<GameTextBankFile> Files(BdspTables t, string language)
    {
        if (!BdspProject.Languages.Contains(language))
            throw new ArgumentException("Idioma desconocido: " + language);
        return [.. new[] { BdspProject.Names, "Message/" + language }.Where(t.Has).SelectMany(f => t.Assets(f).Where(a => BdspProject.Languages.Any(l => a.StartsWith(l + "_", StringComparison.Ordinal)) && LanguageOf(a) == language)
            .Distinct().Select(a => (Asset: a, Table: t.PeekCopies(f, a)))).Where(a => a.Table.Length == 1 && a.Table[0].Has("labelDataArray"))
            .Select(a => new GameTextBankFile(a.Asset, TextTitles.Of(a.Asset[(language.Length + 1)..]), [.. a.Table[0]["labelDataArray"].Items.Select(Show)]))];
    }

    internal static IReadOnlyList<Gen5Change> Write(BdspTables t, string asset, IReadOnlyDictionary<int, string> lines)
    {
        string file = FileOf(t, asset);
        var read = t.Peek(file, asset)["labelDataArray"].Items;
        if (lines.Keys.Where(l => l < 0 || l >= read.Count).Select(l => (int?)l).FirstOrDefault() is { } bad)
            throw new ArgumentException($"{asset} no tiene la línea {bad}.");
        var changed = lines.Where(p => Show(read[p.Key]) != p.Value).OrderBy(p => p.Key).ToArray();
        if (changed.Length == 0)
            return [];
        var rows = t.Table(file, asset)["labelDataArray"].Items;
        var sample = rows.FirstOrDefault(r => r["wordDataArray"].Count > 0)?["wordDataArray"][0] ?? throw new InvalidDataException(asset + " no tiene ningún texto que sirva de modelo.");
        var changes = new List<Gen5Change>();
        foreach (var (line, text) in changed)
        {
            string before = Show(rows[line]);
            Fill(rows[line], text, sample);
            if (Show(rows[line]) != text)
                throw new InvalidDataException("El texto no se puede guardar tal como está escrito: " + text);
            changes.Add(new Gen5Change($"Texto {asset} · línea {line}: {NdsTexts.Short(before)} → {NdsTexts.Short(text)}", "Texto", 0, 1));
        }
        return changes;
    }

    internal static string Show(UnityValue line)
    {
        var text = new StringBuilder();
        foreach (var word in line["wordDataArray"].Items)
        {
            if (word["patternID"].Int == Value)
                text.Append("[TAG ").Append(word["tagIndex"].Int.ToString(CultureInfo.InvariantCulture)).Append(']');
            foreach (char c in word["str"].Text)
                if (c is '[' or '\\') text.Append('\\').Append(c);
                else if (c < 0x20) text.Append("[HEX ").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture)).Append(']');
                else text.Append(c);
            string number = word["tagValue"].Float.ToString("R", CultureInfo.InvariantCulture);
            text.Append(word["eventID"].Int switch
            {
                0 or End => "", NewLine => "\\n", Scroll => "\\r", Clear => "\\c", Wait => $"[WAIT {number}]", Call => $"[CALL {number}]",
                var other => $"[EVENT {other}]",
            });
        }
        return text.ToString();
    }

    private sealed record Piece(int Pattern, string Text, int Tag = -1) { public int Event; public float Number; }

    private static void Fill(UnityValue line, string text, UnityValue sample)
    {
        var words = line["wordDataArray"];
        var old = words.Items.Select(w => w.Clone()).ToArray();
        int lastPattern = old.Length > 0 && old[^1]["patternID"].Int == Event && old[^1]["eventID"].Int == End ? Event : Plain;
        var pieces = Split(text, line["tagDataArray"].Count);
        // The line ends in a word of its own when the last break has something after it, even if it is empty.
        if (pieces.Count == 0 || pieces[^1].Event != 0)
            pieces.Add(new(lastPattern, ""));
        pieces[^1].Event = End;
        words.Items.Clear();
        for (int i = 0; i < pieces.Count; i++)
        {
            var p = pieces[i];
            // A word that was already there keeps the width the game measured.
            var same = old.FirstOrDefault(w => w["str"].Text == p.Text && (w["patternID"].Int == Value) == (p.Pattern == Value) && (p.Pattern != Value || w["tagIndex"].Int == p.Tag));
            var word = (same ?? sample).Clone();
            word["patternID"].Int = p.Pattern == Plain && (p.Event is > 0 and < End || i == pieces.Count - 1 && lastPattern == Event) ? Event : p.Pattern;
            (word["eventID"].Int, word["tagIndex"].Int, word["tagValue"].Float, word["str"].Text) = (p.Event, p.Tag, p.Number, p.Text);
            if (same is null)
                word["strWidth"].Float = p.Pattern == Plain ? BdspOwnCode.Width(p.Text) : 0;
            words.Items.Add(word);
        }
    }

    private static List<Piece> Split(string text, int tags)
    {
        var pieces = new List<Piece>();
        var word = new StringBuilder();
        void Flush() { if (word.Length > 0) { pieces.Add(new(Plain, word.ToString())); word.Clear(); } }
        void After(int what, float number = 0)
        {
            Flush();
            if (pieces.Count == 0 || pieces[^1].Event != 0) pieces.Add(new(Plain, ""));
            (pieces[^1].Event, pieces[^1].Number) = (what, number);
        }
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\\')
            {
                char next = ++i < text.Length ? text[i] : '\0';
                switch (next)
                {
                    case 'n': After(NewLine); break;
                    case 'r': After(Scroll); break;
                    case 'c': After(Clear); break;
                    case '\\' or '[': word.Append(next); break;
                    default: throw new InvalidDataException($"Código desconocido «\\{next}» en: {text}");
                }
            }
            else if (c == '[')
            {
                int end = text.IndexOf(']', i);
                string[] parts = end < 0 ? [] : text[(i + 1)..end].Split(' ');
                InvalidDataException Unknown() => new($"Código desconocido en: {text}. Para un corchete normal escribe «\\[».");
                if (parts.Length != 2)
                    throw Unknown();
                i = end;
                if (parts[0] == "TAG" && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int tag))
                {
                    if (tag >= tags)
                        throw new InvalidDataException($"Esta línea no tiene el dato [TAG {tag}].");
                    Flush(); pieces.Add(new(Value, "", tag));
                }
                else if (parts[0] is "WAIT" or "CALL" && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float number) && float.IsFinite(number))
                    After(parts[0] == "WAIT" ? Wait : Call, number);
                else if (parts[0] == "EVENT" && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int what))
                    After(what);
                else if (parts[0] == "HEX" && ushort.TryParse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort unit))
                    word.Append((char)unit);
                else
                    throw Unknown();
            }
            else if (c == '<' && Markup().Match(text, i) is { Success: true } m && m.Index == i)
            {
                Flush();
                string name = m.Groups[1].Value;
                pieces.Add(new(name == "color" ? 2 : name == "size" ? 3 : 4, m.Value));
                i += m.Length - 1;
            }
            else if (c is '\r' or '\n')
                throw new InvalidDataException("Escribe los saltos de línea como \\n.");
            else
                word.Append(c);
        }
        Flush();
        return pieces;
    }
}
