#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using pk3DS.Core.NDS;

namespace pk3DS.Core.BDSP;

// The Battle Tower: each battle has its trainer and three Pokémon (four in doubles), taken from a list that both kinds of battle share.
public sealed partial class BdspData
{
    private const string TowerPokemon = "TowerTrainerTable";
    private const int TowerDoubles = 5000, TowerSets = 10000, MostEffortEach = 252, MostEffortAll = 510;
    private static readonly string[] TowerMoves = ["Waza1", "Waza2", "Waza3", "Waza4"];

    private IEnumerable<Location> TowerCells(Func<string, string, UnityValue> table)
    {
        var tower = table(M, TowerPokemon);
        var (pokemon, trainers) = (tower["TrainerPoke"].Items, tower["TrainerData"].Items);
        string Species(int s) => s >= 0 && s < SpeciesNames.Count ? SpeciesNames[s] : "#" + s;
        var classes = _t.Peek(M, "TrainerTable")["TrainerType"].Items.GroupBy(r => r["TrainerID"].Int).ToDictionary(g => g.Key, g => _lists.TrainerClasses.GetValueOrDefault(g.First()["LabelTrType"].Text, ""));
        string[] people = [.. trainers.Select(t => $"{classes.GetValueOrDefault(t["TrainerType"].Int, "")} {_lists.TrainerNames.GetValueOrDefault(t["NameLabel"].Text, "")}".Trim())];
        string[] sets = [.. pokemon.Select(p => Species(p["MonsNo"].Int))];
        int[] ids = [.. pokemon.Select(p => p["ID"].Int)];
        var places = ids.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
        foreach (var (asset, list, first, name) in new[] { ("TowerSingleStockTable", "TowerSingleStock", 0, "Combate individual"), ("TowerDoubleStockTable", "TowerDoubleStock", TowerDoubles, "Combate doble") })
        {
            var rows = table(M, asset)[list].Items;
            for (int i = 0; i < rows.Count; i++)
            {
                var who = rows[i]["TrainerID"];
                string title = "", group = "Entrenador";
                foreach (var (value, n) in (who.IsList ? who.Items : [who]).Select((v, n) => (v, n)))
                {
                    if (value.Int < 0 || value.Int >= people.Length)
                        continue;
                    if (title.Length == 0)
                        title = $"{name} {i:000} · {people[value.Int]}";
                    yield return At(new(first + i, title, group, "Entrenador " + (n + 1), "Trainer" + n, value.Int, 0, people.Length - 1, NdsValueKind.Option) { Options = people }, value);
                }
                if (title.Length == 0)
                    title = $"{name} {i:000}";
                var team = rows[i]["PokeID"].Items;
                for (int n = 0; n < team.Count; n++)
                    if (places.TryGetValue(team[n].Int, out int now))
                    {
                        var slot = team[n];
                        yield return new(new(first + i, title, "Equipo", "Pokémon " + (n + 1), "Choice" + n, now, 0, sets.Length - 1, NdsValueKind.Option) { Options = sets }, v => slot.Int = ids[v]);
                    }
            }
        }
        for (int i = 0; i < pokemon.Count; i++)
        {
            var (row, entry) = (pokemon[i], TowerSets + i);
            string title = $"Pokémon {i:0000} · {Species(row["MonsNo"].Int)}";
            Location L(string group, string field, string at, int min, int max, NdsValueKind kind = NdsValueKind.Number) =>
                At(new(entry, title, group, field, at, row[at].Int, Math.Min(min, row[at].Int), Math.Max(max, row[at].Int), kind) { Options = at == "Seikaku" ? Natures : null }, row[at]);
            yield return L("Pokémon", "Especie", "MonsNo", 1, LastSpecies, NdsValueKind.Species);
            yield return L("Pokémon", "Forma", "FormNo", 0, 31);
            yield return L("Pokémon", "Naturaleza", "Seikaku", 0, Natures.Count - 1, NdsValueKind.Option);
            yield return L("Pokémon", "Habilidad", "Tokusei", 1, AbilityNames.Count - 1, NdsValueKind.Ability);
            yield return L("Pokémon", "Objeto equipado", "Item", 0, ItemNames.Count - 1, NdsValueKind.Item);
            yield return L("Pokémon", "Variocolor", "IsRare", 0, 1, NdsValueKind.Flag);
            for (int m = 0; m < TowerMoves.Length; m++)
                yield return L("Movimientos", "Movimiento " + (m + 1), TowerMoves[m], 0, MoveNames.Count - 1, NdsValueKind.Move);
            for (int stat = 0; stat < TalentFields.Length; stat++)
                yield return L("IV", StatNames[stat], "Talent" + TalentFields[stat], 0, 31);
            for (int stat = 0; stat < TalentFields.Length; stat++)
                yield return L("EV (510 en total)", StatNames[stat], "Effort" + TalentFields[stat], 0, MostEffortEach);
        }
    }

    private void CheckTower(BdspTables t, IReadOnlyDictionary<string, int> edits, IReadOnlyDictionary<string, Location> cells)
    {
        var rows = t.Table(M, TowerPokemon)["TrainerPoke"].Items;
        var personal = _t.Peek(P, "PersonalTable")["Personal"];
        foreach (int entry in edits.Keys.Select(k => cells[k].Cell.Entry).Where(e => e >= TowerSets).Distinct())
        {
            var row = rows[entry - TowerSets];
            string name = cells[entry + ":MonsNo"].Cell.EntryName;
            bool Kept(string field) => !edits.ContainsKey(entry + ":" + field);
            if (row["MonsNo"].Int is var species && species != cells[entry + ":MonsNo"].Cell.Value)
            {
                // The new species cannot keep the form, the gender nor the ability of the old one.
                if (Kept("FormNo")) row["FormNo"].Int = 0;
                if (Kept("Tokusei")) row["Tokusei"].Int = personal[species][AbilityFields[0]].Int;
                row["Sex"].Int = 3;
            }
            if (TowerMoves.All(m => row[m].Int == 0))
                throw new ArgumentException(name + ": necesita al menos un movimiento.");
            if (edits.Keys.Any(k => k.StartsWith(entry + ":Effort", StringComparison.Ordinal)) && TalentFields.Sum(f => row["Effort" + f].Int) > MostEffortAll)
                throw new ArgumentException($"{name}: los EV suman más de {MostEffortAll}.");
        }
    }
}
