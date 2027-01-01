"""Assemble the Omega Ruby / Alpha Sapphire routine. Does not write game files or patch a ROM."""
import re
import struct
from pathlib import Path


def assemble(caps, address, source=None):
    from keystone import Ks, KS_ARCH_ARM, KS_MODE_ARM
    if len(caps) != 10 or any(type(c) is not int or not 1 <= c <= 100 for c in caps):
        raise ValueError('Exactly ten integer caps in1..100 required')
    if address % 4 or not 0 <= address <= 0xFFFFFFFF:
        raise ValueError('Unaligned/out-of-range code address')
    source = source or Path(__file__).with_name('caps.s')
    labels, entries, offset = {}, [], 0
    for raw in source.read_text(encoding='utf-8').splitlines():
        line = raw.split('//')[0].strip()
        if not line:
            continue
        if line.endswith(':'):
            labels[line[:-1]] = offset
            continue
        size = len(line[6:].split(',')) if line.startswith('.byte ') else 4
        entries.append((offset, line))
        offset += size
    data = bytearray(offset)
    assembler = Ks(KS_ARCH_ARM, KS_MODE_ARM)
    for offset, line in entries:
        if line.startswith('.word '):
            encoded = struct.pack('<I', int(line.split()[1], 0))
        elif line.startswith('.byte '):
            encoded = bytes(int(i, 0) for i in line[6:].split(','))
        else:
            load = re.fullmatch(r'ldr (r\d+), (\w+)', line)
            adr = re.fullmatch(r'adr (r\d+), (\w+)', line)
            if load:
                line = f'ldr {load[1]}, [pc, #{labels[load[2]] - offset - 8}]'
            elif adr:
                line = f'add {adr[1]}, pc, #{labels[adr[2]] - offset - 8}'
            else:
                word = line.split()[-1]
                if word in labels:
                    line = line[:line.rfind(word)] + hex(address + labels[word])
            try:
                encoded = bytes(assembler.asm(line, addr=address + offset)[0])
            except Exception as error:
                raise ValueError(f'Unable to assemble {line}') from error
            if len(encoded) != 4:
                raise ValueError('Expected one ARM word')
        data[offset:offset + len(encoded)] = encoded
    data[labels['cap_table']:labels['cap_table'] + 10] = bytes(caps)
    return bytes(data), labels


if __name__ == '__main__':
    import sys
    data, _ = assemble([100]*10, 0x579B00)
    target = Path(__file__).with_name('payload.template.hex')
    value = data.hex().upper() + '\n'
    if '--check' in sys.argv:
        if target.read_text(encoding='utf-8') != value:
            raise ValueError('Committed payload template differs from assembly source')
    else:
        target.write_text(value, encoding='utf-8')
    print('OR/AS cap payload template:', len(data), 'bytes')
