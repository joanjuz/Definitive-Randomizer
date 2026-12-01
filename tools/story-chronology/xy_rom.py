# Read-only access to a Pokémon X/Y extraction: where each trainer stands on the map. Every overworld NPC whose script is
# 3000 + n is the trainer n (checked against the gym trainers of Santalune: zone 56, trainers 39, 40 and 48), and the zone's
# location name (ParentMap, metlist text 72) names the place in English and Spanish. Nothing is written.
import os, struct

ENGLISH, SPANISH = 2, 6   # gametext a/0/7/2 + language
TRAINER_SCRIPT = 3000


def garc(path):
    d = open(path, 'rb').read()
    if d[:4] != b'CRAG':
        raise ValueError('GARC no reconocido: ' + path)
    header, data = struct.unpack_from('<I', d, 4)[0], struct.unpack_from('<I', d, 0x10)[0]
    p = header
    if d[p:p + 4] != b'OTAF':
        raise ValueError('FATO no encontrado: ' + path)
    size, count = struct.unpack_from('<IH', d, p + 4)
    offsets = struct.unpack_from('<%dI' % count, d, p + 12)
    p += size
    if d[p:p + 4] != b'BTAF':
        raise ValueError('FATB no encontrado: ' + path)
    base, files = p + 12, []
    for o in offsets:
        q = base + o
        vector = struct.unpack_from('<I', d, q)[0]
        q += 4
        subs = []
        for bit in range(32):
            if vector >> bit & 1:
                start, _, length = struct.unpack_from('<3I', d, q)
                q += 12
                subs.append(d[data + start:data + start + length])
        files.append(subs)
    return files


def lz11(b):
    if not b or b[0] != 0x11:
        return b
    size, p = b[1] | b[2] << 8 | b[3] << 16, 4
    if size == 0:
        size, p = struct.unpack_from('<I', b, 4)[0], 8
    out = bytearray()
    while len(out) < size:
        flags = b[p]
        p += 1
        for bit in range(8):
            if len(out) >= size:
                break
            if flags & (0x80 >> bit):
                b1, ind = b[p], b[p] >> 4
                if ind == 0:
                    length, disp, p = ((b1 & 0xF) << 4 | b[p + 1] >> 4) + 0x11, ((b[p + 1] & 0xF) << 8 | b[p + 2]) + 1, p + 3
                elif ind == 1:
                    length, disp, p = ((b1 & 0xF) << 12 | b[p + 1] << 4 | b[p + 2] >> 4) + 0x111, ((b[p + 2] & 0xF) << 8 | b[p + 3]) + 1, p + 4
                else:
                    length, disp, p = ind + 1, ((b1 & 0xF) << 8 | b[p + 1]) + 1, p + 2
                for _ in range(length):
                    out.append(out[-disp])
            else:
                out.append(b[p])
                p += 1
    return bytes(out)


def mini(b):
    count = struct.unpack_from('<H', b, 2)[0]
    offsets = struct.unpack_from('<%dI' % (count + 1), b, 4)
    return b[:2], [b[offsets[i]:offsets[i + 1]] for i in range(count)]


def text(b):
    lines, data = struct.unpack_from('<H', b, 2)[0], struct.unpack_from('<I', b, 0xC)[0]
    key, out = 0x7C89, []
    for i in range(lines):
        offset, length = struct.unpack_from('<IH', b, data + 4 + i * 8)
        k, s = key, ''
        for j in range(length):
            c = struct.unpack_from('<H', b, data + offset + j * 2)[0] ^ k
            k = ((k << 3) | (k >> 13)) & 0xFFFF
            if c == 0:
                break
            s += '' if c == 0x10 or c >= 0xE000 else chr(c)
        out.append(s)
        key = (key + 0x2983) & 0xFFFF
    return out


def romfs(root):
    for name in os.listdir(root):
        path = os.path.join(root, name)
        if 'rom' in name.lower() and os.path.isdir(os.path.join(path, 'a')):
            return path
    raise ValueError('Sin RomFS extraído en ' + root)


def locations(root, language):
    return text(garc(os.path.join(romfs(root), 'a', '0', '7', str(2 + language)))[72][0])


def trainer_zones(root):
    """{trainer id: [(zone, parent map)]} from the overworld NPCs of every zone (a/0/1/2)."""
    out = {}
    for zone, subs in enumerate(garc(os.path.join(romfs(root), 'a', '0', '1', '2'))):
        data = lz11(subs[0])
        if data[:2] != b'ZO':
            continue
        _, parts = mini(data)
        header, entities = parts[0], parts[1]
        parent = struct.unpack_from('<H', header, 0x1C)[0] & 0x3FF
        furniture, npcs = entities[4], entities[5]
        base = 12 + furniture * 0x14
        for k in range(npcs):
            script = struct.unpack_from('<H', entities, base + k * 0x30 + 0x0A)[0]
            if TRAINER_SCRIPT < script < TRAINER_SCRIPT + 1000:
                out.setdefault(script - TRAINER_SCRIPT, []).append((zone, parent))
    return out
