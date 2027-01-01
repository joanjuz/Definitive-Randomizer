"""Experience of the battles in percent and level caps of the player, in Black/White and their sequels. The function of the battle overlay that shares the
experience, and the one that scales it by level just after, are written again: they do the same in less space, and the rest is for the new part. The same
goes for the first part of the function of the team screen that says whether an item would do something, so the candies respect the caps.
usage: build.py <output .cs> <overlays 93 and 91 of Black, decompressed> <overlays 167 and 165 of White 2> <overlay 21 of Black> <its address>"""
import re, struct, sys
from keystone import Ks, KS_ARCH_ARM, KS_MODE_THUMB

# [sp]: battle, 4: own party, 8: defeated, 12: how many own, 16: experience, 20 and 28: free, 24: the difference of levels of the sequels
SOURCE = '''
 push {r4-r7,lr}
 sub sp, #32
 str r0, [sp]
 str r1, [sp, #4]
 str r2, [sp, #8]
 adds r5, r3, #0
@S ldr r0, [r0, #4]
@S bl Rules
@S movs r1, #0x4F
@S lsls r1, r1, #2
@S ldrsb r1, [r0, r1]
@S str r1, [sp, #24]
@S ldr r0, [sp, #8]
@B adds r0, r2, #0
 bl Base
 str r0, [sp, #16]
 ldr r0, [sp, #4]
 bl Count
 str r0, [sp, #12]
 ldr r0, [sp]
 ldr r0, [r0, #4]
 bl Kind
 cmp r0, #1
 bne wild
 ldr r1, [sp, #16]
 lsrs r0, r1, #1
 adds r0, r0, r1
 str r0, [sp, #16]
wild:
 adds r0, r5, #0
 movs r1, #0
 movs r2, #72
 bl Fill
 movs r7, #0
 movs r4, #0
holders:
 ldr r0, [sp, #12]
 cmp r4, r0
 bhs held
 bl shares
 bne other
 adds r7, #1
other:
 adds r4, #1
 b holders
held:
 cmp r7, #0
 beq fought
 ldr r2, [sp, #16]
 lsrs r0, r2, #1
 subs r2, r2, r0
 str r2, [sp, #16]
 adds r1, r7, #0
 bl DivideS
 adds r7, r0, #0
 bne some
 movs r7, #1
some:
 movs r4, #0
give:
 ldr r0, [sp, #12]
 cmp r4, r0
 bhs fought
 bl shares
 bne pass
 movs r0, #12
 muls r0, r4, r0
 str r7, [r5, r0]
pass:
 adds r4, #1
 b give
fought:
 ldr r0, [sp, #8]
 bl Foes
 adds r7, r0, #0
 movs r6, #0
 movs r4, #0
alive:
 cmp r4, r7
 bge split
 ldr r0, [sp, #8]
 adds r1, r4, #0
 bl Foe
 adds r1, r0, #0
 ldr r0, [sp]
 ldr r0, [r0, #8]
 bl ById
 bl Fainted
 cmp r0, #0
 bne gone
 adds r6, #1
gone:
 adds r4, #1
 b alive
split:
 ldr r0, [sp, #16]
 adds r1, r6, #0
 bl DivideU
 cmp r0, #0
 bne part
 movs r0, #1
part:
 str r0, [sp, #20]
 movs r4, #0
each:
 ldr r0, [sp, #12]
 cmp r4, r0
 bhs scale
 ldr r0, [sp, #4]
 adds r1, r4, #0
 bl Member
 adds r6, r0, #0
 bl Fainted
 cmp r0, #0
 bne after
 adds r0, r6, #0
 bl Id
 str r0, [sp, #28]
 movs r6, #0
against:
 cmp r6, r7
 bhs after
 ldr r0, [sp, #8]
 adds r1, r6, #0
 bl Foe
 ldr r1, [sp, #28]
 cmp r0, r1
 bne no
 movs r0, #12
 muls r0, r4, r0
 ldr r1, [r5, r0]
 ldr r2, [sp, #20]
 adds r1, r1, r2
 str r1, [r5, r0]
no:
 adds r6, #1
 b against
after:
 adds r4, #1
 b each
scale:
 movs r6, #0
 adds r4, r5, #0
level:
 ldr r0, [sp, #12]
 cmp r6, r0
 bhs efforts
 ldr r0, [r4]
 cmp r0, #0
 beq skip
 ldr r0, [sp, #4]
 adds r1, r6, #0
 bl Member
 adds r7, r0, #0
 movs r1, #15
 bl Value
 str r0, [sp, #20]
 ldr r0, [sp, #8]
 movs r1, #15
 bl Value
 adds r3, r0, #0
@S ldr r0, [sp, #24]
@S cmp r0, #0
@S bge same
@S subs r3, r3, r0
@Ssame:
 ldr r1, [r4]
 ldr r2, [sp, #20]
 adds r0, r7, #0
 bl scaled
 str r0, [r4]
 adds r0, r7, #0
 bl Data
 str r0, [sp, #20]
 ldr r0, [sp]
 ldr r0, [r0, #4]
 bl Player
 str r0, [sp, #28]
 adds r1, r0, #0
 ldr r0, [sp, #20]
 bl Own
 cmp r0, #0
 bne own
 ldr r0, [sp, #20]
 movs r1, #12
 movs r2, #0
 bl Get
 str r0, [sp, #20]
 ldr r0, [sp, #28]
 bl Language
 ldr r1, [sp, #20]
 cmp r1, r0
 beq local
 ldr r1, foreign
 b traded
local:
 movs r1, #6
 lsls r1, r1, #10
traded:
 bl times
own:
 adds r0, r7, #0
 bl Item
 cmp r0, #0xE7
 bne egg
 movs r1, #6
 lsls r1, r1, #10
 bl times
egg:
 ldr r0, [r4]
 bl Power
 bl changed
 str r0, [r4]
skip:
 adds r4, #12
 adds r6, #1
 b level
efforts:
 movs r4, #0
effort:
 ldr r0, [sp, #12]
 cmp r4, r0
 bhs leave
 ldr r0, [r5]
 cmp r0, #0
 beq none
 ldr r0, [sp, #4]
 adds r1, r4, #0
 bl Member2
 ldr r1, [sp, #8]
 adds r2, r5, #0
 bl Efforts
none:
 adds r5, #12
 adds r4, #1
 b effort
leave:
 add sp, #32
 pop {r4-r7,pc}
shares:
 push {r6,lr}
 ldr r0, [sp, #12]
 adds r1, r4, #0
 bl Member
 adds r6, r0, #0
 bl Fainted
 cmp r0, #0
 bne shares1
 adds r0, r6, #0
 bl Item
 cmp r0, #0xD8
shares1:
 pop {r6,pc}
times:
 push {r3,lr}
 ldr r0, [r4]
 bl Times
 str r0, [r4]
 movs r0, #1
 strb r0, [r4, #4]
 pop {r3,pc}
scaled:
 push {r3-r7,lr}
 adds r7, r0, #0
 adds r6, r1, #0
 adds r4, r3, r2
 lsls r0, r3, #1
 bl power
 adds r5, r0, #0
 adds r0, r4, #0
 bl power
@B adds r1, r0, #0
@B adds r0, r6, #0
@B muls r0, r5, r0
@B bl DivideU
@S adds r4, r0, #0
@S adds r0, r6, #0
@S movs r1, #0
@S adds r2, r5, #0
@S movs r3, #0
@S bl Multiply64
@S adds r2, r4, #0
@S movs r3, #0
@S bl Divide64
 adds r4, r0, #1
 adds r0, r7, #0
 bl Most
 cmp r4, r0
 bls scaled1
 adds r4, r0, #0
scaled1:
 adds r0, r4, #0
 pop {r3-r7,pc}
power:
 push {r4,lr}
 adds r0, #10
 adds r4, r0, #0
 lsls r0, r0, #12
 bl Float
 adds r1, r0, #0
 movs r0, #0x3F
 lsls r0, r0, #24
 bl Add
 bl Whole
 bl Root
 muls r0, r4, r0
 muls r0, r4, r0
 lsrs r0, r0, #12
 pop {r4,pc}
changed:
 push {r4-r6,lr}
 cmp r0, #0
 beq nothing
 ldr r5, [sp, #16]
 ldr r5, [r5, #4]
 ldr r5, [r5]
 adr r6, percent
 ldrh r1, [r6]
 muls r0, r1, r0
 movs r1, #100
 bl DivideU
 cmp r0, #0
 bne won
 movs r0, #1
won:
 ldr r4, highest
 cmp r0, r4
 bhi most
 adds r4, r0, #0
most:
 ldr r0, [r5, #GAME]
 bl Events
 movs r1, #0x96
 lsls r1, r1, #4
 bl Flag
 cmp r0, #0
 bne done
 adds r5, #BADGES
 ldrb r0, [r5]
 adds r6, r6, r0
 ldrb r2, [r6, #2]
 ldrh r0, [r7, #12]
 ldr r1, form
 ldrb r1, [r7, r1]
 bl AtLevel
 ldr r1, [r7, #8]
 subs r0, r0, r1
 bhi room
 movs r0, #0
room:
 cmp r4, r0
 bls done
 adds r4, r0, #0
done:
 adds r0, r4, #0
nothing:
 pop {r4-r6,pc}
.balign 4
foreign: .word 0x1B33
highest: .word 100000
form: .word 0x141
percent: .hword 0
levels: .byte 0,0,0,0,0,0,0,0,0,0
'''
# «used» takes the item away after it has been used, unless it is one of the four after the levels: the function of the game for that only calls it.
# r6: Pokemon, r4: data of the item, r7: place of the move. The rest of the function goes on at END with r4, r6 and the same stack.
PARTY = '''
@B push {r3-r7,lr}
@S push {r4-r7,lr}
@B sub sp, #24
@S sub sp, #28
 adds r7, r2, #0
 adds r6, r0, #0
 lsls r2, r3, #16
 lsrs r2, r2, #16
 adds r0, r1, #0
 movs r1, #0
 bl Load
 adds r4, r0, #0
 movs r1, #14
 bl prop
 movs r5, #0
 cmp r0, #1
 bne free
 adds r0, r6, #0
 bl Status
 adds r5, r0, #0
 movs r1, #0x12
 bl prop
 beq burn
 cmp r5, #2
 beq yes
burn:
 movs r1, #0x13
 bl prop
 beq cold
 cmp r5, #5
 beq yes
cold:
 movs r1, #0x14
 bl prop
 beq ice
 cmp r5, #4
 beq yes
ice:
 movs r1, #0x15
 bl prop
 beq numb
 cmp r5, #3
 beq yes
numb:
 movs r1, #0x16
 bl prop
 beq health
 cmp r5, #1
 beq yes
health:
 movs r1, #0xA0
 bl get
 adds r5, r0, #0
 movs r1, #0x1A
 bl prop
 bne revive
 movs r1, #0x1B
 bl prop
 beq heal
revive:
 movs r1, #0x1C
 bl prop
 bne heal
 cmp r5, #0
 beq yes
 b candy
yes:
 movs r5, #1
free:
 adds r0, r4, #0
 bl Free
 adds r0, r5, #0
@B add sp, #24
@S add sp, #28
@B pop {r3-r7,pc}
@S pop {r4-r7,pc}
heal:
 movs r1, #0x29
 bl prop
 beq candy
 cmp r5, #0
 beq candy
 movs r1, #0xA1
 bl get
 cmp r5, r0
 blo yes
candy:
 movs r1, #0x1C
 bl prop
 beq points
 movs r1, #0x9E
 bl get
 adds r5, r0, #0
 cmp r5, #100
 bhs points
 ldr r0, save
 ldr r0, [r0]
 bl EventsOf
 movs r1, #0x96
 lsls r1, r1, #4
 bl Flag
 cmp r0, #0
 bne yes
 ldr r0, save
 ldr r0, [r0]
 bl Progress
 bl Badges
 adr r1, levels
 ldrb r0, [r1, r0]
 cmp r5, r0
 blo yes
points:
 movs r1, #0x25
 bl prop
 bne raise
 movs r1, #0x26
 bl prop
 beq ether
raise:
 adds r1, r7, #0
 adds r1, #0x3E
 bl get
 cmp r0, #3
 bhs ether
 adds r1, r7, #0
 adds r1, #0x36
 bl get
 lsls r0, r0, #16
 lsrs r0, r0, #16
 movs r1, #0
 bl Points
 cmp r0, #5
 bhs yes
ether:
 movs r1, #0x27
 bl prop
 beq elixir
 adds r0, r6, #0
 adds r1, r7, #0
 bl Spent
 cmp r0, #1
 beq yes
elixir:
 movs r1, #0x28
 bl prop
 beq rest
 movs r5, #0
moves:
 adds r0, r6, #0
 adds r1, r5, #0
 bl Spent
 cmp r0, #1
 beq yes
 adds r5, #1
 cmp r5, #4
 blt moves
rest:
 b #END
prop:
 push {r3,lr}
 adds r0, r4, #0
 bl Param
 cmp r0, #0
 pop {r3,pc}
get:
 push {r3,lr}
 adds r0, r6, #0
 movs r2, #0
 bl Get
 pop {r3,pc}
used:
 push {r4,lr}
 adr r2, levels
 movs r3, #12
look:
 ldrb r4, [r2, r3]
 cmp r4, r1
 beq keep
 subs r3, #1
 cmp r3, #9
 bhs look
 adds r3, r0, #0
@B movs r0, #0xA0
@S movs r0, #0xA3
 lsls r0, r0, #2
 ldr r0, [r3, r0]
 ldrh r3, [r3]
 ldr r0, [r0, #4]
 movs r2, #1
 bl Remove
 pop {r4,pc}
keep:
 movs r0, #1
 pop {r4,pc}
.balign 4
save: .word 0
levels: .byte 0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0
'''
# Where the original functions make each call: the same order as in the code of the game.
ORDER = dict(
    B='Base Count Kind DivideS Fill Member Fainted Item DivideS Member Fainted Item Foes Foe ById Fainted DivideU Member Fainted Id Foe Player Member Data Value Value - Own Get Language Times Item Times Power Member2 Efforts '
      'Float Add - - Whole Root Float Add - - Whole Root DivideU Most',
    S='Rules Base Count Kind DivideS Fill Member Fainted Item DivideS Member Fainted Item Foes Foe ById Fainted DivideU Member Fainted Id Foe Player Member Data Value Value - Own Get Language Times Item Times Power Member2 Efforts '
      'Float Add - - Whole Root Float Add - - Whole Root Multiply64 Divide64 Most')
GAMES = dict(B=(0x21CB2D4, 0x21B6100, 648 + 148, 0x58, 0x80), S=(0x21AEE4C, 0x2199900, 704 + 160, 0x70, 0x98))

def pattern(d, first, size):
    r = ''; o = first; calls = []
    while o < first + size:
        h, l = struct.unpack_from('<HH', d, o)
        if h >> 11 == 0x1E and l >> 11 in (0x1F, 0x1D): r += '........'; calls.append(o - first); o += 4
        else: r += d[o:o + 2].hex().upper(); o += 2
    return r, calls

def build(source, original, first, known, constants, names, size, tail=0):
    pat, at = pattern(original, first, constants['size'])
    text = source
    for k, v in constants.items(): text = text.replace('#' + k, f'#{v}')
    for i, n in enumerate(names): text = re.sub(rf'bl {n}\b', f'bl #0x{0x10000 + 0x100 * i:X}', text)
    code = bytes(ks.asm(text, 0)[0]); assert len(code) <= constants['size'], (len(code), constants['size'])
    global used; used = code.find(bytes(ks.asm('push {r4,lr}\nmovs r0, r0\nmovs r3, #12', 0)[0])[:2] + code[code.find(b'\x0c\x23') - 2:code.find(b'\x0c\x23') + 2]) if b'\x0c\x23' in code else -1
    table = len(code) - size; calls = []; o = 0
    while o < table - tail - 2:
        h, l = struct.unpack_from('<HH', code, o)
        if h >> 11 == 0x1E:
            t = ((h & 0x7FF) << 12 | (l & 0x7FF) << 1) + o + 4
            if t >= 0x10000: calls.append((o, names[(t - 0x10000) // 0x100])); code = code[:o] + b'\0\0\0\0' + code[o + 4:]
            o += 4
        else: o += 2
    where = known(at)
    print(len(code), 'de', constants['size'], len(calls), 'llamadas'); assert {n for _, n in calls} <= set(where) | OTHER, {n for _, n in calls} - set(where) - OTHER
    return f'''new("{code.hex().upper()}", 0x{table:X},
        "{pat}",
        [{', '.join(f'(0x{a:X}, Call.{n})' for a, n in calls)}],
        [{', '.join(f'(0x{a:X}, Call.{n})' for n, a in where.items())}]);'''

def pick(text, game): return '\n'.join(l[2:] if l[:2] == '@' + game else l for l in text.strip('\n').split('\n') if l[:1] != '@' or l[1] == game)

# The value a wild Pokemon of Black/White is made from, drawn again until it is shiny or the draws (r7, set when it is installed) run out. The sequels already
# have that loop for the Shiny Charm. r5: what is known of the place, r4: of the Pokemon, r6: its sex.
WILD = '''
 push {r4-r7,lr}
 sub sp, #8
 movs r7, #1
 lsls r7, r7, #0
 adds r5, r0, #0
 adds r0, r1, #0
 movs r1, #0x14
 adds r4, r2, #0
 movs r6, #2
 bl Personal
 lsls r0, r0, #24
 lsrs r0, r0, #24
 bl OneSex
 cmp r0, #1
 beq again
 ldr r0, [r5, #0x28]
 lsls r0, r0, #0x14
 lsrs r0, r0, #0x1f
 beq own
 ldrb r0, [r5, #0x1c]
 cmp r0, #0
 bne other
 movs r6, #1
 b own
other:
 cmp r0, #1
 bne own
 movs r6, #0
own:
 ldrb r0, [r4, #0x10]
 cmp r0, #1
 bne second
 movs r6, #0
 b again
second:
 cmp r0, #2
 bne again
 movs r6, #1
again:
 ldrb r0, [r4, #6]
 movs r1, #0
 cmp r0, #2
 beq draw
 movs r1, #2
draw:
 movs r0, #2
 str r0, [sp]
 str r1, [sp, #4]
 ldrh r1, [r4]
 ldrb r2, [r4, #5]
 ldr r0, [r5, #0x20]
 adds r3, r6, #0
 bl Draw
 ldrb r1, [r4, #6]
 cmp r1, #2
 beq out
 ldr r1, [r5, #0x20]
 lsrs r2, r1, #16
 eors r1, r2
 adds r2, r0, #0
 eors r2, r1
 lsls r2, r2, #31
 lsls r0, r0, #1
 lsrs r0, r0, #1
 orrs r0, r2
 lsrs r2, r0, #16
 eors r2, r0
 eors r2, r1
 lsls r2, r2, #16
 lsrs r2, r2, #19
 beq out
 subs r7, #1
 bne again
out:
 add sp, #8
 pop {r4-r7,pc}
'''
WILDPLACE = (0x21A9D30, 0x98)
# Functions of the ARM9 that the original code does not call here: they are found in the ARM9.
OTHER = {'Events', 'Flag', 'AtLevel', 'EventsOf', 'Progress', 'Badges', 'Remove'}
PARTIES = dict(B=(0x21BDD78, 0x21B6240), S=(0x21A2428, 0x2199A40))
PARTYSIZE = 0x1F2

if __name__ == '__main__':
    ks = Ks(KS_ARCH_ARM, KS_MODE_THUMB); out = []
    names = sorted(({n for o in ORDER.values() for n in o.split()} | {'Load', 'Param', 'Free', 'Status', 'Get', 'Points', 'Spent', 'Personal', 'OneSex', 'Draw'}) - {'-'}) + sorted(OTHER)
    ram = int(sys.argv[7], 16)
    out.append('    private static readonly Form BlackWild = ' + build(WILD, open(sys.argv[6], 'rb').read(), WILDPLACE[0] - ram, lambda at: dict(zip(('Personal', 'OneSex', 'Draw'), at)), dict(size=WILDPLACE[1]), names, 0))
    for game, battle, party in (('B', *sys.argv[2:4]), ('S', *sys.argv[4:6])):
        start, ram, size, field, badges = GAMES[game]; order = ORDER[game].split()
        def known(at):
            assert len(at) == len(order), (len(at), len(order)); where = {}
            for a, n in zip(at, order):
                if n != '-': where.setdefault(n, a)
            return where
        full = dict(B='Black', S='Sequel')[game]
        out.append(f'    private static readonly Form {full} = ' + build(pick(SOURCE, game), open(battle, 'rb').read(), start - ram, known, dict(size=size, GAME=field, BADGES=badges), names, 12))
        start, ram = PARTIES[game]
        place = dict(Load=0x12, Param=0x1A, Free=0x24, Status=0x30, Get=0xC8, Points=0x18E, Spent=0x1B2)
        out.append(f'    private static readonly Form {full}Team = ' + build(pick(PARTY, game), open(party, 'rb').read(), start - ram, lambda at: place if set(place.values()) <= set(at) else 1 / 0, dict(size=PARTYSIZE, END=PARTYSIZE), names, 16, 4))
        out.append(f'    private const int {full}Used = 0x{used:X};')
    open(sys.argv[1], 'w', encoding='utf-8', newline='\n').write(f'''// <auto-generated>native/nds/gen5-battle/build.py</auto-generated>
#nullable enable
namespace pk3DS.Core.NDS;

internal static partial class Gen5Battle
{{
    private enum Call {{ {', '.join(names)} }}
    // The functions of the game have dots in the place of each call.
''' + '\n'.join(out) + '\n}\n')
