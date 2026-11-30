"""Original XY item preflight with the real Rare Candy record, in synthetic RAM.

Executes native item-parameter decoding and the whole preflight. Allocation,
record loading, Pokemon getters and release are explicit contract stubs.
No inventory/UI/egg-selection code or encrypted Pokemon setter is executed.
"""
import argparse
import json
from pathlib import Path

from native_inventory import inspect, require
from inspect_persistent_items import garc_members


def replay(code, record, level, expected_cap=100, initialize=None, hook_range=None):
    from unicorn import Uc, UC_ARCH_ARM, UC_MODE_ARM, UC_HOOK_CODE
    from unicorn.arm_const import (UC_ARM_REG_R0, UC_ARM_REG_R1, UC_ARM_REG_R2,
                                   UC_ARM_REG_R3, UC_ARM_REG_PC, UC_ARM_REG_SP, UC_ARM_REG_LR)
    from unicorn import arm_const
    require(len(record) == 36 and 1 <= level <= 100, 'Invalid Candy replay input')
    uc = Uc(UC_ARCH_ARM, UC_MODE_ARM)
    uc.mem_map(0x100000, (len(code) + 4095) & ~4095)
    uc.mem_write(0x100000, bytes(code))
    uc.mem_map(0x1000000, 0x20000)
    uc.mem_map(0x1200000, 0x1000)
    pokemon, item, heap, stack = 0x1001000, 0x1002000, 0x1003000, 0x1010000
    uc.mem_write(item, bytes(record))
    if initialize is not None:
        initialize(uc)
    preserved = {getattr(arm_const, f'UC_ARM_REG_R{i}'): 0xC0000000 + i for i in range(4, 12)}
    for reg, value in preserved.items():
        uc.reg_write(reg, value)
    for reg, value in ((UC_ARM_REG_R0, pokemon), (UC_ARM_REG_R1, 50),
                       (UC_ARM_REG_R2, 0), (UC_ARM_REG_R3, heap),
                       (UC_ARM_REG_SP, stack), (UC_ARM_REG_LR, 0x1200000)):
        uc.reg_write(reg, value)
    calls, parameters = [], []

    def hook(machine, pc, size, _):
        offset = pc - 0x100000
        r0, r1 = machine.reg_read(UC_ARM_REG_R0), machine.reg_read(UC_ARM_REG_R1)
        if offset == 0x402BC:
            require((r0, r1) == (0x28, heap), 'Unexpected item allocation contract')
            result = item
        elif offset == 0x29FB84:
            require(r0 == item and r1 == 50 and machine.reg_read(UC_ARM_REG_R2) == heap,
                    'Unexpected record loading contract')
            result = item
        elif offset in (0x3A16DC, 0x3A15C4, 0x68AE4, 0x5306C, 0x3A1060):
            require(r0 == pokemon, 'Pokemon getter targets another object')
            if offset == 0x3A1060:
                require(0 <= r1 < 6, 'Unknown six-field Pokemon getter selector')
            result = {0x3A16DC: 0, 0x3A15C4: 10, 0x68AE4: level,
                      0x5306C: 100, 0x3A1060: 0}[offset]
        elif offset == 0x1FF520:
            require(r0 == item, 'Release targets another allocation')
            result = 0
        else:
            require(0x33EA8C <= offset <= 0x33F298 or 0x3A22B8 <= offset <= 0x3A2610
                    or (hook_range is not None and hook_range[0] <= pc < hook_range[1]),
                    f'Preflight escaped to unmodelled code 0x{offset:X}')
            if offset == 0x3A22B8:
                require(r0 == item, 'Native parameter decoder targets another record')
                parameters.append(r1)
            return
        calls.append(hex(offset))
        machine.reg_write(UC_ARM_REG_R0, result)
        machine.reg_write(UC_ARM_REG_PC, machine.reg_read(UC_ARM_REG_LR))

    uc.hook_add(UC_HOOK_CODE, hook)
    uc.emu_start(0x43EA8C, 0x1200000, count=10000)
    require(uc.reg_read(UC_ARM_REG_PC) == 0x1200000 and uc.reg_read(UC_ARM_REG_SP) == stack,
            'Preflight return/stack mismatch')
    require(all(uc.reg_read(reg) == value for reg, value in preserved.items()), 'Preflight callee-saved register mismatch')
    result = uc.reg_read(UC_ARM_REG_R0)
    require(result == (1 if level < expected_cap else 0), 'Candy preflight differs from expected cap')
    require(calls.count('0x1ff520') == 1 and calls.count('0x68ae4') == 1, 'Unexpected lifetime/getter count')
    require(0x1D in parameters, 'Rare Candy level parameter was not queried')
    require(bytes(uc.mem_read(pokemon, 0x100)) == bytes(0x100), 'Preflight mutated synthetic Pokemon')
    require(bytes(uc.mem_read(item, len(record))) == bytes(record), 'Preflight mutated original item record')
    return dict(level=level, native_result=result, calls=calls, native_parameter_queries=parameters,
                releases=1, pokemon_unchanged=True,
                scope='original preflight with getter/allocator contracts; not bag consumption or gameplay')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('project', type=Path)
    args = parser.parse_args()
    profile = inspect(args.project)
    code = (args.project / 'ExeFS/.code.bin').read_bytes()
    records = garc_members((args.project / 'RomFS/a/2/2/0').read_bytes())
    require(len(records) == 718, 'Unknown XY item catalogue')
    print(json.dumps(dict(game=profile['game'], item_id=50,
                         cases=[replay(code, records[50], level) for level in (15, 16, 17, 99, 100)]), indent=2))
