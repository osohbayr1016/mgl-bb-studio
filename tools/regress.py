"""Regression check of working-drawing generation: old DLL vs new DLL on the same model copy.

usage:
  python tools/regress.py --model <file.rvt> --marks "Б-1,ДН-1" --new <new MglBbStudio.dll>
                          [--old <old dll>] [--year 2027] [--run <dir>] [--std <standard.json>] [--beside] [--keep]

Phase A: a fresh copy of the model is opened detached in a private harness Revit, the drawings of the marks are
generated with the OLD dll (default: the installed version), and a snapshot of the model rebar plus those marks'
sheets is saved.  Phase B: another fresh copy, the NEW dll generates the same marks, and the snapshot is compared.
Exit code 0 = no error-level difference, 1 = differences, 2 = the harness failed.

Never touches the user's Revit or the source model: it works on copies in --run and kills only the Revit it started.
"""
import argparse, os, re, shutil, subprocess, sys, tempfile, time

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS = os.path.join(HERE, 'revit-harness')


def ps(script, *args, timeout=900):
    cmd = ['powershell', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', os.path.join(HARNESS, script)] + list(args)
    r = subprocess.run(cmd, capture_output=True, timeout=timeout)
    return (r.stdout or b'').decode('utf-8', 'replace') + (r.stderr or b'').decode('utf-8', 'replace')


def gate(run, ident, dll, args, timeout=1500):
    """Run one gate op; the result is read from the UTF-8 result file (the console code page loses Cyrillic)."""
    ps('gate.ps1', '-Run', run, '-Id', ident, '-Dll', dll, '-GateArgs', args, '-TimeoutSec', str(timeout), timeout=timeout + 60)
    res = os.path.join(run, 'out', ident + '.result.txt')
    if not os.path.exists(res):
        raise RuntimeError('gate %s timed out' % ident)
    return open(res, encoding='utf-8-sig').read()


def stop(run):
    pids = os.path.join(run, 'pids.txt')
    if not os.path.exists(pids):
        return
    for pid in open(pids).read().split():
        subprocess.run(['taskkill', '/PID', pid, '/F'], capture_output=True)
    time.sleep(3)


def installed_dll(year):
    man = os.path.join(os.environ['APPDATA'], 'Autodesk', 'Revit', 'Addins', str(year), 'MglBbStudio.addin')
    m = re.search(r'<Assembly>([^<]+MglBbStudio\.dll)</Assembly>', open(man, encoding='utf-8-sig').read())
    if not m:
        raise RuntimeError('installed MglBbStudio.dll not found in ' + man)
    return m.group(1)


def phase(name, a, dll, snap_args):
    run = os.path.join(a.run, name)
    for d in ('model', 'cmd', 'out'):
        os.makedirs(os.path.join(run, d), exist_ok=True)
    model = os.path.join(run, 'model', 'm.rvt')
    shutil.copyfile(a.model, model)
    start = ['-Year', str(a.year), '-Run', run] + (['-Beside'] if a.beside else [])
    out = ps('start.ps1', *start, timeout=600)
    if 'NOT RUN' in out or 'OnStartup' not in out:
        raise RuntimeError('harness did not start: ' + out.strip()[-300:])
    try:
        print('[%s] %s' % (name, gate(run, 'open', a.new, 'opendetach:' + model, 900).strip()))
        if a.marks.startswith('auto'):
            n = a.marks.split(':')[1] if ':' in a.marks else '1'
            found = [l.split('\t')[2] for l in gate(run, 'marks', a.new, 'rebarmarks:n=' + n, 600).splitlines() if l.startswith('MARK')]
            if not found:
                raise RuntimeError('no reinforced marked column or beam in the model')
            a.marks = ','.join(found)
            print('[%s] marks %s' % (name, a.marks))
            snap_args = snap_args.replace('AUTO', a.marks.replace(',', '|'))
        flow = 'flow:marks=' + a.marks + (';std=' + a.std if a.std else '')
        res = gate(run, 'flow', dll, flow, 3000)
        print('[%s] %s' % (name, '\n'.join(l for l in res.splitlines() if 'хуудас' in l or 'sheet ' in l or 'issue ' in l)[:2000]))
        return gate(run, 'snap', a.new, snap_args, 3000)
    finally:
        if not a.keep:
            stop(run)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--model', required=True)
    ap.add_argument('--marks', required=True, help='comma separated member marks, or auto:N = the N most reinforced column and beam marks')
    ap.add_argument('--new', required=True)
    ap.add_argument('--old')
    ap.add_argument('--year', default='2027')
    ap.add_argument('--run')
    ap.add_argument('--std', default=os.path.join(os.environ.get('APPDATA', ''), 'MGL', 'BbStudio', 'standard.json'))
    ap.add_argument('--beside', action='store_true', help="start next to the user's running Revit of the same year")
    ap.add_argument('--keep', action='store_true', help='leave the phase B Revit open')
    a = ap.parse_args()
    a.model, a.new = os.path.abspath(a.model), os.path.abspath(a.new)
    a.old = os.path.abspath(a.old) if a.old else installed_dll(a.year)
    a.run = os.path.abspath(a.run) if a.run else tempfile.mkdtemp(prefix='bb-regress-')
    if a.std and not os.path.exists(a.std):
        a.std = ''
    base = os.path.join(a.run, 'baseline.json')
    by = ';bymarks=' + ('AUTO' if a.marks.startswith('auto') else a.marks.replace(',', '|'))
    print('old', a.old)
    print('new', a.new)
    try:
        print(phase('a', a, a.old, 'snapsave:file=' + base + by).strip())
        res = phase('b', a, a.new, 'snapcmp:file=' + base + ';bymarks=' + a.marks.replace(',', '|'))
    except Exception as ex:
        print('HARNESS FAILED:', ex)
        return 2
    print(res.strip())
    open(os.path.join(a.run, 'regress.txt'), 'w', encoding='utf-8').write(res)
    errors = [l for l in res.splitlines() if l.startswith('DIFF') and '\tАЛДАА\t' in '\t' + l.replace('DIFF', '', 1)]
    print('\nRESULT:', 'OK - no error-level difference' if not errors else '%d error-level differences' % len(errors), '·', a.run)
    return 1 if errors else 0


if __name__ == '__main__':
    sys.exit(main())
