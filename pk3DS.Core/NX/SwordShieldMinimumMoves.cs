#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.NX;

/// <summary>
/// «Mínimo de ataques» and «mínimo de ataques de su tipo», as in the 3DS trainer randomizer: attacks the Pokémon already learnt come first, and
/// any other usable one of a power that fits its level only when it has none left. Status moves give way before attacks.
/// </summary>
public static class SwordShieldMinimumMoves
{
    /// <param name="current">The four moves; zeros are empty.</param>
    /// <param name="learned">Moves it may know at its level.</param>
    /// <param name="others">Any usable move.</param>
    /// <param name="power">Power of an attack, or 0 for a status move.</param>
    /// <param name="fits">Accepted by the other rules.</param>
    public static int[] Apply(IReadOnlyList<int> current,IReadOnlyCollection<int> learned,IReadOnlyCollection<int> others,int level,int attacks,int stab,
        Func<int,int> power,Func<int,bool> own,Func<int,bool> fits,Func<string,int,int> pick)
    {
        var moves=current.Take(4).ToArray();
        bool Attack(int m)=>m>0&&power(m)>0;
        bool Own(int m)=>Attack(m)&&own(m);
        Fill(Own,Math.Min(stab,4),"stab");
        Fill(Attack,Math.Min(attacks,4),"attack");
        return moves;

        void Fill(Func<int,bool> wanted,int count,string key)
        {
            for(int n=moves.Count(wanted);n<count;n++)
            {
                int[] known=learned.Where(m=>wanted(m)&&fits(m)&&!moves.Contains(m)).Distinct().Order().ToArray();
                int limit=Math.Max(60,40+level);
                if(known.Length==0)known=others.Where(m=>wanted(m)&&fits(m)&&power(m)<=limit&&!moves.Contains(m)).Distinct().Order().ToArray();
                if(known.Length==0)return;
                int chosen=known[pick(key+"/"+n,known.Length)];
                // An empty slot, then a status move, then the weakest attack that does not count for this minimum.
                int at=Enumerable.Range(0,4).Where(i=>!wanted(moves[i])).OrderBy(i=>moves[i]==0?0:Attack(moves[i])?2:1).ThenBy(i=>power(moves[i])).First();
                moves[at]=chosen;
            }
        }
    }
}
