"""Synthetic invariants of the RE2 text experiment; no game files required."""
import struct
import unittest

from swsh_trade_re2_probe import Bank, crypt, replace_prose, table, tokens, words_bytes


def fixture():
    lines = [crypt(words_bytes([ord(c) for c in text]+[0]),i) for i,text in enumerate(('Original request with space', 'Untouched message'))]
    section=bytearray(20)
    for i,line in enumerate(lines):
        struct.pack_into('<IHH',section,4+i*8,len(section),len(line)//2,(0xF084,0x8123)[i])
        section.extend(line)
        section.extend(bytes((-len(section))%4))
    struct.pack_into('<I',section,0,len(section))
    return struct.pack('<HHIII',1,2,len(section),0,16)+section


class TextInvariants(unittest.TestCase):
    def test_unknown_variable_with_zero_parameter_is_opaque(self):
        variable=[16,3,0x7777,0,42]
        source=[65]*10+variable+[66]*10+[0]
        after=replace_prose(source,'Trade?')
        self.assertEqual([a for k,a in tokens(after) if k=='control'],[variable])

    def test_newlines_controls_and_terminal_padding_survive(self):
        source=[65]*10+[10]+[66]*10+[16,1,0xBE01]+[67]*10+[0,0,0]
        after=replace_prose(source,'A generic request')
        self.assertEqual([a for k,a in tokens(after) if k=='control'],[[10],[16,1,0xBE01]])
        self.assertEqual(after[-3:],[0,0,0])

    def test_flags_unselected_ciphertext_and_exact_noop(self):
        source=fixture();before=Bank(source)
        self.assertEqual(before.rebuild({}),source)
        changed=crypt(words_bytes([ord(c) for c in 'New request']+[0]),0)
        output=before.rebuild({0:changed});after=Bank(output)
        self.assertEqual(after.flags,[0xF084,0x8123])
        self.assertEqual(after.lines[1],before.lines[1])
        self.assertEqual(after.lines[0],changed)
        self.assertEqual(after.rebuild({}),output)
        self.assertEqual(source,fixture())

    def test_truncated_control_is_rejected(self):
        with self.assertRaises(ValueError): tokens([65,16,5,0x7777,0])

    def test_nonzero_data_after_terminator_is_rejected(self):
        with self.assertRaises(ValueError): tokens([65,0,66])

    def test_ruby_and_over_capacity_are_explicitly_blocked(self):
        with self.assertRaisesRegex(ValueError,'Ruby'): replace_prose([16,1,0xFF01,0],'Hi')
        with self.assertRaisesRegex(ValueError,'capacity'): replace_prose([65,0],'Long request')

    def test_incompatible_bank_header_is_rejected(self):
        source=bytearray(fixture());struct.pack_into('<I',source,12,20)
        with self.assertRaises(ValueError): Bank(source)

    def test_ambiguous_label_hashes_are_rejected(self):
        source=b'AHTB'+struct.pack('<I',2)+struct.pack('<QH',1,2)+b'a\0'+struct.pack('<QH',1,2)+b'b\0'
        with self.assertRaisesRegex(ValueError,'Ambiguous'): table(source)


if __name__=='__main__': unittest.main()
