# モジュール管理

JinraiFTPD はモジュラーモノリス構造を採用しており、オプション機能を「モジュール管理」画面から有効化 / 無効化・設定できます。

![モジュール管理画面](../assets/screenshots/modules.png)

## 標準同梱されている公式モジュール

| モジュール ID | 表示名 | 主な役割 |
| :--- | :--- | :--- |
| `jinrai.notifications.webhook` | カスタム Webhook 通知 | サーバーイベントを任意の Webhook エンドポイントへ通知します。 |
| `jinrai.security.clamav` | ClamAV ウイルススキャン | アップロード確定前に `clamd` へストリーム検査を依頼します。 |
| `jinrai.storage.s3` | S3 互換ストレージ | AWS S3 / MinIO 等を VFS マウント先として利用します。 |
| `jinrai.auth.ldap` | LDAP 認証 | Active Directory / OpenLDAP による FTP ユーザー認証を行います。 |
| `jinrai.observability.logforwarder` | SIEM & ログ転送 | FTP・セキュリティ・監査イベントを Syslog / SIEM HTTP / Windows イベントログへ非同期転送します。 |
| `jinrai.observability.metrics` | 監視メトリクス連携 | Prometheus `/metrics` 公開および Zabbix Trapper 定期送信を行います。 |

## 設定の基本手順

1. 左メニューから「モジュール管理」を開きます。
2. 対象モジュールの有効化トグルを切り替えます。
3. 対象モジュールの「設定を編集」フォームから接続先や動作ポリシーなどの設定項目を入力して保存します (モジュールカード上には生の JSON 設定ブロックは表示しません)。
4. 接続テスト対応モジュールでは「接続テスト」ボタンで疎通を確認します。
5. 再起動案内バナーが表示された場合は、サーバーを再起動して変更を反映します。

## 各モジュールの設定ポイント

### ClamAV ウイルススキャン (`jinrai.security.clamav`)

- 異常時の動作方針は **FailClose (拒否)** と **FailOpen (許可)** から選択できます。
- セキュリティを重視する環境では、スキャン失敗時にアップロードを拒否する `FailClose` を推奨します。

### S3 互換ストレージ (`jinrai.storage.s3`)

- 既定エンドポイント、リージョン、アクセスキー、シークレットキーを設定します。
- 各項目の詳細は入力欄横の `?` アイコンにマウスオーバーまたはタップすると確認できます。

### LDAP 認証 (`jinrai.auth.ldap`)

- ホスト名、ポート、TLS 方式、ベース DN、検索フィルターを設定します。
- 検索フィルターでは `{username}` プレースホルダーを使用できます。

### カスタム Webhook 通知 (`jinrai.notifications.webhook`)

- 通知先 URL、タイムアウト秒数、署名シークレット、送信イベント種別を設定します。
- サーバー設定の「8. イベント通知 (Webhook / メール)」と相互に移動できます。

### SIEM & ログ転送 (`jinrai.observability.logforwarder`)

- Syslog (`RFC 5424` / `CEF` / `JSON`)、SIEM HTTP (`JSON 配列` / `NDJSON` / `Splunk HEC JSON`)、および Windows イベントログへ非同期転送します。
- 暗号化なしプロトコル（平文 Syslog TCP / UDP、平文 HTTP）は既定で拒否されます。本番環境では TLS / HTTPS を推奨します。
- 設定例や EventID 一覧は [監視・ログ連携](../observability.md) を参照してください。

### 監視メトリクス連携 (`jinrai.observability.metrics`)

- Prometheus / OpenMetrics テキスト形式（0.0.4）のスクレイプ用エンドポイント（既定 `/metrics`）と Zabbix Trapper 定期送信を提供します。
- Prometheus は既定で Bearer 認証必須かつ許可 IP / CIDR 限定（`127.0.0.1, ::1`）です。
- Zabbix Trapper は平文 TCP 送信のため既定で拒否されます。暗号化経路が必要な場合は HTTPS `/metrics` と Zabbix HTTP エージェントの併用を推奨します。
- 公開メトリクス一覧・Zabbix キー一覧・設定例は [監視・ログ連携](../observability.md) を参照してください。

!!! note "シークレット情報の保護"
    パスワード、API キー、シークレットキーなどの機密項目は保存後にマスク表示されます。値を変更しない場合は空欄のまま保存すると既存値が維持されます。

