"""Reproducible Thumb block of the Gen4 mechanics. Requires keystone-engine==0.9.2, no game data.

usage: generate.py [--check]
"""
import re
import struct
import sys
from pathlib import Path
from keystone import Ks, KS_ARCH_ARM, KS_MODE_THUMB

ROOT = Path(__file__).resolve().parent
BASE = 0x01FF8800

# Addresses of each game, measured on its own executable: (Diamond rev. 5, Platinum rev. 1, HeartGold rev. 0; all USA).
SYMBOLS = {
    'SAVE_POINTER': (0x20225F8, 0x20245A4, 0x20272B0), 'TRAINER_INFO': (0x20238F4, 0x2025E38, 0x2028E9C),
    'GET_VALUE': (0x20671BC, 0x2074470, 0x206E540), 'SET_VALUE': (0x2067830, 0x2074B30, 0x206EC40),
    'EXP_AT_LEVEL': (0x2068758, 0x2075AD0, 0x206FD00), 'DIVIDE': (0x20EBE8C, 0x20E2178, 0x20F2BA4),
    'NATURE_OF': (0x2068884, 0x2075BFC, 0x206FE2C), 'RANDOM': (0x201B9EC, 0x201D2E8, 0x201FD44),
    'PARTY_MEMBER': (0x206B9B0, 0x207A0FC, 0x2074644), 'PARTY_COPY': (0x206BAD0, 0x207A21C, 0x20748B8),
    'GET_PARTY': (0x206BB1C, 0x207A268, 0x2074904), 'HEAL_PARTY': (0x2085140, 0x2097284, 0x2090C1C),
    'GET_BAG': (0x206F158, 0x207D990, 0x207879C), 'FIND_ITEM': (0x206EDB0, 0x207D5E8, 0x2078410), 'ADD_ITEM': (0x206ED38, 0x207D570, 0x2078398),
    'BAG_ENCOUNTERS': (0x21E6FDC, 0x223B9E4, 0x21F992C), 'REPEL_STEPS': (0x202AB4C, 0x202D9CC, 0x202DB04),
    'PLAY_EFFECT': (0x20054C8, 0x2005748, 0x200604C), 'NEW_STRING': (0x200A914, 0x200B1EC, 0x200BBA0),
    'BAG_COUNT': (0x488, 0x488, 0x680), 'BAG_TEXTS': (0x114, 0x114, 0x2F0),
    'SHOP_START_THUMB': (0x223D3D1, 0x224CDA5, 0x2256D35), 'SHOP_PRICE': (0x223EA08, 0x224E890, 0x2258120), 'MART_TYPE': (0x241, 0x245, 0x283),
    'SPECIAL_SHOPS': (0x2105E10, 0x2100B1C, 0x210FA3C), 'GET_FLAGS': (0x20462AC, 0x20507E4, 0x20503D0), 'CHECK_FLAG': (0x20462B8, 0x20507F0, 0x20503DC),
    'SET_FLAG': (0x20462E4, 0x205081C, 0x2050408), 'FIRST_FLAG': (2552, 2552, 2520), 'NO_ITEM': (0xFFFF, 0xFFFF, 0xFFFF),
    'TRAINER_DATA': (0x206ADE0, 0x207938C, 0x20735D8), 'TRAINER_TEAM': (0x206ADF0, 0x207939C, 0x20735E8),
    'SCRIPT_FROM_MENU': (0x205CF35, 0x2068541, 0x2064A8D), 'SCRIPT_IN_FIELD': (0x205CF78, 0x2068584, 0x2064A68), 'SCRIPT_TASK': (0, 0, 0x2064AD1), 'CREATE_TASK': (0, 0, 0x20504F0), 'MENU_SCRIPT': (2050, 2058, 2072),
    'NATURE_MARK': (0x4D4E,)*3, 'READ_WORD': (0x2038C30, 0x203E838, 0x203FE2C), 'GET_VARIABLE': (0x20394F0, 0x203F150, 0x20403AC),
    'VARIABLE_POINTER': (0x20394B8, 0x203F118, 0x2040374), 'SET_PERSONALITY': (0x206A23C, 0x20780C4, 0x207235C), 'LEVEL_AND_STATS': (0x2066ED8, 0x207418C, 0x206E250),
    'KEYS': (0x21C48B8, 0x21BF67C, 0x21D110C), 'PARTY_SCREEN': (0x5A4, 0x5A4, 0x654), 'PARTY_SLOT': (0xB25, 0xB29, 0xC65), 'USED_ITEM': (0x24, 0x24, 0x28),
    'CAN_USE_ITEM': (0x20847F8, 0x209693C, 0x20902B8), 'TAKE_ITEM': (0x206EDD4, 0x207D60C, 0x2078434), 'USE_CANDY': (0x207640C, 0x2085A70, 0x2081A74),
    'PRINTER_ACTIVE': (0x201BD70, 0x201D724, 0x2020094),
    'NEW_EXP': (0x48, 0x4C, 0x4C), 'TOTAL_EXP': (0x34, 0x38, 0x38),
}
GAMES = ('Diamond', 'Platinum', 'HeartGold')
ENTRIES = ('experience', 'candy_level', 'wild_personality', 'gift_personality', 'restore_items', 'keep_item', 'give_items', 'use_item', 'repel_step',
           'shop_special', 'shop_common', 'shop_price', 'shop_amount', 'shop_buy', 'team_choose', 'team_build', 'team_prize_data', 'team_prize', 'script_menu', 'script_field', 'nature_command', 'candy_more')


def generate(game):
    names = {n: v[game] for n, v in SYMBOLS.items()}
    lines, labels, literals, pool, cursor, on, stack = [], {}, {}, {}, 0, True, []  # literals: (address, name)
    for number, raw in enumerate((ROOT/'mechanics.s').read_text(encoding='utf-8').splitlines(), 1):
        line = raw.split('//')[0].strip()
        if line.startswith('.if '):
            stack.append(on)
            on = on and bool(names[line[4:]])
        elif line == '.else':
            on = stack[-1] and not on
        elif line == '.endif':
            on = stack.pop()
        elif line and on:
            if line.endswith(':'):
                assert line[:-1] not in labels, line
                labels[line[:-1]] = cursor
                continue
            if line.startswith('.space'):
                cursor += int(line.split()[1], 0)
                continue
            if line == '.pool':
                # The literals used so far, between two functions.
                cursor = (cursor+3) & ~3
                for name in pool:
                    pool[name] = cursor
                    literals[cursor] = name
                    cursor += 4
                pool = {}
                continue
            literal = re.fullmatch(r'ldr (r\d), =(\w+)', line)
            if literal:
                pool.setdefault(literal[2], None)
            lines.append((cursor, line, number, pool))
            cursor += 4 if re.match(r'blx? [A-Za-z_]', line) and not re.fullmatch(r'bx \w+', line) else 2
    value = lambda name: BASE+labels[name] if name in labels else names[name]
    result = bytearray(cursor)
    ks = Ks(KS_ARCH_ARM, KS_MODE_THUMB)
    for at, text, number, pool in lines:
        literal = re.fullmatch(r'ldr (r\d), =(\w+)', text)
        branch = re.fullmatch(r'(blx?|b\w\w|b) (\w+)', text)
        if literal:
            distance = pool[literal[2]]-((at+4) & ~3)
            assert 0 <= distance < 1024, f'line {number}: literal too far'
            code = struct.pack('<H', 0x4800 | int(literal[1][1:]) << 8 | distance >> 2)
        elif branch and branch[1] in ('bl', 'blx'):
            target = value(branch[2])
            offset = target-((BASE+at+4) & (~3 if branch[1] == 'blx' else ~0))
            assert -0x400000 <= offset < 0x400000
            code = struct.pack('<HH', 0xF000 | offset >> 12 & 0x7FF, (0xE800 if branch[1] == 'blx' else 0xF800) | offset >> 1 & 0x7FF)
        elif branch:
            offset = labels[branch[2]]-at-4
            if branch[1] == 'b':
                assert -2048 <= offset < 2048
                code = struct.pack('<H', 0xE000 | offset >> 1 & 0x7FF)
            else:
                assert -256 <= offset < 256, f'line {number}: branch too far'
                condition = ('eq', 'ne', 'hs', 'lo', 'mi', 'pl', 'vs', 'vc', 'hi', 'ls', 'ge', 'lt', 'gt', 'le').index({'cs': 'hs', 'cc': 'lo'}.get(branch[1][1:], branch[1][1:]))
                code = struct.pack('<H', 0xD000 | condition << 8 | offset >> 1 & 0xFF)
        else:
            for name in ('TOTAL_EXP', 'NEW_EXP'):
                text = re.sub(name+r'\+(\d+)', lambda m: str(names[name]+int(m[1])), text)
            code = bytes(ks.asm(text)[0])
            assert len(code) == 2, f'line {number}: «{text}» is not a 16-bit instruction'
        result[at:at+len(code)] = code
    for at, name in literals.items():
        struct.pack_into('<I', result, at, value(name))
    return bytes(result), labels


if __name__ == '__main__':
    output = ROOT.parents[2]/'pk3DS.Core/NDS/Gen4CodePayload.cs'
    blocks = [generate(i) for i in range(3)]
    text = ['// SPDX-License-Identifier: GPL-3.0-only', '// Generated from native/nds/gen4-mechanics/mechanics.s; do not hand edit.', 'namespace pk3DS.Core.NDS;', '',
            f'internal enum Gen4CodeEntry {{ {", ".join("".join(p.capitalize() for p in e.split("_")) for e in ENTRIES)} }}', '',
            'internal static class Gen4CodePayload', '{', f'    internal const uint Base = 0x{BASE:08X};', '',
            '    /// <summary>The block of a game and the offset of each entry, in the order of <see cref="Gen4CodeEntry"/>.</summary>',
            '    internal static (byte[] Block, int[] Entries) Of(Gen4Kind kind) => kind switch', '    {']
    for game, (block, labels), kind in zip(GAMES, blocks, ('Gen4Kind.DiamondPearl', 'Gen4Kind.Platinum', '_')):
        text += [f'        // {game}', f'        {kind} => (System.Convert.FromHexString("{block.hex().upper()}"),', f'            [{", ".join(hex(labels[e]) for e in ENTRIES)}]),']
    text = '\n'.join(text+['    };', '}', ''])
    if '--check' in sys.argv:
        assert output.read_text(encoding='utf-8') == text, 'Committed block differs from source'
    else:
        output.write_text(text, encoding='utf-8')
    print('Gen4 mechanics', [len(b) for b, _ in blocks])
