# はじめに

本ページでは、JinraiFTPD の基本構成、起動確認、初回セットアップウィザード、および管理画面へのログイン手順を説明します。

ダウンロードから初回起動・ダッシュボード確認までの手順を最初から順に確認したい場合は、[インストールから初回起動まで](getting-started/install-and-first-run.md) を参照してください。

## 動作構成の概要

JinraiFTPD は以下の 2 つのコンポーネントと管理 UI で構成されます。

- **JinraiFTPD.Host (.NET 10)**: 設定・DB・認証・VFS・アクセス権判定・管理 API を担当する信頼境界です。
- **jinraiftpd-engine (Rust)**: FTP / Explicit FTPS / Implicit FTPS / SFTP v3 の通信処理と転送を担当するネットワークエッジです。
- **管理 UI**: Web 管理画面 (ブラウザ) および Desktop 管理アプリ (Avalonia GUI) から同じ管理 API を操作します。

## サービスの起動状態の確認

### Windows の場合

インストーラーから導入した場合、Windows サービスとして登録できます。

- 新規インストール時は、データフォルダ (`DataDirectory`、既定 `C:\ProgramData\JinraiFTPD\data`) を指定できます。`/DATADIR=` コマンドライン引数にも対応しています。
- 更新・再インストール時は、前回の言語選択と既存のデータフォルダが自動で引き継がれ、選択画面はスキップされます。
- インストーラーの言語選択は自動判定 (`ShowLanguageDialog=auto`) で動作します。日本語 / 英語 Windows 環境での新規インストール時は自動で該当言語が選択され、手動で言語を指定する場合は `/LANG=english` または `/LANG=japanese` コマンドライン引数を付与してください。
- 完了画面では「JinraiFTPD サービスを開始する」と「Web UI を起動する」が連動します。サービス開始が有効な状態で完了すると、起動待機 (最大 15 秒) 後に通常ユーザー権限の既定ブラウザで管理画面が開きます。
- 「サービス」管理ツール (`services.msc`) で `JinraiFTPD` の状態を確認します。
- 既定では管理画面は `https://localhost:8443` (またはインストール時に指定したポート) で待ち受けます。

### Linux の場合

RPM / DEB パッケージ導入後は `systemd` でサービスを管理します。

```bash
sudo systemctl status jinraiftpd
sudo journalctl -u jinraiftpd -n 50 --no-pager
```

!!! note "Linux での安全な起動と Web UI 配信"
    - サーバー起動モードではセキュリティ保護のため `root` (`UID=0`) での直接起動をブロックします。通常運用では `sudo systemctl start jinraiftpd`、手動検証時は `sudo -u jinraiftpd /opt/jinraiftpd/JinraiFTPD.Host run`（バックグラウンド起動時は `start` または `run --background`）を使用してください。コンテナや検証環境で例外的に許可する場合のみ `--allow-root` (または環境変数 `JINRAIFTPD_ALLOW_ROOT=1`) を指定できます。なお `setup` や `service` などの保守サブコマンドは本ガードの対象外です。
    - `systemd` 稼働時は `/var/log/messages` の汚染を防ぐため `StandardOutput=null`・`StandardError=journal` で警告・エラーのみ journald へ出力し、通常ログは `--log-dir` (`/var/log/jinraiftpd`) 配下へ集中出力します。
    - Web 管理 UI の静的アセットは実行バイナリへ内蔵されているため、インストールおよび起動時に空の `wwwroot` ディレクトリは作成されません。

## 初回セットアップウィザード

初回起動時は、セキュリティ保護のためデータディレクトリ内にブートストラップトークン (`bootstrap.token`) が生成されます。

1. ブラウザで管理画面へアクセスします。
2. 画面の案内に従い、以下の項目を順に設定します。
   - **Step 1**: ブートストラップトークンの確認と最高管理者 (`SuperAdmin`) アカウント・TOTP MFA の作成
   - **Step 2**: FTP 初期グループ (管理グループ・一般グループ) の作成
   - **Step 3**: 初期 FTP 管理ユーザーの作成
   - **Step 4**: 仮想 FTP ルート (`/`) および物理パスの設定
   - **Step 5**: FTPS サーバー証明書の設定 (任意)
   - **Step 6**: ネットワーク・セキュリティ基本設定および完了 (任意)
3. セットアップ完了後は、作成した管理者アカウントでログインします。

![管理者ログイン画面 (パスキー対応)](assets/screenshots/login.png)

!!! tip "セキュリティの推奨事項"
    初期セットアップ完了後は、できるだけ早く [管理者・セキュリティ](screens/admin-and-security.md) で MFA (TOTP) または Passkey を有効化してください。

## CLI からの管理操作

`JinraiFTPD.Host` 実行ファイルは、管理画面が開けない場合やスクリプト連携時のための CLI コマンドを提供します。主なサブコマンドは [ヘルプ・アップデート](screens/help-and-updates.md) を参照してください。

