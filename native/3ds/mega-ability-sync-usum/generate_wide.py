"""Builds the nine-bit variant of the Mega Ability Sync routine (USUM Expansion) from the current one.

The USUM Expansion keeps abilities 256-511 with a ninth bit. The packet of the current routine carries one byte per Pokemon, so this
variant (layout 3, protocol 2) carries the ninth bits of the six members in byte 11 of the appendix, which the checksum covers, and
keeps the value with a seven-bit tag (0x52) over nine bits. Everything else is the current routine, word by word.

Usage: python generate_wide.py <MegaAbilitySyncPatch.cs>   (needs keystone-engine 0.9.2)
"""
import re, sys
import keystone

ks = keystone.Ks(keystone.KS_ARCH_ARM, keystone.KS_MODE_ARM)
source = open(sys.argv[1], encoding="utf-8-sig").read()
at = source.index("Current = new(")
words = [int(x, 16) for x in re.findall(r"0x([0-9A-F]{8})", source[at:source.index("],", at)])]
calls = [(int(i), t) for i, t in re.findall(r"\((\d+), Target\.(\w+)\)", source[at:source.index("EntryReceive", at)])]
assert len(words) == 148 and len(calls) == 12

# word of the current routine -> replacement; None keeps it. Branch words are re-aimed below.
replace = {
    17: ["mov r0, #0"],
    16: ["mov r7, #0", "mov r5, #0"],                                             # r5: ninth bits
    25: ["strb r0, [r1, #4]", "tst r0, #0x100", "movne r1, #1", "orrne r5, r5, r1, lsl r7"],
    28: ["blt @17", "strb r5, [r6, #0xb]"],
    32: [], 33: [],
    35: ["ldrb r1, [r0, #0xb]", "eor r1, r1, #0x5a"],                              # the checksum covers byte 11
    66: ["bic r0, r0, #0xfe00"],
    109: ["ldrbne r5, [r0, #4]", "ldrbne r0, [sb, #0xb]", "lsrne r0, r0, r4", "andne r0, r0, #1", "orrne r5, r5, r0, lsl #8"],
    111: ["orrne r5, r5, #0xa400"],
    140: ["lsr r0, r5, #9"],
    141: ["cmp r0, #0x52"],
    144: ["bic r1, r5, #0xfe00"],
}
code_end = len(words)
place, out = {}, []
for i, w in enumerate(words):
    place[i] = len(out)
    out += [("asm", line) for line in replace[i]] if i in replace else [("old", i)]
place[code_end] = len(out)
external = {i for i, _ in calls}


def branch(w, frm, to):
    return (w & 0xFF000000) | ((to - (frm + 2)) & 0xFFFFFF)


result = []
for n, (kind, v) in enumerate(out):
    if kind == "asm":
        if "@" in v:
            op, target = v.split("@")
            result.append(branch({"blt ": 0xBA000000}[op], n, place[int(target)]))
        else:
            result.append(int.from_bytes(bytes(ks.asm(v)[0]), "little"))
        continue
    w = words[v]
    if (w >> 25) & 7 == 5 and v not in external:                                   # internal branch
        offset = ((w & 0xFFFFFF) ^ 0x800000) - 0x800000
        w = branch(w, n, place[v + 2 + offset])
    elif w & 0x0F7F0000 == 0x051F0000:                                             # ldr rX, [pc, #literal]
        delta = w & 0xFFF
        w = (w & ~0xFFF) | (delta // 4 + v - code_end + len(out) - n) * 4
    result.append(w)
result[1] = 3
if __name__ == "__main__":
    print("words", len(result), "receive", place[70], "mega", place[132], "reference", place[77])
    for i in range(0, len(result), 6):
        print("            " + " ".join(f"0x{w:08X}," for w in result[i:i + 6]))
    for i, t in calls:
        print(f"            ({place[i]}, Target.{t}),")
