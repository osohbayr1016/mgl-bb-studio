"""Install a worktree build as a new local version for Revit 2024-2027 (developer machine).

usage: python install-local.py <worktree-root> <old-version> <new-version>

Copies MglBbStudio.dll/.pdb from <worktree>/src/MglBbStudio/bin/x64/Release Rxx into
%LOCALAPPDATA%/MGL/BbStudio/<year>/versions/<new>, takes any other file of the old version folder
(MglLiraSections.exe is not in the build output) from there, backs the manifest up and repoints it.
"""
import os, shutil, hashlib, sys

wt, OLD, NEW = sys.argv[1], sys.argv[2], sys.argv[3]
WT = os.path.join(wt, 'src', 'MglBbStudio', 'bin', 'x64')
BS = chr(92).encode()
for y in (2024, 2025, 2026, 2027):
    src = os.path.join(WT, 'Release R' + str(y)[2:])
    base = os.path.join(os.environ['LOCALAPPDATA'], 'MGL', 'BbStudio', str(y), 'versions')
    dst, old = os.path.join(base, NEW), os.path.join(base, OLD)
    man = os.path.join(os.environ['APPDATA'], 'Autodesk', 'Revit', 'Addins', str(y), 'MglBbStudio.addin')
    if not os.path.exists(man):
        print(y, 'no manifest - skipped'); continue
    os.makedirs(dst, exist_ok=True)
    names = os.listdir(old) if os.path.isdir(old) else ['MglBbStudio.dll', 'MglBbStudio.pdb']
    for n in names:
        s = os.path.join(src, n)
        if not os.path.exists(s): s = os.path.join(old, n)      # helper exe: from the previous version
        shutil.copy2(s, os.path.join(dst, n))
    b = open(man, 'rb').read()
    a, nn = b'versions' + BS + OLD.encode() + BS, b'versions' + BS + NEW.encode() + BS
    if nn in b:
        print(y, 'manifest already', NEW)
    else:
        assert a in b, (y, 'manifest does not point at', OLD)
        shutil.copy2(man, man + '.before-' + NEW.split('.')[-1] + '.bak')
        open(man, 'wb').write(b.replace(a, nn))
    h = hashlib.sha256(open(os.path.join(dst, 'MglBbStudio.dll'), 'rb').read()).hexdigest()[:12]
    hs = hashlib.sha256(open(os.path.join(src, 'MglBbStudio.dll'), 'rb').read()).hexdigest()[:12]
    print(y, NEW, sorted(os.listdir(dst)), 'dll', h, 'same as build' if h == hs else 'DIFFERENT')
