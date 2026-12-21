from qa import *
restart_api()
lg, pw = K.register('qa_bounds', '+7 916 200-00-02'); c = K.login(lg, pw)
def topup(v, raw=None):
    r = c.post('/api/wallet/topup', {'amount': v} if raw is None else None, raw=raw); return r.status_code, r.text[:90]
for id_, v, exp in [('B-01',0,400),('B-02',-1,400),('B-03',0.01,200),('B-04',50000,200),('B-05',50000.01,400),('B-06',50001,400)]:
    s, t = topup(v); rec(id_,'Граничные значения',f'Пополнение на {v}',str(exp),(s,t), s==exp)
s,t = topup(None, raw='{"amount":0.004}'); rec('B-07','Граничные значения','Пополнение 0,004 ₽ (меньше копейки)','400 — сумма после округления 0', (s,t), s==400)
s,t = topup(None, raw='{"amount":"100"}'); rec('B-08','Граничные значения','Сумма строкой','400', (s,t), s==400)
s,t = topup(None, raw='{"amount":1e400}'); rec('B-09','Граничные значения','Сумма 1e400 (переполнение decimal)','400', (s,t), s==400)
s,t = topup(None, raw='{"amount":'); rec('B-10','Граничные значения','Обрезанный JSON','400', (s,t), s==400)
s,t = topup(None, raw=''); rec('B-11','Граничные значения','Пустое тело','400', (s,t), s==400)
s,t = topup(None, raw='[1,2]'); rec('B-12','Граничные значения','Массив вместо объекта','400', (s,t), s==400)
s,t = topup(None, raw='{"amount":10,"amount":-5}'); rec('B-13','Граничные значения','Дублирующееся поле JSON','400 или однозначное значение', (s,t), s in (400,) )
r = c.post('/api/wallet/topup', {'amount':10}, headers={'Content-Type':'text/plain'}); rec('B-14','Граничные значения','Неверный Content-Type','415', r.status_code, r.status_code==415)
deep = '{"amount":1,"x":' + '['*5000 + ']'*5000 + '}'
r = c.post('/api/wallet/topup', raw=deep); rec('B-15','Граничные значения','JSON глубиной 5000 (лишнее поле)','400', r.status_code, r.status_code==400)
# расстояние
veh = c.get('/api/vehicles').json(); st = {s['name']: s for s in c.get('/api/stations').json()}
b = next(v for v in veh if v['code']=='B-002')
c.post('/api/rentals', {'vehicleId': b['id']})
for id_, raw, exp, what in [('B-16','-0.1',422,'отрицательное расстояние'),('B-17','200.01',422,'больше 200 км'),('B-18','"NaN"',400,'NaN строкой'),('B-19','null',400,'null вместо числа'),('B-20','1.5',422,'1,5 км за 0 минут (> 1 км допуска)')]:
    r = c.post('/api/rentals/finish', raw='{"stationId":"%s","distanceKm":%s}' % (st['МАДИ']['id'], raw))
    rec(id_,'Граничные значения',f'Завершение: {what}',str(exp),(r.status_code,r.text[:80]), r.status_code==exp)
r = c.post('/api/rentals/finish', raw='{"stationId":"%s","distanceKm":1.0}' % st['МАДИ']['id']); rec('B-21','Граничные значения','Ровно 1 км допуска за 0 минут','200', (r.status_code,r.text[:60]), r.status_code==200)
r = c.post('/api/rentals/finish', raw='{"stationId":"00000000-0000-0000-0000-000000000000","distanceKm":0}')
rec('B-22','Граничные значения','Завершение без активной аренды','404', r.status_code, r.status_code==404)
r = c.post('/api/rentals', {'vehicleId': '00000000-0000-0000-0000-000000000000'}); rec('B-23','Граничные значения','Аренда несуществующего транспорта','404', r.status_code, r.status_code==404)
r = c.post('/api/rentals', raw='{"vehicleId":"not-a-guid"}'); rec('B-24','Граничные значения','Неверный формат идентификатора','400', r.status_code, r.status_code==400)
# регистрация: логин, пароль, телефон, ФИО
def reg(**kw):
    g = K.C(); body = {'fullName':'Иван Иванов','login':'qa_r_'+str(time.time_ns())[-6:],'phone':'+79163'+str(time.time_ns())[-6:],'password':'dlinnyi-parol-1234', **kw}
    r = None
    for _ in range(4):                                   # промах решателя капчи — не ошибка продукта, берём новую
        r = g.post('/api/auth/register', {**body, **g.captcha()})
        if not (r.status_code == 400 and 'робот' in r.text): break
    return r.status_code, r.json().get('message','') if r.text else ''
restart_api()
for id_, kw, exp, what in [
  ('B-25',{'login':'ab'},422,'логин 2 символа'),('B-26',{'login':'a'*33},422,'логин 33 символа'),('B-27',{'login':'иван'},422,'логин кириллицей'),
  ('B-28',{'login':'ivan petrov'},422,'логин с пробелом'),('B-29',{'password':'a'*11},400,'пароль 11 символов'),('B-30',{'password':'a'*129},400,'пароль 129 символов')]:
    s, m = reg(**kw); rec(id_,'Граничные значения',f'Регистрация: {what}',str(exp),(s,m), s==exp)
restart_api()
for id_, kw, exp, what in [
  ('B-31',{'password':'password1234'},400,'пароль из списка популярных'),('B-32',{'login':'qa_secret_x','password':'my-qa_secret_x-pass'},400,'пароль содержит логин'),
  ('B-33',{'phone':'+7 495 123-45-67'},422,'городской номер'),('B-34',{'phone':'+7916123456'},422,'10 цифр с +7'),('B-35',{'fullName':'Я'},422,'ФИО из 1 символа')]:
    s, m = reg(**kw); rec(id_,'Граничные значения',f'Регистрация: {what}',str(exp),(s,m), s==exp)
restart_api()
for id_, kw, exp, what in [('B-36',{'fullName':'  '},422,'ФИО из пробелов'),('B-37',{'fullName':'Ф'*101},422,'ФИО 101 символ'),('B-38',{'password':'синее море белый пароход 😀'},200,'пароль-фраза с кириллицей и эмодзи'),('B-39',{'login':'QA_UPPER_1'},200,'логин в верхнем регистре')]:
    s, m = reg(**kw); rec(id_,'Граничные значения',f'Регистрация: {what}',str(exp),(s,m), s==exp)
a = admin()
for id_, body, exp, what in [('B-40',{'name':'X','capacity':0},422,'вместимость 0'),('B-41',{'name':'X','capacity':201},422,'вместимость 201'),('B-42',{'name':'Ц'*81,'capacity':5},422,'название 81 символ'),('B-43',{'name':'Центр','capacity':5},409,'дубликат названия'),('B-44',{'name':' центр ','capacity':5},409,'дубликат с пробелами и другим регистром')]:
    r = a.post('/api/admin/stations', body); rec(id_,'Граничные значения',f'Станция: {what}',str(exp),(r.status_code,r.text[:70]), r.status_code==exp)
save()
