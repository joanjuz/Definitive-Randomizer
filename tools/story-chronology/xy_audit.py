# Audited corrections for the Pokémon X/Y story chronology (pk3DS.Core/Story/XY.json).
#
# The WikiDex walkthrough cannot place every trainer; generate.py then decides the window by the trainer's original
# level, which put several areas before the boss that actually precedes them (Route 12 after Korrina, the Laverre gym,
# Route 15 after Valerie, the Lysandre Labs after Olympia, Route 21 and Victory Road after Wulfric...). These corrections
# were found while playing a randomized Y (28-11-2026) and are applied here to the profile, not to levels: the engine then
# scales any Trainer Level Caps configuration. Every trainer is identified by its ORIGINAL team (species and level, which
# do not depend on the language), an explicit trainer ID is only accepted when that ID has exactly that team, and a
# signature that is ambiguous or missing is reported and left untouched (never guessed).
#
# Usage: python -I xy_audit.py <XY.json> <X.json trainer dump> [report.md]   (rewrites XY.json in place)
import json, sys, collections

# Windows: 0 Violeta, 1 Lino, 2 Corelia, 3 Amaro, 4 Lem, 5 Valeria, 6 Ástrid, 7 Édel, 8 Alto Mando, 9 Dianta.
STAGE_NAMES = ['Violeta', 'Lino', 'Corelia', 'Amaro', 'Lem', 'Valeria', 'Ástrid', 'Édel', 'Alto Mando', 'Dianta']
GYM_END = 9000000

# V1: Route 12 and the Coumarine gym come after Korrina (window of Ramos). Elisa (Route 12) was the reported case.
ROUTE12 = [('Amancio', [(211, 29), (688, 29)]), ('Zack', [(264, 28)]), ('Elisa', [(336, 27), (241, 29)]),
           ('Dani', [(193, 27), (544, 27), (414, 27)]), ('Bertín', [(335, 27), (128, 29)]), ('Adrián', [(129, 24)] * 6)]
COUMARINE_GYM = [('Chuck', [(512, 32)]), ('Silvio', [(597, 29), (271, 29), (455, 29)]), ('Helen', [(315, 30), (413, 30)]),
                 ('Olivia', [(44, 29), (103, 31)])]

# V2: Laverre gym trainers (Janelle was at 45 before Valerie 42). ID and team must both match.
LAVERRE_GYM = [(245, 'Lia', [(702, 38), (184, 38)]), (248, 'Janelle', [(707, 37), (281, 37), (210, 37)]),
               (250, 'Sakura', [(683, 40)]), (243, 'Chloe', [(685, 40)])]

# V3: areas between Valerie and Olympia (and the Snowbelle gym). Sources: Serebii and Bulbapedia location pages.
AREAS = [
    (6, 32500, 'Fábrica de Poké Balls', [
        ('Recluta Toxicroak', [(454, 37)]), ('Recluta Mightyena/Golbat', [(262, 36), (42, 36)]),
        ('Recluta Scraggy/Mightyena', [(559, 36), (262, 36)]), ('Recluta Swalot', [(317, 37)]),
        ('Admin Scraggy/Houndoom', [(559, 37), (229, 38)])]),
    (6, 33000, 'Ruta 15', [
        ('Silas', [(195, 39), (614, 39)]), ('Luna', [(358, 40)]), ('Dean', [(505, 39), (528, 39), (117, 39)]),
        ('Keith', [(444, 41)]), ('Pedro', [(45, 41)]), ('Molly y Mila', [(426, 40), (670, 40)]),
        ('Mahalyn', [(702, 37), (683, 39)]), ('Carrie', [(607, 38), (578, 38)])]),
    (6, 34000, 'Hotel Desolación', [
        ('Sid', [(560, 39), (319, 39), (624, 39)]), ('Jeanne', [(336, 40), (24, 40)]), ('Zoya y Asa', [(569, 42), (675, 42)]),
        ('Slater', [(206, 42)]), ('Jacques', [(435, 40), (342, 40)]), ('Cecile', [(510, 40), (510, 40)])]),
    (6, 34500, 'Ruta 16', [
        ('Clara', [(587, 38), (277, 40)]), ('Jet', [(301, 37), (581, 39)]), ('Olle', [(310, 40)]),
        ('Gavin', [(358, 37), (329, 37), (663, 39)]), ('Lee', [(342, 39), (28, 39)]), ('Osanna', [(710, 40)]),
        ('Bjorn', [(705, 41)]), ('Achlys y Eos', [(65, 40), (282, 40)]), ('Alice', [(707, 37), (303, 39)]),
        ('Wade', [(61, 37), (61, 39)]), ('Seward', [(340, 40)]), ('Finn', [(550, 38), (550, 38)])]),
    (6, 35000, 'Gruta Helada', [
        ('Ross', [(329, 44)]), ('Celso', [(455, 41), (581, 44)]), ('Era', [(615, 45)]), ('Salvador', [(235, 44)]),
        ('Cordelia', [(680, 46)]), ('Neil', [(26, 42), (55, 42), (105, 43)]), ('Alain', [(75, 40), (75, 41), (703, 42)]),
        ('Delmon', [(369, 42), (112, 42)]), ('Eoin y Wolf', [(326, 44), (297, 46)]), ('Alonzo', [(560, 43), (538, 44)]),
        ('Kinsey', [(539, 43), (620, 44)]), ('Kenji', [(533, 46)]), ('Brent', [(476, 44)]), ('Gabrielle', [(308, 46)]),
        ('Recluta Golbat/Manectric', [(42, 42), (310, 42)]), ('Mable', [(229, 48)])]),
    (6, 35500, 'Ruta 17', [('Anila', [(479, 42), (12, 44)])]),
    (6, GYM_END, 'Gimnasio de Ástrid', [
        ('Paschal', [(103, 46)]), ('Harry', [(308, 46)]), ('Arthur', [(579, 46)]), ('Arachna', [(124, 46)]),
        ('Melanie', [(282, 46)])]),
    (7, GYM_END, 'Gimnasio de Édel', [
        ('Imelda', [(215, 54), (91, 55)]), ('Viktor', [(225, 54), (473, 55)]),
        ('Shannon', [(615, 52), (221, 53), (124, 54)]), ('Theo', [(614, 54), (584, 55)])]),
]
# Independent identifications; each must also have exactly the listed original team.
PINNED = {'Molly y Mila': 403, 'Pedro': 428, 'Alice': 411, 'Wade': 396, 'Seward': 395, 'Finn': 394, 'Ross': 416,
          'Celso': 381, 'Era': 385}

# V4: the Team Flare arc opens the window of Wulfric (Lysandre Café, Lysandre Labs with Lysandre and Lysson's second
# battle against Malva... Amapola 2 was at 65 after Olympia 48+). Fraction = position inside the window.
FLARE = [
    ('Café: recluta Scrafty', [(560, 46)], .00, 326), ('Café: recluta Liepard', [(510, 46)], .00, 352),
    ('Lysson 1', [(619, 45), (198, 45), (668, 47), (130, 49)], .20, 303), ('Laboratorio: Swalot', [(317, 46)], .10, 318),
    ('Amapola 2', [(262, 46), (621, 48)], .30, 344), ('Laboratorio: Swalot/Liepard', [(317, 45), (510, 43)], .23, 310),
    ('Laboratorio: Liepard/Mightyena', [(510, 44), (262, 44)], .23, None),
    ('Laboratorio: Houndoom/Toxicroak', [(229, 44), (454, 44)], .27, None),
    ('Laboratorio: Manectric/Scrafty', [(310, 43), (560, 45)], .27, None), ('Caléndula 2', [(310, 46), (452, 48)], .40, None),
    ('Begonia 2', [(510, 46), (625, 48)], .40, None), ('Laboratorio: Mightyena/Toxicroak', [(262, 43), (454, 45)], .35, None),
    ('Laboratorio: Golbat', [(42, 46)], .35, None), ('Laboratorio: Toxicroak/Liepard', [(454, 44), (510, 44)], .35, None),
    ('Melia 2', [(229, 46), (461, 48)], .45, None), ('Xero', [(169, 46), (687, 48)], .50, 345),
    ('Lysson 2', [(620, 47), (430, 47), (668, 49), (130, 51)], .60, 525), ('Guarida: Toxicroak', [(454, 50)], .59, None),
    ('Guarida: Liepard', [(510, 48)], .59, None), ('Guarida: Manectric', [(310, 50)], .62, None),
    ('Guarida: Mightyena', [(262, 48)], .62, None), ('Guarida: Houndoom', [(229, 50)], .65, None),
    ('Guarida: Scrafty', [(560, 48)], .65, None), ('Guarida: Swalot', [(317, 50)], .68, None),
    ('Guarida: Liepard/Manectric', [(510, 47), (310, 48)], .68, None), ('Guarida: Golbat', [(42, 50)], .70, None),
    ('Guarida: Mightyena/Houndoom', [(262, 47), (229, 48)], .70, None),
    ('Lysson 3', [(620, 49), (430, 49), (668, 51), (130, 53)], .75, 526),
]

# V5/V5.1: Route 21 and Victory Road come after Wulfric (window of the Elite Four). The rival's six variants (three
# starters x Calem/Serena) were identified in the original data: teams with Altaria Lv58 (V5 had 57) and the final
# starter Lv61, IDs 341-343 (Kalm/Calem) and 593-595 (Serena). (name, area, team, expected matches)
VICTORY = [
    ('Mireille', 'Ruta 21', [(302, 55), (558, 56)], 1), ('Elina y Sean', 'Ruta 21', [(321, 57), (45, 57)], 1),
    ('Evan', 'Ruta 21', [(609, 58)], 1), ('Trisha', 'Ruta 21', [(697, 59)], 1), ('Louis', 'Ruta 21', [(450, 55), (699, 57)], 1),
    ('Robbie', 'Entrada', [(703, 56), (26, 56), (230, 57)], 1), ('Alanza', 'Cueva 1', [(461, 60)], 1),
    ('Bence', 'Cueva 1', [(208, 56), (101, 56), (115, 57)], 1), ('Markus', 'Cueva 1', [(68, 60)], 1),
    ('Veronique', 'Cueva 1', [(701, 57), (620, 58)], 1), ('Farid', 'Exterior 2', [(612, 58)], 1),
    ('Sigrid', 'Cueva 2', [(308, 60)], 1), ('William', 'Cueva 2', [(196, 58)], 1), ('Ander', 'Cueva 2', [(675, 57), (214, 58)], 1),
    ('Arman y Hugo', 'Cueva 2', [(308, 58), (475, 60)], 1), ('Esmeralda', 'Exterior 3', [(184, 56), (671, 56)], 1),
    ('Endora', 'Exterior 3', [(711, 58)], 1),
    ('Rival Chesnaught', 'Exterior 3', [(678, 57), (334, 58), (134, 57), (359, 59), (652, 61)], 2),
    ('Rival Delphox', 'Exterior 3', [(678, 57), (334, 58), (135, 57), (359, 59), (655, 61)], 2),
    ('Rival Greninja', 'Exterior 3', [(678, 57), (334, 58), (136, 57), (359, 59), (658, 61)], 2),
    ('Petra', 'Cueva 3', [(80, 57), (334, 57)], 1), ('Inga', 'Cueva 3', [(663, 61)], 1), ('Ralf', 'Cueva 3', [(169, 59)], 1),
    ('Gerard', 'Cueva 3', [(354, 57), (470, 59)], 1), ('Vincent', 'Exterior 4', [(235, 58)], 1),
    ('Michele', 'Exterior 4', [(219, 57), (212, 58)], 1), ('Corwin', 'Exterior 4', [(324, 56), (76, 56)], 1),
    ('Timeo', 'Cueva 4', [(709, 57), (526, 59)], 1), ('Catrina', 'Cueva 4', [(471, 57), (143, 59)], 1),
    ('Gilles', 'Cueva 4', [(227, 55), (65, 57), (197, 55)], 1),
]
RIVALS = {341, 342, 343, 593, 594, 595}


def key(team):
    return tuple(sorted((s, l) for s, l in team))


def apply(profile, trainers):
    points = profile['points']
    milestones = {i for s in profile['stages'] for i in s['milestones']}
    by_team = collections.defaultdict(list)
    for t in trainers:
        if t['Team']:
            by_team[key((p['Species'], p['Level']) for p in t['Team'])].append(t['Id'])
    teams = {t['Id']: key((p['Species'], p['Level']) for p in t['Team']) for t in trainers if t['Team']}
    log, floors, changed = [], set(profile.get('floors', [])), {}

    def place(i, stage, order, name, floor=False):
        old = points.get(str(i))
        if i in milestones or old is None:
            raise ValueError(f'{name}: ID {i} es un hito o no está en el perfil.')
        if old[0] >= len(profile['stages']):
            raise ValueError(f'{name}: ID {i} es postgame en el perfil.')
        points[str(i)] = [stage, order, 1]
        changed[i] = name
        if floor:
            floors.add(i)
        log.append((i, name, STAGE_NAMES[old[0]], STAGE_NAMES[stage], old[1], order))

    def pending(name, detail):
        log.append((None, name, 'PENDIENTE', detail, '', ''))

    # V1
    for group, base in ((ROUTE12, 28000), (COUMARINE_GYM, 30000)):
        for j, (name, team) in enumerate(group):
            found = [i for i in by_team.get(key(team), []) if str(i) in points and 2 <= points[str(i)][0] <= 4 and i not in milestones]
            orders = {points[str(i)][1] for i in found}
            if found and (len(found) == 1 or len(orders) == 1):
                for i in found:
                    place(i, 3, base + j, name + ' [Ruta 12 / gimnasio de Amaro]')
            else:
                pending(name, f'candidatos {found}')
    # V2
    for position, (i, name, team) in enumerate(LAVERRE_GYM):
        if teams.get(i) != key(team):
            raise ValueError(f'El equipo original de {name} (ID {i}) no coincide; no se corrige a ciegas.')
        place(i, 5, GYM_END + position, name + ' [gimnasio de Valeria]')
    # V3
    signature_sources = collections.Counter(key(team) for _, _, _, rows in AREAS for _, team in rows)
    for stage, base, area, rows in AREAS:
        for j, (name, team) in enumerate(rows):
            matches = by_team.get(key(team), [])
            pin = PINNED.get(name)
            chosen = pin if pin is not None and pin in matches else (matches[0] if pin is None and len(matches) == 1 and signature_sources[key(team)] == 1 else None)
            if pin is not None and chosen is None:
                raise ValueError(f'{name}: el ID {pin} no tiene el equipo original esperado.')
            if chosen is None or chosen in changed or chosen in milestones:
                pending(f'{name} [{area}]', f'candidatos {matches}')
                continue
            place(chosen, stage, base + j, f'{name} [{area}]')
    # V4
    for name, team, fraction, pin in FLARE:
        matches = by_team.get(key(team), [])
        chosen = pin if pin is not None and pin in matches else (matches[0] if pin is None and len(matches) == 1 else None)
        if pin is not None and chosen is None:
            raise ValueError(f'{name}: el ID {pin} no tiene el equipo original esperado.')
        if chosen is None or chosen in changed or chosen in milestones:
            pending(f'{name} [arco Flare]', f'candidatos {matches}')
            continue
        place(chosen, 7, 36900 + round(fraction * 100), f'{name} [arco Flare]', floor=True)
    # V5/V5.1
    for j, (name, area, team, expected) in enumerate(VICTORY):
        matches = by_team.get(key(team), [])
        if len(matches) != expected or any(i in milestones for i in matches):
            pending(f'{name} [{area}]', f'candidatos {matches}, esperados {expected}')
            continue
        if expected == 2 and not set(matches) <= RIVALS:
            raise ValueError(f'{name}: las variantes encontradas {matches} no son las del rival.')
        for i in matches:
            place(i, 8, 47000 + 10 * j, f'{name} [{area}]', floor=True)
    profile['floors'] = sorted(floors)
    return log


def report(log, path):
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        f.write('# Auditoría de la cronología X/Y (xy_audit.py)\n\n')
        f.write('Generado sobre el volcado de entrenadores ORIGINAL. Cada fila es un entrenador identificado por su equipo original.\n\n')
        f.write('| ID | Entrenador [lugar] | Ventana anterior | Ventana corregida | Orden anterior | Orden nuevo |\n|---|---|---|---|---|---|\n')
        for row in log:
            f.write('| ' + ' | '.join('' if v is None else str(v) for v in row) + ' |\n')


if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    profile_path, dump_path = sys.argv[1], sys.argv[2]
    profile = json.load(open(profile_path, encoding='utf-8'))
    dump = json.load(open(dump_path, encoding='utf-8'))
    if profile.get('game') != 'XY' or dump.get('Game') not in ('XY', None):
        raise SystemExit('Se requieren el perfil y el volcado de Pokémon X/Y.')
    if profile.get('floors'):
        raise SystemExit('El perfil ya contiene correcciones auditadas; regenera el perfil base antes de aplicarlas otra vez.')
    log = apply(profile, dump['Trainers'])
    json.dump(profile, open(profile_path, 'w', encoding='utf-8'), ensure_ascii=False, separators=(',', ':'))
    if len(sys.argv) > 3:
        report(log, sys.argv[3])
    moved = sum(1 for r in log if r[0] is not None)
    print(f'{moved} entrenadores reubicados; {sum(1 for r in log if r[0] is None)} firmas pendientes.')
    for r in log:
        if r[0] is None:
            print('PENDIENTE', r[1], r[3])
