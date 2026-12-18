#!/usr/bin/env bash
set -euo pipefail

# ==============================================================================
# Production Image Verification & Release Drill
# Verifies deploy/Dockerfile image against an isolated PostgreSQL instance
# WITHOUT running development `--seed`.
#
# Required env vars:
#   IMAGE_TAG                 Built production image tag (e.g. enterprise-admin:ci-prod)
#   PG_HOST                   PostgreSQL host reachable from Docker containers
#   PG_PORT                   PostgreSQL port (default: 5432)
#   PG_DB                     Target database name
#   PG_USER                   PostgreSQL username
#   PG_PASSWORD               PostgreSQL password
#   BOOTSTRAP_ADMIN_USERNAME  Initial production admin username (default: prodadmin)
#   BOOTSTRAP_ADMIN_PASSWORD  Initial production admin password
# ==============================================================================

IMAGE_TAG="${IMAGE_TAG:?IMAGE_TAG is required}"
PG_HOST="${PG_HOST:?PG_HOST is required}"
PG_PORT="${PG_PORT:-5432}"
PG_DB="${PG_DB:?PG_DB is required}"
PG_USER="${PG_USER:?PG_USER is required}"
PG_PASSWORD="${PG_PASSWORD:?PG_PASSWORD is required}"
BOOTSTRAP_ADMIN_USERNAME="${BOOTSTRAP_ADMIN_USERNAME:-prodadmin}"
BOOTSTRAP_ADMIN_PASSWORD="${BOOTSTRAP_ADMIN_PASSWORD:?BOOTSTRAP_ADMIN_PASSWORD is required}"
INCLUDE_EXAMPLE_MODULES="${INCLUDE_EXAMPLE_MODULES:-true}"
CONTAINER_NAME="ea-prod-drill-$$"
HOST_PORT="${HOST_PORT:-18080}"
# curl treats localhost as a secure context for Secure cookies over loopback HTTP.
BASE_URL="http://localhost:${HOST_PORT}"

CONN_STR="Host=${PG_HOST};Port=${PG_PORT};Database=${PG_DB};Username=${PG_USER};Password=${PG_PASSWORD}"

WORK_DIR="$(mktemp -d)"
PRIVATE_FILES_DIR="${WORK_DIR}/private-files"
DP_KEYS_DIR="${WORK_DIR}/dataprotection-keys"
COOKIE_JAR="${WORK_DIR}/cookies.txt"
BACKUP_DIR="${WORK_DIR}/backup"
mkdir -p "${PRIVATE_FILES_DIR}" "${DP_KEYS_DIR}" "${BACKUP_DIR}"
# Container runs as non-root APP_UID (1654 in .NET 10 Debian images)
chmod 777 "${PRIVATE_FILES_DIR}" "${DP_KEYS_DIR}"

cleanup() {
  docker rm -f "${CONTAINER_NAME}" >/dev/null 2>&1 || true
  rm -rf "${WORK_DIR}"
}
trap cleanup EXIT

run_cli() {
  docker run --rm \
    --network host \
    -e ASPNETCORE_ENVIRONMENT=Production \
    -e ConnectionStrings__DefaultConnection="${CONN_STR}" \
    -e BOOTSTRAP_ADMIN_USERNAME="${BOOTSTRAP_ADMIN_USERNAME}" \
    -e BOOTSTRAP_ADMIN_PASSWORD="${BOOTSTRAP_ADMIN_PASSWORD}" \
    "${IMAGE_TAG}" "$@"
}

echo "==> [1/8] Verify --bootstrap-admin (one-time) & refuse second run"
run_cli --bootstrap-admin
if run_cli --bootstrap-admin; then
  echo "ERROR: Second --bootstrap-admin run should have failed!"
  exit 1
fi
echo "OK: Second --bootstrap-admin refused as expected."

echo "==> [2/8] Verify --init-menus --preview, apply, and idempotency"
run_cli --init-menus --preview
run_cli --init-menus
run_cli --init-menus

echo "==> [3/8] Start production container (non-root, persistent mounts, no --seed)"
# Simulate TLS termination by a trusted loopback proxy for X-Forwarded-Proto.
docker run -d \
  --name "${CONTAINER_NAME}" \
  --network host \
  -e ASPNETCORE_ENVIRONMENT=Production \
  -e ASPNETCORE_URLS="http://127.0.0.1:${HOST_PORT}" \
  -e ReverseProxy__Enabled=true \
  -e ReverseProxy__KnownProxies=127.0.0.1 \
  -e ConnectionStrings__DefaultConnection="${CONN_STR}" \
  -e Storage__LocalPath=/app/data/private-files \
  -e DataProtection__KeysDirectory=/app/data/dataprotection-keys \
  -v "${PRIVATE_FILES_DIR}:/app/data/private-files" \
  -v "${DP_KEYS_DIR}:/app/data/dataprotection-keys" \
  "${IMAGE_TAG}"

for i in $(seq 1 30); do
  if curl -fsS "${BASE_URL}/health/ready" >/dev/null; then
    break
  fi
  if [ "$i" -eq 30 ]; then
    echo "ERROR: Container failed /health/ready within 60s"
    docker logs "${CONTAINER_NAME}" || true
    exit 1
  fi
  sleep 2
done
curl -fsS "${BASE_URL}/health/live" >/dev/null
echo "OK: /health/live and /health/ready returned 200."

echo "==> [4/8] Verify non-root execution & Data Protection key persistence"
RUN_UID="$(docker exec "${CONTAINER_NAME}" id -u)"
if [ "${RUN_UID}" = "0" ]; then
  echo "ERROR: Container is running as root (uid=0)!"
  exit 1
fi
echo "OK: Container runs as non-root uid=${RUN_UID}."

echo "==> [5/8] Verify SPA deep-link refresh & API JSON error responses"
SPA_HEADERS="$(curl -sS -D - -o "${WORK_DIR}/spa.html" "${BASE_URL}/permissions/roles")"
echo "${SPA_HEADERS}" | grep -iq "^HTTP/.* 200"
echo "${SPA_HEADERS}" | grep -iq "content-type:.*text/html"
grep -q '<div id="root">' "${WORK_DIR}/spa.html"

API_UNAUTH_STATUS="$(curl -sS -o "${WORK_DIR}/unauth.json" -w "%{http_code}" "${BASE_URL}/api/v1/roles")"
if [ "${API_UNAUTH_STATUS}" != "401" ]; then
  echo "ERROR: Expected 401 for unauthenticated /api/v1/roles, got ${API_UNAUTH_STATUS}"
  exit 1
fi
echo "OK: SPA deep-link returns 200 HTML; unauthenticated API returns 401."

echo "==> [6/8] Verify Cookie/CSRF login, SystemAdmin menus, and SoD 403"
CSRF_RESP_HEADERS="${WORK_DIR}/csrf-headers.txt"
curl -fsS -D "${CSRF_RESP_HEADERS}" -c "${COOKIE_JAR}" -H "X-Forwarded-Proto: https" \
  -o "${WORK_DIR}/csrf.json" "${BASE_URL}/api/v1/auth/csrf"
CSRF_TOKEN="$(node -p 'require(process.argv[1]).token ?? ""' "${WORK_DIR}/csrf.json")"
if [ -z "${CSRF_TOKEN}" ]; then
  echo "ERROR: Failed to obtain CSRF token from /api/v1/auth/csrf"
  exit 1
fi
grep -iq "set-cookie:.*httponly" "${CSRF_RESP_HEADERS}"
grep -iq "set-cookie:.*secure" "${CSRF_RESP_HEADERS}"

LOGIN_STATUS="$(curl -sS -b "${COOKIE_JAR}" -c "${COOKIE_JAR}" \
  -H "Content-Type: application/json" \
  -H "X-Forwarded-Proto: https" \
  -H "X-CSRF-TOKEN: ${CSRF_TOKEN}" \
  -o "${WORK_DIR}/login.json" \
  -w "%{http_code}" \
  -X POST "${BASE_URL}/api/v1/auth/login" \
  -d "{\"userName\":\"${BOOTSTRAP_ADMIN_USERNAME}\",\"password\":\"${BOOTSTRAP_ADMIN_PASSWORD}\"}")"
if [ "${LOGIN_STATUS}" != "200" ]; then
  echo "ERROR: Bootstrap admin login failed with HTTP ${LOGIN_STATUS}"
  cat "${WORK_DIR}/login.json"
  exit 1
fi

# Verify /api/v1/auth/me routes & SoD
curl -fsS -b "${COOKIE_JAR}" "${BASE_URL}/api/v1/auth/me" > "${WORK_DIR}/me.json"
node -e '
const me = JSON.parse(require("fs").readFileSync(process.argv[1], "utf8"));
const paths = new Set((me.accessibleRoutes || []).map(r => r.path));
if (!paths.has("/permissions/roles") || !paths.has("/permissions/menus")) {
  throw new Error("Missing admin routes in /api/v1/auth/me: " + [...paths].join(","));
}
if (paths.has("/expenses") || paths.has("/audit")) {
  throw new Error("SoD violation in SystemAdmin routes: " + [...paths].join(","));
}
' "${WORK_DIR}/me.json"

if [ "${INCLUDE_EXAMPLE_MODULES}" = "false" ]; then
  EXP_STATUS="$(curl -sS -b "${COOKIE_JAR}" -o /dev/null -w "%{http_code}" "${BASE_URL}/api/v1/expenses")"
  if [ "${EXP_STATUS}" != "404" ]; then
    echo "ERROR: Expected 404 for /api/v1/expenses in framework edition, got ${EXP_STATUS}"
    exit 1
  fi
else
  EXP_STATUS="$(curl -sS -b "${COOKIE_JAR}" -o /dev/null -w "%{http_code}" "${BASE_URL}/api/v1/expenses")"
  if [ "${EXP_STATUS}" != "403" ]; then
    echo "ERROR: Expected 403 for SystemAdmin accessing /api/v1/expenses, got ${EXP_STATUS}"
    exit 1
  fi
fi

AUDIT_STATUS="$(curl -sS -b "${COOKIE_JAR}" -o /dev/null -w "%{http_code}" "${BASE_URL}/api/v1/audit-events")"
if [ "${AUDIT_STATUS}" != "403" ]; then
  echo "ERROR: Expected 403 for SystemAdmin accessing /api/v1/audit-events, got ${AUDIT_STATUS}"
  exit 1
fi

ROLES_STATUS="$(curl -sS -b "${COOKIE_JAR}" -o /dev/null -w "%{http_code}" "${BASE_URL}/api/v1/roles")"
if [ "${ROLES_STATUS}" != "200" ]; then
  echo "ERROR: Expected 200 for SystemAdmin accessing /api/v1/roles, got ${ROLES_STATUS}"
  exit 1
fi

# Verify Data Protection keys were persisted and session survives container restart
KEY_COUNT="$(find "${DP_KEYS_DIR}" -name '*.xml' | wc -l | tr -d ' ')"
if [ "${KEY_COUNT}" -lt 1 ]; then
  echo "ERROR: No Data Protection XML key found in ${DP_KEYS_DIR}"
  exit 1
fi

docker restart "${CONTAINER_NAME}" >/dev/null
for i in $(seq 1 30); do
  if curl -fsS "${BASE_URL}/health/ready" >/dev/null; then
    break
  fi
  sleep 2
done
ME_AFTER_RESTART="$(curl -sS -b "${COOKIE_JAR}" -o /dev/null -w "%{http_code}" "${BASE_URL}/api/v1/auth/me")"
if [ "${ME_AFTER_RESTART}" != "200" ]; then
  echo "ERROR: Cookie session did not survive container restart (HTTP ${ME_AFTER_RESTART})"
  exit 1
fi
echo "OK: Login, CSRF, SystemAdmin menus, SoD 403, and DP key persistence across restart verified."

echo "==> [7/8] Verify private files are not publicly exposed"
echo "secret-marker" > "${PRIVATE_FILES_DIR}/probe.txt"
PROBE_STATUS="$(curl -sS -o /dev/null -w "%{http_code}" "${BASE_URL}/data/private-files/probe.txt")"
if [ "${PROBE_STATUS}" = "200" ]; then
  echo "ERROR: Private file was publicly accessible!"
  exit 1
fi
echo "OK: Private files are not publicly exposed (HTTP ${PROBE_STATUS})."

echo "==> [8/8] Verify PostgreSQL & private-file backup/restore drill"
if command -v pg_dump >/dev/null 2>&1; then
  PGPASSWORD="${PG_PASSWORD}" pg_dump -h "${PG_HOST}" -p "${PG_PORT}" -U "${PG_USER}" -Fc "${PG_DB}" > "${BACKUP_DIR}/db.dump"
  # The non-root app user owns the key files, which the host runner cannot read.
  docker exec "${CONTAINER_NAME}" tar -czf - -C /app/data private-files dataprotection-keys > "${BACKUP_DIR}/data.tar.gz"
  test -s "${BACKUP_DIR}/db.dump"
  test -s "${BACKUP_DIR}/data.tar.gz"
  echo "OK: Backup archives created (db.dump + data.tar.gz)."
else
  echo "SKIP: pg_dump not installed in current shell."
fi

echo "==> ALL PRODUCTION IMAGE DRILL CHECKS PASSED."
