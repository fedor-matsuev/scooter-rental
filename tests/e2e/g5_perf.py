from qa import *
restart_api()
u = K.register('qa_perf', '+7 916 500-00-01'); c = K.login(*u)
def timed(fn, n):
    ts=[]
    for _ in range(n):
        s=time.perf_counter(); r=fn(); ts.append((time.perf_counter()-s)*1000); assert r.status_code<500, r.status_code
    ts.sort(); return ts[len(ts)//2], ts[int(len(ts)*0.95)-1], ts[-1]
m,p95,mx = timed(lambda: c.get('/api/vehicles'), 200); rec('P-01','Производительность','GET /api/vehicles, 200 запросов подряд','p95 < 500 мс (НФТ-7)', f'медиана {m:.1f} мс, p95 {p95:.1f} мс, max {mx:.1f}', p95<500)
m,p95,mx = timed(lambda: c.get('/api/rentals'), 200); rec('P-02','Производительность','GET /api/rentals (история), 200 запросов','p95 < 500 мс', f'медиана {m:.1f} мс, p95 {p95:.1f} мс', p95<500)
st={s['name']:s for s in c.get('/api/stations').json()}; c.post('/api/wallet/topup',{'amount':10000})
veh=[v for v in c.get('/api/vehicles').json() if v['code']=='B-003'][0]
def cycle():
    c.post('/api/rentals',{'vehicleId':veh['id']}); return c.post('/api/rentals/finish',{'stationId':st['Центр']['id'],'distanceKm':0})
m,p95,mx = timed(cycle, 50); rec('P-03','Производительность','Цикл «взять + вернуть», 50 раз','p95 < 500 мс на цикл', f'медиана {m:.1f} мс, p95 {p95:.1f} мс', p95<500)
x=K.C(); x.csrf()
m,p95,mx = timed(lambda: x.post('/api/auth/login',{'login':'qa_perf','password':'kotik-lyubit-moloko-2026'}), 10)
rec('P-04','Производительность','Вход (PBKDF2 600 000 итераций)','100–700 мс: дорого для подбора, терпимо для человека', f'медиана {m:.0f} мс', 100<m<700)
ss=[K.C() for _ in range(50)]
for s in ss: s.h.cookies.update(c.h.cookies)
with cf.ThreadPoolExecutor(50) as ex:
    t0=time.perf_counter(); rs=list(ex.map(lambda s: s.get('/api/vehicles').status_code, ss)); ms=(time.perf_counter()-t0)*1000
rec('P-05','Производительность','50 одновременных пользователей (GET каталога)','все 200, общее время < 2 с', f'{rs.count(200)}/50 за {ms:.0f} мс', rs.count(200)==50 and ms<2000)
save()
