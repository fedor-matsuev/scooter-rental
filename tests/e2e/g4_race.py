from qa import *
restart_api()
u1 = K.register('qa_race1', '+7 916 400-00-01'); u2 = K.register('qa_race2', '+7 916 400-00-02')
c1 = K.login(*u1); c2 = K.login(*u2); c1.post('/api/wallet/topup',{'amount':5000}); c2.post('/api/wallet/topup',{'amount':5000})
free = [v for v in c1.get('/api/vehicles').json() if v['status']=='Available']
def par(fns):
    with cf.ThreadPoolExecutor(len(fns)) as ex: return [f.result() for f in [ex.submit(fn) for fn in fns]]
# C-01: один клиент — много параллельных стартов
sess = [K.login(*u1) for _ in range(6)]
res = par([lambda s=s, v=v: s.post('/api/rentals', {'vehicleId': v['id']}).status_code for s, v in zip(sess, free[:6])])
act = psql(f"select count(*) from rentals r join accounts a on a.\"CustomerId\"=r.\"CustomerId\" where a.\"Login\"='qa_race1' and r.\"FinishedAt\" is null")
rec('C-01','Параллельные запросы','6 одновременных стартов одного клиента на разный транспорт','ровно 1 успех, в БД 1 активная аренда', (sorted(res), act), res.count(200)==1 and act=='1')
st = {s['name']: s for s in c1.get('/api/stations').json()}
c1.post('/api/rentals/finish', {'stationId': st['Центр']['id'], 'distanceKm': 0})
# C-02: два клиента — один транспорт
target = [v for v in c1.get('/api/vehicles').json() if v['status']=='Available' and v['code'].startswith('B')][0]
for _ in range(5):
    res = par([lambda: c1.post('/api/rentals', {'vehicleId': target['id']}).status_code, lambda: c2.post('/api/rentals', {'vehicleId': target['id']}).status_code])
    rentals = psql(f"select count(*) from rentals where \"VehicleId\"='{target['id']}' and \"FinishedAt\" is null")
    ok = res.count(200)==1 and rentals=='1'
    if not ok: break
    who = c1 if c1.get('/api/rentals/active').text.strip() not in ('', 'null') else c2
    who.post('/api/rentals/finish', {'stationId': st['Центр']['id'], 'distanceKm': 0})
rec('C-02','Параллельные запросы','2 клиента одновременно берут один самокат (5 повторов)','всегда ровно 1 успех', (res, rentals), ok)
# C-03: параллельные пополнения
restart_api(); before = c1.get('/api/me').json()['balance']; ss=[K.login(*u1) for _ in range(10)]
res = par([lambda s=s: s.post('/api/wallet/topup', {'amount': 100}).status_code for s in ss])
after = c1.get('/api/me').json()['balance']
rec('C-03','Параллельные запросы','10 одновременных пополнений по 100 ₽','баланс вырос ровно на 100 × число успешных; потерь нет', (sorted(res), before, after), after-before == 100*res.count(200))
# C-04: параллельное завершение
t0 = psql('select now()'); c1.post('/api/rentals', {'vehicleId': target['id']}); bal = c1.get('/api/me').json()['balance']
restart_api(); ss=[K.login(*u1) for _ in range(6)]
res = par([lambda s=s: s.post('/api/rentals/finish', {'stationId': st['МАДИ']['id'], 'distanceKm': 0}).status_code for s in ss])
bal2 = c1.get('/api/me').json()['balance']; fin = psql(f"select count(*) from rentals where \"VehicleId\"='{target['id']}' and \"FinishedAt\" is not null and \"StartedAt\" >= '{t0}'")
rec('C-04','Параллельные запросы','6 одновременных завершений одной поездки','1 успех, списание ровно один раз (120 ₽)', (sorted(res), bal-bal2, fin), res.count(200)==1 and fin=='1' and bal-bal2==120)
# C-05: инвариант станций
inv = psql('select count(*) from stations s where s."Occupied" <> (select count(*) from vehicles v where v."StationId"=s."Id")')
rec('C-05','Параллельные запросы','После гонок: занятость станций = числу транспорта на них','0 расхождений', inv, inv=='0')
neg = psql('select count(*) from customers where "Balance"<0 or "Debt"<0'); rec('C-06','Параллельные запросы','После гонок: нет отрицательных балансов','0', neg, neg=='0')
# C-07: одновременная регистрация одного логина
restart_api()
gs=[K.C() for _ in range(4)]; caps=[g.captcha() for g in gs]
res = par([lambda g=g, cp=cp, i=i: g.post('/api/auth/register', {'fullName':'Двойник','login':'qa_twin','phone':f'+7916401000{i}','password':'dlinnyi-parol-1234', **cp}).status_code for i,(g,cp) in enumerate(zip(gs,caps))])
cnt = psql("select count(*) from accounts where \"Login\"='qa_twin'")
rec('C-07','Параллельные запросы','4 одновременные регистрации одного логина','в БД ровно 1 запись, остальные — 409', (sorted(res), cnt), cnt=='1' and res.count(200)==1 and all(x in (200,409) for x in res))
save()
