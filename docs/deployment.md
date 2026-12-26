# Running the server

Everything runs in Docker on one computer: PostgreSQL, the API, a nightly encrypted backup and, depending on where the computer is, something that gives it a public `https://` address.

| | Cloud VM with a public address | Computer at home, own domain | Computer at home, no domain |
|---|---|---|---|
| Public address by | Caddy | Cloudflare Tunnel | Tailscale Funnel |
| Start with | `--profile caddy` | `--profile tunnel` | no profile |
| Open ports needed | 80 and 443 | none | none |
| Address | your domain | your domain | `computer.your-tailnet.ts.net` |

## Before you start

- A 64-bit Linux (Ubuntu Server 24.04 is what this was written for) on an **encrypted disk**.
- Automatic updates: `sudo apt install unattended-upgrades`.
- [Docker Engine](https://docs.docker.com/engine/install/ubuntu/) with the compose plugin.
- `git clone https://github.com/JosipGresl/Ultimate-Fight-Club-X.git && cd Ultimate-Fight-Club-X/deploy`

## Secrets

    cp .env.example .env
    chmod 600 .env

Fill in every value with the command written above it, and **save a copy in a password manager**. A server can be replaced; `SCAN_KEY` and `BACKUP_PASSPHRASE` cannot.

## Start

    docker compose --profile caddy up -d --build     # or --profile tunnel, or no profile
    docker compose ps
    docker compose logs migrate

The first start creates the tables. Then make the first administrator (this works only while there is none):

    docker compose run --rm migrate create-admin --email you@example.hr --name "Your Name" --club "Ultimate Fight Club X"

It prints a temporary password once. The app asks for a new one at the first sign-in.

### Public address

- **Caddy:** point the domain (an A record) to the server and open ports 80 and 443 in the firewall *and* in the cloud provider's network settings. The certificate comes by itself.
- **Cloudflare Tunnel:** in the Cloudflare dashboard create a tunnel, copy its token to `TUNNEL_TOKEN`, and add a public hostname with the service `http://api:8080`.
- **Tailscale Funnel:** install Tailscale on the host, enable HTTPS and Funnel for the tailnet, run `sudo tailscale funnel --bg 8080`, and put the name it prints (without `https://`) into `DOMAIN`.

### Check that it is right

1. `https://<DOMAIN>/health` answers `{"status":"ok"}`.
2. Sign in with a wrong password from a phone on mobile data, then look at the address that was logged. It must be the phone's public address, not one that starts with `172.30.`:

       docker compose exec db psql -U ufcx -d ufcx -c "SELECT occurred_at, action, ip_address FROM audit_log ORDER BY id DESC LIMIT 5"

   If it starts with `172.30.`, all users count as one caller and a few wrong passwords would block everybody.

## E-mail

Off by default. To switch it on, set `EMAIL_MODE=smtp` and the other `EMAIL_` values in `.env`, then `docker compose up -d`. Reminders and other notices are then sent to the account's address, and an invitation code is sent as soon as an admin creates or approves it. Notices older than three days are never sent.

The API container sits on the `edge` network, so it can reach the mail server.

**Trying it without a mail account (development only):** set the mode to `folder` and every message is written to `UfcX.Api/App_Data/mail/` as an `.eml` file:

    dotnet user-secrets set "Email:Mode" "folder" --project UfcX.Api
    dotnet user-secrets set "Email:From" "klub@example.test" --project UfcX.Api

## The Android app

    dotnet publish "Ultimate Fight Club X.csproj" -f net10.0-android -c Release -p:ServerUrl=https://<DOMAIN> -p:AndroidKeyStore=true -p:AndroidSigningKeyStore=<path to ufcx.keystore> -p:AndroidSigningKeyAlias=ufcx -p:AndroidSigningKeyPass=env:UFCX_KEY_PASS -p:AndroidSigningStorePass=env:UFCX_KEY_PASS

Raise `ApplicationVersion` in the project file for every release, or phones refuse the update. Keep the keystore and its password safe: without them no update can ever be installed over the old app.

## Backups

Every night at 03:15 the `backup` container writes the database and the scans into `deploy/backups`, encrypted, and deletes those older than `BACKUP_KEEP_DAYS`. **Copy the folder to another place regularly** (another computer, a USB disk, cloud storage). A backup on the same disk does not survive that disk.

    docker compose exec backup backup.sh          # one right now
    docker compose logs backup | tail             # did last night work?

Restoring replaces the database and puts the scans back:

    docker compose stop api
    docker compose exec backup restore.sh 2026-12-22_031500
    docker compose start api

Try it once before real data goes in, and then every few months. After a restore, repeat any anonymisation done after that backup was made.

## Updating

    docker compose exec backup backup.sh
    git pull
    docker compose --profile caddy up -d --build

## When something is wrong

| | |
|---|---|
| The API does not start | `docker compose logs migrate api`: a missing secret is named there |
| An admin lost the password | `docker compose run --rm migrate reset-admin --email you@example.hr` |
| Every request answers 400 | `DOMAIN` is not the name people really use |
| Is it up? | A free monitor (for example UptimeRobot) that opens `/health` every five minutes |
