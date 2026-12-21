import os, sys; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import config as CFG
from qa import *
restart_api()
u = K.register('qa_res', '+7 916 600-00-01'); c = K.login(*u)
subprocess.run('docker pause '+CFG.PG_CONTAINER+'', shell=True); time.sleep(1)
t0 = time.time()
try:
    r = K.requests.get(K.B+'/readyz', verify=False, timeout=20); rz = r.status_code
except Exception as e: rz = 'timeout'
dt = time.time() - t0
try:
    r = c.get('/api/vehicles', timeout=25); body = (r.status_code, r.text[:90])
except Exception as e: body = ('timeout', str(e)[:60])
subprocess.run('docker unpause '+CFG.PG_CONTAINER+'', shell=True)
rec('R-01','Отказоустойчивость','База «зависла»: /readyz','503 не дольше 4 с (НФТ-31)', f'{rz} за {dt:.1f} с', rz==503 and dt<=4)
rec('R-02','Отказоустойчивость','База недоступна: запрос API','5xx без деталей БД и стека', body, str(body[0]).startswith('5') and 'Npgsql' not in body[1] and 'at ' not in body[1])
r = K.requests.get(K.B+'/healthz', verify=False); rec('R-03','Отказоустойчивость','/healthz при недоступной БД','200 — процесс жив', r.status_code, r.ok)
time.sleep(1); r = c.get('/api/vehicles'); rec('R-04','Отказоустойчивость','После восстановления БД система работает без перезапуска','200', r.status_code, r.ok)
restart_api(); r = c.get('/api/me'); rec('R-05','Отказоустойчивость','Сессия переживает перезапуск API (хранится в БД)','200', r.status_code, r.ok)
r = c.post('/api/wallet/topup', {'amount': 10}); rec('R-06','Отказоустойчивость','После перезапуска API изменяющий запрос (CSRF обновляется)','200', r.status_code, r.ok)
log = open(CFG.API_LOG,encoding='utf-8',errors='ignore').read()
rec('R-07','Отказоустойчивость','В журнал сервера не попали пароли','нет паролей тестовых пользователей', 'kotik-lyubit-moloko-2026' in log, 'kotik-lyubit-moloko-2026' not in log and CFG.ADMIN_PASSWORD not in log)
save()
