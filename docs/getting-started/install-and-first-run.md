# インストールから初回起動まで

初めて JinraiFTPD を導入する管理者向けに、パッケージのダウンロードから初回セットアップ完了・ダッシュボード確認までの手順を 5 ステップで解説します。

## Step 1: ダウンロードとチェックサム確認

[GitHub Releases 最新版ページ](https://github.com/momo-i/JinraiFTPD/releases/latest) から、利用する OS・形態に合ったパッケージと `SHA256SUMS.txt` をダウンロードします。

!!! note "オフライン環境でのリンク利用"
    ダウンロードリンクはインターネット接続時のみ利用できます。閉域網サーバーへ導入する場合は、インターネット接続端末でファイルと `SHA256SUMS.txt` を取得し、ハッシュ検証後に持ち込んでください。

### チェックサム検証例

=== "Windows (PowerShell)"
    ```powershell
    Get-FileHash .\JinraiFTPD-Setup-v1.10.2.exe -Algorithm SHA256
    # SHA256SUMS.txt 内の同一ファイル行とハッシュが一致することを確認
    ```

=== "Linux (bash)"
    ```bash
    sha256sum -c SHA256SUMS.txt --ignore-missing
    ```

## Step 2: インストール & サービス起動

### Windows インストーラー (`JinraiFTPD-Setup-v1.10.2.exe`) — 推奨

1. インストーラーを起動し、表示言語・インストール先・データフォルダ (`DataDirectory`、既定 `C:\ProgramData\JinraiFTPD\data`) を指定します。
2. FTP / Implicit FTPS / 管理 Web UI / PASV ポートを設定します。次へ進む際に待受ポート競合チェックが自動実行されます。
3. **「Windows サービスとして登録する」** および **「Windows 起動時に自動起動し、インストール直後に開始する」** を有効にしてインストールを完了します。
4. 完了画面で **「Web UI を起動する」** をチェックしたまま終了すると、既定ブラウザで管理画面が開きます。

### Windows ポータブル ZIP (`jinraiftpd-server-win-x64-singlefile-v1.10.2.zip`)

展開後、管理者権限の PowerShell で初回ポート設定・管理画面アクセス設定および Windows サービス登録を行います。コンソールで直接起動する場合は `.\JinraiFTPD.Host.exe run`（フォアグラウンド）または `.\JinraiFTPD.Host.exe start`（`run --background` の別名）を実行してください。引数なしで実行すると Usage と公式ドキュメント URL が表示され、終了コード `1` で終了します。

```powershell
.\JinraiFTPD.Host.exe setup
.\JinraiFTPD.Host.exe service install --start-mode auto
.\JinraiFTPD.Host.exe service start
```

### Linux パッケージ (DEB / RPM / `tar.gz`)

DEB / RPM パッケージ導入後、対話型セットアップを実行して `systemd` サービスを有効化・起動します。

```bash
# DEB (Debian / Ubuntu)
sudo dpkg -i jinraiftpd_1.10.2_amd64.deb

# RPM (RHEL / Fedora)
sudo rpm -Uvh jinraiftpd-1.10.2-1.x86_64.rpm

# 初回ポート・管理画面アクセス設定と systemd サービス起動
sudo /opt/jinraiftpd/JinraiFTPD.Host setup
sudo systemctl status jinraiftpd
```

!!! note "Linux 起動時の注意"
    - Linux サーバーモードは `root` (`UID=0`) での直接起動をブロックするため、通常運用は `sudo systemctl start jinraiftpd`、手動検証時は `sudo -u jinraiftpd /opt/jinraiftpd/JinraiFTPD.Host run`（バックグラウンド起動時は `start` または `run --background`）を使用してください。検証用例外として `--allow-root` / `JINRAIFTPD_ALLOW_ROOT=1` を指定でき、`setup` 等の保守サブコマンドは対象外です。
    - `setup` ではポート設定に加えて管理画面待受 IP・アクセス許可リストを設定し、ワンタイムシード (`management-access.seed.json`) を出力します。次回起動時に DB へ自動反映・監査ログ記録された後に削除されます。
    - `systemd` 稼働時は `/var/log/messages` の肥大化・汚染を防ぐため `StandardOutput=null`・`StandardError=journal` で警告・エラーのみ journald へ出し、通常の INFO ログは `--log-dir` (`/var/log/jinraiftpd`) 配下へ集中出力します。
    - Web UI はバイナリ内蔵配信のため、空の `wwwroot` ディレクトリは作成されません。

## Step 3: 管理画面へ初回アクセス

ブラウザから以下の URL を開きます (インストール時に管理ポートを変更した場合はそのポートを指定してください)。

```text
https://127.0.0.1:8443
```

初回起動直後は自己署名 TLS 証明書を使用しているため、ブラウザに保護警告が表示されます。ローカルまたは信頼済み管理ネットワークからの接続であることを確認したうえで、ブラウザの「詳細設定」→「アクセスする (安全ではありません)」等から先へ進んでください。

!!! tip "本番運用時の TLS 証明書"
    初回セットアップ完了後は、[TLS 証明書・ACME](../screens/tls-certificates.md) から Let's Encrypt 自動更新証明書または社内 CA 発行証明書を適用することを推奨します。

## Step 4: 初回セットアップウィザード完了

未初期化状態で管理画面を開くと、6 ステップの初回セットアップウィザードが表示されます。データディレクトリ内に生成されたワンタイムトークン (`bootstrap.token`) を確認して進めてください。

- **Windows サービス版**: `C:\ProgramData\JinraiFTPD\data\bootstrap.token`
- **Windows ポータブル版**: `./data/bootstrap.token`
- **Linux パッケージ版**: `/var/lib/jinraiftpd/bootstrap.token`

![初回セットアップウィザード画面](../assets/screenshots/bootstrap-wizard.png)

1. **Step 1**: ブートストラップトークンを入力し、最高管理者 (`SuperAdmin`) のユーザー名・パスワード・TOTP MFA を設定します。
2. **Step 2**: FTP 初期グループ (管理グループ・一般グループ) を作成します。
3. **Step 3**: 初期 FTP 管理ユーザーを作成します。
4. **Step 4**: 仮想 FTP ルート (`/`) と物理フォルダのマウント先を設定します。
5. **Step 5**: FTPS サーバー証明書を設定します (任意)。
6. **Step 6**: ネットワーク・セキュリティ基本設定を確認し、初回セットアップを完了します (任意)。

## Step 5: ログイン & ダッシュボード確認

セットアップ完了後、作成した管理者アカウントでログインします。

![管理者ログイン画面](../assets/screenshots/login.png)

ログイン後はダッシュボードが表示され、サーバー稼働状態・待受ポート・アクティブセッション・システムログを確認できます。

![ダッシュボード画面](../assets/screenshots/dashboard.png)

### 次のステップ

- [仮想フォルダ (VFS)・マウント](../screens/vfs-and-mounts.md): 公開フォルダやアクセス権 (ACL) の追加
- [ストレージ・保持ポリシー](../screens/storage-and-retention.md): SMB / CIFS 資格情報プロファイル・ネットワーク共有・仮想ドライブレターの登録
- [TLS 証明書・ACME](../screens/tls-certificates.md): FTPS / 管理画面の正式な TLS 証明書設定・ファイル監視自動更新
- [管理者・セキュリティ](../screens/admin-and-security.md): パスキー登録・追加管理者の作成・定期自動バックアップ設定

