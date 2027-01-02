using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.Modding.Research;

public enum LevelCapHookState
{
    Stock,
    Applied,
    Unsupported,
}

/// <summary>
/// Read-only classification of one installed copy of the routine (Battle.cro or code.bin).
/// </summary>
public enum LevelCapCopyState
{
    Stock,
    Applied,
    AppliedLegacy,
    Unrecognized,
}

public sealed record LevelCapSite(
    string Binary,
    bool Success,
    bool Changed,
    uint BlockOffset,
    uint HookOffset,
    string Detail)
{
    public override string ToString()
    {
        if (!Success)
            return $"{Binary}: not applied - {Detail}";

        string verb = Changed ? "installed" : "already installed";
        return $"{Binary}: {verb}; function at 0x{BlockOffset:X6}, hook at 0x{HookOffset:X6} - {Detail}";
    }
}

/// <summary>
/// Atomic in-memory result for the managed Player Level Caps installer.
/// The returned arrays are detached working copies; callers only persist them after every site succeeds.
/// </summary>
public sealed record LevelCapInstallResult(
    byte[] BattleCro,
    byte[] CodeBin,
    IReadOnlyList<LevelCapSite> Sites)
{
    public bool Success =>
        Sites.Count == 2 &&
        Sites.All(z => z.Success);

    public int ChangedCount =>
        Sites.Count(z => z.Changed);
}

/// <summary>
/// Installs the researched USUM player level-cap routine and hooks EXP gain plus Rare Candy.
/// File offsets are used because each hook and injected block keep the same relative displacement
/// in the mapped image. The managed path allocates relocation-safe Battle.cro space and can grow
/// segment 0 automatically when the existing executable padding is insufficient.
/// </summary>
public static partial class LevelCapPatch
{
    // Global byte-zero base of the USUM Event Flags bitfield in RAM.
    //
    // The original level-cap implementation used 0x330138D0 together with
    // offsets relative to logical event flag 0x0FE0 (byte index 0x01FC).
    // The v4.17 direct-flags table stores global byte indexes (flagId >> 3),
    // therefore the correct base is 0x330138D0 - 0x01FC = 0x330136D4.
    // Global byte-zero base of the USUM Event Flags bitfield in RAM.
    public const uint SaveFlagBase = 0x330136D4;

    // EventWork7USUM stores 1000 ushort work values immediately before
    // the Event Flags array. Flags begin at +0x7D0, therefore:
    // 0x330136D4 - 0x7D0 = 0x33012F04.
    public const uint EventWorkBase = 0x33012F04;

    // Direct-flags WIP builds used a 4-byte table and this corrected base.
    // Some earlier WIP builds emitted the same routine with the old base.
    private const uint PreviousDirectFlagBase = 0x330138D0;

    // Original v1 3-byte tables used offsets relative to the old flag base.
    private const uint LegacySaveFlagBase = 0x330138D0;
    private const ushort LegacyFlagByteBaseOffset = 0x01FC;

    public const int PrologueSize = 0xB0;
    private const int DirectFlagPrologueSize = 0x6C;
    private const int LegacyPrologueSize = 0x6C;

    public const uint BattleHook = 0x015AD4;
    public const uint CandyHook = 0x225ACC;

    private const int EntryBattle = 0x00;
    private const int EntryCandy = 0x0C;

    private enum InstalledTableFormat
    {
        CurrentMixed,
        DirectFlagsV2,
        LegacyV1,
    }

    // v3 runtime table:
    //   u8 kind, u8 cap, u16 arg0, u16 arg1
    //
    // kind 0: EventFlagSet
    //   arg0 = global Event Flags byte offset
    //   arg1 = bit mask
    //
    // kind 1: EventWorkAtLeast
    //   arg0 = Event Work index
    //   arg1 = minimum ushort value
    //
    // terminator:
    //   kind=0xFF, cap=100, arg0=0, arg1=0
    //
    // Assembled ARM routine; EntryCandy remains at +0x0C so the existing
    // Battle.cro/code.bin hook contracts remain unchanged.
    private static readonly uint[] Routine =
    [
        0xE2800001, // 00 entry_battle: add  r0, r0, #1
        0xE92D407E, // 04               push {r1-r6, lr}
        0xEA000003, // 08               b    body
        0xE92D407E, // 0C entry_candy:  push {r1-r6, lr}
        0xE1550000, // 10               cmp  r5, r0
        0x0A000020, // 14               beq  deny
        0xE1A00005, // 18               mov  r0, r5
        0xE3500064, // 1C body:         cmp  r0, #100
        0x8A00001D, // 20               bhi  deny
        0xE59F407C, // 24               ldr  r4, SaveFlagBase
        0xE59F307C, // 28               ldr  r3, EventWorkBase
        0xE28F507C, // 2C               adr  r5, table
        0xE5D51000, // 30 loop:         ldrb r1, [r5, #0] ; kind
        0xE35100FF, // 34               cmp  r1, #0xFF
        0x0A00000F, // 38               beq  use_cap
        0xE3510000, // 3C               cmp  r1, #0
        0x0A000008, // 40               beq  flag_check
        0xE3510001, // 44               cmp  r1, #1
        0x1A000013, // 48               bne  deny
        0xE1D510B2, // 4C work_check:   ldrh r1, [r5, #2]
        0xE0831081, // 50               add  r1, r3, r1, lsl #1
        0xE1D110B0, // 54               ldrh r1, [r1, #0]
        0xE1D560B4, // 58               ldrh r6, [r5, #4]
        0xE1510006, // 5C               cmp  r1, r6
        0x2A00000B, // 60               bhs  advance
        0xEA000004, // 64               b    use_cap
        0xE1D510B2, // 68 flag_check:   ldrh r1, [r5, #2]
        0xE7D41001, // 6C               ldrb r1, [r4, r1]
        0xE5D56004, // 70               ldrb r6, [r5, #4]
        0xE1110006, // 74               tst  r1, r6
        0x1A000005, // 78               bne  advance
        0xE5D56001, // 7C use_cap:      ldrb r6, [r5, #1]
        0xE1500006, // 80               cmp  r0, r6
        0x8A000004, // 84               bhi  deny
        0xE3A00001, // 88               mov  r0, #1
        0xE3500000, // 8C               cmp  r0, #0
        0xE8BD807E, // 90               pop  {r1-r6, pc}
        0xE2855006, // 94 advance:      add  r5, r5, #6
        0xEAFFFFE4, // 98               b    loop
        0xE3A00000, // 9C deny:         mov  r0, #0
        0xE3500000, // A0               cmp  r0, #0
        0xE8BD807E, // A4               pop  {r1-r6, pc}
        SaveFlagBase, // A8
        EventWorkBase, // AC
    ];

    // v2 direct-flags routine retained for migration/detection.
    private static readonly uint[] DirectFlagRoutine =
    [
        0xE2800001,
        0xE92D407E,
        0xEA000003,
        0xE92D407E,
        0xE1550000,
        0x0A000010,
        0xE1A00005,
        0xE3500064,
        0x8A00000D,
        0xE59F403C,
        0xE28F503C,
        0xE1D510B0,
        0xE7D41001,
        0xE5D56002,
        0xE0111006,
        0x12855004,
        0x1AFFFFF9,
        0xE5D56003,
        0xE1500006,
        0x8A000002,
        0xE3A00001,
        0xE3500000,
        0xE8BD807E,
        0xE3A00000,
        0xE3500000,
        0xE8BD807E,
        SaveFlagBase,
    ];

    // v1 3-byte routine retained only for migration/detection.
    private static readonly uint[] LegacyRoutine =
    [
        0xE2800001,
        0xE92D407E,
        0xEA000003,
        0xE92D407E,
        0xE1550000,
        0x0A000010,
        0xE1A00005,
        0xE3500064,
        0x8A00000D,
        0xE59F403C,
        0xE28F503C,
        0xE5D51000,
        0xE7D41001,
        0xE5D56001,
        0xE0111006,
        0x12855003,
        0x1AFFFFF9,
        0xE5D56002,
        0xE1500006,
        0x8A000002,
        0xE3A00001,
        0xE3500000,
        0xE8BD807E,
        0xE3A00000,
        0xE3500000,
        0xE8BD807E,
        LegacySaveFlagBase,
    ];
    private static readonly uint[] BattleOriginal =
    [
        0xE3500064,
        0xE320F000,
        0xAA000004,
    ];

    private static readonly uint[] CandyOriginal =
    [
        0xE3550064,
        0x83A05064,
        0xE1550000,
        0x0A00001E,
    ];

    // Sun / Moon: the same two comparisons, at their own places. The routine has the size and the entries of the other one; the save is
    // reached from the game manager (static pointer -> +0x24 -> +4 -> event data at +0x1590), as the game does when a trainer is defeated.
    public const uint SunMoonBattleHook = 0x0154CC;
    public const uint SunMoonCandyHook = 0x21D8F4;
    internal const uint SunMoonGameManager = 0x0067206C;

    private static readonly uint[] SunMoonRoutine =
    [
        0xE2800001, // 00 entry_battle: add  r0, r0, #1
        0xE92D407E, // 04               push {r1-r6, lr}
        0xEA000003, // 08               b    body
        0xE92D407E, // 0C entry_candy:  push {r1-r6, lr}
        0xE1550000, // 10               cmp  r5, r0
        0x0A00001F, // 14               beq  deny
        0xE1A00005, // 18               mov  r0, r5
        0xE59F4088, // 1C body:         ldr  r4, GameManager
        0xE5944000, // 20               ldr  r4, [r4]
        0xE5944024, // 24               ldr  r4, [r4, #0x24] ; game data
        0xE5944004, // 28               ldr  r4, [r4, #4]    ; save
        0xE2843A01, // 2C               add  r3, r4, #0x1000
        0xE2833E59, // 30               add  r3, r3, #0x590  ; event data: works at +4
        0xE2834E7D, // 34               add  r4, r3, #0x7D0  ; flags at +4
        0xE28F5070, // 38               adr  r5, table
        0xE5D51000, // 3C loop:         ldrb r1, [r5, #0] ; kind
        0xE35100FF, // 40               cmp  r1, #0xFF
        0x0A00000E, // 44               beq  use_cap
        0xE3510001, // 48               cmp  r1, #1
        0x1A000006, // 4C               bne  flag_check
        0xE1D510B2, // 50 work_check:   ldrh r1, [r5, #2]
        0xE0831081, // 54               add  r1, r3, r1, lsl #1
        0xE1D110B4, // 58               ldrh r1, [r1, #4]
        0xE1D560B4, // 5C               ldrh r6, [r5, #4]
        0xE1510006, // 60               cmp  r1, r6
        0x2A00000D, // 64               bhs  advance
        0xEA000005, // 68               b    use_cap
        0xE1D510B2, // 6C flag_check:   ldrh r1, [r5, #2]
        0xE0841001, // 70               add  r1, r4, r1
        0xE5D11004, // 74               ldrb r1, [r1, #4]
        0xE5D56004, // 78               ldrb r6, [r5, #4]
        0xE1110006, // 7C               tst  r1, r6
        0x1A000006, // 80               bne  advance
        0xE5D56001, // 84 use_cap:      ldrb r6, [r5, #1]
        0xE1500006, // 88               cmp  r0, r6
        0x8A000001, // 8C               bhi  deny
        0xE3B00001, // 90               movs r0, #1
        0xE8BD807E, // 94               pop  {r1-r6, pc}
        0xE3B00000, // 98 deny:         movs r0, #0
        0xE8BD807E, // 9C               pop  {r1-r6, pc}
        0xE2855006, // A0 advance:      add  r5, r5, #6
        0xEAFFFFE4, // A4               b    loop
        0xE320F000, // A8               nop
        SunMoonGameManager, // AC
    ];

    /// <summary>The comparison of Sun / Moon, original or patched, is at its place and the Ultra one is not.</summary>
    public static bool IsSunMoonBattle(byte[] cro) =>
        !BattleSite(cro, BattleHook) && BattleSite(cro, SunMoonBattleHook);

    public static bool IsSunMoonCode(byte[] code) =>
        !CandySite(code, CandyHook) && CandySite(code, SunMoonCandyHook);

    private static bool BattleSite(byte[] cro, uint at) =>
        // A file that is missing is said later, with its name.
        cro is not null && (WordsMatch(cro, at, BattleOriginal, out _) ||
        TryReadWord(cro, at, out uint a) && TryReadWord(cro, at + 4, out uint b) && TryReadWord(cro, at + 8, out uint c) &&
            IsBranchLink(a) && b == 0xE3500001 && c == 0x1A000004);

    private static bool CandySite(byte[] code, uint at) =>
        code is not null && TryReadWord(code, at, out uint a) && TryReadWord(code, at + 4, out uint b) && TryReadWord(code, at + 8, out uint c) &&
        TryReadWord(code, at + 12, out uint d) && a == CandyOriginal[0] && b == CandyOriginal[1] && d == CandyOriginal[3] &&
        (c == CandyOriginal[2] || IsBranchLink(c));

    private static uint BattleHookOf(byte[] cro) => IsSunMoonBattle(cro) ? SunMoonBattleHook : BattleHook;
    private static uint CandyHookOf(byte[] code) => IsSunMoonCode(code) ? SunMoonCandyHook : CandyHook;

    public static byte[] BuildBlock(LevelCapTable table) => BuildBlock(table, Routine);

    private static byte[] BuildBlock(LevelCapTable table, uint[] routine)
    {
        ArgumentNullException.ThrowIfNull(table);

        var tableBytes = table.ToBytes();
        var block = new byte[PrologueSize + tableBytes.Length];

        for (int i = 0; i < routine.Length; i++)
            BitConverter.GetBytes(routine[i]).CopyTo(block, i * 4);

        tableBytes.CopyTo(block, PrologueSize);
        return block;
    }

    public static LevelCapHookState GetBattleState(byte[] cro, out uint blockOffset)
    {
        uint battleHook = BattleHookOf(cro);
        blockOffset = 0;

        if (WordsMatch(cro, battleHook, BattleOriginal, out _))
            return LevelCapHookState.Stock;

        if (!TryReadWord(cro, battleHook, out uint first) ||
            !TryReadWord(cro, battleHook + 4, out uint second) ||
            !TryReadWord(cro, battleHook + 8, out uint third))
        {
            return LevelCapHookState.Unsupported;
        }

        if (!IsBranchLink(first) || second != 0xE3500001 || third != 0x1A000004)
            return LevelCapHookState.Unsupported;

        if (!TryDecodeBranchTarget(battleHook, first, out uint target) ||
            !InstalledRoutineMatches(cro, target))
        {
            return LevelCapHookState.Unsupported;
        }

        blockOffset = target;
        return LevelCapHookState.Applied;
    }

    public static bool TryReadInstalledBattleTable(
        byte[] cro,
        out LevelCapTable table)
    {
        table = null;

        return GetBattleState(
                   cro,
                   out uint blockOffset) == LevelCapHookState.Applied &&
               TryReadInstalledTable(
                   cro,
                   blockOffset,
                   out table);
    }

    /// <summary>
    /// Read-only: the table installed next to the Rare Candy routine of code.bin.
    /// </summary>
    public static bool TryReadInstalledCandyTable(
        byte[] code,
        out LevelCapTable table)
    {
        table = null;

        return GetCandyState(
                   code,
                   out uint blockOffset) == LevelCapHookState.Applied &&
               TryReadInstalledTable(
                   code,
                   blockOffset,
                   out table);
    }

    /// <summary>
    /// Read-only classification of the Battle.cro copy. <paramref name="table"/> is set only for
    /// <see cref="LevelCapCopyState.Applied"/> (current routine and a table that passes validation).
    /// </summary>
    public static LevelCapCopyState InspectBattle(
        byte[] cro,
        out LevelCapTable table) =>
        Inspect(
            cro,
            GetBattleState(
                cro,
                out uint blockOffset),
            blockOffset,
            out table);

    /// <summary>
    /// Read-only classification of the code.bin (Rare Candy) copy.
    /// </summary>
    public static LevelCapCopyState InspectCandy(
        byte[] code,
        out LevelCapTable table) =>
        Inspect(
            code,
            GetCandyState(
                code,
                out uint blockOffset),
            blockOffset,
            out table);

    private static LevelCapCopyState Inspect(
        byte[] bin,
        LevelCapHookState state,
        uint blockOffset,
        out LevelCapTable table)
    {
        table = null;

        if (state == LevelCapHookState.Stock)
            return LevelCapCopyState.Stock;

        if (state != LevelCapHookState.Applied ||
            !TryGetInstalledTableFormat(
                bin,
                blockOffset,
                out InstalledTableFormat format,
                out _,
                out _))
        {
            return LevelCapCopyState.Unrecognized;
        }

        // Earlier table formats are reported, never reinterpreted as the current one.
        if (format != InstalledTableFormat.CurrentMixed)
            return LevelCapCopyState.AppliedLegacy;

        return TryReadInstalledTable(
            bin,
            blockOffset,
            out table)
            ? LevelCapCopyState.Applied
            : LevelCapCopyState.Unrecognized;
    }

    private static bool TryReadInstalledTable(
        byte[] cro,
        uint blockOffset,
        out LevelCapTable table)
    {
        table = null;

        if (!TryGetInstalledTableFormat(
                cro,
                blockOffset,
                out InstalledTableFormat format,
                out int prologueSize,
                out int entrySize))
        {
            return false;
        }

        long at = TableStart(cro, blockOffset, prologueSize);

        var entries =
            new List<LevelCapEntry>();

        var defaults =
            LevelCapTable.Default()
                .Entries
                .Concat(LevelCapTable.SunMoon().Entries)
                .GroupBy(z =>
                    (z.Kind, z.FlagOffset, z.FlagBit))
                .ToDictionary(
                    z => z.Key,
                    z => z.First().Label);

        var known =
            LevelCapTable.KnownFlags
                .GroupBy(z =>
                    (z.Kind, z.Offset, z.Bit))
                .ToDictionary(
                    z => z.Key,
                    z => z.First().Label);

        for (int i = 0;
             i <= LevelCapTable.MaxEntries;
             i++, at += entrySize)
        {
            if (at < 0 ||
                at + entrySize > cro.Length)
            {
                return false;
            }

            int pos =
                checked((int)at);

            LevelCapConditionKind kind;
            ushort argument0;
            ushort argument1;
            byte cap;

            if (format == InstalledTableFormat.CurrentMixed)
            {
                byte rawKind =
                    cro[pos];

                cap =
                    cro[pos + 1];

                argument0 =
                    BitConverter.ToUInt16(
                        cro,
                        pos + 2);

                argument1 =
                    BitConverter.ToUInt16(
                        cro,
                        pos + 4);

                if (rawKind == 0xFF &&
                    cap == LevelCapTable.HardCeiling &&
                    argument0 == 0 &&
                    argument1 == 0)
                {
                    if (entries.Count == 0)
                        return false;

                    var candidate =
                        new LevelCapTable
                        {
                            Entries = entries,
                        };

                    if (candidate.Validate().Count != 0)
                        return false;

                    table = candidate;
                    return true;
                }

                kind =
                    (LevelCapConditionKind)rawKind;
            }
            else
            {
                ushort rawOffset;
                byte mask;

                if (format == InstalledTableFormat.LegacyV1)
                {
                    rawOffset =
                        cro[pos];

                    mask =
                        cro[pos + 1];

                    cap =
                        cro[pos + 2];
                }
                else
                {
                    rawOffset =
                        BitConverter.ToUInt16(
                            cro,
                            pos);

                    mask =
                        cro[pos + 2];

                    cap =
                        cro[pos + 3];
                }

                if (rawOffset == 0 &&
                    mask == 0 &&
                    cap == LevelCapTable.HardCeiling)
                {
                    if (entries.Count == 0)
                        return false;

                    var candidate =
                        new LevelCapTable
                        {
                            Entries = entries,
                        };

                    if (candidate.Validate().Count != 0)
                        return false;

                    table = candidate;
                    return true;
                }

                kind =
                    LevelCapConditionKind.EventFlagSet;

                argument0 =
                    format == InstalledTableFormat.LegacyV1
                        ? checked((ushort)(
                            rawOffset +
                            LegacyFlagByteBaseOffset))
                        : rawOffset;

                argument1 =
                    mask;
            }

            if (cap is 0 or > LevelCapTable.HardCeiling)
                return false;

            if (kind == LevelCapConditionKind.EventFlagSet)
            {
                if (argument0 >= LevelCapTable.EventFlagByteCount ||
                    argument1 is 0 or > 0x00FF)
                {
                    return false;
                }
            }
            else if (kind == LevelCapConditionKind.EventWorkAtLeast)
            {
                if (argument0 >= LevelCapTable.EventWorkCount ||
                    argument1 == 0)
                {
                    return false;
                }
            }
            else
            {
                return false;
            }

            string label =
                defaults.TryGetValue(
                    (kind, argument0, argument1),
                    out string stockLabel)
                    ? stockLabel
                    : known.TryGetValue(
                        (kind, argument0, argument1),
                        out string knownLabel)
                        ? knownLabel
                        : kind == LevelCapConditionKind.EventWorkAtLeast
                            ? $"Event Work 0x{argument0:X4} >= {argument1}"
                            : $"Flag offset 0x{argument0:X4}/mask 0x{argument1:X2}";

            entries.Add(
                new LevelCapEntry(
                    label,
                    kind,
                    argument0,
                    argument1,
                    cap));
        }

        return false;
    }
    public static LevelCapHookState GetCandyState(byte[] code, out uint blockOffset)
    {
        uint candyHook = CandyHookOf(code);
        blockOffset = 0;

        if (WordsMatch(code, candyHook, CandyOriginal, out _))
            return LevelCapHookState.Stock;

        if (!TryReadWord(code, candyHook, out uint first) ||
            !TryReadWord(code, candyHook + 4, out uint second) ||
            !TryReadWord(code, candyHook + 8, out uint third) ||
            !TryReadWord(code, candyHook + 12, out uint fourth))
        {
            return LevelCapHookState.Unsupported;
        }

        if (first != CandyOriginal[0] || second != CandyOriginal[1] ||
            !IsBranchLink(third) || fourth != CandyOriginal[3])
        {
            return LevelCapHookState.Unsupported;
        }

        if (!TryDecodeBranchTarget(candyHook + 8, third, out uint entry) ||
            entry < EntryCandy)
        {
            return LevelCapHookState.Unsupported;
        }

        uint start = entry - EntryCandy;
        if (!InstalledRoutineMatches(code, start))
            return LevelCapHookState.Unsupported;

        blockOffset = start;
        return LevelCapHookState.Applied;
    }

    /// <summary>
    /// Applies both halves to detached in-memory copies. Battle.cro uses
    /// <see cref="CroCodeSpaceManager"/> for new placement and can therefore grow .text when needed.
    /// No caller-owned array is mutated.
    /// </summary>
    public static LevelCapInstallResult InstallManaged(
        byte[] battleCro,
        byte[] codeBin,
        LevelCapTable table)
    {
        uint battleHook = BattleHookOf(battleCro);
        ArgumentNullException.ThrowIfNull(battleCro);
        ArgumentNullException.ThrowIfNull(codeBin);
        ArgumentNullException.ThrowIfNull(table);

        byte[] battle = (byte[])battleCro.Clone();
        byte[] code = (byte[])codeBin.Clone();

        var problems = table.Validate();
        if (problems.Count != 0)
        {
            return new LevelCapInstallResult(
                battle,
                code,
                [
                    new LevelCapSite(
                        "(table)",
                        false,
                        false,
                        0,
                        0,
                        "table is not valid: " + problems[0]),
                ]);
        }

        // Each file gets the routine of its own game; two files of different games are never patched together.
        bool sunMoon = IsSunMoonBattle(battle);
        if (sunMoon != IsSunMoonCode(code))
        {
            return new LevelCapInstallResult(battle, code,
                [new LevelCapSite("(game)", false, false, 0, 0, "Battle.cro and code.bin belong to different games")]);
        }

        if (sunMoon && !LevelCapTable.IsSunMoon(table))
        {
            return new LevelCapInstallResult(battle, code,
                [new LevelCapSite("(table)", false, false, 0, 0, "the table uses story conditions that do not belong to Sun / Moon")]);
        }

        byte[] block = BuildBlock(table, sunMoon ? SunMoonRoutine : Routine);

        LevelCapSite battleSite =
            InstallBattleManaged(
                ref battle,
                block);

        LevelCapSite candySite =
            InstallCandy(
                code,
                block);

        if (battleSite.Success &&
            battleSite.Changed &&
            !CroSegmentExpander.TryUpdateHashes(
                battle,
                out string hashError))
        {
            battleSite = new LevelCapSite(
                "Battle.cro",
                false,
                false,
                battleSite.BlockOffset,
                battleHook,
                "the CRO was modified in memory, but its integrity hashes could not be finalized: " +
                hashError);
        }

        return new LevelCapInstallResult(
            battle,
            code,
            [battleSite, candySite]);
    }

    private static LevelCapSite InstallBattleManaged(
        ref byte[] cro,
        byte[] block)
    {
        LevelCapHookState state =
            GetBattleState(
                cro,
                out uint existing);

        // New installations always use the managed allocator. This is the production caller that
        // exercises allocation -> optional expansion -> write -> final CRO image.
        if (state == LevelCapHookState.Stock)
        {
            return InstallBattleViaSpaceManager(
                ref cro,
                block,
                existing: 0,
                oldLength: 0,
                fallbackReason: string.Empty);
        }

        // Unsupported / malformed installs retain the existing diagnostics.
        if (state != LevelCapHookState.Applied)
            return InstallBattle(cro, block);

        if (!TryGetInstalledBlockLength(
                cro,
                existing,
                out int oldLength))
        {
            return InstallBattle(cro, block);
        }

        // Preserve the proven in-place / legacy-migration behavior when it succeeds.
        // Work on a clone so a failed attempt can never contaminate the managed fallback.
        byte[] direct = (byte[])cro.Clone();
        LevelCapSite directSite =
            InstallBattle(
                direct,
                block);

        if (directSite.Success)
        {
            cro = direct;
            return directSite;
        }

        return InstallBattleViaSpaceManager(
            ref cro,
            block,
            existing,
            oldLength,
            directSite.Detail);
    }

    private static LevelCapSite InstallBattleViaSpaceManager(
        ref byte[] cro,
        byte[] block,
        uint existing,
        int oldLength,
        string fallbackReason)
    {
        uint battleHook = BattleHookOf(cro);
        int originalLength = cro.Length;

        if (!CroCodeSpaceManager.TryCreate(
                cro,
                out var manager,
                out string managerError))
        {
            return new LevelCapSite(
                "Battle.cro",
                false,
                false,
                existing,
                battleHook,
                "managed CRO space could not be initialized: " + managerError);
        }

        if (!manager.TryAllocate(
                block.Length,
                "Player Level Caps",
                out CroCodeGrant grant,
                out string allocationError))
        {
            return new LevelCapSite(
                "Battle.cro",
                false,
                false,
                existing,
                battleHook,
                "managed CRO space could not reserve the level-cap routine: " +
                allocationError);
        }

        if (!manager.TryWrite(
                grant,
                block,
                out string writeError))
        {
            return new LevelCapSite(
                "Battle.cro",
                false,
                false,
                existing,
                battleHook,
                "managed CRO space reserved a block but could not write it: " +
                writeError);
        }

        if (!manager.TryBuildImage(
                out byte[] managed,
                out string buildError))
        {
            return new LevelCapSite(
                "Battle.cro",
                false,
                false,
                existing,
                battleHook,
                "managed CRO image could not be finalized: " + buildError);
        }

        if (oldLength > 0)
        {
            if ((ulong)existing + (uint)oldLength > (ulong)managed.Length)
            {
                return new LevelCapSite(
                    "Battle.cro",
                    false,
                    false,
                    existing,
                    battleHook,
                    "the existing level-cap block lies outside the managed CRO image");
            }

            Array.Clear(
                managed,
                checked((int)existing),
                oldLength);
        }

        WriteWord(
            managed,
            battleHook,
            BranchLink(
                battleHook,
                grant.Offset + EntryBattle));

        WriteWord(
            managed,
            battleHook + 4,
            0xE3500001);

        WriteWord(
            managed,
            battleHook + 8,
            0x1A000004);

        int added = managed.Length - originalLength;

        string detail;
        if (oldLength > 0)
        {
            detail =
                "relocated Player Level Caps through managed CRO space";

            if (!string.IsNullOrWhiteSpace(fallbackReason))
                detail += " after the direct update was rejected: " + fallbackReason;
        }
        else
        {
            detail =
                $"{block.Length} bytes; EXP gain now asks the player level cap through managed CRO space";
        }

        if (added > 0)
        {
            detail +=
                $"; Battle.cro auto-expanded by 0x{added:X} bytes";
        }

        cro = managed;

        return new LevelCapSite(
            "Battle.cro",
            true,
            true,
            grant.Offset,
            battleHook,
            detail);
    }

    /// <summary>
    /// Legacy in-place installer retained for compatibility and focused regression tests.
    /// It never replaces the caller's Battle.cro array with a larger image.
    /// </summary>
    public static List<LevelCapSite> Install(byte[] battleCro, byte[] codeBin, LevelCapTable table)
    {
        ArgumentNullException.ThrowIfNull(battleCro);
        ArgumentNullException.ThrowIfNull(codeBin);
        ArgumentNullException.ThrowIfNull(table);

        var problems = table.Validate();
        if (problems.Count != 0)
        {
            return
            [
                new LevelCapSite("(table)", false, false, 0, 0, "table is not valid: " + problems[0]),
            ];
        }

        byte[] block = BuildBlock(table);
        return IsSunMoonBattle(battleCro) || IsSunMoonCode(codeBin)
            ? [new LevelCapSite("(game)", false, false, 0, 0, "Sun / Moon is only installed through the managed path")]
            :
        [
            InstallBattle(battleCro, block),
            InstallCandy(codeBin, block),
        ];
    }

    private static LevelCapSite InstallBattle(byte[] cro, byte[] block)
    {
        uint battleHook = BattleHookOf(cro);
        LevelCapHookState state = GetBattleState(cro, out uint existing);
        if (state == LevelCapHookState.Applied)
        {
            uint installedTextEnd = CroTextEnd(cro);
            uint installedExecutableEnd = CroExecutablePaddingEnd(cro, installedTextEnd);
            if (!TryGetInstalledBlockLength(cro, existing, out int oldLength))
            {
                return new LevelCapSite(
                    "Battle.cro", false, false, existing, battleHook,
                    "the existing level-cap routine was found, but its table terminator is invalid");
            }

            // Older builds searched zero runs inside .text. In USUM the tail of .text
            // contains relocation placeholders, so those zero bytes are not a safe code cave.
            // A block already in executable page padding must also be relocation-free: a CRO
            // relocation target means the region belongs to the original module even when the
            // loader does not overwrite the bytes themselves.
            bool inExecutablePadding =
                existing >= installedTextEnd &&
                (long)existing + oldLength <= installedExecutableEnd;

            if (!CroRelocationMap.TryCreate(cro, out var relocationMap, out string relocationError))
            {
                return new LevelCapSite(
                    "Battle.cro", false, false, existing, battleHook,
                    "the CRO relocation table could not be validated: " + relocationError);
            }

            int relocationReferences = relocationMap.CountReferencesInRange(existing, oldLength);
            bool relocationSafe = relocationReferences == 0;

            if (!inExecutablePadding || !relocationSafe)
            {
                uint? migratedSpot = FindCroExecutablePadding(cro, block.Length, installedTextEnd);
                if (migratedSpot is not { } migratedAt)
                {
                    string unsafeReason = !inExecutablePadding
                        ? "is inside .text"
                        : $"overlaps {relocationReferences} CRO relocation reference(s)";

                    return new LevelCapSite(
                        "Battle.cro", false, false, existing, battleHook,
                        $"the installed block {unsafeReason} and no safe executable page padding is available");
                }

                // Clearing the old injected block restores the bytes that were blank before
                // Player Level Caps. Existing CRO relocation metadata is intentionally untouched.
                Array.Clear(cro, (int)existing, oldLength);
                block.CopyTo(cro, (int)migratedAt);
                WriteWord(cro, battleHook, BranchLink(battleHook, migratedAt + EntryBattle));
                WriteWord(cro, battleHook + 4, 0xE3500001);
                WriteWord(cro, battleHook + 8, 0x1A000004);

                string migrationReason = !inExecutablePadding
                    ? "migrated Player Level Caps out of .text"
                    : $"migrated Player Level Caps away from {relocationReferences} CRO relocation reference(s)";

                return new LevelCapSite(
                    "Battle.cro", true, true, migratedAt, battleHook,
                    $"{migrationReason}; {block.Length} bytes in safe executable page padding");
            }

            if (BlockEquals(cro, existing, block))
            {
                return new LevelCapSite(
                    "Battle.cro", true, false, existing, battleHook,
                    "EXP gain already uses this Player Level Caps table");
            }

            if (!CanReplaceInstalledBlock(cro, existing, oldLength, block.Length, installedExecutableEnd, out string why))
            {
                return new LevelCapSite(
                    "Battle.cro", false, false, existing, battleHook,
                    "the installed table cannot be resized safely: " + why);
            }

            ReplaceInstalledBlock(cro, existing, oldLength, block);
            return new LevelCapSite(
                "Battle.cro", true, true, existing, battleHook,
                $"existing Player Level Caps table updated to {block.Length} bytes");
        }

        if (state != LevelCapHookState.Stock)
        {
            WordsMatch(cro, battleHook, BattleOriginal, out string why);
            return new LevelCapSite(
                "Battle.cro", false, false, 0, battleHook,
                (string.IsNullOrWhiteSpace(why) ? "hook is neither stock nor this level-cap patch" : why) +
                " - this is not a supported USUM Battle.cro state");
        }

        uint textEnd = CroTextEnd(cro);
        uint? spot = FindCroExecutablePadding(cro, block.Length, textEnd);
        if (spot is not { } at)
        {
            return new LevelCapSite(
                "Battle.cro", false, false, 0, battleHook,
                $"no run of {block.Length} free bytes exists in the executable page padding after .text");
        }

        block.CopyTo(cro, (int)at);
        WriteWord(cro, battleHook, BranchLink(battleHook, at + EntryBattle));
        WriteWord(cro, battleHook + 4, 0xE3500001);
        WriteWord(cro, battleHook + 8, 0x1A000004);

        return new LevelCapSite(
            "Battle.cro", true, true, at, battleHook,
            $"{block.Length} bytes; EXP gain now asks the player level cap");
    }

    // USUM Expansion: the room of .text is shared with other routines, so the table goes in read-only data and word 11 loads its address
    // (ldr r5, [pc, #0x7C]) from a literal after the routine instead of computing it.
    private const int TableWord = 11, TableLiteral = PrologueSize;
    private const uint LoadTable = 0xE59F507C;

    private static bool HasSeparateTable(byte[] bin, uint at) =>
        TryReadWord(bin, at + (TableWord * 4), out uint word) && word == LoadTable &&
        TryReadWord(bin, at + TableLiteral, out uint table) && table >= UsumExpansionCode.Data && table < UsumExpansionCode.DataEnd;

    private static long TableStart(byte[] bin, uint at, int prologueSize) =>
        HasSeparateTable(bin, at) ? BitConverter.ToUInt32(bin, (int)at + TableLiteral) - UsumExpansionCode.CodeBase : (long)at + prologueSize;

    private static LevelCapSite InstallCandyExpanded(byte[] code, byte[] block)
    {
        uint candyHook = CandyHookOf(code);
        const uint at = UsumExpansionCode.Caps - UsumExpansionCode.CodeBase, data = UsumExpansionCode.Data - UsumExpansionCode.CodeBase;
        LevelCapSite Fail(string why) => new("code.bin", false, false, 0, candyHook, why);

        LevelCapHookState state = GetCandyState(code, out uint existing);
        if (state != LevelCapHookState.Stock && state != LevelCapHookState.Applied)
            return Fail("hook is neither stock nor this level-cap patch - this is not a supported USUM Expansion code.bin state");
        byte[] result = (byte[])code.Clone();
        if (state == LevelCapHookState.Applied)
        {
            if (!TryGetInstalledBlockLength(code, existing, out int length))
                return Fail("the existing level-cap routine was found, but its table terminator is invalid");
            if (HasSeparateTable(code, existing))
            {
                Array.Clear(result, (int)existing, PrologueSize + 4);
                Array.Clear(result, (int)TableStart(code, existing, PrologueSize), length - PrologueSize);
            }
            else
            {
                Array.Clear(result, (int)existing, length);
            }
        }

        byte[] routine = [.. block.AsSpan(0, PrologueSize), .. BitConverter.GetBytes((uint)UsumExpansionCode.Data)];
        WriteWord(routine, TableWord * 4, LoadTable);
        byte[] table = block[PrologueSize..];
        if (table.Length > UsumExpansionCode.DataEnd - UsumExpansionCode.Data)
            return Fail("the table does not fit in the read-only page");
        if (result.AsSpan((int)at, routine.Length).IndexOfAnyExcept((byte)0) >= 0 || result.AsSpan((int)data, table.Length).IndexOfAnyExcept((byte)0) >= 0)
            return Fail("the room left by USUM Expansion is already in use");
        routine.CopyTo(result, (int)at);
        table.CopyTo(result, (int)data);
        WriteWord(result, candyHook + 8, BranchLink(candyHook + 8, at + EntryCandy));
        bool changed = !result.AsSpan().SequenceEqual(code);
        result.CopyTo(code, 0);
        return new("code.bin", true, changed, at, candyHook + 8, changed
            ? $"{routine.Length + table.Length} bytes; Rare Candy now asks the player level cap (USUM Expansion)"
            : "Rare Candy already uses this Player Level Caps table");
    }

    private static LevelCapSite InstallCandy(byte[] code, byte[] block)
    {
        uint candyHook = CandyHookOf(code);
        if (UsumExpansionCode.Present(code))
            return InstallCandyExpanded(code, block);

        LevelCapHookState state = GetCandyState(code, out uint existing);
        if (state == LevelCapHookState.Applied)
        {
            uint installedTextEnd = CodeTextEnd(code);
            if (!TryGetInstalledBlockLength(code, existing, out int oldLength))
            {
                return new LevelCapSite(
                    "code.bin", false, false, existing, candyHook + 8,
                    "the existing level-cap routine was found, but its table terminator is invalid");
            }

            if (BlockEquals(code, existing, block))
            {
                return new LevelCapSite(
                    "code.bin", true, false, existing, candyHook + 8,
                    "Rare Candy already uses this Player Level Caps table");
            }

            if (!CanReplaceInstalledBlock(code, existing, oldLength, block.Length, installedTextEnd, out string why))
            {
                return new LevelCapSite(
                    "code.bin", false, false, existing, candyHook + 8,
                    "the installed table cannot be resized safely: " + why);
            }

            ReplaceInstalledBlock(code, existing, oldLength, block);
            return new LevelCapSite(
                "code.bin", true, true, existing, candyHook + 8,
                $"existing Player Level Caps table updated to {block.Length} bytes");
        }

        if (state != LevelCapHookState.Stock)
        {
            WordsMatch(code, candyHook, CandyOriginal, out string why);
            return new LevelCapSite(
                "code.bin", false, false, 0, candyHook,
                (string.IsNullOrWhiteSpace(why) ? "hook is neither stock nor this level-cap patch" : why) +
                " - this is not a supported USUM code.bin state");
        }

        uint textEnd = CodeTextEnd(code);
        uint? spot = FindFreeSpace(CodeTweaks3ds.Reserved(code), block.Length, textEnd, candyHook, 0);
        if (spot is not { } at)
        {
            return new LevelCapSite(
                "code.bin", false, false, 0, candyHook,
                $"no run of {block.Length} free bytes inside executable .text");
        }

        block.CopyTo(code, (int)at);
        WriteWord(code, candyHook + 8, BranchLink(candyHook + 8, at + EntryCandy));

        return new LevelCapSite(
            "code.bin", true, true, at, candyHook + 8,
            $"{block.Length} bytes; Rare Candy now asks the player level cap");
    }

    private static uint CroTextEnd(byte[] cro)
    {
        if (cro.Length < 0xD0 || BitConverter.ToUInt32(cro, 0x80) != 0x304F5243)
            return 0;

        uint segTable = BitConverter.ToUInt32(cro, 0xC8);
        uint segCount = BitConverter.ToUInt32(cro, 0xCC);
        for (uint i = 0; i < segCount; i++)
        {
            long e = segTable + (i * 12);
            if (e < 0 || e + 12 > cro.Length)
                break;

            if (BitConverter.ToUInt32(cro, (int)e + 8) != 0)
                continue;

            uint off = BitConverter.ToUInt32(cro, (int)e);
            uint size = BitConverter.ToUInt32(cro, (int)e + 4);
            if (off != 0 && size != 0 && off + size <= cro.Length)
                return off + size;
        }

        return 0;
    }

    private static uint CroExecutablePaddingEnd(byte[] cro, uint textEnd)
    {
        if (textEnd == 0 || textEnd >= (uint)cro.Length)
            return textEnd;

        uint pageEnd = (textEnd + 0xFFFu) & ~0xFFFu;
        if (pageEnd < textEnd || pageEnd > (uint)cro.Length)
            pageEnd = (uint)cro.Length;

        // Do not cross into another file-backed segment if a non-standard CRO
        // starts one before the end of the current executable page.
        if (cro.Length >= 0xD0 && BitConverter.ToUInt32(cro, 0x80) == 0x304F5243)
        {
            uint segTable = BitConverter.ToUInt32(cro, 0xC8);
            uint segCount = BitConverter.ToUInt32(cro, 0xCC);
            for (uint i = 0; i < segCount; i++)
            {
                long e = segTable + (i * 12L);
                if (e < 0 || e + 12 > cro.Length)
                    break;

                uint off = BitConverter.ToUInt32(cro, (int)e);
                uint size = BitConverter.ToUInt32(cro, (int)e + 4);
                uint type = BitConverter.ToUInt32(cro, (int)e + 8);
                if (type == 3 || size == 0 || off <= textEnd)
                    continue;

                if (off < pageEnd)
                    pageEnd = off;
            }
        }

        return pageEnd;
    }

    private static uint? FindCroExecutablePadding(byte[] cro, int need, uint textEnd)
    {
        if (!CroCodeAllocator.TryCreate(cro, out var allocator, out _))
            return null;

        // Fail closed if the legacy helper and the allocator disagree about where .text ends.
        // Once all CRO callers use CroCodeAllocator directly, this compatibility check can go.
        if (allocator.CodeEnd != textEnd)
            return null;

        CroCodeGrant grant = allocator.Allocate(need, "Player Level Caps");
        return grant.Success ? grant.Offset : null;
    }

    private static uint CodeTextEnd(byte[] code)
    {
        const long MinPadding = 0x100;

        for (long page = 0x1000; page < code.Length; page += 0x1000)
        {
            if (code[page] == 0)
                continue;

            long i = page - 1;
            while (i >= 0 && code[i] == 0)
                i--;

            if (page - (i + 1) >= MinPadding)
                return (uint)page;
        }

        return (uint)code.Length;
    }

    private static uint? FindFreeSpace(byte[] bin, int need, uint limit, uint after, uint preferredEnd)
    {
        if (limit == 0 || limit > bin.Length)
            return null;

        int want = (need + 3) & ~3;
        var runs = new List<(uint Start, uint End)>();
        long runStart = -1;

        for (long i = 0; i <= limit; i++)
        {
            if (i < limit && bin[i] == 0)
            {
                if (runStart < 0)
                    runStart = i;
                continue;
            }

            if (runStart >= 0)
            {
                long start = (runStart + 3) & ~3L;
                if (start > after && i - start >= want)
                    runs.Add(((uint)start, (uint)i));
            }

            runStart = -1;
        }

        if (runs.Count == 0)
            return null;

        foreach (var r in runs)
        {
            if (EndsFunction(bin, r.Start))
                return r.Start;
        }

        foreach (var r in runs)
        {
            if (r.End == preferredEnd)
                return r.Start;
        }

        foreach (var r in runs)
        {
            if ((r.End & 0xFFF) == 0)
                return r.Start;
        }

        return runs.OrderByDescending(r => r.End - r.Start).First().Start;
    }

    private static bool TryGetInstalledBlockLength(
        byte[] bin,
        uint at,
        out int length)
    {
        length = 0;

        if (!TryGetInstalledTableFormat(
                bin,
                at,
                out InstalledTableFormat format,
                out int prologueSize,
                out int entrySize))
        {
            return false;
        }

        long tableStart = TableStart(bin, at, prologueSize);

        if (tableStart < 0 ||
            tableStart + entrySize > bin.Length)
        {
            return false;
        }

        for (int i = 0;
             i <= LevelCapTable.MaxEntries;
             i++)
        {
            long pos =
                tableStart +
                (i * entrySize);

            if (pos + entrySize > bin.Length)
                return false;

            int p =
                checked((int)pos);

            bool sentinel;

            if (format == InstalledTableFormat.CurrentMixed)
            {
                byte rawKind =
                    bin[p];

                byte cap =
                    bin[p + 1];

                ushort argument0 =
                    BitConverter.ToUInt16(
                        bin,
                        p + 2);

                ushort argument1 =
                    BitConverter.ToUInt16(
                        bin,
                        p + 4);

                sentinel =
                    rawKind == 0xFF &&
                    cap == LevelCapTable.HardCeiling &&
                    argument0 == 0 &&
                    argument1 == 0;

                if (!sentinel)
                {
                    var kind =
                        (LevelCapConditionKind)rawKind;

                    if (cap is 0 or > LevelCapTable.HardCeiling)
                        return false;

                    if (kind == LevelCapConditionKind.EventFlagSet)
                    {
                        if (argument0 >= LevelCapTable.EventFlagByteCount ||
                            argument1 is 0 or > 0x00FF)
                        {
                            return false;
                        }
                    }
                    else if (kind == LevelCapConditionKind.EventWorkAtLeast)
                    {
                        if (argument0 >= LevelCapTable.EventWorkCount ||
                            argument1 == 0)
                        {
                            return false;
                        }
                    }
                    else
                    {
                        return false;
                    }
                }
            }
            else
            {
                ushort offset;
                byte mask;
                byte cap;

                if (format == InstalledTableFormat.LegacyV1)
                {
                    offset =
                        bin[p];

                    mask =
                        bin[p + 1];

                    cap =
                        bin[p + 2];
                }
                else
                {
                    offset =
                        BitConverter.ToUInt16(
                            bin,
                            p);

                    mask =
                        bin[p + 2];

                    cap =
                        bin[p + 3];
                }

                sentinel =
                    offset == 0 &&
                    mask == 0 &&
                    cap == LevelCapTable.HardCeiling;

                if (!sentinel &&
                    (cap is 0 or > LevelCapTable.HardCeiling ||
                     mask == 0))
                {
                    return false;
                }
            }

            if (sentinel)
            {
                length =
                    prologueSize +
                    ((i + 1) * entrySize);

                return i != 0;
            }
        }

        return false;
    }
    private static bool BlockEquals(byte[] bin, uint at, byte[] block)
    {
        if ((long)at + block.Length > bin.Length)
            return false;

        return bin.AsSpan((int)at, block.Length).SequenceEqual(block);
    }

    private static bool CanReplaceInstalledBlock(
        byte[] bin,
        uint at,
        int oldLength,
        int newLength,
        uint limit,
        out string why)
    {
        why = string.Empty;

        long newEnd = (long)at + newLength;
        if (newEnd > bin.Length || newEnd > limit)
        {
            why = "the new block would extend past executable .text";
            return false;
        }

        if (newLength <= oldLength)
            return true;

        long extensionStart = (long)at + oldLength;
        for (long i = extensionStart; i < newEnd; i++)
        {
            if (bin[(int)i] != 0)
            {
                why = $"byte 0x{i:X} after the current block is already in use";
                return false;
            }
        }

        return true;
    }

    private static void ReplaceInstalledBlock(byte[] bin, uint at, int oldLength, byte[] block)
    {
        int clear = Math.Max(oldLength, block.Length);
        Array.Clear(bin, (int)at, clear);
        block.CopyTo(bin, (int)at);
    }

    private static bool EndsFunction(byte[] bin, uint at)
    {
        if (at < 4)
            return false;

        uint w = BitConverter.ToUInt32(bin, (int)at - 4);
        if (w == 0xE12FFF1E || w == 0xE1A0F00E)
            return true;

        return (w & 0x0FFF8000) == 0x08BD8000;
    }

    private static bool InstalledRoutineMatches(
        byte[] bin,
        uint at) =>
        RoutineMatches(
            bin,
            at) ||
        DirectFlagRoutineMatches(
            bin,
            at) ||
        LegacyRoutineMatches(
            bin,
            at);

    private static bool TryGetInstalledTableFormat(
        byte[] bin,
        uint at,
        out InstalledTableFormat format,
        out int prologueSize,
        out int entrySize)
    {
        if (RoutineMatches(
                bin,
                at))
        {
            format =
                InstalledTableFormat.CurrentMixed;

            prologueSize =
                PrologueSize;

            entrySize =
                LevelCapTable.EntrySize;

            return true;
        }

        if (DirectFlagRoutineMatches(
                bin,
                at))
        {
            format =
                InstalledTableFormat.DirectFlagsV2;

            prologueSize =
                DirectFlagPrologueSize;

            entrySize =
                4;

            return true;
        }

        if (LegacyRoutineMatches(
                bin,
                at))
        {
            format =
                InstalledTableFormat.LegacyV1;

            prologueSize =
                LegacyPrologueSize;

            entrySize =
                3;

            return true;
        }

        format =
            default;

        prologueSize = 0;
        entrySize = 0;

        return false;
    }

    private static bool RoutineMatches(
        byte[] bin,
        uint at)
    {
        return RoutineMatches(bin, at, Routine) || RoutineMatches(bin, at, SunMoonRoutine);
    }

    private static bool RoutineMatches(byte[] bin, uint at, uint[] routine)
    {
        if ((long)at >
            bin.Length -
            (routine.Length * 4L))
        {
            return false;
        }

        for (int i = 0;
             i < routine.Length;
             i++)
        {
            if (BitConverter.ToUInt32(
                    bin,
                    checked((int)at) +
                    (i * 4)) != routine[i] &&
                !(i == TableWord && HasSeparateTable(bin, at)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool DirectFlagRoutineMatches(
        byte[] bin,
        uint at)
    {
        if ((long)at >
            bin.Length -
            (DirectFlagRoutine.Length * 4L))
        {
            return false;
        }

        for (int i = 0;
             i < DirectFlagRoutine.Length;
             i++)
        {
            uint got =
                BitConverter.ToUInt32(
                    bin,
                    checked((int)at) +
                    (i * 4));

            if (got == DirectFlagRoutine[i])
                continue;

            if (i == DirectFlagRoutine.Length - 1 &&
                got == PreviousDirectFlagBase)
            {
                continue;
            }

            return false;
        }

        return true;
    }

    private static bool LegacyRoutineMatches(
        byte[] bin,
        uint at)
    {
        if ((long)at >
            bin.Length -
            (LegacyRoutine.Length * 4L))
        {
            return false;
        }

        for (int i = 0;
             i < LegacyRoutine.Length;
             i++)
        {
            if (BitConverter.ToUInt32(
                    bin,
                    checked((int)at) +
                    (i * 4)) != LegacyRoutine[i])
            {
                return false;
            }
        }

        return true;
    }
    private static bool WordsMatch(byte[] bin, uint at, uint[] expected, out string why)
    {
        why = string.Empty;
        if ((long)at > bin.Length - (expected.Length * 4L))
        {
            why = $"0x{at:X6} is past the end of the file";
            return false;
        }

        for (int i = 0; i < expected.Length; i++)
        {
            uint got = BitConverter.ToUInt32(bin, (int)at + (i * 4));
            if (got == expected[i])
                continue;

            why = $"0x{at + (i * 4):X6} holds {got:X8}, expected {expected[i]:X8}";
            return false;
        }

        return true;
    }

    private static bool TryReadWord(byte[] bin, uint at, out uint value)
    {
        value = 0;
        if ((long)at > bin.Length - 4L)
            return false;

        value = BitConverter.ToUInt32(bin, (int)at);
        return true;
    }

    private static bool IsBranchLink(uint word) => (word & 0xFF000000) == 0xEB000000;

    private static bool TryDecodeBranchTarget(uint from, uint word, out uint target)
    {
        target = 0;
        if (!IsBranchLink(word))
            return false;

        int imm24 = (int)(word & 0x00FFFFFF);
        if ((imm24 & 0x00800000) != 0)
            imm24 |= unchecked((int)0xFF000000);

        long decoded = (long)from + 8 + ((long)imm24 << 2);
        if (decoded < 0 || decoded > uint.MaxValue)
            return false;

        target = (uint)decoded;
        return true;
    }

    private static uint BranchLink(uint from, uint to)
    {
        long delta = (long)to - (from + 8L);
        if ((delta & 3) != 0)
            throw new InvalidOperationException("ARM branch target is not 4-byte aligned.");

        long words = delta >> 2;
        if (words < -0x800000 || words > 0x7FFFFF)
            throw new InvalidOperationException("ARM branch target is outside BL range.");

        return 0xEB000000u | ((uint)words & 0x00FFFFFF);
    }

    private static void WriteWord(byte[] bin, uint at, uint word) =>
        BitConverter.GetBytes(word).CopyTo(bin, (int)at);
}
