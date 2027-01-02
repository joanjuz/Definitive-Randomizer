#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>
/// Mechanics of Diamond, Platinum and HeartGold with code of their own (native/nds/gen4-mechanics). The block is added at the end of the first
/// autoload section of the ARM9, so the game itself loads it in the free part of its instruction memory; the ARM9 grows and nothing of it moves.
/// Each mechanic replaces 4 bytes of the game by a call to the block. Every address was measured on the original executables, so only those,
/// identified by their CRC32, take these mechanics.
/// </summary>
internal static class Gen4Code
{
    internal const int MaximumGrowth = 0x4000;
    private const uint Magic = 0x34475244, AutoloadAddress = 0x01FF8000;
    private const int Experience = 0x08, Shiny = 0x0A, Caps = 0x10, Candy = 0x22, Repel = 0x24, Cure = 0x26, Remember = 0x28, Rename = 0x2A, Mint = 0x2C, Messages = 0x30, Shop = 0x80, ShopRows = 48, Unlimited = 0x140, UnlimitedSize = 72, Teams = 0x190, TeamRows = 160, Uses = 0x418, EntryTable = 0x598, ConfigSize = 0x5E0;
    /// <summary>Numbers that no item uses in the three games.</summary>
    internal const int CandyItem = 134, RepelItem = 133, CureItem = 132, RememberItem = 131, RenameItem = 130, MintItem = 129;
    internal const string CandyName = "Endless Candy", RepelName = "Endless Repel", CureName = "Endless Cure", RememberName = "Move Album", RenameName = "Name Tag", MintName = "Nature Mint";

    private static readonly string[] Games = ["ADAE", "CPUE", "IPKE"];

    // (overlay or -1 for the ARM9, address, original 4 bytes) in Diamond, Platinum and HeartGold.
    private static readonly Dictionary<Gen4CodeEntry, (int Overlay, uint Address, uint Original)[]> Hooks = new()
    {
        [Gen4CodeEntry.Experience] = [(11, 0x223A9EE, 0x980D9912), (16, 0x22490C6, 0x980E9913), (12, 0x2245AEA, 0x980E9913)],
        [Gen4CodeEntry.CandyLevel] = [(-1, 0x2084426, 0xFEC9F7E2), (-1, 0x209656A, 0xFF81F7DD), (-1, 0x208FEE6, 0xFB2BF7DE)],
        [Gen4CodeEntry.WildPersonality] = [(-1, 0x2066DAE, 0xFD69F001), (-1, 0x2074062, 0xFDCBF001), (-1, 0x206E126, 0xFE81F001)],
        [Gen4CodeEntry.GiftPersonality] = [(-1, 0x2066B84, 0xFF32F7B4), (-1, 0x2073E38, 0xFA56F7A9), (-1, 0x206DEF0, 0xFF28F7B1)],
        [Gen4CodeEntry.RestoreItems] = [(-1, 0x2047F7C, 0xFDA8F023), (-1, 0x205272C, 0xFD76F027), (-1, 0x20523E2, 0xFA69F022)],
        [Gen4CodeEntry.KeepItem] = [(-1, 0x206EDD8, 0x1C0F1C06), (-1, 0x207D610, 0x1C0F1C06), (-1, 0x2078438, 0x1C0F1C06)],
        [Gen4CodeEntry.GiveItems] = [(-1, 0x203784C, 0xFC84F037), (-1, 0x203D214, 0xFBBCF040), (-1, 0x203E406, 0xF9C9F03A)],
        [Gen4CodeEntry.UseItem] = [(75, 0x21E923A, 0xBD382000), (84, 0x223DC76, 0xBD382000), (15, 0x21FBA76, 0xBD382000)],
        [Gen4CodeEntry.RepelStep] = [(6, 0x224C258, 0x29007801), (6, 0x2246C00, 0x29007801), (2, 0x224BAF0, 0x29007801)],
        [Gen4CodeEntry.ShopSpecial] = [(-1, 0x203FDF6, 0xFAEBF1FD), (-1, 0x2046BE6, 0xF8DDF206), (-1, 0x2048184, 0xFDD6F20E)],
        [Gen4CodeEntry.ShopCommon] = [(-1, 0x203FDAA, 0xFB11F1FD), (-1, 0x2046B8A, 0xF90BF206), (-1, 0x204811A, 0xFE0BF20E)],
        [Gen4CodeEntry.ShopPrice] = [(6, 0x223E09C, 0xFCB4F000), (7, 0x224DD6C, 0xFD90F000), (3, 0x22578C4, 0xFC2CF000)],
        [Gen4CodeEntry.ShopAmount] = [(6, 0x223E11A, 0x28635A68), (7, 0x224DDFE, 0x28635A68), (3, 0x2257904, 0x28635A68)],
        [Gen4CodeEntry.ShopBuy] = [(6, 0x223E7CA, 0xFAB5F630), (7, 0x224E5DE, 0xFFC7F62E), (3, 0x2257E9A, 0xFA7DF620)],
        [Gen4CodeEntry.CandyMore] = [(-1, 0x20765F0, 0x5C601C04), (-1, 0x2085C54, 0x5C601C04), (-1, 0x2081C54, 0x5C601C04)],
        [Gen4CodeEntry.TeamChoose] = [(-1, 0x206ABFC, 0xF8F0F000), (-1, 0x20791A8, 0xF8F0F000), (-1, 0x20733F8, 0xF8EEF000)],
        [Gen4CodeEntry.TeamBuild] = [(-1, 0x206AE40, 0xFFD6F7FF), (-1, 0x20793EC, 0xFFD6F7FF), (-1, 0x207363A, 0xFFD5F7FF)],
        [Gen4CodeEntry.TeamPrizeData] = [(11, 0x2234D1E, 0xF85FF636), (16, 0x22431DE, 0xF8D5F636), (12, 0x223FB52, 0xFD41F633)],
        [Gen4CodeEntry.TeamPrize] = [(11, 0x2234D28, 0xF862F636), (16, 0x22431E8, 0xF8D8F636), (12, 0x223FB5A, 0xFD45F633)],
    };
    // Overlays other than the battle one, whose code is known by its CRC32.
    private static readonly Dictionary<int, uint>[] KnownOverlays =
        [new() { [75] = 0xCC1408EF, [6] = 0x0AE6A693 }, new() { [84] = 0x32FDBD2F, [6] = 0xE6C5F31B, [7] = 0x95DC697D }, new() { [15] = 0x763883AF, [2] = 0x490FA7E1, [3] = 0x723BED38 }];
    /// <summary>Overlays of the game that only these mechanics change, with their CRC32.</summary>
    internal static IReadOnlyDictionary<int, uint> OverlaysOf(string gameCode) => Array.IndexOf(Games, gameCode) is >= 0 and var game ? KnownOverlays[game] : new Dictionary<int, uint>();
    /// <summary>«movs r1, #0x84» before the test that forbids the Bag in link and Battle Frontier battles: position in the battle overlay.</summary>
    // The badges, compared with eight: with them every Pokémon obeys. They are compared with zero.
    private const string Obedience = "082802DB..B00020F8BD";
    private static readonly int[] BagCheck = [0x10082, 0x10D5C, 0x1131C];
    /// <summary>Position in the ARM9 of the rows (data, icon, palette, GBA number) of the items.</summary>
    private static readonly int[] ItemRows = [0xF85B4, 0xF0CC4, 0x100194];
    /// <summary>The uses of the items: position in the ARM9 of the three addresses of the table, the table and how many it has.</summary>
    private static readonly (int Code, uint Table, int Count)[] ItemUses = [(0x5CE74, 0x20F7260, 23), (0x68420, 0x20EF79C, 25), (0x649AC, 0x20FE264, 30)];
    /// <summary>The table of commands of the scripts and one that does nothing in it.</summary>
    private static readonly (uint Table, int Command)[] NatureCommands = [(0x20F355C, 0x21E), (0x20EAC58, 0x21E), (0x20FAD00, 0x1DB)];
    /// <summary>The scripts all the maps share, how many there are and the file with their messages.</summary>
    private static readonly (int File, int Count, int Text)[] SharedScripts = [(205, 50, 199), (211, 58, 213), (3, 72, 40)];
    /// <summary>
    /// The routine that opens the main counter of a shop: position in the ARM9 of the part that turns badges into six steps, and address of its table.
    /// </summary>
    private static readonly (int Code, uint Table)[] Counter = [(0x3FD36, 0x20F4218), (0x46B16, 0x20EBAFC), (0x480A2, 0x20FBF22)];
    private const int OrdinaryRows = 19;
    /// <summary>What the main counter can also sell; the same as in Brilliant Diamond and Shining Pearl, with what these games have.</summary>
    internal static readonly IReadOnlyList<BDSP.BdspBadgeShop.Group> ShopGroups =
        [.. BDSP.BdspBadgeShop.Groups.Take(3).Select(g => g with { Name = g.Name.Replace(", Hielo", "", StringComparison.Ordinal), Items = [.. g.Items.Where(i => i <= 327)] }), new("Menta de naturaleza", [MintItem], 6)];
    /// <summary>Lists of the special shops (address in the ARM9 and how many), and the line of the shops for who has too little money.</summary>
    private static readonly (uint Table, int Count)[] Specials = [(0x2105E10, 19), (0x2100B1C, 20), (0x210FA3C, 30)];
    private static readonly (int File, int Line)[] NoMoney = [(488, 3), (543, 3), (435, 11)];
    private static readonly int[] BagText = [7, 7, 10];

    internal static bool Has(NdsTweakOptions o) => o.PersistentItems || o.ExperiencePercent != 0 || !string.IsNullOrEmpty(o.PlayerLevelCaps) || o.ShinyRolls != 0 || NoTrainerBag(o) || o.SwitchChanges.HasFlag(BDSP.BdspChange.TradesObey) || Endless(o) || Menu(o) || o.SeveralCandies || o.SinglePurchase || !string.IsNullOrEmpty(o.UnlimitedItems) || !string.IsNullOrEmpty(o.BadgeShop);
    private static bool Endless(NdsTweakOptions o) => o.EndlessRepel || o.EndlessCandy || o.EndlessCure;
    private static bool Menu(NdsTweakOptions o) => o.RememberMoves || o.RenameInMenu;
    private static bool NoTrainerBag(NdsTweakOptions o) => o.SwitchChanges.HasFlag(BDSP.BdspChange.NoTrainerBag);

    /// <summary>Why this ROM cannot take these mechanics, or null when it can.</summary>
    internal static string? Problem(Gen4Data data)
    {
        if (NdsTweaks.Problem(data) is { } problem)
            return problem;
        int game = Array.IndexOf(Games, data.Profile.GameCode);
        if (game < 0)
            return "estas mecánicas solo están medidas en Diamante, Platino y HeartGold";
        return KnownOverlays[game].Append(new(data.Profile.BattleOverlay, data.Profile.BattleOverlayCrc32)).All(o => Original(data, o.Key, o.Value))
            ? null : "el romhack modifica el código donde se aplican estas mecánicas";
    }

    private static bool Original(Gen4Data data, int overlay, uint crc)
    {
        try
        {
            return Gen5Data.Crc32(data.OriginalOverlay(overlay)) == crc;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>Applies the mechanics of <paramref name="options"/> on the current ARM9 and overlays; <paramref name="files"/> gets the data of the new items.</summary>
    internal static void Apply(Gen4Data data, NdsTweakOptions options, ref byte[] arm9, Func<int, byte[]> overlay, Func<Narc> text, Func<Narc> items, Func<Narc> scripts, List<Gen5Change> changes)
    {
        if (Problem(data) is { } problem)
            throw new ArgumentException("Mecánica no disponible: " + problem + ".", nameof(options));
        int game = Array.IndexOf(Games, data.Profile.GameCode);
        if (NoTrainerBag(options))
        {
            byte[] battle = overlay(data.Profile.BattleOverlay);
            int at = BagCheck[game];
            if (BinaryPrimitives.ReadUInt32LittleEndian(battle.AsSpan(at)) != 0x42082184)
                throw new InvalidDataException("Ese ajuste ya está aplicado (la mochila contra entrenadores).");
            battle[at] = 0x85;
            changes.Add(new Gen5Change("Mecánicas", "Mochila contra entrenadores", 1, 0));
        }
        if (options.SwitchChanges.HasFlag(BDSP.BdspChange.TradesObey))
        {
            int battle = data.Profile.BattleOverlay, at = Gen5SinglePurchase.Find(data.OriginalOverlay(battle), Obedience);
            if (at < 0)
                throw new InvalidDataException("No se encontró la comprobación de obediencia.");
            byte[] code = overlay(battle);
            if (BinaryPrimitives.ReadUInt16LittleEndian(code.AsSpan(at)) != 0x2808)
                throw new InvalidDataException("Ese ajuste ya está aplicado (la obediencia de los intercambiados).");
            code[at] = 0;
            changes.Add(new Gen5Change("Mecánicas", "Los Pokémon intercambiados siempre obedecen", 0, 1));
        }
        if (!Has(options with { SwitchChanges = 0 }))
            return;
        arm9 = Ensure(arm9, data.Profile.Kind, game, overlay);
        int config = ConfigAt(arm9);
        if (options.ExperiencePercent != 0)
        {
            if (options.ExperiencePercent is < BDSP.BdspExtras.LeastExperience or > BDSP.BdspExtras.MostExperience)
                throw new ArgumentException($"La experiencia debe estar entre el {BDSP.BdspExtras.LeastExperience} y el {BDSP.BdspExtras.MostExperience} %.");
            int before = U16(arm9, config + Experience);
            U16(arm9, config + Experience, options.ExperiencePercent);
            Link(arm9, game, overlay, Gen4CodeEntry.Experience);
            changes.Add(new Gen5Change("Mecánicas", "Experiencia de los combates (%)", before == 0 ? 100 : before, options.ExperiencePercent));
        }
        if (options.PlayerLevelCaps is { Length: > 0 } levels)
        {
            int[] caps = BDSP.BdspExtras.Caps(levels);
            for (int i = 0; i < caps.Length; i++)
            {
                if (arm9[config + Caps + i] != caps[i])
                    changes.Add(new Gen5Change("Tope de nivel", i == caps.Length - 1 ? "Hasta ganar la Liga" : $"Con {i} medallas", arm9[config + Caps + i], caps[i]));
                arm9[config + Caps + i] = (byte)caps[i];
            }
            Link(arm9, game, overlay, Gen4CodeEntry.Experience, Gen4CodeEntry.CandyLevel);
        }
        if (options.ShinyRolls != 0)
        {
            if (options.ShinyRolls is < 2 or > BDSP.BdspExtras.MostRolls)
                throw new ArgumentException("Las tiradas de shiny deben estar entre 2 y " + BDSP.BdspExtras.MostRolls + ".");
            int before = U16(arm9, config + Shiny);
            U16(arm9, config + Shiny, options.ShinyRolls);
            Link(arm9, game, overlay, Gen4CodeEntry.WildPersonality, Gen4CodeEntry.GiftPersonality);
            changes.Add(new Gen5Change("Mecánicas", "Tiradas para que salga un shiny", Math.Max(1, before), options.ShinyRolls));
        }
        if (options.PersistentItems)
        {
            if (Linked(arm9, game, overlay, Gen4CodeEntry.RestoreItems))
                throw new InvalidDataException("Los objetos persistentes ya están activados.");
            Link(arm9, game, overlay, Gen4CodeEntry.RestoreItems);
            changes.Add(new Gen5Change("Mecánicas", "Objetos persistentes", 0, 1));
        }
        if (options.SeveralCandies)
        {
            if (Linked(arm9, game, overlay, Gen4CodeEntry.CandyMore))
                throw new InvalidDataException("Dar varios caramelos seguidos ya está activado.");
            Link(arm9, game, overlay, Gen4CodeEntry.CandyMore);
            changes.Add(new Gen5Change("Mecánicas", "Varios caramelos seguidos", 0, 1));
        }
        if (options.BadgeShop is { Length: > 0 } sold)
        {
            int[] badges = BDSP.BdspBadgeShop.Parse(sold, ShopGroups);
            SellByBadges(arm9, game, config, badges, changes);
            // The mint does not exist in these games: it is made the first time it is sold.
            if (badges[^1] != BDSP.BdspBadgeShop.NotSold && U16(arm9, config + Mint) == 0)
            {
                Items(data, new NdsTweakOptions(), arm9, game, config, overlay, text(), items(), changes, mint: true);
                MenuItems(new NdsTweakOptions(), arm9, game, config, text(), items(), scripts(), mint: true);
            }
        }
        if (options.SinglePurchase || options.UnlimitedItems is { Length: > 0 })
        {
            bool had = Linked(arm9, game, overlay, Gen4CodeEntry.ShopSpecial);
            if (!had && !options.SinglePurchase)
                throw new ArgumentException("Los objetos sin límite son para la compra única, que no está activada.");
            int[] before = UnlimitedItems(arm9, game), now = options.UnlimitedItems is { Length: > 0 } free ? BDSP.BdspSinglePurchase.Parse(free) : before;
            if (now.Any(i => i >= UnlimitedSize * 8))
                throw new ArgumentException("La lista de objetos sin límite de la compra única tiene un número que no es de un objeto.");
            if (had && now.SequenceEqual(before))
                throw new InvalidDataException("La compra única ya está activada con esos objetos sin límite.");
            arm9.AsSpan(config + Unlimited, UnlimitedSize).Clear();
            foreach (int item in now)
                arm9[config + Unlimited + item / 8] |= (byte)(1 << item % 8);
            if (!had)
            {
                Link(arm9, game, overlay, Gen4CodeEntry.ShopSpecial, Gen4CodeEntry.ShopCommon, Gen4CodeEntry.ShopPrice, Gen4CodeEntry.ShopAmount, Gen4CodeEntry.ShopBuy);
                var (file, line) = NoMoney[game];
                text().Files[file] = Gen4Text.Replace(text().Files[file], new Dictionary<int, string> { [line] = "You don’t have enough money, or\\nyou’ve already bought this item." });
                changes.Add(new Gen5Change("Mecánicas", "Compra única en las tiendas especiales", 0, 1));
            }
            if (!now.SequenceEqual(before))
                changes.Add(new Gen5Change("Mecánicas", "Objetos sin límite en la compra única", before.Length, now.Length));
        }
        if (Endless(options) || Menu(options))
            Items(data, options, arm9, game, config, overlay, text(), items(), changes);
        if (Menu(options))
            MenuItems(options, arm9, game, config, text(), items(), scripts());
    }

    /// <summary>The items the special shops sell now, and the ones without a limit of purchases (empty without that mechanic).</summary>
    internal static (IReadOnlyList<int> Sold, IReadOnlyList<int> Unlimited) SpecialShops(Gen4Data data, byte[] arm9)
    {
        int game = Array.IndexOf(Games, data.Profile.GameCode);
        var sold = new SortedSet<int>();
        for (int i = 0; i < Specials[game].Count; i++)
            for (int at = (int)(U32(arm9, (int)(Specials[game].Table - Ram) + i * 4) - Ram); U16(arm9, at) is not 0xFFFF and var item; at += 2)
                sold.Add(item);
        return ([.. sold], UnlimitedItems(arm9, game));
    }
    /// <summary>Whose the extra teams of the trainers are: trainer, file of the first one and how many.</summary>
    internal static IReadOnlyList<(int Trainer, int First, int Count)> TeamsOf(byte[] arm9)
    {
        var rows = new List<(int, int, int)>();
        if (Find(arm9) < 0)
            return rows;
        for (int at = ConfigAt(arm9) + Teams; U16(arm9, at) != 0; at += 4)
            rows.Add((U16(arm9, at), U16(arm9, at + 2) & 0x3FFF, U16(arm9, at + 2) >> 14));
        return rows;
    }

    internal static void WriteTeams(Gen4Data data, ref byte[] arm9, Func<int, byte[]> overlay, IReadOnlyList<(int Trainer, int First, int Count)> rows)
    {
        if (Problem(data) is { } problem)
            throw new ArgumentException("Varios equipos por entrenador no disponibles: " + problem + ".");
        if (rows.Count > TeamRows)
            throw new ArgumentException($"Caben hasta {TeamRows} entrenadores con varios equipos.");
        int game = Array.IndexOf(Games, data.Profile.GameCode);
        arm9 = Ensure(arm9, data.Profile.Kind, game, overlay);
        int at = ConfigAt(arm9) + Teams;
        arm9.AsSpan(at, (TeamRows + 1) * 4).Clear();
        foreach (var (trainer, first, count) in rows)
        {
            U16(arm9, at, trainer);
            U16(arm9, at + 2, first | count << 14);
            at += 4;
        }
        Link(arm9, game, overlay, Gen4CodeEntry.TeamChoose, Gen4CodeEntry.TeamBuild, Gen4CodeEntry.TeamPrizeData, Gen4CodeEntry.TeamPrize);
    }

    private static int[] UnlimitedItems(byte[] arm9, int game) => Find(arm9) is >= 0 and var config
        ? [.. Enumerable.Range(1, UnlimitedSize * 8 - 1).Where(i => (arm9[config + Unlimited + i / 8] >> i % 8 & 1) != 0)] : [];

    private static void SellByBadges(byte[] arm9, int game, int config, int[] badges, List<Gen5Change> changes)
    {
        var (code, table) = Counter[game];
        int rows = code + 0x5E, literal = code + 0x7E + (game == 2 ? 4 : 0);
        uint ours = Gen4CodePayload.Base + Shop;
        int[] before = SoldByBadges(arm9, game) ?? [.. ShopGroups.Select(_ => BDSP.BdspBadgeShop.NotSold)];
        if (U32(arm9, literal) != ours)
        {
            // cmp r6, #8; bhi: from here the game chose one of six steps. Now the table itself asks for badges.
            if (U32(arm9, code) != 0xD81A2E08 || U16(arm9, rows) != 0x2A00 + OrdinaryRows || U32(arm9, literal) != table)
                throw new InvalidDataException("Otra modificación ocupa la rutina de las tiendas.");
            ushort[] steps = [0x2E08, 0xD900, 0x2608, 0x1C71, 0xE018];
            for (int i = 0; i < steps.Length; i++)
                U16(arm9, code + i * 2, steps[i]);
            int[] asked = [0, 1, 2, 4, 6, 8, 9];
            for (int i = 0; i < OrdinaryRows; i++)
            {
                int from = (int)(table - Ram) + i * 4;
                U16(arm9, config + Shop + i * 4, U16(arm9, from));
                U16(arm9, config + Shop + i * 4 + 2, asked[U16(arm9, from + 2)]);
            }
            U32(arm9, literal, ours);
        }
        int row = OrdinaryRows;
        foreach (var (group, badge) in ShopGroups.Zip(badges).Where(g => g.Second != BDSP.BdspBadgeShop.NotSold))
            foreach (int item in group.Items)
            {
                U16(arm9, config + Shop + row * 4, item);
                U16(arm9, config + Shop + row++ * 4 + 2, badge + 1);
            }
        U16(arm9, rows, 0x2A00 + row);
        for (int i = 0; i < ShopGroups.Count; i++)
            if (before[i] != badges[i])
                changes.Add(new Gen5Change("Tiendas por medallas", ShopGroups[i].Name, before[i], badges[i]));
        if (row > ShopRows)
            throw new InvalidDataException("La tienda por medallas no cabe.");
    }

    /// <summary>The badges each group asks for in this program, or null when nothing was added to the shops.</summary>
    internal static string? SoldByBadges(Gen4Data data, byte[] arm9) => Array.IndexOf(Games, data.Profile.GameCode) is >= 0 and var game && SoldByBadges(arm9, game) is { } sold ? string.Join(',', sold) : null;
    private static int[]? SoldByBadges(byte[] arm9, int game)
    {
        int code = Counter[game].Code;
        if (U32(arm9, code + 0x7E + (game == 2 ? 4 : 0)) != Gen4CodePayload.Base + Shop)
            return null;
        int config = ConfigAt(arm9), count = U16(arm9, code + 0x5E) & 0xFF;
        var sold = Enumerable.Range(OrdinaryRows, count - OrdinaryRows).ToDictionary(i => U16(arm9, config + Shop + i * 4), i => U16(arm9, config + Shop + i * 4 + 2) - 1);
        return [.. ShopGroups.Select(g => sold.TryGetValue(g.Items[0], out int badge) ? badge : BDSP.BdspBadgeShop.NotSold)];
    }

    private static void Items(Gen4Data data, NdsTweakOptions options, byte[] arm9, int game, int config, Func<int, byte[]> overlay, Narc text, Narc items, List<Gen5Change> changes, bool mint = false)
    {
        var messages = new List<string>();
        int bag = BagText[game], line = Gen4Text.Read(text.Files[bag]).Count;
        // «{0} used the {1}» as the game writes it, with its own variables.
        string used = Gen4Text.Read(text.Files[bag])[game == 2 ? 65 : 64];
        used = used[..(used.IndexOf("\\p", StringComparison.Ordinal) is > 0 and var cut ? cut : throw new InvalidDataException("El texto de la Mochila no tiene la forma esperada."))];
        void Add(int slot, int item, int like, int number, string name, string plural, string description, params string[] results)
        {
            if (U16(arm9, config + slot) != 0)
                throw new InvalidDataException(name + " ya existe en esta ROM.");
            int rows = ItemRows[game];
            if (U16(arm9, rows + item * 8) != 0)
                throw new InvalidDataException("El número de objeto " + item + " ya está en uso.");
            // A record of its own: like the ordinary item, but in the key items and impossible to throw away, sell or give.
            byte[] record = (byte[])items.Files[U16(arm9, rows + like * 8)].Clone();
            BinaryPrimitives.WriteUInt16LittleEndian(record, (ushort)(slot == Mint ? BDSP.BdspBadgeShop.MintPrice : 0));
            int pocket = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(8)) & ~(0xF << 7) | 7 << 7 | 1 << 5;
            if (slot != Mint)
                BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(8), (ushort)pocket);
            U16(arm9, rows + item * 8, items.Files.Count);
            items.Files.Add(record);
            for (int i = 2; i <= 6; i += 2)
                U16(arm9, rows + item * 8 + i, U16(arm9, rows + like * 8 + i));
            U16(arm9, config + slot, item);
            for (int i = 0; i < results.Length; i++)
                U16(arm9, config + Messages + (number + i) * 2, line + messages.Count + i);
            messages.AddRange(results.Select(r => used + "\\p" + r));
            int names = data.Profile.ItemNamesText;
            void Line(int file, string value) => text.Files[file] = Gen4Text.Replace(text.Files[file], new Dictionary<int, string> { [item] = value });
            string article = Gen4Text.Read(text.Files[names + (game == 0 ? 2 : 1)])[like];
            string ordinary = Gen4Text.Read(text.Files[names])[like];
            if (game == 0)
                Line(names + 1, name.ToUpperInvariant());
            Line(names + (game == 0 ? 2 : 1), name[0] == 'E' ? article.Replace(ordinary, name, StringComparison.Ordinal).Replace("a ", "an ", StringComparison.Ordinal) : article.Replace(ordinary, name, StringComparison.Ordinal));
            Line(names + (game == 0 ? 3 : 2), plural);
            Line(names, name);
            Line(data.Profile.ItemDescriptionsText, description);
            changes.Add(new Gen5Change("Objetos nuevos", name, 0, item));
        }
        if (options.EndlessCandy)
            Add(Candy, CandyItem, 50, 0, CandyName, "Endless Candies", "A candy that never runs out.\\nIt raises the level of a single Pokémon\\nby one.");
        if (options.EndlessRepel)
            Add(Repel, RepelItem, 77, 0, RepelName, "Endless Repels", "A repellent that never runs out.\\nUse it to turn it on and use it again\\nto turn it off.", "It will repel weak wild Pokémon\\nuntil you turn it off.", "It was turned off.");
        if (options.EndlessCure)
            Add(Cure, CureItem, 77, 2, CureName, "Endless Cures", "A medicine that never runs out.\\nIt fully heals all the Pokémon\\nin your party.", "Your Pokémon were fully healed!");
        if (options.RememberMoves)
            Add(Remember, RememberItem, 77, 0, RememberName, "Move Albums", "An album with every move your\\nPokémon have known. Use it to have\\none of them remember a move.");
        if (options.RenameInMenu)
            Add(Rename, RenameItem, 77, 0, RenameName, "Name Tags", "A tag to write on. Use it to give\\na new nickname to a Pokémon\\nin your party.");
        if (mint)
            Add(Mint, MintItem, 77, 0, MintName, "Nature Mints", "A leaf with a strong smell. It changes\\nthe nature of a Pokémon to the one\\nyou choose.");
        // The icon of the endless cure is the one of the Full Restore.
        if (options.EndlessCure)
            for (int i = 2; i <= 6; i += 2)
                U16(arm9, ItemRows[game] + CureItem * 8 + i, U16(arm9, ItemRows[game] + 23 * 8 + i));
        if (messages.Count > 0)
            text.Files[bag] = Gen4Text.Replace(text.Files[bag], new Dictionary<int, string>(), messages);
        if (!mint)
            Link(arm9, game, overlay, Gen4CodeEntry.KeepItem, Gen4CodeEntry.GiveItems);
        if (options.EndlessRepel || options.EndlessCure)
            Link(arm9, game, overlay, Gen4CodeEntry.UseItem);
        if (options.EndlessRepel)
            Link(arm9, game, overlay, Gen4CodeEntry.RepelStep);
    }

    /// <summary>The items that open a screen of the game: a use of their own and the script it starts.</summary>
    private static void MenuItems(NdsTweakOptions options, byte[] arm9, int game, int config, Narc text, Narc items, Narc scripts, bool mint = false)
    {
        var (code, table, uses) = ItemUses[game];
        if (U32(arm9, code) != Gen4CodePayload.Base + Uses)
        {
            for (int i = 0; i < 3; i++)
                if (U32(arm9, code + i * 4) != table + i * 4)
                    throw new InvalidDataException("Otra modificación ocupa la tabla de usos de los objetos.");
            arm9.AsSpan((int)(table - Ram), uses * 12).CopyTo(arm9.AsSpan(config + Uses));
            for (int i = 0; i < 3; i++)
                U32(arm9, code + i * 4, Gen4CodePayload.Base + Uses + (uint)i * 4);
            PointUse(arm9, game, config);
            var (file, count, bank) = SharedScripts[game];
            int line = Gen4Text.Read(text.Files[bank]).Count;
            if (NdsMenuScript.Count(scripts.Files[file]) != count || line + NdsMenuScript.Lines.Length > 255)
                throw new InvalidDataException("Los guiones comunes no son los del juego.");
            text.Files[bank] = Gen4Text.Replace(text.Files[bank], new Dictionary<int, string>(), NdsMenuScript.Lines);
            scripts.Files[file] = NdsMenuScript.Add(scripts.Files[file], game == 2, RememberItem, RenameItem, MintItem, NatureCommands[game].Command, line);
        }
        foreach (var (item, icon) in new[] { (Item: RememberItem, Icon: 328, On: options.RememberMoves), (RenameItem, 437, options.RenameInMenu), (MintItem, 37, mint) }.Where(i => i.Item3).Select(i => (i.Item1, i.Item2)))
        {
            int row = ItemRows[game] + item * 8;
            byte[] record = items.Files[U16(arm9, row)];
            // Its use, and that it can be registered for the button.
            if (item != MintItem)
                record[8] |= 1 << 6;
            record[10] = (byte)uses;
            for (int i = 2; i <= 6; i += 2)
                U16(arm9, row + i, U16(arm9, ItemRows[game] + icon * 8 + i));
        }
    }

    private static void PointUse(byte[] arm9, int game, int config)
    {
        int row = config + Uses + ItemUses[game].Count * 12;
        var (commands, command) = NatureCommands[game];
        U32(arm9, (int)(commands - Ram) + command * 4, Gen4CodePayload.Base + (uint)U16(arm9, config + EntryTable + (int)Gen4CodeEntry.NatureCommand * 2) + 1);
        U32(arm9, row, Gen4CodePayload.Base + (uint)U16(arm9, config + EntryTable + (int)Gen4CodeEntry.ScriptMenu * 2) + 1);
        U32(arm9, row + 4, Gen4CodePayload.Base + (uint)U16(arm9, config + EntryTable + (int)Gen4CodeEntry.ScriptField * 2) + 1);
    }

    // ---- The block and its links ----

    private static int U16(byte[] data, int at) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
    private static void U16(byte[] data, int at, int value) => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at), checked((ushort)value));
    private static uint U32(byte[] data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
    private static void U32(byte[] data, int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(at), value);

    private const uint Ram = 0x02000000;
    // Autoload list (start, end) and where the content of the first section is, from the module parameters.
    private static (int Parameters, int List, int Content, int Size) Autoload(byte[] arm9)
    {
        for (int at = 0; at + 4 <= Math.Min(arm9.Length, 0x4000); at += 4)
        {
            if (U32(arm9, at) != 0xDEC00621 || at < 0x1C)
                continue;
            int parameters = at - 0x1C;
            long list = U32(arm9, parameters) - (long)Ram, end = U32(arm9, parameters + 4) - (long)Ram, content = U32(arm9, parameters + 8) - (long)Ram;
            if (content > 0 && content < list && list < end && end == arm9.Length && U32(arm9, (int)list) == AutoloadAddress && U32(arm9, (int)list + 8) == 0)
                return (parameters, (int)list, (int)content, (int)U32(arm9, (int)list + 4));
        }
        throw new InvalidDataException("El ARM9 no tiene la lista de secciones esperada.");
    }

    // Position of the block in the ARM9, or -1.
    private static int Find(byte[] arm9)
    {
        var (_, _, content, size) = Autoload(arm9);
        int offset = (int)(Gen4CodePayload.Base - AutoloadAddress);
        return size > offset + ConfigSize && U32(arm9, content + offset) == Magic ? content + offset : -1;
    }

    private static int ConfigAt(byte[] arm9) => Find(arm9) is >= 0 and var at ? at : throw new InvalidDataException("Falta el código de las mecánicas.");

    /// <summary>The ARM9 with the block of this version: added, or brought up to date keeping its configuration and what was linked to it.</summary>
    private static byte[] Ensure(byte[] arm9, Gen4Kind kind, int game, Func<int, byte[]> overlay)
    {
        var (block, entries) = Gen4CodePayload.Of(kind);
        block = (byte[])block.Clone();
        U32(block, 0, Magic);
        for (int i = 0; i < entries.Length; i++)
            U16(block, EntryTable + i * 2, entries[i]);
        int old = Find(arm9), offset = (int)(Gen4CodePayload.Base - AutoloadAddress);
        var linked = new List<Gen4CodeEntry>();
        if (old >= 0)
        {
            var (_, _, content, size) = Autoload(arm9);
            if (arm9.AsSpan(old + ConfigSize, size - offset - ConfigSize).TrimEnd((byte)0).SequenceEqual(block.AsSpan(ConfigSize).TrimEnd((byte)0)))
                return arm9;
            linked.AddRange(Hooks.Keys.Where(e => Linked(arm9, game, overlay, e)));
            arm9.AsSpan(old + 4, EntryTable - 4).CopyTo(block.AsSpan(4));
        }
        var (parameters, list, start, length) = Autoload(arm9);
        int next = offset + block.Length + 31 & ~31, delta = next - length;
        if (next > MaximumGrowth)
            throw new InvalidDataException("El código de las mecánicas no cabe.");
        byte[] result = new byte[arm9.Length + delta];
        arm9.AsSpan(0, start + Math.Min(length, offset)).CopyTo(result);
        block.CopyTo(result, start + offset);
        arm9.AsSpan(start + length).CopyTo(result.AsSpan(start + next));
        U32(result, list + delta + 4, (uint)next);
        U32(result, parameters, U32(arm9, parameters) + (uint)delta);
        U32(result, parameters + 4, U32(arm9, parameters + 4) + (uint)delta);
        foreach (var entry in linked)
            Point(result, game, overlay, entry);
        if (U32(result, ItemUses[game].Code) == Gen4CodePayload.Base + Uses)
            PointUse(result, game, ConfigAt(result));
        return result;
    }

    private static (byte[] Code, int At, uint Address, uint Original) Place(byte[] arm9, int game, Func<int, byte[]> overlay, Gen4CodeEntry entry)
    {
        var (id, address, original) = Hooks[entry][game];
        return id < 0 ? (arm9, (int)(address - Ram), address, original) : (overlay(id), (int)(address - OverlayAddress(game, id)), address, original);
    }

    // RAM address of the overlays with links.
    private static uint OverlayAddress(int game, int id) => (game, id) switch
    {
        (0, 11) => 0x0222D5C0, (0, 75) => 0x021E6BA0, (0, 6) => 0x022396A0,
        (1, 16) => 0x0223B140, (1, 84) => 0x0223B5A0, (1, 6) => 0x0223E140, (1, 7) => 0x02249960,
        (2, 12) => 0x022378C0, (2, 15) => 0x021F9380, (2, 2) => 0x02245B80, (2, 3) => 0x02253E20,
        _ => throw new InvalidDataException("Overlay sin medir: " + id),
    };

    private static uint Call(uint from, uint to)
    {
        int offset = (int)(to - from - 4);
        return 0xF000u | (uint)(offset >> 12 & 0x7FF) | (0xF800u | (uint)(offset >> 1 & 0x7FF)) << 16;
    }

    private static bool Linked(byte[] arm9, int game, Func<int, byte[]> overlay, Gen4CodeEntry entry)
    {
        var (code, at, address, _) = Place(arm9, game, overlay, entry);
        return Find(arm9) is >= 0 and var block && U32(code, at) == Call(address, Gen4CodePayload.Base + (uint)U16(arm9, block + EntryTable + (int)entry * 2));
    }

    private static void Point(byte[] arm9, int game, Func<int, byte[]> overlay, Gen4CodeEntry entry)
    {
        var (code, at, address, _) = Place(arm9, game, overlay, entry);
        U32(code, at, Call(address, Gen4CodePayload.Base + (uint)U16(arm9, ConfigAt(arm9) + EntryTable + (int)entry * 2)));
    }

    private static void Link(byte[] arm9, int game, Func<int, byte[]> overlay, params Gen4CodeEntry[] entries)
    {
        foreach (var entry in entries)
        {
            if (Linked(arm9, game, overlay, entry))
                continue;
            var (code, at, _, original) = Place(arm9, game, overlay, entry);
            if (U32(code, at) != original)
                throw new InvalidDataException("Otra modificación ocupa un punto que necesita la mecánica (" + entry + ").");
            Point(arm9, game, overlay, entry);
        }
    }
}
