import os, sys; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import config as CFG
from qa import *
R=CFG.REPO
r = subprocess.run(f'docker compose -f {R}/infra/compose.yaml config --quiet', shell=True, capture_output=True, text=True)
rec('D-01','Развёртывание','docker compose config: файл стека корректен','без ошибок', (r.returncode, r.stderr[:80]), r.returncode==0)
cfg = subprocess.run(f'docker compose -f {R}/infra/compose.yaml config', shell=True, capture_output=True, text=True).stdout
rec('D-02','Развёртывание','Порт базы не публикуется на хост','у db нет ports, UDP VPN только на 127.0.0.1', '5432' in cfg.split('db:')[1].split('secrets:')[0] if 'db:' in cfg else '?', 'published: "5432"' not in cfg and 'host_ip: 127.0.0.1' in cfg)
before = [open(f'{R}/infra/secrets/{n}.txt').read() for n in ('pg_app','pg_migrator','pg_superuser')]
r = subprocess.run(f'cd {R} && PATH=/opt/dotnet:$PATH bash infra/scripts/new-secrets.sh', shell=True, capture_output=True, text=True)
after = [open(f'{R}/infra/secrets/{n}.txt').read() for n in ('pg_app','pg_migrator','pg_superuser')]
rec('D-03','Развёртывание','Повторный запуск генератора паролей не меняет существующие','пароли те же', r.stdout.strip()[:80], before==after)
rec('D-04','Развёртывание','Пароли достаточно длинные и случайные','≥ 40 символов base64url', [len(x) for x in after], all(len(x)>=40 and len(set(x))>15 for x in after))
r = subprocess.run(f'cd {R} && PATH=/opt/dotnet:$PATH dotnet ef migrations has-pending-model-changes --project src/ScooterRental.Infrastructure --startup-project src/ScooterRental.Infrastructure', shell=True, capture_output=True, text=True)
rec('D-05','Развёртывание','dotnet ef: модель и миграции совпадают','No changes', r.stdout.strip().splitlines()[-1][:80] if r.stdout else r.stderr[:80], r.returncode==0)
import yaml
y = yaml.safe_load(open(f'{R}/.github/workflows/ci.yml'))
rec('D-06','Развёртывание','CI: файл GitHub Actions корректен','задания backend и ui', list(y['jobs']), set(y['jobs'])>={'backend','ui'})
gi = open(f'{R}/.gitignore').read()
rec('D-07','Развёртывание','Секреты не попадут в репозиторий','infra/secrets/* и peer_*.conf в .gitignore', 'infra/secrets/*' in gi and 'peer_*.conf' in gi, 'infra/secrets/*' in gi and 'peer_*.conf' in gi)
leak = subprocess.run(f"grep -rIl --exclude-dir=node_modules --exclude-dir=bin --exclude-dir=obj --exclude-dir=secrets --exclude-dir=out -F -e '{after[0]}' -e '{CFG.ADMIN_PASSWORD}' {R}", shell=True, capture_output=True, text=True).stdout.strip()
rec('D-08','Развёртывание','В исходниках нет паролей стенда','0 файлов', leak or '0', not leak)
save()
