# 01. システム構成・プロセス分離・信頼境界

## 1. 背景と目的
- Linux ホスト上の Windows VM で稼働していた更新停止済みの RaidenFTPd を置き換え、Windows / Linux でネイティブ稼働する高安全・高性能な FTP/FTPS サーバーを実現する。
- SFTP は初期リリース対象外だが、将来独立したプロトコルエンジン（Rust）として同じ C# VFS / IPC 基盤へ接続できる構造を維持する。

## 2. プロセス構成と責務

| プロセス名 | 実行基盤 | 主な責務 |
| :--- | :--- | :--- |
| `JinraiFTPD.Host` | C# / .NET 10 | VFS（Union Mount・親ディレクトリ合成）、認証・認可、ACL/Quota評価、Storage Provider実行、一時ファイルGC、DB・監査ログ・日次統計ロールアップ、テレメトリ収集、モジュールローダー、IPCサーバー、Rust Engine子プロセス監視・自動起動、管理API/Web UI統合ホスト |
| `jinraiftpd-engine` | Rust | TCP/TLS待受、FTPプロトコル解析・状態機械、データ接続管理、帯域制限、1秒トラフィックリングバッファ、IPCクライアント（実体パス・DB資格情報非保持） |
| `JinraiFTPD.Management.Api` | C# / .NET 10 | HTTPS管理API（既定 Port 8443）、WebSocketリアルタイム監視、管理者多層認証、`wwwroot/` 組み込みWeb管理UI静的配信（`JinraiFTPD.Host` 同一プロセス内に統合ホスト、将来分離可能） |
| `JinraiFTPD.Desktop` | C# / Avalonia | ローカルおよびリモートサーバーを管理するクロスプラットフォームGUIクライアント（Windows / Linux ※macOS は実機検証環境未整備のため将来枠・非ブロッカー） |

## 2.1 本番統合起動と子プロセス監視
- `JinraiFTPD.Host` は起動時に `AddJinraiFtpdManagementApi()` / `UseJinraiFtpdManagementApi()` により管理 REST/WebSocket API および `wwwroot/` Web 管理UIを同一プロセス内で起動し、gRPC IPC サーバーと並列稼働する。
- `appsettings.json` の既定値では `"Engine:ExternalManualMode": false` となっており、`RustEngineSupervisorService` が `jinraiftpd-engine` 子プロセスを自動起動・監視し、一意な `InstanceId` による Named Pipe（Windows）/ UDS（Linux）経由で接続する（開発・デバッグ時のみ `ExternalManualMode: true` で手動起動可能）。

## 3. C# ソリューション構成 (`src/`)
依存関係は内側（`Core`）へ向かうクリーンなレイヤー構造を維持すること。
- `JinraiFTPD.Core`：共通エンティティ、値オブジェクト（`VirtualPath` 等）、ドメインイベント、`ErrorCode` 定義（他プロジェクト非依存）。
- `JinraiFTPD.Application`：ユースケース、FTPユーザー認証・セッション管理、転送オーケストレーション、Quota計算、日次ロールアップ統計集計。
- `JinraiFTPD.Vfs`：仮想パス正規化、マウント解決、階層ACL評価、一時ファイル隠蔽フィルタリング。
- `JinraiFTPD.Storage.Abstractions`：`IStorageProvider` 契約、`StorageCapabilities`、読み書きハンドル抽象、ストレージ例外。
- `JinraiFTPD.Storage.Local`：OSハンドルベースの安全なトラバーサルを実装したローカルストレージProvider。
- `JinraiFTPD.Infrastructure`：EF Core永続化（組み込みSQLite WAL標準・外部PostgreSQL設定ファイル手動切替）、構造化監査ログ、証明書ストア（DPAPI / 0600鍵保護）、一時ファイルGC、CPU/メモリ・物理/VFSディスクテレメトリ収集。
- `JinraiFTPD.Contracts`：Protocol Buffers（`.proto`）定義と自動生成コード、`IJinraiModule` / `IFtpEventHook` モジュール拡張契約（外部依存ゼロ）。
- `JinraiFTPD.Engine.Ipc`：gRPCサーバー実装、Named Pipe / UDS リスナー、HandleTable管理、双方向イベント配信（`WatchEngineEvents`）。
- `JinraiFTPD.Host`：DI構成、Windows Service / systemd ライフサイクル管理、Rust Engine 子プロセス監視・指数バックオフ自動再起動。
- `JinraiFTPD.Management.Api`：ASP.NET Core 管理REST API、WebSocket通知、多層認証ミドルウェア。
- `JinraiFTPD.Desktop`：Avalonia UI ビュー、ViewModel（MVVM）、OS資格情報ストア連携、Management API クライアント。
- `JinraiFTPD.Module.*`（`src/Modules/`）：1機能＝1プロジェクトで着脱可能な公式モジュール群（`Storage.S3`, `Security.ClamAv`, `Auth.Ldap`, `PluginBridge` 等）。SingleFile 配布互換性を維持し、未署名 DLL の無制限動的ロードは行わない。

## 4. Rust クレート構成 (`rust/jinraiftpd-engine/src/`)
- `server/`：制御リスナー起動・停止、グレースフルシャットダウン、最大接続数セマフォ管理。
- `protocol/`：行指向FTPコマンドパーサー（4,096バイト上限）、応答コード生成、コマンド状態機械。
- `session/`：セッション状態、セッショントークン保持、カレント仮想ディレクトリ（`CWD`）、転送パラメータ（`TYPE`/`MODE`/`STRU`/`REST`）。
- `connection/`：制御接続およびデータ接続（`PASV`/`EPSV`、`PORT`/`EPRT`）のライフサイクル管理。
- `tls/`：Explicit（`AUTH TLS`）/ Implicit TLS 制御、`rustls` `ServerConfig` 管理、TLSセッションキャッシュ共有。
- `transfer/`：`RETR`/`STOR`/`APPE`/`STOU` ストリーミング制御、トークンバケット帯域制限、`ABOR` キャンセル伝播。
- `ipc/`：`tonic` gRPC クライアント（Named Pipe / UDS 接続）、リトライ制御、`HostCommandEvent` 受信ループ。
- `metrics/`：アクティブ接続数、転送数、送受信バイト数、レイテンシ計測と定期レポート送信。

## 5. プロセス障害時のフェイルセーフ挙動
1. **Rust Engine 異常終了時**：`JinraiFTPD.Host` が異常終了を検知し指数バックオフ付きで自動再起動する。再起動時に旧プロセスのハンドルおよびアクティブセッションはすべて無効化する。
2. **C# Host 停止・IPC断時**：`jinraiftpd-engine` は新規の認証・ファイル操作を受け付けず、新規接続に対して `421 Service not available` を返して安全側に縮退する。

## 6. データベース・配布形態・システム要件方針（v1.10.0 準拠）
- **DB 運用方針**：標準・サポート対象は組み込み **SQLite（WAL モード）** とする。PostgreSQL 等の外部 DB 接続は、資格情報露出・SSRF・ロックアウト防止のため **GUI からの直接変更を不可とし、設定ファイル管理のみ** とする（`SCR-040` 最下部に読み取り専用ガイドを掲示）。
- **配布形態**：Windows（MSI / ZIP）・Linux（DEB / RPM / tar.gz）を標準提供。Linux 向けソース RPM（`.src.rpm`）を配布拡張候補、macOS 対応は実機未整備のため非ブロッカーの将来枠とする。
- **システム要件リファレンス**：必須（2コア / 2GB RAM / 空き 5〜10GB）、推奨（4コア以上 / 4〜8GB 以上 / NVMe・領域分離 / 1Gbps LAN 目安 / NTP 時刻同期）。
