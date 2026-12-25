using System.IO;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

internal enum KingShieldState { Original, MinusOne, Unknown }

/// <summary>
/// King's Shield lowers the attacker's Attack by one stage instead of two: the balance template has always offered it; this shows its state and
/// installs it alone, as a template of one row, so the history and the profiles keep it like any other template.
/// </summary>
internal static class KingShieldEffect
{
    internal const int Move=588;
    private static readonly byte[] Gen7Original=Convert.FromHexString("0120A0E3FE00A0E30420C4E51100C4E5260081E31020C4E5"),
        Gen7Patched=Convert.FromHexString("0120A0E3FF00A0E30420C4E51100C4E5260081E31020C4E5");
    internal static bool Supported(GameProjectSession project)=>project.Generation==6||project.GameConfiguration.USUM;
    internal static KingShieldState Inspect(GameProjectSession project)
    {
        string path=Path.Combine(project.GameConfiguration.RomFS,project.Generation==6?"DllBattle.cro":"Battle.cro");
        if(!Supported(project)||!File.Exists(path))return KingShieldState.Unknown;
        byte[] cro=File.ReadAllBytes(path);
        var (original,patched)=project.Generation==6?(Gen6KingShieldSignature.Original,Gen6KingShieldSignature.Patched):(Gen7Original,Gen7Patched);
        return (Count(cro,original),Count(cro,patched)) switch{(1,0)=>KingShieldState.Original,(0,1)=>KingShieldState.MinusOne,_=>KingShieldState.Unknown};
    }
    private static int Count(byte[] data,byte[] pattern)
    {
        int found=0;
        for(int at=0;data.AsSpan(at).IndexOf(pattern) is var next and >=0;at+=next+1)found++;
        return found;
    }
    internal static void Install(GameMoveService moves)
    {
        string folder=Path.Combine(Path.GetTempPath(),"escudo-real-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        try
        {
            string csv=Path.Combine(folder,"escudo-real.csv");File.WriteAllText(csv,"Move,KingShieldAttackMinusOne\n"+Move+",true\n");
            moves.ApplyMovePreview(moves.PreviewMoves(BatchAction.MoveBalance,new BatchSettings{TemplatePath=csv,MoveDescriptions=false},[Move]));
        }
        finally{Directory.Delete(folder,true);}
    }
}
