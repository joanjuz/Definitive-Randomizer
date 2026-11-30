import binascii
import struct
import unittest

from save_audit import (SIZE, FOOTER, EVENT, FLAG_BASE, LENGTHS, blocks,
                        inspect, compare, validate, flag, work)


def fixture(game=25, badges=0):
    data = bytearray(SIZE)
    data[0x14004] = game
    data[0x420C] = badges
    data[FOOTER + 0x10:FOOTER + 0x14] = b'FEEB'
    return checksums(data)


def checksums(data):
    for index, offset, length in blocks():
        crc = binascii.crc_hqx(data[offset:offset + length], 0xFFFF)
        struct.pack_into('<IHH', data, FOOTER + 0x14 + index * 8, length, index, crc)
    return data


class SaveAuditTests(unittest.TestCase):
    def test_independent_x_y_and_cross_title_rejection(self):
        for game, value in [('X', 24), ('Y', 25)]:
            data = fixture(value)
            self.assertEqual(validate(data, game), game)
            self.assertEqual(inspect(data)['valid_crc_blocks'], 55)
            with self.assertRaisesRegex(ValueError, 'Cross-title'):
                validate(data, 'Y' if game == 'X' else 'X')

    def test_all_55_blocks_detect_data_mutations(self):
        original = fixture()
        for index, offset, _ in blocks():
            with self.subTest(block=index):
                data = bytearray(original)
                data[offset] ^= 1
                with self.assertRaisesRegex(ValueError, f'CRC mismatch in block {index}$'):
                    validate(data)

    def test_forged_metadata_cannot_redefine_crc_ranges(self):
        for field, value in [(0, 0), (4, 54)]:
            data = fixture()
            if field == 0:
                struct.pack_into('<I', data, FOOTER + 0x14, value)
            else:
                struct.pack_into('<H', data, FOOTER + 0x14 + field, value)
            with self.assertRaisesRegex(ValueError, 'metadata'):
                validate(data)

    def test_size_magic_and_game_fail_closed(self):
        data = fixture()
        for invalid in (data[:-1], data + b'\0'):
            with self.assertRaisesRegex(ValueError, 'exactly'):
                validate(invalid)
        data[FOOTER + 0x10] ^= 1
        with self.assertRaisesRegex(ValueError, 'magic'):
            validate(data)
        with self.assertRaisesRegex(ValueError, 'game byte'):
            validate(fixture(26))

    def test_badge_transitions_do_not_use_boss_levels(self):
        for count in range(9):
            report = inspect(fixture(badges=(1 << count) - 1))
            self.assertEqual(report['consecutive_badges'], count)
            self.assertIsNone(report['cap'])  # This reader is never an installer.
        self.assertIsNone(inspect(fixture(badges=0b0101))['consecutive_badges'])

    def test_comparison_finds_bit_and_work_changes_without_mutation(self):
        before, after = fixture(), fixture(badges=1)
        after[FLAG_BASE + 375 // 8] |= 1 << (375 % 8)
        struct.pack_into('<H', after, EVENT + 220 * 2, 2)
        checksums(after)
        snapshot = bytes(before), bytes(after)
        result = compare(before, after)
        self.assertEqual(result['badge_masks'], [0, 1])
        self.assertEqual(result['flags'], [dict(index=375, before=0, after=1)])
        self.assertEqual(result['works'], [dict(index=220, before=0, after=2)])
        self.assertEqual((bytes(before), bytes(after)), snapshot)
        with self.assertRaisesRegex(ValueError, 'different games'):
            compare(before, fixture(24))

    def test_hall_of_fame_flag_is_distinct_from_badges_and_transient_league(self):
        before, after = fixture(badges=255), fixture(badges=255)
        for i in range(375, 379):
            before[FLAG_BASE + i // 8] |= 1 << (i % 8)
        after[FLAG_BASE + 2640 // 8] |= 1 << (2640 % 8)
        checksums(before)
        checksums(after)
        first, second = inspect(before), inspect(after)
        self.assertEqual(first['entered_hall_of_fame_flag'], 0)
        self.assertEqual(second['entered_hall_of_fame_flag'], 1)
        self.assertEqual(list(first['league_flags'].values()), [1] * 4)
        self.assertEqual(list(second['league_flags'].values()), [0] * 4)
        self.assertEqual(second['badge_mask'], first['badge_mask'])
        self.assertIsNone(second['cap'])

    def test_event_boundaries_reject_negative_and_overflow(self):
        data = fixture()
        self.assertEqual(flag(data, 3327), 0)
        self.assertEqual(work(data, 375), 0)
        for index in (-1, 3328):
            with self.assertRaisesRegex(ValueError, 'Flag index'):
                flag(data, index)
        for index in (-1, 376):
            with self.assertRaisesRegex(ValueError, 'Work index'):
                work(data, index)


if __name__ == '__main__':
    unittest.main()
