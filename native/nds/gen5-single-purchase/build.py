"""Assembles the single purchase routine of Black/White and their sequels and writes Gen5SinglePurchase.Code.g.cs.
The routine takes the place of the two functions that draw the prices of a shop, which it joins in one.
usage: build.py <output .cs> <field overlay of Black, decompressed> <field overlay of White 2, decompressed>"""
import re, struct, sys
from keystone import Ks, KS_ARCH_ARM, KS_MODE_THUMB

ROOM = 0x17C
# names of the calls; the installer reads where each one goes from the original code of each game
CALLS = ['Choose', 'Work', 'Param', 'HasItem', 'Number', 'Expand', 'Width', 'Window', 'BitmapWidth', 'Print', 'CanAdd', 'Divide', 'AddItem']
GAMES = {
    'Black': dict(chosen='r5', INDEX='r6', FLAG=0x162, ITEM=0x1FC, PRICE=0x190, SOLD=0x1A0, WIN=0x16C, QUEUE=0x1B0, CUT=0xF7, SHOPS=20, FIRST=0x49, MOVE='', MACHINES=''),
    # the first shop of the sequels uses another variable, and their counters of machines none: the game needs the ones that would be theirs
    'Sequel': dict(chosen='r4', INDEX='r7', FLAG=0x18A, ITEM=0x224, PRICE=0x1B8, SOLD=0x1C8, WIN=0x194, QUEUE=0x1D8, CUT=0xEF, SHOPS=26, FIRST=0x195, MOVE='cmp r1, #0\n bne keep\n subs r1, #0x3F\nkeep:', MACHINES='ldr r4, flag\n ldrb r4, [r5, r4]\n cmp r4, #1\n beq leave'),
}
def shifted(reg, value):
    s = 0
    while value > 255: assert value % 2 == 0; value //= 2; s += 1
    return f'movs {reg}, #{value}\n lsls {reg}, {reg}, #{s}'
SOURCE = """
draw:
 push {{r3, r4, r5, r6, r7, lr}}
 sub sp, #0x10
 adds r6, r1, #0
 str r2, [sp, #0xc]
 @Param
 adds r5, r0, #0
 adds r1, r6, #1
 beq exit
 lsls r6, r6, #3
 adds r6, r5, r6
 ldrh r3, [r6, #0x20]
 bl bought
 bne sold
 ldr r7, flag
 ldrb r7, [r5, r7]
 cmp r7, #1
 bne price
 ldrh r1, [r6, #0x20]
 ldrh r3, [r5, #4]
 ldr r0, [r5, #0x10]
 movs r2, #1
 @HasItem
 cmp r0, #0
 beq price
sold:
 {sold}
 b string
price:
 {price}
 lsls r0, r7, #31
 lsrs r0, r0, #31
 str r0, [sp]
 movs r1, #1
 str r1, [sp, #4]
 ldr r0, [r5, r4]
 ldr r2, [r6, #0x24]
 movs r3, #5
 @Number
 adds r2, r5, r4
 ldr r0, [r2]
 ldr r1, [r2, #8]
 ldr r2, [r2, #4]
 @Expand
 adds r4, #8
string:
 ldr r0, [r5, r4]
 ldr r1, [r5, #8]
 movs r2, #0
 @Width
 adds r6, r0, #0
 {win}
 ldr r7, [r5, r7]
 adds r0, r7, #0
 @Window
 @BitmapWidth
 subs r6, r0, r6
 adds r0, r7, #0
 @Window
 adds r1, r0, #0
 ldr r0, [r5, r4]
 str r0, [sp]
 ldr r0, [r5, #8]
 str r0, [sp, #4]
 ldr r0, colour
 str r0, [sp, #8]
 {queue}
 ldr r0, [r5, r0]
 adds r2, r6, #0
 ldr r3, [sp, #0xc]
 @Print
exit:
 add sp, #0x10
 pop {{r3, r4, r5, r6, r7, pc}}

open:
 push {{r4, lr}}
 @Choose
 adds r4, r0, #0
 ldr r0, [sp, #8]
 @Work
 movs r3, #0
 cmp r4, #{CUT}
 bhs keepmark
 cmp {INDEX}, #{SHOPS}
 bhs keepmark
 adds r1, {INDEX}, #0
 {MOVE}
 lsls r1, r1, #1
 ldr r3, first
 adds r3, r3, r1
 adds r3, r0, r3
keepmark:
 adr r0, mark
 str r3, [r0]
 adds r0, r4, #0
 pop {{r4, pc}}

buy:
 push {{r0, r1, r2, r3, r5, lr}}
 adds r5, r4, #0
 bl chosen
 cmp r1, #0
 beq add
 ldrh r2, [r0]
 orrs r2, r1
 strh r2, [r0]
add:
 pop {{r0, r1, r2, r3}}
 @AddItem
 pop {{r5, pc}}

room:
 push {{r0, r1, r2, r3, r5, lr}}
 {own}
 bl chosen
 pop {{r0, r1, r2, r3}}
 bne full
 @CanAdd
 pop {{r5, pc}}
full:
 movs r0, #0
 pop {{r5, pc}}

most:
 push {{r0, r1, r5, lr}}
 {own}
 bl chosen
 cmp r1, #0
 pop {{r0, r1}}
 bne one
 @Divide
 pop {{r5, pc}}
one:
 movs r0, #1
 pop {{r5, pc}}

chosen:
 {item}
 ldrh r3, [r5, r3]
bought:
 push {{r4, lr}}
 ldr r0, mark
 movs r1, #0
 cmp r0, #0
 beq leave
 {MACHINES}
 adr r2, free
next:
 ldrh r4, [r2]
 cmp r4, r3
 beq leave
 adds r2, #2
 cmp r4, #0
 bne next
 movs r1, #1
 adds r2, r5, #0
 adds r2, #0x20
slot:
 ldrh r4, [r2]
 cmp r4, r3
 beq found
 adds r2, #8
 lsls r1, r1, #1
 b slot
found:
 ldrh r4, [r0]
 tst r4, r1
leave:
 pop {{r4, pc}}
 .balign 4
flag: .word {FLAG}
colour: .word 0x31A0
first: .word {OFFSET}
mark: .word 0
free: .hword 0
"""
def build(name):
    g = GAMES[name]
    text = SOURCE.format(sold=shifted('r4', g['SOLD']), price=shifted('r4', g['PRICE']), win=shifted('r7', g['WIN']), queue=shifted('r0', g['QUEUE']), item=shifted('r3', g['ITEM']),
                         own='' if g['chosen'] == 'r5' else f'adds r5, {g["chosen"]}, #0', OFFSET=g['FIRST'] * 2, **g)
    ks = Ks(KS_ARCH_ARM, KS_MODE_THUMB); calls = []; out = []
    for line in text.split('\n'):
        s = line.strip()
        if s.startswith('@'):
            calls.append(s[1:]); out.append(f'.hword {0xF100 + len(calls)}\n .hword 0xE8FE')
        else: out.append(line)
    b = bytearray(ks.asm('\n'.join(out), 0)[0]); where = []
    for i, c in enumerate(calls, 1):
        at = b.find(struct.pack('<HH', 0xF100 + i, 0xE8FE)); assert at % 2 == 0; b[at:at + 4] = bytes(4); where.append((at, c))
    labels = {}
    for lab in ('open', 'buy', 'room', 'most', 'mark', 'free'):
        # the address of a label: assemble a last word that names it
        q = bytes(ks.asm('\n'.join(out) + f'\n.balign 4\n.word {lab}', 0)[0]); labels[lab] = struct.unpack('<I', q[-4:])[0] & ~1
    return bytes(b), where, labels
# where the places to change are in the overlays used to make the patterns: base in memory, the two drawing functions, and each place as (first, size, call)
PLACES = {
    'Black': (0x2187F00, 0x21B4510, dict(Choose=(0x21B326E, 0x12, 0x21B3274), Work=(0x21C33E0, 0x1A, 0x21C33EA), CanAdd=(0x21B3388, 0x12, 0x21B3392), Divide=(0x21B3420, 0x14, 0x21B3424), AddItem=(0x21B3750, 0x14, 0x21B375A))),
    'Sequel': (0x217F640, 0x21AD510, dict(Choose=(0x21ABFA2, 0x12, 0x21ABFA8), Work=(0x21BD4F0, 0x1A, 0x21BD4FA), CanAdd=(0x21AC128, 0x12, 0x21AC132), Divide=(0x21AC1C0, 0x14, 0x21AC1C4), AddItem=(0x21AC56C, 0x14, 0x21AC576))),
}
def pattern(d, base, first, size):
    o = first - base; e = o + size; r = ''
    while o < e:
        h, = struct.unpack_from('<H', d, o)
        if h >> 11 == 0x1E: r += '........'; o += 4
        else: r += d[o:o + 2].hex().upper(); o += 2
    m = re.compile(b''.join(b'.' if r[i] == '.' else re.escape(bytes.fromhex(r[i:i + 2])) for i in range(0, len(r), 2)), re.S)
    assert len(m.findall(d)) == 1, (hex(first), len(m.findall(d))); return r
if __name__ == '__main__':
    parts = []
    for name in GAMES:
        b, where, lab = build(name); print(name, len(b), 'de', ROOM, 'quedan', (ROOM - lab['free'] - 2) // 2, 'objetos', lab)
        d = open(sys.argv[2 + len(parts)], 'rb').read(); base, draw, places = PLACES[name]
        parts.append((name, b, where, lab, pattern(d, base, draw, ROOM), ', '.join(f'(Call.{c}, "{pattern(d, base, f, n)}", {at - f})' for c, (f, n, at) in places.items())))
    if len(sys.argv) > 1:
        body = '\n'.join(f"""    private static readonly Form {n} = new("{b.hex().upper()}",
        [{', '.join(f'(0x{a:X}, Call.{c})' for a, c in w)}],
        0x{l['open']:X}, 0x{l['buy']:X}, 0x{l['room']:X}, 0x{l['most']:X}, 0x{l['mark']:X}, 0x{l['free']:X},
        "{d}",
        [{x}]);""" for n, b, w, l, d, x in parts)
        open(sys.argv[1], 'w', encoding='utf-8', newline='\n').write(f"""// <auto-generated>native/nds/gen5-single-purchase/build.py</auto-generated>
#nullable enable
namespace pk3DS.Core.NDS;

internal static partial class Gen5SinglePurchase
{{
    private const int Room = 0x{ROOM:X};
    private enum Call {{ {', '.join(CALLS)} }}
{body}
}}
""")
