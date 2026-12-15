#!/usr/bin/env bash
# Fires N concurrent, identical booking requests at one or more running API instances and checks
# that exactly one of them succeeds (201) and every other one is rejected.
#
# Usage: scripts/concurrency-test.sh [options]
#   --urls URL[,URL]     API base URLs; requests are spread round-robin   (env BASE_URLS, default http://localhost:5069)
#   --room ID            room id                                         (env ROOM_ID,   default 1, a free room)
#   --start ISO          interval start, UTC                             (env START,     default a random future hour)
#   --end ISO            interval end, UTC                               (env END,       default START + 1 hour)
#   -n, --requests N     number of concurrent requests                   (env REQUESTS,  default 100)
#   --email EMAIL        user to book as                                 (env EMAIL,     default user1@test.com)
#   --password PASSWORD                                                  (env PASSWORD,  default User123!)
#   --amount AMOUNT      offered amount, required for a paid room        (env AMOUNT)
#   --currency CODE      currency of the amount                          (env CURRENCY)
#   --check-db           also query the docker-compose database for overlapping active bookings in the room
#   -h, --help
#
# Exit status: 0 if exactly one request got 201 (and, with --check-db, the room has no overlapping
# active bookings), 1 otherwise, 2 for usage or setup errors.
#
# Needs bash, curl, and GNU or BSD date; --check-db also needs docker compose.

set -euo pipefail

BASE_URLS=${BASE_URLS:-http://localhost:5069}
ROOM_ID=${ROOM_ID:-1}
START=${START:-}
END=${END:-}
REQUESTS=${REQUESTS:-100}
EMAIL=${EMAIL:-user1@test.com}
PASSWORD=${PASSWORD:-User123!}
AMOUNT=${AMOUNT:-}
CURRENCY=${CURRENCY:-}
CHECK_DB=false

SCRIPT_DIR=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
REPO_ROOT=$(dirname "$SCRIPT_DIR")

usage() { sed -n '2,20p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; }
fail() { echo "error: $*" >&2; exit 2; }

while [[ $# -gt 0 ]]; do
  case $1 in
    --urls) BASE_URLS=$2; shift 2 ;;
    --room) ROOM_ID=$2; shift 2 ;;
    --start) START=$2; shift 2 ;;
    --end) END=$2; shift 2 ;;
    -n|--requests) REQUESTS=$2; shift 2 ;;
    --email) EMAIL=$2; shift 2 ;;
    --password) PASSWORD=$2; shift 2 ;;
    --amount) AMOUNT=$2; shift 2 ;;
    --currency) CURRENCY=$2; shift 2 ;;
    --check-db) CHECK_DB=true; shift ;;
    -h|--help) usage; exit 0 ;;
    *) usage >&2; fail "unknown option: $1" ;;
  esac
done

[[ $REQUESTS =~ ^[1-9][0-9]*$ ]] || fail "--requests must be a positive integer"
[[ $ROOM_ID =~ ^[1-9][0-9]*$ ]] || fail "--room must be a positive integer"
[[ -z $AMOUNT && -z $CURRENCY || -n $AMOUNT && -n $CURRENCY ]] || fail "--amount and --currency go together"
[[ -z $AMOUNT || $AMOUNT =~ ^[0-9]+(\.[0-9]+)?$ ]] || fail "--amount must be a number, for example 50 or 49.90"

# Escapes a value for use inside a JSON string: backslashes first, then double quotes.
json_escape() { local value=${1//\\/\\\\}; printf '%s' "${value//\"/\\\"}"; }

# Formats a Unix time as ISO-8601 UTC with GNU date, falling back to BSD date.
iso_utc() { date -u -d "@$1" +%Y-%m-%dT%H:%M:%SZ 2>/dev/null || date -u -r "$1" +%Y-%m-%dT%H:%M:%SZ; }

# A random whole hour between 2040 and 2049, so repeated runs do not collide with earlier bookings.
if [[ -z $START ]]; then
  start_epoch=$(( 2208988800 + (RANDOM * 32768 + RANDOM) % (10 * 365 * 24) * 3600 ))
  START=$(iso_utc "$start_epoch")
  [[ -z $END ]] && END=$(iso_utc $(( start_epoch + 3600 )))
fi
[[ -n $END ]] || fail "--end is required when --start is given"

IFS=',' read -r -a URLS <<< "$BASE_URLS"
for i in "${!URLS[@]}"; do URLS[i]=${URLS[i]%/}; done

WORK_DIR=$(mktemp -d)
trap 'rm -rf "$WORK_DIR"' EXIT

# --- Log in once; the token is accepted by every instance that shares the signing key. ---
login_body=$(printf '{"email":"%s","password":"%s"}' "$(json_escape "$EMAIL")" "$(json_escape "$PASSWORD")")
login_response=$(curl -sS --max-time 10 -X POST "${URLS[0]}/api/auth/login" \
  -H 'Content-Type: application/json' -d "$login_body") || fail "cannot reach ${URLS[0]}"
TOKEN=$(printf '%s' "$login_response" | sed -n 's/.*"accessToken":"\([^"]*\)".*/\1/p')
[[ -n $TOKEN ]] || fail "login failed: $login_response"

payment_fields=""
[[ -n $AMOUNT ]] && payment_fields=$(printf ',"amount":%s,"currency":"%s"' "$AMOUNT" "$(json_escape "$CURRENCY")")

echo "Booking room $ROOM_ID for $START – $END with $REQUESTS concurrent requests to: ${URLS[*]}"

# --- Fire all requests at once: each one waits for the gate file, then posts. ---
GATE="$WORK_DIR/gate"
for (( i = 0; i < REQUESTS; i++ )); do
  url=${URLS[i % ${#URLS[@]}]}
  body=$(printf '{"roomId":%s,"title":"Concurrency test %s","start":"%s","end":"%s"%s}' \
    "$ROOM_ID" "$i" "$(json_escape "$START")" "$(json_escape "$END")" "$payment_fields")
  (
    while [[ ! -e $GATE ]]; do sleep 0.01; done
    code=$(curl -s -o /dev/null -w '%{http_code}' --max-time 30 -X POST "$url/api/bookings" \
      -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' -d "$body") || true
    printf '%s %s\n' "$url" "${code:-000}" > "$WORK_DIR/result.$i"
  ) &
done
touch "$GATE"
wait

# --- Summary ---
summarize() { sort | uniq -c | awk '{printf "%s%s: %s", sep, $2, $1; sep=", "} END {print ""}'; }

echo "Status codes: $(cat "$WORK_DIR"/result.* | awk '{print $2}' | summarize)"
if [[ ${#URLS[@]} -gt 1 ]]; then
  for url in "${URLS[@]}"; do
    echo "  $url -> $(cat "$WORK_DIR"/result.* | awk -v u="$url" '$1 == u {print $2}' | summarize)"
  done
fi

created=$(cat "$WORK_DIR"/result.* | awk '$2 == 201' | wc -l | tr -d ' ')
status=0
if [[ $created -eq 1 ]]; then
  echo "OK: exactly one request succeeded."
else
  echo "FAIL: expected exactly one 201, got $created." >&2
  status=1
fi

# --- Optional database check: no two active bookings of the room overlap. ---
if [[ $CHECK_DB == true ]]; then
  # Active, as the API defines it: Confirmed, or PendingPayment whose payment window is still open.
  sql=$(cat <<SQL
SELECT
  (SELECT count(*)
     FROM bookings a
     JOIN bookings b
       ON a."RoomId" = b."RoomId" AND a."Id" < b."Id"
      AND tstzrange(a."Start", a."End", '[)') && tstzrange(b."Start", b."End", '[)')
    WHERE a."RoomId" = $ROOM_ID
      AND (a."Status" = 'Confirmed' OR (a."Status" = 'PendingPayment' AND a."PaymentExpiresAt" > now()))
      AND (b."Status" = 'Confirmed' OR (b."Status" = 'PendingPayment' AND b."PaymentExpiresAt" > now()))),
  (SELECT count(*)
     FROM bookings
    WHERE "RoomId" = $ROOM_ID
      AND ("Status" = 'Confirmed' OR ("Status" = 'PendingPayment' AND "PaymentExpiresAt" > now()))
      AND "Start" < '$END' AND '$START' < "End");
SQL
)

  result=$(docker compose -f "$REPO_ROOT/docker-compose.yml" exec -T postgres \
    psql -U "${POSTGRES_USER:-meetingrooms}" -d "${POSTGRES_DB:-meetingrooms}" -tA -F ' ' -c "$sql") \
    || fail "database check failed (see the psql error above; the database runs with 'docker compose up -d')"
  read -r overlaps in_interval <<< "$result"

  echo "Database: $overlaps overlapping pairs of active bookings in room $ROOM_ID, $in_interval active booking(s) in the interval."
  if [[ $overlaps -ne 0 || $in_interval -ne 1 ]]; then
    echo "FAIL: the database does not hold exactly one active booking for the interval." >&2
    status=1
  fi
fi

exit $status
