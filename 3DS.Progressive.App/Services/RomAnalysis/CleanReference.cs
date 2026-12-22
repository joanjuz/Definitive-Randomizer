using System.IO;
using System.Security.Cryptography;

namespace ThreeDS.Progressive.Services.RomAnalysis;

internal enum CleanState
{
    /// <summary>Every table the analysis reads is the original one.</summary>
    Clean,
    /// <summary>A known game with at least one table changed.</summary>
    Modified,
    /// <summary>A game without reference fingerprints, or one that could not be identified.</summary>
    Unknown,
}

/// <summary>Whether an extraction is the clean game. <see cref="Changed"/>: the tables that are not the original ones.</summary>
internal sealed record CleanCheck(CleanState State,string? Game,string GameName,IReadOnlyList<string> Changed)
{
    internal bool IsClean=>State==CleanState.Clean;
}

/// <summary>
/// The clean reference of the ROM analysis: fingerprints (SHA-256) of the original tables of Pokémon X and Y, never their content. It only
/// reads. «Clean» speaks of the tables the analysis compares, not of maps, models or texts.
/// </summary>
internal static class CleanReference
{
    internal static readonly IReadOnlyDictionary<string,string> Names=new Dictionary<string,string>{["X"]="Pokémon X",["Y"]="Pokémon Y"};
    private static readonly Dictionary<string,string> SharedXy=new(StringComparer.OrdinalIgnoreCase)
    {
            ["RomFS/a/0/3/1"]="07D25781BD19BA0AAD3C625C07B21A9E91848C4041147557479B27361D78FC77",
            ["RomFS/a/0/3/8"]="695F08FD2543AACF715816E4A05D2A818938CFB304158C97CBC7121D44005B22",
            ["RomFS/a/0/4/0"]="3F4E4987C05D0CF3F0FB669890A246825A8B99F32B4F7AF2247CAC56C043C385",
            ["RomFS/a/2/1/2"]="2C47E7AEA1FC9D434FB96F282E478D265D9C34C4CA0481EAE3E4F6E3229FABE4",
            ["RomFS/a/2/1/3"]="797A9B94FF6846B61527C386537006125E94D59E929D319725E1A03C5CF6961C",
            ["RomFS/a/2/1/4"]="DB997CCF93EF5520DAC813AF0DEF23BE77FB373D83A211DE80F2E298C59D60B0",
            ["RomFS/a/2/1/5"]="53644204C89209A40D61B6048258A998490AE02C976F8AAFE37114073F1E74C2",
            ["RomFS/a/2/1/6"]="DF948B8F5C4B3298EE9E14839F4049D2BF8D68FECC8231F522FCDDC2C067F671",
            ["RomFS/a/2/1/8"]="D1BFCBC0FB6505210164F329843F29D435CC5ABA9B8E4C77DE68DD3095BF8933",
            ["RomFS/a/2/2/0"]="59F9A844495D55176E57CDFA1C7CF4E317CECB4A0FC6479A2578C1B9087D352E",
            ["RomFS/DllBattle.cro"]="9C07A3342DFBA4ADFC3569271D65FE9FAD88F1E271D5BA650179377E60D0A5A1",
            ["RomFS/DllPoke3Select.cro"]="567CDF091D3E3F4D33686A1EDA03CD86F2901136F6873B0386B9F2DD6EF61CF6",
    };
    private static readonly Dictionary<string,Dictionary<string,string>> Own=new()
    {
        ["X"]=new(StringComparer.OrdinalIgnoreCase)
        {
            ["ExeFS/code.bin"]="0F6D3E1D66CBCD55D46FA453DB4B6AA489E03C3537C6B24026F2A53AF142797A",
            ["RomFS/a/0/1/2"]="DC0B7A0DD2764480EAEBD4C1C057D1FA8E268CCDF8953945713BB091925190D2",
            ["RomFS/DllField.cro"]="ED043EB6C5D4057D64CEEFDA99B59B0978412B982427551F6C99BF6084BE6489",
        },
        ["Y"]=new(StringComparer.OrdinalIgnoreCase)
        {
            ["ExeFS/code.bin"]="62554AC3D494F6A333D92B156AD239017114ECF95367A97DB57E251456692FE7",
            ["RomFS/a/0/1/2"]="46ADD58DB41926FF75A3EFD4DEED0646C5CD5572360E92C4A58A47300DA04BC6",
            ["RomFS/DllField.cro"]="F4D77DD5FE18888A51513E13864F84AF0FDA2D0A3420334CD0E886BC9F080BD3",
        },
    };
    /// <summary>Modules that only differ between X and Y: they tell the title when the extraction has no NCCH header.</summary>
    private static readonly Dictionary<string,Dictionary<string,string>> Markers=new()
    {
        ["X"]=new()
        {
            ["RomFS/DllTitle.cro"]="EB40E7B26A2AFE238A1F60CEF44E6737E445ED2B888C2E971C5E2D731E846DF8",
            ["RomFS/DllUSGymFairy.cro"]="12C9709C963FF21585A1313DCD4AA617DCD7086256C40405A550FBDBED1F513C",
            ["RomFS/DllUSBigFourFire.cro"]="0F3B02004D3BE3B52E32E144266AA16A8F49305A0CEE7785E5C97D3F2C27FF86",
        },
        ["Y"]=new()
        {
            ["RomFS/DllTitle.cro"]="958D353BE92462B4B03013A93F4BAEFA885033178FBC85C99D68F2B288FA1D92",
            ["RomFS/DllUSGymFairy.cro"]="BC300CB23932EB260ABC1EBA279E4521F62DE99FFD9FFD8B5F857ED223ED1733",
            ["RomFS/DllUSBigFourFire.cro"]="97198355662E130D56F947CC6CC960084D79F5926D0BE4CD39785DA2B74B84FC",
        },
    };
    internal static IEnumerable<string> Tables(string game)=>SharedXy.Keys.Concat(Own[game].Keys);

    /// <summary>The title of an extraction: its NCCH header, or the modules only one of the two games has. Null when neither says it.</summary>
    internal static string? GameOf(GameProjectSession session)
    {
        if(!session.GameConfiguration.XY)return null;
        switch(OfficialCatalog.TitleIdOf(session)){case 0x0004000000055D00UL:return "X";case 0x0004000000055E00UL:return "Y";}
        string[] fits=Markers.Where(g=>g.Value.All(m=>Hash(Physical(session,m.Key))==m.Value)).Select(g=>g.Key).ToArray();
        return fits.Length==1?fits[0]:null;
    }
    internal static CleanCheck Check(GameProjectSession session,CancellationToken token=default)
    {
        string? game=GameOf(session);
        if(game is null)return new(CleanState.Unknown,null,session.GameName,[]);
        var changed=new List<string>();
        foreach(var (relative,sha) in SharedXy.Concat(Own[game]))
        {
            token.ThrowIfCancellationRequested();
            if(Hash(Physical(session,relative))!=sha)changed.Add(relative);
        }
        return new(changed.Count==0?CleanState.Clean:CleanState.Modified,game,Names[game],changed);
    }
    /// <summary>The file of a reference path in an extraction, whatever its folders and code.bin are called.</summary>
    internal static string Physical(GameProjectSession session,string relative)
    {
        if(relative.StartsWith("RomFS/",StringComparison.Ordinal))return Path.Combine(session.GameConfiguration.RomFS,relative[6..].Replace('/',Path.DirectorySeparatorChar));
        return HistoryCapture.Code(session.GameConfiguration).Select(c=>c.Path).FirstOrDefault()??Path.Combine(session.GameConfiguration.ExeFS,"code.bin");
    }
    private static string? Hash(string path)
    {
        if(!File.Exists(path))return null;
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1024*1024,FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
