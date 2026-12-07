# 06. 管理API多層認証・画面仕様・ブランディング・入力制約ルール

## 0. プロダクト表示名 (`JinraiFTPD`) ＆ アイコンアセット仕様
- **プロダクト表示名**: **`JinraiFTPD`**（既存の C# 名前空間 `VirtualFTP.*`・プロジェクト構成・互換性は維持し、表示名・アセンブリタイトル・FTPS バナー・配布パッケージ名へ統一反映する）。
  - Web UI（`wwwroot/index.html`）の `<title>`、ヘッダー・サイドバーブランド、`SCR-002` / `SCR-003` 画面タイトル、Desktop GUI（`VirtualFTP.Desktop`）のウィンドウタイトル・ヘッダー・サイドバーブランド・`SCR-002` / `SCR-003` 画面タイトルを `JinraiFTPD` へ統一する。
  - TOTP（`otpauth://`）の Issuer 名は `JinraiFTPD`（`TotpQrHelper`）。既存登録済みアカウントの TOTP 検証（シークレット検証）には影響しない。
  - `SCR-040` の既定 `serverName` および Rust Engine の FTPS Welcome バナー既定値は `JinraiFTPD`。
  - リリースパッケージ（`scripts/publish.ps1` / `scripts/publish.sh`）の出力アーカイブ名は `artifacts/jinraiftpd-server-<rid>-v<Version>.zip`（Linux は `.tar.gz`）および `artifacts/jinraiftpd-desktop-<rid>-v<Version>.zip`（Linux は `.tar.gz`）。
- **アイコンアセット構成（`scripts/generate-icon.ps1` により `assets/app-icon.png` から自動生成）**：
  - マスター PNG：`assets/app-icon.png`
  - Windows マルチサイズアイコン：`assets/app-icon.ico`（`16x16`, `32x32`, `48x48`, `64x64`, `128x128`, `256x256` の 6 サイズを内包）。`VirtualFTP.Host.csproj` および `VirtualFTP.Desktop.csproj` の `<ApplicationIcon>..\..\assets\app-icon.ico</ApplicationIcon>` に設定。
  - Avalonia Desktop UI：`src/VirtualFTP.Desktop/Assets/app-icon.ico`（`MainWindow` の `Icon="avares://VirtualFTP.Desktop/Assets/app-icon.ico"`）および `src/VirtualFTP.Desktop/Assets/app-icon.png`（ヘッダー＆サイドバーのロゴ表示）。
  - Web 管理 UI：`src/VirtualFTP.Management.Api/wwwroot/favicon.ico`（`<link rel="icon" type="image/x-icon" href="/favicon.ico" />`）および `src/VirtualFTP.Management.Api/wwwroot/app-icon.png`（`<link rel="icon" type="image/png">` およびヘッダー＆サイドバーのロゴ表示）。

## 1. 管理API (`VirtualFTP.Management.Api`) 多層認証・セッション維持・CSRF 仕様
1. **Password + TOTP (MFA)**：`POST /api/v1/auth/login` → `POST /api/v1/auth/totp`（Argon2id検証後、短期MFAトークン発行［TTL 5分・`hasPasskeys` フラグ返却］、6桁TOTP ±30秒許容＋リプレイ防止またはリカバリーコード検証）。`totp_enabled || hasPasskeys` の場合に `requiresMfa: true` とする。
   - **アカウントロックアウト ＆ ユーザー列挙防止**：`adminLockoutEnabled`（既定 `true`）有効時、パスワード認証または MFA 検証を合算して連続 `adminMaxFailedAttempts` 回（既定 `5`）失敗するとアカウントをロックする（`adminLockoutDurationHours` が `0` の場合は無期限、`> 0` の場合は現在時刻 + 時間後に自動解除、成功時は `failed_login_count` リセット）。ロック中も攻撃者へロック有無を推測させないため HTTP 応答は通常の認証失敗と同じ `401 Unauthorized`（「ユーザー名またはパスワードが正しくありません。」／「認証コードが正しくありません。」）とし、WARN テレメトリおよび監査ログ（`ADMIN_LOCKOUT` / `ADMIN_LOGIN_LOCKED` / `ADMIN_LOGIN_MFA_FAILED`）を記録する。
   - **FTPS 認証ロックアウト**：`DbUserAuthenticator`（`VirtualFTP.Host`）も同様に `ftpLockoutEnabled`（既定 `true`）・`ftpMaxFailedAttempts`（既定 `5`）・`ftpLockoutDurationHours`（既定 `0`=無期限）を適用し、ロック中または試行上限到達時は `ErrorCode.AuthInvalidCredentials`（Rust Engine 側で `530 Login incorrect.` へマップ）を返却、WARN テレメトリおよび監査ログ（`FTP_USER_LOCKOUT` / `FTP_LOGIN_LOCKED` / `FTP_LOGIN_FAILED`）を記録する。
   - **ロック解除 API**：`POST /api/v1/admin/users/{id}/unlock`（`SuperAdmin` 限定、`ADMIN_USER_UNLOCK` 監査ログ）および `POST /api/v1/ftp/users/{id}/unlock`（`Operator`/`SuperAdmin` 可、`FTP_USER_UNLOCK` 監査ログ。サーバー再起動不要で即時ログイン可能）。
   - **CLI リカバリー ＆ 保守コマンド一覧（`VirtualFTP.Host.exe`）**：
     - 引数なし、または `--data-dir <パス>` のみ指定時は Kestrel / Rust エンジンを起動するサーバーモードで動作する。それ以外のサブコマンド／オプション指定時はサーバーを起動せず CLI モードで即時終了する（引数不足・未知のコマンド／オプション指定時は `stderr` へエラーと該当 Usage を出力し終了コード `1`）。
     - **グローバルオプション**：`--data-dir <パス>`（相対パスはカレントディレクトリ基準で絶対パスへ正規化。SQLite DB `virtualftp.db`・管理 HTTPS PFX・FTPS DER 証明書・`bootstrap.token` の格納先を実行時に上書き可能で、サーバー起動および全サブコマンドと併用可）。
     - `help` / `-h` / `--help`：全サブコマンドおよびグローバルオプションの一覧を表示して終了コード `0`（各サブコマンド後ろに `-h` / `--help` 指定時はそのコマンド専用の Usage を表示）。
     - `version` / `-v` / `--version`：JinraiFTPD Host バージョン、.NET ランタイム、同梱 Rust エンジンバージョン（`virtualftp-engine --version`）を表示して終了コード `0`。
     - `admin unlock --user <管理者IDまたはユーザー名> [--data-dir <パス>]`：ロック状態・失敗回数を解除し、`CLI_RECOVERY` 監査ログを記録。
     - `admin reset-password --user <管理者IDまたはユーザー名> [--data-dir <パス>]`：対話マスク入力2回＋複雑性チェックでパスワードを再設定しロック解除（平文引数 `--password`/`-p`/`--pass` は明示拒否）、`CLI_RECOVERY` 監査ログを記録。
     - `admin reset-mfa --user <管理者IDまたはユーザー名> [--yes | -y] [--data-dir <パス>]`：TOTP・パスキー双方紛失時の緊急復旧用。確認プロンプト（`--yes` でスキップ可）後に `admin_webauthn_credentials` を全削除、TOTP シークレットを再生成して新しい Base32 キーと `otpauth://` URI を標準出力へ表示するとともにロックを解除し、`CLI_RECOVERY` 監査ログ（シークレットは含めない）を記録。
2. **Passkey (WebAuthn / FIDO2：Windows Hello / セキュリティキー)**：`Fido2` 4.3.3 を用いて `WebAuthnPasskeyService` で実装（チャレンジ TTL 5分インメモリ保持・単回消費・RP ID はリクエスト `Host` から動的解決し、`Origin` ヘッダ一致かつ HTTPS または `localhost` を厳格検証、IP アドレス直接アクセス時は `400 BadRequest` 案内返却）。
   - 登録（認証済み管理者）：`POST /api/v1/auth/passkeys/register/options` → `/verify`（`admin_webauthn_credentials` へ保存＋監査ログ `PASSKEY_REGISTER`）。
   - 管理（認証済み管理者）：`GET /api/v1/auth/passkeys`・`DELETE /api/v1/auth/passkeys/{id}`（自アカウント所有資格情報のみ削除可＋監査ログ `PASSKEY_DELETE`）。
   - 認証（一次認証後 MFA）：`POST /api/v1/auth/passkeys/login/options`（`mfaToken` 消費せず保持）→ `/verify`（署名・`sign_count` クローン検知検証後に `mfaToken` 単回消費・セッション Cookie + Bearer Token 発行・監査ログ `ADMIN_LOGIN_PASSKEY`、失敗時は TOTP フォールバック可能）。
   - ※ 旧モック互換ルート `POST /api/v1/auth/passkey/options` / `verify` は後方互換として存置。
3. **Ed25519 公開鍵チャレンジ認証**：`POST /api/v1/auth/pubkey/challenge`（32Bナンス・TTL30秒） → `/verify`（Avalonia Desktop GUI がOSキーストア秘密鍵で署名）。
4. **スコープ付き API トークン**：Bearer トークン認証（DBにはSHA-256ハッシュのみ保存）。
5. **ローカルOS権限自動認証**：`POST /api/v1/auth/local-bootstrap`（Loopback限定、特権ディレクトリのローカルブートストラップトークン検証）。
6. **インメモリ・セッション維持（F5・ブラウザ再オープン対応）＆ セッションタイムアウト**：
   - 暗号学的乱数 32 バイト（Base64Url）でセッション ID を生成し、サーバーのインメモリ（`ManagementSessionService` の `ConcurrentDictionary`）のみで保持（DB 永続化を行わないことで、サーバー再起動時に全セッションを確実失効）。
   - Desktop 向け Bearer Token 認証を維持しつつ、ログイン・MFA 検証完了時に認証 Cookie `jinrai_session`（`HttpOnly = true`, `Secure = true`, `SameSite = Strict`, `Path = "/"`, 永続 `Expires`）を発行。
   - **CSRF 防御**：Cookie 認証による状態変更リクエスト（`POST` / `PUT` / `DELETE` / `PATCH`）では `X-Requested-With: JinraiFTPD` ヘッダーまたは同一 `Origin` を必須検証し、未充足時は `403 Forbidden` を返却。
   - **スライディングタイムアウト**：`adminSessionTimeoutSeconds`（既定 `0` = 無限）が `> 0` の場合、各リクエストで `LastAccessedAt` からの経過秒数を検証し、超過時はセッション破棄＋`401 Unauthorized` を返却（有効時は `LastAccessedAt` を現在時刻へ更新）。
   - **セッション確認・多重ログイン制御・アクティブセッション強制ログアウト**：
     - **多重ログイン制御 (`adminConcurrentSessionPolicy`)**：`Allow`（既定・複数端末併用可）、`SingleLatestWins`（後勝ち・新規ログイン時に同一管理者の他セッションを強制切断＋`ADMIN_SESSION_REPLACED` 監査ログ）、`SingleFirstWins`（先勝ち・有効な既存セッション存在時は `409 Conflict`「このアカウントはすでに別の端末でログイン中です。」で拒否＋`ADMIN_LOGIN_CONFLICT` 監査ログ）をサポート。タイムアウト超過済みセッションは一覧取得・先勝ち判定時に自動掃除する。
     - **保持メタデータ ＆ 生トークン非公開**：各セッションにはハッシュ短縮 `sessionId`（`sess_...`）・`clientType`（`WebUI` / `Desktop`：`X-Jinrai-Client` / `User-Agent` 判定）・`remoteIpAddress`・`createdAtUtc`・`lastAccessedAtUtc` を保持し、一覧 API へ生のセッショントークンは一切露出しない。
     - **アクティブセッション管理 API**：`GET /api/v1/auth/session`（有効時はユーザー情報・ロール・タイムアウト秒数、無効・タイムアウト・強制ログアウト時は `401`＋Cookie 削除）、`POST /api/v1/auth/logout`（インメモリ即時削除＋Cookie 削除＋監査ログ）、`GET /api/v1/auth/sessions`（`SuperAdmin` は全管理者・一般管理者は自分自身のみ＋`isCurrentSession` フラグ）、`DELETE /api/v1/auth/sessions/{sessionId}`（`SuperAdmin` は任意セッション・一般管理者は自セッションのみ可、他者指定は `403`＋`ADMIN_SESSION_REVOKE` 監査ログ）、`POST /api/v1/auth/sessions/revoke-others`（`SuperAdmin` は全他管理者含む全他セッション・一般管理者は自分の他端末セッション一括削除＋`ADMIN_SESSION_REVOKE_OTHERS` 監査ログ）。
   - **Web UI 起動時復元 ＆ 401 復帰**：`DOMContentLoaded` 時に `bootstrap-status` に続けて `GET /api/v1/auth/session` を確認し、有効セッションがあれば `SCR-003` を表示せず `SCR-010` へ直接復帰。稼働中に `401` を受信した場合は `SCR-003` へ遷移し「セッションが終了しました（タイムアウト、強制ログアウト、またはサーバー再起動）。」と通知表示する。
   - **サーバー通信断検知・操作ブロック・自動再接続復帰（Web UI ＆ Desktop 完全共通）**：
     - **軽量ヘルスチェック（`GET /api/v1/system/health`）**：認証不要で `hostStatus`, `engineStatus`, `isEngineConnected`, `isInitialized` を返却する。Web UI（`wwwroot/index.html`）および Desktop（`VirtualFTP.Desktop`）双方で通常 5 秒間隔（Web UI タブ非表示時は 15 秒）、切断中は 3 秒間隔で定期監視する。
     - **即時通信断検知**：全 API ラッパー（Web `api()` / Desktop `SendCheckedAsync`・`RunSafeAsync`）およびヘルスチェックでネットワークエラー・タイムアウト・HTTP `502`/`503`/`504` を検知した瞬間に `isServerConnected = false`（Desktop は `IsConnectionLost = true`）へ遷移し、内部稼働状態（Host/Engine）を更新してダッシュボード自動更新を一時停止する（なお画面右上の認証ステータス表示は簡素化方針に基づき `未ログイン` または `ID: <ログインしたユーザーID>` のみを表示し、ロールや `Host: ～ / Engine: ～` バッジはヘッダへ表示しない）。
     - **操作ブロック ＆ 切断オーバーレイ**：通信断中は左サイドバー遷移・ログアウト・全フォーム操作をブロック（Web UI `inert`＋オーバーレイ／Desktop `IsEnabled="{Binding IsInteractionEnabled}"`＋バナー）し、「サーバーとの接続が切断されました。再接続を待機しています…（今すぐ再試行）」を表示する（Desktop は「接続先設定（SCR-001）へ戻る」ボタンも併設）。
     - **再接続時の自動セッション再検証**：サーバー応答復帰時は即座に `GET /api/v1/auth/session` を検証し、`200 OK` なら現在画面を維持して自動更新を再開、`401 Unauthorized`（サーバー再起動によるセッション破棄）ならオーバーレイ解除のうえ `SCR-003` へ遷移し「サーバーへ再接続しました。再度ログインしてください。」と通知する（未初期化時は `SCR-002` へ遷移）。
7. **管理用 Web UI / API アクセス元制御（ACL：単一 IP / CIDR / ホスト名）**：
   - `ManagementAccessControlMiddleware` を Kestrel パイプライン最前段（静的ファイル配信・`AdminAuthMiddleware`・エンドポイントより前、Named Pipe/Unix Socket 内部 gRPC IPC のみ除外）に配置し、IPv4-mapped IPv6（`::ffff:127.0.0.1` 等）を正規化して評価する。
   - **設定項目**：`managementAllowedClients`（単一 IPv4/IPv6、CIDR［`192.168.1.0/24` / `fe80::/10` / `0.0.0.0/0` / `::/0`］、ホスト名/FQDN 配列、既定 `["127.0.0.1", "::1"]`）および `managementAlwaysAllowLocalhost`（既定 `true`）。ホスト名は `Dns.GetHostAddressesAsync` 結果を 60 秒キャッシュし、DNS 解決失敗時は安全側（不一致）として継続する。
   - **自己ロックアウト防止 ＆ 即時反映**：`PUT /api/v1/settings` 時にリクエスト元 `RemoteIpAddress` が新しい許可リスト（`managementAlwaysAllowLocalhost` 含む）に一致しない場合は `400 Bad Request`（「現在の接続元 IP が許可リストに含まれていないため保存できません。」）で拒否。保存成功時は再起動不要で `ManagementAccessControlService.UpdatePolicy(...)` に即時反映する。非許可アクセスは即座に `403 Forbidden` を返し、WARN ログおよび監査ログ `MANAGEMENT_ACCESS_DENIED` を記録する。

## 2. 認証・初期化状態によるメニュー遷移と統合画面仕様（Web / Desktop 完全パリティ）
Web管理画面（`wwwroot/index.html`）と Avalonia Desktop GUI（`VirtualFTP.Desktop`）で共通のプロダクト名（`JinraiFTPD`）・アイコン・画面ID・状態遷移・RBAC制御（`SuperAdmin` / `Operator` / `Auditor`）・全画面機能パリティ（`SCR-002` 6ステップウィザード、`SCR-010` 3ペイン監視、`SCR-020` 統合ユーザー管理、`SCR-030` 統合 VFS & ACL、`SCR-040` RaidenFTPD サーバー設定＋ログ設定＋管理画面セッションタイムアウト、`POST /api/v1/auth/logout`・`401` セッション失効復帰）を採用する。

### 2.1 初期化・認証状態に応じた左メニュー＆画面遷移制御
- **Web UI（`wwwroot/index.html`）**：
  - 未初期化（`isInitialized == false`）：`SCR-002` のみ表示。
  - 初期化済み・未ログイン：`SCR-002` を非表示化し `SCR-003` へ遷移。
  - ログイン済み：`SCR-002`・`SCR-003` を非表示化し、管理メニューと上部「ログアウト」ボタンを表示。
- **Desktop GUI（`VirtualFTP.Desktop` 4状態制御）**：
  - **状態 1（未接続：起動直後・サーバー未選択・接続エラー時）**：左メニューは **`SCR-001 接続先サーバー選択` のみ** を表示（`SCR-002` / `SCR-003` / 管理メニューは非表示）し、メイン領域に `SCR-001` を表示。
  - **状態 2（接続完了・未初期化 `isInitialized == false`）**：左メニューに `SCR-001` と **`SCR-002 初回ブートストラップ`** を表示し、自動的に `SCR-002` へ遷移。
  - **状態 3（接続完了・設定済み `isInitialized == true` かつ未ログイン）**：`SCR-002` を非表示のまま維持し、左メニューに `SCR-001` と **`SCR-003 管理者ログイン/MFA`** を表示して自動的に `SCR-003` へ遷移。
  - **状態 4（ログイン完了後・認証済み）**：`SCR-001`・`SCR-002`・`SCR-003` を左メニューから隠し、ロール別管理メニューを表示して `SCR-010` へ遷移。ヘッダーに **「ログアウト」**（状態 3 へ復帰）および **「サーバー切断」**（状態 1 へ復帰）ボタンを表示。

### 2.2 画面一覧（統合構成）
- **認証・接続・初回セットアップ**：
  - `SCR-001` **接続先サーバー選択（Desktop固有）**：
    - `DesktopSettingsStore` により `%LOCALAPPDATA%/JinraiFTPD/desktop-settings.json`（クロスプラットフォーム時は `SpecialFolder.LocalApplicationData` 配下）へ接続成功 URL 履歴を永続化（前後空白・末尾スラッシュ正規化、重複時は最新先頭移動、最大 20 件、起動時は直近接続先または未保存時 `https://127.0.0.1:8443` 自動設定、破損時は安全フォールバック）。
    - 手入力 `TextBox`＋履歴選択 `ComboBox` の双方向同期と「履歴削除」ボタン（入力/選択中 URL が保存済み履歴へ正規化一致するときのみ有効）を備える。
    - `Local Bootstrap Token` 入力および「ローカルOS自動接続 (local-bootstrap)」は初期状態閉じた `Expander`（「初回ローカル初期化用（詳細）」）内へ格納し、`?` ヘルプボタン（ツールチップ＋クリック展開説明）を併設する。
  - `SCR-002` **初回セットアップウィザード（全6ステップ・ステップインジケーター・Step 2〜6 `< 戻る` ボタン・冪等再実行対応）**：
    1. **Step 1（必須＋任意パスキー追加）**：Web/Desktop SuperAdmin 作成 → `QRCoder`（`PngByteQRCode`）による正規 PNG QR コード（`qrCodeDataUrl`）、Base32 シークレットコピー、読み取り専用バックアップコード一括コピー → 6桁 TOTP コード疎通検証。TOTP 検証成功時は自動遷移せず Step 1 内に **「✓ TOTP 認証の設定が完了しました」バッジ** と **「パスキーを今すぐ登録する（任意：Windows Hello / セキュリティキー）」パネル** を展開し、デバイス名入力・登録（Web `navigator.credentials.create()` / Desktop `WindowsWebAuthnService`、複数予備キーの連続登録対応、IP 接続や非対応環境での案内表示）・**「スキップして次へ / 次へ（Step 2: FTP 初期グループ作成）」** ボタンで Step 2 へ遷移（Step 2 から `< 戻る` で戻った場合も検証済み状態と登録済みパスキー表示を冪等に保持。またはログイン画面へスキップ）。
    2. **Step 2（必須）**：FTP 管理グループ（既定 `ftp-admins`）＆ 一般グループ（既定 `ftp-users`）作成（`POST /api/v1/groups`、既存同名グループ時は既存 ID を冪等に引き継ぎ）。
    3. **Step 3（必須）**：FTP 管理ユーザー作成（既定 `ftpadmin`、ランダム「自動」パスワード生成、レベル既定 `Root`、`ftp-admins` 自動選択。戻る→再実行時は `PUT /api/v1/users/{id}` で冪等更新）。
    4. **Step 4（必須）**：仮想ルート `/` ＆ `;` 区切り複数物理パス設定（**`＋` ボタンによるサーバー側ドライブ／フォルダ参照モーダルおよび重複排除セミコロン連結対応**、「物理フォルダが存在しない場合は自動作成する」`createDirectoryIfNotExists: true` 対応、Step 2/3 のオーナー・グループ自動選択、3区分基本アクセス権初期値・`/` 初期 `Allow` ACL 登録。戻る→再実行時は `PUT /api/v1/users/{id}` のようにマウントも冪等更新）。
    5. **Step 5（任意・スキップ可）**：FTPS サーバー証明書設定（`自動生成された自己署名 TLS 証明書を使用する（規定）` または `独自の TLS 証明書（PFX または PEM 証明書＋秘密鍵）をインポートする`）。
    6. **Step 6（任意・スキップ可）**：Explicit FTPS 待受ポート（`21`）、PASV ポート範囲（`50000`〜`50100`）、PASV 外部公開 IP、最大同時接続数（`100`）、アイドルタイムアウト秒数（`300`）を保存後、`SCR-002` を非表示化して `SCR-010` へ遷移し完了サマリーを通知表示。
  - `SCR-003` **管理者ログイン/MFA**：
    - **キーボード操作 UX**：Web UI（`wwwroot/index.html` の `<form onsubmit="event.preventDefault(); ...">`）および Desktop GUI（`KeyDown` Enter 送信）の双方で、ID / パスワード入力欄のどちらからでも Enter キーで一次認証を実行可能。一次認証通過後、`hasPasskeys == false`（TOTP のみ）の場合は 6 桁 TOTP 入力欄へ自動フォーカス（Enter で MFA 検証送信）、`hasPasskeys == true` の場合は「パスキーで認証」ボタンへ自動フォーカス（Enter で認証ダイアログ起動、TOTP へ切替時は TOTP 入力欄へ自動フォーカス）する。
    - **多要素認証フロー**：`hasPasskeys == true` かつ非 IP HTTPS / `localhost` アクセス時は **「パスキーで認証（Windows Hello / セキュリティキー）」**（Web UI は `navigator.credentials.get()`、Desktop は `WindowsWebAuthnService` によるネイティブ `webauthn.dll` P/Invoke）をプライマリ提示し、常に **TOTP 6桁コード / リカバリーコード** へのフォールバック切替を許可。IP 直接アクセス時は案内バナーを表示。
- **監視・運用（旧 `SCR-011`・`SCR-012` をダッシュボードへ統合し左メニューを整理）**：
  - `SCR-010` **ダッシュボード（RaidenFTPD 3ペイン監視コンソール、`GET /api/v1/dashboard/snapshot`）**：
    - **ヘッダー制御バー**：`リアルタイム更新` ON/OFF（OFF時は自動通信・再描画を完全停止、`2秒`/`5秒`/`10秒`間隔選択）、`更新`手動取得ボタン、`ログクリア`ボタン、合計速度サマリー（`Out/In KB/s`・累計転送量）。
    - **上部ペイン（`SYSTEM LOG`）**：直近 200 件までの `INFO` 以上運用イベント（`[INFO]` `[DL]`/`[UL]`/`[DEL]`/`[MKDIR]`/`[REN]` 1行サマリー・`[NOTICE]` 認証/起動・`[WARN]` 異常ログイン/切断/ACL `550`・`[ERROR]`/`[FATAL]`）をレベル別カラーバッジ付きでライブ表示し、`表示ログレベル` ドロップダウン（既定 `INFO` / `NOTICE` / `WARN` / `ERROR`）および自動最下部スクロール ON/OFF を提供（`DEBUG`/`TRACE` は UI を汚さずログファイルへ分離）。履歴全文検索・ハッシュチェーン検証は `SCR-043` に保持。
    - **左下ペイン（`SERVER BROWSER` ツリー）**：`[サーバー名] FTP` ルート → `N clients` → `username : lastCommand` 子ノード。右クリックコンテキストメニューおよびボタンによるセッション強制切断（Kick：`POST /api/v1/sessions/{id}/disconnect` → `ISessionManager`＋`ForceDisconnectSessionCommand`）。
    - **右下ペイン（詳細インスペクター `設定`/`数（値）` 表）**：ルート選択時はサーバー全体ステータス9項目（`アドレス`, `LAN IP`, `ポート`, `最大ユーザー`, `タイムアウト`, `スタートアップ時間`, `サーバー状態`, `アウトプット`, `インプット`）、クライアント選択時はセッション詳細19項目（`接続元 IP`, 非同期キャッシュ `ドメイン`, `コメント`, `今のバーチャルディレクトリ`, DL/UL速度・累計, `トランスファー`, `クライアントタイプ`, `リアルタイムの速度`, `転送残り時間`, `接続時間`, `無活動時間`, `レート`, ユーザー累計転送量, `レベル`, `グループ`）を表示。
- **ユーザー管理（旧 `SCR-020` / `SCR-021` / `SCR-022` を統合）**：
  - `SCR-020` **FTPユーザー管理（RaidenFTPD スタイル統合画面）**：
    - 全9列（`user`, `lvl`, `group`, `enable`, `expiration`, `last online`, `up`, `down`［自動単位変換/`never`表示］, **`lock`（ロック状態バッジ：`正常` / 赤バッジ `ロック中（無期限）`・`ロック中（残り ○時間○分）`）**）の列ヘッダークリック昇順・降順ソート対応「全ユーザー簡易リスト」。
    - 下部アクションバー：`追加`（4ステップ新規ユーザー追加ウィザード起動・`自動` パスワード/レベル/VFSor個別ホーム/帯域・IP・3日一時アカウント設定）、`削除`、`更新`、`詳細編集`（または行ダブルクリック）、`許可` / `禁止` 即座切替（`PATCH /api/v1/users/{id}/status`）、`ロック解除`（ロック中ユーザー選択時に有効・`POST /api/v1/ftp/users/{id}/unlock`）、`グループ変更`（グループ新規作成・削除モーダル連携）。
    - **ユーザーマネージメント詳細画面（2カラム構成）**：左ペイン（ユーザー切替・`Last logon`・パスワード・グループ＋`+`新規作成・レベル・メモ・有効期限・フラグ・転送量表示＋リセット・`!IP` 許可/拒否リスト）、右ペイン（ファイルシステム切替・マウント/ACL確認・`SCR-030` ACL ジャンプ）。
- **VFS・ACL・容量（旧 `SCR-030` / `SCR-031` を統合）**：
  - `SCR-030` **VFS & マウント管理（RaidenFTPD VFS エディタ形式・左右2ペイン構成）**：
    - **サーバー側フォルダ参照 API（`GET /api/v1/system/filesystem/browse?path=...`）**：`Operator`/`SuperAdmin` 専用。`path` 未指定・空時は Windows ドライブ一覧（`DriveInfo.GetDrives()` のボリュームラベル・ドライブ種別付き）または Linux `/` を返却し、`path` 指定時はセキュリティのためファイル一覧を除外して直下のサブディレクトリのみを名前順で返却（アクセス不能サブフォルダ・システム隠しフォルダはスキップ、存在しないパスやファイル指定時は `404 Not Found`、親ディレクトリ自体の権限不足時は `403 Forbidden`）。レスポンスは `currentPath`, `parentPath`（ドライブ直下時は `null`）, `entries`（`name`, `fullPath`, `kind`, `label`）。
    - 左ペイン：登録済み `virtual path` 一覧＋`追加`（2ステップ新規マウントウィザード）＋`削除`。
    - 右ペイン：`;` 区切り複数物理パス＋**`＋` ボタン（ツールチップ「サーバー上のフォルダを参照して追加」→「フォルダーの参照」モーダル：ダブルクリック/展開・上の階層へ・パンくず・シングルクリック選択＋OK追加/キャンセル、空→`A` / `A`→`A;B` / 末尾`;`・余分空白の正規化、Windows 大文字小文字＆末尾`\`非区別の重複スキップ通知「すでに追加済みのパスです」）**（VFS 追加ウィザード Step 1 および `SCR-002` Step 4 にも同一 UI・連結ロジックを搭載）、仮想パス、オーナーユーザー/グループ選択、3区分×4権限の基本アクセス権マトリクス、Disk Quota (KB) / DL・UL 帯域制限 / CWD・LIST 強制、保存。
    - 下部折りたたみセクション：「個別ユーザー・グループ詳細 ACL 設定」（ユーザー/グループ・マウント候補ドロップダウン選択＋登録済み名前解決一覧）。
  - `SCR-032` **Quota設定 ＆ 一時ファイル手動GC（2カード統合構成・Web UI / Desktop 両対応）**：
    - **上段カード「ストレージ Quota（容量制限）管理」**：`User`/`Group` 種別と `GET /api/v1/users`・`/api/v1/groups` 由来の名前選択ドロップダウン（GUID 手入力廃止）、`MB`/`GB`/`TB` 単位選択＋`無制限 (0)` チェック＋クイックプリセット（`100 MB` / `1 GB` / `10 GB` / `100 GB`）でバイト換算保存（`PUT /api/v1/quotas`：既存 `(PrincipalType, PrincipalId, MountId)` は上書き更新し `QUOTA_UPSERT` 監査ログ記録）。インライン緑/赤フィードバック通知とスティッキー/固定ヘッダ一覧テーブル（対象種別バッジ・名前解決・可読容量・使用率プログレスバー・`displayTimeZone` 変換更新日時・編集/確認付き削除 `DELETE /api/v1/quotas/{id}`・0件案内「設定されている Quota はありません」）を備える。
    - **下段カード「一時ファイル手動 GC（ガベージコレクション）」**：説明と実行中無効化制御付き `手動 GC を実行` ボタン（`POST /api/v1/maintenance/gc-temp` → `deletedTempFiles`, `freedBytes`, `executedAtUtc`）および結果サマリーカード（成功/エラーバッジ・実行日時［`displayTimeZone` 変換］・削除ファイル数・解放容量・折りたたみ Raw JSON）を表示する。
- **システム・監査**：
  - `SCR-040` **FTP/FTPS サーバー全体設定（RaidenFTPD 高密度3ブロック統合構成）**：
    - DB一元管理方針に基づき、外部ファイルパス指定欄（VFSファイル・ユーザー/グループファイル・IP許可ファイル）および匿名（Anonymous）許可は搭載しない。
    - **ブロック1（ネットワーク・ポート・TLS・IPチェック・管理画面セッションタイムアウト）**：**デュアルスタック待受 IP 設定**（`bindIpFamily`: `"Both"`［既定：IPv4 & IPv6 両方］ / `"IPv4"` / `"IPv6"`、IPv4・IPv6 各セクションの `ipv4BindMode`/`ipv6BindMode`: `"All"` / `"Loopback"` / `"Custom"` ＆ カスタム IP 入力＋`GET /api/v1/network/local-addresses` による自ホスト保有 IP 候補ドロップダウン・直下インラインエラー。`PUT /api/v1/settings` で `INetworkInterfaceAddressProvider` により Up 状態 NIC 実在およびアドレスファミリ整合［リンクローカル `%zoneId` 許容］を厳格検証し未保有 IP は HTTP 400「指定された IP アドレス (...) はこのサーバーのネットワークインターフェースに存在しません。」を返却。旧 `bindAddress` のみの既存データも自動変換。Rust エンジン・`DualStackTcpListenerGroup` では `Both` 時に IPv4/IPv6 リスナーを独立 2 本［IPv6 は `DualMode = false` / `IPV6_V6ONLY = true` 明示］で起動し、起動ログと `SCR-010` に実待受エンドポイント `0.0.0.0:21, [::]:21` 等を表示、データチャネル PASV/EPSV も制御接続のアドレスファミリに合わせて待ち受ける） / `serverName` / `tlsVersionPolicy` (`Tls12And13` / `Tls13Only`) / `explicitFtpsEnabled`+`explicitFtpsPort` / `implicitFtpsEnabled`+`implicitFtpsPort` / `plainFtpEnabled`+`plainFtpPort`（ON時赤枠警告バナー表示）/ `requireProtP` / `managementHttpsPort` / `pasvExternalIp` + `autoDetectExternalIp` / `ipCheckMode`（`Strict`・`AfterLogin`・`None`）/ `adminSessionTimeoutSeconds`（ドロップダウン：`無限 (0秒 / 規定)`, `30秒`, `1分`, `5分`, `10分`, `30分`, `60分`, `任意の分数指定`［選択時のみ分入力欄を表示し秒換算保存］）。
    - **ブロック2（接続・プロトコル・速度制限 2カラムグリッド）**：`maxNormalUsers`（既定 `100`）/ `maxConnectionsPerIp`（既定 `10`, `0`=無制限）/ `pasvPortMin`〜`pasvPortMax`（`50000`〜`50100`）/ `idleTimeoutSeconds`（`300`）/ `globalDownloadSpeedLimitKbps` / `globalUploadSpeedLimitKbps` / `showHiddenFiles` / `checkDataConnectionIp`（既定 `true`）/ `enableReverseDnsLookup` / `disableNoopCommand` / `enableUploadCrc32Check` / `showUnauthorizedFiles`。
    - **ブロック3（転送量クォータ制御 ＆ マルチ IP 管理）**：`inputPacketQuotaEnabled`/`Mb`/`WindowMinutes`、`outputPacketQuotaEnabled`/`Mb`/`WindowMinutes`、`autoMultiIpDataConnection`、`additionalServerIps`（追加/削除）、`excludedIps`（追加/削除）。
    - **ブロック4（7段階ログレベル・日次ローテーション・保持期間ガベージ設定）**：`enableFileLogging`（既定 `true`）、`logDirectory`（既定 `logs`）、`fileLogLevel`（`TRACE`/`DEBUG`/`INFO`/`NOTICE`/`WARN`/`ERROR`/`FATAL`、既定 `INFO`）、`maxLogFileSizeMb`（既定 `50` MB）、`logRetentionDays`（`0`=無効既定 / `7`=1週間 / `30`=1か月 / `365`=1年）。
      - **出力ファイル名規則（ローカルタイム基準 `YYYYMMDD`）**：`INFO`〜`FATAL` は `logs/jinraiftpd-YYYYMMDD.log`、`DEBUG`/`TRACE` は `logs/jinraiftpd-debug-YYYYMMDD.log` へ分離出力。
      - **起動中自動日次ローテーション ＆ サイズ超過退避**：連続稼働中に 00:00 を跨ぐとスレッドセーフに旧日付ファイルを閉じて新日付ファイルへ即時切替。同日中に `maxLogFileSizeMb` を超過した場合は `jinraiftpd-YYYYMMDD.1.log`（以降 `.2.log` ...）へ連番退避。
      - **古いログ自動削除（ガベージ）**：`logRetentionDays > 0` の場合、サーバー起動時および日次ローテーション発生時に `logDirectory` 配下の `jinraiftpd-*.log` を走査し、ファイル名日付（または最終更新日時）が保持日数を超過した古いファイルを削除（当日の稼働中ファイルは絶対に削除せず、権限・ロックエラー時は `WARN` ログ／コンソール出力のみで継続）。
    - **ブロック5（管理画面 Web UI / API 待受設定・自動フォールバック）**：`managementBindAddresses`（既定 `["127.0.0.1", "::1"]`、初回ローカル限定）、`managementPort`（既定 `8443`、`managementHttpsPort` と同期）。有効な IPv4 / IPv6 アドレス（`0.0.0.0` や `::` 含む）のみ許可し空配列・不正文字列は `400 Bad Request`。
      - プリセット：`ローカルホストのみ（127.0.0.1, ::1）【既定・推奨】` / `すべてのアドレス（0.0.0.0）` / `カスタム指定（カンマ・改行区切り複数 IP）` ＋ポート入力欄。変更保存時は `requiresRestart: true` とし「管理画面の待受アドレス／ポート変更はサーバー再起動後に反映されます」と通知。
      - `VirtualFTP.Host` 起動時に DB `ftp.settings` から待受アドレス・ポートを読み込んで Kestrel を動的構成し、存在しない IP やポート競合でバインドに失敗した場合はロックアウト防止のため自動的に `127.0.0.1:8443` へフォールバックし、WARN ログ（「指定された管理待受アドレスのバインドに失敗したため 127.0.0.1:8443 へフォールバックしました」）を記録する。
    - **ブロック5直下（管理画面アクセス許可リスト IP / CIDR / ホスト名 UI）**：現在の接続元 IP（`currentClientIp`）参考表示、`ローカルホスト（127.0.0.1 / ::1）を常に許可する（ロックアウト防止・推奨）` チェックボックス、1行1エントリの複数行編集欄（`0.0.0.0/0` または `::/0` を含む場合は全ネットワーク許可警告を表示）。
    - **ブロック6（アカウントロック設定 ＆ 管理画面多重ログイン制御）**：管理画面アカウント（`adminLockoutEnabled` 既定 `true`, `adminMaxFailedAttempts` 既定 `5`［1..1000］, `adminLockoutDurationHours` 既定 `0`=無期限［0..87600］）、FTPS アカウント（`ftpLockoutEnabled` 既定 `true`, `ftpMaxFailedAttempts` 既定 `5`［1..1000］, `ftpLockoutDurationHours` 既定 `0`=無期限［0..87600］）、および「管理画面の多重ログイン制御」（`adminConcurrentSessionPolicy`: `Allow` / `SingleLatestWins` / `SingleFirstWins`、先勝ち選択時かつタイムアウト=`0`秒時は注意警告バナー表示）。変更時は `AccountLockoutPolicyService` および `ManagementSessionService` へ即時反映。
    - **ブロック7（表示タイムゾーン設定 `displayTimeZone`）**：`"auto"`（既定：クライアント OS / ブラウザ自動）・`"UTC"`・主要 IANA タイムゾーンプリセット（`Asia/Tokyo`, `America/New_York`, `America/Los_Angeles`, `Europe/London`, `Europe/Berlin`, `Asia/Singapore`, `Australia/Sydney` 等）の選択コンボボックスと現在時刻ライブプレビューを提供。DB 永続化・ログ出力・監査ハッシュチェーンの UTC ISO 8601 形式は変更せず、Web UI（`formatDisplayDateTime`）および Desktop（`DisplayTimeZoneHelper`）の両方で `SCR-010`（ログ/起動時刻）・`SCR-020`（有効期限/最終オンライン/詳細）・`SCR-042`（セッション/パスキー日時）・`SCR-043`（監査ログ/検証時刻）の全 UI 日時表示へ統一適用し、設定保存後は再読み込み不要で即時再描画する。
    - **フッター**：`OK（保存して即時適用）`（DB保存＋`Generation`インクリメント＋`IServerSettingsRuntimeNotifier` 経由で `ConfigGenerationUpdatedCommand` 配信＋`RollingLogFileSink` 即時再構成＋`ManagementAccessControlService` 即時更新＋`AccountLockoutPolicyService` 即時更新＋`ManagementSessionService` 多重ログインポリシー即時更新） / `キャンセル（再読み込み）`。
  - `SCR-041` **TLS証明書管理・ACME v2 自動取得（Web UI / Desktop 両対応・SuperAdmin 専用・全操作監査ログ記録）**：
    - **上段（2カード横並びステータス）**：現在適用中の「FTPS サーバー用」および「管理画面（Web UI / API）用」証明書（対象ドメイン CN/SAN・発行者・`displayTimeZone` 適用有効期限・残り日数バッジ［30日未満黄色・期限切れ赤］・未適用時は既定自己署名証明書フォールバック表示）。
    - **中段（登録済み証明書一覧テーブル・スティッキー/固定ヘッダ対応）**：表示名・用途・ドメイン・発行者・取得方式（ACME / 手動）・有効期限（残日数）・状態バッジ（`適用中` / `待機中` / `失効済` / `期限切れ`）・行操作（`FTPS適用` / `管理画面適用`［`POST /api/v1/certificates/{id}/apply`］、`DNS検証完了`［`POST /api/v1/certificates/{id}/acme/complete`］、`更新/再取得`［`POST /api/v1/certificates/{id}/reissue`］、`失効(Revoke)`［`POST /api/v1/certificates/{id}/revoke`：RFC 5280 理由コード `0: Unspecified` / `1: KeyCompromise` / `4: Superseded` / `5: CessationOfOperation`＋「失効後にそのまま再取得する」確認ダイアログ］、非適用・失効済の `削除`）。
    - **下段（タブ切替）**：
      - **タブ 1「無料証明書を取得（Let's Encrypt / ZeroSSL）」4ステップ・ウィザード**：
        - 上部ステップインジケーター（`1. CA ＆ 基本情報` → `2. 認証方式の選択` → `3. 方式別の詳細設定` → `4. 更新設定 ＆ 確認・実行`）および `← 戻る` / `次へ →` ナビゲーション、ステップ単位のインライン検証を備える。
        - **Step 1（CA ＆ 基本情報）**：レート制限注意書き（ステージング推奨・Revoke でレート制限はリセットされない）、その直下の **ZeroSSL 実験的警告バナー**（CA プロバイダで ZeroSSL 選択時およびドラフト復元時のみ赤枠で「ZeroSSL は現在実験的サポートであり、正常に動作する保証がありません（無料枠ではワイルドカード証明書が発行できない等の制限もあります）。本番運用・動作確認には「Let's Encrypt」のご利用を推奨します。」を表示し、他 CA 選択時は非表示）、CA 選択（Let's Encrypt 本番 `acme-v02` / ステージング `acme-staging-v02` / `ZeroSSL（DV90 + EAB 必須 / 実験的・動作保証なし）`［内部識別子は `ZeroSSL` 維持・選択時のみ EAB KID/HMAC Key 必須表示・**ZeroSSL EAB 自動取得パネル**（`POST /api/v1/certificates/zerossl/eab`、SuperAdmin 専用、`mode`: `email`［`https://api.zerossl.com/acme/eab-credentials-email`］または `apiKey`［`https://api.zerossl.com/acme/eab-credentials?access_key=...`］、15 秒タイムアウト、日本語エラー整形、機密値ログ非出力＋ハッシュチェーン監査ログ `CERT_ZEROSSL_EAB_FETCH` 記録、取得済値再利用＆日次制限注記）・折りたたみ「ZeroSSL 管理画面から手動で EAB を取得する手順」ガイド併設］ / カスタム URL［選択時のみ表示］）、適用用途（`Ftps` / `ManagementHttps` / `Both`）、証明書表示名、連絡先メールアドレス、対象ドメイン（カンマ区切り・ワイルドカード可）。
        - **Step 2（認証方式の選択）**：推奨環境の説明付き 4 カード選択 UI（① `Http01BuiltIn` 自 PC ポート 80 待受向け・② `Http01Webroot` NAT 内別 Web サーバ向け［共有フォルダ配置/リバースプロキシ専用］・③ `Dns01Manual` ポート 80 開放不要・ワイルドカード可・手動 2 ステップ・④ `ExternalHook` NAT 内別 DNS/Web サーバ自動連携向け）。ワイルドカード指定時は HTTP-01 を選択不可。
        - **Step 3（方式別の詳細設定）**：選択方式の設定のみ表示。`ExternalHook` 選択時は **モード A（既存スクリプトパス直接指定＋`JINRAI_ACME_*` 環境変数説明）** と **モード B（サンプルスクリプト生成ビルダー）** を切替可能。モード B は全 6 テンプレート（① Windows DNS PowerShell・② BIND `nsupdate` PowerShell・③ HTTP-01 SMB/`scp` 転送 PowerShell・④ HTTP-01 Tera Term マクロ 4 ファイル構成［`acme-create/cleanup.ps1` + `acme-create/cleanup.ttl`］・⑤ DNS-01 Tera Term マクロ 4 ファイル構成［SSH `nsupdate`］・⑥ 汎用カスタム PowerShell）をリアルタイム生成し、各ファイル個別の `コピー` / `ダウンロード・保存` ボタンと「配置先フォルダ（`＋` 参照可）から `create`/`cleanup` パスをフック設定へ自動セット」機能を提供。Tera Term 系テンプレートでは `ttpmacro.exe` 既定値を Tera Term 5 標準パス `C:\Program Files\teraterm5\ttpmacro.exe`（旧版 `C:\Program Files (x86)\teraterm\ttpmacro.exe` 例示）とし、生成される `.ps1` ラッパー内でユーザー指定パス → `C:\Program Files\teraterm5\ttpmacro.exe` → `C:\Program Files (x86)\teraterm5\ttpmacro.exe` → `C:\Program Files (x86)\teraterm\ttpmacro.exe` の順に自動フォールバック検出（すべて不在時はエラー表示して `exit 1`）を行う。生成スクリプトへ生パスワードは一切埋め込まず、Password 認証時は `<REPLACE_WITH_PASSWORD>` プレースホルダおよび管理者向け手動設定・ACL 保護警告を表示する。
        - **Step 4（更新設定 ＆ 確認・実行）**：自動更新（`renewBeforeDays`［既定 30日］、手動 DNS-01 時は無効化）・即時適用オプション・Step 1〜3 設定サマリー確認テーブルおよび「無料証明書を取得する」実行、取得後の `Dns01Manual` 待機 TXT パネル（個別レコード名・TXT 値コピーに加え、末尾ドット付き FQDN 形式 `<recordName>. 60 IN TXT "<txtValue>"` の「BIND9 ゾーンファイル形式（コピペ用）」複数行一括表示・コピーボタン・SOA/rndc ヒント・`dig +short TXT` 確認コマンド例を併設）および `AcmeAutoRenewalHostedService`（6時間ごと検査・ランタイム適用）連携を備える。
        - **ウィザードドラフト自動保存・再起動後再開・中止リセット（`acme_wizard_drafts` / SuperAdmin 専用）**：
          - **API**：`GET /api/v1/certificates/acme/wizard-draft`（未保存時は `hasDraft: false`、保存済みの場合はステップ位置・全入力・暗号化復号済み EAB・待機中 DNS-01 チャレンジおよび再利用可能 ZeroSSL EAB を返却）、`PUT /api/v1/certificates/acme/wizard-draft`（Upsert＋暗号化保存）、`DELETE /api/v1/certificates/acme/wizard-draft`（ドラフト＋未完了 `PendingChallenge` 証明書削除＋監査ログ `CERT_ACME_WIZARD_ABORT` 記録）。ZeroSSL API キー自体はドラフトへ一切保存しない。
          - **自動保存・自動再開・中止 UI**：SCR-041 表示時に自動復元し再開バナー（`displayTimeZone` 適用）と待機中 DNS-01 パネルを表示。EAB 自動取得成功・ステップ遷移・入力デバウンス（約 900ms）・DNS-01 開始時に自動保存して「自動保存済み HH:mm:ss」を表示。証明書取得完了時はアクティブドラフトおよび未完了 `PendingChallenge` レコードを自動削除しつつ直近 ZeroSSL EAB の「前回の EAB を再利用」を可能にし、「ウィザードを中止」ボタンは確認ダイアログ承認後に全入力と待機状態を完全リセットする。
        - **安全初期化・構造化検証エラー詳細ログ ＆ 誤切断防止（Web UI / Desktop / Backend 共通）**：
          - **初期ロードの確実な完了**：`SCR-041` 初期表示・再読込では `try / catch / finally` により「読み込み中...」状態を確実に解除し、0 件時は「未設定」「登録済み証明書はありません」、失敗時は具体的な HTTP エラーメッセージを表示する（ネットワーク断 `TypeError: Failed to fetch` / `HttpRequestException(StatusCode == null)` と通常業務 API の 4xx / 5xx 応答を明確に分離し、HTTP エラーをサーバー切断へ誤認しない）。
          - **ACME 構造化エラー・診断ログ返却**：ACME / DNS-01 検証系エンドポイント（`order` / `complete` / `reissue` / `revoke` 等）は全例外を捕捉し、プロセス切断や未処理 500 を起こさず `AcmeOperationErrorResponse`（`message`, `acmeErrorType`, `acmeErrorDetail`, `acmeStatus`, `targetDomain`, `expectedTxtRecordName`, `expectedTxtValue`, `diagnosticLogs[]`、機密鍵・トークン完全除外）を HTTP 400 / 422 / 502 で返却する。非同期ポーリング（Authorization / Order）中はヘルスチェックをブロックしない。
            - **バックグラウンド 180 秒適応ポーリング ＆ 証明書別リアルタイム進捗・再確認・ラジオ連動パネル（`verification-progress` / `acme/recheck` / Web UI & Desktop 両対応）**：
              - Authorization ポーリング上限を **180 秒（3 分）**（開始 30 秒まで 2.5 秒間隔・以降 5 秒間隔）へ延長し、`POST /api/v1/certificates/{id}/acme/complete`・`POST /api/v1/certificates/{id}/acme/recheck`（待機中証明書の CA 側 Authorization / Order ステータス再確認：1 回目即座確認で `valid`/`ready` ならチャレンジ再送信せず即発行、`pending` なら最大 180 秒再ポーリング）・`POST /api/v1/certificates/acme/order`（`Dns01Manual` 以外）・`POST /api/v1/certificates/{id}/reissue`（`Dns01Manual` 以外）はバックグラウンドジョブ（`AcmeVerificationProgressService`、証明書 ID 単位で最新進捗・ログを保持しつつ実行中重複開始時は既存ジョブへアタッチ）として即座に `202 Accepted`（`AcmeVerificationProgressResponse`）を返却する。`CertificateDetailDto` には `hasVerificationProgress` / `verificationStatus` を付与する。
              - `GET /api/v1/certificates/acme/verification-progress?certificateId={id}`（SuperAdmin 専用：未存在時は `hasProgress: false`）および `DELETE /api/v1/certificates/acme/verification-progress?certificateId={id}`（対象証明書または全体の進捗クリア・実行中時はキャンセル制御）を提供する。
              - **既定非表示 ＆ 一覧ラジオボタン再表示・閉じる/クリア分離**：SCR-041 の初期表示・右上「再読込」・他メニューからの遷移直後はサーバー上の進捗データを消去せず、進捗パネルをデフォルトで非表示・ラジオ未選択状態へリセットする。証明書一覧テーブル先頭列の **「進捗」** ラジオボタンを選択すると、該当証明書の進捗パネル（未保持時は「この証明書の検証進捗ログはありません」）を表示し `Running` 中であれば 1.5 秒間隔ライブポーリングを開始する（他行切替時は前のポーリングを停止）。「認証状況を再確認」・「DNS検証完了」・「更新/再取得」実行時は対象証明書のラジオボタンを自動選択して進捗パネルを表示する。
              - パネル右上および下部にはデータ削除せずに非表示化する **「パネルを閉じる（非表示）」** ボタンと、サーバー側ログを削除して一覧を再読込する **「ログをクリア」／「完了ログを閉じる（クリア）」** ボタンを分離配置する（`Running` 中はクリアボタン非表示・無効化）。「ウィザードを中止」では確認後にキャンセル＋一括クリアを実行する。
        - **管理画面用 TLS 証明書切替時の誤切断抑止・再読込案内 ＆ ヘッダ再読込フィードバック（Web UI / Desktop 両対応）**：
          - **管理画面証明書切替直後の再接続／再読み込み誘導**：用途に管理画面（`ManagementHttps` / `Management` / `Both`）を含む証明書の適用・即時反映・更新・**失効（フォールバック切替を含む）**直後は「管理画面 TLS 証明書切替中」フラグを立て、証明書の変更に伴う TLS ハンドシェイクエラーやヘルスチェック／進捗ポーリング失敗を「サーバー切断」と誤判定しない。Web UI では専用案内バナー（「管理画面の TLS 証明書が切り替わりました。新しい証明書で再接続するため、ページを再読み込みしてください。」＋**「今すぐ再読み込み」**ボタン）、Desktop では専用案内バナー（`自己署名 TLS 証明書を許可` チェック切替＋トークン引継ぎ**「再接続」**ボタン）へ誘導する。Step 4 確認欄にも管理画面用証明書即時適用時の事前注記を表示する。
          - **右上「再読込」ボタンのフィードバック**：押下中はボタンを無効化して **「読込中...」** 表示へ切り替え、`try / finally` で確実に復帰する。取得完了時は `displayTimeZone` 共通フォーマッタを用いた `証明書一覧を更新しました（HH:mm:ss）` をヘッダ近傍に数秒間インライン表示し、失敗時はエラー内容を表示する。
        - **証明書失効（Revoke）時の自動フォールバック ＆ 再適用禁止 ＆ ACME Replay-Nonce 堅牢化**：
          - **アクティブ証明書失効時の自動フォールバック ＆ 動的リロード**：FTPS 用または管理画面 HTTPS 用のアクティブ証明書（`IsActiveForFtps` / `IsActiveForManagement` / `IsActive`）を Revoke した際は即座にアクティブフラグを解除したうえで、**優先度 1**（`Revoked`・`PendingChallenge`・期限切れを除き、秘密鍵を復号でき用途互換のある他登録済み有効証明書。CA 発行等の非自己署名証明書を登録済み自己署名より優先し最新更新日順で選出）または **優先度 2**（有効な代替証明書が不在時は `TlsCertificateRuntimeService.ApplyDefaultSelfSignedFallbackAsync` でシステム既定自己署名証明書を自動再生成・適用）へ即時フォールバックし、FTPS DER 鍵／管理画面 PFX・`ManagementCertificateHolder`・`IServerSettingsRuntimeNotifier`（世代更新）を動的リロードする。`CERT_REVOKE` および `CERT_FALLBACK` を監査ログへ記録し、`CertificateRevokeResponse` に `fallbackApplied`, `fallbackFtpsCertificateId`/`Name`, `fallbackManagementCertificateId`/`Name`, `managementCertSwitched` を返却する（FTPS のみ切替時は Web UI / Desktop でフォールバック先名を通知）。
          - **失効済み証明書の再適用禁止**：`POST /api/v1/certificates/{id}/apply` は `Status == "Revoked"` を `400 Bad Request`（「失効済みの証明書は適用できません。」）で拒否し、Web UI / Desktop の証明書一覧でも `Revoked` 行の適用・失効操作ボタンを非表示／無効化する。
          - **`AcmeV2Client` の `Replay-Nonce` Base64Url 厳格検証 ＆ 自動リトライ**：全レスポンスの `Replay-Nonce` ヘッダーから単一かつ有効な Base64Url 文字列（`^[A-Za-z0-9_-]+$` かつデコード成功）のみを受理し、空白・`+`/`/`/`=`・複数ヘッダーやカンマ連結値・欠如時はキャッシュを破棄（`_latestNonce = null`）する。JWS 署名送信直前に保持 Nonce を再検証して無効時は `HEAD newNonce`（失敗時 `GET` フォールバック）で新規取得し、`urn:ietf:params:acme:error:badNonce` または HTTP 400 の `Replay Nonce` / `base64url` 関連エラー（ZeroSSL `urn:ietf:params:acme:error:malformed` 含む）受信時はキャッシュを破棄・`HEAD newNonce` 再取得・再署名して最大 3 回自動リトライする。
          - **サーバー起動時 ＆ SCR-041 再読込時のアクティブ証明書整合性チェック ＆ 自動フォールバック**：`AcmeCertificateOrchestrator.ReconcileActiveCertificatesAsync` を `VirtualFTP.Host` 起動初期化時および `GET /api/v1/certificates`・`GET /api/v1/certificates/overview`・`POST /api/v1/certificates/reconcile` 実行時に呼び出し、FTPS 用／管理画面 HTTPS 用のアクティブ証明書（`tls.active_certificates` トラッキング ID・DB アクティブフラグ・`TlsCertificateRuntimeService.InspectRuntimeCertificate` による DER/PKCS#8 鍵・PFX 整合性）を検査する。DB レコード削除済み・`Revoked`・`PendingChallenge`・証明書/秘密鍵破損・孤立非既定実ファイルなどの無効状態を検知した場合は、Revoke 時と同一優先順位（他の有効な登録済み証明書 → システム既定自己署名証明書再生成）へ自動フォールバックして TLS リスナーを動的リロードし、監査ログ `CERT_RECONCILE_FALLBACK` を記録する。`overview` / `reconcile` 応答には `fallbackTriggered`, `managementCertSwitched`, `fallbackFtpsCertificateName`, `fallbackManagementCertificateName`, `fallbackMessage` を返却し、Web UI / Desktop の「再読込」押下時は `managementCertSwitched` で切断ポップアップを抑止して再読み込み／再接続案内バナー、FTPS のみフォールバック時はフォールバック先証明書名の通知を表示する。
      - **タブ 2「既存証明書を手動インポート」**：PEM テキスト貼付に加えてローカル `.pem` / `.crt` / `.key` ファイル読込ボタンおよび `POST /api/v1/certificates/preview`（またはローカル X.509 解析）によるドメイン・発行者・有効期限・秘密鍵一致プレビュー機能を備える。秘密鍵・ACME アカウント鍵・EAB HMAC キーは `CertificateSecretProtector`（AES-256-GCM）で保護保存し API 応答やログへ一切露出しない。
  - `SCR-042` **管理者＆認証資格情報＆アクティブセッション管理**（全認証ロール表示可、管理者作成・アカウント一覧は `SuperAdmin` 専用パネル）：
    - 管理者アカウント作成・一覧（`SuperAdmin` のみ：ロール、`SuperAdmin`/`Operator`/`Auditor`、TOTP状態、失敗回数、赤ロックバッジ、「ロック解除」ボタン）。
    - **現在のアクティブセッション一覧**：「更新」・「自分以外のセッションをすべてログアウト」（確認ダイアログ付き）、表示列（管理者 ID / ロール / クライアント種別［`Web UI`・`Desktop`］ / 接続元 IP / ログイン日時 / 最終アクセス日時 / 操作［「現在のセッション」バッジまたは「強制ログアウト」ボタン］）。
    - TOTP 再発行・`QRCoder` QR 返却、および **WebAuthn/FIDO2 パスキー管理**（デバイス名入力＋「新しいパスキーを登録」［Web `navigator.credentials.create()` / Desktop Windows Hello ネイティブ P/Invoke］、登録済みパスキー一覧［デバイス名・Transports・署名回数・登録日時・最終使用日時］、削除・IP アクセス時案内表示）。
  - `SCR-043` **監査ログビューア＆ハッシュチェーン整合性検証**（Web UI / Desktop 両対応）：
    - **監査ログ一覧 API（`GET /api/v1/audit-logs`）**：`fromUtc`（開始日時 UTC ISO 8601、任意）・`toUtc`（終了日時 UTC ISO 8601、任意）・`page`（1始まり、既定 `1`）・`pageSize`（10〜500、既定 `50`）・`category`（`ALL`/`AUTH`/`SETTINGS`/`USER`/`VFS`/`OTHER`）・`result`（`ALL`/`SUCCESS`/`FAILURE`）・`keyword`（操作者/IP/アクション/対象リソース/詳細JSON 部分一致）をすべて AND 条件で組み合わせて SQLite `WHERE` / `COUNT(*)` / `ORDER BY occurred_at DESC, id DESC LIMIT/OFFSET` で効率検索し、`AuditLogPageResponse`（`items`, `totalCount`, `page`, `pageSize`, `totalPages`, `hasPreviousPage`, `hasNextPage`）を返却する（不正な日時・逆転 `fromUtc > toUtc`・不正ページ番号等は `400 Bad Request`）。
    - **整合性検証ステータスカード**：`POST /api/v1/audit-logs/verify-integrity` の詳細結果（`isValid`, `checkedCount`, `verifiedAtUtc`, `firstEntryHash`, `lastEntryHash`, 改ざん検出時の `mismatchRecordId` / `expectedPrevHash` / `actualPrevHash`）を緑/赤ステータスカードで視覚表示。
    - **カレンダー期間フィルタ（既定：当日のみ）＆ 絞り込みフィルタバー**：初期表示時に適用中 `displayTimeZone` における「当日（開始日＝本日・終了日＝本日）」を自動セットし、期間境界（開始日 `00:00:00.000` 〜 終了日 `23:59:59.999`）を UTC ISO 8601 へ変換して `fromUtc` / `toUtc` 送信。クイック切替（`当日` / `直近7日間` / `全期間（クリア）`）、開始日＞終了日のバリデーションブロック（API 送信防止）、カテゴリ・結果・キーワード検索・表示件数（`20` / `50`［既定］ / `100` / `200`）に対応し、期間や条件の変更時は自動的に 1 ページ目へリセットして再取得する。
    - **構造化テーブル・ページネーションバー・詳細パネル**：8 列構成テーブル（日時・カテゴリ色バッジ・アクション・結果色バッジ・操作者・接続元 IP・対象リソース・`entryHash` 先頭プレビュー；Web UI `.sticky-table-wrap thead th { position: sticky; top: 0; }` および Desktop 固定ヘッダ行 + ボディ縦スクロール分離により縦スクロール時も項目ヘッダを常時固定表示し、FTPユーザー一覧・ACL一覧・管理者一覧・セッション一覧・パスキー一覧にも同一固定ヘッダ様式を適用）、0 件時の案内表示（「指定された期間・条件に一致する監査ログはありません」）、テーブル下部のページネーションバー（`◀ 前へ` / `次へ ▶` 先頭末尾無効化＋`全 ○○ 件中 ○○〜○○ 件を表示（ページ ○ / ○）`）、行選択時の詳細メタデータ＋整形済み `detailJson` 表示、および折りたたみ Raw JSON（Web `<details>` / Desktop `Expander`）を提供する。
  - `SCR-050` **ヘルプ / バージョン情報（Web UI / Desktop 両対応・全認証ロール表示可・サイドバー最下部常設）**：
    - **システム・バージョン情報 API（`GET /api/v1/system/info`）**：`productName` (`"JinraiFTPD"`), `hostVersion`, `engineVersion`（`EngineIpcService` 接続時バージョンまたはフォールバック/`Disconnected`/`Unknown`）, `dotnetRuntime`, `osDescription`, `dataDirectory`, `serverStartedAtUtc` を返却し、UI 上で `displayTimeZone` 共通フォーマッタを適用して表示（Desktop 側は Desktop アプリバージョンも併記）。「環境情報をコピー」ボタンで調査・報告用整形テキストをクリップボードへコピー可能。
    - **操作ガイド・CLI 復旧コマンド早見表・接続注意点・OSS ライセンス**：主要画面（`SCR-010`/`020・030`/`032`/`040`/`042`/`043`）の操作 Tips アコーディオン、全 6 種の `VirtualFTP.Host.exe` 保守コマンド（ワンクリック「コピー」ボタン付き）、WebAuthn/FTPS PASV/自己署名証明書・初回ローカルバインドの注意点、および主要 OSS ライセンス一覧（MIT / Apache-2.0 等）を提供する。

## 3. 横断入力バリデーション・API 互換規則
- パスワード以外の全テキストは前後空白（Trim）を除去し、ASCII制御文字（`0x00..0x1F, 0x7F`）を拒否する。
- 初期管理者パスワードは12文字以上（英大・小・数字・記号のうち3種以上）、FTPパスワードは8文字以上（検証エラー時は具体的な日本語 `{ "error": "...", "errors": [...] }` を返却し、クライアント側は空文字 `""` ではなく `detail`/`error`/`errors`/`title`/`HTTP status` を抽出表示する）。
- ポート番号は `1..65535` かつリスナー間重複禁止。PASVポート範囲は `min <= max`（`1024..65535`）。
- API DTO の `Guid?` / `DateTimeOffset?`（`groupId`, `expiresAt`, `ownerUserId`, `ownerGroupId` 等）は空文字 `""` を `null` として許容するカスタムコンバータで受け付け、マウント作成時の `createDirectoryIfNotExists: true` 指定時はトラバーサル（`..`）・ドライブ存在検証を行った上でローカル物理ディレクトリを自動生成する。

## 4. UI 文言・記号統一 ＆ 句点位置・右上ヘッダ表示規約（Web UI / Desktop 共通）
- **画面右上のステータス表示（簡素化仕様）**：
  - 未ログイン時（未初期化・ログアウト・セッション失効・サーバー切断直後を含む）：`未ログイン` のみを表示し、ロール（`Guest`）および `Host: ～ / Engine: ～` バッジは表示しない。
  - ログイン後（認証済み状態）：`ID: <ログインしたユーザーID>`（例: `ID: admin`）のみを表示し、ロールおよび `Host: ～ / Engine: ～` バッジは表示しない（裏側のヘルスチェック定期監視・通信断オーバーレイ・ログアウト／サーバー切断ボタンは維持する）。
- **記号の半角・全角統一ルール**（UI 画面上の表示テキスト全般［ラベル・説明文・ボタン・ツールチップ・エラーメッセージ・トースト・ダイアログ等］に適用）：
  - 括弧 `(` `)`、コロン `:`、セミコロン `;`、スラッシュ `/`、プラス `+`、アンパサンド `&` などの記号はすべて **半角** へ統一する（XAML / HTML マークアップ内の `&` は `&amp;` で適切にエスケープし、二重エスケープを避ける）。
  - **感嘆符 `！`・疑問符 `？`** は日本語文言内では **全角** を使用する（URL クエリ `?`、コード演算子、`!IP` 記法等は対象外）。日本語固有記号（`「」`、`、`、`。`、`・`、`〜`、`…`）は全角のまま維持する。
- **閉じ括弧直後の句点禁止ルール（`～(補足)。` 禁止）**：
  - 閉じ括弧の直後に句点 `。` を置かない（NG 例: `テスト(これはてすと)。`）。
  - `～(補足)です。` のように `です・ます` 調で自然に結ぶか、補足内容を独立した別文へ分ける（OK 例: `テスト(これはてすと)です。てすと(これもてすと)です。`）。
- **画面タイトル・セクション見出しの簡素化方針**：
  - 各画面のメインタイトル（`h1`/`h2`/画面ヘッダ）やセクション見出しには説明用のカッコ補足（`(3ペイン監視コンソール)`, `(全ユーザー簡易リスト)`, `(RaidenFTPD VFS エディタ)`, `(SuperAdmin)`, `(容量制限)`, `(ガベージコレクション)`, `(Display TimeZone)` 等）を付けず、サイドバーメニュー名と整合する簡潔な名称へ統一する。
  - 一方、入力欄に対する実用的な入力形式・制約・単位の補足（例: `物理的なパス(; 区切りで複数指定可):`、`証明書表示名(空欄時は自動命名):`、`(秒)`/`(MB)`/`(KB/s, 0=無制限)` 等）は削除せず維持する。
- **設定ラベル内の内部キー名・変数名非表示方針**：
  - 設定画面（`SCR-040` 等）および全画面の項目ラベルへ API パラメータ名・内部プロパティ名・列挙識別子（`(bindIpFamily)`, `(serverName)`, `(pasvExternalIp)`, `(adminSessionTimeoutSeconds)`, `(managementBindAddresses)`, `(managementPort)`, `(Ftps)`, `(ManagementHttps)`, `(Both)`, `(dataDir)`, `(PrevHash)`, `(EntryHash)` 等）をカッコ書き併記しない（単位が必要な場合は `(秒)` 等日本語単位のみ記載し、コード内部の `id`/`name`/JSON キー/バインディング名は変更しない）。
