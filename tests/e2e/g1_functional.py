import os, sys; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import config as CFG
from qa import *
restart_api()
# --- регистрация и вход
lg, pw = K.register('qa_user1', '+7 916 100-00-01')
rec('F-01','Функциональные','Регистрация с капчей и SMS-кодом','аккаунт активирован','ok',True)
c = K.login(lg, pw); me = c.get('/api/me').json()
rec('F-02','Функциональные','Вход и профиль','логин, телефон, баланс 0', me, me['login']=='qa_user1' and me['phone']=='+79161000001' and me['balance']==0)
r = c.post('/api/wallet/topup', {'amount': 500}); rec('F-03','Функциональные','Пополнение 500 ₽','баланс 500', r.json(), r.ok and r.json()['balance']==500)
veh = c.get('/api/vehicles').json(); st = c.get('/api/stations').json()
sc = next(v for v in veh if v['code']=='S-001'); bike = next(v for v in veh if v['code']=='B-001')
r = c.post('/api/rentals', {'vehicleId': sc['id']}); rec('F-04','Функциональные','Старт аренды самоката','200, активная аренда', r.status_code, r.ok)
r2 = c.post('/api/rentals', {'vehicleId': bike['id']}); rec('F-05','Функциональные','Вторая аренда при активной','409 конфликт', (r2.status_code, r2.json().get('message')), r2.status_code==409)
act = c.get('/api/rentals/active').json(); rec('F-06','Функциональные','Активная аренда видна','код S-001', act and act['vehicleName'], act is not None and 'S-001' in act['vehicleName'])
other = next(s for s in st if s['name']=='МАДИ')
r = c.post('/api/rentals/finish', {'stationId': other['id'], 'distanceKm': 0.5}); j=r.json()
rec('F-07','Функциональные','Завершение: стоимость по тарифу','39 ₽ (30 + 9 × 1 мин)', j.get('cost'), r.ok and j.get('cost')==39)
me = c.get('/api/me').json(); rec('F-08','Функциональные','Списание с баланса','461 ₽', me['balance'], me['balance']==461)
h = c.get('/api/rentals').json(); rec('F-09','Функциональные','История поездок','1 запись', len(h), len(h)==1)
st2 = {s['name']: s for s in c.get('/api/stations').json()}
rec('F-10','Функциональные','Учёт мест на станциях после поездки','Центр 2/12, МАДИ 4/10', (st2['Центр']['occupied'], st2['МАДИ']['occupied']), st2['Центр']['occupied']==2 and st2['МАДИ']['occupied']==4)
# велосипед: 61 минута не дождаться — проверяем минимальный тариф
r = c.post('/api/rentals', {'vehicleId': bike['id']}); r = c.post('/api/rentals/finish', {'stationId': st2['Центр']['id'], 'distanceKm': 0})
rec('F-11','Функциональные','Тариф велосипеда: первый час фиксированный','120 ₽', r.json().get('cost'), r.ok and r.json().get('cost')==120)
# --- долг
me = c.get('/api/me').json()
rec('F-12','Функциональные','Баланс после двух поездок','341 ₽', me['balance'], me['balance']==341)
# --- смена пароля и логина
r = c.post('/api/me/password', {'oldPassword': pw, 'newPassword': 'novyi-dlinnyi-parol-2026'}); rec('F-13','Функциональные','Смена пароля','200', r.status_code, r.ok)
r = c.post('/api/me/login', {'newLogin': 'QA_User_One', 'password': 'novyi-dlinnyi-parol-2026'}); rec('F-14','Функциональные','Смена логина с нормализацией регистра','200, логин qa_user_one', r.status_code, r.ok and c.get('/api/me').json()['login']=='qa_user_one')
r = K.C().post('/api/auth/login', {'login':'qa_user_one','password':'novyi-dlinnyi-parol-2026'}); rec('F-15','Функциональные','Вход с новыми логином и паролем','Success', r.json(), r.ok and r.json()['status']=='Success')
# --- 2FA
r = c.post('/api/me/2fa', {'enabled': True, 'password': 'novyi-dlinnyi-parol-2026'})
n = K.C(); r = n.post('/api/auth/login', {'login':'qa_user_one','password':'novyi-dlinnyi-parol-2026'})
rec('F-16','Функциональные','Вход при включённой 2FA требует код','NeedSecondFactor', r.json(), r.json().get('status')=='NeedSecondFactor')
code = K.last_code('01','входа'); r2 = n.post('/api/auth/2fa', {'challengeId': r.json()['challengeId'], 'code': code})
rec('F-17','Функциональные','Вход по коду из SMS','200 и сессия', (r2.status_code, n.get('/api/me').status_code), r2.ok and n.get('/api/me').ok)
c.post('/api/me/2fa', {'enabled': False, 'password': 'novyi-dlinnyi-parol-2026'})
# --- восстановление пароля
g = K.C(); r = g.post('/api/auth/password/forgot', {'loginOrPhone': '8 (916) 100-00-01', **g.captcha()})
code = K.last_code('01','сброса'); r = g.post('/api/auth/password/verify', {'challengeId': r.json()['challengeId'], 'code': code}); tok = r.json().get('resetToken')
r = g.post('/api/auth/password/reset', {'resetToken': tok, 'newPassword': 'tretii-parol-ochen-dlinnyi'})
rec('F-18','Функциональные','Сброс пароля по номеру телефона в другом формате','200', r.status_code, r.ok)
rec('F-19','Функциональные','Старая сессия после сброса недействительна','401', c.get('/api/me').status_code, c.get('/api/me').status_code==401)
r = g.post('/api/auth/password/reset', {'resetToken': tok, 'newPassword': 'chetvertyi-parol-dlinnyi'})
rec('F-20','Функциональные','Повторное использование токена сброса','401', r.status_code, r.status_code==401)
# --- напоминание логина
g = K.C(); r = g.post('/api/auth/login/remind', {'phone': '+79161000001', **g.captcha()}); time.sleep(0.3)
sent = [l for l in open(CFG.API_LOG,encoding='utf-8',errors='ignore') if 'Ваш логин: qa_user_one' in l]
rec('F-21','Функциональные','Напоминание логина по SMS','SMS с логином', len(sent), r.ok and len(sent)>=1)
# --- администратор
a = admin()
r = a.post('/api/admin/stations', {'name': 'Тест-станция', 'capacity': 3}); sid = r.json().get('id')
rec('F-22','Функциональные','Админ: новая станция','200', r.status_code, r.ok)
r = a.post('/api/admin/vehicles', {'kind':'ElectricScooter','code':'s-100','model':'Test','stationId':sid,'gears':0})
vid = r.json().get('id'); rec('F-23','Функциональные','Админ: новый самокат, код в верхний регистр','S-100', r.status_code, r.ok and any(v['code']=='S-100' for v in a.get('/api/vehicles').json()))
r = a.post(f'/api/admin/vehicles/{vid}/maintenance'); r2 = a.post(f'/api/admin/vehicles/{vid}/service-done'); r3 = a.post(f'/api/admin/vehicles/{vid}/recharge')
rec('F-24','Функциональные','Админ: обслуживание, возврат, зарядка','200/200/200', (r.status_code, r2.status_code, r3.status_code), r.ok and r2.ok and r3.ok)
rev = a.get('/api/admin/revenue').json(); rec('F-25','Функциональные','Админ: выручка','самокат 39, велосипед 120', rev, {x['kind']: x['revenue'] for x in rev}=={'Электросамокат':39,'Велосипед':120})
au = a.get('/api/admin/audit?count=200').json()
rec('F-26','Функциональные','Журнал содержит ключевые события с логином','register, login, top-up, rental-*, password-reset', sorted({e['action'] for e in au})[:12],
    {'register','login','top-up','rental-started','rental-finished','password-reset'} <= {e['action'] for e in au} and all(e['login'] for e in au if e['action'] in ('top-up','rental-started')))
accs = a.get('/api/admin/accounts').json(); u = next(x for x in accs if x['login']=='qa_user_one')
rec('F-27','Функциональные','Список пользователей с маскированным телефоном','+7916***01', u['phone'], u['phone']=='+7916***01')
save()
