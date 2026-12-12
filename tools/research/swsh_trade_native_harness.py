"""Read-only SWSH 1.3.2 native predicate experiment; NOT a game or patch runner.

Requires local verified decompressed NSO text/rodata and Python unicorn. No game
bytes are supplied. Pokemon accessors, storage and UI are controlled substitutes;
only the indicated native functions execute. This does not establish that a UI
state reaches these functions with the supplied arguments.
"""
import argparse
import hashlib
import json
import struct
from pathlib import Path

from unicorn import Uc, UC_ARCH_ARM64, UC_MODE_ARM, UC_HOOK_CODE, UC_PROT_READ, UC_PROT_EXEC
from unicorn.arm64_const import UC_ARM64_REG_X0, UC_ARM64_REG_X1, UC_ARM64_REG_X2, UC_ARM64_REG_X3, UC_ARM64_REG_X4, UC_ARM64_REG_X30, UC_ARM64_REG_SP, UC_ARM64_REG_PC

IDENTITIES = {
    "sword": ("A3B75BCD3311385AEED67FBEEB79CBB7BF02F471000000000000000000000000", "82a40b8d3c334dba1b5d9d1f2f99d5ba6a04d0b1953a069c39c3e9097264a37e", "fe95ae81b2daaf480161685bf7b8af58bdff0193cc3252e97e24c77ad311bb22"),
    "shield": ("A16802625E7826BF83B6F9708E475B912A9AB7DF000000000000000000000000", "88f4650c736fb61e1d0c624bfdff1718c87a286f2686c7c3cbb9378301f8eb28", "a0c54ca803e725cfb1d00f4b8b73fc3cc2dca5be9d41ed400ca559c4248aeb28"),
}
FUNCTIONS = {"eligibility": (0xAC8500, 0x5A8), "confirmation_safety": (0xACF510, 0x220), "egg_bad_modes": (0x77D610, 0x6C), "party_count": (0x784850, 0x154)}
BASE, FILTER, PARTY, VTABLE, PICK, STOP = 0x30000000, 0x30001000, 0x30002000, 0x30003000, 0x31000000, 0x31001000


def digest(data):
    return hashlib.sha256(data).hexdigest()


class Experiment:
    def __init__(self, text, rodata):
        self.text, self.rodata = text, rodata
        self.results = []

    def run(self, function, *, required_species=0, required_form=28, required_nature=25, required_gender=3, pokemon=None, party=None, selected=0, safety_mode=0, count_mode=2, excluded=0):
        pokemon = dict(species=52, form=0, nature=0, gender=0, egg=0, bad=0, hp=30, empty=0) | (pokemon or {})
        party = [pokemon, dict(pokemon)] if party is None else [dict(pokemon) | p for p in party]
        uc = Uc(UC_ARCH_ARM64, UC_MODE_ARM)
        uc.mem_map(0, (len(self.text) + 4095) & ~4095)
        uc.mem_write(0, self.text)
        uc.mem_protect(0, (len(self.text) + 4095) & ~4095, UC_PROT_READ | UC_PROT_EXEC)
        uc.mem_map(0x1901000, (len(self.rodata) + 4095) & ~4095)
        uc.mem_write(0x1901000, self.rodata)
        uc.mem_protect(0x1901000, (len(self.rodata) + 4095) & ~4095, UC_PROT_READ)
        uc.mem_map(BASE, 0x20000)
        uc.mem_map(PICK, 0x2000)
        def u32(p, v): uc.mem_write(p, struct.pack('<I', v))
        def u64(p, v): uc.mem_write(p, struct.pack('<Q', v))
        u32(BASE + 0x5CC, 0)  # ordinary selector filter path
        u64(BASE + 0x5D0, FILTER)
        u64(BASE + 0x60, PARTY)
        u64(PARTY, VTABLE)
        u64(VTABLE + 0x50, PICK)
        u64(VTABLE + 0x58, PICK)
        uc.mem_write(PARTY + 0x88, bytes([len(party)]))
        u32(FILTER, required_species)
        uc.mem_write(FILTER + 4, b'\x12\x12')
        u32(FILTER + 0x14, required_nature)
        u32(FILTER + 0x18, required_gender)
        u32(FILTER + 0x20, 0x60000)
        u32(FILTER + 0x24, required_form)
        uc.mem_write(FILTER + 0x28, b'\x01')
        models = {BASE + 0x4000: pokemon}
        for i, model in enumerate(party): models[BASE + 0x5000 + i * 0x100] = model
        for pointer in models: u64(pointer + 0x98, pointer)
        calls = []
        def hook(machine, pc, size, _):
            x0 = machine.reg_read(UC_ARM64_REG_X0)
            x1 = machine.reg_read(UC_ARM64_REG_X1)
            model = models.get(x0)
            result = None
            if pc == PICK:
                result = BASE + 0x5000 + x1 * 0x100
                if result not in models: raise AssertionError('Out-of-range party getter')
            elif pc in (0xACCB20, 0xACCB30): result = BASE + 0x4000
            elif pc == 0x784820: result = len(party)
            elif pc == 0x7787D0: result = model['empty']
            elif pc == 0x76AD20: result = model['egg']
            elif pc == 0x767F40: result = model['bad']
            elif pc == 0x7783B0: result = model['species']
            elif pc == 0x7783C0: result = model['form']
            elif pc == 0x77CD00: result = model['nature']
            elif pc == 0x77CCF0: result = model['gender']
            elif pc == 0x77AFD0: result = model['hp']
            elif pc == 0x77B180: result = int(model['hp'] == 0)
            if result is not None:
                calls.append(hex(pc))
                machine.reg_write(UC_ARM64_REG_X0, result)
                machine.reg_write(UC_ARM64_REG_PC, machine.reg_read(UC_ARM64_REG_X30))
            elif not any(start <= pc < start + length for start, length in FUNCTIONS.values()):
                raise AssertionError(f'Unmodelled native dependency {pc:X}')
        uc.hook_add(UC_HOOK_CODE, hook)
        start, length = FUNCTIONS[function]
        args = [BASE, 1, 0, 0, safety_mode]
        if function == 'party_count': args = [PARTY, count_mode, excluded, 0, 0]
        if function == 'confirmation_safety': args[3] = selected
        if function == 'egg_bad_modes': args = [BASE + 0x4000, count_mode, 0, 0, 0]
        for reg, value in zip((UC_ARM64_REG_X0, UC_ARM64_REG_X1, UC_ARM64_REG_X2, UC_ARM64_REG_X3, UC_ARM64_REG_X4), args): uc.reg_write(reg, value)
        uc.reg_write(UC_ARM64_REG_SP, BASE + 0x1F000)
        uc.reg_write(UC_ARM64_REG_X30, STOP)
        uc.emu_start(start, STOP, count=20000)
        if uc.reg_read(UC_ARM64_REG_PC) != STOP: raise AssertionError('Native execution did not return')
        return uc.reg_read(UC_ARM64_REG_X0), sorted(set(calls))

    def check(self, name, function, expected, **kwargs):
        actual, calls = self.run(function, **kwargs)
        if actual != expected: raise AssertionError(f'{name}: {actual}, expected {expected}')
        self.results.append(dict(name=name, function=function, expected=expected, actual=actual, substituted_accessors=calls))

    def verify(self):
        c = self.check
        c('original species/form accepted', 'eligibility', 1, required_species=52, required_form=0)
        c('other species originally rejected', 'eligibility', 0, required_species=52, required_form=0, pokemon={'species': 133})
        c('other form originally rejected', 'eligibility', 0, required_species=52, required_form=2)
        c('zero species still enforces form', 'eligibility', 0, required_form=2)
        for species in (1, 52, 133, 898):
            for form in (0, 1, 2):
                c(f'wildcards species={species} form={form}', 'eligibility', 1, pokemon={'species': species, 'form': form})
        c('form 27 is equality, not wildcard', 'eligibility', 0, required_form=27)
        c('form 28 skips equality', 'eligibility', 1, required_form=28)
        c('form 255 also exceeds comparison range', 'eligibility', 1, required_form=255)
        c('nature 25 skips equality', 'eligibility', 1, pokemon={'nature': 24})
        c('nature zero is specific', 'eligibility', 0, required_nature=0, pokemon={'nature': 24})
        c('nature specific matches', 'eligibility', 1, required_nature=24, pokemon={'nature': 24})
        c('gender 3 skips equality', 'eligibility', 1, pokemon={'gender': 2})
        c('gender zero is specific', 'eligibility', 0, required_gender=0, pokemon={'gender': 1})
        c('gender specific matches', 'eligibility', 1, required_gender=1, pokemon={'gender': 1})
        c('wildcards alone admit egg in eligibility predicate', 'eligibility', 1, pokemon={'egg': 1})
        c('wildcards alone admit bad data in eligibility predicate', 'eligibility', 1, pokemon={'bad': 1})
        c('original species excludes egg', 'eligibility', 0, required_species=52, pokemon={'egg': 1})
        c('original species excludes bad data', 'eligibility', 0, required_species=52, pokemon={'bad': 1})
        c('original form excludes egg', 'eligibility', 0, required_form=0, pokemon={'egg': 1})
        for egg in (0, 1):
            for bad in (0, 1):
                for mode, expected in ((0, egg & (1-bad)), (1, bad), (2, egg | bad)):
                    c(f'egg/bad getter egg={egg} bad={bad} mode={mode}', 'egg_bad_modes', expected, pokemon={'egg': egg, 'bad': bad}, count_mode=mode)
        c('confirmation normal allowed', 'confirmation_safety', 0)
        c('confirmation rejects egg', 'confirmation_safety', 1, pokemon={'egg': 1}, party=[{}, {'egg': 0}])
        c('confirmation rejects corrupt data', 'confirmation_safety', 1, pokemon={'bad': 1}, party=[{}, {'bad': 0}])
        c('confirmation last usable rejected', 'confirmation_safety', 4, party=[{}, {'hp': 0}])
        c('confirmation other egg does not count usable', 'confirmation_safety', 4, party=[{}, {'egg': 1}])
        c('confirmation other corrupt does not count usable', 'confirmation_safety', 4, party=[{}, {'bad': 1}])
        c('confirmation fainted selection with healthy other accepted', 'confirmation_safety', 0, pokemon={'hp': 0}, party=[{}, {'hp': 30}])
        c('alternate confirmation mode admits egg', 'confirmation_safety', 0, safety_mode=1, pokemon={'egg': 1}, party=[{}, {'egg': 0}])
        c('alternate confirmation mode rejects bad data differently', 'confirmation_safety', 6, safety_mode=1, pokemon={'bad': 1}, party=[{}, {'bad': 0}])
        c('alternate confirmation still protects last usable', 'confirmation_safety', 4, safety_mode=1, party=[{}, {'hp': 0}])
        for species in (646, 800, 898):
            c(f'confirmation fused {species} rejected', 'confirmation_safety', 5, pokemon={'species': species, 'form': 1})
            c(f'confirmation unfused {species} accepted', 'confirmation_safety', 0, pokemon={'species': species, 'form': 0})
        c('count mode 2 counts fainted', 'party_count', 2, party=[{}, {'hp': 0}])
        c('count mode 2 excludes egg', 'party_count', 1, party=[{}, {'egg': 1}])
        c('count mode 2 excludes corrupt', 'party_count', 1, party=[{}, {'bad': 1}])
        c('count mode 2 excludes empty', 'party_count', 1, party=[{}, {'empty': 1}])
        c('count mode 2 honors excluded mask', 'party_count', 1, excluded=1)
        c('count mode 1 checks fainted', 'party_count', 1, count_mode=1, party=[{}, {'hp': 0}])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--edition', choices=IDENTITIES, required=True)
    for arg in ('text', 'rodata', 'nso', 'output'): parser.add_argument('--' + arg, type=Path, required=True)
    args = parser.parse_args()
    if args.output.exists(): raise FileExistsError('Use a new output, never overwrite evidence')
    text, rodata, nso = args.text.read_bytes(), args.rodata.read_bytes(), args.nso.read_bytes()
    identity, text_hash, ro_hash = IDENTITIES[args.edition]
    if nso[:4] != b'NSO0' or nso[0x40:0x60].hex().upper() != identity: raise ValueError('Unsupported NSO identity')
    if digest(text) != text_hash or digest(rodata) != ro_hash: raise ValueError('Unsupported decompressed segments')
    if hashlib.sha256(text).digest() != nso[0xA0:0xC0] or hashlib.sha256(rodata).digest() != nso[0xC0:0xE0]: raise ValueError('Segments do not match NSO header')
    run = Experiment(text, rodata)
    run.verify()
    if args.text.read_bytes() != text or args.rodata.read_bytes() != rodata or args.nso.read_bytes() != nso: raise AssertionError('Source changed during experiment')
    report = dict(edition=args.edition, build_id=identity, text_sha256=text_hash, rodata_sha256=ro_hash, nso_sha256=digest(nso), functions={name: dict(va=f'{va:08X}', size=n, sha256=digest(text[va:va+n])) for name, (va, n) in FUNCTIONS.items()}, checks=len(run.results), results=run.results, limitation='Original native function bodies, controlled accessor/UI/storage dependencies. Not full game or end-to-end trade UI validation.')
    with args.output.open('x', encoding='utf-8') as f: json.dump(report, f, indent=2)
    print(f'{args.edition}: {len(run.results)} passed; original sources preserved')


if __name__ == '__main__': main()
