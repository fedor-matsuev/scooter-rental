#!/usr/bin/env bash
# Linux/macOS-аналог new-secrets.ps1. Запуск из корня репозитория: bash infra/scripts/new-secrets.sh
# Повторный запуск НЕ перезаписывает существующие пароли (иначе они разойдутся с уже созданной базой).
set -Eeuo pipefail
dir="$(cd "$(dirname "$0")/.." && pwd)/secrets"
mkdir -p "$dir"
# каталог закрыт от других пользователей ОС; сами файлы 0644, потому что их читает пользователь postgres внутри контейнера
chmod 700 "$dir"
for name in pg_superuser pg_app pg_migrator; do
  f="$dir/$name.txt"
  if [[ ! -s "$f" ]]; then
    # 32 случайных байта в base64url, без '=' и перевода строки — безопасно для строки подключения
    head -c 32 /dev/urandom | base64 | tr '+/' '-_' | tr -d '=\n' > "$f"
    chmod 644 "$f"
    echo "создан $name"
  else
    echo "$name уже есть — не трогаю"
  fi
done
common='Host=10.8.0.1;Port=5432;Database=scooter;SSL Mode=Prefer;Timeout=5;Command Timeout=15'
dotnet user-secrets set 'ConnectionStrings:App' "$common;Username=scooter_app;Password=$(cat "$dir/pg_app.txt")" --project src/ScooterRental.Api >/dev/null
dotnet user-secrets set 'ConnectionStrings:Migrator' "$common;Username=scooter_migrator;Password=$(cat "$dir/pg_migrator.txt")" --project src/ScooterRental.Api >/dev/null
echo "Готово. Пароли в infra/secrets (не коммитить!) и в user-secrets приложения."
