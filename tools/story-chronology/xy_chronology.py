# Pokémon X/Y story chronology, version 2 (pk3DS.Core/Story/XY.v2.json).
#
# Version 1 (XY.json) placed most trainers by their original level and was then patched area by area (xy_audit.py). Version 2
# places every trainer by evidence, never by level:
#   1. Bulbapedia's walkthrough (Walkthrough:Pokémon X and Y, parts 1-17) lists every battle in story order with its exact
#      team (National Dex number and level). The gym leaders, the Elite Four and Diantha found in that sequence split it into
#      the windows of the scaling: a battle belongs to the window of the next milestone that follows it.
#   2. The game's own maps: an overworld NPC with script 3000 + n is the trainer n, standing in a zone whose location name
#      (English and Spanish) is read from the extraction. It separates trainers with identical teams and places those the
#      walkthrough does not list.
#   3. WikiDex (the version 1 profile, built from "Guía de Pokémon X y Pokémon Y"): its placements are compared, and kept only
#      for trainers that neither source above places.
# The original level is only auxiliary: it is reported when it contradicts the placement, and it orders trainers that only
# WikiDex or the level place inside their window.
#
# Every point carries a confidence: A walkthrough + map agree (or walkthrough unique and the battle is scripted), B one
# independent source, C identical teams resolved by order or first visit of a revisited place, D WikiDex or level only.
#
# Usage: python -I xy_chronology.py <X extraction> <X.json trainer dump> <XY.json (v1)> <XY.v2.json> <provenance.csv>
import sys, os, re, json, csv, collections, unicodedata
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bulbapedia, xy_rom

MILESTONES = [[6], [76], [21], [22], [23], [24], [25], [26], [187, 269, 270, 271], [276]]
STAGE_NAMES = ['Violeta', 'Lino', 'Corelia', 'Amaro', 'Lem', 'Valeria', 'Ástrid', 'Édel', 'Alto Mando', 'Dianta']
POSTGAME = len(MILESTONES)
# Rival and friend variants: the starter's line and the rival's Eevee evolution depend on the player's choice.
VARIANT = {650: -1, 651: -2, 652: -3, 653: -1, 654: -2, 655: -3, 656: -1, 657: -2, 658: -3, 134: -4, 135: -4, 136: -4}
# Battles the walkthrough lists outside their real access point; each one names its evidence.
OVERRIDES = {}


def team(t):
    return tuple(sorted((p['Species'], p['Level']) for p in t['Team']))


def variant(key):
    return tuple(sorted((VARIANT.get(s, s), l) for s, l in key))


def norm(place):
    place = unicodedata.normalize('NFKD', place).encode('ascii', 'ignore').decode().lower()
    place = re.sub(r'\(.*?\)', '', place)
    place = re.sub(r'\b(city|town|gym|kalos|the|outside|inside|revisited|south|north|east|west|upper|lower)\b', '', place)
    return re.sub(r'[^a-z0-9]+', ' ', place).strip()


def same_place(a, b):
    # Exact after normalization: "Santalune Gym" is Santalune City, but Santalune Forest is another place.
    a, b = norm(a), norm(b)
    return bool(a) and a == b


def at_place(place, event):
    # The battle's place, or the building named by its subsection (Lysandre Labs inside Lumiose City).
    return same_place(place, event['location']) or same_place(place, event['sub'])


def generate(extraction, dump_path, v1_path):
    dump = json.load(open(dump_path, encoding='utf-8'))
    v1 = json.load(open(v1_path, encoding='utf-8'))
    trainers = {t['Id']: t for t in dump['Trainers'] if t['Team']}
    by_key, by_variant = collections.defaultdict(list), collections.defaultdict(list)
    for i, t in trainers.items():
        by_key[team(t)].append(i)
        by_variant[variant(team(t))].append(i)
    zones = xy_rom.trainer_zones(extraction)
    english, spanish = xy_rom.locations(extraction, xy_rom.ENGLISH), xy_rom.locations(extraction, xy_rom.SPANISH)
    place_en = {i: english[z[0][1]] for i, z in zones.items()}
    place_es = {i: spanish[z[0][1]] for i, z in zones.items()}

    events = bulbapedia.walkthrough()
    for n, e in enumerate(events):
        e['seq'] = n
        e['key'] = tuple(sorted(e['team']))

    # 1. Candidates of each battle: its exact team; a player-choice battle takes every starter variant; a battle with no exact
    #    match (a typo in the walkthrough) takes the only trainer with the same species whose levels differ by at most 2.
    for e in events:
        exact = by_key.get(e['key'], [])
        if e['choice'] or any(s in VARIANT for s, _ in e['key']) and len(exact) <= 2:
            exact = sorted(set(exact) | set(by_variant.get(variant(e['key']), [])))
        e['fuzzy'] = False
        if not exact:
            species = sorted(s for s, _ in e['key'])
            near = [i for i, t in trainers.items() if sorted(VARIANT.get(p['Species'], p['Species']) for p in t['Team']) == sorted(VARIANT.get(s, s) for s in species)
                    and len(t['Team']) == len(e['key'])
                    and sum(abs(a - b) for a, b in zip(sorted(l for _, l in e['key']), sorted(p['Level'] for p in t['Team']))) <= 2 * len(e['key'])]
            exact, e['fuzzy'] = near, bool(near)
        e['candidates'] = exact

    # 2. Milestones in the walkthrough sequence; each battle belongs to the window of the next milestone after it.
    milestone_of = {i: s for s, ids in enumerate(MILESTONES) for i in ids}
    first = {}
    for e in events:
        for i in e['candidates']:
            if i in milestone_of and len(e['candidates']) == 1:
                first.setdefault(milestone_of[i], e['seq'])
    if sorted(first) != list(range(POSTGAME)) or [first[s] for s in range(POSTGAME)] != sorted(first.values()):
        raise SystemExit('Los hitos no aparecen en orden en el walkthrough: ' + str(first))
    # The window of the Elite Four ends at its first member; Diantha closes it. After her: postgame.
    bounds = [first[s] for s in range(POSTGAME)]

    def stage(seq):
        return next((s for s, b in enumerate(bounds) if seq <= b), POSTGAME)

    # Where each battle can really be fought: a "Requires <HM>" divider moves it to the point where that HM is obtained; the
    # walkthrough's own notes move Route 22 (Détourner Way) to the first visit of Santalune City and the Battle Château's
    # Duke/Duchess opponents to the postgame.
    gates = {e['name'].lower(): e['seq'] for e in events if e['kind'] == 'hm'}
    santalune = next(e['seq'] for e in events if e['kind'] != 'hm' and same_place(e['location'], 'Santalune City'))
    for e in events:
        e['access'], e['why'] = e['seq'], ''
        req = e['requires'].lower()
        if e['part'] == 14 and same_place(e['location'], 'Route 22'):
            # "Though the route was accessible when you first reached the city, it could not be fully explored until now."
            e['access'], e['why'] = santalune, 'Ruta 22 accesible desde Ciudad Novarte (Bulbapedia, parte 14)'
        hms = [h for h in gates if re.search(r"\b" + h + r"\b", req)]
        if hms:
            e['access'] = max([e['access']] + [gates[h] for h in hms])
            e['why'] = (e['why'] + '; ' if e['why'] else '') + 'requiere ' + ' y '.join(hms) + ' (Bulbapedia)'
        if 'defeating the champion' in req:
            e['access'], e['why'] = len(events) + bounds[-1], 'Château: tras ser Duque/Duquesa y vencer a la Campeona (Bulbapedia)'

    # 3. Assign trainers. Identical teams are separated by the map; what the map cannot separate keeps every candidate at the
    #    earliest battle and is reported as ambiguous.
    points, evidence = {}, {}
    groups = collections.defaultdict(list)
    for e in events:
        if e['candidates']:
            groups[tuple(e['candidates'])].append(e)
    for ids, evs in groups.items():
        free = list(ids)
        pending = []
        for e in evs:
            here = [i for i in free if i in place_en and at_place(place_en[i], e)]
            if len(ids) == 1:
                here = [ids[0]] if ids[0] in free else []
            if here:
                take = here if e['choice'] else here[:1]
                for i in take:
                    free.remove(i)
                    conf = 'A' if i in place_en or len(ids) == 1 else 'B'
                    if e['fuzzy']:
                        conf = 'B'
                    points[i] = (stage(e['access']), e['access'], e)
                    evidence[i] = (conf, 'walkthrough' + (' (niveles aproximados)' if e['fuzzy'] else '') + (' + mapa' if i in place_en else '') + (f"; {e['why']}" if e['why'] else ''))
            else:
                pending.append(e)
        if not free:
            continue
        unplaced_events = [e for e in pending]
        if e_ := (unplaced_events[0] if unplaced_events else None):
            if all(stage(x['access']) == stage(e_['access']) for x in unplaced_events) or all(x['choice'] for x in unplaced_events):
                # Same window: pair them in order (variants of one battle share it).
                for k, i in enumerate(sorted(free)):
                    e = unplaced_events[min(k, len(unplaced_events) - 1)] if not e_['choice'] else e_
                    if e_['choice']:
                        e = next((x for x in unplaced_events if i in x['candidates']), e_)
                    points[i] = (stage(e['access']), e['access'], e)
                    single = len(ids) == 1 or e['choice']
                    evidence[i] = ('A' if single and not e['fuzzy'] else 'B' if single else 'C',
                                   'walkthrough' + (', variante de inicial/rival' if e['choice'] else '') + ('' if single else ', equipos idénticos en la misma etapa') + (f"; {e['why']}" if e['why'] else ''))
            else:
                for i in free:
                    if i in place_en:
                        e = next((x for x in unplaced_events if at_place(place_en[i], x)), None)
                        if e:
                            points[i] = (stage(e['access']), e['access'], e)
                            evidence[i] = ('B', 'walkthrough + mapa')
                            continue
                    points[i] = (stage(e_['access']), e_['access'], e_)
                    evidence[i] = ('C', 'AMBIGUO: equipo idéntico en ' + ', '.join(sorted({f"{x['location']} ({STAGE_NAMES[stage(x['access'])] if stage(x['access']) < POSTGAME else 'postgame'})" for x in unplaced_events})) + '; se toma la primera')

    # 4. Trainers on the map that the walkthrough does not list: the first section of their place.
    sections = []
    for e in events:
        if not sections or sections[-1][0] != e['location']:
            sections.append((e['location'], e['seq']))
    for i in trainers:
        if i in points or i not in place_en or i in milestone_of:
            continue
        visits = [(loc, seq) for loc, seq in sections if same_place(loc, place_en[i])]
        if visits:
            loc, seq = visits[0]
            later = {stage(s) for _, s in visits}
            points[i] = (stage(seq), seq, None)
            evidence[i] = ('B' if len(later) == 1 else 'C', f'mapa: {place_en[i]}' + ('' if len(later) == 1 else ', lugar visitado en varias etapas: primera visita'))

    # 5. WikiDex (v1) only for what is still unplaced: placed by its walkthrough or, failing that, by level.
    v1_points = {int(k): v for k, v in v1['points'].items()}
    for i in trainers:
        if i in points or i in milestone_of or i not in v1_points:
            continue
        s, _, from_guide = v1_points[i]
        points[i] = (s, None, None)
        evidence[i] = ('D', 'WikiDex (guía)' if from_guide else 'nivel original (sin otra fuente)')

    def ace(i):
        return max(p['Level'] for p in trainers[i]['Team'])

    # 6. Battle Château (optional, ranks earned with points). Its opponents never enter a window's denominator. Leaders appear
    #    after the player has beaten them in the story; Duke/Duchess and above only after the Champion (both Bulbapedia,
    #    Battle Chateau); the other ranks depend on points, so their window is at least the Château's (Route 7) and the
    #    original level of the rank decides beyond it (auxiliary evidence, confidence C).
    optional = set()
    leader_stage = {n: s for s, n in enumerate(STAGE_NAMES[:8])}
    chateau = [i for i, (s, _, e) in points.items() if e and re.search(r'(?i)battle ch', ' '.join((e['location'], e['section'], e['sub'])))]
    # Leaders hold the rank of Marquis: they also need the player to reach it, as the other Marquis/Marchioness do.
    marquis = min((v1_points[i][0] for i in chateau if i in v1_points and trainers[i]['Class'] in ('Marqués', 'Marquesa')
                   and trainers[i]['Name'].strip() not in leader_stage and points[i][0] < POSTGAME), default=0)
    for i, (s, seq, e) in list(points.items()):
        if not e or not re.search(r'(?i)battle ch', ' '.join((e['location'], e['section'], e['sub']))) or i in milestone_of:
            continue
        optional.add(i)
        if s >= POSTGAME:
            continue
        name = trainers[i]['Name'].strip()
        if name in leader_stage:
            points[i] = (max(s, leader_stage[name] + 1, marquis), None, e)
            evidence[i] = ('C', f'Château: aparece tras vencer a {name} y alcanzar su rango de Marqués (Bulbapedia, Battle Chateau); '
                                'el rango por puntos sigue al de los demás Marqueses')
        elif i in v1_points and v1_points[i][0] > s:
            points[i] = (v1_points[i][0], None, e)
            evidence[i] = ('C', 'Château: rango por puntos; etapa mínima Ruta 7 y nivel original del rango como evidencia auxiliar')
        else:
            evidence[i] = ('B', 'Château: rango inicial accesible desde la Ruta 7')

    # 7. Auxiliary level check: an original ace above the next boss's level means a later access the sources did not state
    #    (it is reported); the level-based window of v1 is kept when it is later than the walkthrough's.
    for i, (s, seq, e) in list(points.items()):
        if i in milestone_of or i in optional or s >= POSTGAME or evidence[i][0] == 'D':
            continue
        if ace(i) > v1['stages'][s]['cap'] + 2 and i in v1_points and s < v1_points[i][0] < POSTGAME:
            points[i] = (v1_points[i][0], None, e)
            evidence[i] = ('C', evidence[i][1] + f"; acceso posterior probable: ace original {ace(i)} > {STAGE_NAMES[s]} {v1['stages'][s]['cap']}, ventana del nivel original")

    # Milestones keep their own window.
    for i, s in milestone_of.items():
        points[i] = (s, first[s], None)
        evidence[i] = ('A', 'hito')

    # Order inside a window: the walkthrough sequence; WikiDex or level-only trainers take the position of the closest placed
    # trainer of their window with the same or lower original ace.
    out = {}
    for i, (s, seq, _) in points.items():
        if seq is None:
            same = sorted((ace(j), q) for j, (t, q, _) in points.items() if t == s and q is not None and j not in milestone_of and j not in optional)
            lower = [q for a, q in same if a <= ace(i)]
            seq = lower[-1] if lower else (same[0][1] if same else 0)
        out[i] = [s, 1000 + seq * 10, 0 if evidence[i][0] == 'D' else 1]
    # The first window starts at the lowest original ace of its trainers placed by evidence (unused or level-only records and
    # optional content do not lower it).
    stage0 = [ace(i) for i, v in out.items() if v[0] == 0 and i not in milestone_of and i not in optional and evidence[i][0] != 'D']
    floors = [f for f in v1.get('floors', []) if f in out and out[f][0] < POSTGAME]
    profile = {
        'game': 'XY', 'version': 2,
        'source': 'Bulbapedia: Walkthrough:Pokémon X and Y (partes 1-17); mapas del juego (NPC 3000+ID, nombres de lugar); WikiDex: Guía de Pokémon X y Pokémon Y (perfil v1)',
        'stages': v1['stages'], 'start': min(stage0),
        'points': {str(i): out[i] for i in sorted(out)},
        'floors': sorted(floors),
        'optional': sorted(i for i in optional if out[i][0] < POSTGAME),
        'teams': {str(i): [p['Level'] for p in trainers[i]['Team']] for i in sorted(out)},
    }
    rows = []
    for i in sorted(out):
        e = points[i][2]
        v = v1_points.get(i)
        rows.append({'id': i, 'clase': trainers[i]['Class'], 'nombre': trainers[i]['Name'],
                     'equipo': ' '.join(f"{dump['Species'][p['Species']]} {p['Level']}" for p in trainers[i]['Team']),
                     'ace': ace(i), 'etapa': out[i][0], 'etapa_nombre': STAGE_NAMES[out[i][0]] if out[i][0] < POSTGAME else 'postgame',
                     'orden': out[i][1], 'opcional': 1 if i in optional else 0, 'confianza': evidence[i][0], 'fuente': evidence[i][1],
                     'walkthrough': f"parte {e['part']} · {e['location']}" if e else '',
                     'mapa': f'{place_es[i]} / {place_en[i]} (zona {zones[i][0][0]})' if i in zones else '',
                     'etapa_v1': '' if v is None else v[0], 'v1_por_guia': '' if v is None else v[2],
                     'aviso': warning(out[i][0], ace(i), v1['stages'])})
    return profile, rows


def warning(stage, ace, stages):
    """Auxiliary level check: an original ace above the next boss, or far below the boss just beaten."""
    if stage >= len(stages):
        return ''
    nxt, prev = stages[stage]['cap'], stages[stage - 1]['cap'] if stage > 0 else 0
    if ace > nxt + 2:
        return f'ace original {ace} > jefe siguiente {nxt}'
    if prev and ace < prev - 8:
        return f'ace original {ace} muy por debajo del jefe anterior {prev}'
    return ''


if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    extraction, dump, v1, out, provenance = sys.argv[1:6]
    profile, rows = generate(extraction, dump, v1)
    json.dump(profile, open(out, 'w', encoding='utf-8', newline='\n'), ensure_ascii=False, separators=(',', ':'))
    with open(provenance, 'w', encoding='utf-8', newline='') as f:
        w = csv.DictWriter(f, fieldnames=list(rows[0]), lineterminator='\n')
        w.writeheader()
        w.writerows(rows)
    c = collections.Counter(r['confianza'] for r in rows)
    print(f"{len(rows)} entrenadores; confianza {dict(sorted(c.items()))}; postgame {sum(1 for r in rows if r['etapa'] == POSTGAME)}; "
          f"cambian de etapa respecto a v1 {sum(1 for r in rows if r['etapa_v1'] != '' and r['etapa_v1'] != r['etapa'])}")
