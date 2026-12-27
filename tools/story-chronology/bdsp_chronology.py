# Sinnoh chronology of Brilliant Diamond / Shining Pearl (pk3DS.Core/Story/BDSP.json).
# The order of the battles is the one of the Bulbapedia walkthrough of these games; the map of each trainer comes from the game
# (--trainer-dump). A trainer the walkthrough leaves out takes the place of the others of its map. The original level only decides for
# the rematches, which happen anywhere, and is checked against the next leader in the report.
#   python -I bdsp_chronology.py dumps/BD.json ../../pk3DS.Core/Story/BDSP.json [report.md]
import sys, os, json, collections
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bulbapedia

TITLE, PARTS = 'Walkthrough:Pokémon Brilliant Diamond and Shining Pearl', range(1, 31)
STAGES = [('Líder · Roark', [175]), ('Líder · Gardenia', [240]), ('Líder · Maylene', [242]), ('Líder · Wake', [241]), ('Líder · Fantina', [243]),
          ('Líder · Byron', [179]), ('Líder · Candice', [244]), ('Líder · Volkner', [245]),
          ('Alto Mando · Aaron / Bertha / Flint / Lucian', [185, 186, 187, 188]), ('Final · Cynthia', [191])]
POSTGAME = len(STAGES)
REMATCHES = range(482, 652)       # Vs. Seeker rematches, and the five partners of the story (482-486), placed below
# What the walkthrough does not say or says as a condition: trainer -> (map section it goes with, reason).
SURF, ROCK_CLIMB, WAREHOUSE, PASTORIA = 'surf', 'rock climb', 'warehouse', 'pastoria'
FIXED = {
    **{i: (SURF, 'Surf: Celestic Town and the Relic Badge') for i in (84, 85, 86, 87, 90, 39, 172)},
    **{i: (ROCK_CLIMB, 'Rock Climb: Route 217 and the Icicle Badge') for i in (36, 60)},
    **{i: (WAREHOUSE, 'Veilstone warehouse, after the Gym') for i in (*range(495, 501), 659, 660, 674, 675)},
    **{i: (PASTORIA, 'the rival waits outside the Gym of Pastoria City') for i in (354, 355, 356)},
}
# One battle with a team for each starter (and each partner): they share its place.
VARIANTS = [range(176, 179), range(351, 354), range(354, 357), range(357, 360), range(360, 363), range(487, 493), range(495, 501), (481, 493, 494)]
# Route 212 is open as soon as Hearthome City is reached, and its trainers have the levels of Route 209.
EARLY = {'Route 212': 'Route 209'}


def ace(t):
    return max(p['Level'] for p in t['Team'])


def main(dump, output, report=None):
    trainers = {t['Id']: t for t in json.load(open(dump, encoding='utf-8'))['Trainers'] if t['Team'] and t['Id'] > 0}
    battles = [b for b in bulbapedia.walkthrough(TITLE, PARTS) if b['kind'] != 'hm']
    teams = collections.defaultdict(list)
    for i, t in trainers.items():
        teams[tuple(sorted((p['Species'], p['Level']) for p in t['Team']))].append(i)
    at, sections, doubles = {}, {}, []
    for n, b in enumerate(battles):
        same = teams.get(tuple(sorted(b['team'])), [])
        found = [i for i in same if trainers[i]['Name'] and trainers[i]['Name'].lower() in b['name'].lower()] or same
        if not found:
            doubles.append(b)
        for i in found:
            at.setdefault(i, n)
        sections.setdefault(b['section'], n)
    boss = [min(at[i] for i in ids) for _, ids in STAGES]
    def stage(n):
        return next((s for s in range(8) if n <= boss[s]), 8 if n < boss[9] else 9 if n == boss[9] else POSTGAME)

    place, why = {}, {}
    def put(i, n, reason, s=None):
        place[i], why[i] = (stage(n) if s is None else s, n), reason
    after = {SURF: boss[4] + 0.1, ROCK_CLIMB: boss[6] + 0.1, WAREHOUSE: boss[2] + 0.1, PASTORIA: boss[3] + 0.1}
    maps = collections.defaultdict(list)
    for i, n in at.items():
        for m in trainers[i].get('Maps') or []:
            maps[m].append(n)
    for i, t in trainers.items():
        if i in FIXED:
            put(i, after[FIXED[i][0]], FIXED[i][1])
        elif i in REMATCHES and i > 486 and not 487 <= i <= 500:
            continue
        elif i in at:
            b = battles[at[i]]
            put(i, sections[EARLY[b['section']]] + (at[i] - sections[b['section']]) / 1000 if b['section'] in EARLY else at[i], f"guide, part {b['part']}: {b['section']}")
        elif t.get('Maps'):
            near = [n for m in t['Maps'] for n in maps.get(m, [])]
            if near:
                put(i, sorted(near)[len(near) // 2], 'map ' + '/'.join(t['Maps']) + ' of the guide')
    names = lambda *ids: [i for i in ids if i in trainers]
    for section, ids in {
        'Route 202': names(1, 2, 3), 'Valley Windworks': names(221, 222, 223, 224, 669), 'Spear Pillar': names(401), 'Eterna Forest': [i for i, t in trainers.items() if '200' in (t.get('Maps') or [])],
        'Team Galactic Eterna Building': names(315, 316, 324, 325, 326, 657), 'Route 209': names(405, 406, 407, 408, 409), 'Route 213': [i for i, t in trainers.items() if '348' in (t.get('Maps') or [])],
        'Route 219': names(670, 671, 672), 'Canalave City': names(118, 119, 225, 260), 'Iron Island': names(483), 'Route 224': names(472, 473, 474, 476, 477, 478, 484, 485)}.items():
        for i in ids:
            if i not in place:
                put(i, sections.get(section, 0), 'section ' + section)
    for group in VARIANTS:
        first = min((place[i] for i in group if i in place), key=lambda p: p[1])
        for i in group:
            put(i, first[1], next(why[j] for j in group if j in why), first[0])
    # Trainers' School of Jubilife City: open from the first visit, before the rival of Route 203. The section of the city only has the later battle.
    for i in (264, 267):
        put(i, place[176][1] - 0.5, "Trainers' School, before the rival of Route 203")
    # Rematches: optional, by their level, and never before the Vs. Seeker (Route 207, after the second Badge).
    caps = [min(ace(trainers[i]) for i in ids) for _, ids in STAGES]
    optional = []
    for i, t in trainers.items():
        if i not in place and i in REMATCHES:
            s = next((k for k in range(2, 9) if ace(t) <= caps[k]), POSTGAME)
            put(i, 10 ** 6, 'rematch, by level', s)
            if s < POSTGAME:
                optional.append(i)
    for i, t in trainers.items():
        if i not in place and 676 <= i <= 706 or i in range(663, 669):
            put(i, 10 ** 6, 'after the Champion', POSTGAME)
    for s, (_, ids) in enumerate(STAGES):
        for i in ids:
            put(i, boss[s], 'milestone', s)

    points = {}
    for s in range(POSTGAME + 1):
        orders = {n: k for k, n in enumerate(sorted({p[1] for p in place.values() if p[0] == s}))}
        for i, (own, n) in place.items():
            if own == s:
                points[i] = [s, orders[n], 0 if why[i].startswith('rematch') else 1]
    data = {'game': 'BDSP', 'source': 'Bulbapedia, ' + TITLE + ' (parts 1-30), and the maps of the game; WikiDex agrees up to the fourth Badge',
            'stages': [{'name': n, 'milestones': ids, 'cap': c} for (n, ids), c in zip(STAGES, caps)],
            'keepLevels': True, 'optional': sorted(optional), 'points': {str(i): points[i] for i in sorted(points)}}
    with open(output, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(data, f, ensure_ascii=False, separators=(',', ':'))
        f.write('\n')
    out = [i for i in trainers if i not in points]
    high = [i for i, (s, _, _) in points.items() if s < POSTGAME and not any(i in ids for _, ids in STAGES) and ace(trainers[i]) > caps[s] + 2]
    print(f'{len(points)} trainers; stages {[sum(p[0] == s for p in points.values()) for s in range(POSTGAME + 1)]}; {len(optional)} optional')
    print('not placed', [(i, trainers[i]['Name'], ace(trainers[i]), trainers[i].get('Maps')) for i in out])
    print('stronger than their leader', [(i, trainers[i]['Name'], ace(trainers[i]), points[i], why[i]) for i in high])
    if report:
        with open(report, 'w', encoding='utf-8') as f:
            for i in sorted(points, key=lambda i: points[i][:2]):
                f.write(f"{i}\t{points[i]}\t{ace(trainers[i])}\t{trainers[i]['Class']} {trainers[i]['Name']}\t{why[i]}\n")


if __name__ == '__main__':
    main(*sys.argv[1:])
