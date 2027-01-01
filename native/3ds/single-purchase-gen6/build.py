"""Assembles the single purchase routines of X/Y and OR/AS and writes Gen6SinglePurchase.Code.g.cs. Needs keystone-engine.

Usage: python build.py            writes the C# file
Addresses are the ones of code.bin once loaded (file offset + 0x100000). No game code is read here; what
X/Y have in those places is in Gen6SinglePurchase.cs, which checks it and puts it back.
"""
import os
from keystone import Ks, KS_ARCH_ARM, KS_MODE_ARM

SOURCE = """
count5: mov r3, r5
        b count
count4: mov r3, r4
@ How many of item r1 there are, for the shop r3: what the shop counts as «already have it».
count:  push {{r4, r5, r6, lr}}
        mov r4, r1
        mov r5, r3
        bl {bag_count}
        mov r6, r0
        mov r0, r4
        bl {is_machine}
        cmp r0, #0
        bne counted
        mov r1, r4
        mov r3, r5
        bl find
        cmp r0, #0
        beq unlimited
        ldrb r0, [r0]
        tst r0, r2
        movne r6, #1
        bne counted
        sub r0, r6, #0x300
        cmp r0, #0xe7
        movlt r6, #0
        b counted
unlimited:
        ldrb r0, [r5, #{flag}]
        tst r0, #2
        movne r6, #0
counted:
        mov r0, r6
        pop {{r4, r5, r6, pc}}
@ Where the mark of item r1 in shop r3 is: r0 its byte (0: no limit), r2 its bit.
find:   push {{r4, lr}}
        ldr r0, [r3, #{index}]
        sub r4, r0, #{first}
        cmp r4, #{shops}
        bhs free
        ldrb r0, [r3, #{kind}]
        cmp r0, #0
        cmpeq r1, #0x320
        bhs free
        ldr r2, ={unlimited}
        ldrb r0, [r2, r1, lsr #3]
        and r2, r1, #7
        lsr r0, r0, r2
        tst r0, #1
        bne free
        ldr ip, [r3, #0x210]
        mov r2, #0
row:    cmp r2, ip
        cmplt r2, #{stride}
        bge free
        add r0, r3, r2, lsl #3
        ldr r0, [r0, #0x2c]
        cmp r0, r1
        addne r2, r2, #1
        bne row
        mov r0, #{stride}
        mla r4, r0, r4, r2
        bl {root}
        ldr r0, [r0, #0x1c]
        ldr r2, ={marks}
        ldr r0, [r0]
        add r0, r0, r2
        add r0, r0, r4, lsr #3
        and r4, r4, #7
        mov r2, #1
        lsl r2, r2, r4
        pop {{r4, pc}}
free:   mov r0, #0
        pop {{r4, pc}}
        .ltorg
"""
OTHERS = """
@ The shop is opened: 1 when it sells machines, as the game does; 2 more in the special shops that take money.
open:   push {{r4, lr}}
        bl {sells_machines}
        ldr r1, [r4, #{index}]
        sub r1, r1, #{first}
        cmp r1, #{shops}
        bhs opened
        ldrb r1, [r4, #{kind}]
        cmp r1, #0
        orreq r0, r0, #2
opened: pop {{r4, pc}}
@ An item is chosen: whether only one can be bought. Keeps r0, the shop.
pick:   push {{r0, r4, r5, lr}}
        mov r4, r0
        ldrb r{picked}, [r0, #{flag}]
        tst r{picked}, #2
        beq chosen
        bl selected
        mov r5, r0
        bl {is_machine}
        cmp r0, #0
        mov r{picked}, #1
        bne chosen
        mov r1, r5
        mov r3, r4
        bl {find}
        mov r{picked}, r0
chosen: pop {{r0, r4, r5, pc}}
@ The item that is chosen in the shop r4.
selected:
        ldr r0, [r4, #0x18]
        ldr r1, [r4, #0x1c]
        add r0, r0, r1
        add r0, r4, r0, lsl #3
        ldr r0, [r0, #0x2c]
        bx lr
@ The messages of the purchase: in a special shop only a machine has a number; the others stay as they are.
speak:  ldrb r0, [r4, #{flag}]
        tst r0, #2
        bxeq lr
        push {{r4, lr}}
        bl selected
        bl {is_machine}
        pop {{r4, pc}}
@ It is paid: the mark goes on.
pay:    push {{r0, r1, r4, lr}}
        bl selected
        mov r1, r0
        mov r3, r4
        bl {find}
        cmp r0, #0
        ldrbne r1, [r0]
        orrne r1, r1, r2
        strbne r1, [r0]
        pop {{r0, r1, r4, lr}}
        b {take_money}
"""
# hooks: where, the original word, the entry.
XY = dict(flag=0x229, index=0x240, kind=0x294, first=10, shops=16, stride=29, root=0x14EB04, bag_count=0x4AF594, is_machine=0x39F4FC, sells_machines=0x330244,
          take_money=0x433E20, marks=0x13148 + 4 + 0x11B * 2, picked=1, code=0x4AE620, others=0x449DBC, unlimited=0x326128,
          hooks=[(0x3C3F08, 'open'), (0x3C42C4, 'count5'), (0x3C4338, 'count5'), (0x3C605C, 'count4'), (0x3C60A4, 'count4'), (0x3C4CD0, 'pick'), (0x3C5D8C, 'speak'), (0x3C5E60, 'speak'), (0x3C525C, 'pay')])
AS = dict(flag=0x235, index=0x24C, kind=0x2A4, first=10, shops=14, stride=33, root=0x14E348, bag_count=0x4EA110, is_machine=0x3B7190, sells_machines=0x34676C,
          take_money=0x462AA0, marks=0x13140 + 4 + 0x11B * 2, picked=2, code=0x479C80 + 0x100000, others=0x479DB0 + 0x100000, unlimited=0x479E90 + 0x100000,
          hooks=[(0x3E4F08, 'open'), (0x3E5330, 'count5'), (0x3E53A4, 'count5'), (0x3E74A8, 'count4'), (0x3E74F0, 'count4'), (0x3E5D88, 'pick'), (0x3E6308, 'speak'), (0x3E6E54, 'speak'), (0x3E6F24, 'speak'), (0x3E646C, 'pay')])
OR = {**AS, 'bag_count': AS['bag_count'] + 8, 'take_money': AS['take_money'] + 8, 'hooks': [(a + 4, n) for a, n in AS['hooks']]}


def labels(text):
    """Offset of each label: every line that is not a label or a directive is one instruction."""
    at, out = 0, {}
    for line in text.splitlines():
        line = line.split('@')[0].strip()
        if ':' in line:
            name, line = line.split(':', 1)
            out[name.strip()] = at
            line = line.strip()
        if line and not line.startswith('.'):
            at += 4
    return out


def build(game):
    ks = Ks(KS_ARCH_ARM, KS_MODE_ARM)
    clean = lambda t: '\n'.join(l.split('@')[0] for l in t.splitlines())
    first = clean(SOURCE.format(**game)); where = {n: game['code'] + o for n, o in labels(first).items()}
    second = clean(OTHERS.format(**game, find=where['find'])); where.update({n: game['others'] + o for n, o in labels(second).items()})
    a, b = (bytes(ks.asm(t, at)[0]) for t, at in ((first, game['code']), (second, game['others'])))
    return a, b, where


if __name__ == '__main__':
    out = ['// <auto-generated>native/3ds/single-purchase-gen6/build.py</auto-generated>', '#nullable enable', 'namespace pk3DS.Core.Modding.Research;', '', 'public static partial class Gen6SinglePurchase', '{']
    for name, g in (('XY', XY), ('OR', OR), ('AS', AS)):
        a, b, where = build(g)
        print(name, len(a), len(b), {n: hex(w) for n, w in where.items() if n in ('count5', 'count4', 'open', 'pick', 'speak', 'pay', 'find')})
        assert g['code'] + len(a) <= (0x4AE620 + 0x120 if name == 'XY' else g['others']) and g['others'] + len(b) <= (0x449DBC + 0xD4 if name == 'XY' else g['unlimited'])
        hooks = ', '.join('(0x%X, 0x%X)' % (at - 0x100000, where[n] - 0x100000) for at, n in g['hooks'])
        out.append('    private static readonly Form %s = new(0x%X, "%s", 0x%X, "%s", 0x%X, [%s], %d, %d, %d);' % (
            {'XY': 'XY', 'OR': 'OmegaRuby', 'AS': 'AlphaSapphire'}[name], g['code'] - 0x100000, a.hex().upper(), g['others'] - 0x100000, b.hex().upper(), g['unlimited'] - 0x100000, hooks, g['first'], g['shops'], g['stride']))
    out.append('}')
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', '..', 'pk3DS.Core', 'Modding', 'Research', 'Gen6SinglePurchase.Code.g.cs')
    open(path, 'w', encoding='utf-8', newline='\n').write('\n'.join(out) + '\n')
