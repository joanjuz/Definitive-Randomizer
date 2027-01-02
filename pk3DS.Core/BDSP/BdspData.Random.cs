#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using pk3DS.Core.NDS;
using pk3DS.Core.Randomizers;

namespace pk3DS.Core.BDSP;

// Randomizers. The choices are the ones of the DS games (same rules, options and seeds by place); here they are only read from and written to these tables.
public sealed partial class BdspData
{
    public (BdspData Next, IReadOnlyList<Gen5Change> Changes) Randomize(Gen5RandomizerOptions options)
    {
        options = options with { Species = NdsSpeciesSet.Gen4 };
        if (options.StarterItem is not null || options.RandomStarterItem)
            throw new ArgumentException("Estos juegos no dan el inicial con un objeto.", nameof(options));
        var stats = BaseStats();
        var pick = Gen5Randomizer.SpeciesPicker(stats, LastSpecies, options);
        var changes = new List<Gen5Change>();
        var state = this;
        void Step((BdspData Next, IReadOnlyList<Gen5Change> Changes) step) { state = step.Next; changes.AddRange(step.Changes); }
        // The starters go first, so a rival that keeps his has the new one.
        if (options.Starters != Gen5StarterMode.Keep)
            Step(state.SetStarters(options.Starters == Gen5StarterMode.Custom ? [.. options.CustomStarters ?? throw new ArgumentException("Faltan los iniciales personalizados.", nameof(options))]
                : Gen5Randomizer.PickStarters(options.Seed, LastSpecies, Gen5Randomizer.StarterPool(options, () => Read(NdsSection.Evolutions), LastSpecies, stats), options.StarterTypes, stats)));
        if (options.TeamVariants is < 0 or 1 or > MostTeams)
            throw new ArgumentException($"Los equipos por entrenador deben estar entre 2 y {MostTeams}.", nameof(options));
        if (options.TeamStyles && options.TeamVariants == 0)
            throw new ArgumentException("Los estilos son para los equipos adicionales: elige al menos dos equipos por entrenador.", nameof(options));
        if (options.TeamVariants > 0 && options.Trainers == Gen5SpeciesMode.Keep)
            throw new ArgumentException("Los equipos nuevos salen al azar: para tener varios por entrenador hay que randomizar también las especies.", nameof(options));
        if (options.TeamVariants > 0)
            Step(state.WithTeams(state.Trainers().Where(t => options.InScope(t.Id) && state.HasVariants(t)).ToDictionary(t => t.Id, _ => options.TeamVariants)));
        if (options.Trainers != Gen5SpeciesMode.Keep || options.AdjustsTrainers)
            options = options with { Scope = state.AllTeams(options.Scope) };
        if (options.Trainers != Gen5SpeciesMode.Keep)
            Step(state.RandomTeams(options, stats, pick));
        if (options.Wild != Gen5SpeciesMode.Keep)
            Step(state.Write(NdsSection.Encounters, state.RandomWild(options, stats, pick)));
        if (options.FieldItems != Gen5ItemMode.Keep)
        {
            var slots = state.Read(NdsSection.FieldItems).Where(c => options.InScope(c.Entry) && Movable(c.Value)).ToArray();
            int[] items = NdsItemPools.Field(options, 5, true, [.. slots.Select(c => c.Value)], Works);
            Step(state.Write(NdsSection.FieldItems, slots.Zip(items).ToDictionary(z => z.First.Key, z => z.Second)));
        }
        if (options.Shops != Gen5ItemMode.Keep)
        {
            var slots = state.Read(NdsSection.Shops).Where(c => options.InScope(c.Entry) && !c.EntryName.EndsWith("· fija", StringComparison.Ordinal) && Movable(c.Value)).ToArray();
            int[] items = NdsItemPools.Shops(options, 5, true, [.. slots.Select(c => c.Value)], [.. slots.Select(c => c.Entry)], i => Works(i) && Price(i) > 0);
            Step(state.Write(NdsSection.Shops, slots.Zip(items).ToDictionary(z => z.First.Key, z => z.Second)));
        }
        if (options.AdjustsTrainers || options.WildLevelPercent != 0 || options.WildLevelFlat != 0)
            foreach (var (section, edits) in Gen5Randomizer.Adjustments(options, state.Read).ToArray())
                Step(state.Write(section, edits));
        return (state, changes);
    }

    private bool Movable(int item) => Gen5Randomizer.IsMovableItem(item) && Pocket(item) is not (-1 or KeyItems or NotInBag or TmPocket);

    private Dictionary<string, int> RandomWild(Gen5RandomizerOptions options, IReadOnlyList<Gen5BaseStats> stats, SpeciesPick pick)
    {
        var picker = new NdsWildPicker(options, stats, LastSpecies, pick, () => Read(NdsSection.Evolutions));
        var edits = new Dictionary<string, int>();
        var cells = Read(NdsSection.Encounters);
        var levels = cells.Where(c => c.Local.EndsWith(".MaxLevel", StringComparison.Ordinal)).ToDictionary(c => c.Key, c => c.Value);
        // The lists without levels of their own: the ones the game gives there, and the middle of the Grand Underground.
        int Level(NdsCell c) => levels.TryGetValue(c.Key.Replace(".Species", ".MaxLevel", StringComparison.Ordinal), out int level) ? level
            : c.Entry switch { TrophyGarden => 20, GreatMarsh => 25, Honey => 15, _ => 40 };
        foreach (var area in cells.Where(c => c.Kind == NdsValueKind.Species && options.InScope(c.Entry)).GroupBy(c => c.Entry))
        {
            string map = area.Key.ToString(System.Globalization.CultureInfo.InvariantCulture);
            foreach (var c in area)
            {
                // The Solaceon Ruins keep Unown: their letters are drawn apart from the species.
                if (c.Value == Unown)
                    continue;
                // Everything that appears in the grass is one table with replacements by hour, so a species stays the same species in all of them.
                int type = int.Parse(c.Local[1..c.Local.IndexOf('.')], System.Globalization.CultureInfo.InvariantCulture), table = area.Key >= TrophyGarden || type < Grass.Length ? 0 : type;
                edits[c.Key] = picker.Pick(map, $"wild/{map}/{table}/{c.Value}", map, Place(c), table == 0 ? "land" : Fields[type] == "water_mons" ? "water" : "fishing", c.Value, Level(c));
            }
        }
        return edits;
    }

    // The name of the zone without the number that tells apart two with the same one.
    private static string Place(NdsCell c) => c.EntryName.Split(" · zona ")[0];

    // ---- the rival and the partner ----------------------------------------------------------------------------------------------------
    /// <summary>Which starter, and how many times evolved, each species of the three lines is: the ones of now, and the original ones.</summary>
    private Dictionary<int, (int Starter, int Depth)> StarterLines()
    {
        var lines = new Dictionary<int, (int, int)>();
        void Add(IReadOnlyList<int> starters, Dictionary<int, int[]> next)
        {
            for (int i = 0; i < 3; i++)
            {
                int[] stage = [starters[i]];
                for (int depth = 0; depth < 4 && stage.Length > 0; depth++)
                {
                    foreach (int s in stage)
                        lines.TryAdd(s, (i, depth));
                    stage = [.. stage.SelectMany(s => next.GetValueOrDefault(s) ?? [])];
                }
            }
        }
        var (now, first) = (Gen5Randomizer.EvolutionTargets(Read(NdsSection.Evolutions)), Gen5Randomizer.EvolutionTargets(Original.Read(NdsSection.Evolutions)));
        Add(Starters(), now);
        Add(Starters(), first);
        Add(StarterFirst, first);
        return lines;
    }

    private static int Evolved(int species, int times, Dictionary<int, int[]> next, uint seed)
    {
        for (; times > 0 && next.TryGetValue(species, out var into) && into.Length > 0; times--)
            species = into[Gen5Randomizer.Index(seed, $"rival/{species}", into.Length)];
        return species;
    }

    private void RivalStarters(BdspTables t, int[] now, List<Gen5Change> changes)
    {
        var lines = StarterLines();
        var next = Gen5Randomizer.EvolutionTargets(Read(NdsSection.Evolutions));
        var table = t.Table(M, "TrainerTable");
        foreach (var trainer in Trainers())
        {
            string label = table["TrainerData"][trainer.Owner]["NameLabel"].Text;
            if (!new[] { "_TR_RIVAL_", "_TR_HERO_", "_TR_HEROINE_" }.Any(x => label.Contains(x, StringComparison.Ordinal)))
                continue;
            for (int slot = 0; slot < trainer.Team.Count; slot++)
            {
                var p = trainer.Team[slot];
                if (!lines.TryGetValue(p.Species, out var line) || Evolved(now[line.Starter], line.Depth, next, 0) is var species && species == p.Species)
                    continue;
                PutMember(table["TrainerPoke"][trainer.Id], slot, p, p with { Species = species, Moves = MovesAt(species, p.Level) });
                changes.Add(new Gen5Change($"Entrenador {trainer.Id} · {trainer.Label} · Pokémon {slot + 1} · nivel {p.Level}", "Especie", p.Species, species));
            }
        }
    }

    private void PutMember(UnityValue row, int slot, Gen5TrainerPokemon before, Gen5TrainerPokemon now)
    {
        string p = Slots[slot];
        row[p + "MonsNo"].Int = now.Species;
        row[p + "Level"].Int = now.Level;
        row[p + "Item"].Int = now.HeldItem;
        for (int k = 0; k < 4; k++)
            row[$"{p}Waza{k + 1}"].Int = now.Moves[k];
        if (now.Species != before.Species)
        {
            row[p + "FormNo"].Int = 0;
            row[p + "Sex"].Int = 3;
        }
        if (now.Species != before.Species || now.AbilitySlot != before.AbilitySlot)
            row[p + "Tokusei"].Int = _t.Peek(P, "PersonalTable")["Personal"][now.Species][AbilityFields[Math.Clamp(now.AbilitySlot, 1, 3) - 1]].Int;
        if (now.Difficulty == 255 && before.Difficulty != 255)
            foreach (string f in TalentFields)
                row[p + "Talent" + f].Int = 31;
    }

    // ---- trainers ------------------------------------------------------------------------------------------------------------------------
    private (BdspData Next, IReadOnlyList<Gen5Change> Changes) RandomTeams(Gen5RandomizerOptions options, IReadOnlyList<Gen5BaseStats> stats, SpeciesPick pick)
    {
        var trainers = Trainers();
        var changes = new List<Gen5Change>();
        var next = Gen5Randomizer.EvolutionTargets(Read(NdsSection.Evolutions));
        var rival = options.RivalKeepsStarter ? StarterLines().ToDictionary(l => l.Key, l => Evolved(Starters()[l.Value.Starter], l.Value.Depth, next, options.Seed)) : null;
        var rules = new NdsTeamRules(options, stats, LastSpecies, Read, () => Original.Read(NdsSection.Evolutions), () => null, rival);
        var (headers, teams) = NdsTrainerTools.Encode(trainers, _ => false, places: false);
        Gen5Randomizer.RandomizeTeams(trainers, options, stats, LastSpecies, options.TeamStyles ? Styled(pick, options, stats, trainers) : pick, rules, headers, teams, changes);
        var state = With(t =>
        {
            var table = t.Table(M, "TrainerTable")["TrainerPoke"];
            foreach (var trainer in trainers.Where(x => options.InScope(x.Id)))
                foreach (var (p, slot) in NdsTrainerTools.Decode(headers, teams, trainer.Id, places: false))
                    // As on DS, a new team knows what its species learn by level.
                    PutMember(table[trainer.Id], slot, trainer.Team[slot], options.TeamStyles ? Raining(trainer, slot, p with { Moves = MovesAt(p.Species, p.Level) }) : p with { Moves = MovesAt(p.Species, p.Level) });
        });
        return (state, changes);
    }

    /// <summary>The team rules of the DS games: levels, size, moves, items, IVs and AI.</summary>
    public (BdspData Next, IReadOnlyList<Gen5Change> Changes) TrainerRules(NdsTrainerOptions options)
    {
        options = options with { Scope = AllTeams(options.Scope) };
        var trainers = Trainers();
        var owners = trainers.ToDictionary(t => t.Id, t => t.Owner);
        var changes = new List<Gen5Change>();
        var data = _t.Peek(M, "TrainerTable")["TrainerData"];
        var (headers, teams) = NdsTrainerTools.Encode(trainers, id => (data[owners[id]]["AIBit"].Int & BestAi) == BestAi, places: true);
        NdsTrainerTools.Generate(Source, Read, trainers, headers, teams, options, changes, "BDSP");
        // A trainer fights a double battle with every one of its teams or with none.
        var doubles = trainers.GroupBy(t => t.Owner).Where(g => g.All(t => t.BattleType == 0 && headers.Files[t.Id][2] == 1 && headers.Files[t.Id][3] > 1)).Select(g => g.Key).ToHashSet();
        var told = doubles.Select(id => $"Entrenador {id} · {trainers.First(t => t.Id == id).Label}".TrimEnd()).ToHashSet();
        changes.RemoveAll(c => c.Field == "Combate doble" && !told.Contains(c.Location));
        var state = With(t =>
        {
            var table = t.Table(M, "TrainerTable");
            foreach (var trainer in trainers.Where(x => options.InScope(x.Id) && x.Team.Count > 0))
            {
                var (row, old) = (table["TrainerPoke"][trainer.Id], _t.Peek(M, "TrainerTable")["TrainerPoke"][trainer.Id]);
                var team = NdsTrainerTools.Decode(headers, teams, trainer.Id, places: true);
                for (int slot = 0; slot < 6; slot++)
                {
                    if (slot >= team.Count)
                    {
                        CopyMember(old, Slots[slot], row, Slots[slot], blank: true);
                        continue;
                    }
                    var (p, from) = team[slot];
                    CopyMember(old, Slots[from], row, Slots[slot]);
                    PutMember(row, slot, trainer.Team[from], KeepRain(trainer, from, p, options, changes));
                    Spreads(row, trainer, slot, options, changes);
                }
                if (options.MaxAi)
                    table["TrainerData"][trainer.Owner]["AIBit"].Int |= BestAi;
            }
            foreach (int id in doubles)
                table["TrainerData"][id][Marks].Int |= 1;
            if (options.ShuffleNames || options.ShuffleClassNames)
                ShuffleTexts(table, trainers, options, changes);
        });
        return (state.Settle(this, changes), changes);
    }
    internal bool IsShinyTrainer(int trainer, int slot) => _t.Peek(M, "TrainerTable")["TrainerPoke"][trainer][Slots[slot] + "IsRare"].Int != 0;

    private static void Spreads(UnityValue row, Gen5Trainer trainer, int slot, NdsTrainerOptions options, List<Gen5Change> changes)
    {
        string p = Slots[slot], where = $"Entrenador {trainer.Id} · {trainer.Label} · Pokémon {slot + 1}";
        int Draw(string what, int below) => Gen5Randomizer.Index(options.Seed, $"{what}/{trainer.Id}/{slot}", below);
        void Set(string field, string name, int value)
        {
            int before = row[p + field].Int;
            if (before == value)
                return;
            row[p + field].Int = value;
            changes.Add(new Gen5Change(where, name, before, value));
        }
        if (options.RandomNatures)
            Set("Seikaku", "Naturaleza", Draw("nature", 25));
        if (options.RandomEvs)
        {
            int draws = 0;
            var evs = TrainerSpreads.Evs(n => Draw("ev/" + draws++, n));
            for (int i = 0; i < 6; i++)
                Set("Effort" + TalentFields[i], "EV " + StatNames[i], evs[i]);
        }
        if (options.ShinyPercent > 0)
            Set("IsRare", "Shiny", Draw("shiny", 100) < options.ShinyPercent ? 1 : 0);
    }

    /// <summary>What gym leaders and the Elite Four use.</summary>
    private const int BestAi = 111;

    // Only ordinary trainers trade names and classes: the story, the caps and the rival's rules look at the others.
    private void ShuffleTexts(UnityValue table, IReadOnlyList<Gen5Trainer> trainers, NdsTrainerOptions options, List<Gen5Change> changes)
    {
        void Shuffle(UnityValue[] places, string what, IReadOnlyDictionary<string, string> texts)
        {
            string[] labels = [.. places.Select(p => p.Text)];
            int[] order = Gen5Randomizer.Shuffle([.. Enumerable.Range(0, labels.Length)], options.Seed, what);
            for (int i = 0; i < places.Length; i++)
                if (labels[order[i]] != labels[i])
                {
                    places[i].Text = labels[order[i]];
                    changes.Add(new Gen5Change($"{what} · {texts[labels[i]]} → {texts[labels[order[i]]]}", "Texto", 0, 0));
                }
        }
        if (options.ShuffleNames)
            Shuffle([.. trainers.Where(t => t.Owner == t.Id && t.Name.Length > 0 && NdsTrainerTools.Kind(t.ClassName, t.Name) == "Normal").Select(t => table["TrainerData"][t.Id]["NameLabel"])], "Nombres de entrenador", _lists.TrainerNames);
        if (options.ShuffleClassNames)
            Shuffle([.. table["TrainerType"].Items.Select(x => x["LabelTrType"]).Where(l => _lists.TrainerClasses.TryGetValue(l.Text, out string? name) && name.Length > 0 && NdsTrainerTools.Kind(name, "x") == "Normal")],
                "Clases de entrenador", _lists.TrainerClasses);
    }

    // ---- data ----------------------------------------------------------------------------------------------------------------------------
    public (BdspData Next, IReadOnlyList<Gen5Change> Changes) RandomizeData(NdsSection section, NdsDataOptions options)
    {
        if (options.LearnExpandTo != 0 && (options.LearnExpandTo < 0 || options.LearnExpandTo > LearnsetLimit))
            throw new ArgumentException($"Este juego admite entre 1 y {LearnsetLimit} movimientos por nivel por especie.", nameof(options));
        if (options.AddsPreEvolutions(section))
            return ReplaceLearnsets(NdsDataRandomizer.PreEvolutions(Learnsets(), Learnsets(), Read(NdsSection.Evolutions), LearnsetLimit, options.LearnKeepLevels, scope: options.InScope));
        if (section == NdsSection.Learnsets && options.Learnsets == NdsLearnsetMode.Random && Learnsets() is var now && NdsDataRandomizer.KeepsLevels(now, false) is { } keep)
        {
            // The moves of the pre-evolutions are taken out, the own ones change and the ones of now are added again.
            var own = ReplaceLearnsets(NdsDataRandomizer.OwnLists(now)).Next.RandomizeData(section, options).Next;
            return ReplaceLearnsets(NdsDataRandomizer.PreEvolutions(now, own.Learnsets(), Read(NdsSection.Evolutions), LearnsetLimit, keep, scope: options.InScope));
        }
        if (section == NdsSection.Learnsets && options.Learnsets == NdsLearnsetMode.Random && LongerLearnsets(options) is { Count: > 0 } longer)
        {
            var grown = ReplaceLearnsets(longer);
            var made = grown.Next.RandomizeData(section, options with { LearnExpandTo = 0, StartWithFour = false, SpreadLevelsTo = 0 });
            return (made.Next, [.. grown.Changes, .. made.Changes]);
        }
        var edits = section switch { NdsSection.Items => NdsDataRandomizer.ItemPrices(Read(section), options), NdsSection.Pickup => NdsDataRandomizer.PickupItems(Read(section), options, 5, true, Movable, Works), _ => NdsDataRandomizer.Edits(Source, section, Read, options) };
        if (section == NdsSection.Evolutions && options.RemoveTradeEvolutions && !options.EvolveEveryLevel)
            StonesForBranches(edits);
        if (section == NdsSection.Statics && Read(section).Where(c => c.Entry >= Statics().Count).ToArray() is [var one, var two] && edits.GetValueOrDefault(one.Key, one.Value) == edits.GetValueOrDefault(two.Key, two.Value))
            edits[two.Key] = edits.GetValueOrDefault(one.Key, one.Value) == BdspRoamers.Original[1] ? BdspRoamers.Original[0] : BdspRoamers.Original[1];
        return Write(section, edits);
    }

    /// <summary>
    /// The lists that have to grow, with the levels they will have and moves to be replaced: Abra learns a single move by level, so random moves alone
    /// would leave it with one. "Start with four moves" also needs four.
    /// </summary>
    private Dictionary<int, IReadOnlyList<NdsLearnsetMove>> LongerLearnsets(NdsDataOptions options)
    {
        int wanted = Math.Max(options.LearnExpandTo, options.StartWithFour ? 4 : 0);
        var all = Learnsets().Where(p => options.InScope(p.Key)).ToArray();
        if (!all.Any(p => p.Value.Count < wanted))
            return [];
        return all.ToDictionary(p => p.Key, p =>
        {
            int count = Math.Max(p.Value.Count, wanted), last = p.Value.Where(m => !Randomizers.ReminderLevels.IsMarked(m.Level)).Select(m => m.Level).DefaultIfEmpty(1).Max(), end = Math.Max(last, 50);
            var list = new NdsLearnsetMove[count];
            for (int i = 0; i < count; i++)
            {
                int level = options.StartWithFour && i < 4 ? 1 : options.SpreadLevelsTo > 0 ? Math.Max(1, i * options.SpreadLevelsTo / count)
                    : i < p.Value.Count ? p.Value[i].Level : last + (end - last) * (i - p.Value.Count + 1) / (count - p.Value.Count);
                list[i] = new(i < p.Value.Count ? p.Value[i].Move : p.Value.Count > 0 ? p.Value[0].Move : 33, level);
            }
            return (IReadOnlyList<NdsLearnsetMove>)list;
        });
    }

    // Two evolutions at the same level would leave one out of reach: with more than one way to evolve, a trade becomes a stone.
    private void StonesForBranches(Dictionary<string, int> edits)
    {
        int[] stones = [84, 81, 82, 83, 85, 80];
        foreach (var species in Read(NdsSection.Evolutions).GroupBy(c => c.Entry))
        {
            var row = species.ToDictionary(c => c.Local, c => c.Value);
            int[] ways = [.. Enumerable.Range(0, 9).Where(i => row.GetValueOrDefault($"E{i}.Method") != 0)];
            if (ways.Length < 2)
                continue;
            var taken = ways.Where(i => row[$"E{i}.Method"] == 8).Select(i => row[$"E{i}.Param"]).ToHashSet();
            foreach (int i in ways.Where(i => row[$"E{i}.Method"] is 5 or 6 or 7 && edits.ContainsKey($"{species.Key}:E{i}.Method")))
            {
                int stone = stones.First(taken.Add);
                (edits[$"{species.Key}:E{i}.Method"], edits[$"{species.Key}:E{i}.Param"]) = (8, stone);
            }
        }
    }

    // ---- tweaks --------------------------------------------------------------------------------------------------------------------------
    /// <summary>The tweaks of the DS games that are data here; the ones that need the program of the game are refused.</summary>
    public (BdspData Next, IReadOnlyList<Gen5Change> Changes) Tweaks(NdsTweakOptions options)
    {
        var known = new NdsTweakOptions { FastEggHatching = options.FastEggHatching, NoEvYields = options.NoEvYields, GuaranteedCatch = options.GuaranteedCatch, BalancedPrices = options.BalancedPrices,
            TypeChart = options.TypeChart, ChartCells = options.ChartCells, InverseImmunities = options.InverseImmunities,
            CheapRareCandy = options.CheapRareCandy, TradeAnyPokemon = options.TradeAnyPokemon, PersistentItems = options.PersistentItems,
            EndlessRepel = options.EndlessRepel, EndlessCandy = options.EndlessCandy, PlayerLevelCaps = options.PlayerLevelCaps, ShinyRolls = options.ShinyRolls, RememberMoves = options.RememberMoves, RenameInMenu = options.RenameInMenu, SwitchChanges = options.SwitchChanges, DiggingBans = options.DiggingBans, DiggingAdds = options.DiggingAdds, BadgeShop = options.BadgeShop, SinglePurchase = options.SinglePurchase, UnlimitedItems = options.UnlimitedItems, ExperiencePercent = options.ExperiencePercent, EndlessCure = options.EndlessCure, Seed = options.Seed };
        if (options != known)
            throw new ArgumentException("Uno de los ajustes no existe en Diamante Brillante y Perla Reluciente.", nameof(options));
        var changes = new List<Gen5Change>();
        var next = With(t =>
        {
            void Every(string field, int value, string what)
            {
                int n = 0;
                foreach (var row in t.Table(P, "PersonalTable")["Personal"].Items.Skip(1).Where(r => r[field].Int != value)) { row[field].Int = value; n++; }
                if (n > 0) changes.Add(new Gen5Change("Mecánicas", what, 0, n));
            }
            if (options.FastEggHatching) Every("egg_birth", 1, "Especies con eclosión rápida");
            if (options.NoEvYields) Every("exp_value", 0, "Especies sin puntos de esfuerzo");
            if (options.GuaranteedCatch) Every("get_rate", 255, "Especies con la captura más fácil");
            if (options.BalancedPrices)
            {
                var items = t.Table(P, "ItemTable")["Item"];
                foreach (var (item, price) in NdsItemPrices.Gen5.Where(p => Works(p.Key) && Pocket(p.Key) != TmPocket && items[p.Key]["price"].Int != p.Value && items[p.Key]["price"].Int > 0))
                {
                    changes.Add(new Gen5Change(ItemNames[item], "Precio", items[item]["price"].Int, price));
                    items[item]["price"].Int = price;
                }
            }
            if (options.CheapRareCandy)
            {
                t.Table(P, "ItemTable")["Item"][RareCandy]["price"].Int = 10;
                var shop = t.Table(M, "ShopTable")["FS"];
                if (!shop.Items.Any(r => r["ItemNo"].Int == RareCandy && r["ZoneID"].Int == -1))
                {
                    var row = shop[0].Clone();
                    (row["ItemNo"].Int, row["BadgeNum"].Int, row["ZoneID"].Int) = (RareCandy, 0, -1);
                    shop.Items.Add(row);
                }
                changes.Add(new Gen5Change("Todas las tiendas Pokémon", "Producto nuevo (10 ₽)", 0, RareCandy));
            }
            if (options.TradeAnyPokemon && !BdspTrades.TakesAny(t))
            {
                BdspTrades.TakeAny(t);
                changes.Add(new Gen5Change("Mecánicas", "Intercambios que aceptan cualquier Pokémon", 0, Trades));
            }
            if (options.PersistentItems && !t.ItemsReturn)
            {
                t.ItemsReturn = true;
                changes.Add(new Gen5Change("Mecánicas", "Objetos equipados que vuelven tras el combate", 0, 1));
            }
            if (options.ChangesChart)
            {
                var before = NdsTypeChart.FromValues(t.TypeChart ?? BdspTypeChart.Original);
                var after = before.With(options.TypeChart, options.Seed, options.InverseImmunities).WithCells(options.ChartCells);
                byte[] values = after.ToValues();
                _ = Project.ReadMetadata();
                t.TypeChart = values.AsSpan().SequenceEqual(BdspTypeChart.Original) ? null : values;
                changes.AddRange(before.Changes(after, TypeNames));
            }
            var had = t.Extras;
            if (options.EndlessRepel && !had.EndlessRepel)
            {
                BdspOwnCode.AddRepel(t);
                changes.Add(new Gen5Change("Todas las tiendas Pokémon", $"Objeto clave nuevo: {BdspOwnCode.SprayName} ({BdspOwnCode.OwnPrice} ₽)", 0, BdspOwnCode.Spray));
            }
            if (options.EndlessCandy && !had.EndlessCandy)
            {
                BdspOwnCode.AddCandy(t);
                changes.Add(new Gen5Change("Todas las tiendas Pokémon", $"Objeto clave nuevo: {BdspOwnCode.JarName} ({BdspOwnCode.OwnPrice} ₽)", 0, BdspOwnCode.Jar));
            }
            if (options.EndlessCure && !had.EndlessCure)
            {
                BdspOwnCode.AddCure(t);
                changes.Add(new Gen5Change("Todas las tiendas Pokémon", $"Objeto clave nuevo: {BdspOwnCode.CureName} ({BdspOwnCode.OwnPrice} ₽)", 0, BdspOwnCode.Cure));
            }
            if (options.ExperiencePercent != 0 && options.ExperiencePercent is < BdspExtras.LeastExperience or > BdspExtras.MostExperience)
                throw new ArgumentException($"La experiencia debe estar entre el {BdspExtras.LeastExperience} y el {BdspExtras.MostExperience} %.", nameof(options));
            if (options.ExperiencePercent != 0 && options.ExperiencePercent != had.ExperiencePercent)
            {
                changes.Add(new Gen5Change("Mecánicas", "Experiencia de los combates (%)", had.ExperiencePercent, options.ExperiencePercent));
                t.Extras = t.Extras with { ExperiencePercent = options.ExperiencePercent };
            }
            if (options.PlayerLevelCaps is { Length: > 0 } caps && string.Join(',', BdspExtras.Caps(caps)) is var levels && levels != had.LevelCaps)
            {
                t.Extras = t.Extras with { LevelCaps = levels };
                changes.Add(new Gen5Change("Mecánicas", "Topes de nivel de tus Pokémon: " + levels.Replace(",", ", "), 0, BdspExtras.CapCount));
            }
            if (options.ShinyRolls is < 0 or 1 or > BdspExtras.MostRolls)
                throw new ArgumentException($"Las tiradas de shiny deben estar entre 2 y {BdspExtras.MostRolls}.", nameof(options));
            if (options.ShinyRolls != 0 && had.ShinyRolls != options.ShinyRolls)
            {
                changes.Add(new Gen5Change("Mecánicas", "Tiradas para que salga un shiny", Math.Max(1, had.ShinyRolls), options.ShinyRolls));
                t.Extras = t.Extras with { ShinyRolls = options.ShinyRolls };
            }
            if ((options.RememberMoves && !had.RememberMoves) || (options.RenameInMenu && !had.RenameInMenu))
                BdspOwnCode.AddMenuRows(t);
            if (options.RememberMoves && !had.RememberMoves)
                changes.Add(new Gen5Change("Menú del equipo", "Recordar movimiento", 0, 1));
            if (options.RenameInMenu && !had.RenameInMenu)
                changes.Add(new Gen5Change("Menú del equipo", "Cambiar mote", 0, 1));
            if (options.DiggingBans is { Length: > 0 } || options.DiggingAdds is { Length: > 0 })
            {
                if (!HasDigging)
                    throw new ArgumentException("Falta " + BdspProject.Digging + " en el RomFS: esta extracción no tiene los objetos que se excavan en el Subsuelo.", nameof(options));
                var buried = Buried();
                int[] before = BdspDigging.Banned(t, Original._t), already = BdspDigging.Added(t);
                int[] bans = options.DiggingBans is { Length: > 0 } digging ? BdspDigging.Parse(digging, [.. buried.Where(b => !b.Added)]) : before;
                int[] adds = options.DiggingAdds is { Length: > 0 } more ? BdspDigging.Parse(more, [.. buried.Where(b => b.Added)]) : already;
                if (!CanDigWithout(bans, adds))
                    throw new ArgumentException("Deja al menos una gema, una piedra evolutiva u otro objeto pequeño que salga durante toda la partida: sin ninguno, el juego se quedaría parado al excavar.", nameof(options));
                BdspDigging.Ban(t, Original._t, bans);
                BdspDigging.Add(t, Original._t, adds);
                bool Before(BdspBuried b) => b.Added ? already.Contains(b.Id) : !before.Contains(b.Id);
                bool Now(BdspBuried b) => b.Added ? adds.Contains(b.Id) : !bans.Contains(b.Id);
                foreach (var item in buried.Where(b => Before(b) != Now(b)))
                    changes.Add(new Gen5Change("Excavación del Subsuelo", item.Name + " puede salir", Before(item) ? 1 : 0, Now(item) ? 1 : 0));
            }
            if (options.BadgeShop is { Length: > 0 } sold)
                foreach (var (item, before, after) in BdspBadgeShop.Apply(t, Original._t, BdspBadgeShop.Parse(sold)))
                    changes.Add(new Gen5Change("Todas las tiendas Pokémon", ItemNames[item] + " · medallas para comprarlo (-1: no se vende)", before, after));
            if (options.SinglePurchase)
            {
                if (!BdspSinglePurchase.Fits(t))
                    throw new ArgumentException("Las tiendas especiales de este mod tienen más productos de los que admite la compra única.", nameof(options));
                int[] before = BdspSinglePurchase.Parse(had.Unlimited), now = options.UnlimitedItems is { Length: > 0 } free ? BdspSinglePurchase.Parse(free) : before;
                if (now.FirstOrDefault(i => i >= ItemNames.Count || ItemNames[i].Length == 0) is > 0 and var unknown)
                    throw new ArgumentException($"El objeto {unknown} no existe en este juego.", nameof(options));
                BdspSinglePurchase.AddText(t);
                if (!had.SinglePurchase)
                    changes.Add(new Gen5Change("Mecánicas", "Compra única en las tiendas especiales", 0, 1));
                foreach (int item in before.Except(now).Concat(now.Except(before)))
                    changes.Add(new Gen5Change("Compra única", ItemNames[item] + " se vende sin límite", before.Contains(item) ? 1 : 0, now.Contains(item) ? 1 : 0));
                t.Extras = t.Extras with { SinglePurchase = true, Unlimited = string.Join(',', now) };
            }
            else if (options.UnlimitedItems is { Length: > 0 })
                throw new ArgumentException("Los objetos sin límite son para la compra única: actívala también.", nameof(options));
            var added = options.SwitchChanges & ~had.Changes & ~BdspTableChanges.Found(t, Original._t);
            BdspTableChanges.Apply(t, Original._t, added);
            foreach (var change in BdspSmallChange.In(added))
                changes.Add(new Gen5Change("Mecánicas", change.History, 0, 1));
            t.Extras = t.Extras with { EndlessCure = had.EndlessCure || options.EndlessCure, EndlessRepel = had.EndlessRepel || options.EndlessRepel, EndlessCandy = had.EndlessCandy || options.EndlessCandy, RememberMoves = had.RememberMoves || options.RememberMoves, RenameInMenu = had.RenameInMenu || options.RenameInMenu, Changes = had.Changes | options.SwitchChanges & ~BdspTableChanges.All };
        });
        return (next, changes);
    }

    /// <summary>The highest level of each Leader and of the League as they are now: the caps that leave nobody stronger than the next one.</summary>
    public int[] LeaderLevels()
    {
        var levels = Trainers().Where(t => t.Team.Count > 0).GroupBy(t => t.Owner).ToDictionary(g => g.Key, g => g.Max(t => t.Team.Max(m => m.Level)));
        int[] stages = [.. TrainerStoryProfile.Load("BDSP")!.Stages.Select(s => s.Milestones.Max(m => levels[m]))];
        int[] caps = [.. stages.Take(BdspExtras.CapCount - 1), stages.Skip(BdspExtras.CapCount - 1).Max()];
        for (int i = 1; i < caps.Length; i++)
            caps[i] = Math.Max(caps[i], caps[i - 1]);
        return caps;
    }

    /// <summary>The badges each group of <see cref="BdspBadgeShop"/> asks for, or null when nothing of them is sold in every shop.</summary>
    public string? SoldByBadges => BdspBadgeShop.Read(_t);

    /// <summary>The tweaks this state has and the original does not, or null; for the analysis of a mod.</summary>
    public NdsTweakOptions? FindTweaks()
    {
        bool Every(string field, int value) => _t.Peek(P, "PersonalTable")["Personal"].Items.Skip(1).All(r => r[field].Int == value);
        var (items, first) = (_t.Peek(P, "ItemTable")["Item"], Original._t.Peek(P, "ItemTable")["Item"]);
        var priced = NdsItemPrices.Gen5.Where(p => Works(p.Key) && Pocket(p.Key) != TmPocket && first[p.Key]["price"].Int > 0 && first[p.Key]["price"].Int != p.Value).ToArray();
        var found = new NdsTweakOptions
        {
            FastEggHatching = Every("egg_birth", 1), NoEvYields = Every("exp_value", 0), GuaranteedCatch = Every("get_rate", 255),
            TradeAnyPokemon = TradesTakeAny, PersistentItems = ItemsReturn,
            ExperiencePercent = Extras.ExperiencePercent == 100 ? 0 : Extras.ExperiencePercent, EndlessCure = Extras.EndlessCure, EndlessRepel = Extras.EndlessRepel, EndlessCandy = Extras.EndlessCandy, PlayerLevelCaps = Extras.LevelCaps is { Length: > 0 } caps ? caps : null, ShinyRolls = Extras.ShinyRolls, RememberMoves = Extras.RememberMoves, RenameInMenu = Extras.RenameInMenu, SwitchChanges = Extras.Changes | BdspTableChanges.Found(_t, Original._t), DiggingBans = BuriedBans is { Count: > 0 } bans ? string.Join(',', bans) : null, DiggingAdds = BuriedAdds is { Count: > 0 } adds ? string.Join(',', adds) : null,
            BadgeShop = SoldByBadges, ChartCells = NdsTypeChart.FromValues(Original._t.TypeChart ?? BdspTypeChart.Original).CellsTo(TypeChart),
            SinglePurchase = Extras.SinglePurchase, UnlimitedItems = Extras.Unlimited.Length > 0 ? Extras.Unlimited : null,
            BalancedPrices = priced.All(p => p.Key == RareCandy || items[p.Key]["price"].Int == p.Value),
            CheapRareCandy = items[RareCandy]["price"].Int == 10 && _t.Peek(M, "ShopTable")["FS"].Items.Any(r => r["ItemNo"].Int == RareCandy && r["ZoneID"].Int == -1),
        };
        return found == new NdsTweakOptions() ? null : found;
    }
}
