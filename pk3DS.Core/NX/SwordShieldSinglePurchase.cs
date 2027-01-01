using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NX;

/// <summary>
/// Special money shops of Sword/Shield 1.3.2 sell one of each item. Each item has its own mark in fourteen variables of the save (WK_EV_05–WK_EV_18) that no
/// script, data or code of the game uses, so the marks do not depend on the shops. The main counter, the shops for Watts or Battle Points, the machines and
/// the ingredients for curry stay as they are.
/// </summary>
public static partial class SwordShieldSinglePurchase
{
    /// <summary>Whether the item has a mark, so that it can be sold only once.</summary>
    public static bool Covers(int item) => Mark(item) >= 0;

    private static int Mark(int item)
    {
        int before = 0;
        foreach (var (first, count) in Ranges)
        {
            if (item >= first && item < first + count)
                return before + item - first;
            before += count;
        }
        return -1;
    }

    /// <summary>The items without limit, from a list as «50,79».</summary>
    public static IReadOnlyList<int> Parse(string list) => string.IsNullOrEmpty(list) ? [] :
        [.. list.Split(',').Select(n => int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out int item) && Covers(item) ? item
            : throw new InvalidDataException("La lista de objetos sin límite no es válida: «" + n + "»."))];
    public static string Text(IEnumerable<int> items) => string.Join(',', items.Distinct().Order()) is { Length: > 0 } text ? text : null;

    /// <summary>The words to change: where, before and after.</summary>
    internal static IEnumerable<(int At, uint Before, uint After)> Words(int shift, string unlimited)
    {
        static uint Call(int from, int to) => 0x94000000u | (uint)(to - from >> 2) & 0x3FFFFFF;
        var code = (uint[])Code.Clone();
        var free = Parse(unlimited).Select(Mark).ToHashSet();
        for (int i = 0, marks = Ranges.Sum(r => r.Count); i < marks; i++)
            if (!free.Contains(i))
                code[Limited + i / 32] |= 1u << i % 32;
        const int room = 0x14E827C, add = 0x14E82D8, addItem = 0x1420760;
        for (int i = 0; i < code.Length; i++)
            yield return (Routine + shift + 4 * i, shift != 0 && OriginalShield.TryGetValue(i, out uint other) ? other : Original[i], code[i]);
        yield return (room + shift, 0x4B000116, Call(room, Routine));                       // sub w22, w8, w0: how many more fit in the Bag
        yield return (add + shift, Call(add, addItem), Call(add, Routine + Bought));        // the item goes to the Bag
    }
}
