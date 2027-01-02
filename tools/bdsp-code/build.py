# Changes to the program of Brilliant Diamond and Shining Pearl 1.3.0 that need code of their own: writes pk3DS.Core/BDSP/Code.json, which says
# for each game which instruction goes where and which one was there. Needs keystone-engine; the extractions are only read.
#   python -I build.py <folder with ExeFS of BD> <folder with ExeFS of SP> ../../pk3DS.Core/BDSP/Code.json
# The new code goes in the static constructor of DebugViewTable, a table of the developers (540 KB of instructions) that nothing in the game runs.
# Every address was measured in each game: (Brilliant Diamond, Shining Pearl).
import sys, re, json, struct
from keystone import Ks, KS_ARCH_ARM64, KS_MODE_LITTLE_ENDIAN

FUNCTIONS = {
    'SysFlag': (0x2ccaad0, 0x1e03ca0),
    'Badges': (0x2ccb060, 0x1e04230),
    'Member': (0x1fd9c40, 0x243b100),
    'MinExp': (0x1f755a0, 0x23d6a60),
    'Merge': (0x18f8a40, 0x1d479a0),
    'IsUseSpray': (0x1aeb720, 0x1f540a0),
    'SetSpray': (0x1aeb7e0, 0x1f54160),
    'SprayData': (0x2cf2840, 0x238dd50),
    'SubItem': (0x1aea450, 0x1f52dd0),
    'ItemId': (0x1ca61f0, 0x210eb70),
    'GetFlag': (0x2cca680, 0x1e03850),
    'SetFlag': (0x2cca760, 0x1e03930),
    'ShopMessage': (0x1d434e0, 0x21abe60),        # w1 = row of the table of messages, w2 = kind of shop, w3 = number of a special shop
    'ShopAdd': (0x1d4a020, 0x21b29a0),
    'Remindable': (0x2047aa0, 0x2494730),
    'AddMove': (0x2047370, 0x2494000),
    'MoveIndex': (0x2045f30, 0x2492bc0),
    'SetMove': (0x20464e0, 0x2493170),
    'SetName': (0x2048e90, 0x2495b20),
    'DefaultName': (0x2045d30, 0x24929c0),
    'IsEmpty': (0x26f3810, 0x2913420),
    'Events': (0x2c3d4d0, 0x1b000c0),
    'ItemSetup': (0x1d916b0, 0x21fa030),
    'OpenMoves': (0x1dd3d80, 0x223c700),
    'New': (0x2afc50, 0x9aea0),
    'Init': (0x2afad0, 0x9ad20),
    'Barrier': (0x2afa20, 0x9ac70),
    'ParamCtor': (0x1ebee30, 0x2306490),
    'ListAdd': (0x2a3c680, 0x2b8b830),
    'StateCtor': (0x19aeef0, 0x1e17870),
    'Instance': (0x2322450, 0x26d3e90),
    'Window': (0x1cf9f20, 0x21628a0),
    'Action2': (0x263da10, 0x28aa920),
    'Action1': (0x253deb0, 0x28172f0),
    'IsRare': (0x204a500, 0x2497190),
    'Species': (0x2044240, 0x2490ed0),
    'UgPoke': (0x1b1b540, 0x1f83ec0),
    'Rnd': (0x204a690, 0x2497320),
    'ParamOf': (0x2054fe0, 0x24a1c70),
    'NotRare': (0x204a7f0, 0x2497480),
    'MemberConst': (0x2053420, 0x24a00b0),
    'MemberOf': (0x20556f0, 0x24a2380),
    'GetItem': (0x2049660, 0x24962f0),
    'SetItem': (0x2049680, 0x2496310),
    'AddItem': (0x1aea3a0, 0x1f52d20),
    'BattleMoveType': (0x1f72b20, 0x23d3fe0),
    'MoveType': (0x20533a0, 0x24a0030),
    'Origin': (0x1fdd5c0, 0x243ea80),
    'HiddenType': (0x204b950, 0x24985e0),
    'EngineCall': (0x2afa60, 0x9acb0),
    'SetSysFlag': (0x2ccab40, 0x1e03d10),
    'ButtonHeld': (0x1e4e490, 0x22b6e10),
    'TrainerData': (0x2cc1530, 0x1c2b210),
    'TrainerTeam': (0x2cc16b0, 0x1c2b390),
    'Range': (0x26941e0, 0x28cb8f0),
    'Party': (0x2ce2b50, 0x237e030),
    'RecoverAll': (0x2057880, 0x24a4510),
    'IsUnderground': (0x17da4e0, 0x1c0d770),
    'IsNull': (0x204c9d0, 0x2499660),
    'IsEgg': (0x2049370, 0x2496000),
    'Hp': (0x2043970, 0x2490600),
    'ItemCount': (0x1ca5cc0, 0x210e640),
}
SLOTS = {
    'SprayBusy': (0x4bad2f8, 0x4bd39a0),      # the name of a text of the Bag: SS_bag_111
    'SprayOff': (0x4b93598, 0x4bba260),       # DP_menu_msg2_2255_01, which the Bag does not have: ours is added to it
    'StateToken': (0x4c29e78, 0x4b99ff8),
    'State': (0x4c29e80, 0x4b9a000),
    'MovesToken': (0x4c2afe8, 0x4b9b328),
    'Action2Class': (0x4b7be98, 0x4b9b310),
    'Action2Method': (0x4c2aff8, 0x4b9b338),
    'Action2Info': (0x4b7bea8, 0x4b9b320),
    'InstanceInfo': (0x4b762a0, 0x4b99b60),
    'WindowInfo': (0x4b7be90, 0x4b9b340),
    'CandyToken': (0x4bad440, 0x4bd3ae8),
    'Action1Class': (0x4b79598, 0x4b99f28),
    'Action1Method': (0x4bad458, 0x4bd3b00),
    'Action1Info': (0x4b795a8, 0x4b99f38),
    'Buttons': (0x4b7a2d8, 0x4b98aa0),
    'Healed': (0x4b82870, 0x4b9b5e0),         # dp_scenario3, the name of a file: the Bag has no text with it, so ours is added to it
    'SetTimeScale': (0x3b48119, 0x3a9c29d),   # a name of the engine, not a slot: UnityEngine.Time::set_timeScale
}
PLACES = {
    'SprayCount': (0x1aebad0, 0x1f54450),
    'SprayKind': (0x1bde7f0, 0x2047170),
    'SprayUse': (0x1bde854, 0x20471d4),
    'SpraySays': (0x1bde898, 0x2047218),
    'SpraySet': (0x1bdf004, 0x2047984),
    'SprayItem': (0x1bdf020, 0x20479a0),
    'RollStart': (0x2053990, 0x24a0620),
    'RollLoopA': (0x20539ec, 0x24a067c),
    'RollLoopB': (0x2053a00, 0x24a0690),
    'EggRolls': (0x2050888, 0x249d518),
    'ExpMerge': (0x18f8590, 0x1d474f0),
    'CandyMax': (0x185cc00, 0x1cabb60),
    'CandyLevel': (0x1c5ad80, 0x20c3700),
    'UseItem': (0x185eb84, 0x1cadae4),
    'MenuAdd': (0x19fa0c4, 0x1e62a44),
    'MenuChosen': (0x19fbf7c, 0x1e648fc),
    'MenuEnd': (0x19fc0fc, 0x1e64a7c),
    'KeyboardOpen': (0x2c6a8ac, 0x1b2d49c),
    'TypedHook': (0x19aef20, 0x1e178a0),
    'TypedYes': (0x19aef24, 0x1e178a4),
    'TypedNo': (0x19aef4c, 0x1e178cc),
    'TypedEnd': (0x19aef9c, 0x1e1791c),
    'UgShown': (0x18d37cc, 0x1d2272c),
    'MainRun': (0x187d810, 0x1ccc770),
    'MainRunGoesOn': (0x187d814, 0x1ccc774),
    'BattleGone': (0x187cc90, 0x1ccbbf0),
    'BattleGoneGoesOn': (0x187cc94, 0x1ccbbf4),
    'BattleParty': (0x187f360, 0x1cce2c0),
    'ButtonType': (0x1d2bae4, 0x2194464),
    'SummaryType': (0x1da02c4, 0x2208c44),
    'BoxType': (0x1cb18f8, 0x211a278),
    'CureKind': (0x1bde7ec, 0x204716c),
    'CureWhere': (0x1bde824, 0x20471a4),
    'CureUse': (0x1bde858, 0x20471d8),
    'CureSays': (0x1bde89c, 0x204721c),
    'BagSays': (0x1bdeedc, 0x204785c),
    'OneTrainer': (0x2c50100, 0x1b12cf0),
    'TeamOf': (0x2cc1b9c, 0x1c2b87c),
    'ExpDivisorLow': (0x18f7df4, 0x1d46d54),
    'ExpDivisorHigh': (0x18f7df8, 0x1d46d58),
    'ExpDivide': (0x18f7e00, 0x1d46d60),
    'ShopRoom': (0x1846734, 0x1c95694),
    'BuyRoom': (0x1d48ed8, 0x21b1858),
    'BuyRefused': (0x1d491b4, 0x21b1b34),
    'Bought': (0x1d49e90, 0x21b2810),
    'CandyOwned': (0x185cd08, 0x1cabc68),
    'CandyMany': (0x185cf20, 0x1cabe80),
    'Free': (0x1b2ad30, 0x1f936b0),
}
FREE_AT = 0x40000         # far from the start of that constructor
MOVES, NAME = 112, 113    # the two new rows of the menu, after the 112 of the game
# One of each: the row of the table of messages that is added, the first flag (the game uses up to 1756 of its 4000) and where each kind of shop starts.
SINGLE = dict(BOUGHT=26, FIRSTMARK=2000, SPECIAL=128, POINTS=320, MARKS=512, MARKBYTES=2048, ITEMWORDS=58, ITEMBYTES=232)
ADR = 0x00ADD000
REPEL = 125               # the Endless Repel: a pocket for power-ups that the game never gives
CURE = 123                # the Endless Cure: another of them
MAX_REPEL, FOREVER = 77, 0x7FFF    # what is kept while it is on; no repellent of the game has that many steps, and the counter has a sign
SECOND = 0x3C             # the second Pokemon of a team, in its row
MAGIC = 0x7D52            # what tells our use of the keyboard from the one of the scripts

# {F.x} is a function, {P.x} a place, {S.x:reg} loads the address kept in a slot of the game.
CODE = {
'Repel': ('SprayKind bl kind; SprayUse bl repel; SpraySays bl says; SpraySet bl start; SprayItem bl kept; SprayCount bl count', """
kind:                               // w8 = the object chosen in the Bag: the Endless Repel is a repellent too
    mov w9, #{REPEL}
    cmp w8, #79
    ccmp w8, w9, #4, ne
    ret
repel:                              // w20 = the object: is another repellent active? The endless one is turned off, or takes the place of any other
    stp x29, x30, [sp, #-0x10]!
    mov x29, sp
    and w8, w20, #0xffff
    cmp w8, #{REPEL}
    b.eq 1f
    bl {F.IsUseSpray}
    b 2f
1:  sub sp, sp, #0x60
    mov x8, sp
    mov x0, xzr
    bl {F.SprayData}
    ldrh w8, [sp, #0x4a]
    add sp, sp, #0x60
    mov w9, #{FOREVER}
    cmp w8, w9
    mov w0, wzr
    b.ne 2f
    mov w1, wzr
    mov x2, xzr
    bl {F.SetSpray}
    mov w0, #1
2:  ldp x29, x30, [sp], #0x10
    ret
says:                               // x21 + 0x18 = the object: the Bag says that it was turned off, or that another one is still active
    stp x29, x30, [sp, #-0x10]!
    mov x29, sp
    ldr x0, [x21, #0x18]
    mov x1, xzr
    bl {F.ItemId}
    {S.SprayBusy:x9}
    {S.SprayOff:x8}
    and w10, w0, #0xffff
    cmp w10, #{REPEL}
    csel x8, x8, x9, eq
    ldp x29, x30, [sp], #0x10
    ret
start:                              // w0 = the object, w1 = its steps
    and w8, w0, #0xffff
    cmp w8, #{REPEL}
    b.ne 1f
    mov w0, #{MAX_REPEL}
    mov w1, #{FOREVER}
1:  b {F.SetSpray}
kept:                               // w0 = the object, w1 = how many are used up
    and w8, w0, #0xffff
    cmp w8, #{REPEL}
    csel w1, wzr, w1, eq
    b {F.SubItem}
count:                              // w8 = steps left, w19 = steps taken
    mov w9, #{FOREVER}
    cmp w8, w9
    sub w8, w8, w19
    csel w8, w9, w8, eq
    ret
"""),
'Caps': ('ExpMerge bl exp; CandyMax bl candy; CandyLevel bl level', """
cap:                                // w0 = the highest level now: by badges, and none after the League
    stp x29, x30, [sp, #-0x10]!
    mov x29, sp
    mov w0, #5
    mov x1, xzr
    bl {F.SysFlag}
    tbnz w0, #0, 1f
    mov x0, xzr
    bl {F.Badges}
    mov w8, #8
    cmp w0, w8
    csel w0, w0, w8, lo
    adr x8, table
    ldrb w0, [x8, w0, uxtw]
    b 2f
1:  mov w0, #100
2:  ldp x29, x30, [sp], #0x10
    ret
table:
    .word 0x64646464
    .word 0x64646464
    .word 0x00000064

exp:                                // x0 = experience of the battle, x1 = &experience of this opponent, x24 = &team
    stp x29, x30, [sp, #-0x60]!
    mov x29, sp
    stp x19, x20, [sp, #0x10]
    stp x21, x22, [sp, #0x20]
    stp x23, x25, [sp, #0x30]
    stp x0, x1, [sp, #0x40]
    bl cap
    mov w19, w0
    cmp w19, #100
    b.hs 9f
    ldp x20, x21, [sp, #0x40]
    ldr x20, [x20, #0x10]
    ldr x21, [x21]
    ldr x21, [x21, #0x10]
    ldr x22, [x24]
    mov w23, wzr
1:  ldrb w8, [x22, #0x18]
    cmp w23, w8
    b.hs 9f
    ldr w8, [x21, #0x18]
    cmp w23, w8
    b.hs 9f
    mov x0, x22
    mov w1, w23
    mov x2, xzr
    bl {F.Member}
    mov x25, x0
    ldr x8, [x25, #0x10]
    ldrb w9, [x8, #0x2e]
    mov w0, wzr
    cmp w9, w19
    b.hs 2f
    ldrh w0, [x8, #0x20]
    ldrb w1, [x25, #0x3d]
    mov w2, w19
    mov x3, xzr
    bl {F.MinExp}
    ldr x8, [x25, #0x10]
    ldr w9, [x8, #0x1c]
    subs w0, w0, w9
    csel w0, wzr, w0, lo
    add x8, x20, x23, lsl #3
    ldr x8, [x8, #0x20]
    ldr w8, [x8, #0x10]
    subs w0, w0, w8
    csel w0, wzr, w0, lo
2:  add x9, x21, x23, lsl #3
    ldr x9, [x9, #0x20]
    ldr w8, [x9, #0x10]
    cmp w8, w0
    csel w8, w8, w0, ls
    str w8, [x9, #0x10]
    add w23, w23, #1
    b 1b
9:  ldp x0, x1, [sp, #0x40]
    ldp x23, x25, [sp, #0x30]
    ldp x21, x22, [sp, #0x20]
    ldp x19, x20, [sp, #0x10]
    ldp x29, x30, [sp], #0x60
    b {F.Merge}

candy:                              // how far a Rare Candy goes: w25, from the level in w22
    stp x29, x30, [sp, #-0x10]!
    mov x29, sp
    bl cap
    cmp w0, w22
    csel w25, w0, w22, hs
    mov x0, xzr
    ldp x29, x30, [sp], #0x10
    ret

level:                              // w8 = level, w20 = levels to go up; "higher" when there are none left
    stp x29, x30, [sp, #-0x20]!
    mov x29, sp
    str x8, [sp, #0x10]
    bl cap
    ldr x8, [sp, #0x10]
    ldp x29, x30, [sp], #0x20
    sub w9, w0, w8
    cmp w20, w9
    csel w20, w20, w9, lo
    sub w9, w0, #1
    cmp w8, w9
    ret
"""),
'Menu': ('MenuAdd bl add; MenuChosen b chosen; TypedHook b typed', """
add:                                // after the last option of the game: x20 = class slot, x21 = list, x22 = &item of the team, x28 = method slot
    stp x29, x30, [sp, #-0x20]!
    mov x29, sp
    bl {F.ListAdd}
wantmoves:
    nop
    ldr x0, [x22]
    ldr x0, [x0, #0xa8]
    ldr x0, [x0, #0x10]
    mov x1, xzr
    bl {F.Remindable}
    cbz x0, wantname
    ldr w8, [x0, #0x18]
    cbz w8, wantname
    mov w0, #{MOVES}
    bl option
wantname:
    nop
    mov w0, #{NAME}
    bl option
1:  ldp x29, x30, [sp], #0x20
    ret
option:                             // w0 = row of the menu
    stp x29, x30, [sp, #-0x20]!
    mov x29, sp
    str w0, [sp, #0x18]
    ldr x0, [x20]
    bl {F.New}
    str x0, [sp, #0x10]
    mov x1, xzr
    bl {F.ParamCtor}
    ldr x1, [sp, #0x10]
    ldr w8, [sp, #0x18]
    str w8, [x1, #0x10]
    mov x0, x21
    ldr x2, [x28]
    ldp x29, x30, [sp], #0x20
    b {F.ListAdd}

chosen:                             // w9 = row, x19 = the menu that was open
    cmp w9, #{MOVES}
    b.eq 1f
    cmp w9, #{NAME}
    b.eq 2f
    sub w9, w9, #0x23
    b {P.MenuChosen}+4
1:  ldr x0, [x19, #0x20]
    bl moves
    b {P.MenuEnd}
2:  ldr x0, [x19, #0x20]
    bl name
    b {P.MenuEnd}

state:                              // x0 = item of the team, w1 = number to keep: an object of the game with its Pokemon (+10), the number (+18) and the item (+20)
    stp x29, x30, [sp, #-0x20]!
    mov x29, sp
    stp x19, x20, [sp, #0x10]
    mov x19, x0
    mov w20, w1
    {S.StateToken:x8}
    ldr w0, [x8]
    bl {F.Init}
    {S.State:x8}
    ldr x0, [x8]
    bl {F.New}
    str w20, [x0, #0x18]
    mov x20, x0
    mov x1, xzr
    bl {F.StateCtor}
    movn w8, #{MAGIC}
    str w8, [x20, #0x1c]
    str x19, [x20, #0x20]
    add x0, x20, #0x20
    mov x1, x19
    bl {F.Barrier}
    ldr x1, [x19, #0xa8]
    ldr x1, [x1, #0x10]
    str x1, [x20, #0x10]
    add x0, x20, #0x10
    bl {F.Barrier}
    mov x0, x20
    ldp x19, x20, [sp, #0x10]
    ldp x29, x30, [sp], #0x20
    ret

moves:                              // x0 = item of the team
    stp x29, x30, [sp, #-0x10]!
    mov x29, sp
    mov w1, wzr
    bl state
    mov w1, wzr
    mov w2, wzr
    adr x3, picked
    adr x4, closed
    ldp x29, x30, [sp], #0x10
open:                               // x0 = state, w1 = 0 remember / 2 learn, w2 = move, x3 = what to do with the choice, x4 = and once it is closed
    stp x29, x30, [sp, #-0x70]!
    mov x29, sp
    stp x19, x20, [sp, #0x10]
    stp x21, x22, [sp, #0x20]
    str x23, [sp, #0x30]
    mov x19, x0
    mov x20, x3
    mov x23, x4
    mov w21, w1
    mov w22, w2
    {S.MovesToken:x8}
    ldr w0, [x8]
    bl {F.Init}
    {S.CandyToken:x8}
    ldr w0, [x8]
    bl {F.Init}
    {S.Action2Class:x8}
    ldr x0, [x8]
    bl {F.New}
    str x0, [sp, #0x38]
    mov x1, x19
    {S.Action2Method:x8}
    ldr x2, [x8]
    {S.Action2Info:x8}
    ldr x3, [x8]
    bl {F.Action2}
    ldr x9, [sp, #0x38]
    str x20, [x9, #0x10]
    ldr x8, [x19, #0x10]
    mov w10, #1
    stp w21, w10, [sp, #0x40]
    str x8, [sp, #0x48]
    stp w22, wzr, [sp, #0x50]
    str x9, [sp, #0x58]
    {S.InstanceInfo:x8}
    ldr x0, [x8]
    bl {F.Instance}
    {S.WindowInfo:x8}
    ldr x2, [x8]
    mov w1, #0x12
    bl {F.Window}
    mov x20, x0
    cbz x23, 1f
    {S.Action1Class:x8}
    ldr x0, [x8]
    bl {F.New}
    str x0, [sp, #0x38]
    mov x1, x19
    {S.Action1Method:x8}
    ldr x2, [x8]
    {S.Action1Info:x8}
    ldr x3, [x8]
    bl {F.Action1}
    ldr x1, [sp, #0x38]
    str x23, [x1, #0x10]
    str x1, [x20, #0x50]
    add x0, x20, #0x50
    bl {F.Barrier}
1:  mov x0, x20
    add x1, sp, #0x40
    mov x2, xzr
    bl {F.OpenMoves}
    ldr x23, [sp, #0x30]
    ldp x21, x22, [sp, #0x20]
    ldp x19, x20, [sp, #0x10]
    ldp x29, x30, [sp], #0x70
    ret

picked:                             // w1 = the move to remember, or 0
    str w1, [x0, #0x18]
    ret

closed:                             // the first screen is gone: learn it, or ask which one to forget
    ldr w1, [x0, #0x18]
    cbz w1, 2f
    stp x29, x30, [sp, #-0x20]!
    mov x29, sp
    str x19, [sp, #0x10]
    mov x19, x0
    ldr x0, [x19, #0x10]
    mov x2, xzr
    bl {F.AddMove}
    cmp w0, #1
    b.ne 1f
    mov x0, x19
    mov w1, #2
    ldr w2, [x19, #0x18]
    adr x3, replace
    mov x4, xzr
    bl open
1:  ldr x19, [sp, #0x10]
    ldp x29, x30, [sp], #0x20
2:  ret

replace:                            // w1 = the new move, or 0; w2 = the one to forget
    cbz w1, 2f
    stp x29, x30, [sp, #-0x20]!
    mov x29, sp
    stp x19, x20, [sp, #0x10]
    mov w20, w1
    ldr x19, [x0, #0x10]
    mov x0, x19
    mov w1, w2
    mov x2, xzr
    bl {F.MoveIndex}
    cmp w0, #3
    b.hi 1f
    mov w1, w0
    mov x0, x19
    mov w2, w20
    mov x3, xzr
    bl {F.SetMove}
1:  ldp x19, x20, [sp, #0x10]
    ldp x29, x30, [sp], #0x20
2:  ret

name:                               // x0 = item of the team: the keyboard of the Name Rater, from the middle of its command
    stp x29, x30, [sp, #-0x20]!
    mov x29, sp
    movn w1, #0
    bl state
    str x0, [sp, #0x10]
    mov x0, xzr
    bl {F.Events}
    mov x9, x0
    ldr x10, [sp, #0x10]
    ldp x29, x30, [sp], #0x20
    str x25, [sp, #-0x50]!
    stp x24, x23, [sp, #0x10]
    stp x22, x21, [sp, #0x20]
    stp x20, x19, [sp, #0x30]
    stp x29, x30, [sp, #0x40]
    add x29, sp, #0x40
    mov x19, x9
    mov x20, x10
    ldr x0, [x20, #0x10]
    b {P.KeyboardOpen}

typed:                              // w1 = accepted, x20 = the text, x19 = the state
    ldr w8, [x19, #0x1c]
    movn w9, #{MAGIC}
    cmp w8, w9
    b.eq 1f
    tbz w1, #0, 0f
    b {P.TypedYes}
0:  b {P.TypedNo}
1:  tbz w21, #0, 4f
    mov x0, x20
    mov x1, xzr
    bl {F.IsEmpty}
    mov w22, w0
    ldr x0, [x19, #0x10]
    tbnz w22, #0, 2f
    mov x1, x20
    mov x2, xzr
    bl {F.SetName}
    b 3f
2:  mov x1, xzr
    bl {F.DefaultName}
3:  ldr x0, [x19, #0x20]
    ldr x1, [x0, #0xa8]
    mov x2, xzr
    bl {F.ItemSetup}
4:  b {P.TypedEnd}
"""),
'Candy': ('UseItem bl endless', """
endless:                            // w24 = the object just used, w22 = how many: the Endless Candy (a jar the game never gives) stays in the Bag
    cmp w24, #124
    csel w1, wzr, w22, eq
    ret
"""),
# From here on, each one is a BdspChange, with what SMALL has under the same name.
'DisguisedUnderground': ('UgShown bl disguise', """
disguise:                           // x19 = what creates a Pokemon of a hideaway: +0x10 the object of the map, +0x18 the Pokemon whose model is shown
    stp x29, x30, [sp, #-0x40]!     // the battle uses the one the object already has, so only the shown one changes
    mov x29, sp
    stp x0, x23, [sp, #0x10]
    stp x24, x25, [sp, #0x20]
    str x26, [sp, #0x30]
    ldr x23, [x19, #0x18]
    mov x0, x23
    mov x1, xzr
    bl {F.IsRare}
    tbnz w0, #0, 9f                 // a shiny one is shown as it is
    mov x0, x23
    mov x1, xzr
    bl {F.Species}
    mov w26, w0
    mov x1, xzr
    bl {F.UgPoke}
    ldp w24, w25, [x0, #0x1c]       // its size and how it moves: on land, on water…
    cmp w24, #1
    csinc w24, w24, wzr, gt
    mov x0, x23
    mov x1, xzr
    bl {F.Rnd}                      // its own number decides, so that it looks the same when the map comes back after a battle
    mov w9, #493
    udiv w8, w0, w9
    msub w22, w8, w9, w0
1:  add w22, w22, #97               // no factor in common with 493: it goes through all of them
    subs w8, w22, #493
    csel w22, w8, w22, hs
    add w0, w22, #1
    cmp w0, w26
    b.eq 1b
    mov x1, xzr
    bl {F.UgPoke}
    ldp w8, w9, [x0, #0x1c]
    cmp w9, w25
    b.ne 1b
    cmp w8, w24
    b.gt 1b
    ldr x0, [x23]
    bl {F.New}
    mov x24, x0
    add w1, w22, #1
    mov w2, #1
    mov w3, #1
    mov x4, xzr
    bl {F.ParamOf}
    mov x0, x24
    mov x1, xzr
    bl {F.NotRare}
    mov x1, x24
    add x0, x19, #0x18
    str x24, [x0]
    bl {F.Barrier}
9:  ldp x21, x22, [x19, #0x10]
    ldr x26, [sp, #0x30]
    ldp x24, x25, [sp, #0x20]
    ldp x0, x23, [sp, #0x10]
    ldp x29, x30, [sp], #0x40
    ret
"""),
'FastBattles': ('MainRun b quick; BattleGone b usual', """
quick:                              // every turn of the loop of a battle
    stp x0, x30, [sp, #-0x10]!
    mov w0, #0x20                   // the right stick, pressed: a battle does nothing with it
    mov x1, xzr
    bl {F.ButtonHeld}
    {S.Buttons:x8}
    ldr x8, [x8]
    ldr x8, [x8, #0xb8]
    ldrb w9, [x8, #0x34]            // a byte that no field of that class takes: whether it was pressed the turn before
    strb w0, [x8, #0x34]
    bic w9, w0, w9
    tbz w9, #0, 1f
    mov w0, #990                    // a flag of the save that the game does not use: the player wants the usual speed
    mov x1, xzr
    bl {F.SysFlag}
    eor w1, w0, #1
    mov w0, #990
    mov x2, xzr
    bl {F.SetSysFlag}
1:  mov w0, #990
    mov x1, xzr
    bl {F.SysFlag}
    .word 0x1E201000                // fmov s0, #2
    tbz w0, #0, 2f
    .word 0x1E2E1000                // fmov s0, #1
2:  bl scale
    ldp x0, x30, [sp], #0x10
    stp x20, x19, [sp, #-0x20]!
    b {P.MainRunGoesOn}
usual:
    stp x0, x30, [sp, #-0x10]!
    .word 0x1E2E1000                // fmov s0, #1
    bl scale
    ldp x0, x30, [sp], #0x10
    str x23, [sp, #-0x40]!
    b {P.BattleGoneGoesOn}
scale:
    stp x29, x30, [sp, #-0x20]!
    mov x29, sp
    str s0, [sp, #0x10]
    {S.SetTimeScale:x0&}
    bl {F.EngineCall}
    mov x8, x0
    ldr s0, [sp, #0x10]
    ldp x29, x30, [sp], #0x20
    br x8
"""),
'StolenToBag': ('BattleParty bl steal', """
steal:                              // x25 = the team after the battle, x24 = before, x19 = the battle, x21 = against whom
    stp x29, x30, [sp, #-0x30]!
    mov x29, sp
    stp x22, x23, [sp, #0x10]
    stp x26, x27, [sp, #0x20]
    ldr w8, [x19, #0x70]
    cmp w8, #2
    b.eq 9f
    ldr w8, [x21, #0x10]
    cbnz w8, 9f                     // only wild ones: what is taken from a trainer goes back
    ldr w22, [x25, #0x18]
    ldr w8, [x24, #0x18]
    cmp w8, w22
    csel w22, w8, w22, lo
    mov w23, wzr
1:  cmp w23, w22
    b.hs 9f
    mov x0, x24
    mov w1, w23
    mov x2, xzr
    bl {F.MemberConst}
    mov x1, xzr
    bl {F.GetItem}
    tst w0, #0xffff
    b.ne 2f                         // it already held something
    mov x0, x25
    mov w1, w23
    mov x2, xzr
    bl {F.MemberOf}
    mov x26, x0
    mov x1, xzr
    bl {F.GetItem}
    ands w27, w0, #0xffff
    b.eq 2f
    mov w0, w27
    mov w1, #1
    mov x2, xzr
    bl {F.AddItem}
    mov x0, x26
    mov w1, wzr
    mov x2, xzr
    bl {F.SetItem}
2:  add w23, w23, #1
    b 1b
9:  ldr w8, [x19, #0x70]
    ldp x26, x27, [sp, #0x20]
    ldp x22, x23, [sp, #0x10]
    ldp x29, x30, [sp], #0x30
    ret
"""),
'HiddenPowerType': ('ButtonType bl fight; SummaryType bl summary; BoxType bl box', """
fight:                              // w0 = the move, x19 = the Pokemon in battle
    cmp w0, #237
    b.eq 1f
    b {F.BattleMoveType}
1:  stp x29, x30, [sp, #-0x10]!
    mov x29, sp
    mov x0, x19
    mov x1, xzr
    bl {F.Origin}
    mov x1, xzr
    bl {F.HiddenType}
    ldp x29, x30, [sp], #0x10
    ret
summary:                            // x21 = the Pokemon
    mov x9, x21
    b shown
box:                                // x20 = where the Pokemon is
    ldr x9, [x20]
shown:
    cmp w0, #237
    b.eq 1f
    b {F.MoveType}
1:  mov x0, x9
    mov x1, xzr
    b {F.HiddenType}
"""),
'EndlessCure': ('CureKind bl curekind; CureWhere bl where; CureUse bl cure; CureSays b curesays', """
curekind:                           // w20 = the object chosen in the Bag, which goes on as a repellent does; none is used up while one "is active"
    and w8, w20, #0xffff
    cmp w8, #{CURE}
    mov w9, #79
    csel w8, w9, w8, eq
    ret
where:                              // w0 = the place: repellents do not work in the Grand Underground, and this one does
    and w8, w20, #0xffff
    cmp w8, #{CURE}
    b.eq 1f
    b {F.IsUnderground}
1:  mov w0, wzr
    ret
cure:                               // w0 = whether a repellent is active, x19 + 0x18 = the menu of the object
    and w8, w20, #0xffff
    cmp w8, #{CURE}
    b.ne 1f
    stp x29, x30, [sp, #-0x10]!
    mov x29, sp
    mov x0, xzr
    bl {F.Party}
    mov x1, xzr
    bl {F.RecoverAll}
    mov w0, #1
    ldp x29, x30, [sp], #0x10
1:  ldr x21, [x19, #0x18]
    ret
curesays:                           // x21 + 0x18 = the object, x8 = what the Bag was going to say
    str x8, [sp, #-0x10]!
    ldr x0, [x21, #0x18]
    mov x1, xzr
    bl {F.ItemId}
    ldr x8, [sp], #0x10
    {S.Healed:x9}
    and w10, w0, #0xffff
    cmp w10, #{CURE}
    csel x8, x9, x8, eq
    b {P.BagSays}
"""),
# These two depend on marks in the table of trainers, in two of its columns that are always 0 and that nothing in the game reads.
'DoubleBattles': ('OneTrainer bl double', """
double:                             // w21 = the trainer, when there is only one; w27 = 0 a single battle, 1 a double one; w7 = who fights with the player
    stp x29, x30, [sp, #-0x40]!
    mov x29, sp
    stp x19, x20, [sp, #0x10]
    stp x7, x22, [sp, #0x20]
    mov w27, wzr
    mov w0, w21
    mov x1, xzr
    bl {F.TrainerData}
    ldrb w8, [x0, #0x2a]
    tbz w8, #0, 9f                  // the mark
    mov w0, w21
    mov x1, xzr
    bl {F.TrainerTeam}
    ldrh w8, [x0, #{SECOND}]
    cbz w8, 9f                      // a team of one
    mov x0, xzr
    bl {F.Party}
    mov x19, x0
    mov w20, wzr
    mov w22, #2                     // how many the player still needs, as in the double battles of the game: not eggs, and with energy
1:  ldr w8, [x19, #0x18]
    cmp w20, w8
    b.hs 9f
    mov x0, x19
    mov w1, w20
    mov x2, xzr
    bl {F.MemberOf}
    add w20, w20, #1
    cbz x0, 1b
    str x0, [sp, #0x30]
    mov x1, xzr
    bl {F.IsNull}
    tbnz w0, #0, 1b
    ldr x0, [sp, #0x30]
    mov w1, #2
    mov x2, xzr
    bl {F.IsEgg}
    tbnz w0, #0, 1b
    ldr x0, [sp, #0x30]
    mov x1, xzr
    bl {F.Hp}
    cbz w0, 1b
    subs w22, w22, #1
    b.ne 1b
    mov w27, #1
    str xzr, [sp, #0x20]            // two against two
9:  ldp x7, x22, [sp, #0x20]
    ldp x19, x20, [sp, #0x10]
    ldp x29, x30, [sp], #0x40
    ret
"""),
'SeveralTeams': ('TeamOf bl team', """
team:                               // w21 = the trainer, x22 = its row: +0x2c where its other teams start, +0x2a how many, from the second bit
    ldrh w8, [x22, #0x2c]
    cbz w8, 1f
    stp x29, x30, [sp, #-0x10]!
    mov x29, sp
    ldrb w1, [x22, #0x2a]
    lsr w1, w1, #1
    add w1, w1, #1
    mov w0, wzr
    mov x2, xzr
    bl {F.Range}
    ldrh w8, [x22, #0x2c]
    subs w0, w0, #1
    add w0, w0, w8
    csel w0, w21, w0, lt
    ldp x29, x30, [sp], #0x10
    ret
1:  mov w0, w21
    ret
"""),
# For the endless objects, which are key items: a shop sells one of each.
'KeyItems': ('ShopRoom bl room', """
room:                               // x0 = the object of a shop; the shop sells 999 less what this gives back
    stp x29, x30, [sp, #-0x20]!
    mov x29, sp
    str x20, [sp, #0x10]
    mov x20, x0
    bl {F.ItemCount}
    str w0, [sp, #0x18]
    mov x0, x20
    mov x1, xzr
    bl {F.ItemId}
    ldr w8, [sp, #0x18]
    and w0, w0, #0xffff
    sub w9, w0, #{CURE}             // the three go together: cure, candy and repellent
    cmp w9, #2
    b.hi 1f
    mov w9, #998
    mov w10, #999
    cmp w8, #0
    csel w8, w9, w10, eq
1:  mov w0, w8
    ldr x20, [sp, #0x10]
    ldp x29, x30, [sp], #0x20
    ret
"""),
# One of each object in the special shops. Each product has a flag of the save, by its place in a table that is written with the mod.
'SinglePurchase': ('BuyRoom bl room; BuyRefused bl refused; Bought bl bought', """
room:                               // x19 = the shop, x0 = the object, x11 = the call that was here: how many more fit in the Bag
    stp x29, x30, [sp, #-0x20]!
    mov x29, sp
    blr x11
    str w0, [sp, #0x10]
    cmp w0, #1
    b.lt 1f
    mov x0, x19
    bl flag
    cbz w0, 1f
    mov x1, xzr
    bl {F.GetFlag}
    and w0, w0, #1
    eor w0, w0, #1
    str w0, [sp, #0x10]
1:  ldr w0, [sp, #0x10]
    ldp x29, x30, [sp], #0x20
    ret
refused:                            // x19 = the shop: it says why nothing can be bought
    stp x29, x30, [sp, #-0x20]!
    mov x29, sp
    stp w2, w3, [sp, #0x10]
    str w1, [sp, #0x18]
    mov x0, x19
    bl flag
    cbz w0, 1f
    mov x1, xzr
    bl {F.GetFlag}
    tbz w0, #0, 1f
    mov w8, #{BOUGHT}
    str w8, [sp, #0x18]
1:  ldr w1, [sp, #0x18]
    ldp w2, w3, [sp, #0x10]
    ldp x29, x30, [sp], #0x20
    b {F.ShopMessage}
bought:                             // x0 = the object, w1 = how many, x19 = the purchase, already paid
    stp x29, x30, [sp, #-0x20]!
    mov x29, sp
    str x0, [sp, #0x10]
    str w1, [sp, #0x18]
    ldr x0, [x19, #0x10]
    bl flag
    cbz w0, 1f
    mov w1, #1
    mov x2, xzr
    bl {F.SetFlag}
1:  ldr x0, [sp, #0x10]
    ldr w1, [sp, #0x18]
    ldp x29, x30, [sp], #0x20
    b {F.ShopAdd}
flag:                               // x0 = the shop; gives back the flag of the object that is chosen, or 0. Touches nothing but x8 to x15
    ldr x8, [x0, #0xa8]
    ldr x9, [x0, #0xb8]
    ldr x9, [x9, #0x58]
    ldr w9, [x9, #0x10]
    and w9, w9, #0xffff
    ldr w10, [x8, #0x10]
    cbz w10, 1f
    cmp w10, #1
    b.eq 2f
    cmp w10, #3
    b.ne 6f
    ldr x8, [x8, #0x30]             // the Battle Tower
    mov w11, #{POINTS}
    mov w12, #{MARKS}
    b 3f
1:  ldr x8, [x8, #0x18]             // the counters of the towns
    mov w11, wzr
    mov w12, #{SPECIAL}
    b 3f
2:  ldr x8, [x8, #0x20]             // the special shops
    mov w11, #{SPECIAL}
    mov w12, #{POINTS}
3:  ldr w8, [x8, #0x10]
    add w8, w8, #1
    orr w8, w9, w8, lsl #16
    adr x13, unlimited
    lsr w14, w9, #5
    cmp w14, #{ITEMWORDS}
    b.hs 6f
    ldr w14, [x13, w14, uxtw #2]
    lsr w14, w14, w9
    tbnz w14, #0, 6f
    adr x13, marks
4:  ldr w14, [x13, w11, uxtw #2]
    cmp w14, w8
    b.eq 5f
    add w11, w11, #1
    cmp w11, w12
    b.lo 4b
    b 6f
5:  mov w14, #{FIRSTMARK}
    add w0, w11, w14
    ret
6:  mov w0, wzr
    ret
marks:                              // the number of the shop plus one, and the object: 128 for the towns, 192 for the special shops and 192 for the Battle Tower
    .zero {MARKBYTES}
unlimited:                          // one bit for each object that is sold without a limit
    .zero {ITEMBYTES}
"""),
# UIBag.OnPokemonPartyClickedToUseItem: with one candy in the Bag it is used at once; with more, the game asks how many, up to the level where they stop.
'SeveralCandies': ('CandyOwned bl many; CandyMany bl many', """
many:                               // x0 = the object of the Bag: how many there are; the Endless Candy counts as many
    stp x29, x30, [sp, #-0x20]!
    mov x29, sp
    str x0, [sp, #0x10]
    mov x1, xzr
    bl {F.ItemId}
    and w8, w0, #0xffff
    ldr x0, [sp, #0x10]
    mov x1, xzr
    ldp x29, x30, [sp], #0x20
    cmp w8, #124
    b.eq 1f
    b {F.ItemCount}
1:  mov w0, #999
    ret
"""),
}


# Changes of one or two instructions, by the name each has in the program (BdspChange). (BD, SP) and what goes there.
CALLED = {
    'CatalogOf': (0x186b3c0, 0x1cba320),          # Utils.GetPokemonCatalog(Pokemon): with its form, its sex and whether it is shiny
    'AfterCatalog': (0x1b1b268, 0x1f83be8),
    'AfterBag': (0x1f53aa0, 0x23b4f60),
    'NoSpeed': (0x1dd749c, 0x223fe1c),
}
SMALL = {
    # MainModule.IsFriendshipActive: everything affection does in a battle asks it first.
    'NoAffection': [((0x20378d0, 0x2484560), 'mov w0, wzr\nret')],
    # BTL_CLIENT.setupSelectActionUIParam: the Battle Tower and the battles between players hide the bag; now, whoever is not wild.
    'NoTrainerBag': [((0x1f53a8c, 0x23b4f4c), 'cbz w0, {AfterBag}\nmov w8, #2\nnop')],
    # MainModule.HasPlayerGakusyuSouti, always true in these games. Effort values only go to those who get experience.
    'NoExpShare': [((0x20397f0, 0x2486480), 'mov w0, wzr')],
    # UIBag.UseWazaMachine, its two endings: how many machines are taken out of the bag after a move is learned.
    'EndlessMachines': [((0x1be1224, 0x2049ba4), 'mov w3, wzr'), ((0x1be1464, 0x2049de4), 'mov w3, wzr')],
    # Section_WazaExec_CheckFail_1st.isSabotageEnable: whether a Pokemon of another trainer may not obey, by its level and the badges.
    'TradesObey': [((0x217fb70, 0x2582730), 'mov w0, wzr\nret')],
    # MainModule.NeedReduleHighLevelCaptureRate: a wild Pokemon of a higher level multiplies the capture by 0.1.
    'FairCapture': [((0x20349f0, 0x2481680), 'mov w0, wzr\nret')],
    # UgResManager.AppendAsset asks for the model of the same species that is not shiny.
    'ShinyUnderground': [((0x1b1b204, 0x1f83b84), 'bl {CatalogOf}\nb {AfterCatalog}')],
    # HoneyWork.CalcState: ready from the first minute, and a tree where nothing will come can be used again.
    'QuickHoney': [((0x2cd9b7c, 0x1e12d4c), 'cmp w8, #0'), ((0x2cd9b90, 0x1e12d60), 'mov w0, #1')],
    # SwayGrass: the chain of the Poke Radar is a draw against a percentage (a zero wins them all), and the steps that charge it.
    'EasyRadar': [((0x19bcf40, 0x1e258c0), 'mov w0, wzr'), ((0x19bb45c, 0x1e23ddc), 'mov w10, #50')],
    # BoxWindow: the flag that the Battle Tower gives to judge the individual values.
    'EarlyJudge': [((0x1cb8294, 0x2120c14), 'nop'), ((0x1cba4f8, 0x2122e78), 'nop')],
    # The model already has the Pokemon to ask about its steps and its cry: the shown one.
    'DisguisedUnderground': [((0x18d5f90, 0x1d24ef0), 'ldr x1, [x19, #0x18]')],
    # DepthOfField.Update: how far the background goes from sharp to blurred. The value is read from an instruction 0x194 before, 1.3e9 as a number.
    'NoBlur': [((0x2ca90fc, 0x1c12ddc), '.word 0x1CFFF369')],
    # MsgWindowDataModel.ChangeMsgSpeed: the seconds of each letter with the chosen speed. With none, the game writes the whole line at once; the fast
    # speed (2) has none now. The room is that of a call that leaves a note for the developers.
    'InstantText': [((0x1dd7460, 0x223fde0), 'ldr x8, [x19, #0x30]\nldr w9, [x8, #0x18]\ncmp w9, w20\nb.ls {NoSpeed}\nadd x8, x8, w20, sxtw #2\nldr w8, [x8, #0x20]\n'
                     'cmp w20, #2\ncsel w8, wzr, w8, eq\nstp w8, w8, [x19, #0x58]\nnop\nnop')],
    # DigFossilController.OnClicked: a hit takes 8 from the wall with the hammer and 4 with the pickaxe. Half of it, or nothing.
    'HardWall': [((0x1989bc4, 0x1dd8b24), '.word 0x1E221003'), ((0x1989bfc, 0x1dd8b5c), '.word 0x1E201002')],
    'EndlessWall': [((0x1989c08, 0x1dd8b68), '.word 0x1E2703E4')],
}


def local(source):
    """Gives a name of its own to each numbered label (1:, 1f, 1b), which this assembler does not take."""
    lines, seen = source.splitlines(), {}
    for i, line in enumerate(lines):
        def name(m):
            n = seen.get(m[1], 0) + (m[2] == 'f')
            return f'at{m[1]}_{n}'
        if m := re.match(r'(\d):', line):
            seen[m[1]] = seen.get(m[1], 0) + 1
            line = f'at{m[1]}_{seen[m[1]]}:' + line[2:]
        lines[i] = re.sub(r'\b(\d)([fb])$', name, line.rstrip())
    return '\n'.join(lines)


class Part:
    def __init__(self, table, game): self.table, self.game = table, game
    def __getattr__(self, name): return self.table[name][self.game]


class Slot(Part):
    def __getattr__(self, name): return Address(self.table[name][self.game])


class Address(int):
    # The assembler does not take an absolute page: it goes as a mark (page and register) that is encoded when its place is known.
    # With & it is the address itself instead of what is there.
    def __format__(self, reg):
        page = f'.word {0xF0000000 | (self >> 12) << 5 | int(reg[1:].rstrip("&")):#x}\n    '
        return page + (f'add {reg[:-1]}, {reg[:-1]}, #{self & 0xFFF:#x}' if reg[-1] == '&' else f'ldr {reg}, [{reg}, #{self & 0xFFF:#x}]')


def encode(words, at):
    out = list(words)
    for i, w in enumerate(words):
        here = at + 4 * i
        if w >> 20 == 0xF00:                      # adrp: the mark of Address
            delta = (w >> 5 & 0x7FFF) - (here >> 12)
            out[i] = 0x90000000 | (delta & 3) << 29 | (delta >> 2 & 0x7FFFF) << 5 | w & 31
        elif w >> 5 == ADR >> 5:                  # adr, which it does not take either: a mark, and a branch to the label
            delta = ((words[i + 1] & 0x3FFFFFF ^ 0x2000000) - 0x2000000 + 1) * 4
            out[i], out[i + 1] = 0x10000000 | (delta & 3) << 29 | (delta >> 2 & 0x7FFFF) << 5 | w & 31, 0xD503201F
    return out


def program(folder):
    import lz4.block, os
    raw = open(os.path.join(folder, 'main'), 'rb').read()
    offset, _, size = struct.unpack_from('<III', raw, 0x10)
    packed, = struct.unpack_from('<I', raw, 0x60)
    text = raw[offset:offset + packed]
    return lz4.block.decompress(text, uncompressed_size=size) if raw[0xC] & 1 else text


def build(game, text):
    ks = Ks(KS_ARCH_ARM64, KS_MODE_LITTLE_ENDIAN)
    word = lambda at: struct.unpack_from('<I', text, at)[0]
    asm = lambda source, at: struct.unpack(f'<{len(e := ks.asm(source, at)[0]) // 4}I', bytes(e))
    out, at = {}, PLACES['Free'][game] + FREE_AT
    for name, (hooks, source) in CODE.items():
        source = source.format(F=Part(FUNCTIONS, game), P=Part(PLACES, game), S=Slot(SLOTS, game), **SINGLE, MOVES=MOVES, NAME=NAME, MAGIC=MAGIC, REPEL=REPEL, CURE=CURE, SECOND=SECOND, MAX_REPEL=MAX_REPEL, FOREVER=FOREVER)
        source = '\n'.join(line.split('//')[0] for line in source.splitlines())
        source = local(source)
        source = re.sub(r'adr x(\d+), (\w+)', lambda m: f'.word {ADR | int(m[1]):#x}\n    b {m[2]}', source)
        marks = {}
        def mark(label):          # where a label is: the target of a branch to it from the start
            if label not in marks:
                first = asm('b ' + label + '\n' + source, at)[0] & 0x3FFFFFF
                marks[label] = at + first * 4 - 4
            return marks[label]
        words = [(at + 4 * i, word(at + 4 * i), w) for i, w in enumerate(encode(asm(source, at), at))]
        for hook in hooks.split('; '):
            place, op, label = hook.split()
            where = PLACES[place][game]
            words.append((where, word(where), asm(f'{op} {mark(label):#x}', where)[0]))
        out[name] = [list(w) for w in words]
        if name == 'Caps':
            out['CapTable'] = mark('table')
        if name == 'SinglePurchase':
            out['Marks'], out['Unlimited'] = mark('marks'), mark('unlimited')
        if name == 'Menu':        # what goes in the first instruction of each option to leave it out
            out['NoMoves'] = [mark('wantmoves'), asm(f'b {mark("wantname"):#x}', mark('wantmoves'))[0]]
            out['NoName'] = [mark('wantname'), asm(f'b {mark("wantname") + 12:#x}', mark('wantname'))[0]]
        at += (len(words) * 4 + 0x1F) & ~0xF
    out['Rolls'] = [[PLACES[p][game], word(PLACES[p][game])] for p in ('RollStart', 'RollLoopA', 'RollLoopB', 'EggRolls')]
    # Exp.CalcExp: the experience of a Pokemon times its level, divided by 5 with a multiplication and a shift.
    out['Experience'] = [[PLACES[p][game], word(PLACES[p][game])] for p in ('ExpDivisorLow', 'ExpDivisorHigh', 'ExpDivide')]
    out['Small'] = {name: out.pop(name) for name in list(CODE)[list(CODE).index('DisguisedUnderground'):]}
    for name, parts in SMALL.items():
        out['Small'][name] = out['Small'].get(name, []) + [[at + 4 * i, word(at + 4 * i), w] for places, text in parts
                              for at in [places[game]] for i, w in enumerate(asm(text.format(**{k: hex(v[game]) for k, v in CALLED.items()}), at))]
    return out


if __name__ == '__main__':
    diamond, pearl, output = sys.argv[1:]
    made = {key: build(i, program(folder)) for i, (key, folder) in enumerate((('BD', diamond), ('SP', pearl)))}
    with open(output, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(made, f, separators=(',', ':'))
    for key, m in made.items():
        print(key, {n: hex(v) if isinstance(v, int) else len(v) for n, v in m.items()})
