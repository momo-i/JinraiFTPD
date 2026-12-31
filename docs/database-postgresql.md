# データベース設定 (PostgreSQL)

本ページでは、JinraiFTPD のデータベース構成方針、標準データベース (**SQLite**) と **PostgreSQL** の位置づけ、設定ファイルによる切り替え手順、および運用時のセキュリティ・バックアップ・再起動手順を説明します。

## 1. 標準データベースと PostgreSQL の位置づけ

- **標準・推奨データベースは SQLite です。**
  - 追加サーバーの構築が不要で、WAL モードによる同時読み書き・起動時の自動スキーマ補完 (`EnsureSqliteSchemaColumnsAsync`)・`--data-dir` による保存先指定に標準対応しています。
- **PostgreSQL はオプションのデータベースプロバイダです。**
  - `Npgsql.EntityFrameworkCore.PostgreSQL` (10.0.3) があらかじめ同梱されており、大規模環境や既存 PostgreSQL 基盤への統合が必要な場合に利用できます。
  - データベースの作成・バックアップ・スキーマ変更確認・高可用性構成は、導入先の PostgreSQL 運用方針に従って管理してください。

## 2. 管理画面 (GUI) からの変更を無効化している理由

JinraiFTPD では、以下の理由により **データベース種別および接続先の GUI 変更を意図的に無効化** しています。

1. **セキュリティ保護**: 接続文字列やパスワードを管理 API の応答やブラウザ画面へ露出させないため。
2. **ロックアウト防止**: 誤った接続先を GUI から保存してサーバー全体が起動不能・ログイン不能になる事故を防ぐため。
3. **権限境界の明確化**: データベース接続設定は OS 上の設定ファイル権限で保護し、サーバー管理者のみが変更できるようにするため。

## 3. PostgreSQL の事前準備 (最小権限・TLS)

PostgreSQL 側では、JinraiFTPD 専用のロール (最小権限) と専用データベースを作成してください。スーパーユーザー権限は付与しないでください。

```sql
-- 例: 専用ロールと専用データベースの作成 (パスワードは強力なランダム文字列へ置き換える)
CREATE ROLE jinraiftpd WITH
  LOGIN
  NOSUPERUSER
  NOCREATEDB
  NOCREATEROLE
  NOREPLICATION
  PASSWORD 'CHANGE_ME_STRONG_PASSWORD';

CREATE DATABASE jinraiftpd
  OWNER jinraiftpd
  ENCODING 'UTF8'
  TEMPLATE template0;
```

- ネットワーク越しの接続では、必ず TLS を有効化し、`SSL Mode=Require` (または CA 検証付きの `VerifyFull`) を指定してください。
- ファイアウォールや `pg_hba.conf` では、JinraiFTPD ホストからの接続元 IP と対象データベースのみを許可してください。

## 4. 設定ファイルによる切り替え手順

### 4.1 事前バックアップ (必須)

設定を変更する前に、必ず以下を取得してください。

- 管理画面の「バックアップ & リストア」から暗号化バックアップ (`.jfbak`) を取得する。
- 既存 SQLite データベースファイル (`data/jinraiftpd.db` 等、サービス停止後に `-wal` / `-shm` を含む) を別領域へ退避する。
- 既存 PostgreSQL を利用中の場合は、`pg_dump` による論理バックアップを取得する。

### 4.2 `appsettings.Production.json` の設定

配布パッケージに含まれる `appsettings.Production.json.example` を参照し、運用中の `appsettings.Production.json` 内の `Database` セクションを設定します。

- **Windows サービス版 (既定例)**: `C:\ProgramData\JinraiFTPD\data\` 配下または実行ディレクトリ
- **Linux パッケージ版 (既定例)**: `/etc/jinraiftpd/appsettings.Production.json`

```json
{
  "Database": {
    "Provider": "PostgreSQL",
    "ConnectionString": "Host=127.0.0.1;Port=5432;Database=jinraiftpd;Username=jinraiftpd;Password=CHANGE_ME_STRONG_PASSWORD;SSL Mode=Require"
  }
}
```

※ 環境変数で注入する場合は `Database__Provider=PostgreSQL` および `Database__ConnectionString=...` を指定できます。設定ファイルには機密情報が含まれるため、以下の通り閲覧権限を制限してください。

- **Linux**: `chmod 0640 /etc/jinraiftpd/appsettings.Production.json` (所有者および `jinraiftpd` グループのみ)
- **Windows**: 管理者 (`Administrators`) およびサービス実行アカウント (`SYSTEM`) のみに読み取り権限を制限

## 5. サービス再起動と初回起動確認

設定変更を反映するには、JinraiFTPD サービスの再起動が必要です。

=== "Windows (PowerShell・管理者)"
    ```powershell
    Restart-Service JinraiFTPD
    Get-Service JinraiFTPD
    ```

=== "Linux (systemd)"
    ```bash
    sudo systemctl restart jinraiftpd
    sudo systemctl status jinraiftpd
    sudo journalctl -u jinraiftpd -n 50 --no-pager
    ```

空の PostgreSQL データベースへ初回接続した場合、起動時の `EnsureCreatedAsync()` により必要なテーブル群が自動作成されます。

## 6. 運用・アップグレード時の注意点

!!! warning "PostgreSQL 利用時の制約事項"
    - **自動データ移行は行われません**: SQLite から PostgreSQL へ切り替える場合、データは自動移行されません。必要に応じて事前取得した `.jfbak` バックアップからの復元または検証環境での事前確認を実施してください。
    - **`--data-dir` は SQLite のみ対象です**: CLI の `--data-dir` 引数による DB パス上書きは SQLite 使用時のみ適用されます。
    - **SQLite 専用スキーマ補完**: 起動時の自動カラム補完 (`EnsureSqliteSchemaColumnsAsync`) は SQLite のみを対象としています。PostgreSQL 環境でメジャー／マイナーバージョンを更新する際は、必ず事前に `pg_dump` と `.jfbak` バックアップを取得し、テスト環境で起動・スキーマ互換性を確認したうえで本番へ適用してください。

標準構成へ戻す場合は、`Database:Provider` を `"Sqlite"`、`Database:ConnectionString` を `"Data Source=data/jinraiftpd.db"` へ戻してサービスを再起動してください。

