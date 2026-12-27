<div align="center">

<img src="docs/imagens/logo.png" alt="Kavra logo: an amber vault door on an indigo background" width="128" height="128">

# Kavra

**The password vault that opens KeePass databases.**

An open-source password manager compatible with the **KDBX** (KeePass) format, for **Linux, Windows and Android**.
Open several databases at once, each with its own master password, key file and storage.

[![License: GPL v3 or later](https://img.shields.io/badge/license-GPL--3.0--or--later-blue.svg)](LICENSE)
[![Version](https://img.shields.io/badge/version-1.0.2-34308A.svg)](../../releases/latest)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4.svg?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Avalonia 12](https://img.shields.io/badge/UI-Avalonia%2012-8B44AC.svg)](https://avaloniaui.net/)
[![KDBX format](https://img.shields.io/badge/format-KDBX%20(KeePass)-5B3FC4.svg)](#keepass-compatibility)
[![Platforms: Linux | Windows | Android](https://img.shields.io/badge/platforms-Linux%20%7C%20Windows%20%7C%20Android-lightgrey.svg)](#installation)
[![Contributions welcome](https://img.shields.io/badge/contributions-welcome-brightgreen.svg)](CONTRIBUTING.md)

[Português (Brasil)](README.md)

</div>

<p align="center">
  <img src="docs/imagens/demo-desktop.gif" alt="Desktop demo: opening a database, searching, copying a password, verification codes, password generator" width="860">
</p>
<p align="center">
  <img src="docs/imagens/demo-celular.gif" alt="Phone demo" width="210">
  <img src="docs/imagens/celular-lista.png" alt="Entry list on a phone" width="210">
  <img src="docs/imagens/celular-detalhe.png" alt="Entry details with a revealed password and TOTP code" width="210">
  <img src="docs/imagens/celular-codigos-escuro.png" alt="Verification codes, dark theme" width="210">
</p>

> The application interface and most project documentation are in Brazilian Portuguese. This page summarizes the project
> for English speakers; the [Portuguese README](README.md) is the complete reference.

## What is Kavra

Kavra is a **personal** password manager that reads and writes databases in the open **KDBX** format used by KeePass,
KeePassXC and Keepass2Android. If you already have a `.kdbx` file, open it in Kavra and keep using it everywhere else: the
file is yours and is never tied to a service.

- **Several databases open at the same time**, each with its own master password and key file. Search and autofill query
  all of them; there is no "current database".
- **One app on desktop and phone**, with the same interface (list and details side by side on desktop, one screen at a time on phones).
- **You choose where a database lives**: local file, Dropbox, or the Android file picker (which includes Google Drive).
- **Safe sync**: every write is conditional; if the file changed elsewhere, Kavra downloads, **merges** and retries instead of
  overwriting.
- **Works offline**: remote databases keep a local copy, and offline edits are uploaded later.

Kavra **implements no cryptography of its own**: KDBX, ciphers, Argon2 and merging come from the KeePassLib library, and
Android uses the system Keystore.

## Features

Validated in real use: opening several databases, search, changing master password / key file / Argon2 parameters,
local files, Dropbox and the Android file picker, biometric unlock, **Android autofill** across all databases (including "remember this account" and "save password"), auto-lock,
clipboard clearing, and desktop **auto-type** on Linux and Windows.
Also validated on a phone: creating databases, creating, editing, deleting and moving entries (custom fields, tags, history,
TOTP, password generator), folder navigation, and changing the master password; a file written on Android reopens on the
desktop intact. Implemented and covered by automated tests, still awaiting manual validation: offline cache, attachments and
expiry, creating databases on Dropbox, and keyboard suggestions.

Also included: TOTP/HOTP codes with QR import, a vault health report with an opt-in breached-password check (Have I Been Pwned,
k-anonymity), recycle bin, copying and moving entries between databases, entry and folder icons, and a browser extension
(Chrome/Chromium and Firefox, not yet in the stores).

Not available yet: a custom Android keyboard, YubiKey, passkeys and iOS. macOS code exists but has never run on a Mac.

## Installation

Download from the **[Releases](../../releases/latest)** page. Every file has a `.sha256` next to it. The examples use
version `1.0.2`.

| System | Requirement |
|---|---|
| **Windows** | Windows 10 or 11, 64-bit |
| **Linux** | x86_64, glibc 2.31 or newer, `fontconfig` |
| **Android** | Android 8.0 (API 26) or newer |

No .NET installation is needed.

**Windows:** run `Instalar-Kavra-1.0.2.exe` (per-user, no administrator rights). Windows may warn that the installer is not
signed yet: *More info → Run anyway*.

**Linux, option A (any distribution, no root):**

```bash
tar xzf Kavra-1.0.2-linux-x64.tar.gz
cd Kavra-1.0.2-linux-x64
./Instalar-Kavra        # graphical installer; add --instalar --silencioso for a text-mode install
```

**Linux, option B (distribution package, all users):**

| Distribution | Command |
|---|---|
| Debian, Ubuntu, Mint | `sudo apt install ./kavra_1.0.2_amd64.deb` |
| Fedora, openSUSE, RHEL | `sudo dnf install ./kavra-1.0.2-1.x86_64.rpm` |
| Arch, CachyOS, Manjaro | `sudo pacman -U ./kavra-1.0.2-1-x86_64.pkg.tar.zst` |

Install `libsecret` (`secret-tool`) so Kavra can store the Dropbox login in the system keyring.

**Any Linux, nothing to install:** make `Kavra-1.0.2-x86_64.AppImage` executable (`chmod +x`) and run it.

**Android:** download `Kavra-1.0.2-android.apk` on the phone, open it, allow your browser or file manager to *install unknown
apps*, and tap **Install**. To use autofill, search for *Autofill service* in the Android settings and choose **Kavra**. To
update, install the new APK over the old one; do not uninstall first.

Your databases and settings (`~/.config/Kavra` on Linux, `%APPDATA%\Kavra` on Windows) are never deleted by updates or
uninstalls.

## Security

No custom cryptography; the master password never reaches disk without Keystore protection; password and key-file buffers are
zeroed after use; nothing sensitive in logs or error messages; conditional writes with merge; automatic locking and clipboard
clearing; screen-capture blocking on Android. Kavra is new software **without an independent audit**: keep backups of your
databases. To report a vulnerability, see [SECURITY.md](SECURITY.md) and **do not** open a public issue.

## KeePass compatibility

Reads and writes **KDBX 3 and 4** through KeePassLib and follows common conventions: `otp` / `TimeOtp-*` fields for TOTP and
`KP2A_URL_n` / `androidapp://` addresses to associate apps and sites with an entry. Databases created in Kavra open in
KeePass, KeePassXC and Keepass2Android, and vice versa.

## Build from source

Requirements: .NET SDK 10; for Android, the `android` workload, the Android SDK and JDK 21; for installers, Docker and
`rsvg-convert`.

```bash
dotnet build Kavra.Desktop.slnf     # everything except Android
dotnet test  Kavra.Desktop.slnf     # automated tests
dotnet run --project App.Desktop    # run the app
./packaging/empacotar.sh            # installers: tar.gz, .deb, .rpm, Arch, Windows (output in pacotes/)
```

Tests only use throwaway databases. **Never use a real database.** Dropbox support needs your own app key, see
[docs/dropbox.md](docs/dropbox.md).

## Project status

Version **1.0.0** is the first public release. Daily use on Linux and Android has been validated on real devices; Windows and the
browser extension have had less manual testing. Keep backups. See the [CHANGELOG](CHANGELOG.md).

## Contributing

Contributions are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md) (Portuguese) and the
[code of conduct](CODE_OF_CONDUCT.md). Open an issue first, include tests with your change, and run
`dotnet test Kavra.Desktop.slnf`.

## License

Kavra is free software under the **GNU General Public License v3.0 or later** ([LICENSE](LICENSE)); the KeePassLib library
(GPL-2.0-or-later) is part of the program. Third-party components: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

*KeePass* is a name and trademark of its respective owners. Kavra is an independent project and is **not affiliated with or
endorsed by** them; compatibility with the KDBX format is stated as a fact, never as origin.

---

<div align="center">

Created by **Rafael Gomes de Oliveira**

</div>
