#!/usr/bin/env bash
# Runs the backup every night at 03:15. A failed night is reported in the log and tried again the next night.
set -u
trap 'exit 0' TERM INT
while true; do
  now=$(date +%s)
  next=$(date -d "today 03:15" +%s)
  if [ "$next" -le "$now" ]; then next=$(date -d "tomorrow 03:15" +%s); fi
  sleep $((next - now)) &
  wait $!
  backup.sh || echo "BACKUP FAILED $(date -Is)" >&2
done
