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
    'Affection': (0x20378d0, 0x2484560),      # MainModule.IsFriendshipActive: everything affection does in a battle asks it first
    'Free': (0x1b2ad30, 0x1f936b0),
}
FREE_AT = 0x40000         # far from the start of that constructor
MOVES, NAME = 112, 113    # the two new rows of the menu, after the 112 of the game
ADR = 0x00ADD000
REPEL = 125               # the Endless Repel: a pocket for power-ups that the game never gives
MAX_REPEL, FOREVER = 77, 0x7FFF    # what is kept while it is on; no repellent of the game has that many steps, and the counter has a sign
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
    def __format__(self, reg): return f'.word {0xF0000000 | (self >> 12) << 5 | int(reg[1:]):#x}\n    ldr {reg}, [{reg}, #{self & 0xFFF:#x}]'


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
        source = source.format(F=Part(FUNCTIONS, game), P=Part(PLACES, game), S=Slot(SLOTS, game), MOVES=MOVES, NAME=NAME, MAGIC=MAGIC, REPEL=REPEL, MAX_REPEL=MAX_REPEL, FOREVER=FOREVER)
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
        if name == 'Menu':        # what goes in the first instruction of each option to leave it out
            out['NoMoves'] = [mark('wantmoves'), asm(f'b {mark("wantname"):#x}', mark('wantmoves'))[0]]
            out['NoName'] = [mark('wantname'), asm(f'b {mark("wantname") + 12:#x}', mark('wantname'))[0]]
        at += (len(words) * 4 + 0x1F) & ~0xF
    out['Rolls'] = [[PLACES[p][game], word(PLACES[p][game])] for p in ('RollStart', 'RollLoopA', 'RollLoopB', 'EggRolls')]
    start = PLACES['Affection'][game]
    out['Affection'] = [[start + 4 * i, word(start + 4 * i), w] for i, w in enumerate(asm('mov w0, wzr\nret', start))]     # never active
    return out


if __name__ == '__main__':
    diamond, pearl, output = sys.argv[1:]
    made = {key: build(i, program(folder)) for i, (key, folder) in enumerate((('BD', diamond), ('SP', pearl)))}
    with open(output, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(made, f, separators=(',', ':'))
    for key, m in made.items():
        print(key, {n: len(v) if isinstance(v, list) else hex(v) for n, v in m.items()})
