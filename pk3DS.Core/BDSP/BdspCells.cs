#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using pk3DS.Core.Structures;
using pk3DS.Core.NDS;

namespace pk3DS.Core.BDSP;

// The sections of the game as the cells of the DS editors: same keys, fields and groups, so the editors and the randomizers are the same ones.
public sealed partial class BdspData
{
    private sealed record Location(NdsCell Cell, Action<int> Set);
    /// <summary>Entries that are not a zone of the encounter table.</summary>
    internal const int TrophyGarden = 1000, GreatMarsh = 1001, Honey = 1002, UndergroundLevels = 1003, UndergroundSpecial = 1004, Hideaway = 1100;
    private static readonly string[] Grass = ["ground_mons", "tairyo", "day", "night", "swayGrass", "gbaRuby", "gbaSapp", "gbaEme", "gbaFire", "gbaLeaf"], Water = ["water_mons", "boro_mons", "ii_mons", "sugoi_mons"];
    internal static readonly string[] Fields = [.. Grass, .. Water];
    private static string FieldName(string f) => f switch
    {
        "ground_mons" => "Hierba o cueva", "tairyo" => "Aparición masiva", "day" => "Día", "night" => "Noche", "swayGrass" => "Poké Radar", "water_mons" => "Surf",
        "boro_mons" => "Caña Vieja", "ii_mons" => "Caña Buena", "sugoi_mons" => "Supercaña", "gbaRuby" => "Hueco especial Rubí", "gbaSapp" => "Hueco especial Zafiro",
        "gbaEme" => "Hueco especial Esmeralda", "gbaFire" => "Hueco especial Rojo Fuego", _ => "Hueco especial Verde Hoja",
    };
    public static readonly IReadOnlyList<string> Natures = ["Fuerte", "Huraña", "Audaz", "Firme", "Pícara", "Osada", "Dócil", "Plácida", "Agitada", "Floja", "Miedosa", "Activa", "Seria", "Alegre", "Ingenua",
        "Modesta", "Afable", "Mansa", "Tímida", "Alocada", "Serena", "Amable", "Grosera", "Cauta", "Rara"];
    internal static readonly string[] StatNames = ["PS", "Ataque", "Defensa", "Velocidad", "At. esp.", "Def. esp."], TalentFields = ["Hp", "Atk", "Def", "Agi", "SpAtk", "SpDef"];
    private static readonly int[] StarterFirst = [387, 390, 393];

    public IReadOnlyList<NdsCell> Read(NdsSection section)
    {
        lock (_read)
            return _read.TryGetValue(section, out var known) ? known : _read[section] = [.. Locate(section, _t.Peek, _t.PeekCopies, _t.Roamers).Select(l => l.Cell)];
    }

    /// <summary>Manual edits by key. A value that does not exist or that the game cannot use rejects the whole edit.</summary>
    public (BdspData Next, IReadOnlyList<Gen5Change> Changes) Write(NdsSection section, IReadOnlyDictionary<string, int> edits, bool trainerFields = false)
    {
        if (section == NdsSection.Maps)
            return WriteMaps(edits);
        if (section == NdsSection.Starters)
            return SetStarters([.. Starters().Select((s, i) => edits.TryGetValue("0:Starter" + (i + 1), out int v) ? v : s)]);
        if (trainerFields && edits.Where(e => e.Key.EndsWith(":Teams", StringComparison.Ordinal)).ToDictionary(e => int.Parse(e.Key[..^6], System.Globalization.CultureInfo.InvariantCulture), e => e.Value) is { Count: > 0 } teams)
        {
            // First of all: the other edits may be in one of the new teams.
            var first = WithTeams(teams);
            var others = edits.Where(e => !e.Key.EndsWith(":Teams", StringComparison.Ordinal)).ToDictionary(e => e.Key, e => e.Value);
            if (others.Count == 0)
                return first;
            var second = first.Next.Write(section, others, trainerFields: true);
            return (second.Next, [.. first.Changes, .. second.Changes]);
        }
        return WriteCells(section, edits, trainerFields);
    }

    private (BdspData Next, IReadOnlyList<Gen5Change> Changes) WriteCells(NdsSection section, IReadOnlyDictionary<string, int> edits, bool trainerFields)
    {
        var changes = new List<Gen5Change>();
        var next = With(t =>
        {
            var byKey = (trainerFields ? TrainerFields(t.Table) : Locate(section, t.Table, t.Copies, t.Roamers)).ToDictionary(l => l.Cell.Key);
            foreach (var (key, value) in edits)
            {
                if (!byKey.TryGetValue(key, out var at))
                    throw new ArgumentException("Valor desconocido en esta sección: " + key);
                var cell = at.Cell;
                if (value < cell.Min || value > cell.Max)
                    throw new ArgumentException($"{cell.EntryName} · {cell.Field}: debe estar entre {cell.Min} y {cell.Max}.");
                if (value == cell.Value)
                    continue;
                if (cell.Kind == NdsValueKind.Move && value != 0 && !Usable(value))
                    throw new ArgumentException($"{cell.EntryName} · {cell.Field}: el movimiento {value} no se puede usar en este juego.");
                if (cell.Kind == NdsValueKind.Item && value != 0 && (value >= ItemNames.Count || ItemNames[value].Length == 0))
                    throw new ArgumentException($"{cell.EntryName} · {cell.Field}: el objeto {value} no existe en este juego.");
                changes.Add(new Gen5Change(section == NdsSection.Trainers ? $"Entrenador {cell.Entry} · {cell.EntryName} · {cell.Group}" : $"{cell.EntryName} · {cell.Group}", cell.Field, cell.Value, value));
            }
            foreach (var (key, value) in edits)
                if (byKey[key].Cell.Value != value)
                    byKey[key].Set(value);
            Follow(section, t, edits, byKey);
        });
        return (next.Settle(this, changes, section == NdsSection.Trainers ? edits : null), changes);
    }

    // ---- starters ----------------------------------------------------------------------------------------------------------------------
    private const string StarterScript = "d27r0101";
    public IReadOnlyList<int> Starters() => new BdspScript(_t.Peek(E, StarterScript)).StarterSpecies();

    internal (BdspData Next, IReadOnlyList<Gen5Change> Changes) SetStarters(int[] now)
    {
        if (now.Length != 3 || now.Distinct().Count() != 3 || now.Any(s => s is < 1 or > LastSpecies))
            throw new ArgumentException($"Se necesitan tres iniciales distintos entre 1 y {LastSpecies}.");
        int[] was = [.. Starters()];
        var changes = Enumerable.Range(0, 3).Where(i => was[i] != now[i]).Select(i => new Gen5Change("Iniciales · Iniciales", new[] { "Planta", "Fuego", "Agua" }[i], was[i], now[i])).ToList();
        if (changes.Count == 0)
            return (this, changes);
        var next = With(t =>
        {
            // The game still says which case was opened with the original number, so every later choice of the story keeps working.
            var gift = new BdspScript(t.Table(E, StarterScript));
            gift.StarterGift(now);
            gift.StarterNames(now);
            foreach (string other in new[] { "r201", "t02r0101" })
                new BdspScript(t.Table(E, other)).StarterNames(now);
            Briefcase(t, now);
            RivalStarters(t, now, changes);
        });
        return (next.Settle(this, changes), changes);
    }

    /// <summary>The question of the briefcase names the Pokémon and its category in the ten languages; the texts are the ones of the Pokédex.</summary>
    private void Briefcase(BdspTables t, int[] now)
    {
        var original = Original._t;
        foreach (string language in BdspProject.Languages)
        {
            string file = "Message/" + language, asset = language + "_dp_scenario1";
            UnityValue Word(string list, string label, int species) => original.Peek(BdspProject.Names, language + list)["labelDataArray"].Items.First(l => l["labelName"].Text == $"{label}_{species:000}")["wordDataArray"][0];
            var questions = t.Table(file, asset)["labelDataArray"].Items;
            var first = original.Peek(file, asset)["labelDataArray"].Items;
            for (int i = 0; i < 3; i++)
            {
                string label = $"8-EV_POKESELECT_0{i + 2}";
                var words = questions.First(l => l["labelName"].Text == label)["wordDataArray"].Items;
                var before = first.First(l => l["labelName"].Text == label)["wordDataArray"].Items;
                // Some languages write both in one piece, others in two; the width of the piece is what the game uses to fit the line.
                for (int w = 0; w < before.Count; w++)
                    (words[w]["str"].Text, words[w]["strWidth"].Float) = (before[w]["str"].Text, before[w]["strWidth"].Float);
                foreach (var (list, key) in new[] { ("_ss_monsname", "MONSNAME"), ("_ss_zkn_type", "ZKN_TYPE") })
                {
                    var known = Word(list, key, StarterFirst[i]);
                    string old = known["str"].Text;
                    int at = before.FindIndex(w => w["str"].Text.Contains(old, StringComparison.Ordinal));
                    if (at < 0)
                        throw new InvalidDataException($"El texto del maletín en {language} no nombra a {old}.");
                    var word = Word(list, key, now[i]);
                    words[at]["str"].Text = words[at]["str"].Text.Replace(old, word["str"].Text, StringComparison.Ordinal);
                    words[at]["strWidth"].Float += word["strWidth"].Float - known["strWidth"].Float;
                }
            }
        }
    }

    // ---- trainers ------------------------------------------------------------------------------------------------------------------------
    private (string Name, string Class) Label(UnityValue data, UnityValue types)
    {
        // Names and classes may have been shuffled: the label of each class says what it is called now.
        int type = data["TypeID"].Int;
        string label = type >= 0 && type < types.Count ? types[type]["LabelTrType"].Text : "";
        return (_lists.TrainerNames.GetValueOrDefault(data["NameLabel"].Text, ""), _lists.TrainerClasses.GetValueOrDefault(label, ""));
    }

    private string Title(UnityValue all, int trainer, int number)
    {
        var (name, type) = Label(all["TrainerData"][trainer], all["TrainerType"]);
        return $"{type} {name}".Trim() + (number > 1 ? $" · equipo {number}" : "");
    }

    /// <summary>Every trainer as the DS tools see it: moves and items are always the team's own.</summary>
    public IReadOnlyList<Gen5Trainer> Trainers()
    {
        if (_trainers is not null)
            return _trainers;
        var table = _t.Peek(M, "TrainerTable");
        var personal = _t.Peek(P, "PersonalTable")["Personal"];
        var list = new List<Gen5Trainer>();
        foreach (var (id, owner, number) in TeamRows(table))
        {
            var (data, team) = (table["TrainerData"][owner], table["TrainerPoke"][id]);
            var (name, type) = Label(data, table["TrainerType"]);
            list.Add(new Gen5Trainer(id, 3, data["TypeID"].Int, data["FightType"].Int != 0 ? data["FightType"].Int : IsDouble(data) ? 1 : 0, name, type, [.. Slots.Where(p => team[p + "MonsNo"].Int > 0).Select(p => new Gen5TrainerPokemon(team[p + "MonsNo"].Int, team[p + "FormNo"].Int,
                team[p + "Level"].Int, TalentFields.Sum(f => team[p + "Talent" + f].Int) * 255 / (31 * 6), AbilitySlot(personal[team[p + "MonsNo"].Int], team[p + "Tokusei"].Int), team[p + "Sex"].Int, team[p + "Item"].Int, Moves(team, p)))]) { OwnerId = owner, TeamNumber = number });
        }
        return _trainers = list;
    }

    private IReadOnlyList<NdsCell>? _trainerFields;
    /// <summary>The trainer form: the fields of the DS one, with nature, IVs and EVs, which these games have for each Pokémon.</summary>
    public IReadOnlyList<NdsCell> ReadTrainerFields() => _trainerFields ??= [.. TrainerFields(_t.Peek).Select(l => l.Cell)];

    private IEnumerable<Location> TrainerFields(Func<string, string, UnityValue> table)
    {
        var all = table(M, "TrainerTable");
        var personal = _t.Peek(P, "PersonalTable")["Personal"];
        string[] classes = [.. all["TrainerType"].Items.Select(x => _lists.TrainerClasses.GetValueOrDefault(x["LabelTrType"].Text, "Clase"))];
        foreach (var (id, owner, number) in TeamRows(all))
        {
            var (data, team) = (all["TrainerData"][owner], all["TrainerPoke"][id]);
            string title = Title(all, owner, number), group = "Datos del entrenador";
            int trainer = id, count = Slots.Count(p => team[p + "MonsNo"].Int > 0);
            Location L(string local, string field, int value, int min, int max, Action<int> set, NdsValueKind kind = NdsValueKind.Number, IReadOnlyList<string>? options = null) =>
                new(new NdsCell(trainer, title, group, field, local, value, Math.Min(min, value), Math.Max(max, value), kind) { Options = options }, set);
            Location F(string local, string field, UnityValue at, int min, int max, NdsValueKind kind = NdsValueKind.Number, IReadOnlyList<string>? options = null) => L(local, field, at.Int, min, max, v => at.Int = v, kind, options);
            // What is the trainer's, and not the team's, is only with the first one.
            if (number == 1)
                yield return F("Class", "Clase", data["TypeID"], 0, classes.Length - 1, NdsValueKind.Option, classes);
            yield return L("Count", "Pokémon en el equipo", count, count == 0 ? 0 : 1, 6, _ => { });
            // These games always keep the moves and items of every Pokémon.
            yield return L("HasMoves", "Movimientos personalizados · todo el equipo", 1, 1, 1, _ => { });
            yield return L("HasItems", "Objetos equipados explícitos · todo el equipo", 1, 1, 1, _ => { });
            for (int i = 0; number == 1 && i < 4; i++)
                yield return F("Item" + i, $"Objeto de combate {i + 1}", data["UseItem" + (i + 1)], 0, ItemNames.Count - 1, NdsValueKind.Item);
            if (number == 1)
            {
                // The game has its own double battles, against two trainers: those are not changed here.
                if (data["FightType"].Int == 0)
                    yield return L("Double", "Combate doble", IsDouble(data) ? 1 : 0, 0, 1, v => data[Marks].Int = data[Marks].Int & ~1 | v, NdsValueKind.Option, ["No", "Sí"]);
                yield return L("Teams", "Equipos distintos · el juego elige uno en cada combate", Extra(all, id) + 1, 1, MostTeams, _ => { });
            }
            for (int slot = 0; slot < 6; slot++)
            {
                string p = Slots[slot], k = $"P{slot}.";
                bool empty = team[p + "MonsNo"].Int == 0;
                group = "Pokémon " + (slot + 1);
                yield return L(k + "Species", "Especie", empty ? 1 : team[p + "MonsNo"].Int, 1, LastSpecies, v => team[p + "MonsNo"].Int = v, NdsValueKind.Species);
                yield return F(k + "Form", "Forma (ID del juego)", team[p + "FormNo"], 0, 27);
                yield return L(k + "Level", "Nivel", empty ? 1 : team[p + "Level"].Int, 1, 100, v => team[p + "Level"].Int = v);
                yield return F(k + "Nature", "Naturaleza", team[p + "Seikaku"], 0, 24, NdsValueKind.Option, Natures);
                yield return L(k + "Ability", "Habilidad", empty ? 1 : AbilitySlot(personal[team[p + "MonsNo"].Int], team[p + "Tokusei"].Int), 1, 3, v =>
                {
                    // Worked out from the species the team ends up with, in Follow.
                }, NdsValueKind.Option, ["De otra especie", "Primera", "Segunda", "Oculta"]);
                yield return F(k + "Gender", "Género", team[p + "Sex"], 0, 3, NdsValueKind.Option, ["Macho", "Hembra", "Sin género", "Al azar"]);
                yield return F(k + "Item", "Objeto equipado", team[p + "Item"], 0, ItemNames.Count - 1, NdsValueKind.Item);
                for (int m = 0; m < 4; m++)
                    yield return F(k + "Move" + m, $"Movimiento {m + 1}", team[$"{p}Waza{m + 1}"], 0, MoveNames.Count - 1, NdsValueKind.Move);
                for (int i = 0; i < 6; i++)
                    yield return F(k + "IV" + i, "IV " + StatNames[i], team[p + "Talent" + TalentFields[i]], 0, 31);
                for (int i = 0; i < 6; i++)
                    yield return F(k + "EV" + i, "EV " + StatNames[i], team[p + "Effort" + TalentFields[i]], 0, 252);
            }
        }
    }

    // How often each species appears in a hideaway at each of the six moments of the story, by the moment it is first there.
    internal static readonly int[][] HideawayWeights = [[50, 40, 35, 30, 30, 10], [0, 50, 40, 35, 30, 10], [0, 0, 50, 40, 35, 10], [0, 0, 0, 50, 40, 10], [0, 0, 0, 0, 50, 10], [0, 0, 0, 0, 0, 15]];

    /// <summary>The game draws a hideaway with a weight of each species, and most of them have none: a species that is new there gets the one of its moment.</summary>
    /// <remarks>Without it the game takes always the last of the candidates. What already has a weight keeps it.</remarks>
    private void WeighHideaways(BdspTables t)
    {
        var first = new Dictionary<int, int>();
        var moved = new HashSet<int>();
        foreach (string asset in _t.Assets(U).Where(a => a.StartsWith("UgEncount_", StringComparison.Ordinal)))
        {
            var (now, was) = (t.Table(U, asset)["table"].Items, Original._t.Peek(U, asset)["table"].Items);
            for (int i = 0; i < now.Count; i++)
            {
                int species = now[i]["monsno"].Int, moment = now[i]["zukanflag"].Int;
                if (species <= 0 || moment is < 1 or > 6)
                    continue;
                first[species] = Math.Min(first.GetValueOrDefault(species, 6), moment);
                if (i >= was.Count || was[i]["monsno"].Int != species)
                    moved.Add(species);
            }
        }
        foreach (var row in t.Table(U, "UgPokemonData")["table"].Items.Where(x => moved.Contains(x["monsno"].Int)))
        {
            int from = first[row["monsno"].Int] - 1;
            var weights = row["flagrate"].Items;
            for (int i = from; i < weights.Count && i < 6; i++)
                if (weights[i].Int == 0)
                    weights[i].Int = HideawayWeights[from][i];
        }
    }

    /// <summary>Copies, defaults and checks that a manual edit brings with it.</summary>
    private void Follow(NdsSection section, BdspTables t, IReadOnlyDictionary<string, int> edits, IReadOnlyDictionary<string, Location> cells)
    {
        int Value(string key) => edits.TryGetValue(key, out int v) ? v : cells[key].Cell.Value;
        switch (section)
        {
            case NdsSection.Trainers:
            {
                var all = t.Table(M, "TrainerTable");
                var table = all["TrainerPoke"];
                var owners = TeamRows(all).ToDictionary(r => r.Id, r => r.Owner);
                var personal = _t.Peek(P, "PersonalTable")["Personal"];
                bool form = cells.ContainsKey("1:Count");
                foreach (int id in edits.Keys.Select(k => cells[k].Cell.Entry).Distinct())
                {
                    var (row, old) = (table[id], _t.Peek(M, "TrainerTable")["TrainerPoke"][id]);
                    int had = Slots.Count(p => old[p + "MonsNo"].Int > 0), count = form ? Value(id + ":Count") : had;
                    if (form && count < had && _t.Peek(M, "TrainerTable")["TrainerData"][owners[id]]["FightType"].Int != 0)
                        throw new ArgumentException("No se puede reducir a mano un equipo de un combate doble.");
                    for (int slot = 0; slot < 6; slot++)
                    {
                        string p = Slots[slot], k = $"{id}:P{slot}.";
                        if (slot >= count)
                        {
                            if (edits.Any(e => e.Key.StartsWith(k, StringComparison.Ordinal) && e.Value != cells[e.Key].Cell.Value))
                                throw new ArgumentException("El Pokémon editado está fuera del equipo.");
                            if (slot < had)
                                CopyMember(table[0], "P1", row, p, blank: true);
                            continue;
                        }
                        if (slot >= had)
                        {
                            // A new member: what the first one has that is not in the form (Ball), and the data chosen.
                            foreach (string f in new[] { "Ball" })
                                row[p + f].Int = old["P1" + f].Int;
                            row[p + "MonsNo"].Int = Value(k + "Species");
                            row[p + "Level"].Int = Value(k + "Level");
                            if (Moves(row, p).All(m => m == 0))
                                MovesAt(row[p + "MonsNo"].Int, row[p + "Level"].Int).Select((m, i) => row[$"{p}Waza{i + 1}"].Int = m).ToArray();
                        }
                        int species = row[p + "MonsNo"].Int, before = old[p + "MonsNo"].Int;
                        if (species != before && !edits.ContainsKey(k + "Form")) row[p + "FormNo"].Int = 0;
                        if (species != before && !edits.ContainsKey(k + "Gender")) row[p + "Sex"].Int = 3;
                        if (form && (edits.ContainsKey(k + "Ability") || slot >= had) && Value(k + "Ability") is >= 1 and <= 3 and var ability)
                            row[p + "Tokusei"].Int = personal[species][AbilityFields[ability - 1]].Int;
                        int Effort(UnityValue r) => TalentFields.Sum(f => r[p + "Effort" + f].Int);
                        // Two trainers of the original already go over the limit; only what is edited has to keep it.
                        if (form && Effort(row) > Math.Max(510, Effort(old)))
                            throw new ArgumentException($"{cells[k + "Species"].Cell.EntryName} · Pokémon {slot + 1}: los EV suman más de 510.");
                    }
                }
                CheckDoubles(all, edits.Keys.Select(k => owners[cells[k].Cell.Entry]).Distinct());
                break;
            }
            case NdsSection.Encounters:
                if (edits.Keys.Any(k => cells[k].Cell.Entry >= Hideaway))
                    WeighHideaways(t);
                break;
            case NdsSection.Pokemon:
            {
                var rows = t.Table(P, "PersonalTable")["Personal"];
                var original = Original._t.Peek(P, "PersonalTable")["Personal"];
                var changed = edits.Keys.Select(k => cells[k].Cell.Entry).ToHashSet();
                // The Grand Underground chooses who appears in a hideaway by type, from a copy of its own that says -1 when there is no second type.
                var retyped = edits.Keys.Where(k => cells[k].Cell.Kind == NdsValueKind.Type).Select(k => cells[k].Cell.Entry).ToHashSet();
                if (retyped.Count > 0)
                foreach (var row in t.Table(U, "UgPokemonData")["table"].Items.Where(x => retyped.Contains(x["monsno"].Int)))
                {
                    row["type1ID"].Int = rows[row["monsno"].Int]["type1"].Int;
                    row["type2ID"].Int = rows[row["monsno"].Int]["type2"].Int is var second && second == row["type1ID"].Int ? -1 : second;
                }
                // Forms that are only another look have the data of their species.
                string[] same = [.. StatFields, "type1", "type2", .. AbilityFields, "get_rate", "grow", "sex", "item1", "item2", "item3"];
                for (int i = LastSpecies + 1; i < rows.Count; i++)
                    if (rows[i]["monsno"].Int is var b && changed.Contains(b))
                        foreach (string n in same.Where(n => original[i][n].Int == original[b][n].Int))
                            rows[i][n].Int = rows[b][n].Int;
                break;
            }
            case NdsSection.Machines:
            {
                var rows = t.Table(P, "PersonalTable")["Personal"];
                var original = Original._t.Peek(P, "PersonalTable")["Personal"];
                var changed = edits.Keys.Select(k => cells[k].Cell.Entry).ToHashSet();
                for (int i = LastSpecies + 1; i < rows.Count; i++)
                    if (rows[i]["monsno"].Int is var b && changed.Contains(b))
                        for (int k = 1; k <= 4; k++)
                            if (original[i]["machine" + k].Plain.Equals(original[b]["machine" + k].Plain))
                                rows[i]["machine" + k].SetBits(Bits(rows[b]["machine" + k]));
                break;
            }
            case NdsSection.Evolutions:
            {
                // The other forms of a species evolve like it when they did.
                var table = t.Table(P, "EvolveTable")["Evolve"];
                var original = Original._t.Peek(P, "EvolveTable")["Evolve"];
                var personal = _t.Peek(P, "PersonalTable")["Personal"];
                var changed = edits.Keys.Select(k => cells[k].Cell.Entry).ToHashSet();
                for (int i = LastSpecies + 1; i < table.Count; i++)
                {
                    int b = personal[i]["monsno"].Int;
                    int[] own = original[i]["ar"].Numbers(), now = table[b]["ar"].Numbers();
                    if (!changed.Contains(b) || own.Length == 0 || own.Length != original[b]["ar"].Count)
                        continue;
                    for (int k = 0; k + 4 < Math.Min(own.Length, now.Length); k += 5)
                        if (now[k + 2] == own[k + 2])
                            now[k + 3] = own[k + 3];
                    table[i]["ar"].SetNumbers(now);
                }
                break;
            }
            case NdsSection.Statics:
                if (t.Roamers[0] == t.Roamers[1])
                    throw new ArgumentException("Los dos Pokémon que huyen por la región deben ser distintos: el juego los distingue por su especie.");
                break;
            case NdsSection.MoveLists:
                DescribeMachines(t);
                break;
            case NdsSection.Trades:
            {
                var rows = t.Table(M, "LocalKoukanData")["data"].Items;
                var personal = _t.Peek(P, "PersonalTable")["Personal"];
                foreach (int trade in edits.Keys.Select(k => cells[k].Cell.Entry).Distinct())
                    foreach (var row in rows.Where((_, i) => i % Trades == trade))
                    {
                        int species = row["monsno"].Int, ratio = personal[species]["sex"].Int;
                        // Gender 0 is male: only a species that can be male keeps it.
                        row["sex"].Int = ratio == 255 ? 2 : ratio == 254 ? 1 : ratio == 0 ? 0 : row["sex"].Int == 2 ? 0 : row["sex"].Int;
                        if (edits.ContainsKey(trade + ":Given") || edits.ContainsKey(trade + ":Level"))
                            MovesAt(species, row["level"].Int).Select((m, i) => row["waza"][i].Int = m).ToArray();
                    }
                // What is asked for is also in the script and in the window; the dialogue names both.
                BdspTrades.Follow(t, Original._t, edits.Keys.Where(k => k.EndsWith(":Given", StringComparison.Ordinal) || k.EndsWith(":Requested", StringComparison.Ordinal)).Select(k => cells[k].Cell.Entry).ToHashSet());
                break;
            }
            case NdsSection.Items:
                CheckItems(t, edits, [.. edits.Keys.Select(k => cells[k].Cell.Entry)]);
                break;
            case NdsSection.Pickup:
                CheckPickup(t);
                break;
            case NdsSection.Facilities:
                CheckTower(t, edits, cells);
                break;
            case NdsSection.Shops:
                foreach (var (key, value) in edits)
                    if (cells[key].Cell is var cell && cell.Value != value && (cell.EntryName.StartsWith(PointShop, StringComparison.Ordinal) ? _t.Peek(P, "ItemTable")["Item"][value]["bp_price"].Int : Price(value)) <= 0)
                        throw new ArgumentException($"{cell.EntryName} · {cell.Field}: {ItemNames[value]} no tiene precio en este juego.");
                break;
        }
    }

    /// <summary>The first properties of a move (<see cref="MoveField.FlagNames"/>) are the ones of 3DS and the dances.</summary>
    private const int MoveFlags = 17;
    internal static uint Bits(UnityValue v) => unchecked((uint)(long)v.Plain);

    /// <summary>Copies one member of a team, or empties its place with the values the game leaves in one.</summary>
    internal static void CopyMember(UnityValue from, string slot, UnityValue to, string place, bool blank = false)
    {
        foreach (string field in from.FieldNames.Where(f => f.StartsWith(slot, StringComparison.Ordinal)))
            to[place + field[2..]].Int = blank ? field[2..] switch { "Sex" => 3, "Ball" => 28, "Seal" => -1, _ => 0 } : from[field].Int;
    }

    /// <summary>The description of a machine is that of its move, in every language of the game.</summary>
    private void DescribeMachines(BdspTables t)
    {
        var now = MachineRows(t.Peek(P, "ItemTable")).ToDictionary(w => w["itemNo"].Int, w => w["wazaNo"].Int);
        var was = MachineRows(_t.Peek(P, "ItemTable")).ToDictionary(w => w["itemNo"].Int, w => w["wazaNo"].Int);
        foreach (string language in BdspProject.Languages)
        {
            string file = "Message/" + language;
            var moves = t.Peek(file, language + "_ss_wazainfo")["labelDataArray"].Items.ToDictionary(l => l["labelName"].Text);
            foreach (var l in t.Table(file, language + "_ss_iteminfo")["labelDataArray"].Items)
                if (int.TryParse(l["labelName"].Text.Split('_')[^1], out int id) && now.TryGetValue(id, out int move) && was[id] != move && moves.TryGetValue($"WAZAINFO_{move:000}", out var info))
                    l["wordDataArray"].CopyItems(info["wordDataArray"]);
        }
    }

    // ---- where each value is ------------------------------------------------------------------------------------------------------------
    /// <summary>Different in-game trades; the table repeats them once per language.</summary>
    private const int Trades = 4;
    private IReadOnlyList<string>? _itemPlaces;
    /// <summary>The place of each item of the field, in the order of the editor; empty when no map has it.</summary>
    public IReadOnlyList<string> FieldItemPlaces() { lock (_read) return _itemPlaces ??= BdspData.FieldItemPlaces(_t, _lists.Zone); }
    private const string PointShop = "Puntos de batalla";
    // The place of the scripts that open each one; the others are opened by a script shared by several places.
    private static string SpecialShop(int id) => "Tienda especial " + id + id switch
    {
        0 => " · miel", 1 => " · Pueblo Caelestis", 2 => " · Ciudad Vetusta, herboristería", 3 => " · Rocavelo, 1.ª planta, pociones", 4 => " · Rocavelo, 1.ª planta, Poké Balls", 5 => " · Rocavelo, 2.ª planta, objetos X",
        6 => " · Rocavelo, 2.ª planta, vitaminas", 7 => " · Rocavelo, 3.ª planta, MT 1", 8 => " · Rocavelo, 3.ª planta, MT 2", 9 or 10 => " · Poké Ball", 11 => " · bebidas", 12 => " · Leche Mu-mu", _ => "",
    };

    private IEnumerable<Location> Locate(NdsSection section, Func<string, string, UnityValue> table, Func<string, string, UnityValue[]> copies, int[] roamers)
    {
        int items = ItemNames.Count - 1, moves = MoveNames.Count - 1;
        switch (section)
        {
            case NdsSection.Starters:
                string[] slots = ["Planta", "Fuego", "Agua"];
                foreach (var (s, i) in Starters().Select((s, i) => (s, i)))
                    yield return new(new NdsCell(0, "Iniciales", "Iniciales", slots[i], "Starter" + (i + 1), s, 1, LastSpecies, NdsValueKind.Species), _ => throw new InvalidOperationException());
                break;
            case NdsSection.Trainers:
            {
                var all = table(M, "TrainerTable");
                foreach (var (id, owner, number) in TeamRows(all))
                {
                    var team = all["TrainerPoke"][id];
                    string title = Title(all, owner, number);
                    for (int slot = 0; slot < 6 && team[Slots[slot] + "MonsNo"].Int > 0; slot++)
                    {
                        string p = Slots[slot], group = "Pokémon " + (slot + 1), prefix = "P" + slot + ".";
                        yield return At(new(id, title, group, "Especie", prefix + "Species", team[p + "MonsNo"].Int, 1, LastSpecies, NdsValueKind.Species), team[p + "MonsNo"]);
                        yield return At(new(id, title, group, "Nivel", prefix + "Level", team[p + "Level"].Int, 1, 100, NdsValueKind.Number), team[p + "Level"]);
                        yield return At(new(id, title, group, "Objeto equipado", prefix + "Item", team[p + "Item"].Int, 0, items, NdsValueKind.Item), team[p + "Item"]);
                        for (int m = 1; m <= 4; m++)
                            yield return At(new(id, title, group, "Movimiento " + m, prefix + "Move" + m, team[$"{p}Waza{m}"].Int, 0, moves, NdsValueKind.Move), team[$"{p}Waza{m}"]);
                    }
                }
                break;
            }
            case NdsSection.Encounters:
            {
                var wild = table(S, Game.EncounterTable);
                var zones = wild["table"].Items;
                var repeated = zones.GroupBy(z => _lists.Zone(z["zoneID"].Int)).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
                for (int z = 0; z < zones.Count; z++)
                {
                    int id = zones[z]["zoneID"].Int;
                    string name = id < 0 ? "Sin zona · tabla " + z : _lists.Zone(id) is var plain && repeated.Contains(plain) ? $"{plain} · zona {id}" : plain;
                    for (int type = 0; type < Fields.Length; type++)
                    {
                        var list = zones[z][Fields[type]].Items;
                        for (int i = 0; i < list.Count; i++)
                        {
                            if (list[i]["monsNo"].Int == 0)
                                continue;
                            string group = FieldName(Fields[type]), prefix = $"T{type}.S{i}.", slot = "Hueco " + (i + 1);
                            yield return At(new(z, name, group, slot + " · especie", prefix + "Species", list[i]["monsNo"].Int, 1, LastSpecies, NdsValueKind.Species), list[i]["monsNo"]);
                            if (list[i]["minlv"].Int > 0)
                                yield return At(new(z, name, group, slot + " · nivel mínimo", prefix + "MinLevel", list[i]["minlv"].Int, 1, 100, NdsValueKind.Number), list[i]["minlv"]);
                            if (list[i]["maxlv"].Int > 0)
                                yield return At(new(z, name, group, slot + " · nivel máximo", prefix + "MaxLevel", list[i]["maxlv"].Int, 1, 100, NdsValueKind.Number), list[i]["maxlv"]);
                        }
                    }
                }
                foreach (var (list, fields, entry, name) in new[] { ("urayama", new[] { "monsNo" }, TrophyGarden, "Jardín Trofeo"), ("safari", ["MonsNo"], GreatMarsh, "Gran Pantano"), ("mistu", ["Normal", "Rare", "SuperRare"], Honey, "Árboles con miel") })
                {
                    var rows = wild[list].Items;
                    for (int f = 0; f < fields.Length; f++)
                        for (int i = 0; i < rows.Count; i++)
                            if (rows[i][fields[f]].Int > 0)
                                yield return At(new(entry, name, entry == Honey ? new[] { "Normales", "Raros", "Muy raros" }[f] : "Pokémon", $"Hueco {i + 1} · especie", $"T{f}.S{i}.Species", rows[i][fields[f]].Int, 1, LastSpecies, NdsValueKind.Species), rows[i][fields[f]]);
                }
                var levels = table(U, "UgEncountLevel")["Data"].Items;
                for (int i = 0; i < levels.Count; i++)
                {
                    string group = i == 0 ? "Subsuelo con 0 o 1 medallas" : i == levels.Count - 1 ? "Subsuelo tras completar la historia" : $"Subsuelo con {i + 1} medallas";
                    yield return At(new(UndergroundLevels, "Subsuelo · niveles", group, "nivel mínimo", $"T{i}.S0.MinLevel", levels[i]["MinLv"].Int, 1, 100, NdsValueKind.Number), levels[i]["MinLv"]);
                    yield return At(new(UndergroundLevels, "Subsuelo · niveles", group, "nivel máximo", $"T{i}.S0.MaxLevel", levels[i]["MaxLv"].Int, 1, 100, NdsValueKind.Number), levels[i]["MaxLv"]);
                }
                foreach (string asset in _t.Assets(U).Where(a => a.StartsWith("UgEncount_", StringComparison.Ordinal)).Order(StringComparer.Ordinal).Append("UgSpecialPokemon"))
                {
                    bool special = asset == "UgSpecialPokemon";
                    var rows = table(U, asset)[special ? "Sheet1" : "table"].Items;
                    int entry = special ? UndergroundSpecial : Hideaway + int.Parse(asset[^2..]);
                    for (int i = 0; i < rows.Count; i++)
                        if (rows[i]["monsno"].Int > 0)
                            yield return At(new(entry, special ? "Subsuelo · especiales" : "Subsuelo · guarida " + asset[^2..], "Pokémon", $"Hueco {i + 1} · especie", $"T0.S{i}.Species", rows[i]["monsno"].Int, 1, LastSpecies, NdsValueKind.Species), rows[i]["monsno"]);
                }
                break;
            }
            case NdsSection.FieldItems:
            {
                int n = 0;
                foreach (var (asset, name) in new[] { ("fld_item", "Objeto visible "), ("hide_item", "Objeto oculto ") })
                    foreach (var (item, set) in new BdspScript(table(E, asset)).Items().ToArray())
                        yield return new(new NdsCell(n, name + ++n, "Objeto", "Objeto", "Item", item, 1, items, NdsValueKind.Item), set);
                break;
            }
            case NdsSection.Items:
                foreach (var cell in ItemCells(table))
                    yield return cell;
                break;
            case NdsSection.Pickup:
                foreach (var cell in PickupCells(table))
                    yield return cell;
                break;
            case NdsSection.Facilities:
                foreach (var cell in TowerCells(table))
                    yield return cell;
                break;
            case NdsSection.Shops:
            {
                var shop = table(M, "ShopTable");
                int entry = 0;
                foreach (var (list, field, name) in new (string, string, Func<int, string>)[] { ("FS", "ZoneID", z => z < 0 ? "Todas las tiendas Pokémon" : "Mostrador de " + _lists.Zone(z)), ("FixedShop", "ShopID", SpecialShop), ("BPShop", "NPCID", s => $"{PointShop} · mostrador {s + 1}") })
                    foreach (var counter in shop[list].Items.GroupBy(r => r[field].Int))
                    {
                        int i = 0;
                        string title = name(counter.Key) + (FixedShop(list, counter.Key) ? " · fija" : "");
                        foreach (var row in counter)
                        {
                            yield return At(new(entry, title, "Productos", "Producto " + (i + 1), "Item" + i, row["ItemNo"].Int, 1, items, NdsValueKind.Item), row["ItemNo"]);
                            i++;
                        }
                        entry++;
                    }
                break;
            }
            case NdsSection.Pokemon:
            {
                var personal = table(P, "PersonalTable")["Personal"];
                for (int s = 1; s <= LastSpecies; s++)
                {
                    var p = personal[s];
                    int species = s;
                    Location L(string group, string field, string local, UnityValue at, int min, int max, NdsValueKind kind, IReadOnlyList<string>? options = null) => At(new NdsCell(species, SpeciesNames[species], group, field, local, at.Int, min, max, kind) { Options = options }, at);
                    for (int i = 0; i < 6; i++)
                        yield return L("Estadísticas base", StatNames[i], "Stat" + i, p[StatFields[i]], 1, 255, NdsValueKind.Number);
                    yield return L("Tipos", "Tipo 1", "Type1", p["type1"], 0, 17, NdsValueKind.Type);
                    yield return L("Tipos", "Tipo 2", "Type2", p["type2"], 0, 17, NdsValueKind.Type);
                    // A species without a second or hidden ability repeats the first one: the editors show it as none.
                    int first = p["tokusei1"].Int;
                    for (int i = 0; i < 3; i++)
                    {
                        var at = p[AbilityFields[i]];
                        bool none = i > 0 && at.Int == first;
                        yield return new(new NdsCell(s, SpeciesNames[s], "Habilidades", i == 2 ? "Habilidad oculta" : "Habilidad " + (i + 1), "Ability" + (i + 1), none ? 0 : at.Int, i == 0 ? 1 : 0, AbilityNames.Count - 1, NdsValueKind.Ability), i == 0
                            ? v => { foreach (string n in AbilityFields.Skip(1).Where(n => p[n].Int == p["tokusei1"].Int)) p[n].Int = v; at.Int = v; }
                            : v => at.Int = v == 0 ? p["tokusei1"].Int : v);
                    }
                    yield return L("Captura y crianza", "Ratio de captura", "CatchRate", p["get_rate"], 0, 255, NdsValueKind.Number);
                    yield return L("Captura y crianza", "Crecimiento", "Growth", p["grow"], 0, 5, NdsValueKind.Option, NdsDataSource.GrowthNames);
                    yield return L("Captura y crianza", "Ratio de género", "Gender", p["sex"], 0, 255, NdsValueKind.Number);
                    string[] held = ["Objeto común", "Objeto raro", "Objeto muy raro"];
                    for (int i = 0; i < 3; i++)
                        yield return L("Objetos en estado salvaje", held[i], "Item" + (i + 1), p["item" + (i + 1)], 0, items, NdsValueKind.Item);
                }
                break;
            }
            case NdsSection.Moves:
            {
                var rows = table(P, "WazaTable")["Waza"];
                for (int m = 1; m < rows.Count; m++)
                {
                    if (!Usable(m))
                        continue;
                    var w = rows[m];
                    int move = m;
                    Location L(string field, string local, UnityValue at, int min, int max, NdsValueKind kind, IReadOnlyList<string>? options = null) => At(new NdsCell(move, MoveNames[move], "Movimiento", field, local, at.Int, min, max, kind) { Options = options }, at);
                    yield return L("Tipo", "Type", w["type"], 0, 17, NdsValueKind.Type);
                    yield return L("Categoría", "Category", w["damageType"], 0, 2, NdsValueKind.Option, Source.Categories);
                    yield return L("Poder", "Power", w["power"], 0, 255, NdsValueKind.Number);
                    yield return L("Precisión", "Accuracy", w["hitPer"], 0, 101, NdsValueKind.Number);
                    yield return L("PP", "PP", w["basePP"], 1, 64, NdsValueKind.Number);
                    yield return L("Prioridad", "Priority", w["priority"], -7, 7, NdsValueKind.Number);
                    foreach (var x in MoveField.All.Where(x => !x.IsFlag || x.Shift < MoveFlags))
                    {
                        var at = w[x.Column];
                        if (x.IsFlag)
                        {
                            uint mask = 1u << x.Shift;
                            yield return new(new NdsCell(move, MoveNames[move], x.Group, x.Label, x.Local, (Bits(at) & mask) != 0 ? 1 : 0, 0, 1, NdsValueKind.Flag), v => at.SetBits(v == 1 ? Bits(at) | mask : Bits(at) & ~mask));
                            continue;
                        }
                        var (max, options) = x.For(at.Int);
                        yield return At(new NdsCell(move, MoveNames[move], x.Group, x.Label, x.Local, at.Int, x.Min, max, options is null ? NdsValueKind.Number : NdsValueKind.Option) { Options = options }, at);
                    }
                }
                break;
            }
            case NdsSection.Learnsets:
            {
                var rows = table(P, "WazaOboeTable")["WazaOboe"];
                for (int s = 1; s <= LastSpecies; s++)
                    for (int i = 0; i * 2 + 1 < rows[s]["ar"].Count; i++)
                    {
                        yield return At(new(s, SpeciesNames[s], "Movimiento " + (i + 1), "Movimiento", $"M{i}.Move", rows[s]["ar"][i * 2 + 1].Int, 1, moves, NdsValueKind.Move), rows[s]["ar"][i * 2 + 1]);
                        yield return At(new(s, SpeciesNames[s], "Movimiento " + (i + 1), "Nivel", $"M{i}.Level", rows[s]["ar"][i * 2].Int, 0, 100, NdsValueKind.Number), rows[s]["ar"][i * 2]);
                    }
                break;
            }
            case NdsSection.Evolutions:
            {
                var rows = table(P, "EvolveTable")["Evolve"];
                for (int s = 1; s <= LastSpecies; s++)
                {
                    var list = rows[s]["ar"];
                    int[] now = list.Numbers();
                    int species = s;
                    for (int i = 0; i < Math.Max(7, now.Length / 5); i++)
                    {
                        int k = i * 5;
                        int Get(int f) => k + f < now.Length ? now[k + f] : 0;
                        // The table only holds the ways to evolve a species has, so it grows or shrinks with them.
                        void Put(int f, int v)
                        {
                            if (k + 5 > now.Length)
                                Array.Resize(ref now, k + 5);
                            now[k + f] = v;
                            list.SetNumbers(Enumerable.Range(0, now.Length / 5).Where(e => now[e * 5] != 0 && now[e * 5 + 2] != 0).SelectMany(e => now[(e * 5)..(e * 5 + 5)]).ToArray());
                        }
                        string group = "Evolución " + (i + 1);
                        yield return new(new NdsCell(s, SpeciesNames[s], group, "Método", $"E{i}.Method", Get(0), 0, Source.EvolutionMethods.Count - 1, NdsValueKind.Option) { Options = Source.EvolutionMethods }, v =>
                        {
                            bool was = ByLevel(Get(0));
                            Put(0, v);
                            if (was != ByLevel(v)) { Put(1, 0); Put(4, 0); }
                        });
                        yield return new(new NdsCell(s, SpeciesNames[s], group, "Parámetro (nivel u objeto)", $"E{i}.Param", ByLevel(Get(0)) ? Get(4) : Get(1), 0, 0xFFFF, NdsValueKind.Number), v =>
                        {
                            if (ByLevel(Get(0)) && v > 100)
                                throw new ArgumentException($"{SpeciesNames[species]} · {group}: el nivel debe estar entre 1 y 100.");
                            Put(ByLevel(Get(0)) ? 4 : 1, v);
                        });
                        yield return new(new NdsCell(s, SpeciesNames[s], group, "Especie", $"E{i}.Species", Get(2), 0, LastSpecies, NdsValueKind.Species), v => { Put(2, v); Put(3, 0); });
                    }
                }
                break;
            }
            case NdsSection.Machines:
            {
                var rows = table(P, "PersonalTable")["Personal"];
                for (int s = 1; s <= LastSpecies; s++)
                    for (int bit = 0; bit < AllMachines; bit++)
                    {
                        var at = rows[s]["machine" + (bit / 32 + 1)];
                        uint mask = 1u << bit % 32;
                        yield return new(new NdsCell(s, SpeciesNames[s], "MT y MO", Source.MachineName(bit), "B" + bit, (Bits(at) & mask) != 0 ? 1 : 0, 0, 1, NdsValueKind.Flag), v => at.SetBits(v == 1 ? Bits(at) | mask : Bits(at) & ~mask));
                    }
                break;
            }
            case NdsSection.MoveLists:
                foreach (var w in MachineRows(table(P, "ItemTable")).Take(Machines))
                    yield return At(new(0, "Movimientos de las MT", "MT", $"Movimiento de la MT{w["machineNo"].Int:00}", "TM" + (w["machineNo"].Int - 1), w["wazaNo"].Int, 1, moves, NdsValueKind.Move), w["wazaNo"]);
                break;
            case NdsSection.EggMoves:
                foreach (var row in table(P, "TamagoWazaTable")["Data"].Items.Where(x => x["no"].Int is >= 1 and <= LastSpecies && x["formNo"].Int == 0))
                    for (int i = 0; i < row["wazaNo"].Count; i++)
                        yield return At(new(row["no"].Int, SpeciesNames[row["no"].Int], "Movimientos huevo", "Movimiento huevo " + (i + 1), "E" + i, row["wazaNo"][i].Int, 1, moves, NdsValueKind.Move), row["wazaNo"][i]);
                break;
            case NdsSection.Trades:
            {
                var rows = table(M, "LocalKoukanData")["data"].Items;
                for (int i = 0; i < Trades; i++)
                {
                    var all = rows.Where((_, k) => k % Trades == i).ToArray();
                    string name = $"Intercambio {i + 1} · {SpeciesNames[Original._t.Peek(M, "LocalKoukanData")["data"][i]["monsno"].Int]}";
                    int trade = i;
                    Location L(string field, string local, string at, int min, int max, NdsValueKind kind) => new(new NdsCell(trade, name, "Intercambio", field, local, all[0][at].Int, min, max, kind), v => { foreach (var r in all) r[at].Int = v; });
                    yield return L("Especie entregada", "Given", "monsno", 1, LastSpecies, NdsValueKind.Species);
                    yield return L("Especie pedida", "Requested", "target", 1, LastSpecies, NdsValueKind.Species);
                    yield return L("Objeto", "Item", "itemno", 0, items, NdsValueKind.Item);
                    yield return L("Nivel", "Level", "level", 1, 100, NdsValueKind.Number);
                }
                break;
            }
            case NdsSection.Maps:
                foreach (var at in MapCells(table))
                    yield return at;
                break;
            case NdsSection.Statics:
                foreach (var st in Statics())
                {
                    var scripts = copies(E, st.Script).Select(s => new BdspScript(s)).ToArray();
                    var spots = scripts[0].Spots();
                    string name = $"{SpeciesNames[st.Species]} · {st.Script.ToUpperInvariant()}";
                    var first = spots[st.Spots[0]];
                    yield return new(new NdsCell(st.Entry, name, st.Kind, "Especie", "Species", first.Species, 1, LastSpecies, NdsValueKind.Species), v => { foreach (var s in scripts) foreach (int at in st.Spots) s.SetSpecies(at, v); });
                    if (first.Level > 0)
                        yield return new(new NdsCell(st.Entry, name, st.Kind, "Nivel", "Level", first.Level, 1, 100, NdsValueKind.Number), v => { foreach (var s in scripts) foreach (int at in st.Spots) s.SetLevel(at, v); });
                }
                for (int i = 0; i < 2; i++)
                {
                    int which = i, original = BdspRoamers.Original[i];
                    string script = BdspRoamers.Scripts[i];
                    var scripts = copies(E, script).Select(s => new BdspScript(s)).ToArray();
                    int[] at = [.. new BdspScript(Original._t.PeekCopies(E, script)[0]).Spots().Select((x, n) => (x, n)).Where(x => x.x.Species == original).Select(x => x.n)];
                    yield return new(new NdsCell(Statics().Count + i, $"{SpeciesNames[original]} · {script.ToUpperInvariant()}", "Errante por la región", "Especie", "Species", roamers[i], 1, LastSpecies, NdsValueKind.Species), v =>
                    {
                        roamers[which] = v;
                        foreach (var s in scripts) foreach (int spot in at) s.SetSpecies(spot, v);
                    });
                }
                break;
        }
    }

    internal static bool ByLevel(int method) => method is 4 or (>= 9 and <= 15) or 23 or 24;
    /// <summary>The counter of every Poké Mart keeps its Balls and medicine; Battle Points have prices of their own.</summary>
    private static bool FixedShop(string list, int counter) => list == "BPShop" || list == "FS" && counter < 0;

    // ---- battles and gifts of the scripts ---------------------------------------------------------------------------------------------------
    private sealed record Static(int Entry, string Script, int Species, string Kind, int[] Spots);
    private IReadOnlyList<Static>? _statics;
    /// <summary>One entry per script and original species, found in the original scripts so that it keeps its number after any change.</summary>
    private IReadOnlyList<Static> Statics()
    {
        if (!ReferenceEquals(Original, this))
            return Original.Statics();
        if (_statics is not null)
            return _statics;
        var list = new List<Static>();
        foreach (string script in BdspScript.HoldsPokemon.Order(StringComparer.Ordinal))
        {
            var spots = new BdspScript(_t.PeekCopies(E, script)[0]).Spots();
            foreach (var s in spots.Where(s => s.Battle || s.Gift).DistinctBy(s => s.Species))
            {
                int[] same = [.. Enumerable.Range(0, spots.Count).Where(i => spots[i].Species == s.Species).OrderBy(i => spots[i].Battle || spots[i].Gift ? 0 : 1)];
                list.Add(new(list.Count, script, s.Species, s.Battle ? "Combate fijo" : s.Egg ? "Huevo" : "Regalo", same));
            }
        }
        return _statics = list;
    }
}
