#!/usr/bin/env bash
# Runs the tests of the app. The pipeline tests need a PostgreSQL: with PAGES_TEST_DB set, that one is used; otherwise a throwaway PostgreSQL is
# started in Docker on a free local port and removed again at the end. Usage: scripts/test.sh [arguments for dotnet test]
set -euo pipefail
cd "$(dirname "$0")/.."

if [ -z "${PAGES_TEST_DB:-}" ]; then
  name="pages-test-pg-$$"
  docker run -d --rm --name "$name" -e POSTGRES_DB=pages -e POSTGRES_USER=pages -e POSTGRES_PASSWORD=test-throwaway \
    -p 127.0.0.1::5432 postgres:18 >/dev/null
  trap 'docker rm -f "$name" >/dev/null 2>&1 || true' EXIT
  port="$(docker port "$name" 5432/tcp | head -n1 | sed 's/.*://')"
  for _ in $(seq 1 60); do
    docker exec "$name" pg_isready -U pages -d pages >/dev/null 2>&1 && break
    sleep 0.5
  done
  export PAGES_TEST_DB="Host=127.0.0.1;Port=$port;Database=pages;Username=pages;Password=test-throwaway"
fi

nice -n 10 dotnet test --project tests/Pages.Tests/Pages.Tests.csproj "$@"
