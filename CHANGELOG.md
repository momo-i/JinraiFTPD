# Changelog / 変更履歴

All notable changes to **JinraiFTPD** are documented in this file.
The format is based on [Keep a Changelog](https://keepachangelog.com/ja/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/lang/ja/).

## [1.10.2] - 2027-01-03

### Added
- **ダッシュボード物理ドライブの手動除外機能**: `dashboard.layout.json` へ `ignoredStorageMounts` を追加し、画面上から `除外` / `除外済みを表示` / `解除` / `すべて解除` を操作可能化（省略時は既存設定を保持し、不正型 JSON でもウィジェット設定を維持して安全にフォールバック）

### Changed
- **MFA 2 段階ログイン UI の改善**: Web UI / Desktop UI の両方で MFA コード入力時に Step 1（ID・パスワード・パスキー・ログインボタン）を非表示化し、`二要素認証コード` ラベル・幅広入力欄（`6桁 TOTP または リカバリーコード`）・`ログイン` ボタン・`戻る` ボタンおよび状態リセット／自動フォーカスを実装
- **MkDocs マニュアル「画面別ガイド」の順序整合**: `mkdocs.yml` の「画面別ガイド」の並び順を Web UI / Desktop UI サイドバー順へ統一（`mkdocs.offline.yml` へ自動継承）
- **開発用 `launchSettings.json` の起動引数整理**: `src/JinraiFTPD.Host/Properties/launchSettings.json` の開発プロファイルへ `"commandLineArgs": "run"` を追加

### Fixed
- **Linux 物理ドライブ列挙のノイズ除去・Btrfs 重複排除**: `/proc/self/mountinfo` 解析により単一ファイル bind mount・疑似／仮想／ネットワークファイルシステム・chroot 配下・同一 `major:minor` のサブパス bind mount を自動除外し、Btrfs サブボリュームを `/` 優先で重複排除（読取不可時は `DriveInfo` へフォールバック）
- **Web UI ライトモード配色の一括修正**: 16 個の JS ファイルからインライン色リテラル代入を撤廃してセマンティッククラスへ移行し、`theme-light.css` でサーバー設定・ダッシュボード・統計・モジュール・モバイルカードテーブル・再起動オーバーレイ・各バッジ／バナー等の暗色背景・淡色文字を全面対応
- **リリースワークフローの SIGPIPE 解消**: `.github/workflows/release.yml` の `CHANGELOG.md` 抽出における `tr` パイプ途中終了（`Broken pipe`）を単一 `awk` 読み込みへ置換

## [1.10.1] - 2027-01-02

### Added
- **CLI `setup` への管理画面アクセス設定統合**: 対話プリセットおよび非対話オプション（`--bind`・`--allow`・`--yes`・`--data-dir`）による管理画面待受 IP・アクセス許可リスト設定、ロックアウト防止の `127.0.0.1` / `::1` 自動補完、`<data-dir>/management-access.seed.json` ワンタイムシード出力（Linux `0600`・`root` 実行時かつ `jinraiftpd` 存在時は `chown`）、および起動時の DB `ftp.settings` 部分マージ・`CLI_SETUP_MANAGEMENT_ACCESS` 監査ログ記録・自動削除を追加
- **明示的な起動サブコマンド `run` / `start`**: サーバー本体を起動する `run`（既定 `--foreground`、`--background` / `-b` でデタッチ起動）および `start` エイリアス（`<data-dir>/jinraiftpd.pid` 保存・停止コマンドおよび OS サービス推奨案内を出力）を追加
- **公式ドキュメント URL 導線**: `help` および引数エラー出力の末尾へ `Documentation:` として公式オンラインマニュアル URL を表示する導線を追加

### Changed
- **OS 別実行ファイル名表記の動的切替**: `HostCli` のヘルプ・Usage 等の実行ファイル名表記を OS 別に動的切替（Windows: `JinraiFTPD.Host.exe` / Linux: `JinraiFTPD.Host`）
- **非サービス起動時の引数なし実行挙動の変更**: コンソール等の非サービス環境で引数なし実行した場合はサーバーを起動せずエラー・Usage・ドキュメント URL を表示して終了コード `1` で終了するよう変更（Windows サービス・systemd［`INVOCATION_ID` / `NOTIFY_SOCKET`］起動時は後方互換としてサーバー起動を維持）
- **サービス定義の `run` 明示化**: `packaging/jinraiftpd.service` および `service install`（`ExecStart` / `binPath`）を `run` 明示形式へ更新

### Fixed / Operations
- **Linux `/var/log/messages` 汚染防止とログ出力分離**: OS サービスおよびバックグラウンド稼働時のコンソールログを `Warning` 以上（`LogToStandardErrorThreshold = LogLevel.Warning`、EF Core SQL / ASP.NET Hosting Diagnostics / Routing EndpointMiddleware の `Information` 出力抑制）に制限し、`packaging/jinraiftpd.service` へ `StandardOutput=null`・`StandardError=journal` を追加して通常ログを `--log-dir` 配下へ集中出力するよう改善

## [1.10.0] - 2027-01-02

### Added
- **ダッシュボード テレメトリ拡張**: ホスト全体および自プロセス（Host + Engine）の CPU・メモリ分離計測、物理ドライブおよび VFS / SMB マウントのディスク容量表示（重複排除・キャッシュ・SMB 3 秒タイムアウト）を追加
- **ダッシュボード動的レイアウト**: ウィジェットの表示・非表示・並び替え・初期配置リセットおよび JSON 永続化（未知 ID 無視・欠損補完・破損時フォールバック）を追加
- **統計情報一覧ページ（`SCR-048`）**: 日次ロールアップテーブル（`daily_rollup_stats`）による年・月・日別の転送／ログイン／監査統計集計、および CSV（UTF-8 BOM 付）/ JSON エクスポートを追加
- **Web UI ヘッダーテーマ切替**: 全画面ヘッダーおよびモバイルトップバーへ `システム`（既定・OS 設定追従）/ `ライト` / `ダーク` の切替を追加し、外部同期スクリプトによる FOUC 防止を実装
- **サーバー設定の拡張**: 世界主要 IANA タイムゾーン 34 件プリセット（`auto`・`UTC` 含め計 36 件・既存カスタム有効値の保持対応）への拡張、および `SCR-040` 最下部へのデータベース管理方針ガイド（標準 SQLite (WAL モード)・GUI 変更無効・設定ファイル管理・PostgreSQL 手順参照）の掲示を追加
- **Linux `root` 直接起動ガード**: サーバー起動モードでの `root`（`UID=0`）直接起動をブロックして安全な起動手順を案内するガード（`--allow-root` / `JINRAIFTPD_ALLOW_ROOT=1` 例外付、保守サブコマンドは除外）を追加

### Changed
- **TLS 証明書管理の既定用途変更**: ACME ウィザードおよび手動インポートの「用途」既定値を `FTPS & 管理画面 両方`（`Both`）へ変更
- **クラスタ / 同期履歴（`SCR-047`）のページング化**: 100 件固定表示を廃止し、表示件数切替（20 / 50 / 100 / 200）・ページング・結果フィルター（`すべて` / `成功` / `失敗`）へ統一
- **結果ラベルと状態バッジの統一**: 監査ログ（`SCR-043`）・クラスタ履歴（`SCR-047`）の結果表記（`成功` / `失敗`）および FTP ユーザー一覧（`SCR-020`）の状態（`有効` / `無効` / `正常` / `ロック中`）を共通ピル型バッジへ統一（Web UI / Desktop UI 両対応）

### Fixed
- **空 `wwwroot` ディレクトリ生成の廃止**: 本番環境および物理 `wwwroot` 未存在時の `WebRootPath` を `null` とし、インストール／起動時に空の `wwwroot` が生成されないよう修正（RPM spec にも混入拒否チェックを追加）
- **`--log-dir` 優先度の修正**: 明示的な `--log-dir` 指定時に DB 既定の相対パス `"logs"` へフォールバックせず指定先ディレクトリを優先するよう修正（`ProtectSystem=strict` 環境対策）
- **ホスト終了・起動失敗時の例外修正**: 起動失敗や停止時に破棄済み `IServiceProvider` を参照して `ObjectDisposedException` が発生する不具合を修正
- **Linux コンソール終了時の TTY モード復元**: 非リダイレクト TTY での終了時にアプリケーションカーソルモード復元シーケンス（`\x1b[?1l\x1b>`）を送出し、Tera Term 等でのマウスホイール異常を解消

## [1.9.6] - 2026-12-31

### ドキュメント整備
- `docs/index.md` へ「システム要件」(必須・推奨スペックおよび運用上の補足) セクションを追加
- 全ドキュメント・オフラインマニュアル ZIP 名例 (`jinraiftpd-docs-v1.9.6.zip`)・RPM spec 既定バージョンの現行バージョン表記を `1.9.6` へ統一

## [1.9.5] - 2026-12-31

### 機能改善・ドキュメント整備
- サーバー設定画面（`SCR-040`）最下部へデータベース管理方針（標準 SQLite・GUI 変更無効・設定ファイル管理・PostgreSQL マニュアル参照）の読み取り専用ガイド枠を追加（Web UI / Desktop UI 両対応）
- PostgreSQL 利用手順マニュアル（`docs/database-postgresql.md`）を新設し、標準 SQLite の位置づけ・最小権限ロール／TLS 要件・`appsettings.Production.json` による切替手順・バックアップ／再起動・アップグレード時の制約事項を整備
- 初期ドキュメント（`docs/getting-started.md` / `docs/getting-started/install-and-first-run.md`）の初回セットアップウィザード Step 1〜6 表記を実装に合わせて整合し、`SECURITY.md` のサポート表（`1.9.x` / `1.8.x` / `< 1.8.0`）を日英で再確認
- ソース RPM（`.src.rpm`）向けの `packaging/rpm/jinraiftpd.spec` ひな形および設計メモ（`packaging/rpm/README.md`）を追加（現行の nFPM バイナリ RPM ビルドは変更せず維持）

## [1.9.4] - 2026-12-30

### セキュリティ強化（CSP `connect-src` 引き締め）
- 管理 Web UI / API レスポンスの `Content-Security-Policy` において、`connect-src 'self' ws: wss:;` からスキームワイルドカード（`ws:` / `wss:`）を撤廃し `connect-src 'self';` へ引き締め（`img-src 'self' data: blob:` は維持）

### ドキュメント・CI/CD 改善
- `docs/index.md` へ Windows インストーラー（`.exe`）/ ポータブル版（`.zip`）の選び方および初回起動・セットアップまでの導入手順を追加し、`docs/screens/server-settings.md` の SSH ホスト鍵既定表記（`Ed25519` 既定 / `ECDSA P-256` 切替可）を実態に合わせて整合
- リリース前定型チェック（`testssl.sh` / `ssh-audit` / 統合セキュリティ・負荷・回復ハーネス / OWASP ZAP 安全モード / バックポート先行・最新系列後行の公開順序）を設計規約へ明文化
- `.github/workflows/release.yml` へ SemVer 最上位タグ比較による `--latest` / `--latest=false` 制御を追加し、`.github/workflows/docs.yml` の GitHub Pages デプロイを `refs/heads/master` のみへ限定

## [1.9.3] - 2026-12-30

### セキュリティ強化（Argon2id OOM DoS 対策 ＆ FTPS セッション再利用強制）
- `PasswordHasher` の Argon2id 導出へ同時実行数制限（`SemaphoreSlim`）および異常パラメーター境界検証・一時バイト消去を追加し、新規生成ハッシュおよびダミー検証パラメーターを OWASP 推奨値（`19 MiB / t=2 / p=1`、既存 `64 MiB` ハッシュと完全後方互換）へ最適化して同時ログイン連打時の OOM DoS リスクを解消
- Rust エンジンの FTPS データチャネル（PASV / PORT / EPRT）で TLS セッション再利用（`HandshakeKind::Resumed`）を必須強制し、非再利用データ接続を `522 SSL connection failed: session reuse required.` で即時拒否するよう強化

### 不具合修正（最大同時接続数の動的反映）
- Rust エンジンの固定 `Semaphore` を `DynamicConnectionLimiter`（`AtomicUsize` CAS + RAII ガード）へ置換し、Explicit / Implicit FTPS / SFTP の全リスナーで設定変更後の最大同時接続数（`max_connections`）が再起動なしで即時反映されるよう修正

## [1.9.2] - 2026-12-30

### 不具合修正（TLS 証明書管理・FTPS フルチェーン自動移行）
- 証明書一覧の並び順を安定化し、同一サムプリント重複レコードやレガシーアクティブフラグ存在時に「FTPSへ適用」で管理画面ボタンがグレーアウト・再押下で適用解除される不具合を修正
- `v1.9.0` 以前の単一リーフ出力が残っている環境へアップグレードした際、起動時／整合性チェックおよびファイル監視チェックで `ftps-cert-chain.pem` とチェーン枚数を検証し、フルチェーンへ自動マイグレーションするよう修正（PFX 手動インポート時の中間証明書保持も修正）

### 機能改善（証明書上書き更新確認 ＆ 既定の自己署名証明書への切替）
- 手動インポートで同一 SHA-256 サムプリントの証明書がすでに登録されている場合、HTTP `409 Conflict` とインライン警告確認パネルを表示し、重複作成を防ぎつつ既存レコードの上書き更新（適用中スロットへの即時再反映＋監査ログ `CERT_MANUAL_OVERWRITE`）を選択可能に（Web UI / Desktop UI 両対応）
- FTPS サーバー用・管理画面用それぞれを独立してシステム既定の自己署名証明書へ戻せる API（`POST /api/v1/certificates/fallback-self-signed`・`SuperAdmin` 限定・監査ログ `CERT_FALLBACK_SELF_SIGNED`）および上段ステータスカードのインライン確認付き切替ボタンを追加（Web UI / Desktop UI 両対応）

## [1.9.1] - 2026-12-30

### セキュリティ強化・修正
- **FTPS 中間証明書チェーン配信**: `fullchain.pem` 適用時にリーフ先頭・重複除外済みのフルチェーンを `ftps-cert-chain.pem` へ出力しつつ互換用 `ftps-cert.der` を維持し、Rust エンジン (`rustls`) で PEM フルチェーン配信（未配置時は単一 DER フォールバック）に対応。あわせて既定自己署名フォールバック時に古いチェーンファイルを上書きするよう修正
- **管理用 PFX への中間証明書同梱**: `management-https.pfx` 出力時に中間証明書を保持し、Kestrel 側の `SslStreamCertificateContext` へ引き渡すよう改善
- **Kestrel 管理 HTTPS の TLS 強化・`Server` ヘッダー非表示**: `AddServerHeader = false` で `Server: Kestrel` ヘッダーを抑止し、`TlsHandshakeCallbackOptions` と `ManagementTlsPolicyHolder` を用いて TLS 1.2 / 1.3 のみ（`Tls13Only` 指定時は TLS 1.3 のみ）を動的強制するよう変更。Windows Schannel の TLS 1.3 要件に従い `EphemeralKeySet` を回避した永続キーセット読込へ修正
- **Web UI CSP `'unsafe-inline'` 撤廃**: `DefaultContentSecurityPolicy` を `script-src 'self'; style-src 'self'` へ厳格化し、`wwwroot/index.html` および `wwwroot/js/*.js` のインライン `style=` を `wwwroot/css/extracted-styles.css` およびセマンティック CSS クラス / HTML5 `<progress>` へ抽出。インラインイベントハンドラ（計 372 箇所）を `eval` / `new Function` 不使用の許可リスト方式ディスパッチャー `wwwroot/js/ui-events.js` へ移行
- **SFTP アルゴリズムハードニング**: `russh` のネゴシエーション候補から NIST ECDH・DH-GEX・DH-G14・CBC 暗号・非 EtM MAC・圧縮（`zlib`）を除外し、耐量子ハイブリッド鍵交換（`mlkem768x25519-sha256`、有効時）・`curve25519`・AEAD/CTR 暗号・EtM MAC・圧縮なし・`kex-strict-s-v00@openssh.com` に限定
- **SFTP 接続レート制限（DHEat DoS 緩和 / CVE-2002-20001）**: KEX 開始前に `IpAddr::to_canonical()` 正規化付き IP 単位トークンバケット（バースト 6・補充 5.0 接続/秒）・未認証同時ハンドシェイク上限 4（RAII 解放＋認証成功時早期解放）・アイドル TTL 60 秒・最大追跡 4096 IP・警告ログ抑制 10 秒を適用
- **SFTP ホスト鍵 `ssh-ed25519` 対応・新規既定化**: 新規自動生成既定アルゴリズムを `ssh-ed25519`（RFC 8410 PKCS#8 PEM）へ変更しつつ、既存の `ecdsa-sha2-nistp256` アクティブ鍵はそのまま保持。`POST /api/v1/sftp/host-keys/rotate` および Web UI / Desktop UI へ再生成アルゴリズム選択（`ssh-ed25519 (推奨)` / `ecdsa-sha2-nistp256`）を追加

## [1.9.0] - 2026-12-30

### 新機能（SMB 資格情報プロファイルの再利用管理）
- 同一ファイルサーバー配下の複数 SMB 共有で認証情報を共通利用できる「資格情報プロファイル (SMB / CIFS)」管理（CRUD API、パスワード暗号化保存・平文非露出・空欄更新時維持、参照中プロファイル削除拒否ガード）を追加
- ネットワーク共有 (SMB / UNC) の認証設定を 3 モード（`資格情報プロファイルを使用` / `この共有で個別に指定` / `匿名 / マシンアカウント`）へ拡張し、既存個別設定との後方互換を維持しつつ接続テスト・Web UI / Desktop UI・`.jfbak` バックアップ／リストア・クラスタ同期へ統合

### 新機能（仮想ドライブレター割り当て ＆ 内部 UNC 透過変換）
- ネットワーク共有へ任意の仮想ドライブレター（`A:`〜`Z:`、物理ドライブおよび他共有との重複検証付き）を割り当て、OS ドライブマップなしで内部的に UNC パスへ透過変換する仕組みを追加
- VFS フォルダブラウザー・VFS マウント管理（Rust エンジンへの実物理パス配信含む）および TLS 証明書ファイル監視の双方で `E:\...` 形式の指定・表示維持・パストラバーサル検証に対応

### 新機能（TLS 証明書ファイル監視用サーバーファイル選択モーダル）
- 最高管理者専用のサーバーファイルブラウザー API（`GET /api/v1/certificates/browse-files`、証明書 `.pem`/`.crt`/`.cer`・秘密鍵 `.key`/`.pem` の拡張子ホワイトリストフィルター付き）を追加
- Web UI / Desktop UI の手動インポートおよび自動更新編集画面の証明書／秘密鍵ファイルパス入力欄（計 4 箇所）へ「参照」ボタンと拡張子フィルター付きサーバーファイル選択モーダルを追加

## [1.8.0] - 2026-12-30

### 新機能（手動インポート証明書のファイル監視・自動更新）
- 手動インポートした TLS 証明書（FTPS / 管理 API）へ証明書ファイル・秘密鍵ファイルのパス（ローカルパス・UNC パス対応）を紐づけて自動更新するバックグラウンド監視機能を追加（ホスト起動時の即時チェック、通常時 6 時間おき、残り有効期限 24 時間以内／期限切れ時は 10 分おきにチェック）
- `FileShare.ReadWrite` 読取・サイズ上限ガード・PEM パース検証・公開鍵ペア一致検証・SHA-256 サムプリント差分および有効期限更新検証をすべて満たした場合のみ差し替えて無停止ホットリロードを実行（書き込み途中や不一致時は現行証明書を維持してエラー記録・次回自動リトライ）
- TLS 証明書管理画面（`SCR-041`）の Web UI / Desktop UI へファイル監視設定・最終確認日時／エラー表示・「今すぐファイルを確認」ボタンを追加し、監査ログ（`CERT_AUTO_RELOADED`）・イベント通知・`.jfbak` バックアップ／リストア・クラスタ同期に対応

### 新機能（Windows サービス向け SMB / UNC ネットワーク共有管理 ＆ VFS／Rust エンジン UNC 対応）
- Windows サービス（`SYSTEM` / Session 0）稼働環境のまま認証付き Samba / Windows 共有へドライブ文字なしの UNC セッションを接続管理できる SMB ネットワーク共有接続マネージャー（外部パッケージ非依存・`mpr.dll` 純 P/Invoke・パスワード暗号化保存・ホスト起動時自動接続）を追加
- ストレージ管理画面（`SCR-032`）の Web UI / Desktop UI へ「ネットワーク共有 (SMB / UNC)」管理セクション（一覧・追加／編集・接続テスト・接続／再接続／切断・インライン確認削除・RBAC 制御）を新設し、`.jfbak` バックアップ／リストアおよびクラスタ同期に対応
- VFS フォルダブラウザーでネットワークドライブ（`DriveType.Network`・接続先 UNC 併記）・登録済み SMB 共有ルート・UNC パスの直接入力／移動（先頭 `\\` 保持）に対応し、Rust エンジン（`jinraiftpd-engine`）で Windows UNC パス（`\\server\share\...` および `\\?\UNC\server\share\...`）の正規化・パストラバーサル検証・FTP / FTPS / SFTP 全操作に対応

## [1.7.2] - 2026-12-29

### 修正（重大不具合）
- Rust エンジン（`jinraiftpd-engine`）起動時に DB 設定の待受ポート（Explicit FTPS / 平文 FTP / SFTP 等）ではなく静的既定値（`10021` 等）が起動ログ・環境変数へ渡っていた不具合、および無効化された Implicit FTPS ポートの環境変数が誤って渡されていた不具合を修正
- Implicit FTPS 無効時に環境変数由来の待受アドレスへフォールバックして制御チャネル待受開始直後にバインド失敗・異常終了し、60 秒間隔で再起動ループしていた不具合を修正（ホストから待受設定が配信された場合は無効化された Implicit FTPS のバインドを行わないよう変更）

### 改善（診断性・ログ可視化）
- Rust エンジンの制御チャネル／Implicit FTPS バインド失敗時に失敗種別・アドレスを含む `FATAL` / `LISTENER` ログと `ServerError::Bind` を記録し、イベント送信のフラッシュ猶予を設けるよう改善
- Host 側でエンジン切断・異常終了時のプロセス終了コードおよびサニタイズ済み `stderr` 要旨（ANSI 除去・機密情報マスク）をシステムログ／テレメトリーへ記録し、`WatchEngineEvents` の gRPC 例外もログ出力するよう改善

## [1.7.1] - 2026-12-29

### セキュリティ強化（ユーザー名総当たり・アカウント列挙対策）
- 同一接続元 IP から監視ウィンドウ内に異なる複数ユーザー名（存在しないユーザー名を含む）で認証失敗した際に自動 IP ブロックを発動するパスワードスプレー検知機能（監査ログ `PASSWORD_SPRAY_IP_BLOCKED` 記録・イベント通知対応）を追加
- FTP / FTPS / SFTP および管理者ログインにおいて、存在しない・無効・ロック・期限切れユーザーに対しても Argon2id ダミーハッシュ検証を実行し、失敗メッセージを統一することでアカウント列挙（タイミング攻撃・応答差）を防止
- 連続失敗時の段階的非同期バックオフ（Tarpit）および複数 IP にまたがる分散パスワードスプレー検知アラート（監査ログ `DISTRIBUTED_PASSWORD_SPRAY_DETECTED`・クールダウン付き通知）を追加
- サーバー設定（`SCR-040` セクション 9）の Web UI / Desktop UI・`.jfbak` バックアップ／リストア・クラスタ同期（Primary → Replica）およびマニュアルへパスワードスプレー対策設定を統合

### 改善・修正（Desktop UI）
- ダッシュボード `SYSTEM LOG` の行間をコンパクトに改善し、「過去ログ・全ログを確認 →」ボタンの見切れ解消および既定ウィンドウサイズ（`1280×820`）の見直しを実施
- ウィンドウサイズ・位置・最大化状態を `desktop-settings.json` へ自動保存し、次回起動時にマルチモニター構成変更時の画面内クランプ付きで安全に復元するよう対応
- パスキー登録済みサーバーへ接続した際、ID/パスワード未入力のログイン初期画面からパスキーログインボタンが表示・実行できるよう Web UI と挙動を統一

## [1.7.0] - 2026-12-29

### 新機能（日本の祝日カレンダー ＆ 接続許可時間帯の祝日対応）
- 閉域網でも完全オフラインで動作する日本の 3 層ハイブリッド祝日カレンダー基盤（祝日法準拠のオフライン自動計算、内閣府 `syukujitsu.csv` の手動アップロード／明示手動取得による上書き、カスタム休日・祝日除外日の最優先設定）を追加（外部パッケージ非依存・純 C# Shift_JIS デコーダー内蔵）
- サーバー設定（`SCR-040`）へ「12. 祝日カレンダー設定」を新設し、稼働状態サマリー・CSV 取り込み／クリア・カスタム休日／祝日除外日の開始日〜終了日範囲指定（連休一括登録・最大 90 日・当日以降バリデーション）・年間祝日プレビューを Web UI / Desktop UI 双方へ実装
- FTP ユーザー・グループの「接続許可時間帯」へ「祝日の扱い」（通常曜日扱い・終日拒否・日曜日扱い・終日許可）を追加し、`.jfbak` バックアップ／リストアおよびクラスタ同期（Primary → Replica）に対応

### 改善・修正
- 接続許可時間帯エディター（Web UI / Desktop UI）へ「終日」ボタン（`00:00` 〜 `24:00` ワンクリック入力）を追加
- 接続許可時間帯で同一曜日・同一時間帯が重複登録できてしまう不具合をバックエンド・Web UI・Desktop UI で修正

## [1.6.2] - 2026-12-29

### ドキュメント・マニュアル改善
- Web UI 全画面および外部向け共有リンク画面（`share.html`）のスクリーンショットを自動撮影するスクリプト（`scripts/capture-manual-screenshots.py`）を追加し、MkDocs マニュアル（オンライン／オフライン両対応）へ各画面のスクリーンショットを反映
- `README.md`（日本語版）および `README_en.md`（英語版）のシステムアーキテクチャ図を v1.6 系（SFTP・耐量子ハイブリッド鍵交換・モジュール基盤・クラスタ同期・セキュア共有リンク対応）の日英専用画像へ更新

## [1.6.1] - 2026-12-29

### 追加・改善（ログ管理 & 監査・ログ閲覧）
- `SCR-043` を「ログ管理 & 監査」へ改称し、「監査ログ & 検証」と「システム / アクセスログ」の 2 タブ構成へ再編
- バックエンドへ `.log` / `.gz` 圧縮ログの透過プレビュー API（`GET /api/v1/logs/files/{fileName}/content`・最大 32 MB 展開上限ガード・末尾行数指定・キーワード検索）を追加し、Web UI / Desktop UI へログビューアモーダルを実装
- ダッシュボード `SYSTEM LOG` に「過去ログ・全ログを確認 →」ショートカットボタンを追加し、「システム / アクセスログ」タブへ直接遷移可能に改善
- 監査ログ「選択レコード詳細」を日本語ラベル付きのキー・値整形表示へ改善し、監査ログ詳細およびモジュール管理カード上の生 JSON 表示ブロックを削除
- ダッシュボードのシステムログ（および同一ロガー経由のファイルログ）のメッセージを日本語へ統一し、システムログ・監査ログ・アクティブセッション等の生 UUID 表示を人間向けのユーザー名・表示名へ改善

### 改善（UI / UX・バックアップ安全性）
- Web UI (`index.html`) 初期描画時の認証・メニュー初期化ちらつきを解消し、`index.html` / `share.html` の両方へ JavaScript 無効時向け `<noscript>` オーバーレイ案内を追加
- ダークテーマの `<select>` / `<option>` ドロップダウンで未選択項目が白飛びする不具合を解消
- 新規 FTP ユーザー追加ウィザードの Step 1 でユーザー名（半角英数字および記号 `._-` のみ）・パスワード・新規グループ名のバリデーションを即時実行するよう改善
- サーバー設定画面 (`SCR-040`) の最下部へスクロール連動ハイライト用の余白を追加し、不要な `ConfigGeneration` フッター表示を削除
- 定期自動バックアップ (`SCR-044`) の長い注釈をラベルから入力欄下の `※` コメントへ分離し、ドライブルートおよび OS 重要領域を除外・拒否する安全なサーバーフォルダ参照機能を追加

### 改善（ログ出力・テスト環境・ドキュメント）
- テスト実行時および非 Windows サービス稼働時（コンソール起動・IDE デバッグ等）の Windows イベントログ出力を抑制し、テスト専用ファイルロガー（`TestResults/logs/`）を導入
- MkDocs 公式マニュアルへ `v1.6.1` の「ログ管理 & 監査」2 タブ構成・ログビューア・バックアップフォルダ選択・システムログ日本語化・ユーザー追加 Step 1 検証を反映

## [1.6.0] - 2026-12-28

### 追加（耐量子ハイブリッド鍵交換 / PQC）
- FTPS (`rustls` + `aws-lc-rs`: `X25519MLKEM768`) および SFTP (`russh` + `aws-lc-rs`: `mlkem768x25519-sha256`) において、耐量子ハイブリッド鍵交換を既定で最優先提供しつつ、非対応クライアントへ自動フォールバックする機能を実装（外部クレート追加ゼロ）
- サーバー設定「1. 基本ネットワーク・TLS」へ `PreferPostQuantumKeyExchange`（`耐量子ハイブリッド鍵交換を優先する (FTPS / SFTP)`、既定 ON、ホットリロード対応、`.jfbak` バックアップ＆リストア・クラスタスナップショット同期対応）を追加
- FTPS / SFTP セッションで実際にネゴシエーションされた鍵交換アルゴリズム名および耐量子ハイブリッド保護状態を gRPC IPC 経由で管理 API・監査ログ（`kex=...`）へ伝播
- Web UI / Desktop UI のダッシュボード（接続一覧・セッション詳細インスペクター・サーバー詳細インスペクター）へ鍵交換アルゴリズム名、`PQC ハイブリッド` バッジ、および耐量子保護セッション数を追加し、用語集・MkDocs 公式ガイド（`post-quantum-cryptography.md`）を整備

## [1.5.5] - 2026-12-28

### 追加（クラスタ運用・同期の堅牢化）
- レプリカ側の自ノード固有設定として **VFS 物理パス置換マップ (`LocalPathMappings`)** を追加し、Primary / Replica 間でドライブ構成や OS パスが異なる場合でも DB 原本を書き換えずに VFS 解決レイヤーで透過変換できるよう拡張（最長プレフィックス一致・セグメント境界厳守・Windows / Linux 区切り変換対応）
- 同期適用後およびパス置換マップ保存後に存在しないローカル VFS パスを自動検知し、同期自体は止めずに警告バナー・欠損一覧・同期ログ・監査ログ (`CLUSTER_VFS_PATH_MISSING`) へ通知する仕組みと、ルート実在時のみ安全に未作成サブフォルダを作成する任意オプション（既定 OFF）を追加
- 「クラスタ / 同期」画面の自ノード情報に **管理 Web UI 用証明書の SHA-256 フィンガープリント表示とワンクリックコピーボタン** を追加

### 改善（UI・エラー診断・ドキュメント）
- レプリカモード時は同期対象カテゴリ (`ClusterSyncScope`) をグレーアウト・変更不可（API 側でも上書き拒否）とし、プライマリ側の `heartbeat` / `snapshot` から自動追従・表示するよう改善
- ピア疎通確認・同期失敗時の SSL/TLS エラー表示を詳細化し、`see inner exception` だけでなく証明書ピン不一致・未信頼の自己署名／社内 CA 証明書・期限切れ・接続障害の具体的原因を表示するよう改善
- セキュア共有リンク設定をサーバー設定「8. イベント通知 (Webhook / メール)」から独立セクション **「11. セキュア共有リンク設定」** へ移設（Web UI / Desktop UI 両方の左メニュー追加、および共有リンク画面の機能無効バナーからの直接ショートカット導線を追加）
- `docs/cluster-sync.md` の Windows / PowerShell 証明書 SHA-256 取得手順を管理 Web UI ポート (既定 `8443`) からの直接取得コマンドへ更新し、レプリカのパス置換・同期対象カテゴリ追従・セクション 11 移設をドキュメントへ反映

### 修正（Desktop UI）
- Desktop ダッシュボード詳細インスペクター再構築時の `Clients` / `Server` に対する null ガードを追加

## [1.5.4] - 2026-12-28

### 追加（サーバー間設定同期 / 分散基盤）
- Primary / Replica 方式による複数 JinraiFTPD ノード間の暗号化設定同期・分散通知基盤を実装（既定 `Standalone` で `/api/cluster/v1/*` は全面 `404`）
- .NET 10 標準暗号のみ（外部依存ゼロ）で、共有シークレット（256-bit 暗号化保存・1 回限り表示）＋ `HKDF-SHA256` 用途別サブ鍵導出、`HMAC-SHA256` リクエスト署名（±300 秒タイムスタンプ・10 分ノンスリプレイ防止）、`AES-256-GCM`＋AAD 束縛エンベロープ暗号化、および `https://` 限定＋ピア TLS 証明書 SHA-256 ピンニングを実装
- Primary 変更時のデバウンス付き暗号化 Push 通知（`POST /api/cluster/v1/notify`）と Replica の即時／定期フォールバック Pull 同期（`GET /api/cluster/v1/snapshot`・変更なし時 `304`・6 カテゴリ選択可能・Replica 自ノード設定および `SuperAdmin` 保護維持）を実装
- Web UI / Desktop UI へ「クラスタ / 同期」管理画面（`SCR-047`：`SuperAdmin` 限定操作、ノード ID コピー、ピア管理・疎通確認・手動同期・同期履歴）、ダッシュボードクラスタ概要表示、`ClusterSyncFailed` 通知イベント連携、用語集用語、および MkDocs 公式ガイド（`cluster-sync.md`）を追加

## [1.5.3] - 2026-12-28

### 追加（セキュア共有リンク）
- ブラウザ経由で安全にファイル送受信できるセキュア共有リンク機能（既定無効・SHA-256 トークンハッシュ保存・1 回限り URL 表示・有効期限・利用回数上限・任意パスワード保護［短命 `HttpOnly; Secure; SameSite=Strict` 署名 Cookie・連続失敗ロックアウト］）を実装
- 既存の VFS・ACL・クォータ・ClamAV ウイルススキャン（`OnUploadVerifyAsync`）・IP ブロック・監査ログ・SIEM・監視メトリクス・`.jfbak` 暗号化バックアップ＆リストアと完全連動
- VFS ツリー＆ファイルピッカー（直接入力併用・S3 マウント対応）およびダウンロード共有での複数ファイル指定（最大 100 件）・一時 ZIP まとめダウンロード／個別ダウンロード切替を実装
- 外部利用者向け公開ページ（`/share/{token}`：ドラッグ＆ドロップ進捗アップロード・ゼロインライン・`noindex, nofollow`・管理画面 IP 制限との安全な分離境界）および Web UI / Desktop UI の共有リンク管理画面・サーバー設定 UI・用語集・MkDocs 公式ガイド（`share-links.md`）を追加

### 改善（開発指針・互換性）
- MS Edge 先行読み込み（プリフェッチ）時のアクセスログキャンセル警告を抑止し、一時 ZIP ダウンロードを単一ハンドル（`DeleteOnClose`）＋レスポンス終端後の後処理隔離構成へ堅牢化
- プロジェクト設計リファレンスへ耐量子暗号 (PQC) ハイブリッド鍵交換の適用方針を追記

## [1.5.2] - 2026-12-27

### 追加（アクセス制御の高度化）
- ユーザー／グループ単位の接続許可時間帯（曜日・時刻レンジ、日跨ぎ・`24:00`・任意タイムゾーン・ユーザー優先＆グループ継承対応、FTPS / FTP / SFTP 全プロトコル認証へ一貫適用）を実装
- IPv4 / IPv6 CIDR 統合ルール（Allow / Deny・明示的拒否優先・IPv4 射影 IPv6 透過正規化・サーバー全体／グループ／ユーザー階層評価・既存許可リスト後方互換）を実装
- ユーザー／グループ単位の同時接続上限（FTPS / FTP / SFTP 全セッション合算カウント・アトミック上限判定）およびグループ編集 API（`PUT /api/v1/groups/{id}`）を実装
- アカウント有効期限通知（事前通知日数・チェック間隔設定、重複送信抑止付きバックグラウンド監視、Webhook / SIEM / 監査ログ連携、`GET /api/v1/ftp-users/expiring`、ダッシュボード期限アラート一覧）を実装
- Web UI / Desktop UI にアクセス制御高度化設定（ユーザー詳細・グループ編集・サーバー設定・ダッシュボード期限アラート）・用語集用語・MkDocs 公式ガイド（`access-control.md`）および `.jfbak` バックアップ／リストア対応を追加

### 修正（Windows インストーラー）
- `ShowLanguageDialog=auto` を設定し、更新・再インストール時および日本語／英語 Windows での新規インストール時に言語選択ダイアログを自動スキップするよう改善

## [1.5.1] - 2026-12-27

### 改善（UI / UX）
- サーバー設定画面（Web UI / Desktop UI）のセクション 1〜10 ごとに「キャンセル (再読み込み)」「OK (保存して即時適用)」ボタンおよび操作セクション直下のフィードバック表示を配置し、上部設定変更時のスクロール操作を不要化（二重送信防止・読み取り専用ロールのボタン無効化・モバイル幅最適化に対応）

### 改善（Windows インストーラー）
- 更新・再インストール時の前回選択言語の自動引き継ぎ（`UsePreviousLanguage=yes`）を追加
- 新規インストール時のデータ配置場所（`DataDirectory`、既定 `C:\ProgramData\JinraiFTPD\data`、`/DATADIR=` 引数対応、更新時は既存パスをレジストリ／サービス `ImagePath`／`appsettings.json` から自動復元してスキップ）指定ページを追加し、アンインストール時の参照先も整合
- 新規・更新・再インストール共通の完了画面で「JinraiFTPD サービスを開始する」＆「Web UI を起動する」チェックボックスを連動（ON 時は有効化＆既定 ON、OFF 時はグレーアウト＆自動解除、完了時はサービス開始と最大 15 秒の待受待機後に通常ユーザー権限で既定ブラウザを起動）

## [1.5.0] - 2026-12-27

### 追加（SFTP プロトコル対応）
- Rust エンジンへ `russh` / `russh-sftp` による SFTP v3 専用サーバーを実装（シェル・PTY・`exec`・ポートフォワーディング・`symlink` を全面拒否するハードニング設計、既存の VFS・ACL・クォータ・帯域制限・ClamAV・IP ブロック・アカウントロック・監査ログ・SIEM・監視メトリクス・セッション Kick・グレースフル停止と完全連動）
- .NET 側へ SFTP サーバー設定（有効化・待受ポート・パスワード／公開鍵認証・公開鍵必須・バナー）、SSH ホスト鍵管理（ECDSA P-256 自動生成・暗号化永続化・ローテーション API）、ユーザー別 SSH 公開鍵管理（純 C# OpenSSH パーサー・`SHA256` フィンガープリント・2048bit 未満 RSA / DSA 拒否・上限 32 件・暗号化バックアップ＆リストア対応）、および gRPC IPC 契約拡張（`AuthenticatePublicKey` / `Stat` / `RemoveDirectory` / `ReadAt` / `WriteAt`）を追加
- Web UI / Desktop UI のサーバー設定画面へ SFTP 設定・SSH ホスト鍵管理（SuperAdmin ローテーション）、FTP ユーザー詳細編集モーダルへ SSH 公開鍵管理、ダッシュボードへプロトコル表示（`FTPS` / `FTP` / `SFTP`）を追加
- MkDocs 公式マニュアルへ SFTP 接続ガイド（`sftp.md`：FileZilla / WinSCP / OpenSSH `sftp` 手順）および画面解説・用語集用語を追記

### 改善（依存関係・CI）
- `Cargo.lock` の `yanked` クレート（`pin-project-lite` / `serde` 系）を更新し `cargo audit` の警告を 0 件へ解消
- `release.yml` の `cargo audit` ステップへ Informational 警告の詳細出力（種別・パッケージ名・バージョン・ID・タイトル）を追加

## [1.4.5] - 2026-12-27

### 修正（FTPS エンジン）
- FTPS 制御チャネルの全切断経路（アイドルタイムアウト `421`・`QUIT` `221`・強制切断・`AUTH` エラー・早期拒否等）に TLS グレースフルシャットダウン（フラッシュ・`close_notify` 送信・短時間ドレイン）を実装し、FileZilla / GnuTLS で発生していた `GnuTLS error -110` 警告を解消

### 改善（UI / UX・ドキュメント）
- ダッシュボード「SERVER BROWSER」のセッション複数選択（Ctrl / Cmd・Shift 範囲選択・自動更新時の選択維持）および一括強制切断 (Kick) に対応（Web UI / Desktop UI）
- 「ヘルプ & バージョン情報」画面のローカルマニュアル未配置案内を OS 固有のパス区切り・実バージョン ZIP 名表記へ修正し、対象 GitHub Releases ページへのリンクおよびデータフォルダを開く（Windows ローカル Desktop UI）／パスをコピーする導線を追加
- `SECURITY.md`（日本語・英語）の脆弱性報告手順を最新の GitHub UI（`Security and quality` タブおよびページ右上の `Report a vulnerability` ボタン）へ更新

## [1.4.4] - 2026-12-26

### 追加（監視・ログ連携モジュール）
- 公式拡張モジュール「SIEM & ログ転送」（`jinrai.observability.logforwarder`）を新設。FTP イベント・セキュリティイベント・監査イベントを Syslog (RFC 5424 / CEF / JSON・TLS 既定)、SIEM HTTP エンドポイント（Bearer / Splunk HEC / カスタムヘッダー認証・バッチ送信）、および Windows イベントログ（`advapi32.dll` ゼロ依存実装・EventID `1000`〜`1400`）へノンブロッキング有界キュー経由で非同期転送可能に（接続テスト・Web UI / Desktop UI 設定フォーム対応）
- 公式拡張モジュール「監視メトリクス連携」（`jinrai.observability.metrics`）を新設。Prometheus / OpenMetrics 形式の `/metrics` エンドポイント（定数時間 Bearer 認証・許可 IP/CIDR 制御・17 指標ファミリ / 最大 23 系列）および Zabbix Trapper 定期プッシュ（最大 20 アイテムキー・平文 TCP 許可ガード）を追加（接続テスト・Web UI / Desktop UI 設定フォーム対応）

### ドキュメント・セキュリティ・CI 改善
- MkDocs 公式マニュアルへ監視・ログ連携ガイド（`observability.md`）および新規 2 モジュールの解説を追記
- ドキュメント生成依存 `mkdocs-material` を `9.7.7` へ更新（検索サジェストの DOM XSS 修正をオフライン配布パッケージ `jinraiftpd-docs-v1.4.4.zip` にも反映）
- GitHub Actions ワークフローを Node.js 24 対応アクションへ更新し、非推奨ランタイム警告を解消

## [1.4.3] - 2026-12-26

### 追加（ドキュメント / マニュアル・オフライン対応）
- MkDocs Material ベースの公式ドキュメント（全メニュー・項目解説および自動生成用語集）を新設し、GitHub Pages（`https://momo-i.github.io/JinraiFTPD/`）への自動公開ワークフロー（`docs.yml`）を追加
- 完全オフライン閲覧・日本語全文検索に対応した個別配布パッケージ **`jinraiftpd-docs-v1.4.3.zip`** を GitHub Releases の配布アセットおよび `SHA256SUMS.txt` に追加
- バックエンドにローカルマニュアル検出・安全配信機能（`<DataDirectory>/docs/` → `/docs/` 配信・パストラバーサル／リパースポイント拒否・専用 CSP）を追加し、Web UI / Desktop UI の「ヘルプ & バージョン情報」画面からオンラインマニュアル・用語集・ローカルマニュアルへ直接アクセスできる導線を整備

### 改善（UI 文言・用語・句読点の全面統一）
- 機械可読な用語集正本（`docs/terminology/glossary.json`）および表記ゆれ自動検証・修正・用語集生成スクリプト（`scripts/terminology-check.ps1`）を導入
- Web UI / Desktop UI / バックエンド全 UI 表示文言の表記ゆれ（`サーバー` / `ユーザー` / `既定` / `フィルター` / `プレースホルダー` / `クォータ` / `再読み込み` / `リストア` / `フォルダ`・`ディレクトリ` 等）、誤字（`規定` → `既定`）、閉じカッコ直後の句点、記号の全半角、文体・末尾句点、画面見出し、およびダッシュボード詳細ラベルを統一

## [1.4.2] - 2026-12-26

### 改善（アップデート通知 / UI・UX）
- ヘルプ＆バージョン情報画面（Web UI / Desktop UI）のリリースノート表示を、外部依存なしの安全な Markdown レンダリング（見出し・箇条書き・太字・インラインコード・安全な GitHub リンク）へ対応
- 全画面共通のヘッダー更新通知バナーを追加し、詳細（ヘルプ画面）へのワンクリック遷移およびバックエンド定期チェック結果のフロントエンド自動反映に対応
- アップデート通知の柔軟な抑制制御（「このバージョンをスキップ」「日数指定で後で通知（スヌーズ）」「抑制解除」）をバックエンド設定へ永続化し、Web UI / Desktop UI 間で共有可能に
- 開発環境（`Development`）限定でアップデート通知 UI を検証できる現在バージョンシミュレーション設定（`UpdateCheck:DevelopmentSimulatedCurrentVersion`）を追加

## [1.4.1] - 2026-12-25

### 改善（UI / UX）
- アップデート確認画面（Web UI / Desktop UI）の「今すぐ確認」実行後のメッセージを結果に応じて明確化（更新がない場合は「更新がありません。」、キャッシュ返却時はその旨を補足、新バージョンあり時は「新しいバージョン（vX.Y.Z）が利用可能です。」を表示）し、通知バナーの閉じる／クリア機能および画面遷移時の自動リセットを追加
- 拡張モジュール `jinrai.notifications.webhook` の表示名を「カスタム Webhook 通知」へ変更し、サーバー設定「8. イベント通知(Webhook / メール)」とモジュール管理「カスタム Webhook 通知」を相互にワンクリックで開ける双方向ナビゲーション導線（Web UI のスムーズスクロール＆ハイライト／Desktop UI のカード強調表示）を追加

## [1.4.0] - 2026-12-25

### 追加
- **アップデート通知機能（GitHub Releases 連携）**
  - 定期自動チェックおよび `ETag` キャッシュに対応したバックグラウンド更新確認サービスを追加
  - Web / Desktop 管理画面での現在・最新バージョン確認、手動チェック、ON/OFF 設定、およびサイドバー通知バッジを追加
- **VFS ファイル保持ポリシー機能**
  - `ArchiveMove`（階層維持移動）および `ArchiveZip`（ZIP 圧縮アーカイブ）の定期／手動実行を追加
  - `Delete`（削除）アクションを定期実行・一括実行からハードガードで除外し、個別手動実行かつ明示確認（`confirmDelete`）必須の安全仕様を実装
  - 事前確認用 Dry-Run プレビュー、実行履歴管理、および監査ログ連携を実装
  - ドライブルート・UNC ルート・OS システム重要領域・JinraiFTPD 自身の保護ディレクトリ（およびその親ディレクトリ）をポリシー保存時と実行直前の二重チェックで拒否する多層ハードブロック安全ガード（`RetentionPathSafetyGuard`）を追加

### 修正・開発体験改善
- Visual Studio 2026 での `Development` 環境起動プロファイル整備、開発用ポート／データディレクトリ（`.dev-data/`）分離、および Rust エンジンバイナリの自動探索を追加
- `BackgroundService` 終了時の `OperationCanceledException` を明示的に捕捉し、デバッグ終了時の未処理例外停止を解消

## [1.3.1] - 2026-12-23

### 修正
- 約 1 MB 以上の大容量 FTPS `STOR` アップロードが 0 KB のまま停止し、一時ファイル（`.vftp.part.*.tmp`）とセッションが残留する不具合を修正
- Windows インストーラーの上書き更新時に旧バージョンの `{app}\wwwroot` フォルダが削除されなかった不具合を修正
- Web 管理 UI（`SCR-045` モジュール設定）の項目説明ツールチップを `fixed` 動的クランプ配置へ変更し、サイドバー・画面端での見切れを解消
- `.github/workflows/release.yml` のアーカイブ検証において、`set -euo pipefail` と `grep -Eq` による SIGPIPE 誤検知を解消

### 改善・セキュリティ / コンプライアンス
- Web / Desktop モジュール設定画面の項目名を日本語化し、マウスオーバー／タップ対応ツールチップ説明および許可系・拒否系の色分け表示を追加
- OSS ライセンス自動検証（`scripts/oss-license-check.ps1` / `cargo-deny`）、`THIRD-PARTY-NOTICES.md` の自動生成・全配布パッケージ同梱、および CycloneDX SBOM 出力・CI ゲートを導入
- `Cargo.toml` のライセンス表記を MIT へ整合し、`cargo fmt` による Rust コード整形を実施
- `README.md` / `README_en.md` の免責事項を上部の Note 直下へ移動し、`SECURITY.md` のサポート対象バージョンを最新化

## [1.3.0] - 2026-12-21

### 改善・リファクタリング
- `ManagementResourceEndpoints`（管理 API）を機能ドメイン別の `partial` ファイルへ分割
- Desktop `ManagementApiClient` の HTTP 通信・401 検知・エラー解析を共通ヘルパー化し、機能ドメイン別 `partial` ファイルへ分割
- Desktop `MainWindowViewModel` を画面・ドメイン別の `partial` ファイルへ分割
- Rust エンジン `server/mod.rs` を責務・コマンド群別サブモジュールへ分割
- アーキテクトスキル（`jinraiftpd-architect`）のディレクトリ名・スキル名を統一し、ファイル分割・重複防止規約を追記

### 追加・変更
- Web 管理 UI の静的アセット（`wwwroot`）を CSS（`wwwroot/css/*.css`）および JS（`wwwroot/js/*.js`）へ責務別に分離し、アセンブリ埋め込み配信へ移行（配布パッケージ／インストーラーから外部 `wwwroot` 同梱を撤廃）
- Linux SingleFile 公開時の `IL3000` エラー解消のため `EmbeddedWebRootFileProvider` の `Assembly.Location` 参照を廃止
- Web 管理 UI をスマートフォン／タブレット対応のレスポンシブ・モバイル UI へ最適化（`responsive.css`、オフキャンバス・ドロワーナビ、監視・即応系および管理・設定系画面の最適化）

## [1.2.1] - 2026-12-21

### 追加
- 安全なインプロセス・ホスト再起動機能（`POST /api/v1/maintenance/restart` API、Web / Desktop 管理 UI の再起動ボタン、および自動復帰ポーリング）を追加
- Windows インストーラーに既存停止中 Windows サービスへの対応（追加タスク画面の状態補足表示、完了画面への案内追記、および既定 OFF の任意開始チェックボックス）を追加

### 修正
- Windows インストーラー完了画面からの既存サービス開始エントリに `runascurrentuser` を付与し、管理者権限で正しく実行されるよう修正

## [1.2.0] - 2026-12-20

### 追加
- アップロード確定前検証フック（`OnUploadVerifyAsync`）および ClamAV 連携モジュール `JinraiFTPD.Module.Security.ClamAv`（`clamd` `zINSTREAM` ストリームスキャン、既定 `FailClose`、マルウェア検知時の通知連携、管理 UI 疎通確認ボタン）を実装
- S3 互換ストレージ拡張基盤（`IStorageProviderFactory` / `IStorageProviderRegistry`）およびモジュール `JinraiFTPD.Module.Storage.S3`（純粋 .NET 10 AWS SigV4 クライアント、マルチパートアップロード、Web / Desktop の VFS マウント画面 S3 対応・既定設定フォーム）を実装
- 外部認証プロバイダ拡張基盤（`IFtpAuthProvider`）および LDAP 認証モジュール `JinraiFTPD.Module.Auth.Ldap`（純粋 .NET 10 LDAP v3 クライアント、LDAPS / StartTLS、Search+Bind / Direct Bind、グループマッピング、Web / Desktop の専用設定フォーム・疎通確認ボタン）を実装
- モジュール設定の永続化ストアと更新管理 API `PUT /api/v1/modules/{id}`、および Web（`SCR-045`）/ Desktop 管理画面での有効化切替・設定編集フォームを実装

### 改善・CI
- シークレットマスキング規則・モジュール設定バリデーション・ヘルスチェック RBAC 判定を `Contracts` 軸で共通化し、Web / Desktop モジュール編集 UI の重複処理を整理
- 不要な `using` と未使用コードを整理し、`docs` 配下のローカル Office 設計書を `.gitignore` へ追加
- GitHub Actions の Artifact ストレージ上限対策として、`.github/workflows/release.yml` を Draft Release 直アップロード方式へ移行

## [1.1.0] - 2026-12-17

### 追加
- 拡張モジュール基盤（モジュラーモノリス Phase 1）を実装：`JinraiFTPD.Contracts`（共通契約定義）、依存順モジュールローダー、`FtpEventHookDispatcher`、および IPC 連携
- リファレンス公式モジュール `JinraiFTPD.Module.Notifications`（FTP イベントの HMAC-SHA256 署名付き Webhook 通知）を追加
- 管理 API `GET /api/v1/modules` および Web UI / Desktop の「モジュール管理」画面を追加し、左サイドメニューの独立項目（`SCR-045`）として配置

### ドキュメント・CI
- パブリック公開に向けて `README.md` / `README_en.md` の免責事項・ライセンス表記および `SECURITY.md` を整備
- `.github/workflows/release.yml` の CI 対象ブランチに `release/*` / `dev/*` を追加し、リリース時の `master` / タグ重複 CI 実行を抑止する `concurrency` 設定へ調整

## [1.0.0] - 2026-12-16

### 初回正式リリース
- Windows / Linux ネイティブ対応の **C# (.NET 10) + Rust ハイブリッド型 FTP / FTPS サーバー**（Explicit / Implicit FTPS、TLS 1.2 / 1.3、TLS Session Resumption 強制、`PROT P` 必須化、Bounce / PASV ハイジャック対策）
- 6 段階仮想パス正規化・OS ハンドル安全走査（`openat O_NOFOLLOW` / `OPEN_REPARSE_POINT`）を備えた仮想ファイルシステム（VFS）、階層的 ACL、Quota 管理、孤立一時ファイル GC
- 組み込み Web 管理 UI およびクロスプラットフォーム Avalonia Desktop GUI（WebAuthn パスキー、ID/PW + TOTP MFA、Ed25519 公開鍵認証、リアルタイム転送グラフ・ログ・セッション監視）
- 運用・セキュリティ機能（暗号化バックアップ `.jfbak`、Webhook / SMTP 通知、自動 IP ブロック、メンテナンスモード & 安全停止、SHA-256 ハッシュチェーン監査ログ、ログローテーション）
- Windows サービス / Linux `systemd` ネイティブ統合、Windows Inno Setup インストーラー（ポート競合チェック・上書き更新・ダウングレード防止・外部ファイアウォール検知）、Linux DEB / RPM / `tar.gz`（`musl` 静的リンク）パッケージング、および GitHub Actions 自動リリース基盤

[1.10.2]: https://github.com/momo-i/JinraiFTPD/compare/v1.10.1...v1.10.2
[1.10.1]: https://github.com/momo-i/JinraiFTPD/compare/v1.10.0...v1.10.1
[1.10.0]: https://github.com/momo-i/JinraiFTPD/compare/v1.9.6...v1.10.0
[1.9.6]: https://github.com/momo-i/JinraiFTPD/compare/v1.9.5...v1.9.6
[1.9.5]: https://github.com/momo-i/JinraiFTPD/compare/v1.9.4...v1.9.5
[1.9.4]: https://github.com/momo-i/JinraiFTPD/compare/v1.9.3...v1.9.4
[1.9.3]: https://github.com/momo-i/JinraiFTPD/compare/v1.9.2...v1.9.3
[1.9.2]: https://github.com/momo-i/JinraiFTPD/compare/v1.9.1...v1.9.2
[1.9.1]: https://github.com/momo-i/JinraiFTPD/compare/v1.9.0...v1.9.1
[1.9.0]: https://github.com/momo-i/JinraiFTPD/compare/v1.8.0...v1.9.0
[1.8.0]: https://github.com/momo-i/JinraiFTPD/compare/v1.7.2...v1.8.0
[1.7.2]: https://github.com/momo-i/JinraiFTPD/compare/v1.7.1...v1.7.2
[1.7.1]: https://github.com/momo-i/JinraiFTPD/compare/v1.7.0...v1.7.1
[1.7.0]: https://github.com/momo-i/JinraiFTPD/compare/v1.6.2...v1.7.0
[1.6.2]: https://github.com/momo-i/JinraiFTPD/compare/v1.6.1...v1.6.2
[1.6.1]: https://github.com/momo-i/JinraiFTPD/compare/v1.6.0...v1.6.1
[1.6.0]: https://github.com/momo-i/JinraiFTPD/compare/v1.5.5...v1.6.0
[1.5.5]: https://github.com/momo-i/JinraiFTPD/compare/v1.5.4...v1.5.5
[1.5.4]: https://github.com/momo-i/JinraiFTPD/compare/v1.5.3...v1.5.4
[1.5.3]: https://github.com/momo-i/JinraiFTPD/compare/v1.5.2...v1.5.3
[1.5.2]: https://github.com/momo-i/JinraiFTPD/compare/v1.5.1...v1.5.2
[1.5.1]: https://github.com/momo-i/JinraiFTPD/compare/v1.5.0...v1.5.1
[1.5.0]: https://github.com/momo-i/JinraiFTPD/compare/v1.4.5...v1.5.0
[1.4.5]: https://github.com/momo-i/JinraiFTPD/compare/v1.4.4...v1.4.5
[1.4.4]: https://github.com/momo-i/JinraiFTPD/compare/v1.4.3...v1.4.4
[1.4.3]: https://github.com/momo-i/JinraiFTPD/compare/v1.4.2...v1.4.3
[1.4.2]: https://github.com/momo-i/JinraiFTPD/compare/v1.4.1...v1.4.2
[1.4.1]: https://github.com/momo-i/JinraiFTPD/compare/v1.4.0...v1.4.1
[1.4.0]: https://github.com/momo-i/JinraiFTPD/compare/v1.3.1...v1.4.0
[1.3.1]: https://github.com/momo-i/JinraiFTPD/compare/v1.3.0...v1.3.1
[1.3.0]: https://github.com/momo-i/JinraiFTPD/compare/v1.2.1...v1.3.0
[1.2.1]: https://github.com/momo-i/JinraiFTPD/compare/v1.2.0...v1.2.1
[1.2.0]: https://github.com/momo-i/JinraiFTPD/compare/v1.1.0...v1.2.0
[1.1.0]: https://github.com/momo-i/JinraiFTPD/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/momo-i/JinraiFTPD/releases/tag/v1.0.0

