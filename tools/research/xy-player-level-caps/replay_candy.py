"""Original increment and Bag rejection linked to the experimental XY helpers.

Declared Pokemon getters/setter/stat recalculation stubs, no encrypted save
mutation. Bag rejection executes the original dispatcher and complete preflight.
"""
import argparse
import json
import struct
from pathlib import Path
from native_inventory import Cro, require, u32
from inspect_persistent_items import garc_members
from replay_hooks import progress


def increment(code, level, cap, amount=1):
    from unicorn import Uc, UC_ARCH_ARM, UC_MODE_ARM, UC_HOOK_CODE
    from unicorn.arm_const import (UC_ARM_REG_R0, UC_ARM_REG_R1, UC_ARM_REG_SP, UC_ARM_REG_LR, UC_ARM_REG_PC)
    uc = Uc(UC_ARCH_ARM, UC_MODE_ARM)
    uc.mem_map(0x100000, (len(code)+4095)&~4095); uc.mem_write(0x100000, bytes(code))
    uc.mem_map(0x1000000, 0x20000); uc.mem_map(0x1080000, 0x4000); uc.mem_map(0x1200000, 0x1000)
    progress(uc, 0)
    wrapper, data = 0x1001000, 0x1002000
    uc.mem_write(wrapper+12, struct.pack('<I', data))
    state = dict(exp=level**3, setters=0, stats=0)
    uc.reg_write(UC_ARM_REG_R0, wrapper); uc.reg_write(UC_ARM_REG_R1, amount)
    uc.reg_write(UC_ARM_REG_SP, 0x1082000); uc.reg_write(UC_ARM_REG_LR, 0x1200000)
    def hook(machine, pc, size, _):
        offset = pc-0x100000
        r0, r1 = machine.reg_read(UC_ARM_REG_R0), machine.reg_read(UC_ARM_REG_R1)
        if offset == 0x68AE4:
            require(r0 == wrapper, 'Increment level getter target'); result = level
        elif offset in (0x52FE0, 0x52FA8):
            require(r0 == data, 'Increment Pokemon data target'); result = 1 if offset == 0x52FE0 else 0
        elif offset == 0x67DB0:
            result = 0
        elif offset == 0x67F98:
            require(1 <= r0 <= 100, 'Growth threshold level'); result = r0**3
        elif offset == 0x68714:
            require(r0 == data, 'EXP setter target'); state['exp'] = r1; state['setters'] += 1; result = 0
        elif offset == 0x2B808:
            require(r0 == wrapper and r1 == 0, 'Native stat recalc target'); state['stats'] += 1; result = 0
        else:
            require(0x29D744 <= offset <= 0x29D7E4 or 0x43BEDC <= offset < 0x43C000,
                    f'Unknown increment route0x{offset:X}')
            return
        machine.reg_write(UC_ARM_REG_R0, result); machine.reg_write(UC_ARM_REG_PC, machine.reg_read(UC_ARM_REG_LR))
    uc.hook_add(UC_HOOK_CODE, hook)
    uc.emu_start(0x39D744, 0x1200000, count=2048)
    expected = level if level >= cap else min(level+amount, cap)
    require(state['exp'] == expected**3 and state['setters'] == state['stats'] == int(level < cap), 'Increment/clamp/stat result mismatch')
    require(uc.reg_read(UC_ARM_REG_PC) == 0x1200000 and uc.reg_read(UC_ARM_REG_SP) == 0x1082000, 'Increment return ABI')
    return dict(initial_level=level, amount=amount, expected_level=expected, **state)


def bag_reject(code, bag, record, level, cap, text_base=0x1C00000):
    from unicorn import Uc, UC_ARCH_ARM, UC_MODE_ARM, UC_HOOK_CODE
    from unicorn.arm_const import UC_ARM_REG_R0, UC_ARM_REG_R1, UC_ARM_REG_R2, UC_ARM_REG_SP, UC_ARM_REG_LR, UC_ARM_REG_PC
    require(level >= cap, 'Rejection replay requires Pokemon at/above cap')
    uc = Uc(UC_ARCH_ARM, UC_MODE_ARM)
    uc.mem_map(0x100000, (len(code)+4095)&~4095); uc.mem_write(0x100000, bytes(code))
    uc.mem_map(text_base, (len(bag)+4095)&~4095); uc.mem_write(text_base, bytes(bag[0x180:]))
    uc.mem_map(0x1000000, 0x40000); uc.mem_map(0x1080000, 0x4000); uc.mem_map(0x1200000, 0x1000)
    progress(uc, 0)
    pokemon, item, heap, ui, selection = 0x1001000, 0x1002000, 0x1003000, 0x1035000, 0x1036000
    uc.mem_write(item, bytes(record))
    uc.mem_write(ui+0x4C, struct.pack('<I', selection)); uc.mem_write(ui+0x54, struct.pack('<I', heap))
    uc.mem_write(selection+0x4C, struct.pack('<H', 50)); uc.mem_write(selection+0x58, struct.pack('<I', pokemon))
    uc.mem_write(selection, struct.pack('<I', 0x1037000))
    uc.reg_write(UC_ARM_REG_R0, ui); uc.reg_write(UC_ARM_REG_SP, 0x1082000); uc.reg_write(UC_ARM_REG_LR, 0x1200000)
    bias = text_base-0x180
    calls, queries = [], []
    def hook(machine, pc, size, _):
        offset, cro = pc-0x100000, pc-bias
        r0, r1 = machine.reg_read(UC_ARM_REG_R0), machine.reg_read(UC_ARM_REG_R1)
        if cro == 0x428:
            calls.append('preflight'); machine.reg_write(UC_ARM_REG_PC, 0x43EA8C); return
        if cro in (0x450, 0x500, 0x97E0):
            raise AssertionError('Rejected Candy reached application or inventory consumption')
        if cro == 0xA6BC:
            calls.append('native_no_effect_message'); result = 0
        elif offset in (0x402BC, 0x29FB84):
            result = item
        elif offset in (0x3A16DC, 0x3A15C4, 0x68AE4, 0x5306C, 0x3A1060):
            require(r0 == pokemon, 'Preflight getter target'); result = {0x3A16DC:0,0x3A15C4:10,0x68AE4:level,0x5306C:100,0x3A1060:0}[offset]
        elif offset == 0x1FF520:
            require(r0 == item, 'Preflight release target'); calls.append('release'); result = 0
        else:
            require(0x2B00 <= cro <= 0x30F0 or 0x33EA8C <= offset <= 0x33F298 or 0x3A22B8 <= offset <= 0x3A2610
                    or 0x43BEDC <= offset < 0x43C000, 'Unknown Bag rejection route')
            if offset == 0x3A22B8: queries.append(r1)
            return
        machine.reg_write(UC_ARM_REG_R0, result); machine.reg_write(UC_ARM_REG_PC, machine.reg_read(UC_ARM_REG_LR))
    uc.hook_add(UC_HOOK_CODE, hook)
    uc.emu_start(bias+0x2B00, 0x1200000, count=10000)
    require(uc.reg_read(UC_ARM_REG_PC) == 0x1200000 and uc.reg_read(UC_ARM_REG_SP) == 0x1082000, 'Bag return ABI')
    require(uc.reg_read(UC_ARM_REG_R0) == 4 and calls == ['preflight', 'release', 'native_no_effect_message'], 'Bag rejection did not follow original no-effect route')
    require(bytes(uc.mem_read(pokemon, 0x100)) == bytes(0x100), 'Rejected Candy mutated Pokemon')
    return dict(level=level, result=4, application_calls=0, consumption_calls=0, calls=calls)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('project', type=Path); parser.add_argument('bundle', type=Path)
    args = parser.parse_args()
    manifest = json.loads((args.bundle/'experiment.json').read_text(encoding='utf-8'))
    code = (args.bundle/'proposed/ExeFS/.code.bin').read_bytes()
    bag = (args.project/'RomFS/DllBag.cro').read_bytes()
    record = garc_members((args.project/'RomFS/a/2/2/0').read_bytes())[50]
    cap = manifest['caps'][0]
    print(json.dumps(dict(title=manifest['title_id'],
        increment=[increment(code, n, cap, amount) for n in (cap-1,cap,cap+1,100) for amount in (1,10)],
        bag_rejection=[bag_reject(code,bag,record,n,cap) for n in (cap,cap+1,100)],
        gameplay_verified=False, contract_stubs=True), indent=2))
