# A-block style beam marks for the C block: reads c_beams.tsv (beamdump), writes c_marks.tsv (id \t mark) and a report.
import sys, math, collections, re
sys.stdout.reconfigure(encoding='utf-8')
D = r'C:\Users\dalai\AppData\Local\Temp\bb-amark-2027'
rows = [l.rstrip('\n').split('\t') for l in open(D + r'\c_beams.tsv', encoding='utf-8')]
grids = [(r[1], float(r[2]), float(r[3]), float(r[4]), float(r[5])) for r in rows if r[0] == 'G']

class Bm: pass
beams = []
for r in rows:
    if r[0] != 'B': continue
    if r[7] != 'Concrete' or 'Шат' in r[6]: continue
    b = Bm(); b.id = r[1]; b.old = r[2]; b.level = r[3]; b.lz = float(r[4]); b.type = r[5].replace('mm', '').replace(' ', '')
    b.z = float(r[8]); b.x0, b.y0, b.x1, b.y1 = map(float, r[9:13]); b.line = r[13] == 'L'
    b.L = math.hypot(b.x1 - b.x0, b.y1 - b.y0)
    if b.L < 200: continue
    b.ang = math.degrees(math.atan2(b.y1 - b.y0, b.x1 - b.x0)) % 180
    b.cx = (b.x0 + b.x1) / 2; b.cy = (b.y0 + b.y1) / 2
    m = re.search(r'x(\d+)$', b.type) if 'h' in b.type else re.match(r'(\d+)x', b.type)
    b.w = int(m.group(1)) if m else 0
    b.grid = ''
    beams.append(b)

def ptseg(px, py, ax, ay, bx, by):
    dx, dy = bx - ax, by - ay; l2 = dx * dx + dy * dy
    t = 0 if l2 < 1e-9 else max(0, min(1, ((px - ax) * dx + (py - ay) * dy) / l2))
    return math.hypot(ax + t * dx - px, ay + t * dy - py)

def angdiff(a, b):
    d = abs(a - b) % 180
    return min(d, 180 - d)

# on-grid: parallel (<= 4 deg) to a grid SEGMENT and both ends within 450 mm of that segment (extended 1.5 m)
for b in beams:
    best = 1e9
    for (n, ax, ay, bx, by) in grids:
        if n in ('Y5', 'X5'): continue          # neighbouring block's grids
        ga = math.degrees(math.atan2(by - ay, bx - ax)) % 180
        if angdiff(ga, b.ang) > 4: continue
        gl = math.hypot(bx - ax, by - ay); ux, uy = (bx - ax) / gl, (by - ay) / gl
        ex = 1500
        d = max(ptseg(b.x0, b.y0, ax - ux * ex, ay - uy * ex, bx + ux * ex, by + uy * ex), ptseg(b.x1, b.y1, ax - ux * ex, ay - uy * ex, bx + ux * ex, by + uy * ex))
        if d < 450 and d < best: best = d; b.grid = n

def enddist(a, b):
    return min(math.hypot(p[0] - q[0], p[1] - q[1]) for p in ((a.x0, a.y0), (a.x1, a.y1)) for q in ((b.x0, b.y0), (b.x1, b.y1)))

def collinear(a, b, gap=1500):
    if angdiff(a.ang, b.ang) > 2: return False
    ux, uy = math.cos(math.radians(a.ang)), math.sin(math.radians(a.ang))
    off = lambda x, y: -(x - a.x0) * uy + (y - a.y0) * ux
    if abs(off(b.x0, b.y0)) > 120 or abs(off(b.x1, b.y1)) > 120: return False
    st = lambda x, y: (x - a.x0) * ux + (y - a.y0) * uy
    a0, a1 = sorted((st(a.x0, a.y0), st(a.x1, a.y1))); b0, b1 = sorted((st(b.x0, b.y0), st(b.x1, b.y1)))
    return max(a0, b0) - min(a1, b1) < gap

levels = sorted({(b.lz, b.level) for b in beams})
runs_by_level = {}
for lz, lv in levels:
    bs = [b for b in beams if b.level == lv]
    par = {b.id: b.id for b in bs}
    def find(i):
        while par[i] != i: par[i] = par[par[i]]; i = par[i]
        return i
    def union(a, b): par[find(a.id)] = find(b.id)
    # main = on a grid line, or column-supported in the support test (old ДН mark) with width >= 400
    for b in bs: b.main = bool(b.grid) or ((b.old.startswith('ДН') or b.old.startswith('ДДН')) and b.w >= 400)
    for i, a in enumerate(bs):
        for b in bs[i + 1:]:
            if a.main != b.main: continue
            if a.main and a.grid and a.grid == b.grid: union(a, b); continue
            if collinear(a, b): union(a, b); continue
            # bent continuation: ends touch and the turn is moderate (A block: ДН-1-6, ТДН-3-18)
            if enddist(a, b) < 700 and angdiff(a.ang, b.ang) <= 50 and not (a.grid and b.grid): union(a, b)
    groups = collections.defaultdict(list)
    for b in bs: groups[find(b.id)].append(b)
    runs = []
    for g in groups.values():
        r = Bm(); r.members = g; r.main = g[0].main; r.level = lv; r.lz = lz
        r.grid = collections.Counter(b.grid for b in g if b.grid).most_common(1)[0][0] if any(b.grid for b in g) else ''
        tot = sum(b.L for b in g)
        r.cx = sum(b.cx * b.L for b in g) / tot; r.cy = sum(b.cy * b.L for b in g) / tot; r.L = tot
        hx = sum(b.L * abs(math.cos(math.radians(b.ang))) for b in g); hy = sum(b.L * abs(math.sin(math.radians(b.ang))) for b in g)
        r.horiz = hx >= hy
        r.types = ','.join(sorted({b.type for b in g}))
        r.key = ('M' if r.main else 'A', r.grid or (round(r.cx / 600), round(r.cy / 600)), tuple(sorted((b.type, round(b.cx / 400), round(b.cy / 400)) for b in g)))
        r.loose = ('M' if r.main else 'A', r.grid or (round(r.cx / 600), round(r.cy / 600)), r.types)
        runs.append(r)
    runs_by_level[lv] = runs

def order(runs, main):
    # user 2026-11-17: grids in ASCENDING order — CY0, CY1 … CY5 (y decreases), then CX1 … CX4 (x increases)
    if main:
        return sorted(runs, key=lambda r: (0, -round(r.cy / 300), r.cx) if r.horiz else (1, round(r.cx / 300), -r.cy))
    return sorted(runs, key=lambda r: (0, round(r.cx / 300), -r.cy) if not r.horiz else (1, -round(r.cy / 300), r.cx))

# repeating floors: consecutive floors whose runs match (same line / position and sections)
lvnames = [lv for _, lv in levels]
def same(a, b):
    ka = collections.Counter(r.loose for r in runs_by_level[a]); kb = collections.Counter(r.loose for r in runs_by_level[b])
    common = sum((ka & kb).values()); return common / max(sum(ka.values()), sum(kb.values()))
print('floor similarity:')
for i in range(len(lvnames) - 1): print('  ', lvnames[i], '->', lvnames[i + 1], round(same(lvnames[i], lvnames[i + 1]), 2), len(runs_by_level[lvnames[i]]), len(runs_by_level[lvnames[i + 1]]))
TH = float(sys.argv[1]) if len(sys.argv) > 1 else 0.9
groups = []; cur = [lvnames[0]]
for i in range(1, len(lvnames)):
    if same(cur[0], lvnames[i]) >= TH and same(lvnames[i - 1], lvnames[i]) >= TH: cur.append(lvnames[i])
    else: groups.append(cur); cur = [lvnames[i]]
groups.append(cur)
print('groups:', groups)

marks = {}; report = []
fl = 0; nd = 1; ndt = 1
for g in groups:
    if len(g) == 1:
        fl += 1
        for main, pre in ((True, 'ДН'), (False, 'ТДН')):
            for k, r in enumerate(order([r for r in runs_by_level[g[0]] if r.main == main], main), 1):
                mk = f'{pre}-{fl}-{k}'
                for b in r.members: marks[b.id] = mk
                report.append((mk, g[0], r))
    else:
        base = runs_by_level[g[0]]
        for main, pre in ((True, 'ДДН'), (False, 'ДТДН')):
            for r in order([r for r in base if r.main == main], main):
                mk = f'{pre}-{nd if main else ndt}'
                if main: nd += 1
                else: ndt += 1
                for b in r.members: marks[b.id] = mk
                report.append((mk, '+'.join(g), r))
                for lv in g[1:]:
                    cands = [q for q in runs_by_level[lv] if q.main == main and not getattr(q, 'used', False) and q.types == r.types and (q.grid == r.grid if r.grid else (not q.grid and math.hypot(q.cx - r.cx, q.cy - r.cy) < 900))]
                    if cands:
                        q = min(cands, key=lambda q: math.hypot(q.cx - r.cx, q.cy - r.cy)); q.used = True
                        for b in q.members: marks[b.id] = mk
        # runs of later floors of the group that have no counterpart on the first floor: own marks in the same series
        for lv in g[1:]:
            for main, pre in ((True, 'ДДН'), (False, 'ДТДН')):
                for r in order([r for r in runs_by_level[lv] if r.main == main and not getattr(r, 'used', False)], main):
                    cands = [q for q in report if q[0].startswith(pre + '-') and q[1].endswith('*' + '+'.join(g)) and q[2].main == main and q[2].types == r.types and q[2].grid == r.grid and math.hypot(q[2].cx - r.cx, q[2].cy - r.cy) < 900]
                    if cands: mk = cands[0][0]
                    else:
                        mk = f'{pre}-{nd if main else ndt}'
                        if main: nd += 1
                        else: ndt += 1
                        report.append((mk, lv + '*' + '+'.join(g), r))
                    for b in r.members: marks[b.id] = mk

open(D + r'\c_marks.tsv', 'w', encoding='utf-8').write(''.join(f'{i}\t{m}\n' for i, m in marks.items()))
print('beams', len(beams), 'marked', len(marks), 'distinct', len(set(marks.values())))
cnt = collections.Counter(re.sub(r'-\d+$', '', m) for m in set(marks.values()))
print(sorted(cnt.items(), key=lambda x: x[0]))
with open(D + r'\c_report.txt', 'w', encoding='utf-8') as f:
    for mk, where, r in report:
        f.write(f"{mk}\t{where}\tgrid {r.grid or '—'}\t{'H' if r.horiz else 'V'}\tn{len(r.members)}\tL{r.L:.0f}\tc({r.cx:.0f},{r.cy:.0f})\t{r.types}\n")
