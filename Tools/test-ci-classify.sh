#!/usr/bin/env bash
# Self-check for ci-classify-unity-failure.sh: one fixture log per cause.
# Prints CI_CLASSIFY_OK and exits 0 only when every fixture gets its cause.
set -u
here="$(cd "$(dirname "$0")" && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
failed=0

check() { # name expected-cause expected-infra log-text
  local log="$work/$1.log" out="$work/$1.out"
  printf '%b' "$4" > "$log"
  bash "$here/ci-classify-unity-failure.sh" "$log" "$out" "$work/$1.summary" > /dev/null
  local got
  got="$(tr '\n' ' ' < "$out")"
  if [ "$got" != "cause=$2 infra=$3 " ]; then
    echo "CI_CLASSIFY_FAIL $1 expected cause=$2 infra=$3 got $got"
    failed=1
  fi
}

check verdict verdict false 'GYMCHAOS_ROAM_ROUTE_FAILED diag\nGYMCHAOS_POLICE_FAILED reason=x\n'
check compile compile false 'Assets/Scripts/A.cs(3,1): error CS1002: ; expected\n'
check license license true 'No valid Unity Editor license found. Please activate your license.\n'
# game-ci's own last words when activation fails.
check activate license true 'Unclassified error occured while trying to activate license.
##[error]There was an error while trying to activate the Unity license.
'
check crash crash true 'Received signal SIGSEGV\nCrash!!!\n'
check nolog crash true ''
check unknown unknown false 'Loaded scene\nExiting batchmode with code 1\n'
check roam-only unknown false 'GYMCHAOS_ROAM_ROUTE_FAILED diag\n'
check suite-died crash true 'GYMCHAOS_SUITE_START Police 1/2\nGYMCHAOS_SUITE_RESULT Police exit=0 seconds=20\nGYMCHAOS_SUITE_START Visitor 2/2\n'
check suite-verdict verdict false 'GYMCHAOS_SUITE_RESULT Police exit=1 seconds=20\nGYMCHAOS_SUITE_FAIL failed=Police passed=0\n'
# A native crash while Unity exits, and the report of that run (no native lines in it).
check exit-abort crash true 'GYMCHAOS_SUITE_OK passed=7
malloc_consolidate(): unaligned fastbin chunk detected
Caught fatal signal - signo:6 code:-6
'
check exit-hang crash true 'GYMCHAOS_SUITE_RESULT Police exit=0 seconds=20
GYMCHAOS_SUITE_OK passed=1
'
check abort-verdict verdict false 'GYMCHAOS_SUITE_FAIL failed=Police passed=0
malloc_consolidate(): unaligned fastbin chunk detected
Caught fatal signal - signo:6 code:-6
'
check abort-marker verdict false 'GYMCHAOS_POLICE_FAILED reason=x
Caught fatal signal - signo:6 code:-6
'

# The artifact summary must not carry e-mail addresses.
printf 'GYMCHAOS_X_FAILED user someone@example.com\n' > "$work/mail.log"
bash "$here/ci-classify-unity-failure.sh" "$work/mail.log" "$work/mail.out" "$work/mail.summary" > /dev/null
if grep -q '@example.com' "$work/mail.summary"; then
  echo "CI_CLASSIFY_FAIL summary keeps an e-mail address"
  failed=1
fi

[ "$failed" = 0 ] && echo CI_CLASSIFY_OK
exit "$failed"
