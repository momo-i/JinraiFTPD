# JinraiFTPD

> [!NOTE]
> **AI 駆動開発について**
> JinraiFTPD は、要件定義・設計および実装指示を **Gemini** で策定し、その指示をもとに **Antigravity** がコード・テスト・ビルドパイプラインをゼロから実装して作り上げたプロジェクトです。

Windows / Linux ネイティブ対応の **C# (.NET 10) + Rust ハイブリッド型 FTP / FTPS サーバー** およびクロスプラットフォーム管理コンソール（組み込み Web UI / Avalonia Desktop GUI）です。

## アーキテクチャ概要

ネットワーク入力を受け取る非信頼エッジ（Rust）と、認証・認可・VFS・永続化を担う信頼境界（C#）を OS プロセスレベルで分離し、ローカル専用 gRPC（Windows Named Pipe / Linux Unix Domain Socket）で連携します。

![JinraiFTPD System Architecture](docs/images/architecture.jpg)

## 主な機能

- **FTP / FTPS プロトコル**
  - Explicit FTPS（Port 21）および Implicit FTPS（Port 990）、TLS 1.2 / 1.3 対応
  - 制御接続・データ接続間の TLS セッション再利用（Session Resumption）強制、PROT P 必須化
  - FTP Bounce 攻撃（`PORT` / `EPRT`）および PASV ハイジャック防止
- **仮想ファイルシステム（VFS） & ストレージ**
  - 6 段階の仮想パス正規化と OS ハンドル安全走査（`openat O_NOFOLLOW` / `OPEN_REPARSE_POINT`）
  - ユーザー・グループ別の階層的 ACL（Explicit Deny 最優先）および Quota（容量制限）管理
  - アップロード一時ファイル管理と孤立一時ファイルの自動 GC
- **管理コンソール & 多層認証**
  - 組み込み Web 管理 UI（`wwwroot` 埋め込み対応）および Avalonia Desktop GUI（Windows / Linux / macOS）
  - WebAuthn パスキー（Discoverable Credential によるパスワードレスログイン）、ID/パスワード + TOTP（MFA）、Ed25519 公開鍵認証、ローカル OS 権限認証
  - リアルタイム転送トラフィックグラフ、ライブシステムログ、アクティブセッション監視・強制切断
- **運用・セキュリティ機能**
  - **暗号化 + 圧縮バックアップ & リストア（`.jfbak`）**：GZip + PBKDF2 / AES-256-GCM、定期自動バックアップ、世代管理、保存先ドライブ使用率 80% 超過時の安全中断ガード
  - **イベント通知**：Discord / Slack / 汎用 JSON Webhook および SMTP（STARTTLS / SSL/TLS）通知
  - **自動 IP ブロック**：FTP・管理画面の連続ログイン失敗検知、CIDR ホワイトリスト、手動追加・解除
  - **メンテナンスモード & グレースフル停止**：管理画面を維持したまま新規 FTP 接続を `421` 拒否し、進行中転送完了後に安全停止
  - **監査ログ & ログ保守**：SHA-256 ハッシュチェーンによる改ざん検証、CSV（UTF-8 BOM 付）/ JSON エクスポート、アクセス・システムログの保持日数管理・`.gz` 圧縮ローテーション
- **OS サービス統合**
  - Windows サービスおよび Linux `systemd`（`Type=notify`）ネイティブ対応
  - CLI サービス管理コマンド（`service install / uninstall / start / stop / status`）および Desktop GUI からのサービス登録（UAC / `pkexec`）

## インストール（GitHub Releases）

[Releases](../../releases) ページから環境に応じたパッケージをダウンロードできます（`SHA256SUMS.txt` で改ざん検証可能）。

- **Windows**
  - `JinraiFTPD-Setup-v<version>.exe`：Inno Setup インストーラー（Windows サービス登録・自動起動・上書きバージョンアップ対応）
  - `jinraiftpd-server-win-x64-v<version>-singlefile.zip` / `jinraiftpd-server-win-x64-v<version>.zip`：ポータブル版
  - `jinraiftpd-desktop-win-x64-v<version>.zip`：デスクトップ管理アプリ
- **Linux**
  - `jinraiftpd_<version>_amd64.rpm`：RHEL / Fedora 向け RPM パッケージ（`systemd` 登録・`setcap` 自動設定）
  - `jinraiftpd_<version>_amd64.deb`：Debian / Ubuntu 向け DEB パッケージ
  - `jinraiftpd-server-linux-x64-v<version>.tar.gz`：ポータブル版（Rust エンジンは `musl` 静的リンク）

## クイックスタート

### 1. 起動・サービス登録
- **Windows（インストーラー利用時）**：インストール時のオプションで Windows サービス登録・自動起動が完了します。
- **Windows（ポータブル版）**：展開後に `JinraiFTPD.Host.exe` を直接起動するか、管理者権限のターミナルで以下を実行してサービス登録します。
  ```powershell
  .\JinraiFTPD.Host.exe service install
  .\JinraiFTPD.Host.exe service start
  ```
- **Linux（RPM / DEB 利用時）**：パッケージ導入後にサービスを開始します。
  ```bash
  sudo systemctl enable --now jinraiftpd
  ```

### 2. 初回セットアップ
1. ブラウザで管理 Web UI（既定：`https://127.0.0.1:8443`）へアクセスするか、`JinraiFTPD.Desktop` からローカルサーバーへ接続します。
2. データディレクトリ配下に生成されたワンタイムトークン（`bootstrap.token`）を用いて初回ブートストラップを実施し、`SuperAdmin` アカウント・TOTP MFA・仮想マウント・FTP ユーザーを作成してください。

## 開発ビルド & テスト

### 前提ツール
- .NET 10 SDK (`net10.0`)
- Rust Toolchain (`cargo` / `rustc`)

### ビルド・テスト実行
```powershell
# C# ソリューションビルド & テスト
dotnet build JinraiFTPD.slnx -c Release
dotnet test JinraiFTPD.slnx -c Release

# Rust エンジンチェック & テスト
cargo fmt --manifest-path rust/jinraiftpd-engine/Cargo.toml --check
cargo clippy --manifest-path rust/jinraiftpd-engine/Cargo.toml --all-targets -- -D warnings
cargo test --release --manifest-path rust/jinraiftpd-engine/Cargo.toml
```

### 配布パッケージング手順

#### Windows (`scripts/publish.ps1`)
```powershell
# 通常構成 ZIP 生成
./scripts/publish.ps1 -Version "0.1.0" -Runtime win-x64

# シングルファイル構成 ZIP 生成（wwwroot 埋め込み）
./scripts/publish.ps1 -Version "0.1.0" -Runtime win-x64 -SingleFile

# テストをスキップして高速再ビルド
./scripts/publish.ps1 -Version "0.1.0" -Runtime win-x64 -SkipTests -SingleFile
```

#### Linux (`scripts/publish.sh`)
```bash
chmod +x scripts/publish.sh
./scripts/publish.sh --version 0.1.0 --runtime linux-x64
```

### 自動リリース（GitHub Actions）
バージョンタグ（`v*`）をプッシュすると、`.github/workflows/release.yml` により Windows / Linux の全パッケージおよび `SHA256SUMS.txt` が自動ビルドされ、GitHub Releases へ公開されます。

```powershell
git tag v0.1.0
git push origin v0.1.0
```
