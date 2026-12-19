# 5. Sync between PCs

The **VailITNotes Sync Service** is a small Windows service you run on one PC (or a server).
VailITNotes on each of your PCs connects to it and keeps the notes you choose the same everywhere.

* **The service cannot read your notes.** Each PC encrypts a note with your *sync passphrase*
  before sending it. The service only stores and passes on encrypted data. Someone who copies the
  service's files, or the PC it runs on, still cannot read the notes.
* **You choose which notes are synced.** Each note is either *Synced* or *Local only*, and you can
  change that at any time. New notes are synced by default (you can change this in Settings).
* **Changes are combined.** If you edit the same note on two PCs, edits to different lines are
  merged automatically. If both PCs changed the same lines, VailITNotes shows both versions side by
  side with a suggested result, which you can accept or change.
* **Live updates.** When a note changes on one PC, the others are told at once and update an open
  note in place. A message in the status bar says what changed and on which PC.
* **Works offline.** Edits made while a PC cannot reach the service are kept and sent when it can.

## 5.1 Set up the service (on one PC)

Pick a PC that is usually on. It can be one of the PCs you write notes on.

```powershell
# In PowerShell, from the VailITNotes folder (needs the .NET 10 SDK to build)
.\scripts\Build-VailITNotesSync.ps1

# In PowerShell opened with "Run as administrator"
.\scripts\Install-VailITNotesSync.ps1
```

If you have the ready-built download, unzip it, open PowerShell as administrator in the unzipped
folder and run only the install step:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\Install-VailITNotesSync.ps1
```

(*-ExecutionPolicy Bypass* lets Windows run a script downloaded from the internet, this one time.)
The *standalone* download has .NET inside. The *small* one needs the ASP.NET Core Runtime 10:
`winget install Microsoft.DotNet.AspNetCore.10`.

The install script installs the `VailITNotesSync` Windows service (it starts with Windows, runs as
the low-privilege LOCAL SERVICE account, and restarts itself if it stops), opens TCP port **5443**
in Windows Firewall for private and domain networks, and then shows:

* the **addresses** your PCs can use, such as `https://OFFICE-PC:5443`;
* the **certificate fingerprint**, which your PCs show the first time they connect;
* the **setup code** (such as `7KQ4-M2XD`), needed once, by the first PC.

You can see these again at any time (as administrator):

```powershell
& "C:\Program Files\VailITNotes Sync\VailITNotes.SyncService.exe" fingerprint
& "C:\Program Files\VailITNotes Sync\VailITNotes.SyncService.exe" setup-code
```

> **Firewall:** the rule is only for networks Windows calls *Private* or *Domain*. If your home
> network is set to *Public*, change it in *Settings > Network & internet > (your network) >
> Network profile type: Private*, or install with `-AllowPublicNetworks`.

To try the service without installing it, run `publish-sync\VailITNotes.SyncService.exe` in an
administrator console window; it shows the setup code and fingerprint, and Ctrl+C stops it. (It
keeps its data in the same place as the installed service, so run only one of them at a time.)

## 5.2 Connect your PCs

**First PC:** in VailITNotes choose *Tools > Sync*, then:

1. choose **Create: this is the first PC to use a new sync service**;
2. enter the **service address** (the PC name is enough: `OFFICE-PC` means `https://OFFICE-PC:5443`);
3. enter the **setup code**;
4. choose a **sync passphrase** and type it twice. Use a long phrase of several words. Every PC
   needs it, so keep it somewhere safe (a password manager). **It cannot be recovered:** without
   it, no PC can read the synced notes. It can be different from your vault password;
5. check this PC's name, and whether to *sync the notes already on this PC*;
6. click **Create and Connect**.

VailITNotes then shows the service's certificate fingerprint. Check that it matches what the install
script showed, and click *Yes*. (This happens once per PC; see [5.7](#57-security) for why.)

**Every other PC:** *Tools > Sync*, choose **Join**, enter the address and the sync passphrase, and
click *Connect*. Check the fingerprint the same way.

The status bar shows the service's state on the right (`Sync: on`, `Sync: offline`, ...). Click it
to open *Tools > Sync*.

## 5.3 Choosing which notes are synced

* **One note:** *File > Sync This Note* (or right-click its tab). A check mark means synced. The
  status bar shows *Synced* or *Local only* for the note you are looking at.
* **New notes:** *Tools > Settings > Sync new notes* decides whether new notes start synced.
* **Notes from other PCs:** with *Add notes created on my other PCs automatically* turned on (the
  default), a new synced note made on another PC appears here too. Turn it off to choose instead:
  *Tools > Sync* lists every note on the service, and **Add to This PC** brings one here.
* **Open dialog (Ctrl+O):** the *Sync* column shows *Synced*, *Local*, or *Conflict* for each note.

Turning sync **off** for a note keeps it on this PC only. Copies already on your other PCs stay
there, but they no longer change when this one does. To remove a note from the service and every
other PC, delete it, or use *Tools > Sync > Remove from Service* (which keeps this PC's copy as a
local-only note).

## 5.4 When the same note changes on two PCs

Each PC remembers the last version it synced, so it can see what each side changed.

* **Changes to different lines** are combined automatically. The status bar says so, for example:
  *"Plans": your changes were combined with changes from LAPTOP*.
* **Changes to the same lines** are a *conflict*. Nothing is lost: this PC keeps its own version,
  and a yellow bar on the note says *This note was also changed on another PC*. The status bar
  shows a message you can click, and the taskbar button flashes.

Click **Review…** (or *Tools > Review Sync Conflicts*) to see:

* **This PC** and **the other PC**, side by side, with the clashing parts highlighted. Lines changed
  in only one place are already combined in both views.
* **Result (you can edit it)**, which starts as the *suggestion*: if one version just adds to the
  other, the longer one is suggested; otherwise both are kept, this PC's lines first and then the
  other PC's.
* *Previous* and *Next* move between the clashes.

Then either edit the result or use the buttons: **Use This PC's** or **Use (other PC)'s** for every
clash, or **Suggested** to start again. Click **Save** to keep the result and send it to your other
PCs. **Decide Later** leaves the note as it is (with the reminder bar), and you can still edit it.

If both PCs renamed the note differently, the dialog shows both titles too and suggests this PC's.

**Tags, pinned and archived** sync with the note and never conflict: a tag added on one PC and
another tag added on a second PC both end up on the note, and a tag removed on either PC is
removed. Tag colours and saved searches are not synced. A PC still on VailITNotes 1.1 keeps
syncing text, but it does not see tags and leaves them as they are; update every PC to 1.2.

A note deleted on one PC while it had unsynced changes on another is kept on the other PC as a
local-only note, so those changes are not lost.

## 5.5 Managing the service (Tools > Sync)

When connected, the Sync window shows:

* **Status**: the service, this PC's name, when it last synced, and the certificate fingerprint.
* **Sync Now** (also Ctrl+Shift+Y anywhere in the app). Syncing normally happens on its own a
  second or two after you stop typing, and at once when another PC changes a note.
* **Notes on the sync service**: every synced note, whether it is on this PC, when it last changed
  and on which PC.
  * **Add to This PC** keeps a copy here (double-click does the same).
  * **Remove from Service…** deletes it from the service and your other PCs; this PC keeps a
    local-only copy.
  * **Restore** brings back a deleted note. Deleted notes can be restored for 90 days (the
    `DeletedRetentionDays` setting).
* **PCs using the sync service**, with **Remove PC…** for a PC you no longer use, or one that was
  lost or stolen: it stops syncing at once.
* **Disconnect This PC…** stops syncing on this PC. All its notes stay here as local-only notes; the
  service and your other PCs are not changed. To sync again, connect again (Join).

The service keeps the last 200 versions of each synced note (`RevisionsToKeep`), as well as each
PC's own *Note History*.

## 5.6 Using it over the internet

On your home or office network everything above just works. To sync from outside, pick one of
these, in this order of preference.

### A. A VPN (recommended)

Use a VPN to reach your network, for example **Tailscale**, **WireGuard**, or your router's VPN.
The service stays invisible to the internet. Connect PCs using the service PC's VPN name or address,
such as `https://office-pc.tailnet-name.ts.net:5443` or `https://100.101.102.103:5443`. The
certificate fingerprint check works as on the LAN.

Port 5443 must be allowed on the VPN's network adapter. Tailscale's adapter is usually treated as a
*Public* network by Windows, so install with `-AllowPublicNetworks`, or add your own firewall rule
for the Tailscale address range.

### B. Forward a port on your router

1. Give the service PC a fixed address on your network (a DHCP reservation in the router).
2. Forward a TCP port on the router (5443, or another one) to that PC's port 5443.
3. Use a fixed public name: a dynamic-DNS name from your router or a provider (for example
   `mynotes.duckdns.org`), unless your internet connection has a fixed address.
4. Install with `-AllowPublicNetworks` if the PC's network is *Public*.
5. Connect with `https://mynotes.duckdns.org:5443`.

The self-signed certificate is fine here: each PC checks the fingerprint once and then accepts only
that certificate, so a fake service cannot pretend to be yours.

Better still, give the service a **real certificate** for your public name, for example a free one
from Let's Encrypt (made with a tool such as *win-acme*, exported as a `.pfx` file). Set it in
`C:\Program Files\VailITNotes Sync\appsettings.json`:

```json
"CertificatePath": "C:\\ProgramData\\VailITNotesSync\\mynotes.pfx",
"CertificatePassword": "the .pfx password",
```

and restart the service (`Restart-Service VailITNotesSync`). PCs then connect without the
fingerprint question. Renewing the certificate later needs nothing on the PCs. (Changing from the
self-signed certificate to a real one makes PCs that checked the old fingerprint warn you once that
it changed. That is expected.)

What an internet attacker could do: find the port open, and try to guess the sync passphrase or the
setup code. Both are slowed down: each address gets only 10 tries a minute
(`AuthAttemptsPerMinute`), and a passphrase guess cannot be checked offline without the service's
files. Use a long sync passphrase and keep the Windows on the service PC up to date.

### C. Run the service on a server

The service also runs on any always-on Windows machine, such as a cloud virtual machine. Install it
the same way and use option B's certificate advice. The service only stores encrypted notes, so the
machine (or the cloud company) cannot read them.

## 5.7 Security

```
sync passphrase ──PBKDF2-SHA256, 600,000 rounds, salt kept by the service──▶ 64 bytes
                                                                    │
            ┌───────────────── first 32 bytes ──────────────────────┘── last 32 bytes ──┐
            ▼                                                                           ▼
   key-encryption key                                               "auth secret": sent once
            │ AES-256-GCM                                            to join; the service keeps
            ▼                                                        only its SHA-256 hash
   random 256-bit sync key (the service keeps it, wrapped)
            │ AES-256-GCM, fresh nonce each time, tied to the note's id
            ▼
   every synced note's title, text and creation time
```

* **End-to-end encryption.** The **sync key** that encrypts synced notes is random, and the service
  only ever has it in wrapped (encrypted) form. Unwrapping it needs the sync passphrase, which never
  leaves your PCs. The *auth secret* proves to the service that a PC knows the passphrase; it is
  derived separately, so knowing it (or its hash, which is all the service keeps) does not help
  anyone unwrap the sync key.
* **On each PC** the sync key, and the PC's own access token, are stored inside the encrypted
  vault (`notes.vault`), protected by the vault password like the notes. When VailITNotes locks, it
  stops syncing and wipes the sync key from memory.
* **Each PC has its own access token** (random, 256 bits; the service keeps only a hash). *Remove
  PC* cancels it at once. A removed PC keeps the notes it already has, and still knows the sync
  passphrase. If a PC was stolen, removing it stops it syncing; to also lock out anyone who knows
  the passphrase, reset the service (`VailITNotes.SyncService.exe reset`, with the service stopped)
  and connect your PCs again with a new passphrase.
* **HTTPS only**, with TLS 1.2 or 1.3. The certificate is checked: either it is trusted by Windows
  (a real certificate), or its SHA-256 fingerprint matches the one you confirmed the first time
  (*certificate pinning*). If a pinned certificate changes, VailITNotes warns you before connecting.
* **The setup code** is needed only to create the sync service. After that it no longer works, so
  no one else can take over a new installation that is reachable on the network before you set it
  up.
* **What the service can see:** the number of notes, each note's random id, size, version numbers
  and change times, the names of your PCs, and the network addresses they connect from. It cannot
  see titles or text.
* **Changes cannot be quietly mixed up.** Each encrypted note is tied to its id, so the service
  cannot swap one note's content into another; a PC would detect it and refuse it. A service that
  has been tampered with could still hold back changes, delete notes, or send an older version of a
  note (which would show up as an older version, never as unreadable or altered text).

The service's own files are in `C:\ProgramData\VailITNotesSync`:

| File | What it is |
|---|---|
| `sync.db` | The encrypted notes and their versions, the PCs, and the wrapped sync key |
| `server.pfx` | The self-signed certificate and its private key |
| `server.pfx.key` | The `.pfx` password, protected with Windows DPAPI (only this PC can read it) |

Only administrators, SYSTEM and the service can open this folder. Back it up to keep the service's
history and deleted notes. Your PCs have their own full copies of every note they sync, so losing
the service loses no current notes: install it again, *Create*, and connect your PCs again.

## 5.8 Service settings and commands

Settings are in `C:\Program Files\VailITNotes Sync\appsettings.json` (the file explains each one).
Restart the service after changing it: `Restart-Service VailITNotesSync`.

| Setting | Default | Meaning |
|---|---|---|
| `Port` | 5443 | HTTPS port. Run the install script again after changing it, to update the firewall rule |
| `ListenAddress` | `*` | `*` = every network address; or one address only |
| `DataFolder` | `C:\ProgramData\VailITNotesSync` | Where the service keeps its files |
| `CertificatePath`, `CertificatePassword` | empty | A real certificate (`.pfx`) instead of the self-signed one |
| `RevisionsToKeep` | 200 | Old versions kept of each note |
| `DeletedRetentionDays` | 90 | Days a deleted note can be restored |
| `MaxNoteKB` | 10240 | Largest note accepted |
| `AuthAttemptsPerMinute` | 10 | Passphrase or setup-code tries per minute from one address |

Commands (in an administrator PowerShell, in `C:\Program Files\VailITNotes Sync`):

| Command | What it does |
|---|---|
| `.\VailITNotes.SyncService.exe setup-code` | Shows the setup code (until the first PC has created the sync service) |
| `.\VailITNotes.SyncService.exe fingerprint` | Shows the certificate fingerprint |
| `.\VailITNotes.SyncService.exe devices` | Lists the PCs and when they were last seen |
| `.\VailITNotes.SyncService.exe revoke <id>` | Removes a PC (same as *Remove PC* in the app) |
| `.\VailITNotes.SyncService.exe reset` | Deletes everything on the service and starts again (stop the service first) |

Messages from the service (start-up, PCs joining, wrong passphrases) are in *Event Viewer > Windows
Logs > Application*, source *VailITNotes.SyncService*.

**Updating** the service: build or download the new version and run the install script again. It
keeps your `appsettings.json` and data. **Removing** it: `.\scripts\Uninstall-VailITNotesSync.ps1`
(add `-RemoveData` to also delete the service's data; your PCs keep their notes).

## 5.9 Troubleshooting

| What you see | What to check |
|---|---|
| *Could not reach the sync service* | Is the service running (`Get-Service VailITNotesSync`)? Is the address right (PC name or IP, port 5443)? Can this PC reach it (`Test-NetConnection OFFICE-PC -Port 5443`)? Is the network *Private* on the service PC (see 5.1)? |
| *The sync passphrase is not right* | Passphrases are case-sensitive. After 10 tries in a minute, wait a minute |
| *This sync service has not been set up yet* | No PC has used *Create* yet: do that on the first PC with the setup code |
| *This sync service is already set up* | Use *Join* and the sync passphrase |
| *The certificate has changed* (or *Sync: problem* with *certificate changed*) | Expected only if the service was reinstalled with `-RemoveData`, reset, or given a new certificate. Otherwise do not accept it: check the service PC first. If it is expected, use *Disconnect This PC* and then *Join* again, and check the new fingerprint |
| Status bar shows *Sync: problem* and *This PC was removed* | This PC was removed in *Remove PC*. Use *Disconnect*, then connect again |
| A note is not on another PC | Is it *Synced* (File menu check mark)? On the other PC, is *Add notes created on my other PCs automatically* on? If not, use *Tools > Sync > Add to This PC* |
