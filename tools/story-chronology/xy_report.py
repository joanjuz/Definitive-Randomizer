# Compact comparison of the X/Y trainer scaling (version 1 vs version 2) from the CSVs of
#   dotnet 3DS.Progressive.Tests.dll --xy-scaling-report <dir> <X extraction> [<other extraction>...]
# joined with the chronology's provenance (xy_v2_provenance.csv). Each trainer is judged against the version 2 chronology,
# the one placed by evidence: a team whose ace ends below the cap of the boss just beaten (minus the separation) was left
# artificially low.
#
# Usage: python -I xy_report.py <report dir> <source name> <xy_v2_provenance.csv> <out.md>
import csv, os, sys, collections

CONFIGS = ['propietario', 'originales', 'bajos', 'altos', 'iguales-decrecientes']
CAPS = {'propietario': [16, 30, 37, 45, 47, 52, 65, 78, 82, 85], 'originales': [12, 25, 32, 34, 37, 42, 48, 59, 65, 68],
        'bajos': [10, 18, 24, 28, 31, 35, 40, 46, 52, 55], 'altos': [20, 34, 42, 50, 55, 60, 70, 80, 88, 92],
        'iguales-decrecientes': [15, 25, 25, 24, 30, 31, 40, 38, 50, 55]}
STAGES = ['Violeta', 'Lino', 'Corelia', 'Amaro', 'Lem', 'Valeria', 'Ástrid', 'Édel', 'Alto Mando', 'Dianta']
MILESTONES = {6, 76, 21, 22, 23, 24, 25, 26, 187, 269, 270, 271, 276}
GAP = 2
# Former ambiguous signatures and cases met while playing X/Y.
FOCUS = [(152, 'Amancio (firma ambigua v1)'), (429, 'Jon/Dean, Ruta 15 (firma ambigua v1)'), (171, 'Medicham 46, Fluxus (firma ambigua v1)'),
         (398, 'Medicham 46, Gruta Helada (firma ambigua v1)'), (346, 'Melia, Gruta Helada (firma ambigua v1)'),
         (311, 'Golbat 46, Laboratorios (firma ambigua v1)'), (552, 'Scrafty 48, Guarida (firma ambigua v1)'),
         (151, 'Elisa, Ruta 12'), (248, 'Janelle, gimnasio de Valeria'), (403, 'Molly y Mila, Ruta 15'), (344, 'Amapola 2'),
         (536, 'Esmeralda, Calle Victoria'), (341, 'Rival, Calle Victoria'), (435, 'Rival, primer multicombate'),
         (46, 'Ruta 22 temprana'), (65, 'Ruta 22 tras Surf y Cascada'), (98, 'Bahía Azul'), (254, 'Château: Marquesa Violeta'),
         (272, 'Château: Duque Tileo')]


def levels(s):
    return [int(x) for x in s.split('/')] if s else []


def load(directory, source, config):
    with open(os.path.join(directory, f'{source}-{config}.csv'), encoding='utf-8') as f:
        return {int(r['id']): r for r in csv.DictReader(f)}


def main(directory, source, provenance, out):
    prov = {int(r['id']): r for r in csv.DictReader(open(provenance, encoding='utf-8'))}
    lines = ['# Escalado de entrenadores X/Y: versión 1 frente a versión 2', '',
             f'Fuente: `{source}`, en memoria. Separación 2, curva 1,6, reglas «Ace» (0) en los entrenadores importantes y el cap de cada jefe en su regla.',
             'Cada entrenador se juzga con la cronología V2. «Bajo el jefe anterior»: el ace queda por debajo del cap del jefe recién vencido menos la separación.', '']
    lines += ['| Configuración | Escalados | Cambian v1→v2 | Bajo el jefe anterior v1 | v2 | Miembros < cap anterior − 2 v1 | v2 | Bajan a 5 v1 | v2 | v2 sin mínimo: < 5 |',
              '|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|']
    for config in CONFIGS:
        rows = load(directory, source, config)
        caps = CAPS[config]
        scaled = [r for i, r in rows.items() if r['etapa'] and int(r['etapa']) < 10 and i not in MILESTONES and prov.get(i, {}).get('opcional') != '1']
        changed = sum(1 for r in scaled if r['v1'] != r['v2'])

        def prev(r):
            s = int(r['etapa'])
            return min(caps[s - 1], caps[s] - 1) if s > 0 else 0
        low_ace = lambda key: sum(1 for r in scaled if int(r['etapa']) > 0 and max(levels(r[key])) < prev(r) - GAP)
        low_member = lambda key: sum(1 for r in scaled if int(r['etapa']) > 0 and min(levels(r[key])) < prev(r) - GAP)
        # Pulled down to 5 from a higher original level (a team already at 5 or below in the game is not counted).
        at5 = lambda key: sum(l == 5 and o > 5 for r in scaled for l, o in zip(levels(r[key]), levels(r['original'])))
        free = sum(l < 5 for r in scaled for l in levels(r['v2_sin_minimo']))
        lines.append(f"| {config} ({'/'.join(map(str, caps))}) | {len(scaled)} | {changed} | {low_ace('v1')} | {low_ace('v2')} | {low_member('v1')} | {low_member('v2')} | {at5('v1')} | {at5('v2')} | {free} |")
    lines += ['', '## Ventanas sin margen (configuración «iguales-decrecientes»)', '']
    rows = load(directory, source, 'iguales-decrecientes')
    kinds = collections.Counter((int(r['etapa']), r['tipo_ventana'], r['ventana']) for r in rows.values() if r['etapa'] and int(r['etapa']) < 10)
    lines += ['| Etapa | Tipo | Niveles | Entrenadores |', '|---|---|---|---:|']
    for (s, k, w), n in sorted(kinds.items()):
        lines.append(f'| {STAGES[s]} | {k} | {w} | {n} |')
    lines += ['', '## Casos señalados (configuración del propietario)', '',
              '| ID | Entrenador | Lugar (mapa · walkthrough) | Etapa v1 → v2 | Original | v1 | v2 | Confianza · motivo |', '|---|---|---|---|---|---|---|---|']
    rows = load(directory, source, 'propietario')
    for i, label in FOCUS:
        r, p = rows[i], prov.get(i, {})
        stage = int(r['etapa']) if r['etapa'] else None
        name = STAGES[stage] if stage is not None and stage < 10 else 'postgame'
        v1s = p.get('etapa_v1', '')
        v1name = STAGES[int(v1s)] if v1s not in ('', '10') else ('postgame' if v1s == '10' else '')
        place = ' · '.join(x for x in (p.get('mapa', '').split(' (zona')[0], p.get('walkthrough', '')) if x)
        lines.append(f"| {i} | {label} | {place} | {v1name} → {name} | {r['original']} | {r['v1']} | {r['v2']} | {p.get('confianza', '')} · {r['motivo'] or p.get('fuente', '')} |")
    lines += ['', '## Muestra por etapa (configuración del propietario): primer y último entrenador de cada ventana', '',
              '| Etapa | ID | Lugar | Original | v1 | v2 | Motivo |', '|---|---|---|---|---|---|---|']
    by_stage = collections.defaultdict(list)
    for i, r in rows.items():
        if r['etapa'] and int(r['etapa']) < 10 and i not in MILESTONES and prov.get(i, {}).get('opcional') != '1' and prov.get(i, {}).get('confianza') in ('A', 'B'):
            by_stage[int(r['etapa'])].append((int(prov[i]['orden']), i))
    for s in sorted(by_stage):
        picks = sorted(by_stage[s])
        for _, i in (picks[0], picks[-1]):
            r, p = rows[i], prov[i]
            lines.append(f"| {STAGES[s]} | {i} | {p.get('walkthrough', '')} | {r['original']} | {r['v1']} | {r['v2']} | {r['motivo']} |")
    open(out, 'w', encoding='utf-8', newline='\n').write('\n'.join(lines) + '\n')


if __name__ == '__main__':
    main(*sys.argv[1:5])
