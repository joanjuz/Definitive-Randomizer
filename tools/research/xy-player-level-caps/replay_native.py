"""Bounded execution of ORIGINAL XY cap-related routines in synthetic ARM RAM.

The level getter is a declared contract stub. No Pokemon encryption/stat setter
is simulated. EXP execution stops before the first growth import if below100.
This is instruction/ABI evidence, not a playable cap implementation.
"""
import argparse
import json
import struct
from pathlib import Path

from native_inventory import inspect, require


def replay_badge_chain(code, field, mask, text_base):
    from unicorn import Uc, UC_ARCH_ARM, UC_MODE_ARM, UC_HOOK_CODE
    from unicorn.arm_const import UC_ARM_REG_R0, UC_ARM_REG_PC, UC_ARM_REG_LR, UC_ARM_REG_SP
    require(0 <= mask <= 255 and text_base in (0x1800000, 0x1C00000), 'Invalid badge replay input')
    uc = Uc(UC_ARCH_ARM, UC_MODE_ARM)
    uc.mem_map(0x100000, (len(code) + 4095) & ~4095)
    uc.mem_write(0x100000, bytes(code))
    uc.mem_map(text_base, (len(field) + 4095) & ~4095)
    uc.mem_write(text_base, bytes(field[0x180:]))
    uc.mem_map(0x1000000, 0x10000)
    uc.mem_map(0x1080000, 0x2000)
    uc.mem_map(0x1200000, 0x1000)
    bias = text_base - 0x180
    field_context, main_context, manager, save = 0x1000000, 0x1001000, 0x1002000, 0x1003000
    for at, value in ((field_context + 0xC, main_context), (main_context + 0x1C, manager),
                      (manager, save), (save + 0x3410 + 0x14, mask)):
        uc.mem_write(at, struct.pack('<I', value))
    uc.reg_write(UC_ARM_REG_SP, 0x1081000)
    uc.reg_write(UC_ARM_REG_LR, 0x1200000)
    calls = []

    def hook(machine, pc, size, _):
        if pc == bias + 0x16C0:
            calls.append('field_context_getter_contract_stub')
            machine.reg_write(UC_ARM_REG_R0, field_context)
            machine.reg_write(UC_ARM_REG_PC, machine.reg_read(UC_ARM_REG_LR))
        elif pc == bias + 0x2A78:
            require(machine.reg_read(UC_ARM_REG_R0) == save + 0x3410, 'Native badge chain targets another block')
            calls.append('resolved_native_badge_count')
            machine.reg_write(UC_ARM_REG_PC, 0x4AF36C)
        else:
            require(bias + 0x597B0 <= pc <= bias + 0x597D0 or 0x4AF36C <= pc <= 0x4AF390,
                    'Badge chain escaped bounded native regions')

    uc.hook_add(UC_HOOK_CODE, hook)
    uc.emu_start(bias + 0x597B0, 0x1200000, count=512)
    require(uc.reg_read(UC_ARM_REG_SP) == 0x1081000 and uc.reg_read(UC_ARM_REG_PC) == 0x1200000,
            'Badge chain return/stack mismatch')
    result = uc.reg_read(UC_ARM_REG_R0)
    require(result == mask.bit_count() and calls == ['field_context_getter_contract_stub', 'resolved_native_badge_count'],
            'Native badge count mismatch')
    return dict(mask=mask, count=result, cro_text_base=hex(text_base),
                runtime_misc_badge_offset='0x14 (not serialized +0x0C)', calls=calls)


def replay(code, battle, level, flag_index=375, flag_value=1, text_base=0x1800000):
    from unicorn import Uc, UC_ARCH_ARM, UC_MODE_ARM, UC_HOOK_CODE
    from unicorn.arm_const import (UC_ARM_REG_R0, UC_ARM_REG_R1, UC_ARM_REG_R2,
                                   UC_ARM_REG_R4, UC_ARM_REG_R5, UC_ARM_REG_SP,
                                   UC_ARM_REG_LR, UC_ARM_REG_PC)
    from unicorn import arm_const
    require(1 <= level <= 100 and 1 <= flag_index < 3328 and flag_value in (0, 1), 'Invalid replay input')
    require(text_base % 4096 == 0 and 0x1800000 <= text_base < 0x2000000, 'Invalid synthetic CRO text base')
    base, memory, stack, stop = 0x100000, 0x1000000, 0x1080000, 0x1200000
    preserved = {getattr(arm_const, f'UC_ARM_REG_R{i}'): 0xC0000000 + i for i in range(4, 12)}

    def check_preserved(uc):
        require(all(uc.reg_read(reg) == value for reg, value in preserved.items()), 'Callee-saved register changed')

    def machine():
        uc = Uc(UC_ARCH_ARM, UC_MODE_ARM)
        uc.mem_map(base, (len(code) + 4095) & ~4095)
        uc.mem_write(base, bytes(code))
        uc.mem_map(memory, 0x10000)
        uc.mem_map(stack - 0x1000, 0x2000)
        uc.mem_map(stop, 0x1000)
        uc.reg_write(UC_ARM_REG_SP, stack)
        uc.reg_write(UC_ARM_REG_LR, stop)
        for reg, value in preserved.items():
            uc.reg_write(reg, value)
        return uc

    # Execute the original event reader with runtime header (+4), not disk offsets.
    uc = machine()
    uc.mem_write(memory + 0x2F4 + flag_index // 8, bytes([flag_value << (flag_index % 8)]))
    uc.reg_write(UC_ARM_REG_R0, memory)
    uc.reg_write(UC_ARM_REG_R1, flag_index)
    uc.emu_start(base + 0x40170, stop, count=256)
    require(uc.reg_read(UC_ARM_REG_PC) == stop, 'Flag reader escaped bounded return')
    flag_result = uc.reg_read(UC_ARM_REG_R0)
    require(flag_result == flag_value and uc.reg_read(UC_ARM_REG_SP) == stack, 'Flag contract mismatch')
    check_preserved(uc)

    # Original Battle.cro: VA=T+(F-0x180). Do not map file offset as a fixed VA.
    uc = machine()
    load_bias = text_base - 0x180
    mapped = text_base & ~4095
    uc.mem_map(mapped, (len(battle) + 4095) & ~4095)
    # Only text bytes are needed; file header is not executable loaded text.
    uc.mem_write(text_base, bytes(battle[0x180:]))
    actor, remaining, delta = memory, memory + 0x1000, memory + 0x2000
    uc.mem_write(actor + 0x18, bytes([level]))
    uc.mem_write(remaining, struct.pack('<I', 1000))
    uc.mem_write(delta, b'\xAA' * 16)
    for reg, value in ((UC_ARM_REG_R0, actor), (UC_ARM_REG_R1, remaining), (UC_ARM_REG_R2, delta)):
        uc.reg_write(reg, value)
    reached_growth = []

    def battle_hook(machine, pc, size, _):
        if pc == load_bias + 0xA24:
            reached_growth.append(True)
            machine.emu_stop()
        else:
            require(load_bias + 0x726A0 <= pc <= load_bias + 0x72944,
                    'EXP routine escaped its bounded region')

    uc.hook_add(UC_HOOK_CODE, battle_hook)
    uc.emu_start(load_bias + 0x726A0, stop, count=1024)
    require(bool(reached_growth) == (level < 100), 'Original EXP gate differs from100')
    if level == 100:
        require(uc.reg_read(UC_ARM_REG_R0) == 0 and uc.reg_read(UC_ARM_REG_SP) == stack, 'EXP early-return ABI')
        require(bytes(uc.mem_read(delta, 14)) == bytes(14), 'EXP delta was not cleared')
        check_preserved(uc)
    require(bytes(uc.mem_read(remaining, 4)) == struct.pack('<I', 1000), 'Early EXP path changed remaining award')

    # Candy increment: native getter contract returns current level. Stop before
    # the first species getter to avoid pretending to execute encrypted Pokemon.
    uc = machine()
    uc.reg_write(UC_ARM_REG_R0, actor)
    uc.reg_write(UC_ARM_REG_R1, 1)
    candy_path = []

    def candy_hook(machine, pc, size, _):
        if pc == base + 0x68AE4:
            require(machine.reg_read(UC_ARM_REG_R0) == actor, 'Unexpected level getter target')
            machine.reg_write(UC_ARM_REG_R0, level)
            machine.reg_write(UC_ARM_REG_PC, machine.reg_read(UC_ARM_REG_LR))
        elif pc == base + 0x29D768:
            candy_path.append(machine.reg_read(UC_ARM_REG_R5))
            machine.emu_stop()
        else:
            require(base + 0x29D744 <= pc <= base + 0x29D7E4, 'Candy routine escaped bounded region')

    uc.hook_add(UC_HOOK_CODE, candy_hook)
    uc.emu_start(base + 0x29D744, stop, count=256)
    require(bool(candy_path) == (level < 100), 'Original Candy gate differs from100')
    if level == 100:
        require(uc.reg_read(UC_ARM_REG_SP) == stack, 'Candy early-return ABI')
        check_preserved(uc)
    else:
        require(candy_path == [level + 1], 'Candy increment differs from expected level')
    return dict(level=level, flag_index=flag_index, flag=flag_result,
                cro_text_base=hex(text_base), exp_reaches_growth_import=bool(reached_growth),
                candy_proposed_level=candy_path[0] if candy_path else None,
                kind='original ARM in synthetic RAM; getter stub; no installed cap or gameplay')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('project', type=Path)
    args = parser.parse_args()
    profile = inspect(args.project)
    code = (args.project / 'ExeFS/.code.bin').read_bytes()
    battle = (args.project / 'RomFS/DllBattle.cro').read_bytes()
    field = (args.project / 'RomFS/DllField.cro').read_bytes()
    results = [replay(code, battle, level, index, value, text_base)
               for text_base in (0x1800000, 0x1C00000)
               for level in (15, 16, 17, 99, 100)
               for index, value in ((375, 0), (378, 1), (3327, 1))]
    badges = [replay_badge_chain(code, field, (1 << count) - 1, text_base)
              for text_base in (0x1800000, 0x1C00000) for count in range(9)]
    print(json.dumps(dict(game=profile['game'], runs=len(results) + len(badges),
                         results=results, badge_chain=badges), indent=2))
