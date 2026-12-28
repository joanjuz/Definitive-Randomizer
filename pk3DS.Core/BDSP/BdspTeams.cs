#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using pk3DS.Core.NDS;

namespace pk3DS.Core.BDSP;

// Double battles against one trainer, and trainers with several teams. The tables say who has them, in two columns that are 0 in every trainer of the
// game and that nothing in it reads; the code that goes with them (see BdspOwnCode) looks there.
public sealed partial class BdspData
{
    /// <summary>The first bit marks a double battle; the others count the extra teams, which are rows after the last one of the game.</summary>
    private const string Marks = "HpRecoverFlag", FirstExtra = "GiftItem";
    public const int MostTeams = 4;

    private static int TrainerCount(UnityValue table) => Math.Min(table["TrainerData"].Count, table["TrainerPoke"].Count);
    private static bool IsDouble(UnityValue data) => (data[Marks].Int & 1) != 0;
    /// <summary>The number of extra teams, or 0 when the two columns say something that these rows cannot be (another mod).</summary>
    private static int Extra(UnityValue table, int trainer)
    {
        var data = table["TrainerData"][trainer];
        int first = data[FirstExtra].Int, count = data[Marks].Int >> 1;
        return count is > 0 and < MostTeams && first >= table["TrainerData"].Count && first + count <= table["TrainerPoke"].Count ? count : 0;
    }

    /// <summary>Every team by its row: whose it is, and its number.</summary>
    private static IEnumerable<(int Id, int Owner, int Number)> TeamRows(UnityValue table)
    {
        int count = TrainerCount(table);
        for (int id = 1; id < count; id++)
            yield return (id, id, 1);
        var extras = new List<(int, int, int)>();
        for (int id = 1; id < count; id++)
            for (int n = 0, last = Extra(table, id); n < last; n++)
                extras.Add((table["TrainerData"][id][FirstExtra].Int + n, id, n + 2));
        foreach (var row in extras.OrderBy(r => r.Item1))
            yield return row;
    }

    /// <summary>What the program needs to know about these marks.</summary>
    public bool HasDoubles => Marked(IsDouble);
    public bool HasSeveralTeams => Marked(d => d[Marks].Int > 1);
    private bool Marked(Func<UnityValue, bool> which) => _t.Peek(M, "TrainerTable") is var table && Enumerable.Range(1, TrainerCount(table) - 1).Any(i => which(table["TrainerData"][i]));

    /// <summary>These trainers with this many teams each: the new ones start as the first one, and the ones left over go away.</summary>
    /// <remarks>The rows of all the extra teams are always in the order of their trainers, so the same choices give the same numbers.</remarks>
    private (BdspData Next, IReadOnlyList<Gen5Change> Changes) WithTeams(IReadOnlyDictionary<int, int> wanted)
    {
        var changes = new List<Gen5Change>();
        var now = _t.Peek(M, "TrainerTable");
        int count = TrainerCount(now);
        if (wanted.FirstOrDefault(w => w.Key < 1 || w.Key >= count || w.Value is < 1 or > MostTeams) is { Key: not 0 } bad)
            throw new ArgumentException($"El entrenador {bad.Key} no puede tener {bad.Value} equipos: el máximo es {MostTeams}.");
        if (wanted.All(w => Extra(now, w.Key) + 1 == w.Value))
            return (this, changes);
        if (now["TrainerPoke"].Count != now["TrainerData"].Count + Enumerable.Range(1, count - 1).Sum(id => Extra(now, id)))
            throw new InvalidOperationException("La tabla de equipos tiene filas que no son de ningún entrenador; no se pueden añadir más.");
        var names = Trainers().ToDictionary(t => t.Id);
        var next = With(t =>
        {
            var table = t.Table(M, "TrainerTable");
            var (data, teams) = (table["TrainerData"], table["TrainerPoke"]);
            var rows = new List<UnityValue>();
            for (int id = 1; id < count; id++)
            {
                int had = Extra(now, id), will = wanted.TryGetValue(id, out int w) ? w - 1 : had, from = now["TrainerData"][id][FirstExtra].Int;
                data[id][FirstExtra].Int = will > 0 ? data.Count + rows.Count : 0;
                data[id][Marks].Int = will << 1 | data[id][Marks].Int & 1;
                for (int n = 0; n < will; n++)
                    rows.Add(n < had ? teams[from + n] : teams[id].Clone());
                if (will != had)
                    changes.Add(new Gen5Change($"Entrenador {id} · {names[id].Label}", "Equipos distintos", had + 1, will + 1));
            }
            teams.Items.RemoveRange(data.Count, teams.Count - data.Count);
            foreach (var row in rows)
            {
                row["ID"].Int = teams.Count;
                teams.Items.Add(row);
            }
        });
        return (next, changes);
    }

    /// <summary>The scope of an operation with the other teams of its trainers.</summary>
    private IReadOnlySet<int>? AllTeams(IReadOnlySet<int>? scope) => scope is null ? null : Trainers().Where(t => scope.Contains(t.Id) || scope.Contains(t.Owner)).Select(t => t.Id).ToHashSet();

    /// <summary>Gym leaders, Elite Four, Champion, rivals and the heads of Team Galactic; not who fights at the player's side.</summary>
    private bool HasVariants(Gen5Trainer trainer) => trainer.Owner == trainer.Id && trainer.Team.Count > 0 && NdsTrainerTools.Kind(trainer.ClassName, trainer.Name) != "Normal"
        && !_t.Peek(M, "TrainerTable")["TrainerData"][trainer.Id]["NameLabel"].Text.Contains("_TR_HERO", StringComparison.Ordinal);

    /// <summary>A double battle needs two Pokémon in each of the teams.</summary>
    private static void CheckDoubles(UnityValue table, IEnumerable<int> trainers)
    {
        foreach (int id in trainers.Where(id => IsDouble(table["TrainerData"][id])))
            for (int n = -1; n < Extra(table, id); n++)
                if (table["TrainerPoke"][n < 0 ? id : table["TrainerData"][id][FirstExtra].Int + n]["P2MonsNo"].Int == 0)
                    throw new ArgumentException($"El combate con el entrenador {id} es doble: cada uno de sus equipos necesita al menos dos Pokémon.");
    }
}
