#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace pk3DS.Core.Randomizers;

/// <summary>What a whole team has to meet, as in the DS randomizer.</summary>
public sealed record TrainerTeamOptions(bool NoRepeats = false, bool DiverseTypes = false, bool LocalSpecies = false, bool RivalStarter = false)
{
    public bool Active => NoRepeats || DiverseTypes || LocalSpecies || RivalStarter;
}

/// <summary>
/// The rules of a team while its species are drawn. When no species meets everything, the variety of types gives way first, then the
/// local species, and last the repetitions; the filters of the draw itself (sources, strength, type of the team) never do.
/// </summary>
public sealed class TrainerTeamRules
{
    private const int Tries = 60;
    // Original teams that carry the starter the player did not take: trainer, slot, starter (grass, fire, water) and stage. Read from the original games.
    private static readonly Dictionary<string, string> Rivals = new(StringComparer.OrdinalIgnoreCase)
    {
        ["XY"] = "130:2:1:1 131:2:2:1 132:2:0:1 137:0:2:0 138:0:0:0 139:0:1:0 184:2:1:1 185:2:2:1 186:2:0:1 321:2:2:2 322:2:0:2 323:2:1:2 329:2:1:1 330:2:2:1 331:2:0:1 332:2:1:2 333:2:2:2 334:2:0:2 335:3:1:2 336:3:2:2 337:3:0:2 338:3:1:2 339:3:2:2 340:3:0:2 341:4:1:2 342:4:2:2 343:4:0:2 435:1:1:1 436:1:2:1 437:1:0:1 519:5:1:2 520:5:2:2 521:5:0:2 575:2:1:1 576:2:2:1 577:2:0:1 578:2:1:1 579:2:2:1 580:2:0:1 581:2:1:1 582:2:2:1 583:2:0:1 584:2:1:2 585:2:2:2 586:2:0:2 587:3:1:2 588:3:2:2 589:3:0:2 590:3:1:2 591:3:2:2 592:3:0:2 593:4:1:2 594:4:2:2 595:4:0:2 596:1:1:1 597:1:2:1 598:1:0:1 599:5:1:2 600:5:2:2 601:5:0:2 604:2:1:2 605:2:2:2 606:2:0:2 607:2:1:2 608:2:2:2 609:2:0:2",
        ["ORAS"] = "1:0:0:0 2:0:1:0 3:0:2:0 4:0:0:0 5:0:1:0 6:0:2:0 289:2:0:1 290:2:1:1 291:2:2:1 292:2:0:1 293:2:1:1 294:2:2:1 295:2:0:1 296:2:1:1 297:2:2:1 298:2:0:1 299:2:1:1 300:2:2:1 527:3:0:2 528:3:1:2 529:3:2:2 530:3:0:2 531:3:1:2 532:3:2:2 674:2:0:1 675:2:1:1 676:2:2:1 677:2:0:1 678:2:1:1 679:2:2:1 699:4:0:2 700:4:1:2 701:4:2:2 906:4:0:2 907:4:1:2 908:4:2:2",
        ["SM"] = "6:0:2:0 7:0:0:0 8:0:1:0 9:1:2:0 10:1:0:0 11:1:1:0 12:1:2:0 13:1:0:0 14:1:1:0 76:1:2:1 77:1:0:1 78:1:1:1 82:0:2:1 83:0:0:1 84:0:1:1 129:5:1:2 217:2:2:1 218:2:0:1 219:2:1:1 220:2:2:2 221:2:0:2 222:2:1:2 356:4:2:2 357:4:0:2 358:4:1:2 413:5:2:2 414:5:0:2 438:2:2:1 439:2:0:1 440:2:1:1 447:2:2:2 448:2:0:2 449:2:1:2 450:2:2:2 451:2:0:2 452:2:1:2 477:5:1:2 478:5:2:2 479:5:0:2 482:3:2:2 483:3:0:2 484:3:1:2",
        ["USUM"] = "9:1:2:0 10:1:0:0 11:1:1:0 12:0:2:0 13:0:0:0 14:0:1:0 76:0:2:1 77:0:0:1 78:0:1:1 82:0:2:1 83:0:0:1 84:0:1:1 217:0:2:1 218:0:0:1 219:0:1:1 220:4:2:2 221:4:0:2 222:4:1:2 356:5:2:2 357:5:0:2 358:5:1:2 438:3:2:1 439:3:0:1 440:3:1:1 447:4:2:2 448:4:0:2 449:4:1:2 450:4:2:2 451:4:0:2 452:4:1:2 477:5:1:2 478:5:2:2 479:5:0:2 485:0:1:0 486:0:2:0 487:0:0:0 491:0:2:0 492:0:0:0 493:0:1:0 494:5:2:2 495:5:0:2 496:5:1:2",
        ["SWSH"] = "4:1:2:0 5:1:0:0 6:1:1:0 7:2:2:0 8:2:0:0 9:2:1:0 121:2:2:1 122:2:0:1 123:2:1:1 124:3:2:1 125:3:0:1 126:3:1:1 127:4:2:2 128:4:0:2 129:4:1:2 130:4:2:2 131:4:0:2 132:4:1:2 149:4:1:2 153:4:2:2 154:4:0:2 155:4:1:2 156:2:2:1 157:2:0:1 158:2:1:1 189:4:2:2 190:4:0:2 191:2:2:0 192:2:0:0 193:2:1:0 197:2:2:0 198:2:0:0 199:2:1:0 202:4:2:2 203:4:0:2 204:4:1:2 214:5:2:2 215:5:0:2 216:5:1:2 225:2:2:2 226:2:0:2 227:2:1:2 228:0:2:2 229:0:0:2 230:0:1:2 234:4:2:2 235:4:2:2 236:4:0:2 237:4:0:2 238:4:1:2 239:4:1:2 249:3:1:2 250:3:2:2 251:3:0:2 252:2:2:2 253:2:2:2 254:2:0:2 255:2:0:2 256:2:1:2 257:2:1:2 312:2:2:2 313:2:0:2 314:2:1:2 351:2:2:2 352:2:2:2 353:2:0:2 354:2:0:2 355:2:1:2 356:2:1:2 378:3:1:2 379:3:2:2 380:3:0:2 381:2:2:2 382:2:2:2 383:2:0:2 384:2:0:2 385:2:1:2 386:2:1:2",
    };

    private readonly TrainerTeamOptions _options;
    private readonly Func<int, (int, int)> _types;
    private readonly IReadOnlySet<int> _local;
    private readonly Dictionary<int, (int Slot, int Starter, int Stage)> _rivals = [];
    private readonly int[][] _starters;
    private readonly HashSet<int> _team = [];
    private readonly Func<int, int> _pick;

    /// <param name="types">Types of a species.</param>
    /// <param name="local">Species in the wild; only read with <see cref="TrainerTeamOptions.LocalSpecies"/>.</param>
    /// <param name="starters">Grass, fire and water starters the project gives now; only read with <see cref="TrainerTeamOptions.RivalStarter"/>.</param>
    public TrainerTeamRules(TrainerTeamOptions options, string game, Func<int, (int, int)> types, IReadOnlySet<int> local, IReadOnlyList<int> starters, IEnumerable<(int Source, int Target)> evolutions, Func<int, int> pick)
    {
        (_options, _types, _pick) = (options, types, pick);
        var next = evolutions.Where(e => e.Source != e.Target).Distinct().GroupBy(e => e.Source).ToDictionary(g => g.Key, g => g.Select(e => e.Target).Order().ToArray());
        _local = options.LocalSpecies ? Families(local, next) : local;
        _starters = [];
        if (!options.RivalStarter)
            return;
        if (starters.Count != 3)
            throw new ArgumentException("El juego no tiene tres iniciales reconocibles.");
        foreach (string row in Rivals[game].Split(' '))
        {
            int[] p = [.. row.Split(':').Select(v => int.Parse(v, CultureInfo.InvariantCulture))];
            _rivals[p[0]] = (p[1], p[2], p[3]);
        }
        // One line for the whole game: the rival's starter does not change branch between battles.
        _starters = [.. starters.Select(s =>
        {
            var line = new List<int> { s };
            while (line.Count < 4 && next.TryGetValue(line[^1], out var into) && into.Where(t => !line.Contains(t)).ToArray() is { Length: > 0 } free)
                line.Add(free[pick(free.Length)]);
            return line.ToArray();
        })];
    }

    /// <summary>A wild species brings its whole family: what it evolves into and what it comes from.</summary>
    public static IReadOnlySet<int> Families(IEnumerable<int> species, IReadOnlyDictionary<int, int[]> next)
    {
        var all = species.Where(s => s > 0).ToHashSet();
        for (int before = -1; before != all.Count;)
        {
            before = all.Count;
            foreach (var (from, into) in next)
                if (all.Contains(from))
                    all.UnionWith(into);
                else if (into.Any(all.Contains))
                    all.Add(from);
        }
        return all;
    }

    public void Start(int trainer)
    {
        _team.Clear();
        // Nobody else in the team takes the rival's own Pokémon.
        if (_rivals.TryGetValue(trainer, out var rival))
            _team.UnionWith(_starters[rival.Starter]);
    }

    /// <summary>The starter of a rival at this slot, or null. <paramref name="final"/>: fully evolved. <paramref name="mega"/>: slot of a guaranteed Mega, or -1; the starter goes just before it.</summary>
    public int? Starter(int trainer, int slot, int count, bool final, int mega = -1)
    {
        if (!_rivals.TryGetValue(trainer, out var rival))
            return null;
        int own = Math.Min(rival.Slot, count - 1);
        if (slot != (own == mega && own > 0 ? own - 1 : own))
            return null;
        var line = _starters[rival.Starter];
        return line[final ? line.Length - 1 : Math.Min(rival.Stage, line.Length - 1)];
    }

    public bool Repeats(int species) => _options.NoRepeats && _team.Contains(species);
    public void Add(int species) => _team.Add(species);

    /// <summary>The species already drawn, or another one that meets the rules, and adds it to the team.</summary>
    /// <param name="type">Type of the whole team, or -1.</param>
    /// <param name="redraw">Another draw with the same filters.</param>
    /// <param name="allowed">Species of the chosen sources, when no draw is local.</param>
    /// <param name="strength">Base stat total, to stay close to the one drawn first.</param>
    public int Fit(int species, int type, Func<int> redraw, Func<IReadOnlyList<int>> allowed, Func<int, int> strength)
    {
        int chosen = Choose(species, type, redraw, allowed, strength);
        _team.Add(chosen);
        return chosen;
    }

    private int Choose(int species, int type, Func<int> redraw, Func<IReadOnlyList<int>> allowed, Func<int, int> strength)
    {
        bool New(int s) => !_options.NoRepeats || !_team.Contains(s);
        bool Local(int s) => !_options.LocalSpecies || _local.Contains(s);
        bool Themed(int s) => type < 0 || _types(s).Item1 == type || _types(s).Item2 == type;
        // A team of one type can only differ in the other one.
        bool Diverse(int s) => !_options.DiverseTypes || type >= 0 || !_team.Any(t => Shares(t, s));
        bool Every(int s) => New(s) && Local(s) && Diverse(s);
        if (Every(species))
            return species;
        var drawn = new List<int> { species };
        for (int i = 0; i < Tries; i++)
        {
            int other = redraw();
            if (Every(other))
                return other;
            drawn.Add(other);
        }
        if (_options.LocalSpecies)
        {
            // Few species in the wild have this strength: the closest five.
            int wanted = strength(species);
            foreach (var rule in new Func<int, bool>[] { s => New(s) && Diverse(s), New })
                if (allowed().Where(s => Local(s) && Themed(s) && rule(s)).OrderBy(s => Math.Abs(strength(s) - wanted)).ThenBy(s => s).Take(5).ToArray() is { Length: > 0 } close)
                    return close[_pick(close.Length)];
        }
        return drawn.Where(New).Append(species).First();
    }

    private bool Shares(int a, int b)
    {
        var (x, y) = (_types(a), _types(b));
        return x.Item1 == y.Item1 || x.Item1 == y.Item2 || x.Item2 == y.Item1 || x.Item2 == y.Item2;
    }
}
