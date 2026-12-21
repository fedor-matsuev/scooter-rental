import os, sys; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import config as CFG
from qa import *
# ---------- капча: целевая атака вживую (решатель обучен на порте рендера из открытых исходников)
ok = 0; n = 0
for batch in range(3):                                   # пачки по 9: лимит кодов на адрес — 10 в час (QA-13)
    restart_api(); g = K.C()
    for i in range(9):
        c = g.get('/api/captcha').json(); text, _conf = K.solve_png(c['image'])
        # у каждого запроса свой логин: иначе срабатывает лимит повторной отправки кода (429), и тест мерил бы его, а не капчу
        r = g.post('/api/auth/password/forgot', {'loginOrPhone': f'qa_nobody_cap_{batch}_{i}', 'captchaId': c['id'], 'captchaText': text})
        assert r.status_code in (200, 400), (r.status_code, r.text)      # 429 = тест сломан, а не капча
        ok += r.status_code == 200; n += 1
rec('S-28','Безопасность','Целевая атака на капчу: решатель, обученный на исходниках, против живого сервера',
    'решено < 50% (капча останавливает целевого бота)', f'решено {ok}/{n}', ok < n/2)
# ---------- лимит кодов на один адрес (QA-13)
restart_api(); g = K.C(); st = []
for i in range(20):                                     # промах решателя даёт 400 и лимит не расходует
    r = g.post('/api/auth/password/forgot', {'loginOrPhone': f'qa_flood_{i}', **g.captcha()}); st.append(r.status_code)
    if r.status_code == 429: break
rec('S-32','Безопасность','Запросы кодов на выдуманные логины с одного адреса','ровно 10 приняты, дальше 429', st, st[-1]==429 and st.count(200)==10)
# ---------- бот с решателем всё равно упирается в лимит регистраций с одного адреса
restart_api(); codes = []
for i in range(7):
    b = K.C(); r = b.post('/api/auth/register', {'fullName':'Бот Ботов','login':f'qa_bot_{i}','phone':f'+7916700000{i}','password':'bot-parol-dlinnyi-2026', **b.captcha()})
    codes.append(r.status_code)
rec('S-29','Безопасность','Бот с решателем капчи: 7 регистраций с одного адреса за час','первые 5 — 200, дальше 429', codes, codes[:5]==[200]*5 and codes[5:]==[429,429])
n_pending = psql("select count(*) from accounts where \"Login\" like 'qa_bot_%' and \"Status\"='PendingPhone'")
n_active = psql("select count(*) from accounts where \"Login\" like 'qa_bot_%' and \"Status\"='Active'")
rec('S-30','Безопасность','Аккаунты бота без кода из SMS не активны и не могут войти','5 PendingPhone, 0 Active, вход 401',
    (n_pending, n_active, K.C().post('/api/auth/login', {'login':'qa_bot_0','password':'bot-parol-dlinnyi-2026'}).status_code),
    n_pending=='5' and n_active=='0')
# ---------- профиль: смена ФИО и удаление аккаунта (152-ФЗ, ст. 21)
restart_api()
lg, pw = K.register('qa_delete_me', '+7 916 900-00-01', name='Удаляемый Тест')
c = K.login(lg, pw)
deleted_id = psql("select \"Id\" from accounts where \"Login\"='qa_delete_me'")
r = c.post('/api/me/name', {'fullName': '  Петров Пётр Петрович '})
rec('F-28','Функциональные','Смена ФИО в профиле, пробелы по краям обрезаются','200, «Петров Пётр Петрович»', (r.status_code, c.get('/api/me').json().get('fullName')),
    r.ok and c.get('/api/me').json().get('fullName')=='Петров Пётр Петрович')
r = c.post('/api/me/name', {'fullName': 'Я'}); rec('B-47','Граничные значения','ФИО из одного символа','422', r.status_code, r.status_code==422)
r = c.post('/api/me/delete', {'password': 'ne-tot-parol-123'})
rec('F-29','Функциональные','Удаление аккаунта с неверным паролем','отказ 401, аккаунт жив', (r.status_code, c.get('/api/me').status_code), r.status_code==401 and c.get('/api/me').ok)
# активная поездка блокирует удаление
st = c.get('/api/stations').json(); veh = next(v for v in c.get('/api/vehicles').json() if v['status']=='Available' and v['kind']=='Велосипед' or v.get('status')=='Available')
c.post('/api/wallet/topup', {'amount': 300}); r0 = c.post('/api/rentals', {'vehicleId': veh['id']})
r = c.post('/api/me/delete', {'password': pw})
rec('F-30','Функциональные','Удаление во время поездки','409 «завершите поездку»', (r0.status_code, r.status_code, r.text[:70]), r0.ok and r.status_code==409)
c.post('/api/rentals/finish', {'stationId': veh['stationId'], 'distanceKm': 0.5})
r = c.post('/api/me/delete', {'password': pw})
rec('F-31','Функциональные','Удаление аккаунта с верным паролем','200, сессия закрыта', (r.status_code, c.get('/api/me').status_code), r.ok and c.get('/api/me').status_code==401)
r = K.C().post('/api/auth/login', {'login': lg, 'password': pw})
rec('F-32','Функциональные','Вход в удалённый аккаунт','401', r.status_code, r.status_code==401)
row = psql("select \"FullName\"||'|'||\"Login\"||'|'||\"Phone\"||'|'||\"PasswordHash\"||'|'||\"Status\" from accounts where \"Login\" like 'deleted_%' limit 1")
cust = psql("select c.\"FullName\"||'|'||c.\"Phone\" from customers c join accounts a on a.\"CustomerId\"=c.\"Id\" where a.\"Status\"='Deleted' limit 1")
hist = psql("select count(*) from rentals r join accounts a on a.\"CustomerId\"=r.\"CustomerId\" where a.\"Status\"='Deleted'")
leak = psql("select count(*) from accounts where \"Login\"='qa_delete_me' or \"Phone\"='+79169000001' or \"FullName\" like '%Петров Пётр%'")
rec('F-33','Функциональные','В базе ФИО, логин, телефон и хеш пароля стёрты; поездки остались обезличенными (152-ФЗ)',
    'нет исходных данных; хеш «!»; поездки сохранены', (row, cust, hist, leak), leak=='0' and row.split('|')[3]=='!' and row.endswith('Deleted') and cust=='Удалённый пользователь|' and hist=='1')
time.sleep(61)                                          # пауза между SMS на один номер — 60 с (лимит OTP, это правильно)
lg2, pw2 = K.register('qa_delete_me', '+7 916 900-00-01', name='Новый Владелец')
rec('F-34','Функциональные','Освободившиеся логин и номер можно зарегистрировать заново','200', 'ok', K.login(lg2, pw2).get('/api/me').ok)
a = admin(); au = a.get('/api/admin/audit?count=300').json()
ev = [e for e in au if e['action']=='account-deleted' and e['accountId']==deleted_id]
d = (ev[0].get('details') or '') if ev else ''
rec('F-35','Функциональные','Удаление попало в журнал аудита с маской адреса','account-deleted, ip=… с маской сети', ev[:1], len(ev)==1 and d.startswith('ip=') and ('/24' in d or '/48' in d))
r = a.post('/api/me/delete', {'password': CFG.ADMIN_PASSWORD})
rec('S-31','Безопасность','Администратор не может удалить свой аккаунт','отказ 4xx, админ работает', (r.status_code, a.get('/api/me').status_code), 400 <= r.status_code < 500 and a.get('/api/me').ok)
save()
