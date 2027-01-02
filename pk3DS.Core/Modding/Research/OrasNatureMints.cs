// SPDX-License-Identifier: GPL-3.0-only
#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace pk3DS.Core.Modding.Research;

/// <summary>
/// What the nature mints need of Omega Ruby and Alpha Sapphire: their DllBag.cro, the native functions the routine calls and the places of the
/// tables. The routine is the one of X/Y assembled for their Bag (native/3ds/xy-nature-mints/generate.py); each game is checked on its own.
/// </summary>
public static class OrasNatureMints
{
    /// <summary>First text bank of the items (name with branch, name, plural, short name, description), message bank and nature bank.</summary>
    public const int FirstItemBank=113,MessageBank=164,MessageId=185,NatureBank=51,ItemCount=776;
    private const int CodeLength=0x530000;
    private static readonly byte[][] HookOriginals=RareCandyMultiUsePatch.Hooks.Select(h=>h.Original).ToArray();

    public static Gen6MintNativeProfile Profile(ulong title)=>title switch
    {
        Gen6NatureMintPatch.OmegaRuby=>new("OR-nature-mints-v1",title,"D587C98AC5C4DEDACF9BE4BAF2D6B7D10169E6A63F8BC35B132002CC27BC1A37","F17EAC4435400AFFC4A3587F9B8C39C34A2D39DD34A02972C5B510EC4083719F"),
        Gen6NatureMintPatch.AlphaSapphire=>new("AS-nature-mints-v1",title,"B7F9CE60361F3709ED0CE879658AFE10A712F7DB060640FA72BBA826301B7C16","D7F95DA927C3C439E017E70FB0E6D9608386575B8EDA6CE4CAFB62E0EC803F7B"),
        _=>throw new InvalidDataException("Title ID ajeno a Rubí Omega y Zafiro Alfa."),
    };

    /// <summary>Whether this DllBag.cro carries the mints of the title, intact; «Caramelos Raros personalizados» may be installed too.</summary>
    public static bool Installed(byte[] bag,ulong title)=>
        Gen6NatureMintPatch.IsOras(title)&&Gen6NatureMintPatch.Inspect(bag,Profile(title)).State==Gen6MintNativeState.Installed;

    /// <summary>The Bag without the hooks of «Caramelos Raros personalizados», whose own patch judges them; the same array when it has none.</summary>
    internal static byte[] WithoutCandy(byte[] bag)
    {
        byte[]? copy=null;
        for(int i=0;i<HookOriginals.Length;i++)
        {
            var (offset,_,_,target)=RareCandyMultiUsePatch.Hooks[i];
            if(offset+12>bag.Length||!bag.AsSpan(offset,12).SequenceEqual(RareCandyMultiUsePatch.Trampoline(target)))continue;
            copy??=(byte[])bag.Clone();HookOriginals[i].CopyTo(copy,offset);
        }
        if(copy is null)return bag;
        return CroSegmentExpander.TryUpdateHashes(copy,out _)?copy:bag;
    }

    /// <summary>Every native instruction and table the routine reaches. Data the editors change is outside these ranges.</summary>
    public static void RequireNative(byte[] code,ulong title)
    {
        if(code.Length!=CodeLength)throw new InvalidDataException($"code.bin no está descomprimido o no es la revisión conocida ({code.Length} bytes; se esperan {CodeLength}).");
        foreach(var range in title==Gen6NatureMintPatch.AlphaSapphire?AlphaSapphireRanges:OmegaRubyRanges)
            if(Convert.ToHexString(SHA256.HashData(code.AsSpan(range.Offset,range.Length)))!=range.Sha256)
                throw new InvalidDataException($"Una rutina del juego que necesitan las mentas está modificada: {range.Name} (0x{range.Offset:X}).");
    }

    // Generated with native/3ds/nature-mints/native_dependencies.py (walk). Hashes only; no game code.
    private static readonly UsumMintNativeDependencies.Range[] OmegaRubyRanges=
        [
            new(0x17830,0x18,"rutina nativa de datos o estadisticas","64A052C8F577F2B6810B6BC488BB14E745F1066195DC14F498AEA8E82245B0C4"),
            new(0x183E4,0xE4,"rutina nativa de datos o estadisticas","FBE6F335301FABCA104E61372C9DF141BB2D520E0B0447942C2201FE54B5C446"),
            new(0x18D08,0x11C,"rutina nativa de datos o estadisticas","33D5D597332C4BFA3EF6D8ECD140A61C4D0B3A832B0909518D53D1573C183E39"),
            new(0x23738,0x10,"rutina nativa de datos o estadisticas","BC5FB7D81F07F76D1286B2A4E88CE682E439864D6504E810E64BF48C7E10F51A"),
            new(0x23D48,0x18,"rutina nativa de datos o estadisticas","429C407642C36BDF169D167BF3EFC7A0EB4CF5052A08A97FC56ECBCFDB96F1B8"),
            new(0x23D6C,0x8,"rutina nativa de datos o estadisticas","A424F8B938AA4919842C18CF173C854C6412BACC5BF48FF0ABBB7164E69EC507"),
            new(0x241A0,0x18,"rutina nativa de datos o estadisticas","B90002E1CF9E0ADB0BC8AE79791EE51B08F00F0E24D01847B7BFDA8DC227C5D8"),
            new(0x24FB0,0x68,"rutina nativa de datos o estadisticas","D63B394D05F8BE6A45BA4C99E4AB604B6C8E1EFF2F622165E34EF6BE342AA3AB"),
            new(0x2865C,0x6C,"rutina nativa de datos o estadisticas","AB1E303AE0461519BEAE3EA409396A871F339651BA74ACAB28C440CDA0B6B28C"),
            new(0x2874C,0x258,"rutina nativa de datos o estadisticas","D5D29F69AF0B1FD661C1D7EDA782FC680EAEA7BFC8B9AF4BED964B9A93DC57A4"),
            new(0x28C24,0x58,"rutina nativa de datos o estadisticas","17C3D809F2A2FD7F57686BDB88CA6552D750DD757E5A068D9B5B68C2BAAACDD2"),
            new(0x28CBC,0x4C,"rutina nativa de datos o estadisticas","D74BACE9AFDF121E791A869A43E13FBF45A04DCB6DC0569C707DAFB8011EDDB6"),
            new(0x2B9A0,0x16C,"rutina nativa de datos o estadisticas","C193174C5C534ECB4BEEC9B47C0D24D008B5900631A818051717CD8596839E8A"),
            new(0x2BB5C,0x50,"rutina nativa de datos o estadisticas","02519DB189786283AD5BB8111A33012B163F7B4B2B4761A8266281F0188F81B6"),
            new(0x32260,0x2C,"rutina nativa de datos o estadisticas","65938F90DAEFFFFCA8BA762E0EE7B28BCD21957DA2B553266ADC19698955F1C7"),
            new(0x3264C,0xA0,"rutina nativa de datos o estadisticas","B52A8DFF21E92F55C9894EE307AA0C3614438650AC6439E768B7CC628AC77AB9"),
            new(0x326F4,0x138,"rutina nativa de datos o estadisticas","50DA4D732366ABF55EF2E3BB8C3C76810FF882E8E3F8DCE91EDCB65557BD3404"),
            new(0x32A78,0x54,"rutina nativa de datos o estadisticas","207140589F82DECDC407918346970AC69307B7109795F1B6AFB926C13068534D"),
            new(0x32CCC,0x30,"rutina nativa de datos o estadisticas","A9994FECAA88024D0020ECB0130CC38A636E458702C98EE20CFA4E60029A82C7"),
            new(0x44D28,0x74,"rutina nativa de datos o estadisticas","D4E075DE5405E2393514369688BF643D3D2064F5386B321B2B9F0EE3D511E0FE"),
            new(0x45AE4,0x60,"rutina nativa de datos o estadisticas","7ED3F54E23B5C684A33E14551A5CB1CA0F71DDDEFC46E6F993D87934B77419BC"),
            new(0x45D10,0x34,"rutina nativa de datos o estadisticas","0CCE187AB3DE305A3DD01930C3A5D062446B19D792A422F7071B8704A3183304"),
            new(0x4EB08,0x14,"rutina nativa de datos o estadisticas","8EF90BEE9098EFE7D9A1C3B51FB0365E1069BCCCB2E58AD4175E05CCF71203C1"),
            new(0x4EB30,0x18,"rutina nativa de datos o estadisticas","2FA495212BA6E2F7DCB112DD3BA50AE6B6F7EA041EA7FC067464850A76B75CD0"),
            new(0x4F54C,0x27C,"ataque / defensa / ataque especial","CA2AA0CB6890C3FA60E40FE60F0E5F6F85A90A588B1BA87B94A2964D56A0290B"),
            new(0x4F904,0x1A8,"velocidad / defensa especial","6997CD54DF9CD430F8D12C51A3975CE694AA17E94B2B9277C2B47FFD8F895C75"),
            new(0x4FC8C,0x190,"rutina nativa de datos o estadisticas","A528A0B40FD1D9E8B223DC9ED71C27CFE5F70DD551A7AAC573B089E1AEA28D7E"),
            new(0x52F08,0x20C,"rutina nativa de datos o estadisticas","2CD1B4D8BB7B330026708F341C2FC281EB4CA64C3FCEE4D8D2738AECBECE5564"),
            new(0x53228,0x2C,"rutina nativa de datos o estadisticas","4B61C0B54CFD549E24493C34C0C920BBFDBE2DCB35345AC35686592128256C9C"),
            new(0x532A8,0x30,"rutina nativa de datos o estadisticas","6E3A97F3D72024F7A75FA0565371722D03C4B53474944F9F20FED28BEAF71C14"),
            new(0x532E0,0x2C,"rutina nativa de datos o estadisticas","BA856D4D951DBD081B431BB31BDFF37BF59BF0CEB62BDC81A88B532F318834F0"),
            new(0x5EB4C,0x18,"rutina nativa de datos o estadisticas","2B576587B934F3BA1B286C44C3651A521CEF57F67E2704092168C6560EC44501"),
            new(0x5EBCC,0x74,"rutina nativa de datos o estadisticas","A725845AFD3CF597EDE05BC75AD6F1FD280096CA09EAE262CD77F15CF5343B57"),
            new(0x5FFE8,0x90,"rutina nativa de datos o estadisticas","BDE0DDDA09F2B1FD1EB14DF7B443723429D54DF5096DBB51785936B85F7BD381"),
            new(0x600B0,0xC8,"rutina nativa de datos o estadisticas","94FDF694E8F4091A0F588E813E97B953244616B93986BA9B01FAE262D7A6209D"),
            new(0x602B8,0x38,"rutina nativa de datos o estadisticas","4D9F6D14D41BD39257D7A2469CE1CF79681899EFDC145D3A55E3837CBC2425E6"),
            new(0x60380,0x20,"rutina nativa de datos o estadisticas","2B62DE3BBE6574AFCC37DE259970DBCF6DCA8AD2AE732547C27E62143EB2396A"),
            new(0x68844,0x114,"rutina nativa de datos o estadisticas","5EA177F48459C50C666DC77F9EADFA40251C450DF547A542C09CF0DD023B3EA2"),
            new(0x68AAC,0x64,"rutina nativa de datos o estadisticas","D39A9F416C5265850C04FE5EF976905DD20299DCA7163723D7765C85621D93FE"),
            new(0x68E50,0xF0,"callback del gestor nativo / cerrar acceso","D47EFBBD4EF4599A09E9445CDB6620CDB5A1872C58CDD4256C0F843463EFF5A1"),
            new(0x690A8,0xA4,"rutina nativa de datos o estadisticas","02712B8B3E14CA94AA3285AB33A546D1426A05CBD034D0E64FCAB5A2EE65E4CB"),
            new(0x6B758,0x37C,"rutina nativa de datos o estadisticas","19E5FF23A2496CA4AC3605DB924C329E8722CE58934DDE609B16046D8AE69A13"),
            new(0x6BC74,0x10C,"bloque A","BF53FAE17A565F4543AA45A9438E957E84533B36AC59C86F3DFDDF7FD3208A3C"),
            new(0x75DA8,0x7C,"rutina nativa de datos o estadisticas","CA91A8593FE833489A3D6AC8D87E63D15DEFA7EAAAA91AE752F7A87A785490B5"),
            new(0x75ED4,0xDC,"rutina nativa de datos o estadisticas","241EA7F88FB29FA25801BDE9E1FD4F7C6472B21914D1E99296285F17D1491803"),
            new(0x76D80,0x74,"rutina nativa de datos o estadisticas","74AF67EC88322B55AD58BA9922892292DD53491200DE6BE45FBA7B7F4519E7D1"),
            new(0x76ECC,0x30,"rutina nativa de datos o estadisticas","CDF433823BCD4C7038B376ECF33D00DC5CA4517BBB7AAEB25B1BC0D33EFD4F52"),
            new(0x76F7C,0x4C,"rutina nativa de datos o estadisticas","9436D3B405453A2386D3552023077A0D94E4903CCF764B7642C8EBA6923A78C7"),
            new(0x7768C,0x4,"rutina nativa de datos o estadisticas","379BEC29DCCD0A93C94826144D7EF6E42FAB64EF195A3B8313A16926F66F388F"),
            new(0x7D184,0x28,"rutina nativa de datos o estadisticas","00FF7933F01446D33B7DF73482D88766A02FB73441AC011EAD27AD4625FEF76B"),
            new(0x1FF8C0,0x9C,"rutina nativa de datos o estadisticas","6167A49A02EFD41A6F30D7CB0FC85963473E0777CB81D3BD650AEACBEFAE3104"),
            new(0x200788,0xF0,"rutina nativa de datos o estadisticas","A22872E52F8D6E53DC3BB05329122571214B2906193536C141E4F49BCBB949A7"),
            new(0x200970,0x10,"rutina nativa de datos o estadisticas","E756F061D926674CA0C086A9A97CCEC2A12E76BAE8ADFCB55F37AA52A5B59812"),
            new(0x200B28,0x88,"rutina nativa de datos o estadisticas","6EA7BC1F791E0FC1F2A1AFF27078E4C387ECCCD80D743C693946ED3B81F59ABE"),
            new(0x201FC0,0x50,"rutina nativa de datos o estadisticas","F94B95FD29AFC57216E809EF0D41CA24B296F6894230FDC6DE8A517C257A4F12"),
            new(0x3D17F0,0x14,"rutina nativa de datos o estadisticas","51EB80211763A51123DC8BB28EFAB72A8E910423B7387D0EA9B7F75F241A3FAC"),
            new(0x3D23F4,0x34,"rutina nativa de datos o estadisticas","E0F1687974260BA5BF63BEFF1E44326402D7B30E8FC400FC8014CC4C3BDF7399"),
            new(0x3D2510,0x14,"naturaleza","FF3F0449376A67DE737216599655FD733DF0D1DB6AB5F1F9B9AFBA97A307EFC8"),
            new(0x3D2E28,0x54,"dato de estado (huevo)","BF382A7DB74900E75704F2B11FFD0A74DBB00AAEB0D6216B0BA9B2D8E629DD4B"),
            new(0x4B3B20,0x80,"permutacion de bloques PK6","AFDB30A0DE49F908736E3F145EC1A4B755C3D6E4BEA6D2E1EB1CE7A5C687DCD9"),
        ];
    private static readonly UsumMintNativeDependencies.Range[] AlphaSapphireRanges=
        [
            new(0x17830,0x18,"rutina nativa de datos o estadisticas","64A052C8F577F2B6810B6BC488BB14E745F1066195DC14F498AEA8E82245B0C4"),
            new(0x183E4,0xE4,"rutina nativa de datos o estadisticas","FBE6F335301FABCA104E61372C9DF141BB2D520E0B0447942C2201FE54B5C446"),
            new(0x18D08,0x11C,"rutina nativa de datos o estadisticas","33D5D597332C4BFA3EF6D8ECD140A61C4D0B3A832B0909518D53D1573C183E39"),
            new(0x23738,0x10,"rutina nativa de datos o estadisticas","BC5FB7D81F07F76D1286B2A4E88CE682E439864D6504E810E64BF48C7E10F51A"),
            new(0x23D48,0x18,"rutina nativa de datos o estadisticas","429C407642C36BDF169D167BF3EFC7A0EB4CF5052A08A97FC56ECBCFDB96F1B8"),
            new(0x23D6C,0x8,"rutina nativa de datos o estadisticas","A424F8B938AA4919842C18CF173C854C6412BACC5BF48FF0ABBB7164E69EC507"),
            new(0x241A0,0x18,"rutina nativa de datos o estadisticas","B90002E1CF9E0ADB0BC8AE79791EE51B08F00F0E24D01847B7BFDA8DC227C5D8"),
            new(0x24FB0,0x68,"rutina nativa de datos o estadisticas","D63B394D05F8BE6A45BA4C99E4AB604B6C8E1EFF2F622165E34EF6BE342AA3AB"),
            new(0x2865C,0x6C,"rutina nativa de datos o estadisticas","AB1E303AE0461519BEAE3EA409396A871F339651BA74ACAB28C440CDA0B6B28C"),
            new(0x2874C,0x258,"rutina nativa de datos o estadisticas","D5D29F69AF0B1FD661C1D7EDA782FC680EAEA7BFC8B9AF4BED964B9A93DC57A4"),
            new(0x28C24,0x58,"rutina nativa de datos o estadisticas","17C3D809F2A2FD7F57686BDB88CA6552D750DD757E5A068D9B5B68C2BAAACDD2"),
            new(0x28CBC,0x4C,"rutina nativa de datos o estadisticas","D74BACE9AFDF121E791A869A43E13FBF45A04DCB6DC0569C707DAFB8011EDDB6"),
            new(0x2B9A0,0x16C,"rutina nativa de datos o estadisticas","C193174C5C534ECB4BEEC9B47C0D24D008B5900631A818051717CD8596839E8A"),
            new(0x2BB5C,0x50,"rutina nativa de datos o estadisticas","02519DB189786283AD5BB8111A33012B163F7B4B2B4761A8266281F0188F81B6"),
            new(0x32260,0x2C,"rutina nativa de datos o estadisticas","65938F90DAEFFFFCA8BA762E0EE7B28BCD21957DA2B553266ADC19698955F1C7"),
            new(0x3264C,0xA0,"rutina nativa de datos o estadisticas","B52A8DFF21E92F55C9894EE307AA0C3614438650AC6439E768B7CC628AC77AB9"),
            new(0x326F4,0x138,"rutina nativa de datos o estadisticas","50DA4D732366ABF55EF2E3BB8C3C76810FF882E8E3F8DCE91EDCB65557BD3404"),
            new(0x32A78,0x54,"rutina nativa de datos o estadisticas","207140589F82DECDC407918346970AC69307B7109795F1B6AFB926C13068534D"),
            new(0x32CCC,0x30,"rutina nativa de datos o estadisticas","A9994FECAA88024D0020ECB0130CC38A636E458702C98EE20CFA4E60029A82C7"),
            new(0x44D28,0x74,"rutina nativa de datos o estadisticas","D4E075DE5405E2393514369688BF643D3D2064F5386B321B2B9F0EE3D511E0FE"),
            new(0x45AE4,0x60,"rutina nativa de datos o estadisticas","7ED3F54E23B5C684A33E14551A5CB1CA0F71DDDEFC46E6F993D87934B77419BC"),
            new(0x45D10,0x34,"rutina nativa de datos o estadisticas","0CCE187AB3DE305A3DD01930C3A5D062446B19D792A422F7071B8704A3183304"),
            new(0x4EB08,0x14,"rutina nativa de datos o estadisticas","8EF90BEE9098EFE7D9A1C3B51FB0365E1069BCCCB2E58AD4175E05CCF71203C1"),
            new(0x4EB30,0x18,"rutina nativa de datos o estadisticas","2FA495212BA6E2F7DCB112DD3BA50AE6B6F7EA041EA7FC067464850A76B75CD0"),
            new(0x4F54C,0x27C,"ataque / defensa / ataque especial","CA2AA0CB6890C3FA60E40FE60F0E5F6F85A90A588B1BA87B94A2964D56A0290B"),
            new(0x4F904,0x1A8,"velocidad / defensa especial","6997CD54DF9CD430F8D12C51A3975CE694AA17E94B2B9277C2B47FFD8F895C75"),
            new(0x4FC8C,0x190,"rutina nativa de datos o estadisticas","A528A0B40FD1D9E8B223DC9ED71C27CFE5F70DD551A7AAC573B089E1AEA28D7E"),
            new(0x52F08,0x20C,"rutina nativa de datos o estadisticas","2CD1B4D8BB7B330026708F341C2FC281EB4CA64C3FCEE4D8D2738AECBECE5564"),
            new(0x53228,0x2C,"rutina nativa de datos o estadisticas","4B61C0B54CFD549E24493C34C0C920BBFDBE2DCB35345AC35686592128256C9C"),
            new(0x532A8,0x30,"rutina nativa de datos o estadisticas","6E3A97F3D72024F7A75FA0565371722D03C4B53474944F9F20FED28BEAF71C14"),
            new(0x532E0,0x2C,"rutina nativa de datos o estadisticas","BA856D4D951DBD081B431BB31BDFF37BF59BF0CEB62BDC81A88B532F318834F0"),
            new(0x5EB4C,0x18,"rutina nativa de datos o estadisticas","2B576587B934F3BA1B286C44C3651A521CEF57F67E2704092168C6560EC44501"),
            new(0x5EBCC,0x74,"rutina nativa de datos o estadisticas","A725845AFD3CF597EDE05BC75AD6F1FD280096CA09EAE262CD77F15CF5343B57"),
            new(0x5FFE8,0x90,"rutina nativa de datos o estadisticas","BDE0DDDA09F2B1FD1EB14DF7B443723429D54DF5096DBB51785936B85F7BD381"),
            new(0x600B0,0xC8,"rutina nativa de datos o estadisticas","94FDF694E8F4091A0F588E813E97B953244616B93986BA9B01FAE262D7A6209D"),
            new(0x602B8,0x38,"rutina nativa de datos o estadisticas","4D9F6D14D41BD39257D7A2469CE1CF79681899EFDC145D3A55E3837CBC2425E6"),
            new(0x60380,0x20,"rutina nativa de datos o estadisticas","2B62DE3BBE6574AFCC37DE259970DBCF6DCA8AD2AE732547C27E62143EB2396A"),
            new(0x68844,0x114,"rutina nativa de datos o estadisticas","5EA177F48459C50C666DC77F9EADFA40251C450DF547A542C09CF0DD023B3EA2"),
            new(0x68AAC,0x64,"rutina nativa de datos o estadisticas","D39A9F416C5265850C04FE5EF976905DD20299DCA7163723D7765C85621D93FE"),
            new(0x68E50,0xF0,"callback del gestor nativo / cerrar acceso","D47EFBBD4EF4599A09E9445CDB6620CDB5A1872C58CDD4256C0F843463EFF5A1"),
            new(0x690A8,0xA4,"rutina nativa de datos o estadisticas","02712B8B3E14CA94AA3285AB33A546D1426A05CBD034D0E64FCAB5A2EE65E4CB"),
            new(0x6B758,0x37C,"rutina nativa de datos o estadisticas","19E5FF23A2496CA4AC3605DB924C329E8722CE58934DDE609B16046D8AE69A13"),
            new(0x6BC74,0x10C,"bloque A","BF53FAE17A565F4543AA45A9438E957E84533B36AC59C86F3DFDDF7FD3208A3C"),
            new(0x75DA8,0x7C,"rutina nativa de datos o estadisticas","CA91A8593FE833489A3D6AC8D87E63D15DEFA7EAAAA91AE752F7A87A785490B5"),
            new(0x75ED4,0xDC,"rutina nativa de datos o estadisticas","241EA7F88FB29FA25801BDE9E1FD4F7C6472B21914D1E99296285F17D1491803"),
            new(0x76D80,0x74,"rutina nativa de datos o estadisticas","74AF67EC88322B55AD58BA9922892292DD53491200DE6BE45FBA7B7F4519E7D1"),
            new(0x76ECC,0x30,"rutina nativa de datos o estadisticas","CDF433823BCD4C7038B376ECF33D00DC5CA4517BBB7AAEB25B1BC0D33EFD4F52"),
            new(0x76F7C,0x4C,"rutina nativa de datos o estadisticas","9436D3B405453A2386D3552023077A0D94E4903CCF764B7642C8EBA6923A78C7"),
            new(0x7768C,0x4,"rutina nativa de datos o estadisticas","379BEC29DCCD0A93C94826144D7EF6E42FAB64EF195A3B8313A16926F66F388F"),
            new(0x7D184,0x28,"rutina nativa de datos o estadisticas","00FF7933F01446D33B7DF73482D88766A02FB73441AC011EAD27AD4625FEF76B"),
            new(0x1FF8C0,0x9C,"rutina nativa de datos o estadisticas","6167A49A02EFD41A6F30D7CB0FC85963473E0777CB81D3BD650AEACBEFAE3104"),
            new(0x200788,0xF0,"rutina nativa de datos o estadisticas","A22872E52F8D6E53DC3BB05329122571214B2906193536C141E4F49BCBB949A7"),
            new(0x200970,0x10,"rutina nativa de datos o estadisticas","E756F061D926674CA0C086A9A97CCEC2A12E76BAE8ADFCB55F37AA52A5B59812"),
            new(0x200B28,0x88,"rutina nativa de datos o estadisticas","6EA7BC1F791E0FC1F2A1AFF27078E4C387ECCCD80D743C693946ED3B81F59ABE"),
            new(0x201FC0,0x50,"rutina nativa de datos o estadisticas","F94B95FD29AFC57216E809EF0D41CA24B296F6894230FDC6DE8A517C257A4F12"),
            new(0x3D17E8,0x14,"rutina nativa de datos o estadisticas","51EB80211763A51123DC8BB28EFAB72A8E910423B7387D0EA9B7F75F241A3FAC"),
            new(0x3D23EC,0x34,"rutina nativa de datos o estadisticas","842B7474C1EFF065A06BB768E1B81EC6663DEE9DB443CD85EF29C12F27C1D219"),
            new(0x3D2508,0x14,"naturaleza","C794E0E09E122B94034E8DA7842E20032747A0E331314B1543AFF00E79C31734"),
            new(0x3D2E20,0x54,"dato de estado (huevo)","BF382A7DB74900E75704F2B11FFD0A74DBB00AAEB0D6216B0BA9B2D8E629DD4B"),
            new(0x4B3B20,0x80,"permutacion de bloques PK6","AFDB30A0DE49F908736E3F145EC1A4B755C3D6E4BEA6D2E1EB1CE7A5C687DCD9"),
        ];
}
