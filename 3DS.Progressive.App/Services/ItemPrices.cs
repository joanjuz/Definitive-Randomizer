using System.IO;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Structures;

namespace ThreeDS.Progressive.Services;

/// <summary>Buying prices of the project. A shop would give away an item without one, Master Ball included.</summary>
internal static class ItemPrices
{
    internal static Func<int,bool> Buyable(GameConfig config)
    {
        var records=new GARC.MemGARC(File.ReadAllBytes(Path.Combine(config.RomFS,config.GetGARCFileName("item")))).Files;
        return id=>id>0&&id<records.Length&&records[id].Length>=2&&BitConverter.ToUInt16(records[id],0)!=0;
    }
    /// <summary>The pool without free items; the whole pool when none has a price.</summary>
    internal static int[] OnlyBuyable(GameConfig config,IEnumerable<int> pool)
    {
        int[] all=pool.ToArray();var buyable=Buyable(config);int[] priced=all.Where(buyable).ToArray();
        return priced.Length>0?priced:all;
    }
}
