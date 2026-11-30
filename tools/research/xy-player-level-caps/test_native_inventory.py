import json
import struct
import unittest

from native_inventory import PROFILES, direct_callers


class NativeInventoryTests(unittest.TestCase):
    def test_bl_conditional_and_signed_displacement(self):
        data = bytearray(32)
        # Forward BL, backward BLNE. Include a plain B and BLX: neither is a direct BL.
        struct.pack_into('<I', data, 0, 0xEB000002)  # target16
        struct.pack_into('<I', data, 24, 0x1BFFFFFC)  # target16
        struct.pack_into('<I', data, 4, 0xEA000001)
        struct.pack_into('<I', data, 8, 0xFA000000)
        self.assertEqual(direct_callers(data, 16, 0, len(data)), ['0x0', '0x18'])
        struct.pack_into('<I', data, 0, 0xEB000001)
        self.assertEqual(direct_callers(data, 16, 0, len(data)), ['0x18'])

    def test_scan_bounds_fail_closed(self):
        for start, end in ((-4, 4), (0, 9), (1, 4), (8, 4), (0, 16)):
            with self.assertRaisesRegex(ValueError, 'bounds'):
                direct_callers(bytes(12), 0, start, end)

    def test_title_profiles_keep_independent_code_crr_and_header_pins(self):
        profiles = json.loads(PROFILES.read_text())['titles']
        self.assertEqual(set(profiles), {'0004000000055D00', '0004000000055E00'})
        x, y = (profiles[i]['resources'] for i in ('0004000000055D00', '0004000000055E00'))
        for name in ('ncchheader.bin', 'ExeFS/.code.bin', 'RomFS/static.crs', 'RomFS/.crr/static.crr'):
            self.assertNotEqual(x[name]['sha256'], y[name]['sha256'], name)
        for profile in profiles.values():
            for resource in profile['resources'].values():
                self.assertEqual(len(bytes.fromhex(resource['sha256'])), 32)
                self.assertGreater(resource['size'], 0)


if __name__ == '__main__':
    unittest.main()
