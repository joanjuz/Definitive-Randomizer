"""Execute experimental hooks plus original XY EXP loops. No emulator/game saves.

Pokemon encryption, growth and stat/move access imports are declared stubs.
The whole native EXP step, caller loop, wrappers and progress resolver execute.
"""
import argparse
import json
import struct
from pathlib import Path

from native_inventory import require, u32
from replay_preflight import replay as preflight
from inspect_persistent_items import garc_members


def progress(uc, badges, elite=0, cleared=False, zone=1):
    """Fields from verified native accessors; never copy a serialized block into RAM."""
    root, manager, save = 0x1005000, 0x1006000, 0x1007000
    for at, value in ((0x5E9E90, root), (root+0x1C, manager), (manager, save),
                      (save+0x3424, badges), (manager+0x124, zone)):
        uc.mem_write(at, struct.pack('<I', value))
    uc.mem_write(save+0x13586, bytes([int(cleared)]))
    uc.mem_write(save+0x1346A, bytes([0x80 if elite & 1 else 0, (elite >> 1) & 7]))


def exp_loop(code, battle, level, award, cap, caller=0x64D24, text_base=0x1800000):
    from unicorn import Uc, UC_ARCH_ARM, UC_MODE_ARM, UC_HOOK_CODE
    from unicorn.arm_const import (UC_ARM_REG_R0, UC_ARM_REG_R1, UC_ARM_REG_R2,
                                   UC_ARM_REG_R8, UC_ARM_REG_R9, UC_ARM_REG_SP,
                                   UC_ARM_REG_LR, UC_ARM_REG_PC)
    require(caller in (0x64D24, 0x64CA8), 'Unknown native EXP caller')
    uc = Uc(UC_ARCH_ARM, UC_MODE_ARM)
    uc.mem_map(0x100000, (len(code)+4095)&~4095)
    uc.mem_write(0x100000, bytes(code))
    uc.mem_map(text_base, (len(battle)+4095)&~4095)
    uc.mem_write(text_base, bytes(battle[0x180:]))
    uc.mem_map(0x1000000, 0x40000)
    uc.mem_map(0x1080000, 0x4000)
    progress(uc, 0)
    actor, pokemon, delta, stack = 0x1030000, 0x1031000, 0x1032000, 0x1082000
    state = dict(level=level, exp=level**3, hp=10, moves=[0]*4, setters=0)
    uc.mem_write(actor, struct.pack('<I', pokemon))
    uc.mem_write(actor+8, struct.pack('<I', state['exp']))
    uc.mem_write(actor+0x18, bytes([level]))
    uc.mem_write(actor+0xE, struct.pack('<HH', 20+level, 10))
    uc.mem_write(delta, bytes([0xAA])*14)
    award_at = stack + (12 if caller == 0x64D24 else 0)
    uc.mem_write(award_at, struct.pack('<I', award))
    uc.mem_write(stack+0x28, struct.pack('<I', delta))
    uc.reg_write(UC_ARM_REG_SP, stack)
    uc.reg_write(UC_ARM_REG_R8 if caller == 0x64D24 else UC_ARM_REG_R9, actor)
    bias = text_base-0x180
    stop = bias + (0x64D40 if caller == 0x64D24 else 0x64CC4)
    steps, calls = [], []

    def hook(machine, pc, size, _):
        offset = pc-bias
        if pc == bias+0x726A0:
            steps.append(state['level'])
        # New wrappers execute in code.bin, rather than being treated as stubs.
        if 0x53BEDC <= pc < 0x53C000 or offset in range(0xCD380, 0xCD394):
            return
        r0, r1 = machine.reg_read(UC_ARM_REG_R0), machine.reg_read(UC_ARM_REG_R1)
        if offset == 0xA24:
            result = 0
        elif offset == 0xA2C:
            require(1 <= r0 <= 100, 'Bad growth level')
            result = r0**3
        elif offset == 0x18A4:
            require(r0 == pokemon, 'EXP setter target')
            state['exp'] = r1
            state['level'] = next(n for n in range(100, 0, -1) if n**3 <= r1)
            state['setters'] += 1
            result = 0
        elif offset in (0x9A4, 0x9B4, 0x18AC, 0x3D4, 0x18BC, 0x47C):
            require(r0 == pokemon, 'Pokemon access targets another participant')
            result = 0
        elif offset == 0x1894:
            require(r0 == pokemon and 1 <= r1 <= 5, 'Unexpected stat query')
            result = state['level']+10
        elif offset == 0x6D4:
            require(r0 == pokemon, 'HP getter target')
            result = state['level']+20
        elif offset == 0x62C:
            require(r0 == pokemon, 'Level getter target')
            result = state['level']
        elif offset == 0x2AAE4:
            require(r0 == actor and machine.reg_read(UC_ARM_REG_R2) == pokemon, 'Move sync target')
            result = 0
        else:
            require(0x726A0 <= offset <= 0x72944 or caller <= offset < (0x64D40 if caller == 0x64D24 else 0x64CC4),
                    f'Unknown native EXP route0x{offset:X}')
            return
        calls.append(hex(offset))
        machine.reg_write(UC_ARM_REG_R0, result)
        machine.reg_write(UC_ARM_REG_PC, machine.reg_read(UC_ARM_REG_LR))

    uc.hook_add(UC_HOOK_CODE, hook)
    uc.emu_start(bias+caller, stop, count=100000)
    require(uc.reg_read(UC_ARM_REG_PC) == stop and uc.reg_read(UC_ARM_REG_SP) == stack, 'EXP loop did not terminate/restore stack')
    initial = level**3
    expected = initial if level >= cap else min(initial+award, cap**3)
    require(state['exp'] == expected, 'EXP differs from cap policy')
    require(u32(bytes(uc.mem_read(actor+8, 4)), 0) == expected, 'Actor and Pokemon EXP differ')
    if level >= cap:
        require(state['setters'] == 0 and state['level'] == level, 'Over-cap Pokemon mutated')
        require(bytes(uc.mem_read(delta, 14)) == bytes(14), 'Blocked step did not clear stat delta')
    require(steps == sorted(steps) and len(steps) <= 101 and max(steps) <= max(level, cap), 'Loop skipped/repeated levels')
    return dict(initial_level=level, award=award, final_level=state['level'], exp=state['exp'],
                steps=steps, setter_calls=state['setters'], caller=hex(caller), text_base=hex(text_base))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('project', type=Path)
    parser.add_argument('bundle', type=Path)
    args = parser.parse_args()
    manifest = json.loads((args.bundle/'experiment.json').read_text(encoding='utf-8'))
    code = (args.bundle/'proposed/ExeFS/.code.bin').read_bytes()
    battle = (args.bundle/'proposed/RomFS/DllBattle.cro').read_bytes()
    cap = manifest['caps'][0]
    results = [exp_loop(code, battle, level, award, cap, caller, text_base)
               for caller in (0x64D24, 0x64CA8) for text_base in (0x1800000, 0x1C00000)
               for level, award in ((cap-1, 1), (cap-1, 100000), (cap, 100000), (cap+1, 100000),
                                    (cap-3, 100000), (cap-3, (cap-1)**3-(cap-3)**3))]
    record = garc_members((args.project/'RomFS/a/2/2/0').read_bytes())[50]
    candy = [preflight(code, record, level, cap, lambda uc: progress(uc, 0),
                       (0x53BEDC, 0x53BEDC+manifest['details']['payload_size']))
             for level in (cap-1, cap, cap+1, 100)]
    print(json.dumps(dict(title=manifest['title_id'], native_exp_loops=results, candy_preflight=candy,
                         gameplay_verified=False, pokemon_imports='contract stubs'), indent=2))
