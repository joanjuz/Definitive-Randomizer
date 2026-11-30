"""Create detached experimental XY resources; never edits input game files.

Admission is restricted to independent observed title profiles. The allocator
grant comes from the project's CroCodeAllocator. No production UI or RSA claim.
"""
import argparse
import hashlib
import json
import struct
import sys
from pathlib import Path

from native_inventory import inspect, require, u32
from inspect_persistent_items import Cro
sys.path.insert(0, str(Path(__file__).resolve().parents[3] / 'native/3ds/player-level-caps-xy'))
from generate import assemble

CODE_START, CODE_LIMIT = 0x43BEDC, 0x43C000
CODE_BASE = 0x100000
FILES = ('ExeFS/.code.bin', 'RomFS/DllBattle.cro', 'exheader.bin', 'ncchheader.bin', 'RomFS/.crr/static.crr')


def sha(data):
    return hashlib.sha256(data).hexdigest().upper()


def branch(source, target):
    delta = target - source - 8
    require(delta % 4 == 0 and -(1 << 25) <= delta < (1 << 25), 'ARM BL out of range/alignment')
    return 0xEB000000 | ((delta >> 2) & 0xFFFFFF)


def rebuild_cro(data):
    result = bytearray(data)
    code, size, content, dsize, ro = (u32(data, i) for i in (0xB0, 0xB4, 0xB8, 0xBC, 0xC0))
    for slot, (start, length) in enumerate(((0x80, 0x100), (code, size), (ro, content - ro), (content, dsize))):
        require(0 <= start <= start + length <= len(data), 'Invalid hash range')
        result[slot * 32:slot * 32 + 32] = hashlib.sha256(data[start:start + length]).digest()
    require(Cro(result).hashes_valid(), 'Patched CRO hashes invalid')
    return bytes(result)


def propose(original, caps, grant):
    code, battle, exheader, header, crr = (original[name] for name in FILES)
    require(sha(battle) == grant['Sha256'] and grant['RelocationSafe'] is True and grant['Size'] == 20,
            'Allocator grant does not describe this CRO')
    # Only this independently inspected layout has been accredited. The JSON
    # boolean is not authority to choose another arena. Stage recomputes the
    # actual grant with CroCodeAllocator before admitting any game-file write.
    require(grant['Offset'] == 0xCD380 and grant['CodeEnd'] == 0xCD37C and grant['ExecutablePaddingEnd'] == 0xCE000,
            'Grant differs from accredited XY arena')
    require(u32(exheader, 0x10) == CODE_BASE and u32(exheader, 0x18) == CODE_START,
            'Unknown executable text descriptor')
    payload, labels = assemble(caps, CODE_BASE + CODE_START)
    require(len(payload) <= CODE_LIMIT - CODE_START and not any(code[CODE_START:CODE_LIMIT]), 'Code page capacity/conflict')
    require(u32(exheader, 0x14) * 0x1000 == CODE_LIMIT, 'Text page count does not own the injection page')
    executable = bytearray(code)
    hooks = ((0x33ECCC, 0xE3500064, 'compare_r0'), (0x33DFB8, 0xE3590064, 'compare_r9'),
             (0x29D758, 0xE3550064, 'clamp_increment'))
    for at, expected, entry in hooks:
        require(u32(code, at) == expected, f'Unknown code instruction at0x{at:X}')
        struct.pack_into('<I', executable, at, branch(at, CODE_START + labels[entry]))
    require(u32(code, 0x29D75C) == 0x83A05064, 'Unknown increment clamp')
    struct.pack_into('<I', executable, 0x29D75C, 0xE320F000)
    executable[CODE_START:CODE_START + len(payload)] = payload
    cro = Cro(battle)
    at = grant['Offset']
    require(cro.segments[0][0] + cro.segments[0][1] == grant['CodeEnd'] <= at,
            'Grant is not after accredited original text')
    require(at + 20 <= grant['ExecutablePaddingEnd'] <= cro.segments[1][0] and not any(battle[at:at+20]),
            'Bridge conflicts with another segment or patch')
    patched = bytearray(battle)
    # push{ip,lr}; ldr ip,[pc,#4]; blx ip; pop{ip,pc}; absolute code VA.
    struct.pack_into('<5I', patched, at, 0xE92D5000, 0xE59FC004, 0xE12FFF3C, 0xE8BD9000,
                     CODE_BASE + CODE_START + labels['compare_r0'])
    require(u32(battle, 0x726B8) == 0xE3500064, 'Unknown EXP gate')
    struct.pack_into('<I', patched, 0x726B8, branch(0x726B8, at))
    # Own the bridge explicitly. No segment is moved, no relocation is changed.
    struct.pack_into('<I', patched, u32(battle, 0xC8) + 4, at + 20 - cro.segments[0][0])
    patched = rebuild_cro(patched)
    old_hash, new_hash = hashlib.sha256(battle[:0x80]).digest(), hashlib.sha256(patched[:0x80]).digest()
    table, count = u32(crr, 0x350), u32(crr, 0x354)
    require(table >= 0x358 and 0 < count and table + count * 32 <= len(crr), 'CRR table invalid')
    hashes = [crr[table+i*32:table+(i+1)*32] for i in range(count)]
    require(hashes.count(old_hash) == 1, 'CRR does not uniquely register original Battle')
    hashes[hashes.index(old_hash)] = new_hash
    new_crr = bytearray(crr)
    new_crr[table:table + count*32] = b''.join(sorted(hashes))
    ex = bytearray(exheader)
    struct.pack_into('<I', ex, 0x18, CODE_START + len(payload))
    ncch = bytearray(header)
    size = u32(header, 0x180)
    require(size == 0x400 and header[0x160:0x180] == hashlib.sha256(exheader[:size]).digest(),
            'Original NCCH/exheader hash mismatch')
    ncch[0x160:0x180] = hashlib.sha256(ex[:size]).digest()
    result = dict(zip(FILES, (bytes(executable), patched, bytes(ex), bytes(ncch), bytes(new_crr))))
    allowed = {
        FILES[0]: set(range(CODE_START, CODE_START+len(payload))) | {i for a in (0x33ECCC, 0x33DFB8, 0x29D758, 0x29D75C) for i in range(a, a+4)},
        FILES[1]: set(range(0x80)) | set(range(at, at+20)) | set(range(0x726B8, 0x726BC)) | set(range(u32(battle, 0xC8)+4, u32(battle, 0xC8)+8)),
        FILES[2]: set(range(0x18, 0x1C)), FILES[3]: set(range(0x160, 0x180)), FILES[4]: set(range(table, table+count*32)),
    }
    for name in FILES:
        require(len(result[name]) == len(original[name]), 'Resource size changed')
        require(all(a == b or i in allowed[name] for i, (a, b) in enumerate(zip(original[name], result[name]))),
                f'Unexpected write outside owned ranges: {name}')
    return result, dict(labels=labels, payload_size=len(payload), code_file_offset=CODE_START,
                        bridge_file_offset=at, exheader_text_size=CODE_START+len(payload),
                        crr_signature_valid=False, loader_scope='Experimental HLE emulator only; no RSA signing')


def prepare(project, output, caps, grant):
    profile = inspect(project)
    require(not output.exists() and not output.resolve().is_relative_to(project.resolve()), 'Output must be new and outside input')
    original = {name: (project / name).read_bytes() for name in FILES}
    from native_inventory import PROFILES
    pins = json.loads(PROFILES.read_text(encoding='utf-8'))['titles'][profile['title_id']]['resources']
    require(all(len(original[n]) == pins[n]['size'] and sha(original[n]) == pins[n]['sha256'] for n in FILES),
            'Source changed after inspection')
    proposed, details = propose(original, caps, grant)
    require(all(sha((project/n).read_bytes()) == pin['sha256'] for n, pin in pins.items()),
            'Dependency changed while preparing bundle')
    output.mkdir(parents=True)
    manifest = dict(purpose='xy-player-level-caps-experiment-v1', title_id=profile['title_id'],
                    production_enabled=False, gameplay_verified=False, caps=caps, details=details, files=[])
    for name in FILES:
        for folder, data in (('original', original[name]), ('proposed', proposed[name])):
            target = output / folder / name
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(data)
            require(target.read_bytes() == data, 'Bundle readback mismatch')
        manifest['files'].append(dict(path=name, before=sha(original[name]), after=sha(proposed[name])))
    (output/'experiment.json').write_text(json.dumps(manifest, indent=2)+'\n', encoding='utf-8')
    return manifest


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('project', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--caps', type=Path, required=True)
    parser.add_argument('--grant', type=Path, required=True)
    args = parser.parse_args()
    config = json.loads(args.caps.read_text(encoding='utf-8-sig'))
    # PowerShell 5.1 redirection can produce UTF-16; explicit UTF-8 output is preferred.
    raw = args.grant.read_bytes()
    grant = json.loads(raw.decode('utf-16') if raw[:2] == b'\xff\xfe' else raw.decode('utf-8-sig'))
    print(json.dumps(prepare(args.project, args.output, [v['cap'] for v in config['checkpoints']], grant), indent=2))
