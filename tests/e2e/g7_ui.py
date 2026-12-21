import os, sys; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import config as CFG
import asyncio, json, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); from qa import rec, save, results, psql
import client as K
from playwright.async_api import async_playwright
B=CFG.BASE
async def main():
    async with async_playwright() as p:
        br = await p.chromium.connect_over_cdp(CFG.CDP)
        ctx = await br.new_context(ignore_https_errors=True, viewport={'width':1366,'height':860})
        page = await ctx.new_page()
        errors=[]; dialogs=[]
        page.on('console', lambda m: errors.append(m.text) if m.type=='error' else None)
        page.on('pageerror', lambda e: errors.append(str(e)))
        page.on('dialog', lambda d: (dialogs.append(d.message), asyncio.ensure_future(d.dismiss())))
        async def login(lg, pw):
            await page.goto(B+'/login'); await page.wait_for_timeout(500)
            await page.fill('#login', lg) if await page.locator('#login').count() else await page.locator('input').nth(0).fill(lg)
            await page.locator('input[type=password]').fill(pw); await page.locator('input[type=password]').press('Enter')
            await page.wait_for_timeout(1200)
        await login('admin',CFG.ADMIN_PASSWORD)
        rec('U-01','Интерфейс','Отправка формы входа клавишей Enter','переход в /admin', page.url, page.url.endswith('/admin'))
        await page.click('button:has-text("Пользователи")'); await page.wait_for_timeout(1000)
        html = await page.locator('table').first.inner_html()
        rec('U-02','Интерфейс','ФИО «<img onerror=alert(1)>» в списке пользователей','показано как текст, скрипт не выполнен', (len(dialogs), '&lt;img' in html), not dialogs and '&lt;img' in html)
        # подписи полей
        for path in ['/admin']:
            unl = await page.evaluate("""() => [...document.querySelectorAll('input,select')].filter(e => !(e.labels && e.labels.length) && !e.getAttribute('aria-label')).map(e => e.outerHTML.slice(0,60))""")
        rec('U-03','Интерфейс','Админка: у каждого поля ввода есть подпись (label) для экранного диктора','0 полей без подписи', unl[:3], len(unl)==0)
        await page.click('text=Выйти'); await page.wait_for_timeout(800)
        await page.go_back(); await page.wait_for_timeout(1000)
        rec('U-04','Интерфейс','Кнопка «Назад» после выхода не показывает данные администратора','экран входа', page.url, '/login' in page.url)
        await login('qa_perf','kotik-lyubit-moloko-2026')
        for path in ['/rent','/history','/profile']:
            await page.goto(B+path); await page.wait_for_timeout(700)
            unl = await page.evaluate("""() => [...document.querySelectorAll('input,select')].filter(e => !(e.labels && e.labels.length) && !e.getAttribute('aria-label')).map(e => (e.id||e.name||e.type))""")
            rec('U-05'+path,'Интерфейс',f'{path}: у каждого поля есть подпись','0 полей без подписи', unl, len(unl)==0)
        # двойной клик по «Взять»
        await page.goto(B+'/rent'); await page.wait_for_timeout(800)
        btn = page.locator('.card', has_text='S-002').locator('button')
        await btn.dblclick(); await page.wait_for_timeout(1200)
        cnt = psql("select count(*) from rentals r join accounts a on a.\"CustomerId\"=r.\"CustomerId\" where a.\"Login\"='qa_perf' and r.\"FinishedAt\" is null")
        err = await page.locator('.error').all_inner_texts()
        rec('U-06','Интерфейс','Двойной клик по «Взять»','одна аренда, без сообщения об ошибке', (cnt, err), cnt=='1' and not err)
        await page.locator('#km').fill('0'); await page.click('text=Завершить'); await page.wait_for_timeout(1000)
        # мобильная ширина
        await page.set_viewport_size({'width':390,'height':844})
        bad=[]
        for path in ['/rent','/history','/profile']:
            await page.goto(B+path); await page.wait_for_timeout(700)
            w = await page.evaluate("() => [document.documentElement.scrollWidth, window.innerWidth]")
            if w[0] > w[1]+1: bad.append((path, w))
            await page.screenshot(path=f'{CFG.OUT}/m{path.replace("/","_")}.png', full_page=True)
        rec('U-07','Интерфейс','Ширина экрана телефона 390 px: нет горизонтальной прокрутки','0 страниц с прокруткой', bad, not bad)
        await page.set_viewport_size({'width':1366,'height':860})
        # профиль: смена ФИО и удаление аккаунта через интерфейс
        await page.click('text=Выйти'); await page.wait_for_timeout(800)
        lg, pw = K.register('qa_ui_del', '+7 916 800-00-01', name='Интерфейс Тестов')
        await login(lg, pw); await page.goto(B+'/profile'); await page.wait_for_timeout(800)
        await page.fill('#fn', 'Новиков Игорь'); await page.locator('#fn').press('Enter'); await page.wait_for_timeout(900)
        notice = await page.locator('.notice').all_inner_texts()
        rec('U-09','Интерфейс','Профиль: смена ФИО','сообщение «ФИО сохранено»', notice, any('ФИО сохранено' in n for n in notice))
        dis0 = await page.locator('button:has-text("Удалить навсегда")').is_disabled()
        await page.fill('#dp', pw); dis1 = await page.locator('button:has-text("Удалить навсегда")').is_disabled()
        await page.check('#dc'); dis2 = await page.locator('button:has-text("Удалить навсегда")').is_disabled()
        await page.screenshot(path=CFG.OUT+'/profile_delete.png', full_page=True)
        await page.click('button:has-text("Удалить навсегда")'); await page.wait_for_timeout(1200)
        msg = await page.locator('.notice').all_inner_texts()
        rec('U-10','Интерфейс','Удаление аккаунта: кнопка активна только после галочки, затем экран входа с сообщением',
            'disabled, disabled, enabled → /login, «Аккаунт удалён»', (dis0, dis1, dis2, page.url, msg),
            dis0 and dis1 and not dis2 and '/login' in page.url and any('удалён' in m for m in msg))
        await page.screenshot(path=CFG.OUT+'/login_after_delete.png')
        await page.goto(B+'/profile'); await page.wait_for_timeout(800)
        rec('U-11','Интерфейс','После удаления профиль недоступен','перенаправление на вход', page.url, '/login' in page.url)
        await page.goto(B+'/register'); await page.wait_for_timeout(900)
        sz = await page.evaluate("() => { const i = document.querySelector('img.captcha-img'); return i ? [i.naturalWidth, i.naturalHeight, Math.round(i.getBoundingClientRect().width)] : null }")
        rec('U-12','Интерфейс','Капча на форме регистрации: растровая картинка, не уменьшена','PNG 260×80, ширина на экране ≥ 260', sz, sz is not None and sz[:2]==[260,80] and sz[2] >= 260)
        await page.screenshot(path=CFG.OUT+'/register.png', full_page=True)
        rec('U-08','Интерфейс','Ошибки JavaScript и нарушения CSP в консоли за весь прогон','0', errors[:4], not [e for e in errors if 'status of 4' not in e])
        await ctx.close()
asyncio.run(main()); save()
