using System;
using System.Collections.Generic;
using System.Linq;
using pk3DS.Core.Structures;
using pk3DS.Core.Structures.PersonalInfo;

namespace pk3DS.Core.Randomizers;

public class MoveRandomizer : IRandomizer
{
    //private readonly GameConfig Config;
    //private readonly int MaxMoveID;
    private readonly Move[] MoveData;
    private readonly PersonalInfo[] SpeciesStat;

    private readonly GenericRandomizer RandMove;

    public MoveRandomizer(GameConfig config)
    {
        //Config = config;
        var MaxMoveID = config.Info.MaxMoveID;
        MoveData = config.Moves;
        SpeciesStat = config.Personal.Table;
        // An enlarged project draws up to its last move and never one without data; the original pool stays as it was.
        emptyMoves = config.Limits.EmptyMoves;
        RandMove = new GenericRandomizer(Enumerable.Range(1, config.Limits.Expanded ? MaxMoveID : MaxMoveID - 1).Where(m => !emptyMoves.Contains(m)).ToArray());
        maxMoveID = MaxMoveID;
    }

    private readonly int maxMoveID;
    private readonly IReadOnlySet<int> emptyMoves;

    public void Execute()
    {
    }

    public bool rDMG = true;
    public int rDMGCount = 2;
    public bool rSTAB = true;
    public int rSTABCount = 2;
    public decimal rSTABPercent = 100;
    public IList<int> BannedMoves = [];

    public static readonly int[] FixedDamageMoves = [49, 82];

    /// <summary>
    /// Optional restriction of the random draws (Progressive Move Power): when set, every drawn move must pass it.
    /// Null (default) keeps the original algorithm and its exact sequence of random numbers.
    /// </summary>
    public Func<int, bool> CandidateFilter { get; set; }

    private int loopctr;

    public int[] GetRandomLearnset(int index, int movecount) => GetRandomLearnset(SpeciesStat[index].Types, movecount);

    /// <summary>
    /// Random level-up learnset. The minimum of attacking moves is adapted to the number of moves available (a one-move
    /// learnset needs one attack, not <see cref="rDMGCount"/>), and the result always honours <see cref="BannedMoves"/>:
    /// when the random attempts run out, a valid set is built from the allowed moves, or the conflict is reported with
    /// <see cref="InvalidOperationException"/> when none exists. Learnsets of two or more moves keep the previous draws.
    /// </summary>
    public int[] GetRandomLearnset(int[] Types, int movecount)
    {
        var oldSTABCount = rSTABCount;
        var oldDMGCount = rDMGCount;
        try
        {
            rSTABCount = (int)(rSTABPercent * movecount / 100);
            rDMGCount = Math.Min(rDMGCount, movecount);
            int[] moves = GetRandomMoveset(Types, movecount);
            return IsMovesetMeetingRequirements(moves, movecount) ? moves : BuildValidLearnset(Types, movecount);
        }
        finally
        {
            rSTABCount = oldSTABCount;
            rDMGCount = oldDMGCount;
        }
    }

    /// <summary>
    /// A valid set after the random attempts failed. Hard requirements: nothing banned, no repeats and the attacks the size
    /// allows. The configured STAB share (<see cref="rSTABCount"/>) is honoured as far as the allowed moves permit: it takes
    /// STAB attacks first, then other STAB moves; when fewer STAB moves are allowed than requested (or the attack minimum
    /// leaves no room), as many as fit are used and the rest are drawn freely, because STAB is a preference and never
    /// makes a set invalid. When no valid set exists at all, <see cref="InvalidOperationException"/> reports it.
    /// </summary>
    private int[] BuildValidLearnset(int[] types, int movecount)
    {
        var allowed = Enumerable.Range(1, Math.Min(maxMoveID, MoveData.Length) - 1).Where(m => !BannedMoves.Contains(m) && !emptyMoves.Contains(m)).ToList();
        int attacksNeeded = rDMG ? Math.Min(rDMGCount, movecount) : 0;
        if (allowed.Count < movecount || allowed.Count(m => MoveData[m].Category != 0) < attacksNeeded)
            throw new InvalidOperationException($"No existe ningún aprendizaje de {movecount} movimientos con {attacksNeeded} ataques que respete las exclusiones.");
        int stabLeft = rSTAB ? Math.Min(rSTABCount, movecount) : 0;
        bool IsStab(int m) => types.Contains(MoveData[m].Type);
        int Draw(List<int> pool)
        {
            int move = pool[(int)(Util.Random32() % (uint)pool.Count)];
            allowed.Remove(move);
            if (IsStab(move) && stabLeft > 0)
                stabLeft--;
            return move;
        }
        var result = new List<int>();
        for (int i = 0; i < attacksNeeded; i++)
        {
            var attacks = allowed.Where(m => MoveData[m].Category != 0).ToList();
            var stabAttacks = stabLeft > 0 ? attacks.Where(IsStab).ToList() : [];
            result.Add(Draw(stabAttacks.Count > 0 ? stabAttacks : attacks));
        }
        while (stabLeft > 0 && result.Count < movecount)
        {
            var stab = allowed.Where(IsStab).ToList();
            if (stab.Count == 0)
                break;
            result.Add(Draw(stab));
        }
        while (result.Count < movecount)
            result.Add(Draw(allowed));
        return result.ToArray();
    }

    public int[] GetRandomMoveset(int index, int movecount = 4) => GetRandomMoveset(SpeciesStat[index].Types, movecount);

    public int[] GetRandomMoveset(int[] Types, int movecount = 4)
    {
        loopctr = 0;
        const int maxLoop = 666;

        int[] moves;
        do { moves = GetRandomMoves(Types, movecount); }
        while (!IsMovesetMeetingRequirements(moves, movecount) && loopctr++ <= maxLoop);

        return moves;
    }

    private int[] GetRandomMoves(int[] Types, int movecount = 4)
    {
        int i = 0;
        int[] moves = new int[movecount];
        if (rSTAB)
        {
            for (; i < rSTABCount; i++)
                moves[i] = GetRandomSTABMove(Types);
        }

        if (CandidateFilter is null)
        {
            for (; i < moves.Length; i++) // remainder of moves
                moves[i] = RandMove.Next();
            return moves;
        }

        // Filtered (Progressive Move Power): the allowed attacks can be few at low levels, so the slots still needed to
        // reach the minimum of damaging moves are drawn among them instead of waiting for the whole moveset to qualify.
        for (; i < moves.Length; i++)
        {
            int damaging = moves.Take(i).Count(move => MoveData[move].Category != 0);
            bool needAttack = rDMG && moves.Length - i <= rDMGCount - damaging;
            moves[i] = needAttack ? NextFiltered(move => MoveData[move].Category != 0) : NextFiltered(_ => true);
        }
        return moves;
    }

    private int GetRandomSTABMove(int[] types)
    {
        if (CandidateFilter is not null)
            return NextFiltered(move => types.Contains(MoveData[move].Type));
        int move;
        do { move = RandMove.Next(); }
        while (!types.Contains(MoveData[move].Type));
        return move;
    }

    /// <summary>Draws until a move passes <see cref="CandidateFilter"/> and <paramref name="wanted"/>, with a bound so a
    /// table that rejects everything cannot loop forever (the moveset then fails its requirements and is retried).</summary>
    private int NextFiltered(Func<int, bool> wanted)
    {
        int move = RandMove.Next();
        for (int tries = 0; tries < 4096 && !(wanted(move) && CandidateFilter(move)); tries++)
            move = RandMove.Next();
        return move;
    }

    private bool IsMovesetMeetingRequirements(int[] moves, int count)
    {
        if (rDMG && rDMGCount > moves.Count(move => MoveData[move].Category != 0))
            return false;

        if (moves.Any(BannedMoves.Contains))
            return false;

        if (CandidateFilter is not null && !moves.All(CandidateFilter))
            return false;

        return moves.Distinct().Count() == count;
    }

    public void ReorderMovesPower(IList<int> moves)
    {
        var data = moves.Select((Move, Index) => new { Index, Move, Data = MoveData[Move] });
        var powered = data.Where(z => z.Data.Power > 1).ToList();
        var indexes = powered.ConvertAll(z => z.Index);
        var order = powered.OrderBy(z => z.Data.Power * Math.Max(1, (z.Data.HitMin + z.Data.HitMax) / 2m)).ToList();

        for (var i = 0; i < order.Count; i++)
            moves[indexes[i]] = order[i].Move;
    }

    private static readonly int[] firstMoves =
    [
        1,   // Pound
        40,  // Poison Sting
        52,  // Ember
        55,  // Water Gun
        64,  // Peck
        71,  // Absorb
        84,  // Thunder Shock
        98,  // Quick Attack
        122, // Lick
        141, // Leech Life

    ];

    private static GenericRandomizer first = new((int[])firstMoves.Clone());

    /// <summary>Starts an isolated replay from the canonical pool without drawing RNG.
    /// Ordinary editors keep their existing sequence unless explicitly reset.</summary>
    public static void ResetFirstMoveSequence() => first = new((int[])firstMoves.Clone());

    /// <summary>The first-move pool kept between calls: a scope of the new scheme starts it from the canonical pool.</summary>
    internal static readonly RngStaticState FirstMoveSequenceState = new("MoveRandomizer.FirstMoveSequence", () => first,
        mode => first = mode == RngStaticMode.Reset ? new((int[])firstMoves.Clone()) : first.Clone(), state => first = (GenericRandomizer)state);

    public static int GetRandomFirstMoveAny()
    {
        first.Reset();
        return first.Next();
    }

    public int GetRandomFirstMove(int index) => GetRandomFirstMove(SpeciesStat[index].Types);

    public int GetRandomFirstMove(int[] types)
    {
        first.Reset();
        int ctr = 0;
        int move;
        do
        {
            move = first.Next();
            if (++ctr == firstMoves.Length)
                return move;
        } while (!types.Contains(MoveData[move].Type));
        return move;
    }

    public bool SanitizeMovesetForBannedMoves(int[] moves, int index)
    {
        bool updated = false;
        for (int m = 0; m < moves.Length; m++)
        {
            if (!BannedMoves.Contains(moves[m]))
                continue;
            updated = true;
            moves[m] = GetRandomFirstMove(index);
        }

        return updated;
    }
}
