# Chronology by ACCESS (pk3DS.Core/Story/<KEY>.v2.json; BDSP.v2): every trainer is placed at the earliest point of the story where
# the player can reach it, not where the walkthrough happens to visit it.
#   1. Bulbapedia walkthrough of the game: order of the battles, recognized by team; what a divider requires is kept for the report.
#   2. Maps of the game (--trainer-dump): a trainer the walkthrough leaves out takes the place of its map.
#   3. access_rules.py: what opens each place (a badge, an HM, a person that steps aside), with its source. It wins over 1 and 2.
# The original level never decides where a trainer with a place goes; it only orders the rematches, which happen anywhere, and marks
# in the report what deserves a second look.
#   python access_chronology.py KEY dump.json [--report out.txt]      (STORY_CACHE = folder of the wiki cache)
import collections, csv, json, os, re, sys
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import bulbapedia
from access_rules import GAMES

STORY = os.path.join(HERE, '..', '..', 'pk3DS.Core', 'Story')


def ace(t):
    return max(p['Level'] for p in t['Team'])


class Chronology:
    def __init__(self, key, dump):
        self.key, self.game = key, GAMES[key]
        data = json.load(open(dump, encoding='utf-8'))
        self.trainers = {t['Id']: t for t in data['Trainers'] if t['Team'] and t['Id'] > 0}
        self.places = data.get('Places') or {}
        self.old = json.load(open(os.path.join(STORY, self.game.get('old', key) + '.json'), encoding='utf-8-sig'))
        self.stages = [(s['name'], s['milestones'], s['cap']) for s in self.old['stages']]
        self.read()

    def map_names(self, i):
        return [self.places.get(m, m) for m in self.trainers[i].get('Maps') or []]

    def read(self):
        """Position of each trainer in the walkthrough; the teams of one battle (one per starter, one per partner) share it."""
        teams = collections.defaultdict(list)
        for i, t in self.trainers.items():
            teams[tuple(sorted((p['Species'], p['Level']) for p in t['Team']))].append(i)
        self.at, self.seen, self.hm, self.unknown, self.sections = {}, {}, {}, [], {}
        n, last = 0, None
        for b in bulbapedia.walkthrough(self.game['title'], self.game['parts'], True):
            if b['kind'] == 'place':
                n += 1
                self.sections.setdefault(b['name'], n)
                last = None
                continue
            if b['kind'] == 'hm':
                self.hm.setdefault(b['name'], n + 0.5)
                continue
            if re.match('Rematch', b['requires']):
                continue   # placed with the rest of the rematches
            same = teams.get(tuple(sorted(b['team'])), [])
            found = [i for i in same if self.trainers[i]['Name'] and self.trainers[i]['Name'].lower() in b['name'].lower()] or (same if len(same) < 7 else [])   # many records share the team of a place-holder
            group = (b['part'], b['section'], b['name']) if b['choice'] else None
            if group is None or group != last:
                n += 1
            last = group
            if not found and re.match(r'(Gym )?Leader|Elite|Champion', b['cls']):
                # The guide gives the teams of another difficulty: the boss of that name that has not been beaten yet.
                found = [next((i for _, ids, _ in self.stages for i in ids if i not in self.at and self.trainers[i]['Name'] == b['name']), 0)]
                found = [i for i in found if i]
            if not found:
                self.unknown.append((b['part'], b['section'], b['name'], max([l for _, l in b['team']] or [0])))
            for i in found:
                self.at.setdefault(i, n)
                self.seen.setdefault(i, f"{b['part']}: {b['section']}" + (f" ({b['requires']})" if b['requires'] else ''))

    def select(self, who):
        """Trainers of a rule: IDs, ranges, or the internal name of their maps ('R204A', 'C05GYM*')."""
        out = []
        for w in who if isinstance(who, (list, tuple)) else [who]:
            if isinstance(w, int):
                out.append(w)
            elif isinstance(w, range):
                out.extend(w)
            else:
                exact = not w.endswith('*')
                hit = [i for i in self.trainers if any(w in re.split(r' · ', m) if exact else any(x.startswith(w[:-1]) for x in re.split(r' · ', m)) for m in self.map_names(i))]
                if not hit:
                    raise SystemExit(f'{self.key}: rule without trainers: {w}')
                out.extend(hit)
        return [i for i in dict.fromkeys(out) if i in self.trainers]

    def build(self):
        place, why = {}, {}
        for i, n in self.at.items():
            place[i], why[i] = n, ('guide', self.seen[i])
        for s, (_, ids, _) in enumerate(self.stages):
            missing = [i for i in ids if i not in place]
            if len(missing) == len(ids):
                fixed = self.game.get('bosses', {}).get(s)
                if fixed is None:
                    raise SystemExit(f'{self.key}: the walkthrough has no battle for {self.stages[s]}')
                for i in ids:
                    place[i], why[i] = self.at.get(fixed[0], 0) + fixed[1], ('boss', 'by hand')
            for i in missing:
                place.setdefault(i, min(place[j] for j in ids if j in place)); why.setdefault(i, ('boss', 'same battle'))

        def anchor(where):
            if isinstance(where, int):
                return place[where]
            return self.hm[where[3:]] if where.startswith('hm ') else self.sections[where]
        for who, when, where, reason in self.game['access']:
            ids = self.select(who)
            base = anchor(where)
            # The group keeps its own order next to what opens it.
            order = {i: k for k, i in enumerate(sorted(ids, key=lambda i: (place.get(i, 10 ** 6), i)))}
            same = {}
            for i in ids:
                k = same.setdefault(place[i], order[i]) if i in place else order[i]
                place[i] = base + {'after': 0.2, 'before': -0.4, 'with': 0}[when] + k / 1000
                why[i] = ('access', reason)
        for group in self.game.get('together', []):
            ids = [i for i in self.select(group) if i in self.trainers]
            first = min((i for i in ids if i in place), key=lambda i: place[i])
            for i in ids:
                place[i], why[i] = place[first], why[first]

        # What the walkthrough leaves out goes with the others of its map, or of its building.
        known = collections.defaultdict(list)
        for i in list(place):
            for m in self.map_names(i):
                known[m].append(place[i])
        for i in self.trainers:
            if i in place:
                continue
            for reach in (lambda a, b: a == b, lambda a, b: self.building(a) == self.building(b)):
                near = sorted(n for m in self.map_names(i) for k, ns in known.items() if reach(m, k) for n in ns)
                if near:
                    place[i], why[i] = near[len(near) // 2], ('map', '/'.join(self.map_names(i)))
                    break
            else:
                spot = [self.sections[p] for m in self.map_names(i) for p in [self.spot(m)] if p in self.sections]
                if spot:
                    place[i], why[i] = min(spot), ('map', 'first visit to ' + '/'.join(self.map_names(i)))

        # Then WikiDex: the previous chronology says next to whom it is found.
        near = {}
        for i, (s, o, guide) in self.old['points'].items():
            if guide and int(i) in place:
                near.setdefault(s, []).append((o, int(i)))
        for i, (s, o, guide) in self.old['points'].items():
            i = int(i)
            if guide and i not in place and i in self.trainers and s == len(self.stages):
                place[i], why[i] = 10 ** 6, ('wikidex', 'after the end of the story')
            elif guide and i not in place and i in self.trainers and s in near:
                other = min(near[s], key=lambda p: (abs(p[0] - o), p[0]))[1]
                place[i], why[i] = place[other], ('wikidex', f'next to {other} {self.trainers[other]["Name"]}')

        boss = [min(place[i] for i in ids) for _, ids, _ in self.stages]
        if boss != sorted(boss):
            raise SystemExit(f'{self.key}: the bosses are not in order {boss}')
        post = len(self.stages)
        stage = lambda n: next((s for s in range(post) if n <= boss[s] or s == post - 2 and n < boss[-1] and self.stages[s][0].startswith('Alto Mando')), post)
        # A team above its window that only WikiDex places is a later battle of someone met there (phone, Vs. Seeker): by level, below.
        for i in [i for i, w in why.items() if w[0] == 'wikidex' and stage(place[i]) < post and ace(self.trainers[i]) > self.stages[stage(place[i])][2] + 1]:
            del place[i], why[i]
        after = set(self.select(self.game.get('postgame', [])))
        final = {}
        for i, n in place.items():
            final[i] = (post if i in after else stage(n), n)
        for s, (_, ids, _) in enumerate(self.stages):
            for i in ids:
                final[i] = (s, boss[s])
                why[i] = ('boss', self.stages[s][0])
        for i in after - set(final):
            final[i], why[i] = (post, 10 ** 6), ('postgame', 'after the end of the story')

        # Rematches and trainers without a place: by level, never before the trainer they repeat.
        caps = [c for _, _, c in self.stages]
        optional = []
        names = collections.defaultdict(list)
        for i, (s, n) in final.items():
            names[self.trainers[i]['Class'], self.trainers[i]['Name']].append((s, n, ace(self.trainers[i])))
        for i, t in self.trainers.items():
            if i in final or str(i) not in self.old['points']:
                continue
            # Only an easier team of the same trainer comes before; some games give the stronger one a place (Nimbasa City's stadiums).
            base = min([(s, n) for s, n, a in names.get((t['Class'], t['Name']), []) if a <= ace(t)] or [(0, 0)])
            first = max(base[0], self.game.get('rematches', 0) if base[1] else 0)
            s = next((k for k in range(first, post) if ace(t) <= caps[k]), post) if first < post else post
            low, high = (boss[s - 1], boss[s]) if 0 < s < post else (0, boss[0])
            floor = caps[s - 1] if 0 < s < post else 1
            share = min(1, max(0, (ace(t) - floor) / max(1, caps[min(s, post - 1)] - floor)))
            n = max(low + 0.01, base[1], low + (high - low) * share * 0.99) if s < post else 10 ** 6
            final[i], why[i] = (s, n), ('level', 'rematch' if base[1] else 'not in the walkthrough nor on a map')
            if s < post:
                optional.append(i)
        self.final, self.why, self.optional, self.boss = final, why, sorted(optional), boss

    @staticmethod
    def spot(name):
        """Name of the place without the internal name of the map."""
        return next((p for p in name.split(' · ') if not re.match(r'(\d+|area .*)$', p)), name).replace('’', "'")

    @staticmethod
    def building(name):
        """C05GYM0102 and C05GYM0105 are floors of one building; 'area 3.1' and 'area 3.2' are not."""
        inner = name.split(' · ')[-1]
        m = re.match(r'([A-Z]\d+(?:GYM|R)?\d{2})\d{2}$', inner)
        return m[1] if m else name

    def save(self):
        post = len(self.stages)
        points = {}
        for s in range(post + 1):
            orders = {n: k for k, n in enumerate(sorted({n for own, n in self.final.values() if own == s}))}
            for i, (own, n) in self.final.items():
                if own == s:
                    points[i] = [s, orders[n], 0 if self.why[i][0] == 'level' else 1]
        data = {'game': self.old['game'], 'source': f"Bulbapedia, {self.game['title']} and its location articles, and the maps of the game: each trainer at the first point of the story where it can be reached",
                'stages': self.old['stages']}
        if self.game.get('keepLevels'):
            data['keepLevels'] = True
        data['optional'] = self.optional
        data['points'] = {str(i): points[i] for i in sorted(points)}
        with open(os.path.join(STORY, self.key + '.v2.json'), 'w', encoding='utf-8', newline='\n') as f:
            json.dump(data, f, ensure_ascii=False, separators=(',', ':'))
            f.write('\n')
        os.makedirs(os.path.join(HERE, 'provenance'), exist_ok=True)
        with open(os.path.join(HERE, 'provenance', self.key + '.csv'), 'w', encoding='utf-8', newline='') as f:
            w = csv.writer(f, lineterminator='\n')
            w.writerow(['id', 'class', 'name', 'ace', 'stage', 'order', 'previous stage', 'source', 'reason', 'place'])
            for i in sorted(points, key=lambda i: (*points[i][:2], i)):
                t, o = self.trainers[i], self.old['points'].get(str(i))
                w.writerow([i, t['Class'], t['Name'], ace(t), points[i][0], points[i][1], '' if o is None else o[0], *self.why[i], ' / '.join(self.map_names(i))])
        return points

    def review(self, points, out):
        post, caps = len(self.stages), [c for _, _, c in self.stages]
        p = lambda *a: print(*a, file=out)
        name = lambda i: f"{i} {self.trainers[i]['Name']} L{ace(self.trainers[i])} {'/'.join(self.map_names(i))} [{self.why[i][0]}: {self.why[i][1]}]"
        kinds = collections.Counter(w[0] for w in self.why.values())
        moved = [i for i, v in points.items() if (o := self.old['points'].get(str(i))) and o[0] != v[0] and self.why[i][0] != 'level']
        p(f"{self.key}: {len(points)} trainers; stages {[sum(v[0] == s for v in points.values()) for s in range(post + 1)]}; sources {dict(kinds)}; {len(self.optional)} optional; {len(moved)} change of stage")
        p('battles of the guide without trainer:', self.unknown)
        bosses = {i for _, ids, _ in self.stages for i in ids}
        placed = [i for i in points if self.why[i][0] != 'level' and i not in bosses and points[i][0] < post]
        def groups(title, test):
            p('\n' + title)
            found = collections.defaultdict(list)
            for i in sorted(placed if 'POST' not in title else points, key=lambda i: points[i]):
                if test(points[i][0], ace(self.trainers[i])):
                    found[points[i][0], '/'.join(self.map_names(i)), *self.why[i]].append(f"{i}:{ace(self.trainers[i])}")
            for (s, where, kind, reason), who in found.items():
                p(f"   s{s} {where} [{kind}: {reason}]", ' '.join(who))
        # A regular trainer of this game stays some levels under the Leader just beaten: what counts is being far from the others.
        groups('LOW for its stage (reachable earlier?)', lambda s, a: s and a < caps[s - 1] - 7)
        groups('HIGH for its stage (reachable later?)', lambda s, a: s < post and a > caps[s] + 1)
        groups('POSTGAME below the end', lambda s, a: s == post and a < caps[-2] - 8)
        p('\nby level:', '; '.join(f"{i} {self.trainers[i]['Name']} L{ace(self.trainers[i])} s{points[i][0]}" for i in points if self.why[i][0] == 'level' and self.why[i][1] != 'rematch'))
        p('\nnot placed:', '; '.join(f"{i} {self.trainers[i]['Class']} {self.trainers[i]['Name']} L{ace(self.trainers[i])}" for i in self.trainers if i not in points))


if __name__ == '__main__':
    c = Chronology(sys.argv[1], sys.argv[2])
    c.build()
    rows = c.save()
    if '--report' in sys.argv:
        with open(sys.argv[sys.argv.index('--report') + 1], 'w', encoding='utf-8') as f:
            c.review(rows, f)
    sys.stdout.reconfigure(encoding='utf-8')
    c.review(rows, sys.stdout)
