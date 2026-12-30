#!/usr/bin/env bash
# Applies SQL files that DATABASE_URL has not recorded yet, all in one transaction.
#   apply-schema.sh                    apply pending files
#   apply-schema.sh --baseline <file>  record files that were applied by hand, without running them
# ALLOW_DESTRUCTIVE=true applies files that drop or delete. Otherwise nothing runs and needs_approval=true is reported.
set -euo pipefail
cd "$(dirname "$0")/.."
: "${DATABASE_URL:?DATABASE_URL is missing}"
[[ $DATABASE_URL != *-pooler.* ]] || { echo "Use the direct connection string, not the pooled one."; exit 1; }

sql() { psql "$DATABASE_URL" -X -q -v ON_ERROR_STOP=1 "$@"; }
# Same checksum for CRLF and LF checkouts.
checksum() { tr -d '\r' < "$1" | sha256sum | cut -d' ' -f1; }
report() { echo "needs_approval=$1" >> "${GITHUB_OUTPUT:-/dev/null}"; }

work=$(mktemp -d); trap 'rm -rf "$work"' EXIT
{
  echo "SET lock_timeout = '30s'; SET client_min_messages = warning;"
  echo "CREATE TABLE IF NOT EXISTS public.schema_history (file_name text PRIMARY KEY, checksum text NOT NULL, applied_at timestamptz NOT NULL DEFAULT now());"
  echo "LOCK TABLE public.schema_history IN EXCLUSIVE MODE;"
} > "$work/run.sql"
record() { echo "INSERT INTO public.schema_history (file_name, checksum) VALUES ('$1', '$(checksum "$1")');" >> "$work/run.sql"; }
valid_name() { [[ $1 =~ ^docs/database-(schema|seed)/[a-z0-9_/-]+\.sql$ ]] || { echo "Invalid file name: $1"; exit 1; }; }

if [[ ${1:-} == --baseline ]]; then
  shift; [[ $# -gt 0 ]] || { echo "List the files to record."; exit 1; }
  for file; do valid_name "$file"; record "$file"; done
  sql --single-transaction -f "$work/run.sql"
  printf 'Recorded: %s\n' "$@"; exit 0
fi

exists=$(sql -tA -c "SELECT to_regclass('public.schema_history') IS NOT NULL")
: > "$work/applied"
[[ $exists != t ]] || sql -tA -F ' ' -c "SELECT file_name, checksum FROM public.schema_history" > "$work/applied"

# Schema first, then seed, each ordered by file name whatever the folder.
: > "$work/files"
for folder in schema seed; do
  find "docs/database-$folder" -name '*.sql' | awk -F/ '{ print $NF "\t" $0 }' | LC_ALL=C sort | cut -f2 >> "$work/files"
done

pending=(); destructive=()
while IFS= read -r file; do
  valid_name "$file"
  old=$(awk -v f="$file" '$1 == f { print $2 }' "$work/applied")
  if [[ -n $old ]]; then
    [[ $old == "$(checksum "$file")" ]] || { echo "Changed after it was applied: $file"; exit 1; }
    continue
  fi
  # Triggers that forbid TRUNCATE are not destructive.
  text=$(sed -E 's/--.*//; s/\bor +truncate\b//Ig' "$file" | tr '\r\n' '  ')
  # A commit inside a file would break the all-or-nothing transaction.
  if grep -qiE '(^|;) *(commit|rollback|begin|(start|end) +transaction)( +(work|transaction))? *;' <<< "$text"; then
    echo "Remove transaction commands from $file"; exit 1
  fi
  if grep -qiE '\bdrop\b|\btruncate\b|\bdelete +from\b' <<< "$text"; then destructive+=("$file"); fi
  pending+=("$file")
  # The blank line ends the last line of a file that has no final newline.
  { echo "\\echo $file"; cat "$file"; printf '\n;\n'; } >> "$work/run.sql"
  record "$file"
done < "$work/files"

if [[ ${#pending[@]} -eq 0 ]]; then echo "Nothing to apply."; report false; exit 0; fi
if [[ ${#destructive[@]} -gt 0 && ${ALLOW_DESTRUCTIVE:-false} != true ]]; then
  printf 'Needs approval, may lose data: %s\n' "${destructive[@]}"; report true; exit 0
fi
sql --single-transaction -f "$work/run.sql"
echo "Applied ${#pending[@]} file(s)."; report false
