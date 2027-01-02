"""Run the Omega Ruby / Alpha Sapphire mint routine with the native PK6 code of the game in Unicorn.

usage: verify_oras.py <code.bin> <DllBag.cro with the mints installed>

PK encryption, nature, egg flag and the five stat functions are the real instructions of code.bin. Taking the item out of
the Bag, the interface and the message are stubs. Synthetic memory: this is not gameplay evidence. Nothing is written.
"""
import struct
import sys
from pathlib import Path
from unicorn import Uc, UC_ARCH_ARM, UC_MODE_ARM, UC_HOOK_CODE
from unicorn.arm_const import *

BASE, LOAD, RAM, STOP = 0x100000, 0xa00000, 0x800000, 0xc00000
ITEMS = [113,114,115,*range(120,134),426,427,622,623]
NATURES = [1,3,4,2,5,8,9,7,15,16,19,17,20,21,23,22,10,11,13,14,12]
u32 = lambda d, o: struct.unpack_from('<I', d, o)[0]


def static_imports(bag):
    table, count = struct.unpack_from('<II', bag, 0xf0)
    text = u32(bag, u32(bag, 0xc8))
    for i in range(count):
        name, _, _, anonymous, number = struct.unpack_from('<5I', bag, table+i*20)
        if bag[name:name+8] != b'|static|':
            continue
        for k in range(number):
            tag, at = struct.unpack_from('<II', bag, anonymous+k*8)
            while True:
                where, _, last = struct.unpack_from('<IBB', bag, at)
                if where & 15 == 0 and tag & 15 == 0:
                    yield text+(where >> 4), BASE+(tag >> 4)
                if last:
                    break
                at += 12


def run(code, source, item, nature, target=None, removable=True, egg=False, entry='dispatch', shift=0):
    bag = bytearray(source)
    for slot, address in static_imports(source):
        struct.pack_into('<I', bag, slot, address)
    uc = Uc(UC_ARCH_ARM, UC_MODE_ARM)
    for at, data in ((BASE, code), (LOAD, bytes(bag))):
        uc.mem_map(at, (len(data)+4095) & ~4095)
        uc.mem_write(at, data)
    uc.mem_map(RAM, 0x60000)
    uc.mem_map(STOP, 0x1000)
    word = lambda at, value: uc.mem_write(at, struct.pack('<I', value))
    reg = uc.reg_read
    core, accessor, boxed, stats = RAM, RAM+0x100, RAM+0x200, RAM+0x300
    use, context, window, ui, array, work = (RAM+0x2000+i*0x200 for i in range(6))
    manager, cache, table, stack = RAM+0x10000, RAM+0x10100, RAM+0x20000, RAM+0x5f000
    word(core+12, accessor)
    uc.mem_write(accessor, struct.pack('<III', 0, stats, boxed)+bytes(4))
    # Plain PK6: the access functions encrypt it in memory when they close it.
    body = bytearray(224)
    # The order of the four blocks follows (key >> 13) & 31; key 0 leaves them as A, B, C, D.
    struct.pack_into('<HHII', body, 0, 282, 158, 1234, 5678)
    body[0x14] = nature
    if egg:
        struct.pack_into('<I', body, 56+0x34, 1 << 30)
    uc.mem_write(boxed, struct.pack('<IHH', 0, 0, sum(struct.unpack('<112H', body)) & 0xffff)+body)
    uc.mem_write(stats, struct.pack('<IBBHHH5H6x', 0, 50, 0, 0, 120, 150, 100, 101, 102, 103, 104))
    word(0x617a04+0x14, manager)
    word(0x6179fc+4, table)
    word(manager+8, cache)
    uc.mem_write(table+282*0x50, bytes([100]*6)+bytes(0x4a))
    word(use+8, work); word(use+0x58, context); word(use+0x60, 1); word(use+0x3c, RAM+0x4000)
    word(work+0x30, RAM+0x4100); word(work+0x34, RAM+0x4200)
    word(context, window); word(context+0x58, core); word(context+0x10, RAM+0x4300)
    uc.mem_write(context+0x4c, struct.pack('<H', item))
    word(window+8, ui); word(ui+4, array); word(array, RAM+0x4400); word(array+4, RAM+0x4500)
    for offset in (0x28, 0x30, 0x34):
        word(ui+offset, RAM+0x4600+offset*16)
    log = {'remove': [], 'message': [], 'tail': None, 'route': None, 'native': False}

    def ret(value=0):
        uc.reg_write(UC_ARM_REG_R0, value)
        uc.reg_write(UC_ARM_REG_PC, reg(UC_ARM_REG_LR))

    def hook(machine, pc, size, _):
        at = pc-LOAD
        if at == 0x3a8:
            log['remove'].append((reg(UC_ARM_REG_R0)-RAM, reg(UC_ARM_REG_R1), reg(UC_ARM_REG_R2), reg(UC_ARM_REG_R3)))
            ret(int(removable))
        elif at in (0x598, 0x310, 0xa04c, 0x468):
            ret()
        elif at == 0x300:
            ret(RAM+0x4700)
        elif at == 0x308:
            log['message'].append(reg(UC_ARM_REG_R2))
            ret()
        elif at == 0xc824:
            log['tail'] = (reg(UC_ARM_REG_R0)-RAM, reg(UC_ARM_REG_R1))
            ret(1)
        elif at == 0x2a04:
            assert reg(UC_ARM_REG_R4) == use and reg(UC_ARM_REG_R5) == context and reg(UC_ARM_REG_R6) == 1
            uc.reg_write(UC_ARM_REG_PC, LOAD+0x2a38)
        elif at in (0x30b0, 0x3134, 0x2ba8):
            log['route'] = {0x30b0: 'done', 0x3134: 'refused', 0x2ba8: 'native'}[at]
            log['r0'] = reg(UC_ARM_REG_R0)
            log['kept'] = [reg(UC_ARM_REG_R4+i) for i in range(6)] == saved and reg(UC_ARM_REG_SP) == stack
            uc.emu_stop()
        elif pc == 0x46da9c-shift:
            log['native'] = True
            ret(0x55)
    uc.hook_add(UC_HOOK_CODE, hook)
    uc.reg_write(UC_ARM_REG_C1_C0_2, 0xf << 20)
    uc.reg_write(UC_ARM_REG_FPEXC, 0x40000000)

    def call(address, *arguments):
        uc.reg_write(UC_ARM_REG_SP, stack)
        uc.reg_write(UC_ARM_REG_LR, STOP)
        for i, value in enumerate(arguments):
            uc.reg_write(UC_ARM_REG_R0+i, value)
        uc.emu_start(address, STOP, count=3000000)
        return reg(UC_ARM_REG_R0)
    saved = [context, 0x11110005, use, 0x11110007, 0x11110008, 4]
    call(0x168e50, accessor)
    before = bytes(uc.mem_read(boxed, 232)), bytes(uc.mem_read(stats, 28))
    if entry == 'can':
        log['result'] = call(LOAD+0x428, core, item, 0, 0)
    else:
        for i, value in enumerate(saved):
            uc.reg_write(UC_ARM_REG_R4+i, value)
        call(LOAD+0x2ba4)
    log['changed'] = (bytes(uc.mem_read(boxed, 232)), bytes(uc.mem_read(stats, 28))) != before
    call(0x168ec0, accessor)
    data = bytes(uc.mem_read(boxed, 232))
    log['nature'] = data[8+0x14]
    log['checksum'] = sum(struct.unpack('<112H', data[8:])) & 0xffff == struct.unpack_from('<H', data, 6)[0]
    log['stats'] = struct.unpack_from('<5H', bytes(uc.mem_read(stats, 28)), 12)
    return log


def main():
    code, bag = (Path(p).read_bytes() for p in sys.argv[1:3])
    # Alpha Sapphire has the later half of code.bin 8 bytes earlier.
    shift = 0 if code[0x36da9c:0x36daa0] == bytes.fromhex('f04f2de9') else 8
    checks = 0
    base = 105  # every base stat 100, level 50, no effort or individual values
    for item, nature in zip(ITEMS, NATURES):
        for old in range(25):
            log = run(code, bag, item, old, shift=shift)
            assert log['kept'], (item, old, log)
            if old == nature:
                assert log['route'] == 'refused' and not log['remove'] and not log['changed'], (item, old, log)
            else:
                assert log['route'] == 'done' and log['r0'] == 1 and log['nature'] == nature and log['checksum'], (item, old, log)
                assert log['remove'] == [(0x4100, item, 1, 1)] and log['message'] == [185] and log['tail'] == (0x2000, item), (item, old, log)
                up, down = nature//5, nature % 5
                want = [base]*5
                if up != down:
                    want[up], want[down] = base*110//100, base*90//100
                assert list(log['stats']) == want, (item, old, log['stats'], want)
            checks += 1
        for options, route in (({'removable': False}, 'refused'), ({'egg': True}, 'refused')):
            log = run(code, bag, item, (nature+1) % 25, shift=shift, **options)
            assert log['route'] == route and not log['changed'] and log['kept'], (options, log)
            checks += 1
        log = run(code, bag, item, nature, entry='can', shift=shift)
        assert log['result'] == 0 and not log['native']
        log = run(code, bag, item, (nature+1) % 25, entry='can', shift=shift)
        assert log['result'] == 1 and not log['native']
        checks += 2
    for item in (1, 17, 50, 134, 624, 775):
        assert run(code, bag, item, 3, shift=shift)['route'] == 'native'
        log = run(code, bag, item, 3, entry='can', shift=shift)
        assert log['result'] == 0x55 and log['native']
        checks += 2
    print('PASS', checks)


if __name__ == '__main__':
    main()
