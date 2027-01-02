# JinraiFTPD 公式マニュアル

JinraiFTPD は、Windows および Linux でネイティブ動作する C# (.NET 10) + Rust ハイブリッド型の FTP / FTPS / SFTP サーバーです。

本マニュアルでは、初回セットアップから各管理画面の設定手順、運用時のセキュリティ対策、拡張モジュールの活用方法までを画面別に解説します。

## ダウンロード・入手方法

最新版パッケージおよび検証用ファイルは、GitHub Releases から取得できます。

- **最新版リリースページ**: [GitHub Releases 最新版を開く](https://github.com/momo-i/JinraiFTPD/releases/latest)
- **初めて導入する方**: [インストールから初回起動まで](getting-started/install-and-first-run.md)

| 用途・環境 | 配布ファイル名 (`v1.10.0` の例) | 備考 |
| :--- | :--- | :--- |
| Windows インストーラー (推奨) | `JinraiFTPD-Setup-v1.10.0.exe` | ウィザード形式・Windows サービス登録・上書き更新対応 |
| Windows サーバー (ポータブル) | `jinraiftpd-server-win-x64-v1.10.0.zip` / `jinraiftpd-server-win-x64-singlefile-v1.10.0.zip` | 展開して利用可能 (`singlefile` 版は `wwwroot` 埋め込み) |
| Windows デスクトップ管理アプリ | `jinraiftpd-desktop-win-x64-v1.10.0.zip` / `jinraiftpd-desktop-win-x64-singlefile-v1.10.0.zip` | Avalonia GUI 管理クライアント |
| Linux パッケージ (Debian / Ubuntu) | `jinraiftpd_1.10.0_amd64.deb` | `systemd` 登録・セットアップウィザード対応 |
| Linux パッケージ (RHEL / Fedora) | `jinraiftpd-1.10.0-1.x86_64.rpm` | `systemd` 登録・`setcap` 自動設定 |
| Linux ポータブル | `jinraiftpd-server-linux-x64-v1.10.0.tar.gz` | Rust エンジン `musl` 静的リンク版 |
| オフラインマニュアル | `jinraiftpd-docs-v1.10.0.zip` | 閉域網閲覧・日本語全文検索対応 |
| 改ざん検証・SBOM | `SHA256SUMS.txt` / `JinraiFTPD-v1.10.0-sbom.cdx.json` | 配布物 SHA-256 ハッシュおよび CycloneDX SBOM |

!!! note "ダウンロードリンクについて"
    ダウンロードリンクはインターネット接続時のみ利用できます。オフライン環境で本マニュアルを参照する場合は、事前に接続端末から取得してください。

### 配布形態の選び方と導入の流れ

- **Windows インストーラー (`.exe` / 推奨)**: ウィザード形式で Windows サービス登録・待受ポート競合チェック・上書き更新まで一括で行えます。通常のサーバー導入や既存環境からのアップグレードでは `.exe` 版を選択してください。
- **Windows ポータブル (`.zip` / `singlefile`)**: インストール不要で展開して利用できます。手動で `JinraiFTPD.Host.exe setup` および `service install` を実行したい場合や検証環境での利用に適しています (`singlefile` 版は Web UI をバイナリ内へ埋め込み済みです)。

1. 上記の GitHub Releases 最新版ページから対象パッケージと `SHA256SUMS.txt` をダウンロードし、ハッシュ値を検証します。
2. インストーラーを実行してサービスを開始します (ポータブル版は展開後に `setup` / `service install` / `service start` を実行)。
3. ブラウザで `https://127.0.0.1:8443` を開き、データディレクトリの `bootstrap.token` を用いて初回セットアップウィザードを完了します。

詳しい OS 別手順および Linux (`.deb` / `.rpm` / `tar.gz`) の導入方法は [インストールから初回起動まで](getting-started/install-and-first-run.md) を参照してください。

## システム要件

JinraiFTPD を運用する際の必須要件および推奨要件は以下の通りです。標準構成は SQLite での運用を前提としています。

| 区分 | 必須 (最小要件) | 推奨 (本番・実運用向け) |
| :--- | :--- | :--- |
| **OS** | Windows Server 2019 以降 / Windows 10・11 (x64)、または対応 Linux ディストリビューション (x64) | Windows Server 2022 以降、または LTS 系 Linux (`systemd` 運用) |
| **CPU** | 2 コア / 2 vCPU (x64) | 4 コア / 4 vCPU 以上 (並列転送・TLS ハンドシェイク・監査処理を想定) |
| **メモリ** | 2 GB RAM (小規模・低同時接続) | 4〜8 GB 以上 (同時接続・モジュール有効化・キャッシュ余裕) |
| **ストレージ** | バイナリ・DB・ログ用に空き 5〜10 GB 以上 | NVMe / SSD、データ領域とログ／バックアップ領域の分離 (空き容量に余裕) |
| **ソフトウェア・ランタイム** | 配布パッケージ同梱ランタイム (または対応 .NET 10 / エンジン実行環境)、CA 信頼ストア | 最新セキュリティパッチ適用済み OS、時刻同期 (NTP / W32Time・TOTP／証明書検証用) |
| **ネットワーク・保管** | 管理 HTTPS／FTPS／パッシブ用ポートの到達性、SQLite 運用前提 | 1 Gbps 以上の LAN 帯域 (目安)、ファイアウォール最小化、TLS 証明書管理、別ディスク／NAS 等への定期バックアップ |

### 運用上の補足

- **OS による暗号機能制約**: Windows Server 2019 など OS 側の制約がある場合、一部プロトコル／暗号スイート (TLS 1.3 等) の挙動が制限されることがあります。
- **外部データベース (PostgreSQL 等)**: 標準は SQLite です。PostgreSQL 等を利用する場合は、事前にバックアップを取得したうえで [データベース設定 (PostgreSQL)](database-postgresql.md) の前提条件・権限分離・再起動手順に従ってください。
- **ストレージ／SMB 連携**: ネットワーク共有 (SMB/UNC) や S3 互換ストレージを併用する場合は、回線帯域だけでなく共有先のレイテンシと認証・暗号化設定もあわせて確認してください。

## クイックナビゲーション

| 項目 | 概要 |
| :--- | :--- |
| [インストールから初回起動まで](getting-started/install-and-first-run.md) | ダウンロード、サービス起動、初回セットアップウィザード、ログインまでの手順 |
| [はじめに](getting-started.md) | 動作構成の概要、サービス状態確認、CLI 管理操作 |
| [ダッシュボード・監視](screens/dashboard.md) | サーバー稼働状態、トラフィック、接続中セッションの確認・切断 |
| [ユーザー・グループ管理](screens/users-and-groups.md) | FTP ユーザー、グループ、権限レベル、クォータ、認証方式の設定 |
| [共有リンク管理](screens/share-links.md) | 外部利用者向け時限共有リンクの作成、アクセス履歴確認、失効・削除 |
| [仮想フォルダ (VFS)・マウント](screens/vfs-and-mounts.md) | 物理フォルダの仮想マウント、アクセス権 (ACL)、Union Mount |
| [ストレージ・保持ポリシー](screens/storage-and-retention.md) | S3 互換ストレージ連携、ファイルのアーカイブおよび手動削除ポリシー |
| [サーバー設定・通知](screens/server-settings.md) | ポート、PASV、SFTP 設定、帯域制限、ログ出力、IP ブロック、イベント通知 |
| [TLS 証明書・ACME](screens/tls-certificates.md) | FTPS / 管理画面の証明書管理、自己署名証明書、Let's Encrypt 自動更新 |
| [管理者・セキュリティ](screens/admin-and-security.md) | 管理者アカウント、MFA / Passkey、ログ管理 & 監査、バックアップ・リストア |
| [モジュール管理](screens/modules.md) | ClamAV スキャン、S3 ストレージ、LDAP 認証、カスタム Webhook 通知 |
| [クラスタ・同期](screens/cluster-sync.md) | プライマリ・レプリカ設定同期、ピア管理、疎通確認、同期履歴 |
| [ヘルプ・アップデート](screens/help-and-updates.md) | バージョン情報、CLI コマンド、アップデート確認、オフラインマニュアル配置 |
| [SFTP 接続ガイド](sftp.md) | SFTP v3 セキュリティ仕様、SSH ホスト鍵・公開鍵認証、クライアント接続例 |
| [アクセス制御高度化](access-control.md) | IPv4/IPv6 CIDR 統合ルール、接続許可時間帯、同時接続上限、有効期限通知 |
| [セキュア共有リンク](share-links.md) | ブラウザ経由の時限ダウンロード・アップロード共有、複数ファイル一時 ZIP、公開ページ設定 |
| [サーバー間設定同期 (クラスタ)](cluster-sync.md) | プライマリ / レプリカ暗号化設定同期、証明書ピンニング、分散 Push 通知、2 台構成手順 |
| [耐量子ハイブリッド鍵交換 (PQC)](post-quantum-cryptography.md) | FTPS / SFTP の耐量子ハイブリッド鍵交換優先化、自動フォールバック、動作確認・OS 側設定 |
| [監視・ログ連携](observability.md) | SIEM & ログ転送 (Syslog / HTTP / Windows イベントログ) および Prometheus / Zabbix 連携 |
| [データベース設定 (PostgreSQL)](database-postgresql.md) | 標準 SQLite 方針、GUI 変更無効化の理由、PostgreSQL 切替・TLS・バックアップ手順 |
| [用語集](glossary.md) | JinraiFTPD の統一用語および表記ルール |

## オンライン版とオフライン版について

- **オンラインマニュアル**: GitHub Pages (`https://momo-i.github.io/JinraiFTPD/`) で公開されており、常に最新のマニュアルを参照できます。
- **オフラインマニュアル**: インターネットに接続できない閉域環境では、GitHub Releases から `jinraiftpd-docs-vX.Y.Z.zip` をダウンロードし、ZIP 内の全ファイルとサブフォルダ (`assets` / `screens` / `search` 等) をフォルダ構造を保ったままデータディレクトリの `docs` フォルダへ展開すると、管理画面の「ヘルプ & バージョン情報」から直接閲覧できます。詳細は [ヘルプ・アップデート](screens/help-and-updates.md) を参照してください。

!!! note "免責事項"
    本ソフトウェアおよびドキュメントは MIT License のもとで提供されます。本番環境への導入前には、テスト環境での動作確認と定期的なバックアップの実施を推奨します。
