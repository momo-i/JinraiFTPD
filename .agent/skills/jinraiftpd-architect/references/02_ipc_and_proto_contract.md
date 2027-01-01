# 02. IPC基本設計・gRPC (.proto) 契約仕様

## 1. トランスポートとアクセス制御
- **Windows**：Named Pipe (`\\.\pipe\JinraiFTPD.Engine.<InstanceId>`) を使用し、`PipeSecurity` ACL で LocalSystem / サービスアカウント / Administrators のみに接続許可。
- **Linux**：Unix Domain Socket (`/run/jinraiftpd/ipc.sock`、ディレクトリ権限 `0750`、ソケット権限 `0660`、所有ユーザー `jinraiftpd`) を使用。
- **起動同期**：Rust Engine は起動直後に `RegisterEngine` を送信し、`protocol_major_version` 一致検証および `active_config_generation`・`RuntimeLimits` 取得完了まで外部 FTP ポートの accept を開始しない。

## 2. 規定値・タイムアウト
- 推奨チャンクサイズ：`131,072` bytes (128 KiB)、許容範囲 `64〜256 KiB`
- HTTP/2 初期ウィンドウサイズ：`1 MiB` (ストリーム) / `4 MiB` (接続)
- Unary RPC タイムアウト：`5,000 ms`
- ハンドルアイドル期限：`300 秒`（無通信超過で自動回収）、最大生存期間：`24 時間`

## 3. ファイル転送ライフサイクル規約
- **ダウンロード (`RETR`)**：`OpenRead`（不透明 `read_handle` 発行） → `ReadFile`（Server Streaming） → `CloseRead`（完了・中断・エラー問わず必須実行）。
- **アップロード (`STOR`/`APPE`/`STOU`)**：`OpenWrite`（一時ファイル作成・`write_handle` 発行） → `WriteFile`（Client Streaming） → 正常EOF時のみ `CommitWrite`（`idempotency_key` 付きで原子的リネーム確定）、異常切断・`ABOR` 時は `AbortWrite`（一時ファイル即時削除）。

## 4. ErrorCode ⇔ FTP 応答コード 厳密マッピング表
Rust 側は `OperationStatus.code`（`ErrorCode` enum）のみに基づき以下へ変換する（文字列パース禁止）。

| Protobuf `ErrorCode` | FTP応答コード | 標準応答テキスト例 |
| :--- | :--- | :--- |
| `ERROR_CODE_OK` | `200` / `226` / `250` | コマンド種別に応じた正常完了応答 |
| `ERROR_CODE_AUTH_INVALID_CREDENTIALS` | `530` | `530 Login incorrect.` |
| `ERROR_CODE_SESSION_EXPIRED` | `530` | `530 Session expired, please re-authenticate.` |
| `ERROR_CODE_ACCESS_DENIED` | `550` | `550 Permission denied.` |
| `ERROR_CODE_PATH_INVALID` | `553` | `553 Invalid path syntax or prohibited filename.` |
| `ERROR_CODE_PATH_NOT_FOUND` | `550` | `550 File or directory not found.` |
| `ERROR_CODE_PATH_CONFLICT` | `550` | `550 File or directory already exists.` |
| `ERROR_CODE_QUOTA_EXCEEDED` | `552` | `552 Requested file action aborted. Exceeded storage allocation.` |
| `ERROR_CODE_STORAGE_UNAVAILABLE` | `451` | `451 Requested action aborted: storage unavailable.` |
| `ERROR_CODE_STORAGE_TIMEOUT` | `451` | `451 Requested action aborted: storage timeout.` |
| `ERROR_CODE_TRANSFER_CANCELLED` | `426` | `426 Connection closed; transfer aborted.` |
| `ERROR_CODE_HANDLE_EXPIRED` | `451` | `451 Transfer handle expired.` |
| `ERROR_CODE_RATE_LIMITED` | `450` | `450 Too many concurrent requests, try again later.`（認証時は `421` IPブロック切断） |
| `ERROR_CODE_MAINTENANCE_MODE` | `421` | `421 Service not available, maintenance in progress.` |
| `ERROR_CODE_INTERNAL_ERROR` | `451` | `451 Requested action aborted: local error in processing.` |

## 5. テレメトリ・メトリクス連携（v1.10.0 拡張）
- `ReportEngineStatus` により、アクティブ接続数・転送数・1秒トラフィックリングバッファ（最大 600 秒）に加え、Rust Engine 自身のプロセス CPU 時間および RSS メモリ使用量を C# Host へ定期報告し、`GET /api/v1/system/telemetry` のサーバー全体（Host + Engine）集計へ統合する（後方互換のフィールド追加のみ）。
