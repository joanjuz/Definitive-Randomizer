"""Reproducible XY ARM template. Requires keystone-engine==0.9.2, no game data.

Assemble each instruction at a fixed template address, resolve local labels,
and reject overlapping .org ranges. B/BL to CRO thunks are rebased at install.
"""
import hashlib
import re
import struct
import sys
from pathlib import Path
from keystone import Ks, KS_ARCH_ARM, KS_MODE_ARM

ROOT = Path(__file__).resolve().parent
BASE, SIZE = 0x20000, 0xb00


# Omega Ruby and Alpha Sapphire: the same routine over their own DllBag.cro. Bag state moved 12 bytes inside the Use
# object, the import thunks and the native tails are elsewhere, and the message is the first free one of a longer bank.
ORAS = [('ldr r2, [r4, #0x58]\n    b 0x2b60','ldr r2, [r4, #0x58]\n    b 0x2ba8'),
    ('b 0x3068','b 0x30b0'),('bl 0x468\n    b 0x30d0','bl 0x468\n    b 0x3134'),
    ('bl 0x5b8','bl 0x598'),('bl 0x2e0','bl 0x300'),('bl 0x2e8','bl 0x308'),('bl 0x2f0','bl 0x310'),('mov r2, #179','mov r2, #185'),
    ('b 0x9a88','b 0xa04c'),('push {r4-r6, lr}\n    mov r4, r0\n    ldr r5, [r4, #0x4c]\n    bl 0x96cc\n    mov r6, r0\n    b 0x9814',
     'push {r4-r8, lr}\n    mov r4, r0\n    ldr r5, [r4, #0x58]\n    bl 0xc824\n    mov r6, r0\n    b 0x2a04'),
    ('ldr r6, [r4, #0x4c]\n    ldr r7','ldr r6, [r4, #0x58]\n    ldr r7'),('ldr r3, [r4, #0x54]\n    bl 0x500','ldr r3, [r4, #0x60]\n    bl 0x3a8'),
    ('bl 0x368','bl 0x388'),
    ('0x43ea8c','0x46da9c'),('0x4a0d40','0x4d2510'),('0x168660','0x168ec0'),('0x16b358','0x16bc84'),('0x1685f0','0x168e50'),
    ('0x14fb00','0x14f620'),('0x14fbd4','0x14f6f4'),('0x14fe78','0x14f9d8'),('0x14fa2c','0x14f54c'),('0x14fda4','0x14f904'),
    ('0x5d1790','0x617a04'),('0x5d1778','0x6179fc')]


def oras_source(text):
    text = text.replace('\r\n','\n')
    for old, new in ORAS:
        assert text.count(old)==1, (old, text.count(old))
        text = text.replace(old,new)
    return text


def generate(oras=False):
    labels, source, cursor = {}, [], 0
    text = (ROOT/'mints.s').read_text(encoding='utf-8')
    text = oras_source(text) if oras else text
    for raw in text.splitlines():
        line = raw.split('//')[0].strip()
        if not line:
            continue
        if line.startswith('.org '):
            target = int(line.split()[1], 0)
            assert cursor <= target <= SIZE, f'Overlapping or excessive range at {line}: {cursor:x}'
            cursor = target
            continue
        if ':' in line:
            label, line = line.split(':',1)
            assert label not in labels
            labels[label] = cursor
            line = line.strip()
            if not line:
                continue
        source.append((cursor,line))
        cursor += 4
    result = bytearray(SIZE)
    assembler = Ks(KS_ARCH_ARM, KS_MODE_ARM)
    for offset, text in source:
        if text.startswith('.word '):
            encoded = struct.pack('<I',int(text.split()[1],0))
        else:
            load = re.fullmatch(r'ldr (r\d+), (\w+)',text)
            adr = re.fullmatch(r'adr (r\d+), (\w+)',text)
            if load:
                text = f'ldr {load[1]}, [pc, #{labels[load[2]]-offset-8}]'
            elif adr:
                text = f'add {adr[1]}, pc, #{labels[adr[2]]-offset-8}'
            else:
                tail = text.split()[-1]
                if tail in labels:
                    text = text[:text.rfind(tail)]+hex(BASE+labels[tail])
            encoded = bytes(assembler.asm(text, addr=BASE+offset)[0])
        assert len(encoded)==4 and offset+4<=SIZE, text
        result[offset:offset+4] = encoded
    return bytes(result), labels


if __name__ == '__main__':
    data, labels = generate()
    oras = generate(True)[0]
    output = ROOT.parents[2]/'pk3DS.Core/Modding/Research/Gen6NatureMintPayload.cs'
    generated = ('// SPDX-License-Identifier: GPL-3.0-only\n'
        '// Generated from native/3ds/xy-nature-mints/mints.s; do not hand edit.\n'
        'namespace pk3DS.Core.Modding.Research;\n'
        'internal static class Gen6NatureMintPayload\n{\n'
        '    internal static byte[] Create() => System.Convert.FromHexString(\n'
        '        "'+data.hex().upper()+'");\n'
        '    /// <summary>Omega Ruby and Alpha Sapphire; the native addresses are those of Omega Ruby.</summary>\n'
        '    internal static byte[] CreateOras() => System.Convert.FromHexString(\n'
        '        "'+oras.hex().upper()+'");\n}\n')
    if '--check' in sys.argv:
        assert output.read_text(encoding='utf-8')==generated, 'Committed template differs from source'
    else:
        output.write_text(generated,encoding='utf-8')
    print('XY template', len(data), hashlib.sha256(data).hexdigest(), labels)
