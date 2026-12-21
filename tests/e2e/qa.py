import os, sys; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import config as CFG
import json, time, subprocess, os, sys, statistics, threading, concurrent.futures as cf
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import client as K
RES=CFG.OUT+'/results.json'
results = json.load(open(RES)) if os.path.exists(RES) else []
def rec(id, cat, what, expected, actual, ok):
    results[:] = [r for r in results if r['id'] != id]
    results.append({'id':id,'cat':cat,'what':what,'expected':expected,'actual':str(actual)[:160],'ok':bool(ok)})
    print(('PASS ' if ok else 'FAIL ')+id, what, '|', str(actual)[:120])
def save(): json.dump(results, open(RES,'w'), ensure_ascii=False, indent=1)
def restart_api():
    subprocess.run("pkill -f ScooterRental.Api.dll", shell=True); time.sleep(1)
    env = dict(os.environ); R=CFG.REPO
    C="Host="+CFG.PG_HOST+";Port=5432;Database=scooter;SSL Mode=Disable;Timeout=5"
    env['ConnectionStrings__App']=f"{C};Username=scooter_app;Password={open(R+'/infra/secrets/pg_app.txt').read()}"
    env['ASPNETCORE_ENVIRONMENT']='Development'; env['PATH']='/opt/dotnet:'+env['PATH']
    subprocess.Popen(f"exec dotnet {R}/src/ScooterRental.Api/bin/Release/net10.0/ScooterRental.Api.dll --contentRoot {R}/src/ScooterRental.Api >> "+CFG.API_LOG+" 2>&1", shell=True, env=env)
    for _ in range(30):
        try:
            if K.requests.get(K.B+'/readyz', verify=False, timeout=1).ok: return
        except Exception: pass
        time.sleep(0.5)
def psql(sql, user='app'):
    pw=open(CFG.REPO+'/infra/secrets/pg_app.txt').read()
    r=subprocess.run(['psql',f'host='+CFG.PG_HOST+' user=scooter_app dbname=scooter','-Atc',sql],capture_output=True,text=True,env={**os.environ,'PGPASSWORD':pw})
    return (r.stdout+r.stderr).strip()
def admin():
    return K.login('admin',CFG.ADMIN_PASSWORD)
