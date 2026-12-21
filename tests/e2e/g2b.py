from qa import *
def reg(**kw):
    g = K.C(); body = {'fullName':'Иван Иванов','login':'qa_r_'+str(time.time_ns())[-6:],'phone':'+79163'+str(time.time_ns())[-6:],'password':'dlinnyi-parol-1234', **kw}
    r = None
    for _ in range(4):                                   # промах решателя капчи — не ошибка продукта, берём новую
        r = g.post('/api/auth/register', {**body, **g.captcha()})
        if not (r.status_code == 400 and 'робот' in r.text): break
    return r.status_code, r.json().get('message','') if r.text else ''
restart_api()
s,m = reg(password='a'*129); rec('B-30','Граничные значения','Регистрация: пароль 129 символов','400',(s,m), s==400)
s,m = reg(password='синее море белый пароход 😀'); rec('B-38','Граничные значения','Регистрация: пароль-фраза с кириллицей и эмодзи','200',(s,m), s==200)
s,m = reg(password='z'*128+''); rec('B-45','Граничные значения','Регистрация: пароль ровно 128 символов (повторяющийся)','400 — слишком простой', (s,m), s==400)
restart_api()
bad=0
for i in range(6): bad += reg(password='short')[0]==400
s,m = reg(); rec('B-46','Граничные значения','6 ошибок ввода подряд не блокируют регистрацию на час','200 после исправления', (bad, s, m), s==200)
save()
