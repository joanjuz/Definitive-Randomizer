"""Strict read-only inventory of observed XY cap research sites.

No payload, ROM mutation, broad compatibility exception or install switch.
Uses the existing bounded CRO import parser instead of assuming fixed load VAs.
"""
import argparse
import hashlib
import json
import struct
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'xy-persistent-items'))
from inspect_persistent_items import Cro, require, u32, region

PROFILES = Path(__file__).with_name('observed_profiles.json')
CODE_SITES = {'level_increment': (0x29D744, 0xA4), 'flag_reader': (0x40170, 0x8C),
              'item_apply_level_check': (0x33DF94, 0x40),
              'item_preflight_level_check': (0x33ECAC, 0x44),
              'context_global_getter': (0x4EB04, 0x10),
              'context_constructor': (0x6E8C, 0x80),
              'save_manager_constructor_prefix': (0x8E14, 0x78),
              'battle_context_constructor_prefix': (0x24EE18, 0x44),
              'badge_get_flag': (0x3AF324, 0x38),
              'badge_count': (0x3AF36C, 0x28)}
BATTLE_SITES = {'exp_level_step': (0x726A0, 0x2A8)}


def direct_callers(data, target, start, end):
    require(0 <= start <= end <= len(data) and start % 4 == end % 4 == 0, 'Invalid ARM scan bounds')
    result = []
    for offset in range(start, end, 4):
        word = u32(data, offset)
        # Conditional BL is included. BLX immediate, thunks and dataflow remain separate obligations.
        if word & 0x0F000000 != 0x0B000000 or word >> 28 == 15:
            continue
        disp = word & 0xFFFFFF
        if disp & 0x800000:
            disp -= 0x1000000
        if offset + 8 + disp * 4 == target:
            result.append(hex(offset))
    return result


def inspect(root):
    root = Path(root)
    header = (root / 'ncchheader.bin').read_bytes()
    require(len(header) == 0x200 and header[0x100:0x104] == b'NCCH', 'Invalid NCCH header')
    title = f'{struct.unpack_from("<Q", header, 0x118)[0]:016X}'
    profiles = json.loads(PROFILES.read_text())['titles']
    require(title in profiles, 'Unsupported title')
    profile, resources = profiles[title], {}
    for name, expected in profile['resources'].items():
        data = (root / name).read_bytes()
        require(len(data) == expected['size'], f'Unexpected size: {name}')
        require(hashlib.sha256(data).hexdigest().upper() == expected['sha256'], f'Unknown resource: {name}')
        resources[name] = data
    # Physical casing matters for rebuild and the original XY loader.
    names = [path.name for path in (root / 'RomFS').iterdir()]
    require([n for n in names if n.casefold() == 'dllbattle.cro'] == ['DllBattle.cro'],
            'Expected exactly one physically named DllBattle.cro')
    code = resources['ExeFS/.code.bin']
    ex = resources['exheader.bin']
    code_base, code_size = u32(ex, 0x10), u32(ex, 0x18)
    require(code_base == 0x100000 and code_size <= len(code), 'Unknown code mapping')
    battle = Cro(resources['RomFS/DllBattle.cro'])
    static = Cro(resources['RomFS/static.crs'], static=True)
    require(battle.hashes_valid(), 'DllBattle CRO integrity failure')
    bag = Cro(resources['RomFS/DllBag.cro'])
    field = Cro(resources['RomFS/DllField.cro'])
    require(bag.hashes_valid() and field.hashes_valid(), 'Dependency CRO integrity failure')
    header_hash = hashlib.sha256(battle.data[:0x80]).digest()
    crr = resources['RomFS/.crr/static.crr']
    hash_at, hash_count = u32(crr, 0x350), u32(crr, 0x354)
    hashes = region(crr, hash_at, hash_count * 32)
    membership = sum(hashes[i:i+32] == header_hash for i in range(0, len(hashes), 32))
    require(membership == 1, 'Battle header hash absent/duplicated in CRR')
    text, text_size, _ = battle.segments[0]
    sites = {}
    for binary, entries, data, low, high in (
        ('code', CODE_SITES, code, 0, code_size & ~3),
        ('DllBattle.cro', BATTLE_SITES, battle.data, text, text + text_size)):
        for name, (offset, size) in entries.items():
            sites[name] = dict(binary=binary, file_offset=hex(offset), size=size,
                               sha256=hashlib.sha256(region(data, offset, size)).hexdigest().upper(),
                               direct_bl_callers=direct_callers(data, offset, low, high))
    return dict(title_id=title, game=profile['game'], code_base=hex(code_base),
                observation_matches=True, cro_hashes_valid=True, battle_crr_membership=membership,
                crr_signature_validation='not performed; membership does not certify loader signature policy',
                sites=sites, static_imports=battle.static_links(static, [0xA28, 0xA30, 0x18A8]),
                bag_static_imports=bag.static_links(static, [0x42C, 0x454]),
                field_static_imports=field.static_links(static, [0x16C4, 0x29FC, 0x2A04, 0x2A7C]),
                installable=False, reason='runtime progress, Candy preflight and complete EXP coverage pending')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('project', type=Path, help='Isolated research root: ncchheader.bin, exheader.bin, ExeFS, RomFS')
    args = parser.parse_args()
    print(json.dumps(inspect(args.project), indent=2))
