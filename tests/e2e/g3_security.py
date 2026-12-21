from qa import *
restart_api()
lg, pw = K.register('qa_sec', '+7 916 300-00-03'); c = K.login(lg, pw)
H = K.requests
r = c.get('/api/admin/audit'); rec('S-01','Безопасность','Клиент вызывает метод администратора','403', r.status_code, r.status_code==403)
r = c.post('/api/admin/stations', {'name':'Hack','capacity':5}); rec('S-02','Безопасность','Клиент создаёт станцию','403', r.status_code, r.status_code==403)
a = admin(); r = a.post('/api/wallet/topup', {'amount':100}); rec('S-03','Безопасность','Администратор пополняет «свой» кошелёк','403 — у администратора нет кошелька', (r.status_code, r.text[:60]), r.status_code==403)
r = c.post('/api/auth/register', {'fullName':'X Y','login':'qa_mass','phone':'+79163000099','password':'dlinnyi-parol-1234','role':'Admin', **c.captcha()})
rec('S-04','Безопасность','Регистрация с лишним полем role (mass assignment)','400', r.status_code, r.status_code==400)
# сессии
sid = c.h.cookies.get('__Host-sid'); c.post('/api/auth/logout')
s2 = H.Session(); s2.cookies.set('__Host-sid', sid, domain='localhost')
r = s2.get(K.B+'/api/me', verify=False); rec('S-05','Безопасность','Повтор cookie после выхода','401', r.status_code, r.status_code==401)
c1 = K.login(lg, pw); c2 = K.login(lg, pw)
c1.post('/api/me/password', {'oldPassword': pw, 'newPassword': 'novyi-parol-dlya-sec-1'})
rec('S-06','Безопасность','Смена пароля завершает другие сеансы, текущий остаётся','другой 401, текущий 200', (c2.get('/api/me').status_code, c1.get('/api/me').status_code), c2.get('/api/me').status_code==401 and c1.get('/api/me').ok)
pw='novyi-parol-dlya-sec-1'
before = c1.h.cookies.get('__Host-sid'); c3 = K.login(lg, pw)
rec('S-07','Безопасность','Новый вход выдаёт новый токен (нет фиксации сессии)','токены различаются', before != c3.h.cookies.get('__Host-sid'), before != c3.h.cookies.get('__Host-sid'))
ck = [x for x in c3.h.cookies if x.name=='__Host-sid'][0]
raw = H.post(K.B+'/api/auth/login', json={'login':lg,'password':pw}, headers={'X-XSRF-TOKEN': c3.csrf()}, cookies=c3.h.cookies, verify=False).headers.get('Set-Cookie','')
rec('S-08','Безопасность','Флаги cookie сессии','secure; samesite=strict; httponly; path=/', raw[:140], all(x in raw.lower() for x in ['secure','samesite=strict','httponly','path=/']))
# CSRF: токен чужого пользователя
other = K.C(); tok = other.csrf()
r = H.post(K.B+'/api/wallet/topup', json={'amount':10}, headers={'X-XSRF-TOKEN': tok}, cookies=c3.h.cookies, verify=False)
rec('S-09','Безопасность','CSRF-токен, выданный другому клиенту','400 csrf', (r.status_code, r.text[:50]), r.status_code==400 and 'csrf' in r.text)
# OTP
restart_api()
g = K.C(); r = g.post('/api/auth/register', {'fullName':'Otp Test','login':'qa_otp','phone':'+79163000004','password':'dlinnyi-parol-1234', **g.captcha()}); ch = r.json()['challengeId']
codes = [g.post('/api/auth/register/confirm', {'challengeId': ch, 'code': '%06d' % i}).status_code for i in range(3)]
real = K.last_code('04','подтверждения'); r = g.post('/api/auth/register/confirm', {'challengeId': ch, 'code': real})
rec('S-10','Безопасность','После 3 неверных SMS-кодов верный код уже не принимается','401', (codes, r.status_code), r.status_code==401)
r = g.post('/api/auth/register', {'fullName':'Otp Test','login':'qa_otp','phone':'+79163000004','password':'dlinnyi-parol-1234', **g.captcha()})
rec('S-11','Безопасность','Повторный запрос SMS раньше 60 секунд','429', r.status_code, r.status_code==429)
# капча одноразовая
cap0 = g.captcha(); cap = {'id': cap0['captchaId']}; ans = cap0['captchaText']
r1 = g.post('/api/auth/password/forgot', {'loginOrPhone':'x1','captchaId':cap['id'],'captchaText':ans}); r2 = g.post('/api/auth/password/forgot', {'loginOrPhone':'x2','captchaId':cap['id'],'captchaText':ans})
rec('S-12','Безопасность','Повторное использование решённой капчи','второй раз 400', (r1.status_code, r2.status_code), r1.ok and r2.status_code==400)
# перечисление пользователей: одинаковые ответы
r1 = g.post('/api/auth/password/forgot', {'loginOrPhone':'qa_sec', **g.captcha()}); r2 = g.post('/api/auth/password/forgot', {'loginOrPhone':'qa_nobody_zz', **g.captcha()})
rec('S-13','Безопасность','Восстановление: ответ одинаков для существующего и несуществующего','одинаковая структура', (r1.status_code, list(r1.json()), r2.status_code, list(r2.json())), r1.status_code==r2.status_code and list(r1.json())==list(r2.json()))
restart_api()
def t(login):
    x=K.C(); x.csrf(); s=time.perf_counter(); r=x.post('/api/auth/login', {'login':login,'password':'wrong-password-123'}); return time.perf_counter()-s, r.status_code
ex=[t('qa_sec')[0] for _ in range(1)]+[t('admin')[0] for _ in range(1)]
times_e=[t(f'qa_sec')[0] for _ in range(0)]
restart_api()
te=[]; tn=[]
for i in range(8):
    te.append(t('admin')[0]); tn.append(t(f'ghost_{i}')[0])
    if i==3: restart_api()
me, mn = statistics.median(te)*1000, statistics.median(tn)*1000
rec('S-14','Безопасность','Время ответа входа: существующий и несуществующий логин','разница < 20 % (хеш считается всегда)', f'{me:.0f} мс vs {mn:.0f} мс', abs(me-mn) < 0.2*max(me,mn))
# заголовки
for id_, path in [('S-15','/'),('S-16','/api/me'),('S-17','/assets/'+[f for f in os.listdir(CFG.REPO+'/src/ScooterRental.Api/wwwroot/assets') if f.endswith('.js')][0])]:
    h = H.get(K.B+path, verify=False).headers
    need = ['Content-Security-Policy','X-Frame-Options','X-Content-Type-Options','Referrer-Policy']
    rec(id_,'Безопасность',f'Заголовки безопасности на {path[:30]}','CSP, X-Frame-Options, nosniff, Referrer-Policy', {k: h.get(k,'—')[:30] for k in need}, all(k in h for k in need))
h = H.get(K.B+'/api/me', verify=False).headers; rec('S-18','Безопасность','Ответы API не кешируются','Cache-Control: no-store', h.get('Cache-Control'), 'no-store' in (h.get('Cache-Control') or ''))
r = H.request('TRACE', K.B+'/', verify=False); rec('S-19','Безопасность','Метод TRACE','405 или 404', r.status_code, r.status_code in (404,405))
r = H.get(K.B+'/api/me', headers={'X-Big': 'a'*40000}, verify=False); rec('S-20','Безопасность','Заголовок 40 КБ','431/400', r.status_code, r.status_code in (400,431))
r = H.get(K.B+'/openapi/v1.json', verify=False); rec('S-21','Безопасность','Описание API в режиме Development','доступно (только для разработки)', r.status_code, r.ok)
h = H.get(K.B+'/', verify=False).headers; rec('S-22','Безопасность','Заголовок Server скрыт','нет Server', h.get('Server'), 'Server' not in h)
r = H.get(K.B+'/../../../../etc/passwd', verify=False); rec('S-23','Безопасность','Обход каталога в пути','нет содержимого /etc/passwd', r.text[:30], 'root:' not in r.text)
r = H.get(K.B+'/appsettings.json', verify=False); rec('S-24','Безопасность','Чтение appsettings.json через сайт','не отдаётся', (r.status_code, r.text[:30]), 'ConnectionStrings' not in r.text and 'Storage' not in r.text)
# XSS-полезная нагрузка в ФИО сохраняется как текст
restart_api(); K.register('qa_xss', '+7 916 300-00-05', name='<img src=x onerror=alert(1)>')
row = psql("select \"FullName\" from accounts where \"Login\"='qa_xss'")
rec('S-25','Безопасность','XSS в ФИО хранится как текст (экранирование — в интерфейсе)','строка сохранена как есть', row, '<img' in row)
# SQL
r = K.C().post('/api/auth/login', {'login':"x'; drop table accounts; --",'password':'x'}); rec('S-26','Безопасность','SQL-инъекция в логине','401, таблица на месте', (r.status_code, psql('select count(*) from accounts')), r.status_code==401 and psql('select count(*) from accounts').isdigit())
# rate limiter
restart_api(); x = K.C(); codes=[x.get('/api/captcha').status_code for _ in range(65)]
r = x.get('/api/captcha'); rec('S-27','Безопасность','Ограничение частоты: 61-й запрос к методам входа за минуту','429 c понятным телом и Retry-After', (codes.count(200), r.status_code, r.text[:40], r.headers.get('Retry-After')), r.status_code==429 and r.text and r.headers.get('Retry-After'))
save()
