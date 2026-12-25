#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.BDSP;

// Pokémon, moves, machines and items.
public sealed partial class BdspRandomizer
{
    private static readonly string[] Stats = ["basic_hp", "basic_atk", "basic_def", "basic_agi", "basic_spatk", "basic_spdef"], AbilityFields = ["tokusei1", "tokusei2", "tokusei3"];
    private const int Shedinja = 292, WonderGuard = 25;
    // Abilities that only make sense on their own species: Castform, Cherrim and Arceus.
    private static readonly HashSet<int> BoundAbilities = [59, 121, 122], Trapping = [23, 42, 71], Negative = [54, 100, 112, 129], BoundSpecies = [351, 421, 493];
    private const int Machines = 92; // TM01–TM92; 93–100 are the old hidden machines, which the story needs.

    private int Family(int species, Dictionary<int, int> parent)
    {
        while (parent.TryGetValue(species, out int p) && p != species)
            species = p;
        return species;
    }

    private void PersonalData()
    {
        var parent = new Dictionary<int, int>();
        for (int s = 1; s <= LastSpecies; s++)
            foreach (var e in EvolutionsOf(s))
                parent.TryAdd(e.Species, s);
        int[] order = [.. Enumerable.Range(1, LastSpecies).OrderBy(s => { int depth = 0; for (int x = s; parent.TryGetValue(x, out int p); x = p) depth++; return depth; }).ThenBy(s => s)];
        // Forms that are only another look have the data of their species, before and after.
        var forms = Enumerable.Range(LastSpecies + 1, _personal.Count - LastSpecies - 1).Select(i => (Row: _personal[i], Base: _personal[_personal[i]["monsno"].Int])).ToArray();
        string[] all = [.. Stats, .. AbilityFields, "type1", "type2"];
        var twins = forms.Select(f => all.Where(n => f.Row[n].Int == f.Base[n].Int).ToHashSet()).ToArray();

        if (_o.ShuffleStats)
        {
            var r = Draw("stats");
            var orders = new Dictionary<int, int[]>();
            foreach (int s in order.Where(s => s != Shedinja))
            {
                int root = Family(s, parent);
                if (!orders.TryGetValue(root, out int[]? turn))
                {
                    turn = [0, 1, 2, 3, 4, 5];
                    r.Shuffle(turn);
                    orders[root] = turn;
                }
                int[] old = [.. Stats.Select(n => _personal[s][n].Int)];
                for (int i = 0; i < 6; i++)
                    _personal[s][Stats[i]].Int = old[turn[i]];
                Log("Estadísticas", _names.Species(s), string.Join("/", old), string.Join("/", Stats.Select(n => _personal[s][n].Int)));
            }
        }
        if (_o.Types)
        {
            var r = Draw("types");
            var was = Enumerable.Range(0, LastSpecies + 1).Select(s => s == 0 ? [] : TypesOf(s)).ToArray();
            foreach (int s in order.Where(s => s != 493))
            {
                int[] now;
                if (parent.TryGetValue(s, out int p))
                {
                    now = TypesOf(p);
                    if (was[s].Length != was[p].Length || !was[s].SequenceEqual(was[p]))
                        now = was[s].Length == 1 ? [now[0]] : [now[0], Other(now[0])];
                }
                else
                {
                    int first = r.Next(18);
                    now = was[s].Length == 1 ? [first] : [first, Other(first)];
                }
                int Other(int not) { int t; do t = r.Next(18); while (t == not); return t; }
                _personal[s]["type1"].Int = now[0];
                _personal[s]["type2"].Int = now[^1];
                Log("Tipos", _names.Species(s), string.Join("/", was[s].Select(_names.Type)), string.Join("/", now.Select(_names.Type)));
            }
            // The Grand Underground chooses who appears in a hideaway by type, from a copy of its own.
            foreach (var row in _t.Table(U, "UgPokemonData")["table"].Items.Where(x => x["monsno"].Int is > 0 and <= LastSpecies))
            {
                row["type1ID"].Int = _personal[row["monsno"].Int]["type1"].Int;
                row["type2ID"].Int = _personal[row["monsno"].Int]["type2"].Int;
            }
        }
        if (_o.Abilities)
        {
            var r = Draw("abilities");
            var pool = _personal.Items.SelectMany(x => AbilityFields.Select(n => x[n].Int)).Distinct().Where(a => a is > 0 and < 200 && !BoundAbilities.Contains(a)
                && !(_o.BanWonderGuard && a == WonderGuard) && !(_o.BanTrapAbilities && Trapping.Contains(a)) && !(_o.BanNegativeAbilities && Negative.Contains(a))).Order().ToList();
            foreach (int s in order.Where(s => s != Shedinja && !BoundSpecies.Contains(s)))
            {
                var row = _personal[s];
                int[] old = [.. AbilityFields.Select(n => row[n].Int)], now = new int[3];
                now[0] = r.Pick(pool);
                now[1] = old[1] == old[0] ? now[0] : Different(now[0]);
                now[2] = old[2] == old[0] ? now[0] : old[2] == old[1] ? now[1] : Different(now[0], now[1]);
                int Different(params int[] not) { int a; do a = r.Pick(pool); while (not.Contains(a)); return a; }
                for (int i = 0; i < 3; i++)
                    row[AbilityFields[i]].Int = now[i];
                Log("Habilidades", _names.Species(s), string.Join(" / ", old.Select(_names.Ability)), string.Join(" / ", now.Select(_names.Ability)));
            }
        }
        for (int i = 0; i < forms.Length; i++)
            foreach (string n in twins[i])
                forms[i].Row[n].Int = forms[i].Base[n].Int;

        if (_o.WildHeldItems)
        {
            var r = Draw("held");
            var pool = _personal.Items.SelectMany(x => new[] { x["item1"].Int, x["item2"].Int, x["item3"].Int }).Concat(GivenItems()).Where(i => Pocket(i) is 0 or 2 or 3 or 4 or 6).Distinct().Order().ToList();
            for (int s = 1; s <= LastSpecies; s++)
                foreach (string n in new[] { "item1", "item2", "item3" })
                    if (_personal[s][n].Int is > 0 and var old)
                    {
                        _personal[s][n].Int = r.Pick(pool);
                        Log("Objetos de los salvajes", _names.Species(s), _names.Item(old), _names.Item(_personal[s][n].Int));
                    }
        }
        foreach (var row in _personal.Items.Skip(1))
        {
            if (row["get_rate"].Int < _o.MinimumCatchRate)
                row["get_rate"].Int = _o.MinimumCatchRate;
            if (_o.FastHatching)
                row["egg_birth"].Int = 1;
        }
        if (_o.MinimumCatchRate > 0)
            Log("Datos de los Pokémon", "Todos", "Ratio de captura original", "Ratio de captura mínimo " + _o.MinimumCatchRate);
        if (_o.FastHatching)
            Log("Datos de los Pokémon", "Todos", "Eclosión original", "Eclosión rápida");
    }

    private void MoveData()
    {
        if (!_o.MovePower && !_o.MoveTypes)
            return;
        var r = Draw("moves");
        for (int m = 1; m < _moves.Count; m++)
        {
            int power = r.Next(8, 28) * 5, accuracy = r.Chance(60) ? 100 : r.Next(14, 19) * 5, pp = r.Next(1, 8) * 5, type = r.Next(18);
            var row = _moves[m];
            if (!_usable[m] || m == 165)
                continue;
            // Power 1 marks damage that is worked out in another way, and 101 accuracy a move that never misses.
            if (_o.MovePower && row["power"].Int > 1)
            {
                Log("Movimientos", _names.Move(m), $"{row["power"].Int} de potencia, {row["hitPer"].Int} %, {row["basePP"].Int} PP", $"{power} de potencia, {(row["hitPer"].Int > 100 ? row["hitPer"].Int : accuracy)} %, {pp} PP");
                row["power"].Int = power;
                if (row["hitPer"].Int is > 0 and <= 100)
                    row["hitPer"].Int = accuracy;
                row["basePP"].Int = pp;
            }
            if (_o.MoveTypes)
            {
                Log("Movimientos", _names.Move(m), _names.Type(row["type"].Int), _names.Type(type));
                row["type"].Int = type;
            }
        }
    }

    private void Evolve()
    {
        if (!_o.Evolutions && !_o.RemoveTradeEvolutions)
            return;
        var r = Draw("evolutions");
        var table = _t.Table(P, "EvolveTable")["Evolve"];
        int[] stones = [84, 81, 82, 83, 85, 80];
        for (int s = 1; s <= LastSpecies; s++)
        {
            int[] a = table[s]["ar"].Numbers();
            if (a.Length == 0)
                continue;
            var picked = new Dictionary<int, int>();
            for (int i = 0; i + 4 < a.Length; i += 5)
            {
                string before = $"{_names.Species(a[i + 2])}{(a[i] is 5 or 6 or 7 ? " por intercambio" : "")}";
                if (_o.RemoveTradeEvolutions && a[i] is 5 or 6 or 7 && _o.RemoveTradeEvolutions)
                {
                    if (a.Length == 5)
                        (a[i], a[i + 4], a[i + 1]) = (4, a[i] == 5 ? 37 : 40, 0);
                    else
                    {
                        // With another way to evolve, a stone that this species does not use yet.
                        var taken = Enumerable.Range(0, a.Length / 5).Where(k => a[k * 5] == 8).Select(k => a[k * 5 + 1]).ToHashSet();
                        (a[i], a[i + 1], a[i + 4]) = (8, stones.First(x => !taken.Contains(x)), 0);
                    }
                }
                if (_o.Evolutions)
                {
                    int target = a[i + 2];
                    if (!picked.TryGetValue(target, out int now))
                        // Always to a stronger species, so no chain can come back to itself.
                        picked[target] = now = Species(r, target, true, x => _bst[x] > _bst[s] && !Legendaries.Contains(x), picked.Values.ToHashSet()) is var n && _bst[n] > _bst[s] ? n : target;
                    a[i + 2] = now;
                    if (now != target)
                        a[i + 3] = 0;
                }
                Log("Evoluciones", _names.Species(s), before, _names.Species(a[i + 2]) + (a[i] == 4 && a[i + 4] > 0 ? " al nivel " + a[i + 4] : a[i] == 8 ? " con " + _names.Item(a[i + 1]) : ""));
            }
            table[s]["ar"].SetNumbers(a);
        }
        // The other forms of a species evolve like it when they did.
        var original = new BdspTables(_project).Table(P, "EvolveTable")["Evolve"];
        for (int i = LastSpecies + 1; i < table.Count; i++)
        {
            int[] own = original[i]["ar"].Numbers();
            int b = _personal[i]["monsno"].Int;
            if (own.Length == 0 || own.Length != original[b]["ar"].Count)
                continue;
            int[] now = table[b]["ar"].Numbers();
            for (int k = 0; k + 4 < own.Length; k += 5)
                if (now[k + 2] == own[k + 2])
                    now[k + 3] = own[k + 3];
            table[i]["ar"].SetNumbers(now);
        }
        _evolved = null;
    }

    // ---- moves of each species -------------------------------------------------------------------------------------------------
    private List<int>? _usableMoves;
    private List<int> UsableMoves => _usableMoves ??= [.. Enumerable.Range(1, _moves.Count - 1).Where(m => _usable[m])];
    private bool Damaging(int m) => _moves[m]["damageType"].Int != 0 && _moves[m]["power"].Int > 1;

    private int RandomMove(BdspRandom r, int[] types, HashSet<int> used, bool damaging)
    {
        bool own = r.Chance(_o.StabPercent);
        var pool = UsableMoves.Where(m => !used.Contains(m) && (!damaging || Damaging(m)) && (!own || types.Contains(_moves[m]["type"].Int))).ToList();
        if (pool.Count == 0)
            pool = UsableMoves.Where(m => !used.Contains(m)).ToList();
        int move = r.Pick(pool);
        used.Add(move);
        return move;
    }

    private void LevelUpMoves()
    {
        if (!_o.LevelUp)
            return;
        var r = Draw("levelup");
        var table = _t.Table(P, "WazaOboeTable")["WazaOboe"];
        for (int s = 1; s < table.Count; s++)
        {
            int[] a = table[s]["ar"].Numbers(), types = TypesOf(s);
            var used = new HashSet<int>();
            var moved = new Dictionary<int, int>();
            for (int i = 0; i + 1 < a.Length; i += 2)
            {
                // A move listed twice stays the same move, and every Pokémon can attack from the start.
                if (!moved.TryGetValue(a[i + 1], out int now))
                    moved[a[i + 1]] = now = RandomMove(r, types, used, i == 0 || r.Chance(55));
                a[i + 1] = now;
            }
            table[s]["ar"].SetNumbers(a);
            if (s <= LastSpecies)
                Log("Movimientos por nivel", _names.Species(s), "—", string.Join(", ", Enumerable.Range(0, a.Length / 2).Select(i => $"{a[i * 2]} {_names.Move(a[i * 2 + 1])}")));
        }
    }

    private void EggMoveLists()
    {
        if (!_o.EggMoves)
            return;
        var r = Draw("egg");
        foreach (var row in _t.Table(P, "TamagoWazaTable")["Data"].Items.Where(x => x["wazaNo"].Count > 0 && x["no"].Int is > 0 and <= LastSpecies))
        {
            var used = new HashSet<int>();
            row["wazaNo"].SetNumbers(row["wazaNo"].Numbers().Select(_ => RandomMove(r, TypesOf(row["no"].Int), used, false)).ToArray());
            Log("Movimientos huevo", _names.Species(row["no"].Int), "—", string.Join(", ", row["wazaNo"].Numbers().Select(_names.Move)));
        }
    }

    private UnityValue[] MachineRows() => [.. _t.Table(P, "ItemTable")["WazaMachine"].Items.Where(w => w["machineNo"].Int is >= 1 and <= 100)];

    private void MachineMoves()
    {
        if (!_o.Machines)
            return;
        var r = Draw("machines");
        var rows = MachineRows();
        var used = rows.Where(w => w["machineNo"].Int > Machines).Select(w => w["wazaNo"].Int).ToHashSet();
        var now = new Dictionary<int, int>();
        foreach (var w in rows.Where(w => w["machineNo"].Int <= Machines))
        {
            var pool = UsableMoves.Where(m => !used.Contains(m)).ToList();
            int move = r.Pick(pool), old = w["wazaNo"].Int;
            used.Add(move);
            w["wazaNo"].Int = move;
            now[w["itemNo"].Int] = move;
            Log("MT", $"MT{w["machineNo"].Int:00}", _names.Move(old), _names.Move(move));
        }
        // The description of a machine is that of its move, in every language of the game.
        foreach (string language in BdspProject.Languages)
        {
            string file = "Message/" + language;
            var items = _t.Table(file, language + "_ss_iteminfo")["labelDataArray"];
            var moves = _t.Table(file, language + "_ss_wazainfo")["labelDataArray"].Items.ToDictionary(l => l["labelName"].Text);
            foreach (var l in items.Items)
                if (int.TryParse(l["labelName"].Text.Split('_')[^1], out int id) && now.TryGetValue(id, out int move) && moves.TryGetValue($"WAZAINFO_{move:000}", out var info))
                    l["wordDataArray"].CopyItems(info["wordDataArray"]);
        }
    }

    private void MachineCompatibility()
    {
        if (_o.Compatibility == BdspCompatibility.Keep)
            return;
        var r = Draw("compatibility");
        var move = MachineRows().ToDictionary(w => w["machineNo"].Int, w => w["wazaNo"].Int);
        for (int s = 1; s < _personal.Count; s++)
        {
            int[] types = TypesOf(s);
            uint[] bits = new uint[4];
            for (int n = 1; n <= 100; n++)
            {
                bool learns = _o.Compatibility switch
                {
                    BdspCompatibility.Full => true,
                    BdspCompatibility.ByType => r.Chance(types.Contains(_moves[move[n]]["type"].Int) ? 90 : _moves[move[n]]["type"].Int == 0 ? 50 : 25),
                    _ => r.Chance(50),
                };
                if (learns)
                    bits[(n - 1) / 32] |= 1u << ((n - 1) % 32);
            }
            for (int k = 0; k < 4; k++)
                _personal[s]["machine" + (k + 1)].SetBits(bits[k]);
        }
        Log("MT", "Compatibilidad", "Original", _o.Compatibility switch { BdspCompatibility.Full => "Todos aprenden todas", BdspCompatibility.ByType => "Aleatoria según el tipo", _ => "Aleatoria" });
    }

    // ---- items --------------------------------------------------------------------------------------------------------------------
    private const int Tms = 5, KeyItems = 8, RareCandy = 50;
    private UnityValue ItemRows => _t.Table(P, "ItemTable")["Item"];
    private int Pocket(int item) => item > 0 && item < ItemRows.Count ? ItemRows[item]["fld_pocket"].Int : -1;
    private List<int>? _given;

    /// <summary>What the game itself lays on the ground, hides or sells: every one of them exists and works in it.</summary>
    private List<int> GivenItems()
    {
        if (_given is not null)
            return _given;
        var original = new BdspTables(_project);
        var list = new BdspScript(original.Table(E, "fld_item")).Items().Concat(new BdspScript(original.Table(E, "hide_item")).Items()).Select(i => i.Item);
        var shop = original.Table(M, "ShopTable");
        list = list.Concat(shop["FS"].Items.Concat(shop["FixedShop"].Items).Concat(shop["BPShop"].Items).Select(i => i["ItemNo"].Int));
        return _given = [.. list.Distinct().Where(i => Pocket(i) is not (KeyItems or 9 or -1)).Order()];
    }

    private void Items()
    {
        if (_o.FieldItems == BdspItems.Keep)
            return;
        var r = Draw("items");
        var ground = new BdspScript(_t.Table(E, "fld_item")).Items().Select(i => (i.Item, i.Set, "En el suelo"));
        var hidden = new BdspScript(_t.Table(E, "hide_item")).Items().Select(i => (i.Item, i.Set, "Ocultos"));
        var spots = ground.Concat(hidden).Where(x => Pocket(x.Item) is not (KeyItems or 9 or -1)).ToArray();
        // A place that holds a machine keeps holding one, so all of them can still be found.
        foreach (var group in spots.GroupBy(x => Pocket(x.Item) == Tms))
        {
            var places = group.ToArray();
            var pool = GivenItems().Where(i => (Pocket(i) == Tms) == group.Key).ToList();
            List<int> now = _o.FieldItems == BdspItems.Shuffle || group.Key ? [.. places.Select(x => x.Item)] : [.. places.Select(_ => r.Pick(pool))];
            r.Shuffle(now);
            for (int i = 0; i < places.Length; i++)
            {
                places[i].Set(now[i]);
                Log("Objetos", places[i].Item3, _names.Item(places[i].Item), _names.Item(now[i]));
            }
        }
    }

    private void ShopItems()
    {
        var shop = _t.Table(M, "ShopTable");
        if (_o.Shops)
        {
            var r = Draw("shops");
            var pool = GivenItems().Where(i => ItemRows[i]["price"].Int > 0 && Pocket(i) != Tms).ToList();
            var tms = MachineRows().Where(w => w["machineNo"].Int <= Machines).Select(w => w["itemNo"].Int).ToList();
            // The counter of every Poké Mart keeps its Balls and medicine; the special counters change.
            var counters = shop["FixedShop"].Items.GroupBy(x => "Tienda especial " + x["ShopID"].Int).Concat(shop["FS"].Items.Where(x => x["ZoneID"].Int >= 0).GroupBy(x => "Mostrador de " + _names.Zone(x["ZoneID"].Int)));
            foreach (var counter in counters)
            {
                var used = new HashSet<int>();
                foreach (var row in counter)
                {
                    int old = row["ItemNo"].Int;
                    var from = (Pocket(old) == Tms ? tms : pool).Where(i => !used.Contains(i)).ToList();
                    int now = r.Pick(from);
                    used.Add(now);
                    row["ItemNo"].Int = now;
                    Log("Tiendas", counter.Key, _names.Item(old), _names.Item(now));
                }
            }
        }
        if (_o.CheapRareCandy)
        {
            ItemRows[RareCandy]["price"].Int = 10;
            var row = shop["FS"][0].Clone();
            row["ItemNo"].Int = RareCandy;
            row["BadgeNum"].Int = 0;
            row["ZoneID"].Int = -1;
            shop["FS"].Items.Add(row);
            Log("Tiendas", "Todos los Centros Pokémon", "Sin Caramelos Raros", "Caramelo Raro por 10");
        }
    }
}
