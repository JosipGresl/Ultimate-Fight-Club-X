#!/usr/bin/env bash
# Puts a backup back:  restore.sh 2026-12-22_031500
# REPLACES the database. Scans from the backup are put back; newer files stay on the disk, but nothing points to them.
# Stop the API first (docs/deployment.md). Nothing is written to the disk unencrypted.
set -euo pipefail

in=${BACKUP_DIR:-/backups}
files=${FILES_DIR:-/files}
stamp=${1:?which backup? for example 2026-12-22_031500}
: "${BACKUP_PASSPHRASE:?BACKUP_PASSPHRASE is not set}"

decrypt() { openssl enc -d -aes-256-cbc -pbkdf2 -iter 600000 -pass env:BACKUP_PASSPHRASE -in "$1"; }

# Both files are read to the end before anything is replaced: the sums, the password and the content must be right.
(cd "$in" && sha256sum --check --quiet "sums-$stamp.txt")
decrypt "$in/db-$stamp.enc" | pg_restore --file=/dev/null
decrypt "$in/files-$stamp.enc" | tar -tz > /dev/null

# One transaction: either the whole database is replaced or nothing is.
decrypt "$in/db-$stamp.enc" |
  pg_restore --clean --if-exists --no-owner --single-transaction --exit-on-error --dbname="${PGDATABASE:?}"
decrypt "$in/files-$stamp.enc" | tar -C "$files" -xzp
echo "restore $stamp ok"
