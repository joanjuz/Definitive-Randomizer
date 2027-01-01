"""Reproducible X/Y Rare Candy template. Requires keystone-engine==0.9.2, no game data.

usage: generate.py [--check]
"""
import re
import struct
import sys
from pathlib import Path
from keystone import Ks, KS_ARCH_ARM, KS_MODE_ARM

ROOT = Path(__file__).resolve().parent
BASE, SIZE = 0x20000, 0x1f0


def generate():
    labels, source, cursor = {}, [], 0
    for raw in (ROOT/'candy.s').read_text(encoding='utf-8').splitlines():
        line = raw.split('//')[0].strip()
        if not line or line.startswith('.org'):
            continue
        if ':' in line:
            label, line = line.split(':', 1)
            assert label not in labels
            labels[label] = cursor
            line = line.strip()
            if not line:
                continue
        source.append((cursor, line))
        cursor += 4
    assert cursor <= SIZE, hex(cursor)
    result = bytearray(SIZE)
    assembler = Ks(KS_ARCH_ARM, KS_MODE_ARM)
    for offset, text in source:
        if text.startswith('.word '):
            encoded = struct.pack('<I', int(text.split()[1], 0))
        else:
            load = re.fullmatch(r'ldr (r\d+), (\w+)', text)
            tail = text.split()[-1]
            if load:
                text = f'ldr {load[1]}, [pc, #{labels[load[2]]-offset-8}]'
            elif tail in labels:
                text = text[:text.rfind(tail)]+hex(BASE+labels[tail])
            encoded = bytes(assembler.asm(text, addr=BASE+offset)[0])
        assert len(encoded) == 4, text
        result[offset:offset+4] = encoded
    return bytes(result), labels


if __name__ == '__main__':
    data, labels = generate()
    output = ROOT.parents[2]/'pk3DS.Core/Modding/Research/RareCandyXyPayload.cs'
    text = ('// SPDX-License-Identifier: GPL-3.0-only\n'
            '// Generated from native/3ds/rare-candy-xy/candy.s; do not hand edit.\n'
            'namespace pk3DS.Core.Modding.Research;\n'
            'internal static class RareCandyXyPayload\n{\n'
            f'    internal const int TemplateBase = 0x{BASE:X}, Size = 0x{SIZE:X}, Window = 0x{labels["window"]:X}, Use = 0x{labels["use"]:X}, Finished = 0x{labels["finished"]:X};\n'
            '    internal static byte[] Create() => System.Convert.FromHexString(\n'
            '        "'+data.hex().upper()+'");\n}\n')
    if '--check' in sys.argv:
        assert output.read_text(encoding='utf-8') == text, 'Committed template differs from source'
    else:
        output.write_text(text, encoding='utf-8')
    print('X/Y candy template', len(data), {k: hex(v) for k, v in labels.items()})
