"""Тестовый HTTP-клиент стенда: cookie, CSRF, решатель PNG-капчи (атака по исходникам), коды из журнала SMS."""
import os, sys; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import config as CFG
import re, time, json, subprocess, requests, urllib3
urllib3.disable_warnings()
B = CFG.BASE
import base64, io, pickle, sys, numpy as np
from PIL import Image
sys.path.insert(0, os.path.join(CFG.HERE, 'captcha')); from attack import crops
if not os.path.exists(CFG.OUT+'/clf.pkl'):              # первый запуск: обучаем решатель (около минуты)
    subprocess.run([sys.executable, os.path.join(CFG.HERE, 'captcha', 'attack.py'), '4000'], check=True)
_CLF = pickle.load(open(CFG.OUT+'/clf.pkl', 'rb'))
STATS = {'tries': 0}
def solve_png(data_uri):
    """Атака по исходникам (QA-01, повторно): классификатор, обученный на порте рендера."""
    img = np.array(Image.open(io.BytesIO(base64.b64decode(data_uri.split(',', 1)[1]))).convert('RGB'))
    p = _CLF.predict_proba(np.array(crops(img)))
    return ''.join(_CLF.classes_[p.argmax(1)]), float(p.max(1).min())

class C:
    def __init__(s, ip=None):
        s.h = requests.Session(); s.h.verify = False; s.tok = None
    def csrf(s):
        s.tok = s.h.get(B+'/api/csrf', verify=False).json()['token']; return s.tok
    def get(s, p, **kw): return s.h.get(B+p, verify=False, **kw)
    def post(s, p, body=None, raw=None, headers=None):
        if s.tok is None: s.csrf()
        h = {'X-XSRF-TOKEN': s.tok, 'Content-Type': 'application/json'}
        if headers: h.update(headers)
        r = s.h.post(B+p, data=raw if raw is not None else json.dumps(body or {}), headers=h, verify=False)
        if r.status_code == 400 and 'csrf' in r.text: s.csrf(); h['X-XSRF-TOKEN'] = s.tok; r = s.h.post(B+p, data=raw if raw is not None else json.dumps(body or {}), headers=h, verify=False)
        return r
    def captcha(s):
        for _ in range(6):                               # берём картинку, в которой решатель уверен
            c = s.get('/api/captcha').json(); text, conf = solve_png(c['image'])
            if conf >= 0.95: break
        return {'captchaId': c['id'], 'captchaText': text}
def last_code(phone_tail, purpose=''):
    time.sleep(0.3)
    lines = [l for l in open(CFG.API_LOG, encoding='utf-8', errors='ignore') if 'SMS →' in l and phone_tail in l and purpose in l]
    m = re.search(r'\b(\d{6})\b', lines[-1]) if lines else None
    return m.group(1) if m else None
def register(login, phone, password='kotik-lyubit-moloko-2026', name='Тестовый Клиент'):
    c = C()
    for _ in range(5):                                   # решатель ошибается в ~7% случаев — берём новую капчу
        STATS['tries'] += 1
        r = c.post('/api/auth/register', {'fullName': name, 'login': login, 'phone': phone, 'password': password, **c.captcha()})
        if not (r.status_code == 400 and 'captcha' in r.text.lower()): break
    assert r.ok, (r.status_code, r.text)
    code = last_code(phone[-2:], 'подтверждения')
    r = c.post('/api/auth/register/confirm', {'challengeId': r.json()['challengeId'], 'code': code}); assert r.ok, r.text
    return login, password
def login(lg, pw):
    c = C(); r = c.post('/api/auth/login', {'login': lg, 'password': pw}); assert r.ok, r.text
    c.csrf(); return c
