#!/usr/bin/env bash
# Classifies a failed game-ci unity-builder step from a Unity log or from the
# suite report (GYMCHAOS_SUITE_REPORT; in CI the Unity log only reaches the step
# output, so the workflow passes the report).
# Appends to the file named by $2 (default: $GITHUB_OUTPUT):
#   cause=verdict   a verifier verdict (GYMCHAOS_*_FAIL*)       infra=false
#   cause=compile   a C# compile error (error CS....)           infra=false
#   cause=license   Unity reports no valid license / activation  infra=true
#   cause=crash     Unity crashed, wrote no log, the suite never infra=true
#                   reported its verdict, or it passed and Unity
#                   then died or hung on exit
#   cause=unknown   none of the above                            infra=false
# Only infra=true is retried; an unknown failure fails the job so it gets read.
# Writes a short summary (markers, errors, exceptions, license and crash lines,
# e-mail addresses redacted) to $3 (default: unity-ci-summary.log) for the
# artifact; the full log stays where it is.
set -u
log="${1:-unity-ci.log}"
out="${2:-${GITHUB_OUTPUT:-/dev/stdout}}"
summary="${3:-unity-ci-summary.log}"

verdict='GYMCHAOS_[A-Z0-9_]*FAIL'
license='No valid Unity (Editor )?license|[Ll]icen[sc]e (activation|is not|has expired|could not)|[Aa]ctivation (failed|of the license)|machine binding|trying to activate (the Unity )?license|LICENSE SYSTEM.*[Ee]rror'
crash='Crash!!!|Segmentation fault|SIGSEGV|SIGABRT|Aborted \(core dumped\)|Native Crash Reporting|exited with code 13[49]|Caught fatal signal|malloc_consolidate|signo:6'

has() { grep -aqE "$1" "$log"; }

if [ ! -s "$log" ]; then
  cause=crash
elif grep -aE "$verdict" "$log" | grep -qav 'GYMCHAOS_ROAM_ROUTE_FAILED'; then
  cause=verdict  # GYMCHAOS_ROAM_ROUTE_FAILED is a diagnostic warning, not a verdict.
elif has 'error CS[0-9]+'; then
  cause=compile
elif has "$license"; then
  cause=license
elif has "$crash"; then
  cause=crash
elif has 'GYMCHAOS_SUITE_START' && ! has 'GYMCHAOS_SUITE_(OK|FAIL)'; then
  cause=crash
elif has 'GYMCHAOS_SUITE_OK'; then
  cause=crash  # every verifier passed, so the step failed because Unity died or hung on exit.
else
  cause=unknown
fi

case "$cause" in
  license|crash) infra=true ;;
  *) infra=false ;;
esac

if [ -s "$log" ]; then
  grep -aE "GYMCHAOS_|error CS[0-9]+|Exception|$license|$crash" "$log" | head -n 400 |
    sed -E 's/[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}/<email>/g' > "$summary"
else
  echo "no Unity log written" > "$summary"
fi

echo "Unity failure classified: cause=$cause infra=$infra"
grep -aE "$verdict|error CS[0-9]+" "$summary" | grep -av 'GYMCHAOS_ROAM_ROUTE_FAILED' | head -5
{
  echo "cause=$cause"
  echo "infra=$infra"
} >> "$out"
