// SPDX-License-Identifier: GPL-3.0-only
#nullable enable
using System.Collections.Generic;

namespace pk3DS.Core.Modding.Research;

/// <summary>
/// Where the nature mints go in each pair of games. The routine, the 21 items and their texts are the same; Bag.cro, code.bin, the text banks
/// and the tables are at other places. Sun and Moon share every value (their Bag.cro is identical, and so are the native ranges).
/// </summary>
public sealed record Gen7MintForm(string Id, string BagSha256, int CodeLength, int[] Sites, uint[] Originals, IReadOnlyDictionary<int, int>? Targets, uint[]? Literals,
    IReadOnlyList<(int Offset, int Length, string Hash)> Windows, IReadOnlyList<(int Stub, string Symbol)> Stubs,
    int Items, int MessageId, int FirstTextBank, int NatureBank, string PocketPath, int IconTable, int Images)
{
    public static readonly Gen7MintForm Ultra = new("USUM", UsumBagAnchors.OriginalBagSha256, 5914624, [0xC318, 0xDDC8, 0xC358, 0x80DC], [0xEBFFD11E, 0xEBFFCA72, 0xEA00013F, 0xEA0000DB],
        null, null, UsumBagAnchors.MintWindows, UsumBagAnchors.MintStubs, 960, 159, 39, 92, "a/1/0/3", 0x4BC8BC, 769);

    public static readonly Gen7MintForm SunMoon = new("SM", "06E2390EB9D855B1CCCAE9C6A4588B8D4B1403213CF3600979BFF4D065CAC587", 5713920, [0xBEC8, 0xD7F0, 0xBF08, 0x76E0], [0xEBFFD280, 0xEBFFCC36, 0xEA00013F, 0xEA0000DB],
        new Dictionary<int, int>
        {
            [0x210] = 0x210, [0x470] = 0x448, [0x5F8] = 0x5D8, [0x700] = 0x6E8, [0x798] = 0x8D0,
            [0x80A4] = 0x76A8, [0x8450] = 0x7A54, [0x8460] = 0x7A64, [0xC85C] = 0xC40C, [0xC8E4] = 0xC494,
        },
        // Nature, begin access, block A, end access, IV getter and IV setter with its stats.
        [0x49206C, 0x31A3B0, 0x491584, 0x31A338, 0x492990, 0x31CBA8],
        [
            (0x0BEA8, 0x44, "F3BA588178C59E00D98375C45D06204DBA9A2511C25BB0CA06CA3B1C1C5EBEE3"),
            (0x0D7D0, 0x44, "660AF44CFEA04C3409F373D57A87FDA1745CAD6B43560AAEB744207AE151809A"),
            (0x0BEE8, 0x44, "35B610B899F6D0B01A5F54ED03A8752B567F5422D3C67C18EF59182D55799909"),
            (0x076C0, 0x44, "53650A37A15EC42DEC92C9BF2150D6D6B3A66EF3F862AC4CE3F6BB7242433D65"),
            (0x076A8, 0x10, "8E25926512BCD473966C27C22A4EC997860383D01CBC574F0EBE2F784375CF81"),
            (0x07A54, 0x10, "D991AE65B05685B551DA9BDA153A332C1C1E2469D8100D9CBD08990BD81AF68B"),
            (0x07A64, 0x10, "07FCD9EE4E707F3FBC800E4FD8C810B1C1430773FBB223C39CBDD981EEEAF84F"),
            (0x0C40C, 0x10, "A760F9C7E16E1961DC90B180A1ED3B95D92E1F3391AFDE8B94EB42653105B4F9"),
            (0x0C494, 0x10, "82EE684AF986C205343E619C84B9B367EE18F1DEB5D3162C98D593F949FD4BD1"),
        ],
        [
            (0x210, "_ZN5Sound6PlaySEEjjij"),
            (0x448, "_ZN3app4util7G2DUtil15GetStringExpandEPN4gfl23str6StrBufEj"),
            (0x5D8, "_ZN3app4util7G2DUtil23SetRegisterPokeNickNameEjPKN3pml8pokepara9CoreParamE"),
            (0x6E8, "_ZNK3pml8pokepara9CoreParam5IsEggENS0_12EggCheckTypeE"),
            (0x8D0, "_ZN8PokeTool21ITEM_RCV_RecoverCheckEPKN3pml8pokepara12PokemonParamEttPN7itemman12ITEM_MANAGERE"),
        ], 921, 156, 35, 87, "a/1/0/2", 0x49865C, 734);

    public static Gen7MintForm Of(bool sunMoon) => sunMoon ? SunMoon : Ultra;
    /// <summary>The one whose executable has this size; Ultra Sun and Ultra Moon for anything else, whose checks then refuse it.</summary>
    public static Gen7MintForm OfCode(byte[] code) => code.Length == SunMoon.CodeLength ? SunMoon : Ultra;
}
