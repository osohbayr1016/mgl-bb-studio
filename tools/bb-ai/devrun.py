import json, os, sys, subprocess
S = os.path.dirname(os.path.abspath(__file__))
json.dump({'dll': r'C:\Users\dalai\Desktop\bb-plugin\src\MglBbStudio\bin\x64\Release R27\MglBbStudio.dll', 'args': sys.argv[1]}, open(os.path.join(S, 'dev.json'), 'w', encoding='utf-8'), ensure_ascii=False)
subprocess.run([sys.executable, os.path.join(S, 'bbcall.py'), 'bb_dev_run', os.path.join(S, 'dev.json'), os.path.join(S, 'dev_out.json')], stdout=subprocess.DEVNULL)
d = json.load(open(os.path.join(S, 'dev_out.json'), encoding='utf-8'))
sys.stdout.reconfigure(encoding='utf-8')
print(d.get('error') or '', end='')
for l in (d.get('result') or '').split('\n'): print(l[:300])
