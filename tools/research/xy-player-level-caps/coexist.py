"""Detached binary coexistence experiment; does not enable production services."""
import argparse
import json
import struct
import subprocess
from pathlib import Path
from experimental import FILES, CODE_START, propose, rebuild_cro, sha
from native_inventory import inspect, require, u32


def register(crr, before, after):
    import hashlib
    old, new = hashlib.sha256(before[:0x80]).digest(), hashlib.sha256(after[:0x80]).digest()
    at, n = u32(crr, 0x350), u32(crr, 0x354)
    values = [crr[at+i*32:at+(i+1)*32] for i in range(n)]
    require(values.count(old) == 1, 'Ambiguous CRR registration')
    values[values.index(old)] = new
    result = bytearray(crr); result[at:at+n*32] = b''.join(sorted(values))
    return bytes(result)


def pi(resources):
    result = dict(resources); cro = bytearray(resources['RomFS/DllBattle.cro'])
    for at, old, new in ((0x14854, 0x1A000020, 0x8A000020), (0x148AC, 0x0A000025, 0xEA000025)):
        require(u32(cro, at) == old, 'PI source is not original')
        struct.pack_into('<I', cro, at, new)
    result['RomFS/DllBattle.cro'] = rebuild_cro(cro)
    result['RomFS/.crr/static.crr'] = register(resources['RomFS/.crr/static.crr'], resources['RomFS/DllBattle.cro'], result['RomFS/DllBattle.cro'])
    return result


def remove_owned(original, expected, current, details):
    """Restore owned ranges, preserve PI, regenerate derived hashes; reject conflicts."""
    import hashlib
    result = {n: bytearray(v) for n, v in current.items()}
    cro = original['RomFS/DllBattle.cro']; bridge = details['bridge_file_offset']; segment = u32(cro, 0xC8)+4
    ranges = {
        'ExeFS/.code.bin': [(CODE_START, details['payload_size'])] + [(at,4) for at in (0x29D758,0x29D75C,0x33DFB8,0x33ECCC)],
        'RomFS/DllBattle.cro': [(0x726B8,4),(bridge,20),(segment,4)],
        'exheader.bin': [(0x18,4)],
    }
    for name, slots in ranges.items():
        for at, length in slots:
            require(current[name][at:at+length] == expected[name][at:at+length], 'Conflict in owned range')
            result[name][at:at+length] = original[name][at:at+length]
    result['RomFS/DllBattle.cro'] = rebuild_cro(result['RomFS/DllBattle.cro'])
    result['RomFS/.crr/static.crr'] = register(current['RomFS/.crr/static.crr'], current['RomFS/DllBattle.cro'], result['RomFS/DllBattle.cro'])
    result['ncchheader.bin'][0x160:0x180] = hashlib.sha256(result['exheader.bin'][:0x400]).digest()
    return {n: bytes(v) for n,v in result.items()}


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('project', type=Path); p.add_argument('bundle', type=Path)
    p.add_argument('allocator_cli', type=Path); p.add_argument('output', type=Path)
    args = p.parse_args()
    identity = inspect(args.project)
    require(not args.output.exists(), 'Output must be new')
    original = {n:(args.project/n).read_bytes() for n in FILES}
    expected = {n:(args.bundle/'proposed'/n).read_bytes() for n in FILES}
    manifest = json.loads((args.bundle/'experiment.json').read_text(encoding='utf-8'))
    with_pi = pi(original); args.output.mkdir(parents=True)
    path = args.output/'DllBattle.cro'; path.write_bytes(with_pi['RomFS/DllBattle.cro'])
    grant = json.loads(subprocess.run(['dotnet',str(args.allocator_cli),'grant',str(path)],capture_output=True,text=True,check=True).stdout)
    pi_first, _ = propose(with_pi, manifest['caps'], grant)
    caps_first = pi(expected)
    require(pi_first == caps_first, 'Installation orders differ')
    require(remove_owned(original, expected, caps_first, manifest['details']) == with_pi, 'Caps removal damaged PI')
    bad = dict(caps_first); b = bytearray(bad['ExeFS/.code.bin']); b[CODE_START] ^= 1; bad['ExeFS/.code.bin'] = bytes(b)
    try: remove_owned(original, expected, bad, manifest['details'])
    except ValueError as error: require(str(error) == 'Conflict in owned range', 'Unexpected rejection')
    else: raise AssertionError('Owned conflict was not rejected')
    report = dict(title_id=identity['title_id'], both_binary_orders_identical=True, removal_preserves_pi=True,
                  owned_conflict_rejected=True, production_service_compatibility=False,
                  scope='Detached ARM/CRO/CRR composition only; existing production PI service is not broadened',
                  resource_hashes={n:sha(v) for n,v in caps_first.items()})
    (args.output/'report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
    print(json.dumps(report,indent=2))
