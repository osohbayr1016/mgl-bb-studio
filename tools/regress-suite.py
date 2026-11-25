"""Run tools/regress.py over a list of models (the regression baseline set) and print one line per model.

usage: python tools/regress-suite.py --new <new MglBbStudio.dll> [--suite tools/regress-suite.json] [--out <dir>] [--beside]

The suite file is a JSON list of {"name": ..., "model": <rvt>, "marks": "Б-2,ДН-1-9" | "auto:1"}.
Models are only copied, never opened in place.  Exit code 0 = every model without error-level differences.
"""
import argparse, json, os, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--new', required=True)
    ap.add_argument('--old')
    ap.add_argument('--suite', default=os.path.join(HERE, 'regress-suite.json'))
    ap.add_argument('--out')
    ap.add_argument('--beside', action='store_true')
    a = ap.parse_args()
    out = os.path.abspath(a.out) if a.out else tempfile.mkdtemp(prefix='bb-regress-suite-')
    os.makedirs(out, exist_ok=True)
    worst = 0
    lines = []
    for item in json.load(open(a.suite, encoding='utf-8-sig')):
        if not os.path.exists(item['model']):
            lines.append('%-22s MISSING %s' % (item['name'], item['model']))
            worst = max(worst, 2)
            continue
        run = os.path.join(out, item['name'])
        cmd = [sys.executable, os.path.join(HERE, 'regress.py'), '--model', item['model'], '--marks', item.get('marks', 'auto:1'), '--new', a.new, '--run', run]
        if a.old:
            cmd += ['--old', a.old]
        if a.beside:
            cmd.append('--beside')
        env = dict(os.environ, PYTHONIOENCODING='utf-8')
        r = subprocess.run(cmd, capture_output=True, env=env)
        text = (r.stdout or b'').decode('utf-8', 'replace') + (r.stderr or b'').decode('utf-8', 'replace')
        open(os.path.join(out, item['name'] + '.log'), 'w', encoding='utf-8').write(text)
        result = [l for l in text.splitlines() if l.startswith('RESULT') or l.startswith('HARNESS FAILED')]
        marks = [l for l in text.splitlines() if '] marks ' in l]
        lines.append('%-22s exit %d  %s  %s' % (item['name'], r.returncode, marks[0].split('] marks ')[1] if marks else item.get('marks', ''), result[-1] if result else 'no result'))
        print(lines[-1], flush=True)
        worst = max(worst, r.returncode)
    open(os.path.join(out, 'suite.txt'), 'w', encoding='utf-8').write('\n'.join(lines) + '\n')
    print('suite', 'OK' if worst == 0 else 'FAILED', out)
    return worst


if __name__ == '__main__':
    sys.exit(main())
