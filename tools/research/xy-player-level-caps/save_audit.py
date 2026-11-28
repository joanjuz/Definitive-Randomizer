"""Read-only XY save audit. Reports progress fields, never trainer/party contents.

Layout reference: PKHeX SaveBlockAccessor6XY, EventWork6, Misc6XY, MyStatus6.
This research reader does not install a cap or certify runtime progress access.
"""
import argparse
import binascii
import hashlib
import json
import struct
from pathlib import Path

SIZE, FOOTER = 0x65600, 0x65400
LENGTHS = (
    0x2C8, 0xB88, 0x2C, 0x38, 0x150, 4, 8, 0x1C0, 0xBE, 0x24,
    0x2100, 0x140, 0x440, 0x574, 0x4E28, 0x4E28, 0x4E28, 0x170,
    0x61C, 0x504, 0x6A0, 0x644, 0x104, 4, 0x420, 0x64, 0x3F0,
    0x70C, 0x180, 4, 0xC, 0x48, 0x54, 0x644, 0x5C8, 0x2F8,
    0x1B40, 0x1F4, 0x1F0, 0x216, 0x390, 0x1A90, 0x308, 0x618,
    0x25C, 0x834, 0x318, 0x7D0, 0xC48, 0x78, 0x200, 0xC84,
    0x628, 0x34AD0, 0xE058,
)
VERSIONS = {24: 'X', 25: 'Y'}
EVENT, FLAG_BASE, FLAG_COUNT, WORK_COUNT = 0x14A00, 0x14CF0, 3328, 376


def require(condition, message):
    if not condition:
        raise ValueError(message)


def blocks():
    offset = 0
    for index, length in enumerate(LENGTHS):
        yield index, offset, length
        offset = (offset + length + 0x1FF) & ~0x1FF


def validate(data, expected_game=None):
    require(len(data) == SIZE, 'Expected decrypted XY save of exactly 0x65600 bytes')
    require(data[FOOTER + 0x10:FOOTER + 0x14] == b'FEEB', 'Invalid save footer magic')
    for index, offset, length in blocks():
        recorded_length, recorded_id, crc = struct.unpack_from('<IHH', data, FOOTER + 0x14 + index * 8)
        require((recorded_length, recorded_id) == (length, index), f'Unexpected metadata for block {index}')
        require(binascii.crc_hqx(data[offset:offset + length], 0xFFFF) == crc,
                f'CRC mismatch in block {index}')
    game = VERSIONS.get(data[0x14004])
    require(game is not None, 'Save game byte does not identify X or Y')
    require(expected_game is None or game == expected_game, 'Cross-title save rejected')
    return game


def flag(data, index):
    require(0 <= index < FLAG_COUNT, 'Flag index outside XY EventWork')
    return (data[FLAG_BASE + index // 8] >> (index % 8)) & 1


def work(data, index):
    require(0 <= index < WORK_COUNT, 'Work index outside XY EventWork')
    return struct.unpack_from('<H', data, EVENT + index * 2)[0]


def inspect(data, expected_game=None):
    game = validate(data, expected_game)
    badges = data[0x420C]
    # Non-contiguous badge masks are legal to inspect but cannot select a story cap.
    contiguous = badges == (1 << badges.bit_count()) - 1
    return dict(game=game, sha256=hashlib.sha256(data).hexdigest().upper(),
                valid_crc_blocks=len(LENGTHS), badge_mask=badges,
                consecutive_badges=badges.bit_count() if contiguous else None,
                league_flags={str(i): flag(data, i) for i in range(375, 379)},
                league_works={str(i): work(data, i) for i in (195, 206, 207, 208, 209)},
                entered_hall_of_fame_flag=flag(data, 2640),
                lumiose_station_work=work(data, 220),
                hall_of_fame_nonzero=any(data[0x19400:0x1AF40]),
                cap=None, status='research-only; champion/postgame condition not accredited')


def compare(before, after):
    require(validate(before) == validate(after), 'Cannot compare saves from different games')
    return dict(badge_masks=[before[0x420C], after[0x420C]],
                flags=[dict(index=i, before=flag(before, i), after=flag(after, i))
                       for i in range(FLAG_COUNT) if flag(before, i) != flag(after, i)],
                works=[dict(index=i, before=work(before, i), after=work(after, i))
                       for i in range(WORK_COUNT) if work(before, i) != work(after, i)])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('saves', type=Path, nargs='+')
    parser.add_argument('--game', choices=('X', 'Y'))
    parser.add_argument('--compare', action='store_true', help='Compare exactly two valid saves')
    args = parser.parse_args()
    require(not args.compare or len(args.saves) == 2, '--compare requires exactly two saves')
    data = [path.read_bytes() for path in args.saves]
    for value in data:
        validate(value, args.game)
    result = compare(*data) if args.compare else [inspect(value, args.game) for value in data]
    print(json.dumps(result, indent=2))


if __name__ == '__main__':
    main()
