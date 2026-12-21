"""Таблица 2 записки (раздел 5.4): 16 атак на работающий стенд. Печатает фактический ответ системы на каждую."""
import os, sys, json, socket, subprocess
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import config as CFG
import requests, urllib3; urllib3.disable_warnings()
from qa import psql, restart_api
import client as K
B = CFG.BASE; out = []
def row(n, what, ans): out.append((n, what, ans)); print(f'{n:>2}. {what}\n    → {ans}')
def body(r): 
    try: j = r.json(); return f"{j.get('code')} «{j.get('message')}»"
    except Exception: return r.text[:60]
restart_api()
g = K.C()
r = requests.post(B+'/api/auth/login', json={'login': 'a', 'password': 'b'}, verify=False)
row(1, 'POST без CSRF-токена', f'{r.status_code} {body(r)}')
r = g.post('/api/auth/login', {'login': 'admin', 'password': 'x', 'role': 'Admin'})
row(2, 'Лишнее поле "role":"Admin" в запросе входа', f'{r.status_code} {body(r)}')
r = g.post('/api/auth/login', {'login': "admin' OR '1'='1", 'password': 'x'})
row(3, "SQL-инъекция admin' OR '1'='1 в логине", f'{r.status_code} {body(r)}')
lg, pw = K.register('qa_attack_user', '+7 916 555-00-01')
st = [g.post('/api/auth/login', {'login': lg, 'password': 'wrong-password-1'}) for _ in range(4)]
row(4, 'Подбор пароля: 4 неверные попытки подряд', ', '.join(f'{x.status_code} {x.json().get("code")}' for x in st))
restart_api(); g = K.C()
a = g.post('/api/auth/login', {'login': lg, 'password': 'wrong-password-1'}); b = g.post('/api/auth/login', {'login': 'qa_no_such_user', 'password': 'wrong-password-1'})
row(5, 'Несуществующий логин против существующего с неверным паролем', f'{b.status_code} / {a.status_code}; тексты совпадают: {a.json() == b.json()}')
r = g.post('/api/auth/login', {'login': 'a' * 100_000, 'password': 'x'})
row(6, 'Тело запроса 100 КБ', f'{r.status_code}')
r = requests.get(B+'/api/admin/accounts', verify=False)
row(7, 'Административный метод без входа', f'{r.status_code} {body(r)}')
r = requests.get(B+'/api/me', cookies={'__Host-sid': 'A'*43}, verify=False)
row(8, 'Поддельная cookie сессии', f'{r.status_code} {body(r)}')
r = requests.get(B+'/api/vehicles', headers={'Host': 'evil.com'}, verify=False)
row(9, 'Чужой заголовок Host: evil.com', f'{r.status_code}')
r = requests.get(B+'/api/nope', verify=False)
row(10, 'Неизвестный адрес /api/nope', f'{r.status_code} {body(r)}, Content-Type {r.headers.get("content-type")}')
try: r = requests.get(B.replace('https', 'http')+'/api/vehicles', timeout=5); ans = f'{r.status_code} — ответ без данных' 
except Exception as e: ans = 'соединение не установлено: ' + type(e).__name__
row(11, 'Обращение по HTTP без TLS', ans)
ip = subprocess.run("hostname -I", shell=True, capture_output=True, text=True).stdout.split()[0]
s = socket.socket(); s.settimeout(3)
try: s.connect((ip, 7080)); ans = f'ПОРТ ОТКРЫТ на {ip}'
except Exception as e: ans = f'{ip}:7080 — {type(e).__name__}: сервер слушает только localhost'
finally: s.close()
row(12, 'Обращение к API с внешнего сетевого интерфейса', ans)
sup = open(CFG.REPO+'/infra/secrets/pg_superuser.txt').read().strip()
r = subprocess.run(['psql', f'host={CFG.PG_HOST} user=postgres dbname=scooter', '-Atc', 'select 1'], capture_output=True, text=True, env={**os.environ, 'PGPASSWORD': sup})
row(13, 'Подключение к PostgreSQL суперпользователем по сети', (r.stderr.strip().split('\n')[-1] or r.stdout)[:110])
app = open(CFG.REPO+'/infra/secrets/pg_app.txt').read().strip()
r = subprocess.run(['docker', 'run', '--rm', '-e', 'PGPASSWORD='+app, 'postgres:17-alpine', 'psql', f'host={CFG.PG_HOST} user=scooter_app dbname=scooter', '-Atc', 'select 1'], capture_output=True, text=True)
row(14, 'Подключение рабочей ролью с чужого IP-адреса (другой контейнер)', (r.stderr.strip().split('\n')[-1] or r.stdout)[:110])
row(15, 'Рабочая роль выполняет DROP TABLE audit_log', psql('drop table audit_log')[:80])
res = [psql(q) for q in [
    'update customers set "Balance" = -1',
    "update accounts set \"Role\" = 'Root' where \"CustomerId\" is not null",
    'update stations set "Occupied" = 999']]
row(16, 'Отрицательный баланс, роль «Root», занятость 999 мест в обход приложения', ' | '.join(x.split('violates check constraint')[-1].strip().split('\n')[0] if 'check' in x else x[:60] for x in res))
json.dump(out, open(CFG.OUT+'/attacks_5_4.json', 'w'), ensure_ascii=False, indent=1)
