#!/usr/bin/env bash
# One backup: the database and the scans, each encrypted (AES-256) before it touches the disk.
set -euo pipefail

out=${BACKUP_DIR:-/backups}
files=${FILES_DIR:-/files}
stamp=$(date +%Y-%m-%d_%H%M%S)
: "${BACKUP_PASSPHRASE:?BACKUP_PASSPHRASE is not set}"

encrypt() { openssl enc -aes-256-cbc -pbkdf2 -iter 600000 -salt -pass env:BACKUP_PASSPHRASE; }

umask 077
mkdir -p "$out"

# Written under a fixed name first, so a half-finished file never looks like a good backup; the next run writes over it.
# The database goes first: a scan uploaded in between is then an extra file, never a missing one.
pg_dump --format=custom --no-owner | encrypt > "$out/unfinished-db"
tar -C "$files" -cz . | encrypt > "$out/unfinished-files"
mv "$out/unfinished-db" "$out/db-$stamp.enc"
mv "$out/unfinished-files" "$out/files-$stamp.enc"
(cd "$out" && sha256sum "db-$stamp.enc" "files-$stamp.enc" > "sums-$stamp.txt")

# Old ones go only after a new one was made, so a broken backup never empties the folder.
find "$out" -maxdepth 1 -type f \( -name 'db-*.enc' -o -name 'files-*.enc' -o -name 'sums-*.txt' \) \
  -mtime +"${BACKUP_KEEP_DAYS:-14}" -delete

echo "backup $stamp ok: $(du -h "$out/db-$stamp.enc" | cut -f1) database, $(du -h "$out/files-$stamp.enc" | cut -f1) scans"
