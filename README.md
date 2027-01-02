# JinraiFTPD

> [!NOTE]
> **AI 駆動開発について**
> JinraiFTPD は、要件定義・設計および実装指示を **Gemini** で策定し、その指示をもとに **Antigravity** がコード・テスト・ビルドパイプラインをゼロから実装して作り上げたプロジェクトです。

> [!WARNING]
> **免責事項**
> - 本ソフトウェアは個人開発かつ AI 支援（Gemini / Antigravity）を用いて開発されたオープンソースソフトウェアであり、商業性・特定目的への適合性・非侵害性等を含む明示・黙示を問わず一切の保証なく「**現状有姿（AS IS）**」で提供されます。
> - 本ソフトウェアの使用・誤用・設定不備・不具合・セキュリティ脆弱性・データ損失・業務停止その他に起因して発生したいかなる直接的・間接的・特別・付随的・結果的損害についても、開発者個人は一切の責任を負いません。
> - 本ソフトウェアは外部ネットワークに公開するサーバーソフトウェアであるため、本番環境へ導入する前に必ず利用者自身の責任において十分な動作検証・セキュリティ確認（ファイアウォール・TLS・ACL 設定等）および定期的なバックアップを実施してください。
> - 基本的なファイルのアップロード・ダウンロード等の一部機能を除き、ほぼすべての機能について十分な実機動作確認を行っていません。利用前に必ずご自身の環境で検証してください。

Windows / Linux ネイティブ対応の **C# (.NET 10) + Rust ハイブリッド型 FTP / FTPS / SFTP サーバー** およびクロスプラットフォーム管理コンソール（組み込み Web UI / Avalonia Desktop GUI）です。

## アーキテクチャ概要

ネットワーク入力を受け取る非信頼エッジ（Rust）と、認証・認可・VFS・永続化を担う信頼境界（C#）を OS プロセスレベルで分離し、ローカル専用 gRPC（Windows Named Pipe / Linux Unix Domain Socket）で連携します。

![JinraiFTPD System Architecture](docs/images/architecture.jpg)

## 主な機能

- **FTP / FTPS プロトコル**
  - Explicit FTPS（Port 21）および Implicit FTPS（Port 990）、TLS 1.2 / 1.3 対応
  - **耐量子ハイブリッド鍵交換（PQC）**：FTPS (`X25519MLKEM768`) で耐量子ハイブリッド鍵交換を既定最優先提供、非対応クライアントは従来方式へ自動フォールバック（サーバー設定で切替可・ダッシュボード可視化対応）
  - 制御接続・データ接続間の TLS セッション再利用（Session Resumption）強制、PROT P 必須化
  - FTP Bounce 攻撃（`PORT` / `EPRT`）および PASV ハイジャック防止
- **SFTP プロトコル対応（SFTP v3 専用）**
  - Rust エンジン（`russh` / `russh-sftp`）による SFTP v3 専用サブシステム実装（シェル・PTY・`exec`・ポートフォワーディング・`symlink` を全面拒否）
  - **耐量子ハイブリッド鍵交換（PQC）**：`mlkem768x25519-sha256` を最優先 KEX として提供し、非対応クライアントは従来方式へ自動フォールバック（ダッシュボードでの KEX 名・`PQC ハイブリッド` バッジ確認対応）
  - SSH 公開鍵認証（Ed25519 / ECDSA / RSA 2048bit 以上・1 ユーザー最大 32 件）および SSH ホスト鍵管理（ECDSA P-256 自動生成・暗号化永続化・ローテーション）
  - 既存の VFS・ACL・クォータ・帯域制限・ClamAV・IP ブロック・アカウントロック・監査ログ・SIEM・監視メトリクスと完全連動
- **仮想ファイルシステム（VFS） & ストレージ**
  - 6 段階の仮想パス正規化と OS ハンドル安全走査（`openat O_NOFOLLOW` / `OPEN_REPARSE_POINT`）
  - **Windows サービス向け SMB / UNC ネットワーク共有管理**：`SYSTEM`（Session 0）稼働環境から認証付き Samba / Windows 共有へ純 P/Invoke で接続・暗号化保存・起動時自動接続し、VFS フォルダブラウザー（ネットワークドライブ・登録済み共有ルート・UNC 直接入力）および Rust エンジンの UNC パス操作（FTP / FTPS / SFTP）に対応
  - ユーザー・グループ別の階層的 ACL（Explicit Deny 最優先）および Quota（容量制限）管理
  - アップロード一時ファイル管理と孤立一時ファイルの自動 GC
- **管理コンソール & 多層認証**
  - 組み込み Web 管理 UI（バイナリ完全埋め込み配信・外部 `wwwroot` 不要・スマートフォン／タブレット対応レスポンシブ UI）および Avalonia Desktop GUI（Windows / Linux / macOS）
  - WebAuthn パスキー（Discoverable Credential によるパスワードレスログイン）、ID/パスワード + TOTP（MFA）、Ed25519 公開鍵認証、ローカル OS 権限認証
  - リアルタイム転送トラフィックグラフ、ライブシステムログ、アクティブセッション監視・強制切断
- **運用・セキュリティ機能**
  - **暗号化 + 圧縮バックアップ & リストア（`.jfbak`）**：GZip + PBKDF2 / AES-256-GCM、定期自動バックアップ、世代管理、保存先ドライブ使用率 80% 超過時の安全中断ガード
  - **イベント通知**：Discord / Slack / 汎用 JSON Webhook および SMTP（STARTTLS / SSL/TLS）通知
  - **自動 IP ブロック**：FTP・管理画面の連続ログイン失敗検知、CIDR ホワイトリスト、手動追加・解除
  - **アクセス制御の高度化**：ユーザー／グループ単位の接続許可時間帯（曜日・時刻レンジ、日またぎ・任意タイムゾーン・グループ継承、日本の 3 層ハイブリッド祝日カレンダー対応：オフライン自動計算＋内閣府 `syukujitsu.csv`＋カスタム休日／除外日）、IPv4/IPv6 CIDR 統合ルール（Allow/Deny・明示的拒否優先・IPv4 射影 IPv6 透過正規化）、ユーザー／グループ別同時接続上限（全プロトコル合算）、アカウント有効期限通知・ダッシュボード期限アラート
  - **セキュア共有リンク**：ブラウザ経由で安全に送受信できる時限 URL 共有（既定無効・SHA-256 ハッシュ保存・1 回限り URL 表示・パスワード保護・有効期限／利用回数制限、VFS ピッカー＆最大 100 件の複数ファイル一時 ZIP ダウンロード、ClamAV 検証・監査ログ連携）
  - **サーバー間設定同期（クラスタ）**：Primary / Replica 方式による暗号化設定同期・分散通知（既定 `Standalone`、256-bit 共有シークレット＋`HKDF-SHA256`、`HMAC-SHA256` 署名＋リプレイ防止、`AES-256-GCM`＋AAD、TLS 証明書 SHA-256 ピンニング、暗号化 Push 通知＆定期 Pull フォールバック、Web / Desktop `SCR-047` 管理画面）
  - **メンテナンスモード & サーバー停止**：管理画面を維持したまま新規 FTP 接続を `421` 拒否し、進行中転送完了後に安全停止
  - **監査ログ & ログ保守**：SHA-256 ハッシュチェーンによる改ざん検証、CSV（UTF-8 BOM 付）/ JSON エクスポート、アクセス・システムログの保持日数管理・`.gz` 圧縮ローテーション
  - **アップデート通知（GitHub Releases 連携）**：定期自動チェック・`ETag` キャッシュ、Web / Desktop 管理画面でのバージョン確認・手動チェック・ON/OFF 設定・サイドバー通知バッジ
  - **VFS ファイル保持ポリシー**：アーカイブ移動・ZIP 圧縮アーカイブの定期／手動実行、削除アクションの手動専用ハードガード、Dry-Run 事前プレビュー、実行履歴・監査ログ連携、ドライブルート／OS 重要領域／アプリ自身を保護する多層安全ガード
  - **TLS 証明書のファイル監視・自動更新**：手動インポート証明書へローカル／UNC パスの証明書・秘密鍵ファイルを紐づけ、起動時／通常 6 時間／期限 24 時間以内 10 分間隔で安全検証（PEM・鍵ペア一致・サムプリント・有効期限）のうえ無停止ホットリロードを実行
- **OS サービス統合**
  - Windows サービスおよび Linux `systemd`（`Type=notify`）ネイティブ対応
  - CLI サービス管理コマンド（`service install / uninstall / start / stop / status`）および Desktop GUI からのサービス登録（UAC / `pkexec`）
- **拡張モジュール基盤（モジュラーモノリス / v1.10.0）**
  - `IJinraiModule` / `IFtpEventHook` / `INotificationChannel` 共通契約（`JinraiFTPD.Contracts`）と依存順ロード・障害隔離ローダー
  - リファレンス公式モジュール `JinraiFTPD.Module.Notifications`（カスタム Webhook 通知：FTP ログイン・アップロード・削除・マルウェア検知イベントの HMAC-SHA256 署名付きカスタム JSON Webhook 通知）
  - セキュリティ拡張モジュール `JinraiFTPD.Module.Security.ClamAv`（`clamd` `zINSTREAM` ストリームスキャン・既定 `FailClose`・マルウェア検知時の一時ファイル破棄および通知連携・管理画面からの疎通確認）
  - ストレージ拡張モジュール `JinraiFTPD.Module.Storage.S3`（Amazon S3 / MinIO / Cloudflare R2 等 S3 互換オブジェクトストレージへのマウント対応、AWS SigV4 署名、マルチパートアップロード、モジュール既定設定からの資格情報継承）
  - 認証拡張モジュール `JinraiFTPD.Module.Auth.Ldap`（純粋 .NET 10 LDAP v3 クライアント・`libldap` 非依存、LDAPS / StartTLS、Search+Bind / Direct Bind、グループマッピングと `RequiredGroups` 制御、管理画面からの設定編集・疎通確認）
  - 監視・ログ連携モジュール `JinraiFTPD.Module.Observability.LogForwarder`（SIEM & ログ転送：Syslog (RFC 5424 / CEF / JSON・TLS 既定)、SIEM HTTP、Windows イベントログ非同期転送・接続テスト）
  - 監視・ログ連携モジュール `JinraiFTPD.Module.Observability.Metrics`（監視メトリクス連携：Prometheus `/metrics` (定数時間 Bearer 認証・IP/CIDR 制御) および Zabbix Trapper 定期プッシュ・接続テスト）
  - 管理 API `GET /api/v1/modules`・`PUT /api/v1/modules/{id}`（機密値自動マスキング・シークレット保持）および Web / Desktop 管理 UI「モジュール管理」「VFS & マウント管理」画面での有効化切替・設定編集・接続テスト

## インストール（GitHub Releases）

[Releases](../../releases) ページから環境に応じたパッケージをダウンロードできます（`SHA256SUMS.txt` で改ざん検証可能）。

- **Windows**
  - `JinraiFTPD-Setup-v<version>.exe`：Inno Setup インストーラー（初回セットアップウィザード・Windows サービス登録/自動起動・上書き更新対応）
  - `jinraiftpd-server-win-x64-singlefile-v<version>.zip` / `jinraiftpd-server-win-x64-v<version>.zip`：ポータブル版サーバー
  - `jinraiftpd-desktop-win-x64-singlefile-v<version>.zip` / `jinraiftpd-desktop-win-x64-v<version>.zip`：デスクトップ管理アプリ
- **Linux**
  - `jinraiftpd-<version>-1.x86_64.rpm`：RHEL / Fedora 向け RPM パッケージ（`systemd` 登録・`setcap` 自動設定）
  - `jinraiftpd_<version>_amd64.deb`：Debian / Ubuntu 向け DEB パッケージ
  - `jinraiftpd-server-linux-x64-v<version>.tar.gz`：ポータブル版（Rust エンジンは `musl` 静的リンク）
- **ドキュメント（オフライン閲覧用）**
  - `jinraiftpd-docs-v1.10.0.zip`：完全オフライン閲覧・日本語全文検索対応マニュアル（ZIP 内の全ファイルとサブフォルダをフォルダ構造を保ったままデータディレクトリの `docs` フォルダへ展開すると、管理画面の「ヘルプ & バージョン情報」から直接閲覧可能）

## クイックスタート

### 1. 初回導入・ポート設定・サービス登録
- **Windows（インストーラー利用時）**：
  - **初回インストール**：カスタムウィザードで FTP / Implicit FTPS / 管理 Web UI / PASV ポートを設定でき、次画面遷移時に待受ポートの競合（Listen 状態・OS 予約ポート）を自動チェックします。Windows サービス登録および「Windows 起動時に自動起動し、インストール直後に開始する」が親子タスクで連動し、完了画面から設定した管理ポートの動的 URL で Web 管理 UI や Desktop アプリをそのまま起動できます。
  - **データ・ログ保存先**：インストーラー／Windows サービス（および `Program Files` 配下）稼働時は `C:\ProgramData\JinraiFTPD\data` および `C:\ProgramData\JinraiFTPD\logs` に分離保存されます（ポータブル ZIP 版は実行ディレクトリ配下の `./data` および `./logs` を使用）。
  - **上書き更新・再インストール・ダウングレード防止・アンインストール**：既存インストール検出時はバージョン比較を行い、上位バージョンは「更新」、同一バージョンは「再インストール」、下位バージョンへのダウングレードは警告表示のうえ中止します。更新／再インストール時は既存設定（`server-config.json` / DB / 証明書）および既登録タスクを保護し、更新前に稼働していたサービスは完了後に自動で再起動します。アンインストール後もデータ保護のため `C:\ProgramData\JinraiFTPD` は残され、完了時にフォルダ案内とエクスプローラー起動確認を表示します（アンインストール後の再インストール時は「インストール」として動作し既存設定を保護します）。
- **Windows（ポータブル版）**：展開後に `JinraiFTPD.Host.exe setup` で初回ポート設定を行ってから起動するか、管理者権限のターミナルで以下を実行してサービス登録します（`--start-mode auto|manual` 指定可）。
  ```powershell
  .\JinraiFTPD.Host.exe setup
  .\JinraiFTPD.Host.exe service install --start-mode auto
  .\JinraiFTPD.Host.exe service start
  ```
- **Linux（RPM / DEB 利用時）**：パッケージ導入後に対話型セットアップウィザードを実行してポート設定・空きポート確認・`/etc/jinraiftpd/server-config.json` への永続保存および `systemd` サービスの有効化・起動を行います（すでに設定ファイルがあるアップグレード時は既存設定を保持して稼働中サービスを自動再起動します）。
  ```bash
  sudo /opt/jinraiftpd/JinraiFTPD.Host setup
  ```

### 2. 管理画面への初回ログイン
1. ウィザードで設定したポートを用いてブラウザから Web 管理 UI（既定：`https://localhost:8443`、Windows インストーラー完了画面からも起動可）へアクセスするか、`JinraiFTPD.Desktop`（`server-config.json` の管理ポートを自動追従）からローカルサーバーへ接続します。
2. データディレクトリ配下（Windows サービス時は `C:\ProgramData\JinraiFTPD\data\bootstrap.token`、Linux パッケージ時は `/var/lib/jinraiftpd/bootstrap.token`、ポータブル時は `./data/bootstrap.token`）に生成されたワンタイムトークンを用いて初回セットアップを実施し、`SuperAdmin` アカウント・TOTP MFA・仮想マウント・FTP ユーザーを作成してください（パスキーは本番の接続先ドメイン確定後に、管理画面の「管理者 & 資格情報」から登録できます）。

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
./scripts/publish.ps1 -Version "1.10.0" -Runtime win-x64

# シングルファイル構成 ZIP 生成（wwwroot 埋め込み）
./scripts/publish.ps1 -Version "1.10.0" -Runtime win-x64 -SingleFile

# テストをスキップして高速再ビルド
./scripts/publish.ps1 -Version "1.10.0" -Runtime win-x64 -SkipTests -SingleFile
```

#### Linux (`scripts/publish.sh`)
```bash
chmod +x scripts/publish.sh
./scripts/publish.sh --version 1.10.0 --runtime linux-x64
```

### 自動リリース（GitHub Actions）
バージョンタグ（`v*`）をプッシュすると、`.github/workflows/release.yml` により品質チェック・自動テスト・Windows / Linux の全パッケージ生成・リリース前検証・`SHA256SUMS.txt` 生成が自動実行され、[`CHANGELOG.md`](CHANGELOG.md) から抽出したリリースノートとともに GitHub Releases へ公開されます（`v1.0.0` 以降は正式版／Stable リリースとして公開）。

```powershell
git tag v1.10.0
git push origin v1.10.0
```

## ドキュメント

- **オンラインマニュアル**: https://momo-i.github.io/JinraiFTPD/
- **用語集**: https://momo-i.github.io/JinraiFTPD/glossary/
- **オフラインマニュアル ZIP**: `jinraiftpd-docs-v1.10.0.zip`（GitHub Releases より取得し、ZIP 内の全ファイルとサブフォルダをフォルダ構造を保ったままデータディレクトリの `docs` フォルダへ展開）

## 変更履歴

各バージョンの詳細な変更内容は [`CHANGELOG.md`](CHANGELOG.md) を参照してください。

## セキュリティ

セキュリティ上の脆弱性を発見された場合は、公開の GitHub Issue や Pull Request には投稿せず、[`SECURITY.md`](SECURITY.md) に記載されている非公開の報告手順（GitHub Security Advisories）に従ってご報告ください。

## ライセンス

本ソフトウェアは [MIT License](LICENSE.txt) のもとで公開されています。法的効力を持つ正式なライセンス文面は、リポジトリ内の英語原文 [`LICENSE.txt`](LICENSE.txt) をご参照ください。

