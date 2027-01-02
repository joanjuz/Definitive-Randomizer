#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace pk3DS.Core;

/// <summary>
/// A line of a message file as the text the editor shows, and back: <c>\n</c>, <c>\r</c> and <c>\c</c> for the breaks, <c>[VAR 0102(0000)]</c> for what the
/// game fills in and <c>[HEX 0009]</c> for any other character that cannot be written. The same words as the 3DS editor. Every line comes back unit by unit.
/// </summary>
public sealed class TextCodes
{
    /// <summary>Sword and Shield: 0x10, how many values follow, the code and its arguments.</summary>
    public static readonly TextCodes Switch = new(0x10, '\n', false);
    /// <summary>Generation 5: 0xF000, the code, how many arguments and the arguments.</summary>
    public static readonly TextCodes Gen5 = new(0xF000, 0xFFFE, true);

    private const ushort Scroll = 0xBE00, Clear = 0xBE01;
    private readonly ushort _mark, _line;
    private readonly bool _codeFirst;
    private TextCodes(ushort mark, ushort line, bool codeFirst) => (_mark, _line, _codeFirst) = (mark, line, codeFirst);

    public string Show(IReadOnlyList<ushort> units)
    {
        var text = new StringBuilder();
        for (int i = 0; i < units.Count; i++)
        {
            ushort c = units[i];
            if (c == _mark && Variable(units, i) is { } variable)
            {
                i += variable.Length - 1;
                if (variable.Code is Scroll or Clear && variable.Arguments.Length == 0)
                    text.Append(variable.Code == Scroll ? "\\r" : "\\c");
                else
                {
                    text.Append("[VAR ").Append(variable.Code.ToString("X4"));
                    if (variable.Arguments.Length > 0)
                        text.Append('(').AppendJoin(',', Array.ConvertAll(variable.Arguments, a => a.ToString("X4"))).Append(')');
                    text.Append(']');
                }
            }
            else if (c == _line) text.Append("\\n");
            else if (c is '\\' or '[') text.Append('\\').Append((char)c);
            else if (c < 0x20 || c is >= 0xD800 and < 0xF900 or >= 0xFFF0 || c is 0x7F or 0x2028 or 0x2029 or 0x85) text.Append("[HEX ").Append(c.ToString("X4")).Append(']');
            else text.Append((char)c);
        }
        return text.ToString();
    }

    private (ushort Code, ushort[] Arguments, int Length)? Variable(IReadOnlyList<ushort> units, int at)
    {
        if (at + 2 >= units.Count)
            return null;
        int count = _codeFirst ? units[at + 2] : units[at + 1] - 1;
        if (count is < 0 or > 32 || at + 3 + count > units.Count)
            return null;
        var arguments = new ushort[count];
        for (int i = 0; i < count; i++)
            arguments[i] = units[at + 3 + i];
        return (units[at + (_codeFirst ? 1 : 2)], arguments, 3 + count);
    }

    public List<ushort> Parse(string text)
    {
        var units = new List<ushort>(text.Length);
        void Add(ushort code, ushort[] arguments)
        {
            units.Add(_mark);
            if (_codeFirst) { units.Add(code); units.Add((ushort)arguments.Length); }
            else { units.Add((ushort)(arguments.Length + 1)); units.Add(code); }
            units.AddRange(arguments);
        }
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                char next = ++i < text.Length ? text[i] : '\0';
                switch (next)
                {
                    case 'n': units.Add(_line); break;
                    case 'r': Add(Scroll, []); break;
                    case 'c': Add(Clear, []); break;
                    case '\\' or '[': units.Add(next); break;
                    default: throw new InvalidDataException($"Código desconocido «\\{next}» en: {text}");
                }
            }
            else if (text[i] == '[')
            {
                int end = text.IndexOf(']', i);
                if (end < 0)
                    throw new InvalidDataException("Falta cerrar un código con «]» en: " + text);
                string inside = text[(i + 1)..end];
                if (inside.StartsWith("HEX ", StringComparison.Ordinal))
                    units.Add(Hex(inside[4..], text));
                else if (inside.StartsWith("VAR ", StringComparison.Ordinal))
                {
                    int open = inside.IndexOf('(');
                    if (open >= 0 && !inside.EndsWith(')'))
                        throw new InvalidDataException("Código mal escrito «[" + inside + "]» en: " + text);
                    Add(Hex(open < 0 ? inside[4..] : inside[4..open], text), open < 0 ? [] : Array.ConvertAll(inside[(open + 1)..^1].Split(','), a => Hex(a, text)));
                }
                else
                    throw new InvalidDataException("Código desconocido «[" + inside + "]». Para un corchete normal escribe «\\[».");
                i = end;
            }
            else if (text[i] is '\r' or '\n')
                throw new InvalidDataException("Escribe los saltos de línea como \\n.");
            else
                units.Add(text[i]);
        }
        return units;
    }

    private static ushort Hex(string value, string text) => ushort.TryParse(value.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort v) ? v
        : throw new InvalidDataException($"«{value}» no es un número hexadecimal de cuatro cifras en: {text}");
}
