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
/// The clean reference of the ROM analysis: fingerprints (SHA-256) of the original tables of X, Y, Omega Ruby and Alpha Sapphire, never their content. It only
/// reads. «Clean» speaks of the tables the analysis compares, not of maps, models or texts.
/// </summary>
internal static class CleanReference
{
    internal static readonly IReadOnlyDictionary<string,string> Names=new Dictionary<string,string>{["X"]="Pokémon X",["Y"]="Pokémon Y",["OR"]="Pokémon Rubí Omega",["AS"]="Pokémon Zafiro Alfa"};
    /// <summary>The families the analysis covers, with their titles. A profile names both titles of the family: a project only says its family.</summary>
    private static readonly IReadOnlyDictionary<string,(string[] Games,string Text)> Families=new Dictionary<string,(string[],string)>
        {["XY"]=(["X","Y"],"Pokémon X o Y"),["ORAS"]=(["OR","AS"],"Pokémon Rubí Omega o Zafiro Alfa")};
    /// <summary>The family of a project the analysis covers; null for any other game.</summary>
    internal static string? FamilyOf(GameProjectSession session)=>session.GameConfiguration.XY?"XY":session.GameConfiguration.ORAS?"ORAS":null;
    internal static string[] GamesOf(string family)=>Families[family].Games;
    internal static string TextOf(string family)=>Families[family].Text;
    internal static string FamilyOfGame(string game)=>Families.Single(f=>f.Value.Games.Contains(game)).Key;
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
    private static readonly Dictionary<string,string> SharedOras=new(StringComparer.OrdinalIgnoreCase)
    {
            ["RomFS/a/0/2/9"]="3B9A5A975C4D17571222719A17DB66774557696401FEE315E57049A258582200",
            ["RomFS/a/0/3/6"]="424FC3FA67221FC5987879DCBF7D41B6DEB030B6970E2E7B8FBBE885C7BA4C28",
            ["RomFS/a/0/3/8"]="9C257BAB9E4FBC1194ECC18B099D92E42B753295A0A5DC73B2B520D50AFAB04B",
            ["RomFS/a/1/8/9"]="426AAEB0D3FD228ACFAF103C496BFDD8FE9C97E58DAACDB3C8D8DD573DC446CF",
            ["RomFS/a/1/9/0"]="07E1E025593C51BDB5E2BFE6E3EEBFDBD86D9B258DB3A9B9D37B23A32C67F8A4",
            ["RomFS/a/1/9/1"]="9DCC994CDBBCAEAF0F1DD511000942E8C93111ADB4C146905D7144F95523E256",
            ["RomFS/a/1/9/2"]="5CACE3222CF7C7371651EB6B21DA39EDDD8F4ED65A806EA2BA8457ABC203D0CD",
            ["RomFS/a/1/9/3"]="06D4B06ABB6405ED371A5E6E7D50314ECB1D89A3016BB8D9820BBC1DB251BADC",
            ["RomFS/a/1/9/5"]="24160782E12E3DA8F9F4572A2D3C1DDF9AF5821DEBA9D834B43846ADE8F9313A",
            ["RomFS/a/1/9/7"]="07CAB3D36AFBC0498E7290C2C5CAD3D3EF20BD9EA0E806FBE951760B01340F37",
    };
    private static Dictionary<string,string> Shared(string game)=>FamilyOfGame(game)=="ORAS"?SharedOras:SharedXy;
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
        ["OR"]=new(StringComparer.OrdinalIgnoreCase)
        {
            ["ExeFS/code.bin"]="D587C98AC5C4DEDACF9BE4BAF2D6B7D10169E6A63F8BC35B132002CC27BC1A37",
            ["RomFS/a/0/1/3"]="6FE152DFFBA1DA2F6E8898906D535FFCE0BB0AF85693CFD89CAE3220E9B7255B",
            ["RomFS/DllField.cro"]="23248AB0D170C2CC2B20D2BD4E7A70AEB4F57485B69B7B3D1B542958546C1455",
            ["RomFS/DllBattle.cro"]="330170F6B71D9DF5CAD1245A30B95F9C0A9804811057960AAB3EA62BFB638375",
            ["RomFS/DllPoke3Select.cro"]="98112F9C3A147BFDB8A44705D427B574306CB94F88F8EB356FC992C0A057D6AE",
        },
        ["AS"]=new(StringComparer.OrdinalIgnoreCase)
        {
            ["ExeFS/code.bin"]="B7F9CE60361F3709ED0CE879658AFE10A712F7DB060640FA72BBA826301B7C16",
            ["RomFS/a/0/1/3"]="7A5284C52D37CEF1BDF2957B778F27DE36B454797D2E4805F2D79A9DB0DB72DC",
            ["RomFS/DllField.cro"]="9EF39F553DFBA33056F12F23051B8DA1F667A5BA80C6F8F2AF7A76DB004BD925",
            ["RomFS/DllBattle.cro"]="0C6E2889079C1DB64977784585F6549764F0FAF686F59FC7692BDBC259F62BF7",
            ["RomFS/DllPoke3Select.cro"]="3E32BD9EABA44DE96F06246EA9900C2FF7E8211AE55487D26B59BAD98A94A3CB",
        },
    };
    /// <summary>Modules that only differ between the two titles of a family: they tell the title when the extraction has no NCCH header.</summary>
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
        ["OR"]=new()
        {
            ["RomFS/DllTitle.cro"]="DD063646CB1B30219DC9E4DA33A1E56BD2140F4F0793B10F08C0BEE779574B78",
            ["RomFS/DllUSGymFire.cro"]="EBB4A8145F6C56AA632D303EF18000CF97FE5A2D14971F7D4D503A68AC2EBAE5",
            ["RomFS/DllUSShrine.cro"]="0B0A3CA36D31ECE83C3EC977246A49E8556C5D1CA468EAC3F720C6F72D0484AE",
        },
        ["AS"]=new()
        {
            ["RomFS/DllTitle.cro"]="DA000D1BB5017C1938BEFADEF0DE05090E548C4451007F3BE8A11D2A6136F0B3",
            ["RomFS/DllUSGymFire.cro"]="583F1587E0A16A61AC49BA0E78E9CBC013202730EA0B14AA6DD23216BB3F26B8",
            ["RomFS/DllUSShrine.cro"]="7A7B08913B884791DC2CFFB7D64CD7D2991DC72ACDCA1FBDAE4A86CA396900DF",
        },
    };
    internal static IEnumerable<string> Tables(string game)=>Shared(game).Keys.Concat(Own[game].Keys);

    /// <summary>The title of an extraction: its NCCH header, or the modules only one of the two games has. Null when neither says it.</summary>
    internal static string? GameOf(GameProjectSession session)
    {
        if(FamilyOf(session) is not {} family)return null;
        switch(OfficialCatalog.TitleIdOf(session)){case 0x0004000000055D00UL:return "X";case 0x0004000000055E00UL:return "Y";
            case 0x000400000011C400UL:return "OR";case 0x000400000011C500UL:return "AS";}
        string[] fits=Markers.Where(g=>GamesOf(family).Contains(g.Key)&&g.Value.All(m=>Hash(Physical(session,m.Key))==m.Value)).Select(g=>g.Key).ToArray();
        return fits.Length==1?fits[0]:null;
    }
    internal static CleanCheck Check(GameProjectSession session,CancellationToken token=default)
    {
        string? game=GameOf(session);
        if(game is null)return new(CleanState.Unknown,null,session.GameName,[]);
        var changed=new List<string>();
        foreach(var (relative,sha) in Shared(game).Concat(Own[game]))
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
