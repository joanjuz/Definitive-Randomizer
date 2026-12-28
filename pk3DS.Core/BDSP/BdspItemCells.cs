#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using pk3DS.Core.NDS;

namespace pk3DS.Core.BDSP;

// Two sections that only these games have: what each object costs and does, and what Pickup finds.
public sealed partial class BdspData
{
    private const int MostMoney = 999999, MostPoints = 9999, MostEffort = 126, MostFriendship = 100;
    // A row that is not valid is read as if it was not there; the other one says that the game reads its effects.
    private const int NotValid = 31, HasEffects = 7, RestoresPp = 10, RestoresAllPp = 11;
    private const int Repel = 79, SuperRepel = 76, MaxRepelItem = 77, StepsEach = 5;
    private static readonly (int Bit, string Name)[] Cures = [(15, "Quita el sueño"), (16, "Quita el veneno"), (17, "Quita las quemaduras"), (18, "Quita la congelación"), (19, "Quita la parálisis"), (20, "Quita la confusión"), (21, "Quita el enamoramiento")];
    private static readonly (string Field, string Name)[] Effort = [("wk_prm_hp_exp", "PS"), ("wk_prm_pow_exp", "Ataque"), ("wk_prm_def_exp", "Defensa"), ("wk_prm_agi_exp", "Velocidad"), ("wk_prm_spa_exp", "At. esp."), ("wk_prm_spd_exp", "Def. esp.")];
    private static readonly (string Field, string Name)[] Boosts = [("wk_atc_up", "Sube el Ataque"), ("wk_def_up", "Sube la Defensa"), ("wk_agi_up", "Sube la Velocidad"), ("wk_spa_up", "Sube el At. esp."), ("wk_spd_up", "Sube la Def. esp."), ("wk_hit_up", "Sube la Precisión")];
    private static readonly string[] Friendship = ["Con amistad de 0 a 99", "Con amistad de 100 a 199", "Con amistad de 200 o más"];

    private static Location At(NdsCell cell, UnityValue value) => new(cell, v => value.Int = v);
    private static bool Bit(UnityValue row, int bit) => (Bits(row["flags0"]) >> bit & 1) != 0;

    // What is shown depends on the original game, so an object keeps its fields whatever they are set to.
    private IEnumerable<Location> ItemCells(Func<string, string, UnityValue> table)
    {
        var first = Original._t.Peek(P, "ItemTable")["Item"];
        var rows = table(P, "ItemTable")["Item"];
        for (int item = 1; item < first.Count; item++)
        {
            var was = first[item];
            if (Bit(was, NotValid) || Pocket(item) is -1 or KeyItems or NotInBag || _lists.Items[item].Length == 0)
                continue;
            var (row, name, entry) = (rows[item], ItemNames[item], item);
            Location L(string group, string field, string local, string at, int min, int max) => At(new NdsCell(entry, name, group, field, local, row[at].Int, min, max, NdsValueKind.Number), row[at]);
            yield return L("Precio", "Precio en dinero (al venderlo dan la mitad)", "Price", "price", 0, MostMoney);
            yield return L("Precio", "Precio en Puntos de Batalla", "Points", "bp_price", 0, MostPoints);
            bool effects = Bit(was, HasEffects);
            if (effects && was["wk_prm_hp_rcv"].Int > 0)
                yield return new(new(item, name, "Curación", "PS que recupera (255 todos, 254 la mitad, 253 un cuarto)", "Heal", row["wk_prm_hp_rcv"].Int, 1, 255, NdsValueKind.Number), v =>
                {
                    // The strength of a medicine repeats what it heals.
                    if (row["atc"].Int == row["wk_prm_hp_rcv"].Int)
                        row["atc"].Int = v;
                    row["wk_prm_hp_rcv"].Int = v;
                });
            if (effects && (Bit(was, RestoresPp) || Bit(was, RestoresAllPp)))
                yield return L("Curación", "PP que recupera (127 todos)", "Pp", "wk_prm_pp_rcv", 1, 127);
            else if (effects && (was["wk_prm_hp_rcv"].Int > 0 || Cures.Any(c => Bit(was, c.Bit))) && Effort.All(e => was[e.Field].Int == 0))
                foreach (var (bit, cure) in Cures)
                    yield return new(new(item, name, "Curación", cure, "Cure" + bit, Bit(row, bit) ? 1 : 0, 0, 1, NdsValueKind.Flag), v => row["flags0"].Int = row["flags0"].Int & ~(1 << bit) | v << bit);
            if (effects)
                foreach (var (at, stat) in Effort.Where(e => was[e.Field].Int != 0))
                    yield return L("Puntos de esfuerzo", (was[at].Int > 0 ? "Sube " : "Baja ") + stat, "Effort_" + at, at, was[at].Int > 0 ? 1 : -MostEffort, was[at].Int > 0 ? MostEffort : -1);
            if (effects)
                foreach (var (at, boost) in Boosts.Where(b => was[b.Field].Int != 0))
                    yield return L("En combate", boost + " (niveles)", "Boost_" + at, at, 1, 6);
            if (item is Repel or SuperRepel or MaxRepelItem)
                yield return new(new(item, name, "Uso", "Pasos que dura (de 5 en 5)", "Steps", row["atc"].Int * StepsEach, StepsEach, 255 * StepsEach, NdsValueKind.Number), v => row["atc"].Int = v / StepsEach);
            else if (was["eqp"].Int > 0 && was["atc"].Int > 0 && was["atc"].Int < 255)
                yield return L("En combate", "Fuerza del efecto al llevarlo", "Force", "atc", 1, 255);
            if (was["nage_atc"].Int > 0)
                yield return L("En combate", "Potencia con Lanzamiento", "Fling", "nage_atc", 1, 250);
            if (effects && Enumerable.Range(1, 3).Any(i => was["wk_friend" + i].Int != 0))
                for (int i = 1; i <= 3; i++)
                    yield return L("Amistad al usarlo", Friendship[i - 1], "Friend" + i, "wk_friend" + i, -MostFriendship, MostFriendship);
        }
    }

    private void CheckItems(BdspTables t, IReadOnlyDictionary<string, int> edits, HashSet<int> items)
    {
        var rows = t.Peek(P, "ItemTable")["Item"];
        if (edits.Any(e => e.Key.EndsWith(":Steps", StringComparison.Ordinal) && e.Value % StepsEach != 0))
            throw new ArgumentException("Los pasos de un repelente van de 5 en 5.");
        var shops = t.Peek(M, "ShopTable");
        foreach (var (list, field, coin) in new[] { ("FS", "price", "dinero"), ("FixedShop", "price", "dinero"), ("BPShop", "bp_price", "Puntos de Batalla") })
            if (shops[list].Items.Select(r => r["ItemNo"].Int).FirstOrDefault(i => items.Contains(i) && rows[i][field].Int <= 0) is > 0 and var free)
                throw new ArgumentException($"{ItemNames[free]} se vende por {coin}: su precio debe ser al menos 1.");
    }

    private static readonly string[] Brackets = [.. Enumerable.Range(0, 10).Select(i => $"Nivel {i * 10 + 1} a {i * 10 + 10}")];
    // The last row is not an object: it has what the others add up to.
    private IEnumerable<Location> PickupCells(Func<string, string, UnityValue> table)
    {
        var rows = table(M, "MonohiroiTable")["MonoHiroi"].Items;
        for (int i = 0; i < rows.Count - 1; i++)
            yield return At(new(0, "Objetos que puede encontrar", "Objetos", "Objeto " + (i + 1), "Item" + i, rows[i]["ID"].Int, 1, ItemNames.Count - 1, NdsValueKind.Item), rows[i]["ID"]);
        for (int level = 0; level < Brackets.Length; level++)
            for (int i = 0; i < rows.Count - 1; i++)
                yield return Rate(rows[i]["Ratios"].Raw!, level, new(level + 1, Brackets[level], "Probabilidad (%), que en total debe sumar 100", $"{i + 1} · {ItemNames[rows[i]["ID"].Int]}", "Rate" + i, rows[i]["Ratios"].Raw![level], 0, 100, NdsValueKind.Number));
    }
    // The percentages of an object are a list of bytes.
    private static Location Rate(byte[] rates, int level, NdsCell cell) => new(cell, v => rates[level] = (byte)v);
    private static void CheckPickup(BdspTables t)
    {
        var rows = t.Peek(M, "MonohiroiTable")["MonoHiroi"].Items;
        for (int level = 0; level < Brackets.Length; level++)
            if (rows.SkipLast(1).Sum(r => r["Ratios"].Raw![level]) is not 100 and var sum)
                throw new ArgumentException($"Recogida · {Brackets[level]}: las probabilidades deben sumar 100 y ahora suman {sum}.");
    }

    private Dictionary<string, int> RandomItems(NdsDataOptions options)
    {
        var (low, high) = (options.ItemPriceLow, options.ItemPriceHigh);
        if (low < 1 || high > 1000 || low > high)
            throw new ArgumentException("Los precios deben variar entre el 1 y el 1000 %, y el mínimo no puede ser mayor que el máximo.", nameof(options));
        var edits = new Dictionary<string, int>();
        foreach (var cell in Read(NdsSection.Items).Where(c => options.InScope(c.Entry) && c.Value > 0 && (c.Local == "Price" || c.Local == "Points" && options.ItemPoints)))
        {
            long value = (long)cell.Value * (low + Gen5Randomizer.Index(options.Seed, "price/" + cell.Key, high - low + 1));
            // Money goes by tens, as in the game; a Battle Point cannot be split.
            edits[cell.Key] = (int)Math.Clamp(cell.Local == "Price" ? (value + 500) / 1000 * 10 : (value + 50) / 100, cell.Local == "Price" ? 10 : 1, cell.Max);
        }
        return edits;
    }

    private Dictionary<string, int> RandomPickup(NdsDataOptions options)
    {
        var slots = Read(NdsSection.Pickup).Where(c => c.Kind == NdsValueKind.Item && options.InScope(c.Entry) && Movable(c.Value)).ToArray();
        if (slots.Length == 0 || options.PickupItems == Gen5ItemMode.Keep)
            return [];
        int[] items = NdsItemPools.Field(new Gen5RandomizerOptions(options.Seed) { FieldItems = options.PickupItems, BanBadItems = options.PickupNoBad, BanLuckyEgg = options.PickupNoLuckyEgg }, 5, true, [.. slots.Select(c => c.Value)], Works);
        return slots.Zip(items).ToDictionary(z => z.First.Key, z => z.Second);
    }
}
