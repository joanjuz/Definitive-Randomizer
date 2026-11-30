"""Synthetic ARM tests using only newly written payload source, no game bytes."""
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[3] / 'native/3ds/player-level-caps-xy'))
from generate import assemble
from replay_hooks import progress

CAPS = [16, 30, 37, 45, 47, 52, 65, 78, 82, 85]


def execute(entry, badges=0, elite=0, cleared=False, zone=1, old=15, proposed=16,
            absent=None, address=0x53BEDC, caps=CAPS):
    from unicorn import Uc, UC_ARCH_ARM, UC_MODE_ARM, UC_HOOK_CODE
    from unicorn import arm_const as r
    import struct
    data, labels = assemble(caps, address)
    uc = Uc(UC_ARCH_ARM, UC_MODE_ARM)
    uc.mem_map(address & ~4095, 0x2000)
    uc.mem_write(address, data)
    uc.mem_map(0x5E9000, 0x1000)
    uc.mem_map(0x1000000, 0x20000)
    uc.mem_map(0x1080000, 0x4000)
    uc.mem_map(0x1200000, 0x1000)
    progress(uc, badges, elite, cleared, zone)
    if absent:
        uc.mem_write({'root': 0x5E9E90, 'manager': 0x100501C, 'save': 0x1006000}[absent], bytes(4))
    registers = {getattr(r, f'UC_ARM_REG_R{i}'): 0xA0000000 + i for i in range(13)}
    registers[r.UC_ARM_REG_R0] = old
    registers[r.UC_ARM_REG_R5] = proposed
    registers[r.UC_ARM_REG_R9] = old
    for reg, value in registers.items():
        uc.reg_write(reg, value)
    uc.reg_write(r.UC_ARM_REG_SP, 0x1082000)
    uc.reg_write(r.UC_ARM_REG_LR, 0x1200000)
    def hook(machine, pc, size, _):
        if pc == address + labels['resolve_cap']:
            if machine.reg_read(r.UC_ARM_REG_SP) % 8:
                raise AssertionError('Unaligned stack at call boundary')
    uc.hook_add(UC_HOOK_CODE, hook)
    uc.emu_start(address+labels[entry], 0x1200000, count=1024)
    assert uc.reg_read(r.UC_ARM_REG_PC) == 0x1200000 and uc.reg_read(r.UC_ARM_REG_SP) == 0x1082000
    changed = {reg for reg, value in registers.items() if uc.reg_read(reg) != value}
    allowed = {r.UC_ARM_REG_R0} if entry == 'resolve_cap' else {r.UC_ARM_REG_R5} if entry == 'clamp_increment' else set()
    assert changed <= allowed, f'Unexpected live register change: {changed - allowed}'
    return uc.reg_read(r.UC_ARM_REG_R0), uc.reg_read(r.UC_ARM_REG_R5), uc.reg_read(r.UC_ARM_REG_CPSR) & 0xF0000000


class PayloadTests(unittest.TestCase):
    def test_gym_caps_and_custom_table_are_not_enemy_levels(self):
        custom = [10, 14, 24, 38, 49, 55, 69, 80, 90, 99]
        for count in range(9):
            with self.subTest(badges=count):
                self.assertEqual(execute('resolve_cap', badges=(1 << count)-1)[0], CAPS[count])
                self.assertEqual(execute('resolve_cap', badges=(1 << count)-1, caps=custom)[0], custom[count])

    def test_league_attempt_champion_room_and_permanent_clear(self):
        for elite in range(16):
            self.assertEqual(execute('resolve_cap', badges=255, elite=elite)[0], 85 if elite == 15 else 82)
        self.assertEqual(execute('resolve_cap', badges=255, elite=0, zone=257)[0], 85)
        for zone in (2, 256, 257):
            self.assertEqual(execute('resolve_cap', badges=255, cleared=True, zone=zone)[0], 100)

    def test_missing_context_and_invalid_badge_word_do_not_dereference_null(self):
        for absent in ('root', 'manager', 'save'):
            self.assertEqual(execute('resolve_cap', absent=absent)[0], 100)
        self.assertEqual(execute('resolve_cap', badges=256)[0], 100)

    def test_wrappers_preserve_registers_stack_and_native_comparison_flags(self):
        for entry in ('compare_r0', 'compare_r9'):
            for old, flags in ((15, 0x80000000), (16, 0x60000000), (17, 0x20000000)):
                self.assertEqual(execute(entry, old=old)[2], flags)

    def test_increment_keeps_over_cap_level_and_clamps_multiple_levels(self):
        for cap in (1, 16, 85, 100):
            for old in {max(1, cap-1), cap, min(100, cap+1)}:
                for increment in (1, 10):
                    expected = old if old >= cap else min(old+increment, cap)
                    self.assertEqual(execute('clamp_increment', old=old, proposed=old+increment, caps=[cap]*10)[1], expected)

    def test_payload_has_fixed_page_capacity_and_rejects_invalid_configuration(self):
        first, labels = assemble(CAPS, 0x53BEDC)
        self.assertEqual(len(first), 284)
        self.assertLessEqual(len(first), 292)
        self.assertEqual(first[labels['cap_table']:labels['cap_table']+10], bytes(CAPS))
        for caps in ([], [16]*9, [0]*10, [101]*10, [True]*10):
            with self.assertRaises(ValueError):
                assemble(caps, 0x53BEDC)
        with self.assertRaises(ValueError):
            assemble(CAPS, 0x53BEDD)


if __name__ == '__main__':
    unittest.main()
