#!/usr/bin/env bash
# Выполняется ОДИН раз при первом создании тома с данными (стандартный механизм образа postgres).
# Создаёт две роли с разными правами (принцип наименьших привилегий):
#   scooter_migrator — владелец базы, создаёт и меняет таблицы (используется только при инициализации);
#   scooter_app      — рабочая роль приложения: только SELECT/INSERT/UPDATE/DELETE, без права менять схему.
set -Eeuo pipefail

app_pw="$(cat /run/secrets/pg_app)"
mig_pw="$(cat /run/secrets/pg_migrator)"

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" \
     -v app_pw="$app_pw" -v mig_pw="$mig_pw" <<'SQL'
CREATE ROLE scooter_migrator LOGIN PASSWORD :'mig_pw' CONNECTION LIMIT 5;
CREATE ROLE scooter_app      LOGIN PASSWORD :'app_pw' CONNECTION LIMIT 30;

ALTER DATABASE scooter OWNER TO scooter_migrator;
REVOKE ALL ON DATABASE scooter FROM PUBLIC;
GRANT CONNECT ON DATABASE scooter TO scooter_app, scooter_migrator;

ALTER SCHEMA public OWNER TO scooter_migrator;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO scooter_app;

-- всё, что создаст scooter_migrator, автоматически получает нужные права для scooter_app
ALTER DEFAULT PRIVILEGES FOR ROLE scooter_migrator IN SCHEMA public
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO scooter_app;
ALTER DEFAULT PRIVILEGES FOR ROLE scooter_migrator IN SCHEMA public
    GRANT USAGE, SELECT ON SEQUENCES TO scooter_app;

-- защита от «подвисших» запросов и забытых транзакций
ALTER ROLE scooter_app SET statement_timeout = '15s';
ALTER ROLE scooter_app SET idle_in_transaction_session_timeout = '30s';
SQL
