"""Параметры стенда испытаний. Все пути и пароли — из переменных окружения, в исходниках их нет (проверка D-08)."""
import os
HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.environ.get('QA_REPO', os.path.abspath(os.path.join(HERE, '..', '..')))
BASE = os.environ.get('QA_BASE', 'https://localhost:7080')
API_LOG = os.environ.get('QA_API_LOG', os.path.join(HERE, 'out', 'api.log'))
OUT = os.environ.get('QA_OUT', os.path.join(HERE, 'out'))
ADMIN_PASSWORD = os.environ['QA_ADMIN_PASSWORD']          # тот же, что Admin__Password при запуске stand.sh
PG_HOST = os.environ.get('QA_PG_HOST', '172.17.0.2')
PG_CONTAINER = os.environ.get('QA_PG_CONTAINER', 'pgtest')
CDP = os.environ.get('QA_CDP', 'http://localhost:9222')    # Chrome с --remote-debugging-port для Playwright
os.makedirs(OUT, exist_ok=True)
