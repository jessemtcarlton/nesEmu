# snes-state-layouts-pack.py <commits.txt> <layouts dir> <out.gz> <out.md>: packs the layouts of scripts/snes-state-layouts.sh in
# StateFormat's resource format ("T <type>" then "declaring|name|kind" lines; then "B <commit> <type indices>", newest first, one
# per distinct layout, named by the newest commit that has it), and writes which commits each B line covers. Prints the B commits.
import gzip, os, sys
commits = [c.strip() for c in open(sys.argv[1]) if c.strip()]
types, index, builds = [], {}, []
for c in commits:
    name, cur, ids = None, [], []
    def flush():
        if name is None: return
        key = (name, tuple(cur))
        if key not in index: index[key] = len(types); types.append(key)
        ids.append(index[key])
    for line in open(os.path.join(sys.argv[2], c + '.txt'), encoding='utf-8'):
        line = line.rstrip('\r\n')
        if line.startswith('T '): flush(); name, cur = line[2:], []
        elif line: cur.append(line)
    flush()
    builds.append((c, tuple(sorted(ids))))
groups = {}  # layout -> commits, oldest first
for c, ids in builds: groups.setdefault(ids, []).append(c)
order = []   # newest first, by each layout's newest commit
for c, ids in reversed(builds):
    if groups[ids][-1] == c: order.append((c, ids))
lines = []
for n, fs in types: lines.append('T ' + n); lines.extend(fs)
for c, ids in order: lines.append('B %s %s' % (c, ','.join(map(str, ids))))
with gzip.GzipFile(sys.argv[3], 'wb', mtime=0) as g: g.write(('\n'.join(lines) + '\n').encode('utf-8'))
md = ['# Super NES save-state layouts of earlier builds', '',
      '`state-layouts.txt.gz` holds the field layouts of the main builds that wrote version 1 (raw) Super NES states, made by',
      '`scripts/snes-state-layouts.sh`: %d commits from d6013bf to e96937b that changed src/SnesCore or src/NesCore, %d distinct' % (len(builds), len(order)),
      'layouts. Each B line is named by the newest commit with its layout and covers these commits (oldest first). A state of each',
      'B line\'s build is a statecompat fixture (`tools/NesTest/fixtures/States/snes/v1/<commit>.ss`).', '',
      '| B line | Commits it covers |', '|---|---|']
for c, ids in order: md.append('| %s | %s |' % (c, ' '.join(groups[ids])))
open(sys.argv[4], 'w', encoding='utf-8', newline='\n').write('\n'.join(md) + '\n')
for c, _ in order: print(c, len(groups[_]))
