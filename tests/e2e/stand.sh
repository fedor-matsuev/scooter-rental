#!/usr/bin/env bash
# Стенд испытаний: PostgreSQL 17 с ролями и pg_hba.conf проекта (адрес VPN-клиента заменён на адрес хоста Docker),
# схема из миграций, API на https://localhost:7080. База каждый раз создаётся заново.
# Нужны: docker, .NET SDK 10, psql; пароль администратора стенда — в QA_ADMIN_PASSWORD.
set -euo pipefail
: "${QA_ADMIN_PASSWORD:?задайте QA_ADMIN_PASSWORD (пароль администратора стенда, от 12 символов)}"
E=$(cd "$(dirname "$0")" && pwd); R=$(cd "$E/../.." && pwd); OUT="$E/out"; mkdir -p "$OUT"
[ -f "$R/infra/secrets/pg_app.txt" ] || bash "$R/infra/scripts/new-secrets.sh"
pkill -f ScooterRental.Api.dll 2>/dev/null || true
docker rm -f pgtest >/dev/null 2>&1 || true
GW=$(docker network inspect bridge -f '{{(index .IPAM.Config 0).Gateway}}')
sed "s#10.8.0.2/32#$GW/32#" "$R/infra/db/pg_hba.conf" > "$OUT/pg_hba.conf"
docker run -d --name pgtest -e POSTGRES_USER=postgres -e POSTGRES_DB=scooter -e POSTGRES_PASSWORD_FILE=/run/secrets/pg_superuser \
  -v "$R/infra/secrets/pg_superuser.txt:/run/secrets/pg_superuser:ro" -v "$R/infra/secrets/pg_app.txt:/run/secrets/pg_app:ro" \
  -v "$R/infra/secrets/pg_migrator.txt:/run/secrets/pg_migrator:ro" -v "$OUT/pg_hba.conf:/etc/postgresql/pg_hba.conf:ro" \
  -v "$R/infra/db/init:/docker-entrypoint-initdb.d:ro" \
  postgres:17-alpine postgres -c listen_addresses='*' -c hba_file=/etc/postgresql/pg_hba.conf -c password_encryption=scram-sha-256 >/dev/null
for _ in $(seq 1 30); do [ "$(docker logs pgtest 2>&1 | grep -c 'ready to accept')" -ge 2 ] && break; sleep 1; done
IP=$(docker inspect pgtest -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}'); echo "PostgreSQL: $IP (экспортируйте QA_PG_HOST=$IP, если адрес другой)"
C="Host=$IP;Port=5432;Database=scooter;SSL Mode=Disable;Timeout=5"
export ConnectionStrings__App="$C;Username=scooter_app;Password=$(cat "$R/infra/secrets/pg_app.txt")"
export ConnectionStrings__Migrator="$C;Username=scooter_migrator;Password=$(cat "$R/infra/secrets/pg_migrator.txt")"
export Admin__Password="$QA_ADMIN_PASSWORD" ASPNETCORE_ENVIRONMENT=Development
cd "$R" && dotnet build -c Release 2>&1 | grep -E "Warning\(s\)|Error\(s\)"
(cd ui && npm ci --no-fund --silent && npm run build --silent)
dotnet src/ScooterRental.Api/bin/Release/net10.0/ScooterRental.Api.dll --contentRoot "$R/src/ScooterRental.Api" Database:InitOnly=true 2>&1 | grep -E "готова|Создан|rror"
nohup dotnet src/ScooterRental.Api/bin/Release/net10.0/ScooterRental.Api.dll --contentRoot "$R/src/ScooterRental.Api" > "$OUT/api.log" 2>&1 &
for _ in $(seq 1 20); do curl -sk https://localhost:7080/readyz 2>/dev/null | grep -q ready && break; sleep 1; done
curl -sk https://localhost:7080/readyz; echo
