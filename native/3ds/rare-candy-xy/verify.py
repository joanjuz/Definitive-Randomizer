"""Run the X/Y Rare Candy routine in Unicorn, inside the patched DllBag.cro.

usage: verify.py <DllBag.cro with several Rare Candies installed>

The branches, the registers and the stack of the module are real; «can it be used», «take one from the Bag», the quantity window and the rest of
the flow are stubs. This is not gameplay evidence. Nothing is written.
"""
import struct
import sys
from pathlib import Path
from unicorn import Uc, UC_ARCH_ARM, UC_MODE_ARM, UC_HOOK_CODE
from unicorn.arm_const import *

LOAD, PAGE, RAM, STACK, STOP = 0xa00000, 0x660000, 0x800000, 0x900000, 0xc00000
STATE = 0x660ff0
SAVED = [UC_ARM_REG_R4, UC_ARM_REG_R5, UC_ARM_REG_R6, UC_ARM_REG_R7, UC_ARM_REG_R8, UC_ARM_REG_R9]
checks = 0


def need(condition, text):
    global checks
    checks += 1
    if not condition:
        raise SystemExit('FAIL: '+text)


class Bag:
    def __init__(self, module, item=0x32, owned=99, level=1, cap=100):
        self.uc = uc = Uc(UC_ARCH_ARM, UC_MODE_ARM)
        for at, size in ((LOAD, 0x20000), (PAGE, 0x1000), (RAM, 0x4000), (STACK, 0x10000), (STOP, 0x1000)):
            uc.mem_map(at, size)
        uc.mem_write(LOAD, module)
        self.use, self.data, self.parts, self.ui = RAM, RAM+0x400, RAM+0x800, RAM+0xc00
        self.owned, self.level, self.cap, self.windows, self.uses, self.rest = owned, level, cap, [], 0, None
        self.word(self.use+0x4c, self.data)
        self.word(self.use+0x54, 0x1234)
        self.word(self.use+8, self.parts)
        self.word(self.parts+0x30, 0x5678)
        self.word(self.data, self.ui)
        self.word(self.data+4, 0x4444)
        self.word(self.data+0x58, 0x7777)
        self.word(self.data+0x130, 0x9999)
        self.half(self.data+0x4c, item)
        self.half(self.data+0x4e, owned)
        uc.hook_add(UC_HOOK_CODE, self.step)

    def word(self, at, value): self.uc.mem_write(at, struct.pack('<I', value))
    def half(self, at, value): self.uc.mem_write(at, struct.pack('<H', value))
    def read(self, at): return struct.unpack('<I', self.uc.mem_read(at, 4))[0]
    def reg(self, r): return self.uc.reg_read(r)

    def ret(self, value=None):
        if value is not None:
            self.uc.reg_write(UC_ARM_REG_R0, value)
        for r in (UC_ARM_REG_R1, UC_ARM_REG_R2, UC_ARM_REG_R3, UC_ARM_REG_R12):
            self.uc.reg_write(r, 0xdeadbeef)
        self.uc.reg_write(UC_ARM_REG_PC, self.reg(UC_ARM_REG_LR))

    def step(self, uc, address, size, _):
        at = address-LOAD
        r0, r1, r2, r3 = (self.reg(r) for r in (UC_ARM_REG_R0, UC_ARM_REG_R1, UC_ARM_REG_R2, UC_ARM_REG_R3))
        if at == 0x428:
            need((r0, r1, r3) == (0x7777, 0x32, 0x1234) and r2 == 4, 'arguments of «can it be used»')
            self.ret(int(self.level < self.cap))
        elif at == 0x500:
            need((r0, r1, r2, r3) == (0x5678, 0x32, 1, 0x1234), 'arguments of «take one from the Bag»')
            self.owned -= 1
            self.ret()
        elif at == 0xa12c:
            need(r0 == self.ui, 'the window belongs to the Bag')
            self.windows.append(r1)
            self.ret()
        elif at in (0x2b04, 0x6ab4, 0x3710):
            self.rest = at
            uc.emu_stop()
        elif address == STOP:
            uc.emu_stop()

    def call(self, start, regs, sp=STACK+0x8000, lr=STOP):
        self.rest = None
        for i, r in enumerate(SAVED):
            self.uc.reg_write(r, 0x100+i)
        for r, value in regs.items():
            self.uc.reg_write(r, value)
        self.uc.reg_write(UC_ARM_REG_SP, sp)
        self.uc.reg_write(UC_ARM_REG_LR, lr)
        self.uc.emu_start(LOAD+start, 0, count=2000)
        return self.rest

    def saved_on_stack(self, top):
        """What «Use» pushed: the registers of its caller and its return address, right under «top»."""
        need(self.reg(UC_ARM_REG_SP) == top-28, '«Use» starts with the stack of its caller')
        return list(struct.unpack('<7I', self.uc.mem_read(top-28, 28)))

    def start(self):
        return self.call(0x2b00, {UC_ARM_REG_R0: self.use})

    def window(self, result):
        # Frame of 0x6A9C: push {r3, r4, r5, lr}.
        sp = STACK+0x8000-16
        self.uc.mem_write(sp, struct.pack('<4I', 3, 0x100, 0x101, STOP))
        return self.call(0x6ab0, {UC_ARM_REG_R0: result, UC_ARM_REG_R4: self.data, UC_ARM_REG_R5: self.use}, sp)

    def finish(self):
        # Frame of 0x3450: push {r4-r9, lr}; sub sp, sp, #0xc.
        sp = STACK+0x8000-28-12
        self.uc.mem_write(sp+12, struct.pack('<7I', 0x100, 0x101, 0x102, 0x103, 0x104, 0x105, STOP))
        self.level += 1
        return self.call(0x370c, {UC_ARM_REG_R4: self.data, UC_ARM_REG_R5: self.use, UC_ARM_REG_R7: self.use+8}, sp)


CALLER = [0x100, 0x101, 0x102, 0x103, 0x104, 0x105, STOP]


def many(module, amount, owned, level, cap):
    bag = Bag(module, owned=owned, level=level, cap=cap)
    need(bag.start() is None and bag.reg(UC_ARM_REG_R0) == 0x15 and bag.windows == [1], '«Use» opens the window and waits')
    need(bag.read(bag.data+0x50) == 1 and bag.reg(UC_ARM_REG_SP) == STACK+0x8000, 'the window starts with one')
    need(bag.window(0) == 0x6ab4 and bag.reg(UC_ARM_REG_R0) == 0, 'changing the number is left to the game')
    bag.word(bag.data+0x50, amount)
    need(bag.window(1) == 0x2b04 and bag.windows == [1, 0], 'confirming closes the window and uses the first')
    used = 1
    while True:
        need(bag.saved_on_stack(STACK+0x8000) == CALLER, '«Use» returns to the caller of the state')
        need(bag.reg(UC_ARM_REG_R0) == bag.use and bag.uc.mem_read(bag.data+0xc4, 2) == b'\x04\x00', '«Use» gets its object and the chosen Pokémon')
        need(bag.read(STATE+4) == 0, 'no phase is left pending')
        if bag.finish() == 0x3710:
            break
        need(bag.rest == 0x2b04, 'the next candy enters «Use»')
        used += 1
        need(used <= amount, 'it does not use more than chosen')
    expected = min(amount, cap-level)
    need(used == expected, f'{amount} candies at level {level}: used {used}, expected {expected}')
    # The game itself takes the last one after the evolution check.
    need(owned-bag.owned == used-1, 'one candy is taken for each level but the last')
    need(bag.reg(UC_ARM_REG_R0) == 0x9999 and bag.reg(UC_ARM_REG_SP) == STACK+0x8000-40, 'the evolution check goes on as in the game')
    need(bag.read(STATE) == 0 and bag.read(STATE+4) == 0, 'nothing is left pending')


def main():
    module = Path(sys.argv[1]).read_bytes()
    for amount, owned, level, cap in ((1, 2, 5, 100), (2, 2, 5, 100), (10, 50, 5, 100), (99, 99, 1, 100), (99, 99, 95, 100), (5, 9, 14, 16), (3, 9, 99, 100)):
        many(module, amount, owned, level, cap)
    for item, owned in ((0x32, 1), (0x11, 40), (0x33, 5)):
        bag = Bag(module, item=item, owned=owned)
        need(bag.start() == 0x2b04 and not bag.windows and bag.saved_on_stack(STACK+0x8000) == CALLER, 'one candy or another item: no window')
        need(bag.finish() == 0x3710 and bag.owned == owned, 'and nothing is repeated')
    for result in (3, 4):
        bag = Bag(module)
        bag.start()
        need(bag.window(result) == 0x6ab4 and bag.reg(UC_ARM_REG_R0) == result and bag.read(STATE+4) == 0, 'cancelling is left to the game')
        need(bag.start() is None and bag.windows == [1, 1], 'and the window can be opened again')
    # The window of throwing items away: the routine is not waiting for it.
    for result in range(12):
        bag = Bag(module)
        need(bag.window(result) == 0x6ab4 and bag.reg(UC_ARM_REG_R0) == result, 'another use of the window')
        flags = bag.reg(UC_ARM_REG_CPSR) >> 29 & 1
        need(flags == int(result >= 11), 'the comparison replaced by the hook is done')
    print(f'X/Y several Rare Candies: {checks} checks passed')


main()
