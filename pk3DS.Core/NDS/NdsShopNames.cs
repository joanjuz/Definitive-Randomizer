#nullable enable
using System;
using System.Collections.Generic;

namespace pk3DS.Core.NDS;

/// <summary>
/// Where each shop list of a Nintendo DS game is. The name of the place is a line of the location text of the ROM, so it is shown in its language; the
/// rest says which counter or what it sells. In Generation 4 the order comes from the pointer table that the game indexes. Lists whose place is not known have no name.
/// </summary>
public static class NdsShopNames
{
    private const string Potions = "Centro Comercial · 1.ª planta, pociones", Balls = "Centro Comercial · 1.ª planta, Poké Balls", XItems = "Centro Comercial · 2.ª planta, objetos X",
        Vitamins = "Centro Comercial · 2.ª planta, vitaminas", Machines = "Centro Comercial · 3.ª planta, MT", Herbs = "herboristería", Machine = "MT";
    // Sinnoh: Jubilife 6, Canalave 7, Oreburgh 8, Eterna 9, Hearthome 10, Pastoria 11, Veilstone 12, Sunyshore 13, Snowpoint 14, League 15, Floaroma 3, Solaceon 4, Celestic 5.
    private static readonly Dictionary<int, (int Place, string? What)> Diamond = new()
    {
        [1] = (6, null), [3] = (8, null), [2] = (3, null), [4] = (9, null), [5] = (9, Herbs), [10] = (10, null), [7] = (4, null), [8] = (11, null), [26] = (12, Potions), [27] = (12, Balls),
        [25] = (12, XItems), [14] = (12, Vitamins), [20] = (12, Machines + " 1"), [15] = (12, Machines + " 2"), [9] = (5, null), [6] = (14, null), [11] = (7, null), [0] = (13, null), [24] = (15, null),
    };
    private static readonly Dictionary<int, (int, string?)> Platinum = new()
    {
        [0] = (6, null), [3] = (8, null), [2] = (3, null), [10] = (9, null), [4] = (9, Herbs), [11] = (10, null), [9] = (4, null), [6] = (11, null), [27] = (12, Potions), [28] = (12, Balls),
        [26] = (12, XItems), [14] = (12, Vitamins), [21] = (12, Machines + " 1"), [16] = (12, Machines + " 2"), [7] = (5, null), [8] = (14, null), [5] = (7, null), [1] = (13, null), [25] = (15, null),
        [12] = (12, "Centro Comercial · sótano, bayas"),
    };
    private static readonly Dictionary<int, (int, string?)> Johto = new()
    {
        [0] = (127, null), [5] = (128, null), [12] = (129, null), [34] = (131, "Centro Comercial · 2.ª planta, pociones"), [36] = (131, "Centro Comercial · 2.ª planta, Poké Balls"), [31] = (131, "Centro Comercial · 3.ª planta, objetos X"),
        [19] = (131, "Centro Comercial · 4.ª planta, vitaminas"), [37] = (131, "Centro Comercial · 5.ª planta, MT"), [15] = (131, Herbs), [2] = (133, null), [7] = (132, null), [16] = (130, "farmacia"), [6] = (136, null),
        [28] = (-1, "Lista sin usar"), [14] = (-1, "Entrada de la Zona Safari"), [4] = (148, null), [9] = (142, null), [1] = (141, null), [35] = (144, "Centro Comercial · 2.ª planta, pociones"), [38] = (144, "Centro Comercial · 2.ª planta, Poké Balls"),
        [39] = (144, "Centro Comercial · 3.ª planta, MT"), [3] = (144, "Centro Comercial · 4.ª planta, cartas"), [32] = (144, "Centro Comercial · 5.ª planta, objetos X"), [20] = (144, "Centro Comercial · 5.ª planta, vitaminas"),
        [8] = (145, null), [10] = (140, null), [11] = (139, null), [21] = (198, "tienda de la plaza"), [13] = (134, "antes de la guarida del Team Rocket"), [33] = (134, "después de la guarida del Team Rocket"),
    };
    private const int Accumula = 5, Striaton = 6, Nacrene = 7, Castelia = 8, Nimbasa = 9, Driftveil = 10, Mistralton = 11, Icirrus = 12, Opelucid = 13, Lacunosa = 41, Undella = 42, League = 44, Mall = 58;
    private static string Badges(int n) => n == 0 ? "Tiendas Pokémon · sin medallas" : $"Tiendas Pokémon · desde {n} medalla{(n == 1 ? "" : "s")}";
    private static readonly Dictionary<int, (int, string?)> BlackWhite = new()
    {
        [0] = (-1, Badges(0)), [16] = (-1, Badges(2)), [20] = (-1, Badges(3)), [23] = (-1, Badges(5)), [24] = (-1, Badges(7)), [25] = (-1, Badges(8)), [6] = (Accumula, null), [8] = (Striaton, null), [14] = (Nacrene, null),
        [17] = (Castelia, null), [7] = (Nimbasa, Machine), [18] = (Driftveil, null), [4] = (Mistralton, Machine), [19] = (Icirrus, null), [10] = (Opelucid, null), [9] = (League, null), [2] = (Lacunosa, Machine), [15] = (Undella, null),
        [11] = (-2, null), [12] = (Mall, "objetos X"), [3] = (Driftveil, Herbs), [13] = (Driftveil, "inciensos"), [21] = (Mall, "1.ª planta, pociones"), [1] = (Mall, "1.ª planta, MT"), [22] = (Mall, "2.ª planta, Poké Balls"), [5] = (Mall, "3.ª planta, vitaminas"),
    };
    private static readonly Dictionary<int, (int, string?)> Sequels = new()
    {
        [0] = (-1, Badges(0)), [1] = (-1, Badges(1)), [2] = (-1, Badges(3)), [3] = (-1, Badges(5)), [4] = (-1, Badges(7)), [5] = (-1, Badges(8)), [6] = (Accumula, null), [7] = (Striaton, Machine), [8] = (Nacrene, null), [9] = (Castelia, null),
        [10] = (Nimbasa, Machine), [11] = (Driftveil, null), [12] = (Mistralton, Machine), [13] = (Icirrus, null), [14] = (Opelucid, null), [15] = (134, null), [16] = (League, null), [17] = (Lacunosa, Machine), [18] = (Undella, null), [19] = (-2, null),
        [20] = (Mall, "objetos X"), [21] = (Driftveil, Herbs), [22] = (Driftveil, "inciensos"), [23] = (Mall, "1.ª planta, pociones"), [24] = (Mall, "1.ª planta, MT"), [25] = (Mall, "2.ª planta, Poké Balls"), [26] = (Mall, "3.ª planta, vitaminas"),
        [27] = (117, null), [28] = (118, null), [29] = (119, null), [30] = (122, null), [31] = (123, null),
    };

    /// <summary>The name of the list <paramref name="shop"/>, or null.</summary>
    public static string? For(string gameCode, int shop, IReadOnlyList<string> places)
    {
        var names = gameCode[..Math.Min(3, gameCode.Length)] switch
        {
            "ADA" or "APA" => Diamond, "CPU" => Platinum, "IPK" or "IPG" => Johto, "IRB" or "IRA" => BlackWhite, "IRE" or "IRD" => Sequels, _ => null,
        };
        if (names is null || !names.TryGetValue(shop, out var found))
            return null;
        var (place, what) = found;
        if (place == -1)
            return what;
        // One of the two is in each version.
        string name = place == -2 ? places.Count > 51 ? places[50] + " / " + places[51] : "" : place < places.Count ? places[place] : "";
        return name.Length == 0 ? null : what is null ? name + " · mostrador" : name + " · " + what;
    }
}
