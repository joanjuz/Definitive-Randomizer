# Bulbapedia walkthrough (Walkthrough:Pokémon X and Y/Part N): every trainer battle in story order, with its section
# (an English location heading) and its team as National Dex number and level. Pages are read through the MediaWiki API and
# cached on disk (STORY_CACHE), like wiki.py does for WikiDex.
import json, os, re, time, hashlib, urllib.request, urllib.parse

CACHE = os.environ.get('STORY_CACHE', os.path.join(os.path.dirname(os.path.abspath(__file__)), 'cache'))
API = 'https://bulbapedia.bulbagarden.net/w/api.php'


def wikitext(title):
    os.makedirs(CACHE, exist_ok=True)
    path = os.path.join(CACHE, 'bulba-' + hashlib.sha1(title.encode('utf-8')).hexdigest() + '.json')
    if os.path.exists(path):
        return json.load(open(path, encoding='utf-8'))['text']
    url = API + '?' + urllib.parse.urlencode({'action': 'parse', 'page': title, 'prop': 'wikitext', 'redirects': 1, 'format': 'json', 'formatversion': 2})
    for attempt in range(4):
        try:
            req = urllib.request.Request(url, headers={'User-Agent': 'python-wiki-reader/1.0'})
            with urllib.request.urlopen(req, timeout=60) as r:
                text = json.loads(r.read().decode('utf-8'))['parse']['wikitext']
            json.dump({'title': title, 'text': text}, open(path, 'w', encoding='utf-8'), ensure_ascii=False)
            time.sleep(1)
            return text
        except Exception:
            time.sleep(2 + attempt * 3)
    raise RuntimeError('fetch failed ' + title)


def _template_end(text, i):
    depth, j = 0, i
    while j < len(text):
        if text.startswith('{{', j):
            depth += 1; j += 2; continue
        if text.startswith('}}', j):
            depth -= 1; j += 2
            if depth == 0:
                return j
            continue
        j += 1
    return len(text)


def _split(body):
    parts, depth, cur, k = [], 0, '', 0
    while k < len(body):
        two = body[k:k + 2]
        if two in ('{{', '[['):
            depth += 1; cur += two; k += 2; continue
        if two in ('}}', ']]'):
            depth -= 1; cur += two; k += 2; continue
        if body[k] == '|' and depth == 0:
            parts.append(cur); cur = ''; k += 1; continue
        cur += body[k]; k += 1
    parts.append(cur)
    return parts


def _named(parts):
    out = {}
    for p in parts:
        m = re.match(r'\s*([A-Za-z0-9_ ]+?)\s*=(.*)$', p, re.S)
        if m:
            out[m.group(1).strip()] = m.group(2).strip()
    return out


def _number(s):
    m = re.search(r'\d+', s or '')
    return int(m.group()) if m else None


def _clean(s):
    s = re.sub(r'\{\{color2\|[^|}]*\|(?:[^|}]*\|)?([^|}]*)\}\}', r'\1', s)
    s = re.sub(r'\[\[(?:[^|\]]*\|)?([^\]]*)\]\]', r'\1', s)
    s = re.sub(r'\{\{[^{}]*\}\}', '', s)
    return re.sub(r"'''?|<[^>]+>", '', s).strip()


TOKEN = re.compile(r'^(={2,4})\s*(.+?)\s*\1\s*$|\{\{\s*(Trainerentry|Party(?:/[23])?|[Tt]rainerheader|[Tt]rainerfooter|[Tt]rainerdiv|[Cc]atch/div)\s*[|\n}]'
                   r'|display=\{\{HM\|0(\d)\|([^}|]+)\}\}', re.M)


def battles(part, text, places=False):
    """Battles in page order: part, section, subsection, kind, class, name, team [(dex, level)], player_choice, location and
    requires (the divider of its trainer table: "Requires Surf", "After becoming Duke/Duchess..."). Also the places where an
    HM is obtained (kind 'hm'), so a requirement can be placed in the story. With places, also every section of the page (kind
    'place'), whether it has battles or not: the moment a location is visited."""
    out, section, sub, pos, requires = [], '', '', 0, ''
    while True:
        m = TOKEN.search(text, pos)
        if not m:
            return out
        if m.group(4):
            out.append(dict(part=part, section=section, sub=sub, kind='hm', cls='', name=m.group(5).strip(), team=[], choice=False, location=section, requires=''))
            pos = m.end()
            continue
        if m.group(3) and m.group(3).lower() in ('trainerheader', 'trainerfooter', 'trainerdiv', 'catch/div'):
            end = _template_end(text, m.start())
            args = _split(text[m.start() + 2:end - 2])
            # A divider with a caption sets the condition of the entries below it (plain dividers only separate entries);
            # the table's header or footer clears it.
            if m.group(3).lower() in ('trainerheader', 'trainerfooter'):
                requires = ''
            elif len(args) > 2 and _clean(args[2]):
                requires = _clean(args[2])
            pos = end
            continue
        if m.group(1):
            name = _clean(m.group(2))
            # The section (==) names the place; a subsection (===) can name a building inside it (Battle Chateau), whose
            # own subsections (====) do not replace it.
            if len(m.group(1)) == 2:
                section, sub = name, ''
            elif len(m.group(1)) == 3:
                sub = name
            requires = ''
            if places:
                out.append(dict(part=part, section=section, sub=sub, kind='place', cls='', name=name, team=[], choice=False, location=section, requires=''))
            pos = m.end()
            continue
        start = m.start()
        end = _template_end(text, start)
        body = text[start + 2:end - 2]
        parts = _split(body)
        if m.group(3) == 'Trainerentry':
            pos_args = [p for p in parts[1:] if not re.match(r'\s*[A-Za-z0-9_]+\s*=', p)]
            # sprite | class | name | money | count | then per Pokémon: dex | species | gender | level | item
            cls, nm, count = _clean(pos_args[1]), _clean(pos_args[2]), int(re.sub(r'\D', '', pos_args[4]) or 0)
            team, k = [], 5
            for _ in range(count):
                dex = _number(pos_args[k]) if k < len(pos_args) else None
                lv = _number(pos_args[k + 3]) if k + 3 < len(pos_args) else None
                if dex and lv:
                    team.append((dex, lv))
                k += 5
            out.append(dict(part=part, section=section, sub=sub, kind='entry', cls=cls, name=nm, team=team, choice=False, location=section, requires=requires))
            pos = end
        else:
            # Party: one trainer; Party/2 and Party/3: several trainers of one battle (pokemon, pokemon2...), each its own team.
            p = _named(parts[1:])
            j = end
            location = _clean(p.get('locationname', '') or p.get('location', '')) or section
            for suffix in ('', '2', '3'):
                if 'pokemon' + suffix not in p:
                    continue
                n = _number(p['pokemon' + suffix]) or 0
                team = []
                for _ in range(n):
                    k = text.find('{{Pokémon', j)
                    if k < 0:
                        break
                    e = _template_end(text, k)
                    q = _named(_split(text[k + 2:e - 2])[1:])
                    team.append((_number(q.get('ndex', '')) or 0, _number(q.get('level', '')) or 0))
                    j = e
                out.append(dict(part=part, section=section, sub=sub, kind='party', cls=_clean(p.get('class' + suffix, '')), name=_clean(p.get('name' + suffix, '')),
                                team=team, choice='PlayerChoice' in p.get('caption', ''), location=location, requires=''))
            pos = j


def walkthrough(title='Walkthrough:Pokémon X and Y', parts=range(1, 18), places=False):
    out = []
    for n in parts:
        out.extend(battles(n, wikitext(f'{title}/Part {n}'), places))
    return out
