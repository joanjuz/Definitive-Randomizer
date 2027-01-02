"""Emulates the Gen4 mechanics on ROM copies made by --nds-own-code-real. Requires unicorn, no game data here.

usage: verify.py <folder with ADAE.nds, CPUE.nds and IPKE.nds> <original Diamond> <original Platinum> <original HeartGold>
"""
import random
import struct
import sys
from pathlib import Path
from unicorn import Uc, UC_ARCH_ARM, UC_MODE_ARM, UC_HOOK_CODE
from unicorn.arm_const import *
sys.path.insert(0, str(Path(__file__).resolve().parent))
from generate import SYMBOLS, GAMES, BASE

CODES = ('ADAE', 'CPUE', 'IPKE')
HOOKS = {  # (overlay, address) per game; see Gen4Code.cs
    'experience': ((11, 0x223A9EE), (16, 0x22490C6), (12, 0x2245AEA)), 'candy_level': ((-1, 0x2084426), (-1, 0x209656A), (-1, 0x208FEE6)),
    'wild': ((-1, 0x2066DAE), (-1, 0x2074062), (-1, 0x206E126)), 'gift': ((-1, 0x2066B84), (-1, 0x2073E38), (-1, 0x206DEF0)),
    'restore': ((-1, 0x2047F7C), (-1, 0x205272C), (-1, 0x20523E2)), 'keep': ((-1, 0x206EDD8), (-1, 0x207D610), (-1, 0x2078438)),
    'give': ((-1, 0x203784C), (-1, 0x203D214), (-1, 0x203E406)), 'use': ((75, 0x21E923A), (84, 0x223DC76), (15, 0x21FBA76)),
    'special': ((-1, 0x203FDF6), (-1, 0x2046BE6), (-1, 0x2048184)), 'common': ((-1, 0x203FDAA), (-1, 0x2046B8A), (-1, 0x204811A)),
    'price': ((6, 0x223E09C), (7, 0x224DD6C), (3, 0x22578C4)), 'amount': ((6, 0x223E11A), (7, 0x224DDFE), (3, 0x2257904)),
    'buy': ((6, 0x223E7CA), (7, 0x224E5DE), (3, 0x2257E9A)),
    'choose': ((-1, 0x206ABFC), (-1, 0x20791A8), (-1, 0x20733F8)), 'build': ((-1, 0x206AE40), (-1, 0x20793EC), (-1, 0x207363A)),
    'prize_data': ((11, 0x2234D1E), (16, 0x22431DE), (12, 0x223FB52)), 'prize': ((11, 0x2234D28), (16, 0x22431E8), (12, 0x223FB5A)),
    'repel': ((6, 0x224C258), (6, 0x2246C00), (2, 0x224BAF0)),
}
CAPS = [16, 24, 30, 34, 40, 44, 48, 54, 66]
STOP, SAVE, INFO, PARTY_A, PARTY_B, BAG, SCREEN = 0x2F00000, 0x2F10000, 0x2F20000, 0x2F30000, 0x2F38000, 0x2F40000, 0x2F50000
checks = failed = 0


def check(ok, name):
    global checks, failed
    checks += 1
    failed += not ok
    if not ok:
        print('FAIL', name)


def blz(data):
    size, extra = struct.unpack_from('<II', data, len(data)-8)
    if not extra:
        return data
    header, packed = size >> 24, size & 0xFFFFFF
    out = bytearray(data)+bytearray(extra)
    src, dst, end = len(data)-header, len(out), len(data)-packed
    while src > end:
        src -= 1
        flags = out[src]
        for _ in range(8):
            if src <= end:
                break
            if flags & 0x80:
                src -= 2
                pair = out[src] | out[src+1] << 8
                for _ in range((pair >> 12)+3):
                    dst -= 1
                    out[dst] = out[dst+(pair & 0xFFF)+3]
            else:
                src, dst = src-1, dst-1
                out[dst] = out[src]
            flags <<= 1
    return bytes(out)


class Rom:
    def __init__(self, path):
        self.b = b = Path(path).read_bytes()
        self.arm9, self.entry, self.ram, self.size = struct.unpack_from('<4I', b, 0x20)
        self.fat, self.table = struct.unpack_from('<I', b, 0x48)[0], struct.unpack_from('<I', b, 0x50)[0]

    def overlay(self, n):
        ident, ram, size, _, _, _, file, flags = struct.unpack_from('<8I', self.b, self.table+n*32)
        start, end = struct.unpack_from('<II', self.b, self.fat+file*8)
        data = self.b[start:end]
        return ram, blz(data[:flags & 0xFFFFFF]) if flags >> 24 & 1 else data


def machine(rom):
    """Runs the startup code of the game up to the end of its memory setup: decompression and autoload are the real ones."""
    uc = Uc(UC_ARCH_ARM, UC_MODE_ARM)
    uc.mem_map(0x01FF8000, 0x8000)
    uc.mem_map(0x02000000, 0x1000000)
    uc.mem_map(0x04000000, 0x10000)
    uc.mem_map(0x05000000, 0x1000)
    uc.mem_map(0x07000000, 0x1000)
    code = bytearray(rom.b[rom.arm9:rom.arm9+rom.size])
    # Out: the wait for the screen, the setup of the memory protection and the cache instructions.
    for at in range(0x800, 0xB60, 4):
        word = struct.unpack_from('<I', code, at)[0]
        if at in (0x810, 0x814) or word & 0x0F000010 == 0x0E000010:
            struct.pack_into('<I', code, at, 0xE1A00000)
    # «str r0, [r1]» after the memory has been cleared: 0x8E0 in Diamond, 0x8F0 in the others.
    end = next(at for at in (0x8E0, 0x8F0) if struct.unpack_from('<I', code, at)[0] == 0xE5810000)
    uc.mem_write(rom.ram, bytes(code))
    uc.emu_start(rom.entry, rom.ram+end)
    return uc


class Stubs(dict):
    """Functions of the game answered here: only their addresses are watched."""
    def __init__(self, game):
        self.game = game

    def __setitem__(self, address, stub):
        if address not in self:
            self.game.uc.hook_add(UC_HOOK_CODE, self.game.step, None, address, address)
        super().__setitem__(address, stub)


class Game:
    def __init__(self, index, copy, original):
        self.i = index
        self.s = {n: v[index] for n, v in SYMBOLS.items()}
        self.rom = Rom(copy)
        self.uc = machine(self.rom)
        clean = machine(Rom(original))
        name = CODES[index]
        # The memory of the game after its startup is the same, except the block and the changed instructions.
        check(self.uc.mem_read(0x1FF8000, 0x600) == clean.mem_read(0x1FF8000, 0x600), name+' ITCM')
        check(self.uc.mem_read(0x27E0000, 0x80) == clean.mem_read(0x27E0000, 0x80), name+' DTCM')
        check(self.uc.mem_read(BASE, 4) == b'DRG4', name+' block loaded')
        self.stubs = Stubs(self)
        self.uc.mem_write(STOP, b'\x00\xbe')
        self.uc.mem_write(SAVE, b'\0'*0x100)

    def step(self, uc, address, size, _):
        stub = self.stubs.get(address)
        if stub:
            r = [uc.reg_read(UC_ARM_REG_R0+i) for i in range(4)]
            value = stub(*r)
            if value is not None:
                uc.reg_write(UC_ARM_REG_R0, value & 0xFFFFFFFF)
            for i in (1, 2, 3):
                uc.reg_write(UC_ARM_REG_R0+i, 0xBAD0000+i)
            uc.reg_write(UC_ARM_REG_PC, uc.reg_read(UC_ARM_REG_LR))

    def load(self, hook):
        overlay, address = HOOKS[hook][self.i]
        if overlay >= 0:
            ram, data = self.rom.overlay(overlay)
            self.uc.mem_write(ram, data)
        return address

    def run(self, start, end, regs, stack=()):
        for i in range(13):
            self.uc.reg_write(UC_ARM_REG_R0+i, regs.get(i, 0x5000+i))
        sp = 0x2EFF000
        self.uc.mem_write(sp, struct.pack('<%dI' % len(stack), *stack) if stack else b'')
        self.uc.reg_write(UC_ARM_REG_SP, sp)
        self.uc.reg_write(UC_ARM_REG_LR, STOP | 1)
        self.uc.emu_start(start | 1, end, count=20000000)
        pc = self.uc.reg_read(UC_ARM_REG_PC)
        assert pc == end, f'{CODES[self.i]} {start:x} stopped at {pc:x}'
        return [self.uc.reg_read(UC_ARM_REG_R0+i) for i in range(8)], self.uc.reg_read(UC_ARM_REG_SP)-sp

    def info(self, badges, league, trainer=0x12345678):
        self.uc.mem_write(INFO+0x10, struct.pack('<I', trainer))
        self.uc.mem_write(INFO+0x1A, bytes([(1 << badges)-1, 0, 0, league]))
        self.stubs[self.s['SAVE_POINTER']] = lambda *r: SAVE
        self.stubs[self.s['TRAINER_INFO']] = lambda *r: INFO if r[0] == SAVE else 0

    def config(self, at, kind, *values):
        self.uc.mem_write(BASE+at, struct.pack('<%d%s' % (len(values), kind), *values))


def shiny(pid, trainer):
    x = pid ^ trainer
    return (x ^ x >> 16) & 0xFFFF < 8


def candies(g, name):
    s, uc = g.s, g.uc
    start = (0x20765EC, 0x2085C50, 0x2081C50)[g.i]
    app, screen, party, bag = 0x2F9C000, 0x2F9E000, 0x2F98000, 0x2F99000
    state = s['PARTY_SLOT']+2
    keys = s['KEYS']
    calls = []
    level = [0]
    left = [0]
    before = dict(g.stubs)
    for a in before:
        g.stubs[a] = None
    g.stubs[s['CAN_USE_ITEM']] = lambda p, item, slot, *r: int(level[0] < 60) if (p, item, slot) == (party, 50, 4) else 99

    def take(b, item, n, *r):
        assert (b, item, n) == (bag, 50, 1)
        left[0] -= left[0] > 0
        return int(left[0] >= 0 and not empty.pop())
    empty = []
    g.stubs[s['TAKE_ITEM']] = lambda *r: (empty.append(left[0] == 0), take(*r))[1]

    def use(a):
        assert a == app
        level[0] += 1
        calls.append('up')
        uc.mem_write(app+state, b'\0')
    g.stubs[s['USE_CANDY']] = lambda a, *r: use(a)
    printing = [0]
    g.stubs[s['PRINTER_ACTIVE']] = lambda i, *r: int(i == 0x31 and printing[0] > 0)

    def frame():
        r, moved = g.run(start, STOP, {0: app, 4: 44, 5: 55, 6: 66, 7: 77})
        check(r[4:8] == [44, 55, 66, 77] and moved == 0 and r[0] == 5, name+' candy frame')

    def reset(value, held, n, lev, candies_left):
        uc.mem_write(app, bytes(0x1000))
        uc.mem_write(app+state, bytes([value]))
        uc.mem_write(app+state-3, b'\x31')
        uc.mem_write(app+state-2, b'\x04')
        uc.mem_write(app+s['PARTY_SCREEN'], struct.pack('<I', screen))
        uc.mem_write(screen, struct.pack('<II', party, bag)+bytes(0x80))
        uc.mem_write(screen+s['USED_ITEM'], struct.pack('<H', 50))
        uc.mem_write(screen+s['USED_ITEM']+0x10, struct.pack('<I', 9))
        uc.mem_write(keys+0x44, struct.pack('<II', held, 0))
        uc.mem_write(BASE+0x44, b'\0\0')
        level[0], left[0], printing[0] = lev, candies_left, n
        calls.clear()
    now = lambda: uc.mem_read(app+state, 1)[0]
    # The message of the level first, a moment, and straight to the moves.
    for held in (0x100, 0x300):
        reset(0, held, 1, 20, 5)
        frame()
        check(now() == 0, name+' waits for the message')
        printing[0] = 0
        for i in range(9):
            frame()
        check(now() == 0, name+' waits a moment')
        frame()
        check(now() == 3 and struct.unpack('<I', uc.mem_read(screen+s['USED_ITEM']+0x10, 4))[0] == 0, name+' goes on to the moves')
    # After the moves: another candy. Not with the highest level, without candies or without R: there the game goes on (its evolution is not run here).
    reset(6, 0x100, 0, 20, 5)
    frame()
    check(calls == ['up'] and now() == 0 and left[0] == 4, name+' another candy')
    ours = struct.unpack('<HH', uc.mem_read(start+4, 4))
    entry = start+8+(((ours[0] & 0x7FF) << 21 & 0xFFFFFFFF) - ((ours[0] & 0x400) << 22) >> 9)+((ours[1] & 0x7FF) << 1)
    for held, lev, n in ((0, 20, 5), (0x100, 60, 5), (0x100, 20, 0), (0xEFF, 20, 5)):
        for value in range(7):
            if held == 0x100 and value != 6:
                continue
            reset(value, held, 0, lev, n)
            r, moved = g.run(entry, STOP, {0: app, 1: state, 2: 5, 3: 6, 5: 55, 6: 66})
            check(r[0] == value and r[1] == state and r[4:7] == [app, 55, 66] and moved == 0 and not calls and now() == value, f'{name} as in the game {held:x} {lev} {n} {value}')
    for value in (1, 2, 3, 4, 5):
        reset(value, 0x100, 0, 20, 5)
        r, moved = g.run(entry, STOP, {0: app, 1: state, 5: 55, 6: 66})
        check(r[0] == value and not calls and now() == value, f'{name} state {value}')
    for a in g.stubs:
        g.stubs[a] = before.get(a)


def natures(g, name):
    s, uc = g.s, g.uc
    table, command = ((0x20F355C, 0x21E), (0x20EAC58, 0x21E), (0x20FAD00, 0x1DB))[g.i]
    entry = struct.unpack('<I', uc.mem_read(table+command*4, 4))[0]
    context, script, heap = 0x2F92000, 0x2F93000, 0x2F94000
    # Another use of the old command goes on doing nothing.
    uc.mem_write(context, bytes(0x100))
    uc.mem_write(context+8, struct.pack('<I', script))
    uc.mem_write(script, struct.pack('<4H', 0x1234, 1, 2, 3))
    r, moved = g.run(entry, STOP, {0: context, 4: 44})
    check(r[0] == 0 and r[4] == 44 and moved == 0 and uc.mem_read(context+8, 4) == struct.pack('<I', script), name+' old command')
    # Encrypted Pokemon built here: header, four blocks in the order of the personality, and the part of the party.
    orders = [(a, b, c, d) for a in range(4) for b in range(4) for c in range(4) for d in range(4) if len({a, b, c, d}) == 4]

    def crypt(data, seed):
        out = bytearray(data)
        for i in range(0, len(out), 2):
            seed = (seed*0x41C64E6D+0x6073) & 0xFFFFFFFF
            struct.pack_into('<H', out, i, struct.unpack_from('<H', out, i)[0] ^ seed >> 16)
        return bytes(out)

    def place(pid):
        return orders[(pid >> 13 & 31) % 24]

    def build(pid, species, trainer, seed):
        blocks = [bytearray((seed*(i+3)+j*7+b) & 0xFF for j in range(32)) for b in range(4) for i in [b]]
        struct.pack_into('<HHII', blocks[0], 0, species, 0, trainer, 125000)
        blocks[0][13] = 0
        struct.pack_into('<6B', blocks[0], 16, 40, 30, 20, 10, 5, 1)
        struct.pack_into('<I', blocks[1], 16, 0x2AAAAAAA & 0x3FFFFFFF)
        body = b''.join(bytes(blocks[b]) for b in place(pid))
        check_sum = sum(struct.unpack('<64H', body)) & 0xFFFF
        party = bytearray(0xEC-0x88)
        struct.pack_into('<IBBHHHHHHH', party, 0, 0, 50, 0, 60, 120, 1, 1, 1, 1, 1)
        return struct.pack('<IHH', pid, 0, check_sum)+crypt(body, check_sum)+crypt(party, pid), blocks

    def read(raw):
        pid, _, total = struct.unpack_from('<IHH', raw)
        body = crypt(raw[8:0x88], total)
        check(sum(struct.unpack('<64H', body)) & 0xFFFF == total, name+' checksum')
        order, blocks = place(pid), [None]*4
        for i, b in enumerate(order):
            blocks[b] = body[i*32:i*32+32]
        return pid, blocks, struct.unpack_from('<IBBHHHHHHH', crypt(raw[0x88:], pid))

    party, base = 0x2F98000, (0x20F0000, 0x2100000, 0x2110000)
    saved = {a: g.stubs.get(a) for a in (s['GET_PARTY'], s['PARTY_MEMBER'], s['NATURE_OF'], s['GET_VALUE'], s['SET_VALUE'], s['DIVIDE'])}
    # None: the real function (a second hook at the same address would answer twice).
    for a in saved:
        g.stubs[a] = None
    g.stubs[s['GET_PARTY']] = lambda *r: party
    g.stubs[s['PARTY_MEMBER']] = lambda p, slot, *r: party+slot*0xEC if p == party and slot < 6 else 0
    # The memory a Pokemon borrows, and the base statistics: 100 in everything, the experience curve as it is asked.
    alloc, free = {0: (0x20669C0, 0x2016A18), 1: (0x2073C74, 0x20181C4), 2: (0x206DD2C, 0x201AB0C)}[g.i]
    g.stubs[alloc] = lambda *r: uc.mem_write(heap, bytes(0x200)) or heap
    g.stubs[free] = lambda *r: None
    # Variables: numbers under 0x4000 are themselves.
    calculated = []
    g.stubs[s['LEVEL_AND_STATS']] = lambda mon, *r: calculated.append(mon)
    result = 0x2F9A000
    g.stubs[s['VARIABLE_POINTER']] = lambda system, var, *r: result if var == 0x800C else 0
    g.stubs[s['GET_VARIABLE']] = lambda system, var, *r: var
    letter = lambda p: ((p >> 24 & 3) << 6 | (p >> 16 & 3) << 4 | (p >> 8 & 3) << 2 | p & 3) % 28
    seed, tried, missed = 7, 0, 0
    for case in range(12):
        seed = (seed*0x41C64E6D+0x3039) & 0xFFFFFFFF
        pid, trainer = seed ^ seed << 7 & 0xFFFFFFFF, 0x12345678
        if case % 3 == 1:       # shiny
            pid = pid & 0xFFFF | (pid ^ 0x1234 ^ 0x5678 ^ case % 8) << 16 & 0xFFFFFFFF
        species = 201 if case % 3 == 2 else 25+case
        raw, blocks = build(pid, species, trainer, seed)
        for nature in range(25):
            slot = nature % 6
            uc.mem_write(party, b'\xAA'*0xEC*6)
            uc.mem_write(party+slot*0xEC, raw)
            uc.mem_write(context+8, struct.pack('<I', script))
            uc.mem_write(script, struct.pack('<4H', 0x4D4E, slot, nature, 0x800C))
            uc.mem_write(result, b'\x77\x77')
            calculated.clear()
            r, moved = g.run(entry, STOP, {0: context, 4: 44, 5: 55, 6: 66, 7: 77})
            done, now = struct.unpack('<H', uc.mem_read(result, 2))[0], bytes(uc.mem_read(party+slot*0xEC, 0xEC))
            check(r[0] == 0 and r[4:8] == [44, 55, 66, 77] and moved == 0 and struct.unpack('<I', uc.mem_read(context+8, 4))[0] == script+8, name+' nature command returns')
            if pid % 25 == nature or not done and species == 201:
                missed += pid % 25 != nature
                check(done == 0 and now == raw and not calculated, name+' same nature')
                continue
            tried += 1
            new, after, stats = read(now)
            shine = lambda p: (trainer ^ trainer >> 16 ^ p ^ p >> 16) & 0xFFFF
            check(done == 1 and new % 25 == nature and new & 0xFF == pid & 0xFF or species == 201 and new % 25 == nature, f'{name} nature {nature}')
            check(new & 1 == pid & 1 and (shine(new) < 8) == (shine(pid) < 8) and (species != 201 or letter(new) == letter(pid)), f'{name} the same Pokemon {pid:08x} {new:08x}')
            check([bytes(b) for b in blocks] == [bytes(b) for b in after] and stats[1] == 50 and stats[3:5] == (60, 120) and calculated == [party+slot*0xEC], name+' nothing else changed')
            rest = bytes(uc.mem_read(party, 0xEC*6))
            check(rest[:slot*0xEC]+rest[slot*0xEC+0xEC:] == b'\xAA'*0xEC*5, name+' the rest of the party')
    check(missed < 3, name+' natures out of reach')
    print('  natures changed', tried, 'out of reach', missed)
    for a in (alloc, free, s['LEVEL_AND_STATS'], s['VARIABLE_POINTER'], s['GET_VARIABLE']):
        g.stubs[a] = None
    for a, stub in saved.items():
        g.stubs[a] = stub


def run(index, copy, original):
    g, name = Game(index, copy, original), CODES[index]
    s, uc, rng = g.s, g.uc, random.Random(index)
    u16 = lambda at: struct.unpack('<H', uc.mem_read(at, 2))[0]
    check(u16(BASE+8) == 300 and u16(BASE+10) == 64 and list(uc.mem_read(BASE+16, 9)) == CAPS, name+' configuration')
    check([u16(BASE+at) for at in (0x22, 0x24, 0x26)] == [134, 133, 132], name+' items')
    texts = [u16(BASE+at) for at in (0x30, 0x32, 0x34)]

    # Experience: percentage, then the cap of the badges. The curve here is level cubed.
    at = g.load('experience')
    g.stubs[s['GET_VALUE']] = lambda m, field, *r: {5: 25}[field] if m == 0x777 else 0
    g.stubs[s['EXP_AT_LEVEL']] = lambda species, level, *r: level**3 if species == 25 else 0
    divide = lambda a, b, *r: a//b
    g.stubs[s['DIVIDE'] & ~1] = divide
    for percent in (0, 10, 50, 100, 300, 1000):
        g.config(8, 'H', percent)
        for badges in range(9):
            for league in (0, 1):
                g.info(badges, league)
                cap = 100 if league else CAPS[badges]
                for has in (cap**3-1, cap**3, cap**3+50, (cap-1)**3, 1000):
                    for won in (0, 1, 77, 5000, 60000):
                        stack = [0]*32
                        stack[s['NEW_EXP']//4], stack[s['TOTAL_EXP']//4] = has, won
                        r, moved = g.run(at, at+4, {6: 0x777}, stack)
                        want = won*percent//100 if percent and won else won
                        want = max(want, 1) if won else 0
                        want = want if cap == 100 else min(want, max(0, cap**3-has))
                        kept = struct.unpack('<I', uc.mem_read(0x2EFF000+s['TOTAL_EXP'], 4))[0]
                        check(r[0] == want == kept and r[1] == has and moved == 0 and r[6] == 0x777, f'{name} experience {percent} {badges} {league} {has} {won}: {r[0]} {want}')

    # Candy: at the cap the level reads as 100.
    at = g.load('candy_level')
    for badges in range(9):
        for league in (0, 1):
            g.info(badges, league)
            cap = 100 if league else CAPS[badges]
            for level in (1, cap-1, cap, min(100, cap+1), 100):
                g.stubs[s['GET_VALUE']] = lambda *r: level
                r, moved = g.run(at, at+4, {4: 44})
                check(r[0] == (100 if level >= cap else level) and moved == 0 and r[4] == 44, f'{name} candy {badges} {league} {level}')

    # Shiny: the number of tries, the nature asked for and the odds.
    tries, trainer = 64, 0x12345678
    g.info(0, 0, trainer)
    g.stubs[s['NATURE_OF']] = lambda pid, *r: pid % 25
    g.stubs[s['RANDOM']] = lambda *r: rng.getrandbits(16)
    at = g.load('wild')
    g.config(0x40, 'I', 0)
    found = 0
    for n in range(40):
        nature, count, lucky = rng.randrange(25), 0, rng.randrange(1, 2*tries)
        while True:
            # A shiny one comes at a known try, or never.
            pid = rng.getrandbits(32) // 25 * 25 + nature
            while pid > 0xFFFFFFFF or shiny(pid, trainer) != (count+1 == lucky):
                half = rng.getrandbits(16)
                pid = half << 16 | half ^ trainer >> 16 ^ trainer & 0xFFFF ^ rng.randrange(8) if count+1 == lucky else rng.getrandbits(32)
                pid = pid if pid % 25 == nature else 1 << 32
            r, moved = g.run(at, at+4, {0: pid, 4: nature, 5: pid, 6: 66})
            count += 1
            if moved or r[6] != 66 or r[4] != nature or r[5] != pid:
                check(False, name+' wild registers')
            if r[0] == nature:
                break
        check(count == min(lucky, tries), f'{name} wild stopped at {count}, {lucky}')
        found += shiny(pid, trainer)
    check(0 < found < 40, f'{name} wild both ends {found}')
    r, _ = g.run(at, at+4, {0: 4, 4: 3, 5: 4})
    check(r[0] == 4, name+' wild other nature')
    at = g.load('gift')
    for n in range(40):
        low, drawn, lucky = rng.getrandbits(16), [], rng.randrange(1, 2*tries)
        def draw(*r):
            # In the game: high half of the first; afterwards low and high of each new try.
            attempt = (len(drawn)+1)//2+1
            if len(drawn) % 2:
                value = rng.getrandbits(16)
            else:
                other = drawn[-1] if drawn else low
                value = other ^ trainer >> 16 ^ trainer & 0xFFFF ^ (3 if attempt == lucky else 0x8003)
            drawn.append(value)
            return value
        g.stubs[s['RANDOM']] = draw
        r, moved = g.run(at, at+4, {4: low, 5: 55, 6: 66, 7: 77})
        check(moved == 0 and r[5:8] == [55, 66, 77] and r[0] == drawn[-1] and r[4] == (drawn[-2] if len(drawn) > 1 else low)
              and len(drawn) == 2*min(lucky, tries)-1 and shiny(r[0] << 16 | r[4], trainer) == (lucky <= tries), f'{name} gift {len(drawn)} {lucky}')

    # Items back after the battle: matched by personality, also with the party in another order.
    at = g.load('restore')
    for _ in range(60):
        size = rng.randrange(1, 7)
        before = [(rng.getrandbits(32), rng.choice((0, 149, 234))) for _ in range(size)]
        after = [[p, rng.choice((i, 0, 270))] for p, i in before]
        rng.shuffle(after)
        extra = rng.random() < .3 and size < 6
        if extra:
            after.append([rng.getrandbits(32), 5])
        uc.mem_write(PARTY_A+4, struct.pack('<I', len(after)))
        uc.mem_write(PARTY_B+4, struct.pack('<I', size))
        copied = []
        g.stubs[s['PARTY_MEMBER']] = lambda party, i, *r: party+0x100*(i+1)
        def value(member, field, *r):
            party, i = (PARTY_A, after) if member < PARTY_B else (PARTY_B, before)
            return i[(member-party)//0x100-1][{0: 0, 6: 1}[field]]
        def store(member, field, pointer, *r):
            assert field == 6 and member < PARTY_B
            after[(member-PARTY_A)//0x100-1][1] = u16(pointer)
        g.stubs[s['GET_VALUE']], g.stubs[s['SET_VALUE']] = value, store
        g.stubs[s['PARTY_COPY']] = lambda a, b, *r: copied.append((a, b))
        got = {p: i for p, i in after}
        _, moved = g.run(at, at+4, {0: PARTY_A, 1: PARTY_B})
        check(copied == [(PARTY_A, PARTY_B)] and moved == 0 and all(dict(map(tuple, after))[p] == (i or got[p]) for p, i in before) and (not extra or after[-1][1] == 5), name+' persistent items')

    # Endless objects: they are not taken away, and they are given once.
    at = g.load('keep')
    for item in (134, 133, 132, 131, 130, 50, 0, 1):
        stack = [0]*3+[41, 51, 61, 71, STOP | 1]
        if item >= 130:
            r, moved = g.run(at, STOP, {0: BAG, 1: item}, stack)
            check(r[0] == 1 and moved == 32 and r[4:8] == [41, 51, 61, 71], f'{name} keep {item}')
        else:
            r, moved = g.run(at, at+4, {0: BAG, 1: item, 2: 9}, stack)
            check(r[6] == BAG and r[7] == item and r[2] == 9 and moved == 0, f'{name} take {item}')
    at, bag = g.load('give'), []
    g.stubs[s['GET_BAG']] = lambda *r: BAG
    g.stubs[s['FIND_ITEM']] = lambda b, item, n, *r: BAG+4 if b == BAG and n == 1 and item in bag else 0
    g.stubs[s['ADD_ITEM']] = lambda b, item, n, *r: bag.append(item) or 1
    for _ in range(2):
        r, moved = g.run(at, at+4, {0: SAVE})
        check(r[0] == BAG and sorted(bag) == [130, 131, 132, 133, 134] and moved == 0, name+' give')

    # The two items that open a script: the game asks its table for the use, from the menu and with the button.
    getter, uses = (0x205CE48, 0x20683F4, 0x2064980)[index], (23, 25, 30)[index]
    for kind in range(3):
        table = (0x20F7260, 0x20EF79C, 0x20FE264)[index]
        for use in range(uses):
            r, _ = g.run(getter, STOP, {0: kind, 1: use})
            check(r[0] == struct.unpack('<I', uc.mem_read(table+use*12+kind*4, 4))[0], f'{name} use table {kind} {use}')
    menu, field, can = (g.run(getter, STOP, {0: kind, 1: uses})[0][0] for kind in range(3))
    started, context = [], 0x2F90000
    uc.mem_write(context, struct.pack('<I', 0x777)+bytes(0x40))
    uc.mem_write(context+(0x24 if index == 2 else 0x28), struct.pack('<H', 131))
    g.stubs[s['SCRIPT_FROM_MENU'] & ~1] = lambda data, _, script, *r: started.append((data, script))
    _, moved = g.run(menu, STOP, {0: context, 1: 5})
    check(can == 0 and started == [(context, 2000+(50, 58, 72)[index])] and moved == 0, name+' script from the menu')
    started.clear()
    if index < 2:
        g.stubs[s['SCRIPT_IN_FIELD']] = lambda data, script, *r: started.append((data, script))
    else:
        g.stubs[0x201AA8C] = lambda heap, size, *r: 0x2F91000 if size == 12 else 0
        g.stubs[s['CREATE_TASK']] = lambda system, task, data, *r: started.append((system, task, *struct.unpack('<IHHHH', uc.mem_read(data, 12))))
    r, moved = g.run(field, STOP, {0: context})
    check(r[0] == 0 and moved == 0 and started == [(context, 2000+(50, 58)[index]) if index < 2 else (0x777, 0x2064AD1, 2072, 131, 0, 0, 0)], f'{name} script with the button {started}')

    # The mint: with the real functions of the game, on Pokemon made by the game itself.
    natures(g, name)
    candies(g, name)

    # Use: repel on and off, cure, and the rest as in the game.
    at, said, healed = g.load('use'), [], []
    steps = 0x2F60000
    g.stubs[s['BAG_ENCOUNTERS'] & ~1] = lambda screen, *r: 0x99 if screen == SCREEN else 0
    g.stubs[s['REPEL_STEPS']] = lambda data, *r: steps if data == 0x99 else 0
    g.stubs[s['PLAY_EFFECT']] = lambda effect, *r: 0
    g.stubs[s['NEW_STRING']] = lambda bank, line, *r: said.append((bank, line)) or 0xABC
    g.stubs[s['GET_PARTY']] = lambda save, *r: PARTY_A if save == SAVE else 0
    g.stubs[s['HEAL_PARTY']] = lambda party, *r: healed.append(party)
    uc.mem_write(SCREEN+s['BAG_TEXTS'], struct.pack('<I', 0x88))
    uc.mem_write(steps, b'\0')
    for item, line, left in ((133, 0, 255), (133, 1, 0), (133, 0, 255), (132, 2, 255)):
        uc.mem_write(SCREEN+s['BAG_COUNT'], b'\1\0')
        r, moved = g.run(at, at+4, {4: SCREEN, 5: item, 6: 66})
        check(r[5] == 0xABC and r[4] == SCREEN and r[6] == 66 and moved == 0 and said[-1] == (0x88, texts[line]) and uc.mem_read(steps, 1)[0] == left and u16(SCREEN+s['BAG_COUNT']) == 0, f'{name} use {item} {line}')
    check(healed == [PARTY_A], name+' cure')
    r, moved = g.run(at, STOP, {4: SCREEN, 5: 68}, [3, 4, 5, STOP | 1])
    check(r[0] == 0 and moved == 16 and r[4:6] == [4, 5], name+' use another')
    at = g.load('repel')
    for left in (0, 1, 100, 254, 255):
        uc.mem_write(steps, bytes([left]))
        r, moved = g.run(at, at+4, {0: steps})
        zero = bool(uc.reg_read(UC_ARM_REG_CPSR) >> 30 & 1)
        check(zero == (left in (0, 255)) and r[0] == steps and moved == 0, f'{name} repel step {left}')

    # The main counter: what the game sells at each number of badges, and the new products (2, 4 and 5 badges).
    start = (0x203FD36, 0x2046B16, 0x20480A2)[index]
    sp = 0xC if index == 2 else 4
    ordinary = {4: 0, 17: 0, 18: 0, 22: 0, 26: 1, 21: 1, 19: 1, 20: 1, 78: 1, 79: 1, 3: 3, 28: 3, 76: 3, 2: 5, 25: 5, 27: 5, 77: 5, 24: 7, 23: 8}
    new = {**dict.fromkeys(range(80, 86), 2), **dict.fromkeys(range(107, 111), 4), **dict.fromkeys((221, 233, 235, 252, 226, 227, *range(321, 328)), 5), 129: 6}
    for badges in range(9 if index < 2 else 17):
        g.run(start, start+0x6A, {4: 0, 6: badges}, [0x11111111]*40)
        raw = struct.unpack('<64H', uc.mem_read(0x2EFF000+sp, 128))
        sold = raw[:raw.index(0xFFFF)]
        check(len(sold) == len(set(sold)) and set(sold) == {i for i, b in {**ordinary, **new}.items() if b <= badges}, f'{name} shop {badges} {sold}')

    # Single purchase in every special shop, with the flag functions of the game (4 has no limit in these copies).
    flags, screen, opened = 0x2F70000, 0x2F80000, []
    uc.mem_write(flags, b'\0'*0x500)
    g.info(0, 0)
    g.stubs[s['GET_FLAGS']] = lambda save, *r: flags if save == SAVE else 0
    g.stubs[s['SHOP_START_THUMB'] & ~1] = lambda *r: opened.append((*r, struct.unpack('<I', uc.mem_read(uc.reg_read(UC_ARM_REG_SP), 4))[0])) or 1
    g.stubs[s['SHOP_PRICE']] = lambda shop, item, *r: item*10
    g.stubs[s['ADD_ITEM']] = lambda *r: 1
    at = {h: g.load(h) for h in ('special', 'common', 'price', 'amount', 'buy')}
    pointers = struct.unpack('<%dI' % (19, 20, 30)[index], uc.mem_read(s['SPECIAL_SHOPS'], 4*(19, 20, 30)[index]))
    kind = s['MART_TYPE']
    def enter(hook, pointer):
        r, moved = g.run(at[hook], at[hook]+4, {0: 1, 1: 2, 2: pointer, 3: 0, 4: 44, 5: 55}, [77]*4)
        check(opened.pop() == (1, 2, pointer, 0, 77) and moved == 0 and r[4:6] == [44, 55], f'{name} shop opens {hook}')
    def ask(item):
        uc.mem_write(screen+kind, struct.pack('<BHHh', 0, item, 1, 0)[:5])
        r, moved = g.run(at['price'], at['price']+4, {0: screen, 1: item, 4: 44, 5: screen})
        check(moved == 0 and r[4:6] == [44, screen] and r[0] in (item*10, 0xFFFFFFFF), f'{name} price {item}')
        return r[0] == item*10
    def most(item, money):
        uc.mem_write(screen+0x300, struct.pack('<H', money))
        r, moved = g.run(at['amount'], at['amount']+4, {1: 0x300, 4: 44, 5: screen})
        flag = uc.reg_read(UC_ARM_REG_CPSR)
        check(moved == 0 and r[1] == 0x300 and r[4:6] == [44, screen] and r[0] == u16(screen+0x300)
              and (not flag >> 29 & 1 or bool(flag >> 30 & 1)) == (r[0] <= 99), f'{name} amount {item}')
        return r[0]
    def buy(item):
        r, moved = g.run(at['buy'], at['buy']+4, {0: BAG, 1: item, 2: 1, 3: 11, 4: screen, 5: 55})
        check(r[0] == 1 and r[4:6] == [screen, 55] and moved == 0, f'{name} buy {item}')
    used = set()
    lists = []
    for pointer in pointers:
        raw = struct.unpack('<20H', uc.mem_read(pointer, 40))
        lists.append(raw[:raw.index(0xFFFF)])
    for pointer, items in zip(pointers, lists):
        enter('special', pointer)
        for item in items:
            check(ask(item), f'{name} on sale {item}')
            check(most(item, 150) == (150 if item == 4 else 1), f'{name} limit {item}')
            before = bytes(uc.mem_read(flags, 0x500))
            buy(item)
            after = bytes(uc.mem_read(flags, 0x500))
            new = [8*i+b for i in range(0x500) for b in range(8) if (before[i] ^ after[i]) >> b & 1]
            first = 8*(0x2E0 if index == 2 else 0x240)
            check(len(new) == (item != 4) and all(first+(2516 if index == 2 else 2549) <= n < first+2720 and n not in used for n in new), f'{name} flag {item} {new}')
            used.update(new)
            check(ask(item) == (item == 4), f'{name} only once {item}')
    for pointer, items in zip(pointers, lists):
        enter('special', pointer)
        check([ask(i) for i in items] == [i == 4 for i in items], name+' remembers')
    enter('common', pointers[0])
    check(all(ask(i) and most(i, 77) == 77 for i in lists[0]), name+' the main counter has no limit')
    print('  special products', sum(map(len, lists)))

    # Several teams: the same file for the data, the team and the prize; every team comes out.
    asked = []
    g.stubs[s['TRAINER_DATA']] = lambda i, to, *r: asked.append(('d', i, to))
    g.stubs[s['TRAINER_TEAM']] = lambda i, to, *r: asked.append(('t', i, to))
    at = {h: g.load(h) for h in ('choose', 'build', 'prize_data', 'prize')}
    rows, where = {}, BASE+0x190
    while u16(where):
        rows[u16(where)] = (u16(where+2) & 0x3FFF, u16(where+2) >> 14)
        where += 4
    check(20 < len(rows) <= 160, name+' trainers with several teams')
    draws = iter(range(1 << 30))
    g.stubs[s['RANDOM']] = lambda *r: next(draws)*7919 & 0xFFFF
    for trainer in [*rows, *[t for t in range(1, 700) if t not in rows][:60]]:
        seen = {}
        for _ in range(120 if trainer in rows else 2):
            asked.clear()
            r, moved = g.run(at['choose'], at['choose']+4, {0: trainer, 1: 0x3000100, 4: 44, 5: 55, 6: 66})
            check(moved == 0 and r[4:7] == [44, 55, 66], name+' choose keeps registers')
            g.run(at['build'], at['build']+4, {0: trainer, 1: 0x3000200})
            g.run(at['prize_data'], at['prize_data']+4, {0: trainer, 1: 0x3000300})
            r, moved = g.run(at['prize'], at['prize']+4, {0: trainer, 1: 0x3000400, 4: 44})
            check(moved == 0 and r[4] == 44, name+' prize keeps registers')
            file = asked[0][1]
            check(asked == [('d', file, 0x3000100), ('t', file, 0x3000200), ('d', file, 0x3000300), ('t', file, 0x3000400)], f'{name} team of {trainer} {asked}')
            seen[file] = seen.get(file, 0)+1
        first, count = rows.get(trainer, (0, 0))
        check(set(seen) == {trainer, *range(first, first+count)}, f'{name} teams of {trainer} {seen}')
        check(trainer not in rows or min(seen.values()) >= 120//(count+1)//2, f'{name} chances of {trainer} {seen}')
    print('  trainers with several teams', len(rows))


if __name__ == '__main__':
    folder = Path(sys.argv[1])
    for index in [int(sys.argv[5])] if len(sys.argv) > 5 else range(3):
        before = checks
        run(index, folder/(CODES[index]+'.nds'), sys.argv[2+index])
        print(GAMES[index], checks-before)
    print(f'{checks} checks, {failed} failed')
    sys.exit(bool(failed))
