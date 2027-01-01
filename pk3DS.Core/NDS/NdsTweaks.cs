#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;

namespace pk3DS.Core.NDS;

/// <summary>Game tweaks from Universal Pokémon Randomizer ZX (GPLv3); each one is optional.</summary>
public sealed record NdsTweakOptions
{
    /// <summary>Gen4 only (ARM9).</summary>
    public bool FastestText { get; init; }
    /// <summary>Gen4 only (script).</summary>
    public bool NationalDexAtStart { get; init; }
    public bool RunWithoutRunningShoes { get; init; }
    /// <summary>Platinum only: the Distortion World sequence is shortened.</summary>
    public bool FastDistortionWorld { get; init; }
    /// <summary>Steel no longer resists Ghost and Dark, as from Gen6 on (UPR-ZX "update type effectiveness").</summary>
    public bool UpdateTypeEffectiveness { get; init; }
    /// <summary>Every ball catches at the first throw (UPR-ZX guaranteed catching).</summary>
    public bool GuaranteedCatch { get; init; }
    /// <summary>Gen5 only: the low-HP music never plays.</summary>
    public bool DisableLowHpMusic { get; init; }
    /// <summary>Pickup finds random items, chosen with <see cref="Seed"/>.</summary>
    public bool RandomPickupItems { get; init; }
    /// <summary>New type chart (after <see cref="UpdateTypeEffectiveness"/>), chosen with <see cref="Seed"/> when it is random.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public NdsTypeChartMode TypeChart { get; init; }
    /// <summary>Match-ups chosen one by one, after <see cref="TypeChart"/> (see <see cref="NdsTypeChart.WithCells"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? ChartCells { get; init; }
    [JsonIgnore] internal bool ChangesChart => TypeChart != NdsTypeChartMode.Keep || !string.IsNullOrEmpty(ChartCells);
    /// <summary>With the inverse chart: as many immunities as the original has, among what now resists.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool InverseImmunities { get; init; }
    /// <summary>Gen4 only: TMs are not used up (as in Gen5), and HM moves can be forgotten like any other.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ReusableTms { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ForgettableHms { get; init; }
    /// <summary>Gen4 only: HP and EXP bars move twice as fast.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool FasterBars { get; init; }
    /// <summary>Gen4 only: "BULBASAUR" → "Bulbasaur".</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool LowerCaseNames { get; init; }
    /// <summary>Platinum and HeartGold: Rotom's forms take the types they have from Gen5 on.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool RotomTypes { get; init; }
    /// <summary>Every egg hatches after its first cycle.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool FastEggHatching { get; init; }
    /// <summary>Defeated Pokémon give no effort values.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool NoEvYields { get; init; }
    /// <summary>Prices by what each item is worth, for shops with random products.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool BalancedPrices { get; init; }
    /// <summary>Rare Candy costs 10 and takes the place of the last ordinary product of every shop with ordinary products.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool CheapRareCandy { get; init; }
    /// <summary>Gen5 only: the Lucky Egg the story gives becomes an ordinary item.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool NoFreeLuckyEgg { get; init; }
    /// <summary>The in-game trades take any Pokémon that is not an egg.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool TradeAnyPokemon { get; init; }
    /// <summary>Held items that are used up or lost come back after the battle.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool PersistentItems { get; init; }
    /// <summary>Brilliant Diamond and Shining Pearl only, all of them with code of their own (see <c>BdspExtras</c>). One more object: a repellent that is turned on and off and is not used up.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool EndlessRepel { get; init; }
    /// <summary>One more object: a candy that raises one level and is not used up.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool EndlessCandy { get; init; }
    /// <summary>Diamond, Platinum and HeartGold only: more candies for the same Pokémon while R is held. The other games choose how many.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool SeveralCandies { get; init; }
    /// <summary>Nine levels separated by commas: the highest of the player until each badge and until the League is won.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? PlayerLevelCaps { get; init; }
    /// <summary>Times the game rolls for a shiny Pokémon instead of one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ShinyRolls { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool RememberMoves { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool RenameInMenu { get; init; }
    /// <summary>Black, White and their sequels only: the nurse also changes the nature of a Pokémon for money.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ChangeNature { get; init; }
    /// <summary>Brilliant Diamond and Shining Pearl only: the changes that are on or off, by name.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault), JsonConverter(typeof(JsonStringEnumConverter<BDSP.BdspChange>))] public BDSP.BdspChange SwitchChanges { get; init; }
    /// <summary>Brilliant Diamond and Shining Pearl only: numbers, separated by commas, of what is never found by digging in the Grand Underground.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? DiggingBans { get; init; }
    /// <summary>Brilliant Diamond and Shining Pearl only: numbers, separated by commas, of the stones that the original game never buries and this one does.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? DiggingAdds { get; init; }
    /// <summary>The experience of battles, in percent of the original (0 keeps it).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ExperiencePercent { get; init; }
    /// <summary>Brilliant Diamond and Shining Pearl only. One more object: it heals the whole team anywhere and is not used up.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool EndlessCure { get; init; }
    /// <summary>Badges, separated by commas, that each group of <see cref="BDSP.BdspBadgeShop"/> asks for in the shops (-1: not sold); in the DS games, of <see cref="NdsTweaks.ShopGroups"/> or <see cref="NdsTweaks.ShopGroupsOf"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? BadgeShop { get; init; }
    /// <summary>Brilliant Diamond and Shining Pearl only: one of each object in the special shops, and the numbers, separated by commas, of the ones without a limit ("0": none).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool SinglePurchase { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? UnlimitedItems { get; init; }
    [JsonIgnore] internal bool NeedsSwitchCode => SinglePurchase || !string.IsNullOrEmpty(UnlimitedItems) || ExperiencePercent != 0 || EndlessCure || EndlessRepel || EndlessCandy || !string.IsNullOrEmpty(PlayerLevelCaps) || ShinyRolls != 0 || RememberMoves || RenameInMenu || ChangeNature || SeveralCandies || SwitchChanges != 0 || !string.IsNullOrEmpty(DiggingBans) || !string.IsNullOrEmpty(DiggingAdds) || !string.IsNullOrEmpty(BadgeShop);
    [JsonIgnore] public bool NeedsSeed => RandomPickupItems || InverseImmunities || TypeChart > NdsTypeChartMode.Inverse;
    public uint Seed { get; init; }
}

/// <summary>
/// Code and script tweaks for Diamond, Platinum, HeartGold, Black, White and White 2, applied the way UPR-ZX applies them (IPS
/// patches and single instructions), on the original code only: the ARM9 and every overlay must still be the original (as the
/// profile checks), the bytes to change are found in the original and must still be there, and every patched script must
/// still be its original file, so a tweak never lands on code it was not made for nor twice. Gen5's ARM9 is never touched.
/// </summary>
public static class NdsTweaks
{
    // Items Pickup may find: held items and the usual consumables (Full Restore … PP Up, Nugget), the same ids in Gen4 and Gen5.
    private static readonly int[] PickupPool = [.. NdsTrainerTools.HeldItemIds, 23, 24, 25, 26, 28, 29, 38, 39, 40, 41, 50, 51, 92];

    // UPR-ZX gen4_offsets.ini NationalDexScriptOffset, Gen4Constants.ptSpearPillarPortalScriptFile and runningShoesCheckPrefix*.
    private static int NationalDexScript(Gen4Kind kind) => kind switch { Gen4Kind.DiamondPearl => 990, Gen4Kind.Platinum => 1064, _ => 229 };
    private const int SpearPillarPortalScript = 237;

    private static string Prefix(Gen4Kind kind) => kind switch { Gen4Kind.DiamondPearl => "dp", Gen4Kind.Platinum => "plat", _ => "hgss" };

    /// <summary>Why the mechanics with code of their own cannot be applied to this ROM, or null when they can.</summary>
    public static string? OwnCodeProblem(Gen4Data data) => Gen4Code.Problem(data);
    /// <summary>Why a fifth generation game cannot take the mechanics of the battles (experience, level caps, Bag and held items), or null.</summary>
    public static string? BattleProblem(Gen5Data data) => Gen5Battle.Problem(data);
    /// <summary>The same for the items that are never used up.</summary>
    public static string? EndlessProblem(Gen5Data data) => Gen5Battle.EndlessProblem(data);
    /// <summary>The same for the chance of a shiny wild Pokémon.</summary>
    public static string? ShinyProblem(Gen5Data data) => Gen5Battle.ShinyProblem(data);
    /// <summary>Why the nurse of this game cannot remember moves, change nicknames or change natures, or null.</summary>
    public static string? NurseProblem(Gen5Data data) => Gen5NurseMenu.Problem(data);
    /// <summary>What the main counter of the shops can also sell in Diamond, Platinum and HeartGold, and the badges it asks for now (null: not sold).</summary>
    public static IReadOnlyList<BDSP.BdspBadgeShop.Group> ShopGroups => Gen4Code.ShopGroups;
    /// <summary>What the special shops of those games sell, and what the single purchase leaves without a limit.</summary>
    public static (IReadOnlyList<int> Sold, IReadOnlyList<int> Unlimited) SpecialShops(Gen4Data data) => Gen4Code.SpecialShops(data, data.Arm9());
    public static (IReadOnlyList<int> Sold, IReadOnlyList<int> Unlimited) SpecialShops(Gen5Data data) => Gen5SinglePurchase.Shops(data);
    /// <summary>Whether the special shops of this fifth generation game can sell one of each item, and how many items can be left without that limit.</summary>
    public static int MostUnlimited(Gen5Data data) => Gen5SinglePurchase.Supports(data) ? Gen5SinglePurchase.MostUnlimited(data) : 0;
    /// <summary>Why the trainers of this game cannot have several teams, or null.</summary>
    public static string? SeveralTeamsProblem(Gen5Data data) => Gen5Teams.Problem(data);
    public static IReadOnlyList<BDSP.BdspBadgeShop.Group> ShopGroupsOf(Gen5Data data) => Gen5BadgeShop.Groups(data.Profile);
    /// <summary>The badges that change what the shops of fifth generation sell.</summary>
    public static IReadOnlyList<int> Gen5ShopBadges => Gen5BadgeShop.Steps;
    public static string? SoldByBadges(Gen5Data data) => Gen5BadgeShop.Sold(data);
    public static string? SoldByBadges(Gen4Data data) => Gen4Code.SoldByBadges(data, data.Arm9());

    /// <summary>Why the ARM9 tweaks (fastest text, running without shoes) cannot be used on this ROM, or null when they can.</summary>
    public static string? Problem(Gen4Data data) => data.Unavailable.ContainsKey(Gen5Feature.Shops)
        ? "el romhack modifica el ARM9, donde se aplican los ajustes" : null;

    public static Gen5RandomizerResult Apply(Gen4Data data, NdsTweakOptions options)
    {
        if ((options.FastestText || options.RunWithoutRunningShoes || options.ReusableTms || options.ForgettableHms || options.CheapRareCandy) && Problem(data) is { } problem)
            throw new ArgumentException("Ajustes no disponibles: " + problem + ".", nameof(options));
        // What Diamond, Platinum and HeartGold have too (see Gen4Code); the rest is of Brilliant Diamond and Shining Pearl.
        if ((options with { ExperiencePercent = 0, PlayerLevelCaps = null, ShinyRolls = 0, EndlessCandy = false, EndlessRepel = false, EndlessCure = false, BadgeShop = null, SinglePurchase = false, UnlimitedItems = null,
                RememberMoves = false, RenameInMenu = false, SeveralCandies = false, SwitchChanges = options.SwitchChanges & ~(BDSP.BdspChange.NoTrainerBag | BDSP.BdspChange.QuickCenter | BDSP.BdspChange.TradesObey | BDSP.BdspChange.SecretTrades) }).NeedsSwitchCode)
            throw new ArgumentException(SwitchOnly, nameof(options));
        if (options.DisableLowHpMusic)
            throw new ArgumentException("Quitar la música de PS bajos solo está disponible en los juegos de quinta generación.", nameof(options));
        if (options.FastDistortionWorld && data.Profile.Kind != Gen4Kind.Platinum)
            throw new ArgumentException("El Mundo Distorsión rápido solo existe en Platino.", nameof(options));
        if (options.NoFreeLuckyEgg)
            throw new ArgumentException("Solo los juegos de quinta generación regalan el Huevo Suerte.", nameof(options));
        if (options.RotomTypes && data.Profile.Kind == Gen4Kind.DiamondPearl)
            throw new ArgumentException("Diamante y Perla no tienen las formas de Rotom.", nameof(options));
        var changes = new List<Gen5Change>();
        byte[]? arm9 = null;
        var scripts = new Lazy<Narc>(() => data.CopyNarc(Gen4Profile.Scripts));
        string prefix = Prefix(data.Profile.Kind);
        if (options.FastestText)
        {
            arm9 ??= data.Arm9();
            int bytes = Ips.Apply(arm9, Patch(prefix + "_instant_text.ips"));
            changes.Add(new Gen5Change("Ajustes · Texto instantáneo", "Bytes del ARM9", 0, bytes));
        }
        if (options.RunWithoutRunningShoes)
        {
            arm9 ??= data.Arm9();
            // The jump taken when the Running Shoes flag is unset is cleared (UPR-ZX applyRunWithoutRunningShoesPatch).
            byte[] check = Convert.FromHexString(data.Profile.Kind == Gen4Kind.HeartGoldSoulSilver ? "301C0C24" : "281C0C24");
            int at = Gen4Data.FindUnique(arm9, check, "la comprobación de las Deportivas en el ARM9") + 0xE;
            arm9[at] = 0;
            arm9[at + 1] = 0;
            changes.Add(new Gen5Change("Ajustes · Correr sin Deportivas", "Bytes del ARM9", 0, 2));
        }
        if (options.NationalDexAtStart)
            changes.Add(new Gen5Change("Ajustes · Pokédex Nacional desde el inicio", "Bytes del script",
                0, PatchScript(data, scripts.Value, NationalDexScript(data.Profile.Kind), prefix + "_national_dex.ips", data.Profile.Kind == Gen4Kind.HeartGoldSoulSilver ? 4 : 0)));
        if (options.FastDistortionWorld)
            changes.Add(new Gen5Change("Ajustes · Mundo Distorsión rápido", "Bytes del script", 0, PatchScript(data, scripts.Value, SpearPillarPortalScript, "pt_fast_distortion_world.ips", 12)));
        var overlays = new Dictionary<int, byte[]>();
        int battle = data.Profile.BattleOverlay;
        byte[] Battle() => overlays.TryGetValue(battle, out var o) ? o : overlays[battle] = data.ReadOverlay(battle);
        if (options.UpdateTypeEffectiveness)
        {
            // Gen4 lists (attacker, defender, multiplier×10) until 0xFE; Ghost is 7, Steel 8, Dark 17 (UPR-ZX Gen4 type table).
            byte[] overlay = Battle();
            int start = Locate(overlay, data.OriginalOverlay(battle), "000505000805", 0, "la tabla de tipos");
            int fixedCount = 0;
            for (int at = start; at + 3 <= overlay.Length && overlay[at] != 0xFE; at += 3)
                if (overlay[at + 1] == 8 && overlay[at] is 7 or 17)
                {
                    if (overlay[at + 2] != 5)
                        throw new InvalidDataException("La tabla de tipos ya está actualizada.");
                    overlay[at + 2] = 10;
                    fixedCount++;
                }
            if (fixedCount != 2)
                throw new InvalidDataException("La tabla de tipos no tiene la forma esperada.");
            changes.Add(new Gen5Change("Ajustes · Tabla de tipos de Gen6", "Bytes del overlay", 0, 2));
        }
        if (options.GuaranteedCatch)
        {
            // cmp r1, #0xFF / bcc: cleared, so every throw counts as a 255 catch rate.
            byte[] overlay = Battle();
            int at = Locate(overlay, data.OriginalOverlay(battle), "FF2901D30425", 4, "la comprobación de captura");
            overlay.AsSpan(at, 4).Clear();
            changes.Add(new Gen5Change("Ajustes · Captura garantizada", "Bytes del overlay", 0, 4));
        }
        if (options.RandomPickupItems)
        {
            // 18 common and 11 rare items (UPR-ZX pickupTableLocator and rarePickupTableLocator), found in the original overlay.
            byte[] overlay = Battle(), original = data.OriginalOverlay(battle);
            changes.AddRange(Pickup(overlay, Gen4Data.FindUnique(original, Convert.FromHexString("110012001A000300"), "la tabla de Recogida"), 18, options.Seed, "common"));
            changes.AddRange(Pickup(overlay, Gen4Data.FindUnique(original, Convert.FromHexString("19005C00DD00"), "la tabla de Recogida rara"), 11, options.Seed, "rare"));
        }
        ChangeChart(4, options, Battle, () => data.OriginalOverlay(battle), () => data.Text(data.Profile.TypeNamesText), changes);
        if (options.FasterBars)
        {
            // Twice the step of the HP bar, of the EXP bar and of both when they are short (UPR-FVX patchFasterBars).
            byte[] overlay = Battle(), original = data.OriginalOverlay(battle);
            Replace(overlay, original, "0CD106200090", 6, [0x01], [0x02], "la barra de PS");
            Replace(overlay, original, "011C00D101212E6C", 8, [0x30, 0x1C], [0xB0, 0x19], "la barra de experiencia");
            Replace(overlay, original, "70BD90421DDA", 6, [0x00], [0x40], "las barras cortas");
            changes.Add(new Gen5Change("Ajustes · Barras de PS y experiencia rápidas", "Bytes del overlay", 0, 4));
        }
        if (options.ReusableTms)
        {
            // bne → b over the code that takes the TM away (UPR-FVX, method by Mikelan98).
            arm9 ??= data.Arm9();
            ReplaceAt(arm9, data.OriginalArm9(), data.Profile.ReusableTmOffset, [0xD1], [0xE0], "el gasto de las MT");
            changes.Add(new Gen5Change("Ajustes · MT reutilizables", "Bytes del ARM9", 0, 1));
        }
        if (options.ForgettableHms)
        {
            // The call that asks whether a move is an HM becomes "nop; mov r0, #0", in battle and outside it (UPR-FVX, method by AdAstra).
            arm9 ??= data.Arm9();
            int summary = data.Profile.SummaryOverlay;
            byte[] overlay = overlays.TryGetValue(summary, out var o) ? o : overlays[summary] = data.ReadOverlay(summary);
            Forget(overlay, data.OriginalOverlay(summary), data.Profile.HmBattleOffset);
            foreach (int at in data.Profile.HmFieldOffsets)
                Forget(arm9, data.OriginalArm9(), at);
            changes.Add(new Gen5Change("Ajustes · Movimientos de MO olvidables", "Lugares del código", 0, 1 + data.Profile.HmFieldOffsets.Count));

            static void Forget(byte[] code, byte[] original, int at)
            {
                // bl (two halfwords F000-F7FF, F800-FFFF) followed by cmp r0, #1.
                if (original[at + 1] >> 3 != 0x1E || original[at + 3] >> 3 != 0x1F || original[at + 4] != 1 || original[at + 5] != 0x28)
                    throw new InvalidDataException("La comprobación de las MO no está donde se espera.");
                ReplaceAt(code, original, at, original[at..(at + 4)], [0xC0, 0x46, 0x00, 0x20], "la comprobación de las MO");
            }
        }
        if (options.TradeAnyPokemon)
            changes.Add(new Gen5Change("Ajustes · Intercambios con cualquier Pokémon", "Lugares de los scripts", 0, NdsTradeScripts.OpenGen4(scripts.Value.Files, data.Profile.Kind is not (Gen4Kind.DiamondPearl or Gen4Kind.Platinum))));
        if (options.SwitchChanges.HasFlag(BDSP.BdspChange.QuickCenter))
        {
            NdsQuickCenter.Apply(scripts.Value.Files, data.Profile.Kind);
            changes.Add(new Gen5Change("Mecánicas", "Centro Pokémon sin esperas", 0, 1));
        }
        var files = new Dictionary<string, byte[]>();
        var texts = new Lazy<Narc>(() => data.CopyNarc(Gen4Profile.Text));
        var items = new Lazy<Narc>(() => data.CopyNarc(Gen4Profile.ItemData));
        if (Gen4Code.Has(options))
        {
            byte[] code = arm9 ?? data.Arm9();
            Gen4Code.Apply(data, options, ref code, id => overlays.TryGetValue(id, out var o) ? o : overlays[id] = data.ReadOverlay(id), () => texts.Value, () => items.Value, () => scripts.Value, changes);
            // Without the Bag the battle overlay is all that changes.
            if (arm9 is not null || !code.AsSpan().SequenceEqual(data.Arm9()))
                arm9 = code;
        }
        if (options.SwitchChanges.HasFlag(BDSP.BdspChange.SecretTrades))
            changes.Add(NdsSecretTrades.Apply(data, texts.Value));
        if (scripts.IsValueCreated)
            files[data.PathOf(Gen4Profile.Scripts)] = scripts.Value.Write();
        if (options.LowerCaseNames)
        {
            var text = texts.Value;
            int file = data.Profile.SpeciesNamesText;
            var names = Gen4Text.Read(text.Files[file]);
            var edited = names.Select((n, i) => (i, Name: Capitalized(n))).Where(n => n.Name != names[n.i]).ToDictionary(n => n.i, n => n.Name);
            if (edited.Count > 0)
            {
                text.Files[file] = Gen4Text.Replace(text.Files[file], edited);
            }
            changes.Add(new Gen5Change("Ajustes · Nombres en minúsculas", "Nombres", 0, edited.Count));
        }
        if (texts.IsValueCreated)
            files[data.PathOf(Gen4Profile.Text)] = texts.Value.Write();
        Species(4, options, () => data.CopyNarc(Gen4Profile.PokemonStats), data.PathOf(Gen4Profile.PokemonStats), files, changes);
        Prices(4, data.Profile.Kind == Gen4Kind.DiamondPearl, options, () => items.Value, () => data.PathOf(Gen4Profile.ItemData), files, changes);
        if (items.IsValueCreated)
            files[data.PathOf(Gen4Profile.ItemData)] = items.Value.Write();
        var result = new Gen5RandomizerResult(files, changes, overlays) { Arm9 = arm9, RecompressOverlays = overlays.Keys.ToHashSet() };
        return options.CheapRareCandy ? WithCandy(result, NdsCells.Read(data, NdsSection.Shops), Gen4Randomizer.IsMovableItem, edits => NdsCells.Write(data.WithDraft(files, overlays, arm9), NdsSection.Shops, edits)) : result;
    }

    /// <summary>The type chart as the game has it now, and the names of its types.</summary>
    public static (NdsTypeChart Chart, IReadOnlyList<string> Names) Chart(Gen4Data data)
    {
        int battle = data.Profile.BattleOverlay;
        return (NdsTypeChart.Read(4, data.ReadOverlay(battle), data.OriginalOverlay(battle)), data.Text(data.Profile.TypeNamesText));
    }
    public static (NdsTypeChart Chart, IReadOnlyList<string> Names) Chart(Gen5Data data) =>
        (NdsTypeChart.Read(5, data.ReadOverlay(data.Profile.BattleOverlay), data.OriginalOverlay(data.Profile.BattleOverlay)), data.Text(data.Profile.TypeNamesText));

    private static void ChangeChart(int generation, NdsTweakOptions options, Func<byte[]> overlay, Func<byte[]> original, Func<IReadOnlyList<string>> names, List<Gen5Change> changes)
    {
        if (!options.ChangesChart)
            return;
        byte[] code = overlay(), clean = original();
        var before = NdsTypeChart.Read(generation, code, clean);
        var after = before.With(options.TypeChart, options.Seed, options.InverseImmunities).WithCells(options.ChartCells);
        after.Write(generation, code, clean);
        changes.AddRange(before.Changes(after, names()));
    }

    // Rotom's forms after the last species: heat, wash, frost, fan and mow, with the internal types of Gen4.
    private static readonly (int Record, byte Type)[] RotomForms = [(503, 10), (504, 11), (505, 15), (506, 2), (507, 12)];

    // Data of every species and form: egg cycles, effort and Rotom's types.
    private static void Species(int generation, NdsTweakOptions options, Func<Narc> copy, string path, Dictionary<string, byte[]> files, List<Gen5Change> changes)
    {
        if (!options.FastEggHatching && !options.NoEvYields && !options.RotomTypes)
            return;
        var stats = copy();
        int eggs = 0, efforts = 0, cycles = generation == 5 ? 19 : 17;
        for (int i = 1; i < stats.Files.Count; i++)
        {
            byte[] record = stats.Files[i];
            if (record.Length <= cycles)
                continue;
            if (options.FastEggHatching && record[cycles] > 1)
            {
                record[cycles] = 1;
                eggs++;
            }
            // Six values of two bits; the rest of the word is something else.
            int effort = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(10));
            if (options.NoEvYields && (effort & 0xFFF) != 0)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(10), (ushort)(effort & 0xF000));
                efforts++;
            }
        }
        if (options.FastEggHatching)
            changes.Add(new Gen5Change("Ajustes · Eclosión rápida", "Especies y formas", 0, eggs));
        if (options.NoEvYields)
            changes.Add(new Gen5Change("Ajustes · Sin puntos de esfuerzo", "Especies y formas", 0, efforts));
        if (options.RotomTypes)
            foreach (var (record, type) in RotomForms)
            {
                if (record >= stats.Files.Count)
                    throw new InvalidDataException("La tabla de Pokémon no tiene las formas de Rotom.");
                changes.Add(new Gen5Change("Ajustes · Tipos de las formas de Rotom · registro " + record, "Tipo 2", stats.Files[record][7], type));
                stats.Files[record][7] = type;
            }
        files[path] = stats.Write();
    }

    private const int RareCandy = 50, CandyPrice = 10;

    // The first two bytes of an item's record are its price (Gen5 stores tens).
    private static void Prices(int generation, bool diamond, NdsTweakOptions options, Func<Narc> copy, Func<string> path, Dictionary<string, byte[]> files, List<Gen5Change> changes)
    {
        if (!options.BalancedPrices && !options.CheapRareCandy)
            return;
        var prices = new Dictionary<int, int>(options.BalancedPrices ? generation == 5 ? NdsItemPrices.Gen5 : NdsItemPrices.Gen4 : new Dictionary<int, int>());
        if (options.CheapRareCandy)
            prices[RareCandy] = CandyPrice;
        var items = copy();
        int scale = generation == 5 ? 10 : 1, changed = 0;
        foreach (var (item, price) in prices)
        {
            int record = NdsItemPrices.Record(generation, diamond, item);
            if (record < 0 || record >= items.Files.Count || items.Files[record].Length < 2)
                continue;
            int before = BinaryPrimitives.ReadUInt16LittleEndian(items.Files[record]);
            if (before == price / scale)
                continue;
            BinaryPrimitives.WriteUInt16LittleEndian(items.Files[record], (ushort)(price / scale));
            changed++;
            if (item == RareCandy)
                changes.Add(new Gen5Change("Ajustes · Precio del Caramelo Raro", "Precio", before * scale, price));
        }
        if (options.BalancedPrices)
            changes.Add(new Gen5Change("Ajustes · Precios equilibrados", "Objetos", 0, changed));
        files[path()] = items.Write();
    }

    private static Gen5RandomizerResult WithCandy(Gen5RandomizerResult result, IReadOnlyList<NdsCell> shops, Func<int, bool> ordinary, Func<IReadOnlyDictionary<string, int>, Gen5RandomizerResult> write)
    {
        var edits = shops.GroupBy(c => c.Entry).Where(g => g.All(c => c.Value != RareCandy) && g.Any(c => ordinary(c.Value))
            // Fixed lists sell machines, prizes or battle points; only the marts with Poké Balls or Potions take it.
            && (!g.First().EntryName.EndsWith("fija", StringComparison.Ordinal) || g.Any(c => c.Value is 4 or 17))).ToDictionary(g => g.Last(c => ordinary(c.Value)).Key, _ => RareCandy);
        var sold = write(edits);
        var files = new Dictionary<string, byte[]>(result.Files);
        foreach (var (path, bytes) in sold.Files)
            files[path] = bytes;
        var overlays = new Dictionary<int, byte[]>(result.Overlays);
        foreach (var (id, bytes) in sold.Overlays)
            overlays[id] = bytes;
        return new Gen5RandomizerResult(files, [.. result.Changes, .. sold.Changes], overlays) { Arm9 = sold.Arm9 ?? result.Arm9, RecompressOverlays = overlays.Keys.ToHashSet() };
    }

    private static string Capitalized(string name)
    {
        // "[PK]"-style codes are not letters of the name.
        if (name.Contains('[') || name.Contains('{') || name.Contains('\\'))
            return name;
        var letters = name.ToCharArray();
        for (int i = 1; i < letters.Length; i++)
            if (char.IsLetter(letters[i - 1]) || letters[i - 1] is '\'' or '’')
                letters[i] = char.ToLowerInvariant(letters[i]);
        return new string(letters);
    }

    // Bytes that follow a code pattern found once in the original.
    private static void Replace(byte[] code, byte[] original, string prefix, int skip, byte[] before, byte[] after, string what) =>
        ReplaceAt(code, original, Gen4Data.FindUnique(original, Convert.FromHexString(prefix), what) + skip, before, after, what);

    private static void ReplaceAt(byte[] code, byte[] original, int at, byte[] before, byte[] after, string what)
    {
        if (at <= 0 || !original.AsSpan(at, before.Length).SequenceEqual(before))
            throw new InvalidDataException($"El código no tiene lo esperado en {what}.");
        if (!code.AsSpan(at, before.Length).SequenceEqual(before))
            throw new InvalidDataException($"Ese ajuste ya está aplicado ({what}).");
        after.CopyTo(code, at);
    }

    private const string SwitchOnly = "El Repelente Infinito, el Caramelo Infinito, los topes de nivel, los shiny, el menú del equipo, el afecto y los demás ajustes de ese apartado solo existen en Diamante Brillante y Perla Reluciente.";

    /// <summary>Black, White and White 2: tweaks in overlays only (their ARM9 is DSi and never modified).</summary>
    public static Gen5RandomizerResult Apply(Gen5Data data, NdsTweakOptions options)
    {
        if ((options with { BadgeShop = null, SinglePurchase = false, UnlimitedItems = null, ExperiencePercent = 0, PlayerLevelCaps = null, EndlessCandy = false, EndlessRepel = false, EndlessCure = false, ShinyRolls = 0,
                RememberMoves = false, RenameInMenu = false, ChangeNature = false, SwitchChanges = options.SwitchChanges & ~(BDSP.BdspChange.QuickCenter | BDSP.BdspChange.NoTrainerBag | BDSP.BdspChange.TradesObey | BDSP.BdspChange.SecretTrades) }).NeedsSwitchCode)
            throw new ArgumentException(SwitchOnly, nameof(options));
        if (options.FastestText || options.NationalDexAtStart || options.FastDistortionWorld || options.ReusableTms || options.ForgettableHms || options.LowerCaseNames || options.RotomTypes)
            throw new ArgumentException("Los juegos de quinta generación no admiten ese ajuste: está en el ARM9 DSi o en el script de los iniciales.", nameof(options));
        var overlays = new Dictionary<int, byte[]>();
        var changes = new List<Gen5Change>();
        byte[] Overlay(int id) => overlays.TryGetValue(id, out var o) ? o : overlays[id] = data.ReadOverlay(id);
        var p = data.Profile;
        if (p.TypeChartProblem is { } chart && (options.UpdateTypeEffectiveness || options.ChangesChart))
            throw new NotSupportedException(chart + ".");
        if (options.RunWithoutRunningShoes)
        {
            // The branch taken when the Running Shoes flag is unset is cleared (UPR-ZX runningShoesPrefix).
            byte[] overlay = Overlay(p.FieldOverlay);
            int at = Locate(overlay, data.OriginalOverlay(p.FieldOverlay), "01D0012008BD002008BD63", 2, "la comprobación de las Deportivas");
            overlay.AsSpan(at, 2).Clear();
            changes.Add(new Gen5Change("Ajustes · Correr sin Deportivas", "Bytes del overlay", 0, 2));
        }
        if (options.UpdateTypeEffectiveness)
        {
            // A 17×17 matrix of multipliers×4 by internal type: Ghost 7, Steel 8, Dark 16 (UPR-ZX Gen5 type table).
            byte[] overlay = Overlay(p.BattleOverlay);
            int start = Gen4Data.FindUnique(data.OriginalOverlay(p.BattleOverlay), Convert.FromHexString("0404040404020400"), "la tabla de tipos");
            foreach (int at in new[] { start + 7 * 17 + 8, start + 16 * 17 + 8 })
            {
                if (overlay[at] != 2)
                    throw new InvalidDataException("La tabla de tipos ya está actualizada o no tiene la forma esperada.");
                overlay[at] = 4;
            }
            changes.Add(new Gen5Change("Ajustes · Tabla de tipos de Gen6", "Bytes del overlay", 0, 2));
        }
        if (options.GuaranteedCatch)
        {
            // The blt after comparing the catch odds with 255 is cleared (UPR-ZX perfectOddsBranchLocator).
            byte[] overlay = Overlay(p.BattleOverlay);
            int at = Locate(overlay, data.OriginalOverlay(p.BattleOverlay), "08DB002801D0012000E0", 2, "la comprobación de captura");
            overlay.AsSpan(at, 2).Clear();
            changes.Add(new Gen5Change("Ajustes · Captura garantizada", "Bytes del overlay", 0, 2));
        }
        if (options.DisableLowHpMusic)
        {
            // bne → b: the game never sees a Pokémon with low HP when choosing the music (UPR-ZX lowHealthMusicLocator).
            byte[] overlay = Overlay(p.LowHpOverlay);
            int at = Locate(overlay, data.OriginalOverlay(p.LowHpOverlay), "00D10127", 2, "la música de PS bajos");
            overlay[at + 1] = 0xE0;
            changes.Add(new Gen5Change("Ajustes · Sin música de PS bajos", "Bytes del overlay", 0, 1));
        }
        if (options.FasterBars)
        {
            // One routine moves the HP and the experience bars: its step is four times larger, both the one it gets and the one of short bars. It stops
            // at the exact value by itself. «lsl #27; lsr #24» of the width in tiles becomes «lsl #3», and its place multiplies the step.
            byte[] overlay = Overlay(p.LowHpOverlay), original = data.OriginalOverlay(p.LowHpOverlay);
            int at = Gen4Data.FindUnique(original, Convert.FromHexString("06A909781D1C171C0222C9062B689207090E079E9342"), "las barras de combate");
            ReplaceAt(overlay, original, at + 10, [0xC9, 0x06], [0xC9, 0x00], "las barras de combate");
            ReplaceAt(overlay, original, at + 16, [0x09, 0x0E, 0x07, 0x9E], [0x07, 0x9E, 0xB6, 0x00], "las barras de combate");
            ReplaceAt(overlay, original, at + 0x5A, [0x00, 0x02], [0x80, 0x02], "las barras de combate");
            changes.Add(new Gen5Change("Ajustes · Barras de PS y experiencia rápidas", "Bytes del overlay", 0, 8));
        }
        if (options.RandomPickupItems)
            changes.AddRange(Pickup(Overlay(p.PickupOverlay), Gen4Data.FindUnique(data.OriginalOverlay(p.PickupOverlay), Convert.FromHexString("19005C00DD00"), "la tabla de Recogida"),
                29, options.Seed, "items"));
        ChangeChart(5, options, () => Overlay(p.BattleOverlay), () => data.OriginalOverlay(p.BattleOverlay), () => data.Text(p.TypeNamesText), changes);
        var files = new Dictionary<string, byte[]>();
        var scripts = new Lazy<Narc>(() => data.CopyNarc(Gen5Profile.Scripts));
        if (options.NoFreeLuckyEgg)
        {
            // "Set variable 0x8000 to item 231" in the gift script: once in Black/White, twice in the sequels; Gooey Mulch instead (UPR-ZX removeFreeLuckyEgg).
            byte[] gift = scripts.Value.Files[p.LuckyEggScript], code = [0x2A, 0x00, 0x00, 0x80, 0xE7, 0x00];
            int found = 0;
            for (int at = 0; at + code.Length <= gift.Length; at++)
                if (gift.AsSpan(at, code.Length).SequenceEqual(code))
                {
                    gift[at + 4] = 98;
                    found++;
                }
            if (found != (p.Sequel ? 2 : 1))
                throw new InvalidDataException("El regalo del Huevo Suerte ya se cambió o no está en su script.");
            changes.Add(new Gen5Change("Ajustes · Sin Huevo Suerte gratis", "Objeto", 231, 98));
        }
        if (options.TradeAnyPokemon)
            changes.Add(new Gen5Change("Ajustes · Intercambios con cualquier Pokémon", "Lugares de los scripts", 0, NdsTradeScripts.OpenGen5(scripts.Value.Files, p.Sequel)));
        if (options.SwitchChanges.HasFlag(BDSP.BdspChange.QuickCenter))
        {
            NdsQuickCenter.ApplyGen5(scripts.Value.Files);
            changes.Add(new Gen5Change("Mecánicas", "Centro Pokémon sin esperas", 0, 1));
        }
        if (Gen5NurseMenu.Has(options))
            changes.AddRange(Gen5NurseMenu.Apply(data, options, scripts.Value.Files, (i, script) => scripts.Value.Files[i] = script, Overlay, files));
        if (options.SwitchChanges.HasFlag(BDSP.BdspChange.SecretTrades))
        {
            // The nurse may have added her lines to the same archive.
            string path = data.PathOf(Gen5Profile.TextStory);
            var story = files.TryGetValue(path, out byte[]? made) ? Narc.Read(made) : data.CopyNarc(Gen5Profile.TextStory);
            changes.Add(NdsSecretTrades.Apply(data, story));
            files[path] = story.Write();
        }
        if (Gen5Battle.Has(options))
            changes.AddRange(Gen5Battle.Apply(data, options, Overlay));
        if (options.BadgeShop is { Length: > 0 } sold)
            changes.AddRange(Gen5BadgeShop.Apply(data, sold, Overlay, files));
        if (options.SinglePurchase || options.UnlimitedItems is { Length: > 0 })
            changes.AddRange(Gen5SinglePurchase.Apply(data, options, Overlay(p.FieldOverlay)));
        if (scripts.IsValueCreated)
            files[data.PathOf(Gen5Profile.Scripts)] = scripts.Value.Write();
        Species(5, options, () => data.CopyNarc(Gen5Profile.PokemonStats), data.PathOf(Gen5Profile.PokemonStats), files, changes);
        Prices(5, false, options, () => data.CopyNarc(Gen5Profile.ItemData), () => data.PathOf(Gen5Profile.ItemData), files, changes);
        var result = new Gen5RandomizerResult(files, changes, overlays) { RecompressOverlays = overlays.Keys.ToHashSet() };
        return options.CheapRareCandy ? WithCandy(result, NdsCells.Read(data, NdsSection.Shops), Gen5Randomizer.IsMovableItem, edits => NdsCells.Write(data.WithDraft(files, overlays), NdsSection.Shops, edits)) : result;
    }

    // Offset of a code pattern found once in the original binary; its first <paramref name="patched"/> bytes must still be the
    // original ones in the current binary, or the tweak was already applied.
    private static int Locate(byte[] current, byte[] original, string hex, int patched, string what)
    {
        byte[] pattern = Convert.FromHexString(hex);
        int at = Gen4Data.FindUnique(original, pattern, what);
        if (!current.AsSpan(at, Math.Max(patched, 1)).SequenceEqual(pattern.AsSpan(0, Math.Max(patched, 1))))
            throw new InvalidDataException($"Ese ajuste ya está aplicado ({what}).");
        return at;
    }

    private static IEnumerable<Gen5Change> Pickup(byte[] overlay, int at, int count, uint seed, string table)
    {
        var changes = new List<Gen5Change>();
        for (int i = 0; i < count; i++)
        {
            int before = BinaryPrimitives.ReadUInt16LittleEndian(overlay.AsSpan(at + i * 2));
            int item = PickupPool[Gen5Randomizer.Index(seed, $"pickup/{table}/{i}", PickupPool.Length)];
            BinaryPrimitives.WriteUInt16LittleEndian(overlay.AsSpan(at + i * 2), (ushort)item);
            changes.Add(new Gen5Change("Recogida", "Objeto " + (i + 1) + (table == "rare" ? " (raro)" : ""), before, item));
        }
        return changes;
    }

    // Some patches expect zero bytes appended first: 4 for HeartGold's national dex, 12 for the Distortion World (UPR-ZX).
    private static int PatchScript(Gen4Data data, Narc scripts, int file, string patch, int grow)
    {
        byte[] script = scripts.Files[file];
        if (!script.AsSpan().SequenceEqual(data.OriginalScript(file)))
            throw new InvalidDataException($"El script {file} ya no es el original: este ajuste ya se aplicó o lo cambió otra operación.");
        byte[] patched = [.. script, .. new byte[grow]];
        int bytes = Ips.Apply(patched, Patch(patch));
        scripts.Files[file] = patched;
        return bytes;
    }

    private static byte[] Patch(string name)
    {
        using var stream = typeof(NdsTweaks).Assembly.GetManifestResourceStream("pk3DS.Core.NDS.Patches." + name)
            ?? throw new InvalidDataException("Falta el parche " + name + ".");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}

/// <summary>IPS patches applied in place: records may not grow the target.</summary>
public static class Ips
{
    /// <summary>Applies <paramref name="patch"/> to <paramref name="target"/> and returns how many bytes it wrote.</summary>
    public static int Apply(byte[] target, byte[] patch)
    {
        if (patch.Length < 8 || !patch.AsSpan(0, 5).SequenceEqual("PATCH"u8))
            throw new InvalidDataException("El parche no es IPS.");
        int at = 5, written = 0;
        while (true)
        {
            if (at + 3 > patch.Length)
                throw new InvalidDataException("Parche IPS truncado.");
            if (patch.AsSpan(at, 3).SequenceEqual("EOF"u8))
                return written;
            int offset = patch[at] << 16 | patch[at + 1] << 8 | patch[at + 2], size = patch[at + 3] << 8 | patch[at + 4];
            at += 5;
            if (size == 0)
            {
                int run = patch[at] << 8 | patch[at + 1];
                if (offset + run > target.Length)
                    throw new InvalidDataException("El parche IPS sale del archivo.");
                target.AsSpan(offset, run).Fill(patch[at + 2]);
                at += 3;
                written += run;
            }
            else
            {
                if (offset + size > target.Length || at + size > patch.Length)
                    throw new InvalidDataException("El parche IPS sale del archivo.");
                patch.AsSpan(at, size).CopyTo(target.AsSpan(offset));
                at += size;
                written += size;
            }
        }
    }
}
