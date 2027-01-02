# Setting up the server: an old computer at home

How an old desktop computer was turned into the server for this app. This page covers the machine itself; running the application on it is described in [deployment.md](deployment.md).

Nothing secret belongs here. Replace `<user>`, `<server-name>`, `<server-ip>`, `<router-ip>`, `<interface>` and `<mac>` with your own values.

## Progress

- [x] Hardware checked
- [x] Ubuntu Server installed on an encrypted disk
- [x] System updated, SSH working
- [x] Disk unlock over SSH
- [x] Fixed IP address
- [x] Docker installed
- [x] Tailscale and public address
- [x] App started
- [x] SSH accepts keys only
- [ ] Real first admin created
- [x] Backups copied off the server
- [x] Backup restored once as a test
- [x] Android app connected to the server

## 1. Hardware

| Part | Model |
|---|---|
| Motherboard | ASRock Z77 Extreme4 (firmware P1.20) |
| Processor | Intel Core i3-2120, 3.30 GHz |
| Memory | 4 GB DDR3 |
| Disk | Toshiba DT01ACA100, 1 TB HDD |
| Network | Broadcom BCM57781, gigabit |

This is enough for one club: PostgreSQL, the API and a nightly backup.

## 2. Installation

1. Download the Ubuntu Server 24.04 LTS image and write it to a USB stick with [Rufus](https://rufus.ie).
2. Boot from the stick (F11 opens the boot menu on this board) and pick the entry that starts with `UEFI:`.
3. Choose **Use an entire disk** with LVM and **Encrypt the LVM group with LUKS**. This erases the disk. Keep the passphrase safe: without it the data is gone.
4. On the storage summary, give `ubuntu-lv` the full size (the default leaves most of the disk unused).
5. Tick **Install OpenSSH server**. Skip Ubuntu Pro and the featured snaps.
6. Reboot and remove the stick.

The network cable has to reach the router (directly or through a switch).

Then, from another computer on the same network:

```bash
ssh <user>@<server-ip>
sudo apt update && sudo apt upgrade -y
```

## 3. Unlocking the disk over SSH

With an encrypted disk the computer stops at every start and waits for the passphrase. A small SSH server (dropbear) inside the initramfs lets you type it from another computer, so no monitor is needed.

On your own computer (PowerShell):

```powershell
ssh-keygen -t ed25519
type $env:USERPROFILE\.ssh\id_ed25519.pub | ssh <user>@<server-ip> "cat > key.pub"
```

On the server:

```bash
sudo apt install -y dropbear-initramfs
sudo cp ~/key.pub /etc/dropbear/initramfs/authorized_keys
echo 'DROPBEAR_OPTIONS="-p 2222 -s -j -k -c cryptroot-unlock"' | sudo tee -a /etc/dropbear/initramfs/dropbear.conf
printf 'broadcom\ntg3\n' | sudo tee -a /etc/initramfs-tools/modules
sudo update-initramfs -u
```

The options mean: port 2222, keys only, no port forwarding, and the session can only unlock the disk. The two modules are the drivers for this network card.

After a restart:

```powershell
ssh -p 2222 root@<server-ip>
```

This works only from the local network. The port is not opened to the internet.

## 4. Fixed IP address

The router handed out a different address at different starts, so the address is set on the server, both for the running system and for the boot stage. Pick a free address outside the router's DHCP range. Find the interface name with `ip a`.

`/etc/netplan/99-static.yaml`:

```yaml
network:
  version: 2
  ethernets:
    <interface>:
      dhcp4: false
      addresses: [<server-ip>/24]
      routes:
        - to: default
          via: <router-ip>
      nameservers:
        addresses: [<router-ip>, 1.1.1.1]
```

```bash
sudo chmod 600 /etc/netplan/99-static.yaml
sudo netplan generate
echo 'IP=<server-ip>::<router-ip>:255.255.255.0:<server-name>:<interface>:off' | sudo tee /etc/initramfs-tools/conf.d/ip
sudo update-initramfs -u
sudo reboot
```

`netplan generate` may warn that a file under `/run/netplan` is too open. That file is temporary, created at boot.

## 5. Docker

Install Docker Engine and the compose plugin from [Docker's Ubuntu repository](https://docs.docker.com/engine/install/ubuntu/), then check:

```bash
sudo docker run --rm hello-world
sudo docker compose version
```

The installer had given the root volume only about 100 GB. Grow it to the whole disk (works while the system is running):

```bash
sudo lvextend -r -l +100%FREE /dev/ubuntu-vg/ubuntu-lv
df -h /
```

## 6. Public address with Tailscale Funnel

```bash
curl -fsSL https://tailscale.com/install.sh | sh
sudo tailscale up
sudo tailscale funnel --bg 8080
sudo tailscale funnel status
```

In the admin console turn on HTTPS certificates and Funnel when asked, and disable key expiry for the server. No port is opened on the router, and only the application is reachable from the internet.

## 7. Starting the application

```bash
git clone https://github.com/JosipGresl/Ultimate-Fight-Club-X.git
cd Ultimate-Fight-Club-X/deploy
cp .env.example .env
chmod 600 .env
sed -i "s|^DOMAIN=.*|DOMAIN=<domain>|" .env
sed -i "s|^DB_PASSWORD=.*|DB_PASSWORD=$(openssl rand -hex 24)|" .env
sed -i "s|^JWT_SIGNING_KEY=.*|JWT_SIGNING_KEY=$(openssl rand -hex 48)|" .env
sed -i "s|^SCAN_KEY=.*|SCAN_KEY=$(openssl rand -base64 32)|" .env
sed -i "s|^BACKUP_PASSPHRASE=.*|BACKUP_PASSPHRASE=$(openssl rand -hex 32)|" .env
sudo docker compose up -d --build
sudo docker compose ps
curl http://localhost:8080/health
```

`<domain>` is the name Tailscale printed, without `https://`. Keep a copy of `SCAN_KEY` and `BACKUP_PASSPHRASE` away from the server: without them scans and backups cannot be read.

Then open `https://<domain>/health` from a phone on mobile data.

### Trying it with fictional data

Only for testing. Run in `deploy`, once, on an empty database:

```bash
sudo docker compose exec -T db psql -U ufcx -d ufcx -v ON_ERROR_STOP=1 < ../docs/database/demo-data.sql
sudo docker compose run --rm migrate reset-admin --email admin@example.test
```

The second command prints a temporary password. The other demo accounts have no usable password until their hash is copied from the demo admin:

```bash
sudo docker compose exec db psql -U ufcx -d ufcx -c "UPDATE app_users SET password_hash = (SELECT password_hash FROM app_users WHERE email = 'admin@example.test') WHERE password_hash LIKE 'DEMO-%';"
```

Delete the database before real data goes in.

## 8. SSH with keys only

The public key made in section 3 is also used for the normal login:

```bash
mkdir -p ~/.ssh && cat ~/key.pub >> ~/.ssh/authorized_keys
chmod 700 ~/.ssh && chmod 600 ~/.ssh/authorized_keys
```

Check in a second window that `ssh <user>@<server-ip>` works with the key, and only then:

```bash
printf 'PasswordAuthentication no\nKbdInteractiveAuthentication no\n' | sudo tee /etc/ssh/sshd_config.d/00-keys-only.conf
sudo sshd -t && sudo systemctl restart ssh
```

`ssh -o PubkeyAuthentication=no <user>@<server-ip>` should now answer `Permission denied (publickey)`. Without the key, get in with a monitor and keyboard.

## 9. Backups off the server

The `backup` container writes encrypted backups into `deploy/backups` every night (see [deployment.md](deployment.md)). A second computer on the home network fetches a copy.

The files belong to root, so a nightly job on the server makes a copy that `<user>` can read. Run this once:

```bash
echo '30 3 * * * root rsync -a --delete --chown=<user>:<user> --chmod=D700,F600 /home/<user>/Ultimate-Fight-Club-X/deploy/backups/ /home/<user>/backup-copy/' | sudo tee /etc/cron.d/ufcx-backup-copy
```

The copy first appears after the next run.

On the Windows computer, make a separate key for this job. Leave its passphrase empty, because nobody is there to type it:

```powershell
ssh-keygen -t ed25519 -f "$HOME\.ssh\ufcx_backup"
```

A key without a passphrase must not be able to do anything else, so on the server it is allowed one command only, which sends the encrypted backups:

```powershell
$line = 'restrict,command="tar -C /home/<user>/backup-copy -c ." ' + (Get-Content "$HOME\.ssh\ufcx_backup.pub")
$line | ssh <user>@<server-ip> "tr -d '\r' >> ~/.ssh/authorized_keys"
```

Then a scheduled task fetches them every day:

```powershell
mkdir "$HOME\UFCX-backup"
$a = New-ScheduledTaskAction -Execute "cmd.exe" -Argument "/c ssh -i %USERPROFILE%\.ssh\ufcx_backup -o IdentitiesOnly=yes -o BatchMode=yes <user>@<server-ip> > %USERPROFILE%\UFCX-backup\new.tar && move /y %USERPROFILE%\UFCX-backup\new.tar %USERPROFILE%\UFCX-backup\backup.tar"
$t = New-ScheduledTaskTrigger -Daily -At 12:00
$s = New-ScheduledTaskSettingsSet -StartWhenAvailable
Register-ScheduledTask -TaskName "UFCX backup" -Action $a -Trigger $t -Settings $s
```

Check it:

```powershell
Start-ScheduledTask -TaskName "UFCX backup"
Start-Sleep 10
tar -tf "$HOME\UFCX-backup\backup.tar"
```

Keep `BACKUP_PASSPHRASE` and `SCAN_KEY` away from both computers' backup folders; without them the copies are useless.

### Test the restore

Change something in the app, then on the server, in `deploy`, restore a backup made before the change. The value after `restore.sh` is the date and time from the file name:

```bash
sudo docker compose stop api
sudo docker compose exec backup restore.sh <date_time>
sudo docker compose start api
```

The change is gone if the restore worked.

## Problems and fixes

### No network in the installer

The installer showed `not connected`. The cause was the cabling: the computer is far from the router.

### "UEFI Defaults have been loaded", then "Select proper Boot device"

The firmware settings were reset, so the computer stopped and waited for F1. After that the disk did not boot: the `ubuntu` UEFI boot entry was gone (most likely removed by the reset). The system on the disk was intact.

Fix: start from the installer stick in UEFI mode, **do not continue the installation**, open a shell (Ctrl+Alt+F2 on the language screen) and add the entry again. Check with `lsblk` which disk and partition hold the EFI system (here `sda`, partition 1).

```bash
sudo apt update && sudo apt install -y efibootmgr
sudo efibootmgr -c -d /dev/sda -p 1 -L ubuntu -l '\EFI\ubuntu\shimx64.efi'
sudo reboot
```

### SSH on port 2222 timed out

The boot stage had received a different address than the running system. Fixed by section 4.

### Power cycling, debug codes 53 and 55

The computer started switching off and on by itself. The board's debug display showed `55` (no memory installed) and `53` (no usable memory). After reseating the memory module it passed the self-test again (`d7` means only that no keyboard was found). A poor memory contact is the likely cause.

### "CMOS Date/Time Not Set" and settings reset again

Set the date and time in the firmware. If it keeps happening, the CR2032 battery is empty.

### The public address timed out, certificate error 429

`https://<domain>` hung during the TLS handshake although `/health` answered locally. `sudo tailscale cert <domain>` (run it in `/tmp`, it writes a private key into the current folder) returned `429 Too Many Requests`. Waiting several hours without retrying solved it.

### The backup task got "Permission denied (publickey)"

With `BatchMode=yes`, SSH cannot ask for a passphrase. The key used by the task must have none, and its public half must be in `authorized_keys` on the server.

## Still to check

- Disk health: `sudo apt install smartmontools && sudo smartctl -H -A /dev/sda`.
- Run a memory test (memtest86+).
