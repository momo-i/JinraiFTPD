# VirtualFTP

Windows / Linux ネイティブ対応の **C# (.NET 10) + Rust ハイブリッド型 FTP / FTPS サーバー** およびクロスプラットフォーム管理 UI（Web UI / Avalonia Desktop GUI）です。

## アーキテクチャ概要

```text
+-------------------------------------------------------------------+
|  FTP/FTPS Clients (FileZilla, WinSCP, Cyberduck, etc.)            |
+---------------------------------+---------------------------------+
                                  | TCP / TLS 1.2 & 1.3 (Port 21/990)
                                  v
+-------------------------------------------------------------------+
|  virtualftp-engine (Rust: tokio / tonic / rustls)                 |
|  - 非信頼ネットワークエッジ (実体OSパス・DB・ACL非保持)          |
|  - TLS Session Resumption (共有 ServerConfig + 4096 cache)        |
+---------------------------------+---------------------------------+
                                  | gRPC over HTTP/2
                                  | (Win: Named Pipe / Linux: UDS)
                                  v
+-------------------------------------------------------------------+
|  VirtualFTP.Host (C# .NET 10) — 唯一の信頼境界                    |
|  - VFS 6段階パス正規化 / 階層ACL / Quota / HandleTable            |
|  - OSハンドル安全走査 (openat O_NOFOLLOW / OPEN_REPARSE_POINT)    |
|  - EF Core (SQLite WAL / PostgreSQL) / SHA-256 監査ログチェーン   |
|  - 一時ファイル GC (TempFileGarbageCollectorService)              |
|  - VirtualFTP.Management.Api (HTTPS REST + WebSocket + Web UI)    |
+---------------------------------+---------------------------------+
                                  ^ HTTPS REST / WebSocket
                                  |
+---------------------------------+---------------------------------+
|  VirtualFTP.Desktop (Avalonia MVVM GUI)                           |
|  - Ed25519 チャレンジ署名認証 / SCR-001〜043 管理コンソール        |
+-------------------------------------------------------------------+
```

## ビルド方法

### 前提ツール
- .NET 10 SDK (`net10.0`)
- Rust Toolchain (`cargo` / `rustc`)

### 開発ビルド ＆ テスト
```powershell
# C# ソリューションビルド & テスト
dotnet build VirtualFTP.slnx -c Release
dotnet test VirtualFTP.slnx -c Release

# Rust エンジンチェック & テスト
cargo fmt --manifest-path rust/virtualftp-engine/Cargo.toml --check
cargo clippy --manifest-path rust/virtualftp-engine/Cargo.toml --all-targets -- -D warnings
cargo test --release --manifest-path rust/virtualftp-engine/Cargo.toml
```

## 配布パッケージング手順

### Windows (`scripts/publish.ps1`)
```powershell
# Windows x64 パッケージ生成（テスト実行あり）
./scripts/publish.ps1 -Version "0.1.0" -Runtime win-x64

# テストをスキップして高速再ビルド
./scripts/publish.ps1 -Version "0.1.0" -Runtime win-x64 -SkipTests
```

### Linux (`scripts/publish.sh`)
```bash
chmod +x scripts/publish.sh
./scripts/publish.sh --version 0.1.0 --runtime linux-x64
# 全 Linux ターゲット (linux-x64 / linux-arm64)
./scripts/publish.sh --version 0.1.0 --runtime all
```

生成物は `artifacts/` 配下に出力され、`artifacts/SHA256SUMS.txt` に SHA-256 チェックサムが記録されます。

## 初回起動クイックスタート

1. `artifacts/virtualftp-server-<rid>-v<version>.zip`（または `.tar.gz`）を展開します。
2. `appsettings.Production.json.example` を `appsettings.json` にコピーし、環境に合わせて設定（SQLite または PostgreSQL 接続文字列、IPC 設定等）を編集します。
3. `./VirtualFTP.Host` を起動します（同一ディレクトリ内の `virtualftp-engine` を自動起動・監視します）。
4. ブラウザで管理 Web UI、または `VirtualFTP.Desktop`（`SCR-001`〜`SCR-002`）から初回ブートストラップを実施し、`SuperAdmin` アカウント・TOTP MFA・仮想マウント・FTP ユーザーを作成してください。

