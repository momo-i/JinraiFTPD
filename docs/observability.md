# 監視・ログ連携

JinraiFTPD は、標準同梱の 2 つの公式モジュールにより SIEM 製品へのログ転送および Prometheus / Zabbix 監視連携に対応しています。

- **SIEM & ログ転送** (`jinrai.observability.logforwarder`)
- **監視メトリクス連携** (`jinrai.observability.metrics`)

どちらも既定では無効です。「モジュール管理」画面で有効化・設定を保存した後、サーバーを再起動して反映してください。

---

## 1. SIEM & ログ転送 (`jinrai.observability.logforwarder`)

FTP ログイン、ファイル転送、ファイル変更、セキュリティ検知、管理操作の監査イベントを有界チャネル経由で非同期転送します。転送先が停止・遅延しても FTP 本体の通信処理をブロックしません。

### プライバシー・シークレット保護方針

- FTP パスワード、管理者パスワード、秘密鍵、TOTP シークレット、Bearer トークン、API キーはログ出力前にマスク・除外されます。
- 認証トークンは管理画面上で常にマスク表示（`********`）され、変更しない場合は既存値が保持されます。
- 暗号化なしの送信（平文 Syslog TCP / UDP および平文 HTTP）は既定で拒否されます。本番環境では TLS / HTTPS を使用してください。

### Syslog 設定例 (`RFC 5424` / `CEF` / `JSON`)

TLS（ポート `6514`）と RFC 6587 オクテットカウントを推奨します。

| 設定項目 | 推奨値 | 説明 |
| :--- | :--- | :--- |
| Syslog 転送プロトコル | `Tls` | 暗号化 TCP 接続（`Tcp` / `Udp` は平文許可フラグが必要） |
| Syslog 接続先ホスト | `syslog.example.com` | 転送先 Syslog サーバーまたはコレクター |
| Syslog 接続先ポート | `6514` | TLS 既定 `6514` / 平文既定 `514` |
| Syslog 出力フォーマット | `Rfc5424` | `Rfc5424` / `Cef` / `Json` から選択 |
| Syslog Facility | `16` | `local0`（`0`〜`23`） |
| Syslog アプリ名 | `jinraiftpd` | RFC 5424 ヘッダーの `APP-NAME` |
| オクテットカウント | 有効 | TCP / TLS フレーミングの安全性向上（RFC 6587） |

```json
{
  "SyslogEnabled": true,
  "SyslogProtocol": "Tls",
  "SyslogHost": "syslog.example.com",
  "SyslogPort": 6514,
  "SyslogFormat": "Rfc5424",
  "SyslogFacility": 16,
  "SyslogAppName": "jinraiftpd",
  "SyslogUseOctetCounting": true,
  "AllowPlaintextSyslog": false,
  "SyslogAllowUntrustedCertificate": false,
  "SyslogTimeoutSeconds": 5
}
```

### SIEM HTTP 設定例

#### Splunk HEC (`SplunkHec` / `SplunkHecJson`)

```json
{
  "SiemHttpEnabled": true,
  "SiemEndpointUrl": "https://splunk.example.com:8088/services/collector/event",
  "SiemAuthMode": "SplunkHec",
  "SiemAuthToken": "<HEC_TOKEN>",
  "SiemPayloadFormat": "SplunkHecJson",
  "SiemMaxBatchSize": 50,
  "SiemFlushIntervalSeconds": 5,
  "SiemTimeoutSeconds": 10,
  "AllowPlaintextHttp": false
}
```

#### Elastic / 汎用 NDJSON (`Bearer` または `CustomHeader`)

```json
{
  "SiemHttpEnabled": true,
  "SiemEndpointUrl": "https://siem.example.com/ingest/jinraiftpd",
  "SiemAuthMode": "Bearer",
  "SiemAuthToken": "<BEARER_TOKEN>",
  "SiemPayloadFormat": "Ndjson",
  "SiemMaxBatchSize": 100,
  "SiemFlushIntervalSeconds": 5,
  "SiemTimeoutSeconds": 10,
  "AllowPlaintextHttp": false
}
```

カスタムヘッダー認証を使う場合は、`SiemAuthMode` を `"CustomHeader"`、`SiemAuthHeaderName` にヘッダー名（例: `"X-API-Key"`）を指定してください。

### Windows イベントログ EventID 一覧

Windows 環境では `advapi32.dll` 経由で Application イベントログへ出力されます。Linux 環境では有効化しても安全にスキップされます。

| EventID | カテゴリ | 主なイベント |
| :--- | :--- | :--- |
| `1000` | General | 一般システムイベント |
| `1100` | LoginSuccess | FTP ログイン成功 |
| `1101` | LoginFailed | FTP ログイン失敗 |
| `1200` | FileTransfer | ファイルアップロード / ダウンロード |
| `1201` | FileChange | ファイル削除 / フォルダ作成 / 名前変更 |
| `1300` | Security | マルウェア検知・ブルートフォース・アクセス拒否 |
| `1400` | Audit | 管理画面の操作監査イベント |

---

## 2. 監視メトリクス連携 (`jinrai.observability.metrics`)

### 低カーディナリティ・プライバシー方針

公開するすべてのメトリクスは、**ユーザー名・接続元 IP アドレス・ファイルパスなどの機密情報や高カーディナリティラベルを一切含みません**。カウンタは `Interlocked` でスレッドセーフに加算されます。

### 公開メトリクス一覧（Prometheus / OpenMetrics）

| メトリクス名 | 種別 | ラベル | 説明 |
| :--- | :--- | :--- | :--- |
| `jinraiftpd_up` | gauge | なし | ホストプロセス生存フラグ（常時 `1`） |
| `jinraiftpd_engine_connected` | gauge | なし | Rust エンジン IPC 接続状態（接続中 `1` / 切断 `0`） |
| `jinraiftpd_maintenance_mode` | gauge | なし | メンテナンスモード状態（有効 `1` / 通常 `0`） |
| `jinraiftpd_uptime_seconds` | gauge | なし | ホスト起動からの経過秒数 |
| `jinraiftpd_process_working_set_bytes` | gauge | なし | ホストプロセスのワーキングセットメモリ（バイト） |
| `jinraiftpd_gc_heap_bytes` | gauge | なし | .NET GC ヒープサイズ（バイト） |
| `jinraiftpd_active_sessions` | gauge | なし | 現在の接続中 FTP セッション数 |
| `jinraiftpd_active_transfers` | gauge | なし | 現在の進行中ファイル転送数 |
| `jinraiftpd_transfer_bytes_total` | counter | `direction="in"\|"out"` | 累計受信 / 送信バイト数 |
| `jinraiftpd_transfer_rate_bytes_per_second` | gauge | `direction="in"\|"out"` | 現在の受信 / 送信速度（バイト/秒） |
| `jinraiftpd_ftp_logins_total` | counter | `result="success"\|"failure"` | 累計 FTP ログイン成功 / 失敗回数 |
| `jinraiftpd_ftp_uploads_total` | counter | なし | 累計アップロード成功回数 |
| `jinraiftpd_ftp_downloads_total` | counter | なし | 累計ダウンロード成功回数 |
| `jinraiftpd_ftp_deletes_total` | counter | なし | 累計削除成功回数 |
| `jinraiftpd_security_events_total` | counter | `type="malware"\|"bruteforce"\|"other"` | 累計セキュリティイベント件数 |
| `jinraiftpd_blocked_ips` | gauge | なし | 現在ブロック中の IP アドレス件数 |
| `jinraiftpd_tls_certificate_expiry_seconds` | gauge | `usage="ftps"\|"management"` | アクティブ TLS 証明書の残り有効秒数（未取得時は省略） |

### Prometheus スクレイプ設定例 (`prometheus.yml`)

管理画面の既定ポート `8443`（HTTPS）と Bearer トークン認証を使用する例です。`PrometheusAllowedCidrs` には Prometheus サーバーの IP アドレスまたは CIDR を追加してください。

```yaml
scrape_configs:
  - job_name: jinraiftpd
    scheme: https
    metrics_path: /metrics
    scrape_interval: 30s
    authorization:
      type: Bearer
      credentials: "<BEARER_TOKEN>"
    static_configs:
      - targets:
          - "ftp-server.example.com:8443"
    tls_config:
      # 自己署名証明書で検証する場合のみ指定してください
      insecure_skip_verify: false
```

!!! note "セキュリティ上の注意"
    `PrometheusRequireAuth` をオフにする場合、`PrometheusAllowedCidrs` に具体的な許可 IP / CIDR の指定が必須です。空欄や `0.0.0.0/0` / `::/0` との組み合わせはバリデーションで拒否されます。

### Zabbix 監視の 2 方式

#### 方式 1（推奨）: HTTPS `/metrics` を Zabbix HTTP エージェントで取得

通信を HTTPS と Bearer トークンで保護できるため、通常はこの方式を推奨します。

1. JinraiFTPD の「監視メトリクス連携」で **Prometheus /metrics エンドポイントを有効にする** をオンにし、Bearer トークンと許可 IP / CIDR（Zabbix Server / Proxy の IP）を設定します。
2. Zabbix 側でマスターアイテムを **HTTP エージェント** として作成します。
   - URL: `https://ftp-server.example.com:8443/metrics`
   - リクエストヘッダー: `Authorization: Bearer <BEARER_TOKEN>`
   - データ型: テキスト
   - 監視間隔: `60s`
3. 各メトリクスは **依存アイテム** として作成し、保存前処理（Preprocessing）で **Prometheus パターン** を指定します。
   - 例（接続中セッション数）: `jinraiftpd_active_sessions`
   - 例（FTPS 証明書残り秒数）: `jinraiftpd_tls_certificate_expiry_seconds{usage="ftps"}`
   - 例（マルウェア検知件数）: `jinraiftpd_security_events_total{type="malware"}`

#### 方式 2: Zabbix Trapper で定期プッシュ送信

Zabbix Server / Proxy から JinraiFTPD へ到達できないネットワーク構成で利用できます。

!!! warning "平文 TCP 通信に関する注意"
    Zabbix Trapper プロトコル（`ZBXD\x01` / 既定ポート `10051`）は平文 TCP 送信です。使用するには「平文 TCP 送信を許可する」を有効にする必要があります。閉域網や VPN 越しの通信での利用を推奨します。

| Zabbix アイテムキー（既定プレフィックス `jinraiftpd.`） | 型 | 説明 |
| :--- | :--- | :--- |
| `jinraiftpd.up` | 整数 | ホスト生存フラグ（常時 `1`） |
| `jinraiftpd.engine.connected` | 整数 | Rust エンジン IPC 接続状態 |
| `jinraiftpd.maintenance.mode` | 整数 | メンテナンスモード状態 |
| `jinraiftpd.uptime.seconds` | 浮動小数 | ホスト起動経過秒数 |
| `jinraiftpd.sessions.active` | 整数 | 接続中 FTP セッション数 |
| `jinraiftpd.transfers.active` | 整数 | 進行中ファイル転送数 |
| `jinraiftpd.transfer.bytes.in` | 整数 | 累計受信バイト数 |
| `jinraiftpd.transfer.bytes.out` | 整数 | 累計送信バイト数 |
| `jinraiftpd.transfer.rate.in` | 浮動小数 | 受信速度（バイト/秒） |
| `jinraiftpd.transfer.rate.out` | 浮動小数 | 送信速度（バイト/秒） |
| `jinraiftpd.logins.success` | 整数 | 累計ログイン成功回数 |
| `jinraiftpd.logins.failure` | 整数 | 累計ログイン失敗回数 |
| `jinraiftpd.uploads.total` | 整数 | 累計アップロード成功回数 |
| `jinraiftpd.downloads.total` | 整数 | 累計ダウンロード成功回数 |
| `jinraiftpd.deletes.total` | 整数 | 累計削除成功回数 |
| `jinraiftpd.security.events.total` | 整数 | 累計セキュリティイベント件数 |
| `jinraiftpd.blocked.ips` | 整数 | ブロック中 IP アドレス件数 |
| `jinraiftpd.process.memory.bytes` | 整数 | プロセスワーキングセットメモリ（バイト） |
| `jinraiftpd.tls.expiry.ftps` | 浮動小数 | FTPS 証明書残り有効秒数（未取得時は省略） |
| `jinraiftpd.tls.expiry.management` | 浮動小数 | 管理 HTTPS 証明書残り有効秒数（未取得時は省略） |

```json
{
  "ZabbixEnabled": true,
  "ZabbixServerHost": "zabbix.example.com",
  "ZabbixServerPort": 10051,
  "ZabbixHostName": "jinraiftpd-01",
  "ZabbixKeyPrefix": "jinraiftpd.",
  "ZabbixPushIntervalSeconds": 60,
  "ZabbixTimeoutSeconds": 5,
  "AllowPlaintextZabbix": true
}
```

