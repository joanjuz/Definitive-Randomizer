"""Focused read-only RE2 experiment, not an accept-any implementation.

Uses the accepted harness identity policy. Executes new native fragments only;
the menu/guard end-to-end reachability remains outside this probe. Text outputs
exist only in memory. The JSON contains metadata, never extracted dialogue.
"""
# Message format reference: kwsch/pkNX TextFile, GPL-3.0,
# d191cd0e5c05f2af81d9a41c1f1d82e6621b351a. Strict research prototype only.
import argparse
import json
import struct
from collections import Counter
from pathlib import Path

from swsh_trade_native_harness import IDENTITIES, digest, Uc, UC_ARCH_ARM64, UC_MODE_ARM, UC_HOOK_CODE, UC_PROT_READ, UC_PROT_EXEC, UC_ARM64_REG_X0, UC_ARM64_REG_X1, UC_ARM64_REG_X2, UC_ARM64_REG_X3, UC_ARM64_REG_X4, UC_ARM64_REG_X30, UC_ARM64_REG_SP, UC_ARM64_REG_PC
from unicorn.arm64_const import UC_ARM64_REG_X21, UC_ARM64_REG_X22, UC_ARM64_REG_X23

BASE, END = 0x30000000, 0x31000000
LANGUAGES = ('English', 'French', 'German', 'Italian', 'JPN', 'JPN_KANJI', 'Korean', 'Simp_Chinese', 'Spanish', 'Trad_Chinese')
# New text is authored for this experiment. Species names come from local data.
COPY = {
    'English': ('Trade any eligible Pokémon for my {}?', 'Trade?', 'OK.', 'Thank you!'),
    'French': ('Échanger un Pokémon contre mon {} ?', 'On échange ?', 'Bien.', 'Merci !'),
    'German': ('Ein Pokémon gegen mein {} tauschen?', 'Tauschen?', 'Gut.', 'Danke!'),
    'Italian': ('Scambi un Pokémon con il mio {}?', 'Scambiamo?', 'Bene.', 'Grazie!'),
    'JPN': ('ポケモンを　わたしの　{}と　こうかんする？', 'こうかんする？', 'わかった。', 'ありがとう！'),
    'JPN_KANJI': ('ポケモンを　私の　{}と　交換する？', '交換する？', '了解。', 'ありがとう！'),
    'Korean': ('포켓몬을 내 {}와 교환할래요?', '교환할까요?', '알겠어요.', '고마워요!'),
    'Simp_Chinese': ('愿意用一只宝可梦交换我的{}吗？', '交换吗？', '好的。', '谢谢！'),
    'Spanish': ('¿Cambias un Pokémon por mi {}?', '¿Cambiamos?', 'Vale.', '¡Gracias!'),
    'Trad_Chinese': ('願意用一隻寶可夢交換我的{}嗎？', '交換嗎？', '好的。', '謝謝！'),
}


def u32(data, at): return struct.unpack_from('<I', data, at)[0]
def words_bytes(words): return struct.pack('<' + 'H' * len(words), *words)


def crypt(data, line):
    key = (0x7C89 + line * 0x2983) & 65535
    result = []
    for word in struct.unpack('<' + 'H' * (len(data) // 2), data):
        result.append(word ^ key)
        key = ((key << 3) | (key >> 13)) & 65535
    return words_bytes(result)


class Bank:
    def __init__(self, source):
        self.source = source
        if len(source) < 20 or struct.unpack_from('<H', source)[0] != 1 or u32(source, 8) != 0 or u32(source, 12) != 16:
            raise ValueError('Unsupported message header')
        count = struct.unpack_from('<H', source, 2)[0]
        if u32(source, 4) != len(source) - 16 or u32(source, 16) != len(source) - 16:
            raise ValueError('Inconsistent message length')
        self.lines, self.flags, self.padding = [], [], []
        descriptors = [struct.unpack_from('<IHH', source, 20 + i * 8) for i in range(count)]
        expected = 4 + count * 8
        for i, (offset, length, flag) in enumerate(descriptors):
            if offset != expected or offset % 4 or length == 0: raise ValueError('Noncanonical message layout')
            stop = offset + length * 2
            expected = (stop + 3) & ~3
            if 16 + expected > len(source): raise ValueError('Truncated message')
            self.lines.append(source[16 + offset:16 + stop])
            self.flags.append(flag)
            self.padding.append(source[16 + stop:16 + expected])
        if 16 + expected != len(source): raise ValueError('Unknown trailing message data')

    def words(self, i):
        raw = crypt(self.lines[i], i)
        return list(struct.unpack('<' + 'H' * (len(raw) // 2), raw))

    def rebuild(self, replacements):
        section = bytearray(4 + len(self.lines) * 8)
        for i, original in enumerate(self.lines):
            line = replacements.get(i, original)
            struct.pack_into('<IHH', section, 4 + i * 8, len(section), len(line) // 2, self.flags[i])
            section.extend(line)
            pad = (-len(section)) % 4
            section.extend(self.padding[i] if len(self.padding[i]) == pad else bytes(pad))
        struct.pack_into('<I', section, 0, len(section))
        header = bytearray(self.source[:16])
        struct.pack_into('<I', header, 4, len(section))
        return bytes(header + section)


def table(source):
    if source[:4] != b'AHTB': raise ValueError('Unsupported message label table')
    p, rows = 8, []
    for _ in range(u32(source, 4)):
        value, size = struct.unpack_from('<QH', source, p)
        p += 10
        label = source[p:p+size]
        if len(label) != size or not label.endswith(b'\0'): raise ValueError('Invalid label')
        rows.append((value, label[:-1].decode('ascii')))
        p += size
    if p != len(source) or len(set(h for h, _ in rows)) != len(rows): raise ValueError('Ambiguous labels')
    return rows


def tokens(words, padding=False):
    """Preserve control atoms; reject ruby rather than treating its payload as prose."""
    atoms, plain, i = [], [], 0
    while i < len(words):
        word = words[i]
        if word == 0:
            if any(words[i+1:]): raise ValueError('Unexpected nonzero trailing words')
            if plain: atoms.append(('text', plain))
            if padding: atoms.append(('padding', words[i:]))
            return atoms
        if word in (10, 16):
            if plain: atoms.append(('text', plain)); plain = []
            if word == 10: atom = [10]
            else:
                if i + 2 >= len(words): raise ValueError('Truncated control')
                count = words[i+1]
                if count < 1 or i + 2 + count > len(words): raise ValueError('Invalid control')
                atom = words[i:i+2+count]
                if atom[2] == 0xFF01: raise ValueError('Ruby transformation not accredited')
            atoms.append(('control', atom))
            i += len(atom)
        else:
            plain.append(word)
            i += 1
    raise ValueError('Missing terminator')


def replace_prose(words, text):
    atoms = tokens(words, padding=True)
    encoded = text.encode('utf-16-le')
    remaining = list(struct.unpack('<' + 'H' * (len(encoded) // 2), encoded))
    if any(0xD800 <= w <= 0xDFFF for w in remaining): raise ValueError('Surrogates not accredited')
    # Keep all existing control/newline atoms, but no old prose. Capacity here is
    # a conservative character count, NOT an accreditation of rendered glyph widths.
    result = []
    for kind, atom in atoms:
        if kind in ('control','padding'): result.extend(atom); continue
        take = min(len(atom), len(remaining))
        if take < len(remaining) and 32 in remaining[:take]:
            take = max(i for i, w in enumerate(remaining[:take]) if w == 32) + 1
        result.extend(remaining[:take])
        remaining = remaining[take:]
    if remaining: raise ValueError('Generic message exceeds available prose capacity')
    return result


def native_checks(text, rodata, edition):
    checks = []
    def run(start, stop, registers, setup, targets=(), allowed=()):
        uc = Uc(UC_ARCH_ARM64, UC_MODE_ARM)
        for address, data, protect in ((0, text, UC_PROT_READ | UC_PROT_EXEC), (0x1901000, rodata, UC_PROT_READ)):
            size = (len(data)+4095)&~4095
            uc.mem_map(address, size); uc.mem_write(address, data); uc.mem_protect(address, size, protect)
        uc.mem_map(BASE, 0x20000); uc.mem_map(END, 0x1000)
        setup(uc)
        for register, value in registers.items(): uc.reg_write(register, value)
        uc.reg_write(UC_ARM64_REG_SP, BASE + 0x1F000); uc.reg_write(UC_ARM64_REG_X30, END)
        result = {}
        def hook(machine, pc, size, _):
            if pc in targets:
                result.update(target=f'{pc:08X}', arg1=machine.reg_read(UC_ARM64_REG_X1))
                machine.emu_stop()
            elif pc == 0x67EB10:
                machine.reg_write(UC_ARM64_REG_X0, 0)
                machine.reg_write(UC_ARM64_REG_PC, machine.reg_read(UC_ARM64_REG_X30))
            elif pc == stop: machine.emu_stop()
            elif not any(a <= pc < b for a, b in allowed): raise AssertionError(f'Unmodelled native address {pc:X}')
        uc.hook_add(UC_HOOK_CODE, hook)
        uc.emu_start(start, END, count=10000)
        if uc.reg_read(UC_ARM64_REG_PC) not in (stop, END, *targets): raise AssertionError('Native fragment did not finish')
        return uc, result
    delta = 0 if edition == 'sword' else 0x30
    initializations = []
    for species, form in ((52, 2), (0, 28)):
        def setup(uc):
            filt = bytearray(44)
            struct.pack_into('<I', filt, 0, species); struct.pack_into('<H', filt, 4, 0x1212)
            struct.pack_into('<I', filt, 0x14, 25); struct.pack_into('<I', filt, 0x18, 3)
            struct.pack_into('<I', filt, 0x20, 0x60000); struct.pack_into('<I', filt, 0x24, form)
            uc.mem_write(BASE + 0x298, bytes(filt))
        start, stop = 0xDDEEB0 + delta, 0xDDF124 + delta
        uc, _ = run(start, stop, {UC_ARM64_REG_X0:BASE, UC_ARM64_REG_X1:BASE+0x10000}, setup, allowed=((start, stop),))
        context = bytes(uc.mem_read(BASE+0x90, 0x1A8))
        if u32(context, 0) != 2: raise AssertionError('NPC selector mode is not 2')
        initializations.append(context)
        checks.append(dict(case=f'native initialization species={species} form={form}', mode=u32(context, 0)))
    diff = [i for i, (a,b) in enumerate(zip(*initializations)) if a != b]
    if not diff or not all(i in range(0x144, 0x148) or i in range(0x168, 0x16C) for i in diff): raise AssertionError('Requirements alter unrelated context')
    checks.append(dict(case='initialization context differential', changed_offsets=diff))
    for event in (0, 1, 4):
        def setup(uc): uc.mem_write(BASE+0x5CC, struct.pack('<I', u32(initializations[1], 0)))
        _, result = run(0xABB6A0, END, {UC_ARM64_REG_X0:BASE, UC_ARM64_REG_X2:event}, setup, targets=(0xABE660,0xABE8D0,0xABD6B0), allowed=((0xABB6A0,0xABB774),))
        if result != dict(target='00ABE660', arg1=event): raise AssertionError('Unexpected mode-2 dispatch')
        checks.append(dict(case=f'input submode 0 event {event}', **result))
    def submode2(uc): uc.mem_write(BASE+0x5CC, struct.pack('<I', 2)); uc.mem_write(BASE+0x68C,struct.pack('<I',2))
    _, result = run(0xABB6A0, END, {UC_ARM64_REG_X0:BASE,UC_ARM64_REG_X2:4}, submode2, targets=(0xABD6B0,),allowed=((0xABB6A0,0xABB774),))
    checks.append(dict(case='input submode 2 remains a separate dependency', **result))
    # Execute the original menu-copy loop and getter. The descriptor source is
    # the original rodata selected by AC0E30, not an invented list of actions.
    def copy_setup(uc): pass
    uc, _ = run(0xAC4508,0xAC4544,{UC_ARM64_REG_X21:BASE,UC_ARM64_REG_X22:0x2059E18,UC_ARM64_REG_X23:3},copy_setup,allowed=((0xAC4508,0xAC4544),))
    actions = struct.unpack('<III',uc.mem_read(BASE+0x668,12))
    if actions != (26,2,6): raise AssertionError('Unexpected normal menu actions')
    checks.append(dict(case='normal menu original descriptor copy', actions=actions))
    def dispatch_setup(uc): uc.mem_write(BASE+0x1000,struct.pack('<Q',BASE))
    _, result = run(0xAA31E4,0xAA39FC,{UC_ARM64_REG_X0:actions[0],UC_ARM64_REG_X23:BASE+0x1000,UC_ARM64_REG_X1:99},dispatch_setup,targets=(0xACAD50,),allowed=((0xAA31E4,0xAA3204),(0xAA39F0,0xAA39FC)))
    if result != dict(target='00ACAD50',arg1=0): raise AssertionError('Action 26 did not select normal confirmation')
    checks.append(dict(case='native action 26 dispatch sets normal mode', **result))
    _, result = run(0xAA31E4,END,{UC_ARM64_REG_X0:actions[1]},lambda uc:None,targets=(0xAA42F0,),allowed=((0xAA31E4,0xAA3204),(0xAA32BC,0xAA32C8)))
    if result != dict(target='00AA42F0',arg1=2): raise AssertionError('Unexpected cancellation status')
    checks.append(dict(case='native action 2 dispatch cancellation', **result))
    return checks


def text_checks(root):
    results = []
    for language in LANGUAGES:
        prefix = root/'bin/message'/language
        data = (prefix/'script/field_trade.dat').read_bytes()
        labels_data = (prefix/'script/field_trade.tbl').read_bytes()
        bank, names = Bank(data), table(labels_data)
        if len(names) != len(bank.lines)+1 or names[-1][1]!='msg_field_trade_max': raise ValueError('Labels/max sentinel and lines disagree')
        names=names[:-1]  # The final label is a bound sentinel, not a dialogue line.
        if bank.rebuild({}) != data: raise AssertionError('Text no-op round-trip differs')
        labels = {name:i for i, (_,name) in enumerate(names)}
        names_source=(prefix/'common/monsname.dat').read_bytes()
        species_bank = Bank(names_source)
        # Two controlled final-offer states prove that prose depends on the final
        # draft. This is not the offer randomizer, and consumes no RNG.
        variants = []
        for offered_species in (25, 133):
            name_words = species_bank.words(offered_species)
            if any(kind != 'text' for kind, _ in tokens(name_words)): raise ValueError('Controlled offer name has controls')
            offer = words_bytes([w for kind, atom in tokens(name_words) if kind=='text' for w in atom]).decode('utf-16-le')
            replacements, rows = {}, []
            for group in 'abcdefghijk':
                for message in range(1,6):
                    label = f'msg_field_trade_{group}_{message:02}'
                    i = labels[label]
                    original = bank.words(i)
                    prose = COPY[language][0].format(offer) if message == 1 else COPY[language][1] if message == 2 else COPY[language][2] if message == 3 else COPY[language][3]
                    try: changed = replace_prose(original,prose)
                    except ValueError as error: raise ValueError(f'{language}/{label}: {error}') from error
                    before_controls = [a for k,a in tokens(original) if k=='control']
                    if before_controls != [a for k,a in tokens(changed) if k=='control']: raise AssertionError('Control atom changed')
                    plain=words_bytes([w for kind, atom in tokens(changed) if kind=='text' for w in atom]).decode('utf-16-le')
                    if plain != prose: raise AssertionError('Generic prose/final offer changed')
                    replacements[i] = crypt(words_bytes(changed),i)
                    rows.append(dict(index=i,label=label,key=f'{names[i][0]:016X}',flag=bank.flags[i],controls=len(before_controls)))
            output = bank.rebuild(replacements)
            reopened = Bank(output)
            if reopened.rebuild({}) != output or reopened.flags != bank.flags: raise AssertionError('Reopening/flags failed')
            for i,line in enumerate(bank.lines):
                if reopened.lines[i] != replacements.get(i,line): raise AssertionError('Unselected ciphertext changed')
            if (prefix/'script/field_trade.dat').read_bytes()!=data or (prefix/'script/field_trade.tbl').read_bytes()!=labels_data or (prefix/'common/monsname.dat').read_bytes()!=names_source: raise AssertionError('Source changed')
            variants.append(dict(final_offer_species=offered_species,sha256=digest(output),modified_lines=len(replacements),preserved_lines=len(bank.lines)-len(replacements)))
        if variants[0]['sha256']==variants[1]['sha256']: raise AssertionError('Final offer was not reflected')
        results.append(dict(language=language,source_sha256=digest(data),labels_sha256=digest(labels_data),names_sha256=digest(names_source),line_count=len(bank.lines),base_messages=rows,variants=variants,no_op_exact=True,limitation='Binary prototype only; labels a-k have not been tied to all active NPC paths here. No UI/render/game validation.'))
    return results


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--edition',choices=IDENTITIES,required=True)
    for arg in ('text','rodata','nso','romfs','output'): parser.add_argument('--'+arg,type=Path,required=True)
    args=parser.parse_args()
    if args.output.exists(): raise FileExistsError('Use a new report')
    text,rodata,nso=args.text.read_bytes(),args.rodata.read_bytes(),args.nso.read_bytes()
    identity,text_hash,ro_hash=IDENTITIES[args.edition]
    if nso[:4]!=b'NSO0' or nso[0x40:0x60].hex().upper()!=identity or digest(text)!=text_hash or digest(rodata)!=ro_hash: raise ValueError('Unsupported identity/segments')
    if bytes.fromhex(text_hash)!=nso[0xA0:0xC0] or bytes.fromhex(ro_hash)!=nso[0xC0:0xE0]: raise ValueError('Segment header mismatch')
    flow=native_checks(text,rodata,args.edition)
    messages=text_checks(args.romfs)
    message_map=[{k:row[k] for k in ('index','label','key')} for row in messages[0]['base_messages']]
    for bank in messages:
        rows=bank.pop('base_messages')
        if [{k:row[k] for k in ('index','label','key')} for row in rows]!=message_map: raise AssertionError('Language key mapping differs')
        bank['selected_flag_histogram']=dict(Counter(row['flag'] for row in rows))
        bank['selected_control_atom_count']=sum(row['controls'] for row in rows)
    if args.text.read_bytes()!=text or args.rodata.read_bytes()!=rodata or args.nso.read_bytes()!=nso: raise AssertionError('Native source changed')
    delta=0 if args.edition=='sword' else 0x30
    ranges={'npc_initialization_fragment':(0xDDEEB0+delta,0x274),'input_dispatch':(0xABB6A0,0xD4),'normal_menu_builder':(0xAC0E30,0x1F8),'menu_descriptor_copy_fragment':(0xAC4508,0x3C),'action_dispatch_fragment':(0xAA31E4,0x20),'normal_confirmation_call_fragment':(0xAA39F0,0xC),'grid_coordinates':(0x15B8190,0x40)}
    signatures={k:dict(va=f'{va:08X}',size=size,sha256=digest(text[va:va+size])) for k,(va,size) in ranges.items()}
    report=dict(edition=args.edition,build_id=identity,text_sha256=text_hash,rodata_sha256=ro_hash,nso_sha256=digest(nso),native_signatures=signatures,native_checks=flow,base_message_map=message_map,text_banks=messages,decision='BLOCKED: input submodes/complete native return and NPC text binding not accredited. Prototype only, no production transformation.')
    with args.output.open('x',encoding='utf-8') as f: json.dump(report,f,indent=2,ensure_ascii=False)
    print(f'{args.edition}: {len(flow)} new native checks; {len(messages)} language banks, 2 in-memory text variants each; BLOCKED')


if __name__=='__main__': main()
