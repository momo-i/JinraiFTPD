# JinraiFTPD

> [!NOTE]
> **About AI-Driven Development**
> JinraiFTPD is a project built from scratch where requirements definition, design, and implementation instructions were formulated with **Gemini**, and **Antigravity** implemented the code, tests, and build pipelines based on those instructions.

> [!WARNING]
> **Disclaimer**
> - This software is an open-source project independently developed with AI assistance (Gemini / Antigravity) and is provided "**AS IS**", without warranty of any kind, express or implied, including but not limited to merchantability, fitness for a particular purpose, or non-infringement.
> - The developer bears no liability whatsoever for any direct, indirect, special, incidental, or consequential damages—including those arising from use, misuse, misconfiguration, defects, security vulnerabilities, data loss, or business interruption.
> - Because this is network-facing server software, users must thoroughly perform operational testing, security verification (such as firewall, TLS, and ACL settings), and backups at their own responsibility before deploying it to any production environment.
> - Aside from basic file uploads, downloads, and a few core operations, almost all features have not been thoroughly tested in real-world environments. Please thoroughly validate everything in your own environment before use.

A native Windows / Linux **C# (.NET 10) + Rust hybrid FTP / FTPS / SFTP server** with a cross-platform management console (embedded Web UI / Avalonia Desktop GUI).

## Architecture Overview

The untrusted edge handling network input (Rust) and the trust boundary handling authentication, authorization, VFS, and persistence (C#) are isolated at the OS process level, communicating via local-only gRPC (Windows Named Pipe / Linux Unix Domain Socket).

![JinraiFTPD System Architecture](docs/images/architecture_en.jpg)

## Key Features

- **FTP / FTPS Protocol**
  - Explicit FTPS (Port 21) and Implicit FTPS (Port 990) with TLS 1.2 / 1.3 support
  - **Post-Quantum Hybrid Key Exchange (PQC)**: Prioritizes `X25519MLKEM768` by default for FTPS with automatic fallback to classical key exchange (toggleable in Server Settings and visible on the Dashboard)
  - Enforced TLS Session Resumption between control and data connections, mandatory `PROT P`
  - Protection against FTP Bounce attacks (`PORT` / `EPRT`) and PASV hijacking
- **SFTP Protocol Support (SFTP v3 Only)**
  - Hardened SFTP v3-only subsystem in the Rust engine (`russh` / `russh-sftp`); rejects shell, PTY, `exec`, port forwarding, and `symlink` operations
  - **Post-Quantum Hybrid Key Exchange (PQC)**: Prioritizes `mlkem768x25519-sha256` with automatic fallback to classical KEX algorithms (displays negotiated KEX names and `PQC ハイブリッド` badges on the Dashboard)
  - SSH public key authentication (Ed25519 / ECDSA / RSA 2048-bit+, up to 32 keys per user) and SSH host key management (auto-generated ECDSA P-256, encrypted persistence, and rotation)
  - Full integration with existing VFS, ACLs, Quotas, bandwidth limits, ClamAV scanning, IP blocking, account lockout, audit logs, SIEM, and monitoring metrics
- **Virtual File System (VFS) & Storage**
  - 6-stage virtual path normalization and safe OS handle traversal (`openat O_NOFOLLOW` / `OPEN_REPARSE_POINT`)
  - **SMB / UNC Network Share Management for Windows Service**: Pure P/Invoke Session 0 connections to authenticated Samba / Windows shares with encrypted credential storage, connection testing, and startup auto-connect, integrated with the VFS folder browser (network drives, registered share roots, direct UNC navigation) and Rust engine UNC path operations (FTP / FTPS / SFTP)
  - Hierarchical per-user and per-group ACLs (Explicit Deny takes highest priority) and Quota management
  - Upload temporary file management and automatic GC of orphaned temporary files
- **Management Console & Multi-Factor Authentication**
  - Embedded Web Management UI (fully embedded in the server binary with no external `wwwroot` directory required, plus responsive UI for smartphones & tablets) and Avalonia Desktop GUI (Windows / Linux / macOS)
  - WebAuthn Passkeys (passwordless login via Discoverable Credentials), ID/Password + TOTP (MFA), Ed25519 public key authentication, and local OS privilege authentication
  - Real-time transfer traffic graphs, live system logs, active session monitoring, and forced disconnection
- **Operations & Security Features**
  - **Encrypted + Compressed Backup & Restore (`.jfbak`)**: GZip + PBKDF2 / AES-256-GCM, scheduled automatic backups, retention/generation management, and safety abort guard when destination drive usage exceeds 80%
  - **Event Notifications**: Discord / Slack / Generic JSON Webhook and SMTP (STARTTLS / SSL/TLS) notifications
  - **Automatic IP Blocking**: Consecutive login failure detection for FTP and the management console, CIDR whitelisting, and manual add/remove controls
  - **Advanced Access Control**: Per-user/group connection schedules (weekdays, time ranges, overnight wrap, optional time zone, group inheritance, Japanese 3-layer hybrid holiday calendar: offline auto-calculation + Cabinet Office `syukujitsu.csv` + custom holidays/excluded dates), unified IPv4/IPv6 CIDR rules (Allow/Deny with explicit deny priority and transparent IPv4-mapped IPv6 normalization), per-user/group concurrent connection limits across all protocols, and account expiry notifications with dashboard alerts
  - **Secure Share Links**: Browser-based expiring URL sharing (disabled by default, SHA-256 hashed tokens, one-time URL display, password protection, expiry/use limits, VFS picker & multi-file temp ZIP download up to 100 files, ClamAV verification and audit log integration)
  - **Server-to-Server Config Sync (Cluster)**: Primary / Replica encrypted configuration synchronization and distributed notifications (default `Standalone`, 256-bit shared secret + `HKDF-SHA256`, `HMAC-SHA256` request signing with replay protection, `AES-256-GCM` + AAD, TLS certificate SHA-256 pinning, encrypted Push notifications with periodic Pull fallback, and Web / Desktop `SCR-047` UI)
  - **Maintenance Mode & Graceful Shutdown**: Rejects new FTP connections with `421` while keeping the management console accessible, and safely stops after ongoing transfers complete
  - **Audit Logs & Log Maintenance**: Tamper verification via SHA-256 hash chain, CSV (with UTF-8 BOM) / JSON export, retention period management for access/system logs, and `.gz` compressed rotation
  - **Update Notifications (GitHub Releases)**: Scheduled automatic checks with `ETag` caching, version inspection and manual check controls in Web / Desktop management consoles, ON/OFF toggle, and sidebar notification badges
  - **VFS File Retention Policies**: Scheduled/manual execution for move-to-archive and ZIP archive actions, hard-guarded manual-only deletion, Dry-Run previews, execution history with audit logging, and multi-layer dangerous-path protection (blocking drive roots, OS system directories, and JinraiFTPD's own directories)
  - **TLS Certificate File-Watch Auto-Reload**: Links local or UNC PEM certificate/key files to manually imported certificates and performs zero-downtime hot reloads (on startup, every 6 hours normally, and every 10 minutes within 24 hours of expiry) after PEM, key-pair, thumbprint, and validity checks
- **OS Service Integration**
  - Native Windows Service and Linux `systemd` (`Type=notify`) support
  - CLI service management commands (`service install / uninstall / start / stop / status`) and service registration directly from the Desktop GUI (UAC / `pkexec`)
- **Extension Module Platform (Modular Monolith / v1.10.0)**
  - Unified extension contracts (`IJinraiModule` / `IFtpEventHook` / `INotificationChannel` in `JinraiFTPD.Contracts`) with dependency-ordered topological loading and fault-isolating lifecycle management
  - Reference official module `JinraiFTPD.Module.Notifications` (Custom Webhook Notification: HMAC-SHA256 signed custom JSON Webhooks for FTP login, upload, delete, and malware detection events)
  - Security extension module `JinraiFTPD.Module.Security.ClamAv` (`clamd` `zINSTREAM` streaming virus scan, default `FailClose`, temporary staging file purge and alert notifications on malware detection, and health check from the management console)
  - Storage extension module `JinraiFTPD.Module.Storage.S3` (S3-compatible object storage mounts for Amazon S3 / MinIO / Cloudflare R2 with AWS SigV4 signing, multipart upload, and module-level default credential inheritance)
  - Authentication extension module `JinraiFTPD.Module.Auth.Ldap` (pure .NET 10 LDAP v3 client with zero `libldap` dependency, LDAPS / StartTLS, Search+Bind / Direct Bind, group mapping with `RequiredGroups` enforcement, and configuration & health check in management consoles)
  - Observability module `JinraiFTPD.Module.Observability.LogForwarder` (SIEM & Log Forwarding: asynchronous forwarding to Syslog (RFC 5424 / CEF / JSON, TLS by default), SIEM HTTP endpoints, and Windows Event Log with connection testing)
  - Observability module `JinraiFTPD.Module.Observability.Metrics` (Monitoring Metrics: Prometheus `/metrics` endpoint with constant-time Bearer auth and IP/CIDR allowlist, plus periodic Zabbix Trapper push with connection testing)
  - Management APIs `GET /api/v1/modules` and `PUT /api/v1/modules/{id}` (automatic secret masking and secret preservation), plus Web / Desktop management UI toggle, configuration editing, and connection testing in Module Management and VFS & Mount Management

## Installation (GitHub Releases)

Download the appropriate package for your environment from the [Releases](../../releases) page (integrity can be verified using `SHA256SUMS.txt`).

- **Windows**
  - `JinraiFTPD-Setup-v<version>.exe`: Inno Setup installer (supports initial setup wizard, Windows Service registration/auto-start, and in-place upgrades)
  - `jinraiftpd-server-win-x64-singlefile-v<version>.zip` / `jinraiftpd-server-win-x64-v<version>.zip`: Portable server builds
  - `jinraiftpd-desktop-win-x64-singlefile-v<version>.zip` / `jinraiftpd-desktop-win-x64-v<version>.zip`: Desktop management application
- **Linux**
  - `jinraiftpd-<version>-1.x86_64.rpm`: RPM package for RHEL / Fedora (automatic `systemd` registration and `setcap` configuration)
  - `jinraiftpd_<version>_amd64.deb`: DEB package for Debian / Ubuntu
  - `jinraiftpd-server-linux-x64-v<version>.tar.gz`: Portable build (Rust engine statically linked with `musl`)
- **Documentation (Offline)**
  - `jinraiftpd-docs-v1.10.0.zip`: Fully offline manual with Japanese full-text search (extract all files and subfolders from the ZIP with their folder structure intact into `<DataDirectory>/docs` to browse locally from the management UI's Help & Version Info screen)

## Quick Start

### 1. Initial Setup, Port Configuration & Service Registration
- **Windows (Using the Installer)**:
  - **Initial Installation**: The custom wizard allows configuring FTP, Implicit FTPS, Management Web UI, and PASV ports, automatically checking for port conflicts (listening sockets and OS-reserved ports) when proceeding to the next screen. Windows Service registration and the "Start automatically with Windows and launch immediately after installation" option are linked as parent-child tasks. From the completion screen, you can launch the Web Management UI directly using the dynamic URL with your configured port, or open the Desktop app.
  - **Data & Log Storage**: When running via the installer/Windows Service (or under `Program Files`), data and logs are stored separately in `C:\ProgramData\JinraiFTPD\data` and `C:\ProgramData\JinraiFTPD\logs` (the portable ZIP version uses `./data` and `./logs` under the executable directory).
  - **Upgrade, Reinstall, Downgrade Prevention & Uninstall**: When an existing installation is detected, versions are compared: newer versions perform an "Upgrade", identical versions perform a "Reinstall", and downgrading to an older version is aborted with a warning. During upgrades/reinstalls, existing configurations (`server-config.json` / DB / certificates) and registered tasks are preserved, and services that were running prior to the update are automatically restarted upon completion. After uninstallation, `C:\ProgramData\JinraiFTPD` is retained for data protection, with a folder notice and a prompt to open it in Explorer (reinstalling after an uninstall behaves as a fresh "Install" while preserving existing settings).
- **Windows (Portable Version)**: After extracting, run `JinraiFTPD.Host.exe setup` to configure initial ports before launching, or run the following in an elevated (Administrator) terminal to register the service (`--start-mode auto|manual` is supported):
  ```powershell
  .\JinraiFTPD.Host.exe setup
  .\JinraiFTPD.Host.exe service install --start-mode auto
  .\JinraiFTPD.Host.exe service start
  ```
- **Linux (Using RPM / DEB)**: After installing the package, run the interactive setup wizard to configure ports, check port availability, persist settings to `/etc/jinraiftpd/server-config.json`, and enable/start the `systemd` service (on upgrades where a configuration file already exists, existing settings are preserved and running services are automatically restarted):
  ```bash
  sudo /opt/jinraiftpd/JinraiFTPD.Host setup
  ```

### 2. First Login to the Management Console
1. Access the Web Management UI from your browser using the port configured in the wizard (default: `https://localhost:8443`, also launchable from the Windows installer completion screen), or connect to the local server using `JinraiFTPD.Desktop` (which automatically tracks the management port in `server-config.json`).
2. Complete the initial setup using the one-time token generated in the data directory (`C:\ProgramData\JinraiFTPD\data\bootstrap.token` for Windows Service, `/var/lib/jinraiftpd/bootstrap.token` for Linux packages, or `./data/bootstrap.token` for portable builds) to create the `SuperAdmin` account, TOTP MFA, virtual mounts, and FTP users. (Passkeys can be registered from "Admins & Credentials" in the management console once your production domain is finalized.)

## Development Build & Testing

### Prerequisites
- .NET 10 SDK (`net10.0`)
- Rust Toolchain (`cargo` / `rustc`)

### Running Builds & Tests
```powershell
# C# solution build & test
dotnet build JinraiFTPD.slnx -c Release
dotnet test JinraiFTPD.slnx -c Release

# Rust engine check & test
cargo fmt --manifest-path rust/jinraiftpd-engine/Cargo.toml --check
cargo clippy --manifest-path rust/jinraiftpd-engine/Cargo.toml --all-targets -- -D warnings
cargo test --release --manifest-path rust/jinraiftpd-engine/Cargo.toml
```

### Distribution Packaging

#### Windows (`scripts/publish.ps1`)
```powershell
# Generate standard ZIP package
./scripts/publish.ps1 -Version "1.10.0" -Runtime win-x64

# Generate single-file ZIP package (with embedded wwwroot)
./scripts/publish.ps1 -Version "1.10.0" -Runtime win-x64 -SingleFile

# Fast rebuild skipping tests
./scripts/publish.ps1 -Version "1.10.0" -Runtime win-x64 -SkipTests -SingleFile
```

#### Linux (`scripts/publish.sh`)
```bash
chmod +x scripts/publish.sh
./scripts/publish.sh --version 1.10.0 --runtime linux-x64
```

### Automated Releases (GitHub Actions)
Pushing a version tag (`v*`) triggers `.github/workflows/release.yml`, which runs quality checks, automated tests, Windows/Linux packaging, pre-release verification, and `SHA256SUMS.txt` generation before publishing to GitHub Releases with release notes automatically extracted from [`CHANGELOG.md`](CHANGELOG.md) (`v1.0.0` and later are published as General Availability / Stable releases).

```powershell
git tag v1.10.0
git push origin v1.10.0
```

## Documentation

- **Online Manual**: https://momo-i.github.io/JinraiFTPD/
- **Glossary**: https://momo-i.github.io/JinraiFTPD/glossary/
- **Offline Manual ZIP**: `jinraiftpd-docs-v1.10.0.zip` (available on GitHub Releases; extract all files and subfolders from the ZIP with their folder structure intact into `<DataDirectory>/docs`)

## Changelog

See [`CHANGELOG.md`](CHANGELOG.md) for detailed release notes across versions.

## Security

If you discover a security vulnerability, please do not report it in a public GitHub Issue or Pull Request. Follow the private reporting procedure (GitHub Security Advisories) described in [`SECURITY.md`](SECURITY.md).

## License

This software is licensed under the [MIT License](LICENSE.txt). Please refer to the English original [`LICENSE.txt`](LICENSE.txt) in this repository for the authoritative and legally binding license terms.

