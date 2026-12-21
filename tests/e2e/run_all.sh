#!/usr/bin/env bash
# Полный протокол испытаний: чистый стенд → 10 групп проверок → out/results.json и сводка.
set -euo pipefail
E=$(cd "$(dirname "$0")" && pwd); cd "$E"
bash stand.sh
rm -f out/results.json
for g in g1_functional g2_bounds g2b g3_security g4_race g5_perf g6_resilience g7_ui g8_deploy g9_captcha_deletion; do
  echo "== $g"; python3 "$g.py" | grep -E '^(PASS|FAIL)' || true
done
python3 - <<'PY'
import json; r = json.load(open('out/results.json'))
print(f"Итого: {sum(x['ok'] for x in r)} из {len(r)}; не пройдены: {[x['id'] for x in r if not x['ok']] or 'нет'}")
PY
