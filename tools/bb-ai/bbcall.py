"""Call a BB Studio AI-bridge tool directly: python bbcall.py <tool> <json-args-file>"""
import json, os, sys, urllib.request, urllib.error
INFO = os.path.join(os.environ['APPDATA'], 'MGL', 'BbStudio', 'ai-bridge.json')
info = json.loads(open(INFO, encoding='utf-8-sig').read())
args = json.loads(open(sys.argv[2], encoding='utf-8').read())
body = json.dumps({'name': sys.argv[1], 'args': args}, ensure_ascii=False).encode('utf-8')
req = urllib.request.Request('http://127.0.0.1:%d/tool' % int(info['port']), data=body, method='POST',
                             headers={'Authorization': 'Bearer ' + info['token'], 'Content-Type': 'application/json; charset=utf-8'})
try:
    with urllib.request.urlopen(req, timeout=3600) as r:
        t = r.read().decode('utf-8', 'replace')
except urllib.error.HTTPError as e:
    t = e.read().decode('utf-8', 'replace')
out = sys.argv[3] if len(sys.argv) > 3 else None
if out:
    open(out, 'w', encoding='utf-8').write(t)
sys.stdout.reconfigure(encoding='utf-8')
print(t[:6000])
