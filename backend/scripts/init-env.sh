#!/usr/bin/env sh
set -eu
cd "$(dirname "$0")/.."
if [ -e .env ]; then echo '.env already exists; refusing to overwrite' >&2; exit 1; fi
umask 077
pine_db_password=$(openssl rand -hex 24)
pine_rabbitmq_password=$(openssl rand -hex 24)
pine_jwt_key=$(openssl rand -hex 32)
cat > .env <<EOF
POSTGRES_PASSWORD=$pine_db_password
RABBITMQ_PASSWORD=$pine_rabbitmq_password
ConnectionStrings__Database=Host=postgres;Port=5432;Database=pine;Username=pine;Password=$pine_db_password
Jwt__Key=$pine_jwt_key
EOF
echo 'Created local .env with random secrets; keep it outside version control.'
