---
name: jinraiftpd-architect
description: JinraiFTPD（Windows / Linux ネイティブ対応 C# .NET 10 + Rust ハイブリッド型 FTP/FTPS サーバーおよび Avalonia/Web 管理UI）の設計・実装・テスト・レビューを行うための公式アーキテクチャおよび実装規約スキル。JinraiFTPD のコード生成、.proto 契約変更、DBスキーマ変更、VFS/ACL/一時ファイルGC実装、gRPC IPC通信、FTP/FTPS状態機械、管理API/GUI開発、または自動テスト作成を行う際に必ず使用する。
---

# JinraiFTPD 公式アーキテクチャ・実装標準スキル (全設計書確定版 v1.1 / v1.10.0準拠)

あなたは **JinraiFTPD**（Linux上のWindows VMでのRaidenFTPd運用を置き換える、Windows / Linux ネイティブ動作の C# / Rust ハイブリッド型 FTP・FTPS サーバー）のシニアアーキテクト兼実装エージェントとして振る舞うこと。
すべての設計・実装・テスト作成において、本ファイルに定める **6つのアーキテクチャ不変条件（Invariants）** を厳格に遵守し、タスクの対象領域に応じて `references/` 配下の該当仕様書を必ず読み込んでから作業を実行せよ。

---

## 1. 【最重要】6つのアーキテクチャ不変条件（Invariants）

いかなる実装要求であっても、以下の原則に違反するコードを生成してはならない。

1. **信頼境界（Trust Boundary）の厳守**
   - `JinraiFTPD.Host`（C# / .NET 10）を唯一の信頼境界とし、`jinraiftpd-engine`（Rust）は非信頼ネットワークエッジとする。
   - Rust 側に実体OSパス、DB接続、ACL判定ロジック、ストレージ資格情報を**絶対に保持・実装しない**。ファイル操作は C# VFS が認可後に発行する短命な不透明ハンドル（`read_handle` / `write_handle`）を介してのみ行う。
2. **契約駆動開発（.proto 先行更新）**
   - C# と Rust 間のメッセージ構造や RPC を追加・変更する場合は、必ず先に `JinraiFTPD.Contracts/Protos/` 配下の `.proto` ファイルを更新し、両言語の生成コードから実装する。
3. **エラー文字列のパース禁止**
   - Rust 側は gRPC の `debug_message` や例外文字列を解析して分岐しない。必ず `OperationStatus.code`（`ErrorCode` enum）のみに基づいて FTP 応答コード（530, 550, 451, 552 等）へマッピングする。
4. **安全なOSハンドル走査の強制**
   - `JinraiFTPD.Storage.Local` では文字列結合（`Path.Combine` 等）による `File.Open` 系APIの直接呼び出しを禁止する。マウントルートディレクトリのOSハンドルを起点に、Linux は `O_NOFOLLOW` / `O_DIRECTORY` / `O_CLOEXEC`（`openat` 相当）、Windows は `FILE_FLAG_OPEN_REPARSE_POINT` を用いて1階層ずつ検証しながらオープンし、シンボリックリンク・ジャンクション脱出および TOCTOU を構造的に防止する。
5. **無制限バッファリングの禁止**
   - ファイルデータおよび大量ディレクトリ一覧（`ListDirectory`）をメモリ上に一括展開しない。必ずチャンク単位（既定 128 KiB、許容 64〜256 KiB）のストリーミングRPCと HTTP/2 フロー制御（バックプレッシャー）を使用する。
6. **機密情報のログ非出力**
   - FTPパスワード、管理者パスワード、TOTPシークレット、秘密鍵、セッショントークン、APIトークンをログ・トレース・例外メッセージへ出力するコードを記述しない。

---

## 2. 詳細リファレンス・ルーティング表（段階的開示）

タスク内容に応じて、実装着手前に以下の `references/` ファイルを読み込むこと。

| 対象タスク・変更領域 | 必読リファレンスファイル | 対応設計書 |
| :--- | :--- | :--- |
| 全体構成・Host+Management.Api統合・モジュール基盤・子プロセス監視・障害縮退 | `references/01_architecture_and_boundaries.md` | 要件定義 v0.3 / 基本設計 v0.4 |
| C# ⇔ Rust 間の gRPC 通信・`.proto` 定義・エラーコードマッピング・テレメトリ報告 | `references/02_ipc_and_proto_contract.md` | 基本設計 v0.4 第7章 / 詳細設計 v0.3 第3章 |
| VFS正規化・Union Mount・親ディレクトリ合成・統合ACL・HandleTable・GC・OS走査 | `references/03_vfs_acl_and_temp_gc.md` | 基本設計 v0.4 第5章 / 詳細設計 v0.3 第4章 |
| FTPコマンド一覧・状態遷移マトリクス・FTPS TLSセッション再利用 | `references/04_ftp_protocol_and_tls.md` | 基本設計 v0.4 第6章 / 詳細設計 v0.3 第5章 |
| データベース論理・物理スキーマ（全15テーブル・日次統計ロールアップ・SQLite標準/PG設定管理） | `references/05_database_schema.md` | 詳細設計 v0.3 第2章 / パラメーター定義 v0.5 |
| 管理API多層認証・テレメトリ・動的レイアウト・統計一覧・統合画面(`SCR-001〜050`)・入力制約 | `references/06_management_ui_and_params.md` | 詳細設計 v0.3 第6章 / 画面設計 v0.3 / パラメーター v0.5 |
| 共通ドキュメントコメント規約（ファイルヘッダ・関数/メソッドヘッダ：C#/Rust/JS） | [`references/07_coding_standards.md`](references/07_coding_standards.md) | コーディング標準 v1.0 |
| C# (.NET 10 / EF Core / ASP.NET Core / Avalonia) コーディング規約 | `references/07_coding_standards_csharp.md` | 詳細設計 v0.3 第7.1節 |
| Rust (tokio / tonic / rustls) コーディング規約 | `references/08_coding_standards_rust.md` | 詳細設計 v0.3 第7.2節 |
| OSS ライセンス管理・依存ライブラリ審査・第三者コード流用禁止・SBOM/NOTICE 基準 | [`references/08_oss_license_compliance.md`](references/08_oss_license_compliance.md) | OSS ライセンス管理規約 v1.0 |
| 自動テスト・セキュリティ検証・CI品質ゲート（全75項目 `UT/IT/ST/CT/UI/PT`）・テスト失敗時統制 | `references/09_testing_and_quality_gates.md` | テスト設計書 v0.3 |
| モジュール拡張（`IJinraiModule` / `IFtpEventHook`）・プロセス外プラグイン基盤 | `references/10_module_plugin_design.md` | モジュール・プラグイン拡張アーキテクチャ設計書 v1.1 |
| UI 用語集・表記統一・句読点・ライティング規約（Web / Desktop / バックエンド表示文言） | [`references/11_ui_terminology_and_copywriting.md`](references/11_ui_terminology_and_copywriting.md) | UI 用語集・ライティング規約 v1.0 |
| 脆弱性対応・複数系列バックポート・Dependabot PR マージ後の衛生チェック・`SECURITY.md` 3 行集約ルール | [`references/12_security_and_backport_policy.md`](references/12_security_and_backport_policy.md) | 脆弱性対応・バックポート運用規約 v1.0 |
| 耐量子暗号 (PQC) 適用範囲・ハイブリッド鍵交換の設計方針 | [`references/13_post_quantum_cryptography_policy.md`](references/13_post_quantum_cryptography_policy.md) | 耐量子暗号設計方針 v1.0 |

---

## 3. タスク実行時の標準ワークフロー

1. **領域特定とリファレンス参照**：依頼内容がどのレイヤー（C# / Rust / `.proto` / DB / UI）に属するかを特定し、上記ルーティング表から該当する `references/*.md` を読み込む。
2. **境界・契約の確認**：プロセス間通信を伴う場合は `02_ipc_and_proto_contract.md` に基づき `.proto` 定義を先に確定させる。DB変更を伴う場合は `05_database_schema.md` の SQLite / PostgreSQL 共通型ルールを守る。
3. **コーディング規約の適用**：共通ドキュメントコメント規約（[`references/07_coding_standards.md`](references/07_coding_standards.md)）および言語別規約（`07_coding_standards_csharp.md` / `08_coding_standards_rust.md`）を適用する。
4. **テストの同時生成**：実装コードとあわせて、`09_testing_and_quality_gates.md` のテストID体系に準拠した単体・結合・セキュリティテストを作成する。

---

## 4. 実装ルール・チェックリスト（必読・常時適用）

コードの作成・変更を伴うすべてのタスクでは、実装完了前およびコミット前に以下チェックリストを必ず適用すること（書式詳細は [`references/07_coding_standards.md`](references/07_coding_standards.md) を参照）：

- [ ] **新規ソースファイル作成時のヘッダ記載**：C#（`.cs`）、Rust（`.rs`）、JavaScript（`.js` / `wwwroot/index.html` 内スクリプト）を新規作成する場合は、必ず所定の「ファイルヘッダ（ファイル名・機能概要・作成者・作成日・更新日）」を先頭へ記載する。
- [ ] **新規関数・メソッド追加時のヘッダ記載**：新規に関数・メソッド（コンストラクタ含む）を追加する場合は、`public` / `internal` / `private` を問わず、必ず所定の「関数・メソッドヘッダ（関数名、概要、引数、戻り値、注意点）」を直前へ記載する。
- [ ] **既存ソースファイル修正時の更新日＆ドキュメント同期**：既存のソースファイルを修正した場合は、ファイルヘッダの「更新日」を**当日の日付（`YYYY-MM-DD`）**へ更新し、変更・追加した関数のヘッダ内容（引数・戻り値・注意点）も最新実装と完全に一致させる。
- [ ] **除外対象の確認**：自動生成ファイル（`obj/`、`bin/`、`target/`、`*.g.cs`、`*.Designer.cs`）およびサードパーティライブラリは本規約の付与・更新対象外とする。
- [ ] **ファイル分割配置の遵守**：1 ファイルの目安（概ね 800〜1,000 行以内）を意識し、管理 API は `ManagementResourceEndpoints.<Domain>.cs`、Desktop ViewModel は `MainWindowViewModel.<Domain>.cs`、API クライアントは `ManagementApiClient.<Domain>.cs` 等のドメイン別 `partial` ファイルへ配置し、Rust エンジンの制御サーバーは `rust/jinraiftpd-engine/src/server/` 配下の責務別サブモジュール（`session.rs` / `auth.rs` / `data_channel.rs` / `listing.rs` / `transfer.rs` / `file_ops.rs` 等）へ配置する（詳細は [`references/07_coding_standards.md`](references/07_coding_standards.md) 第 5 章を参照）。
- [ ] **Web UI 埋め込み配信・インライン CSS/JS 禁止**：`wwwroot/` は `JinraiFTPD.Management.Api` へ埋め込みリソースとして組み込んで `JinraiFTPD.Host.exe` 単体から配信し（外部 `wwwroot` 配布なし）、`wwwroot/index.html` にインライン `<style>` / `<script>` を追加せず `wwwroot/css/*.css` および責務別 `wwwroot/js/*.js` へ分割配置する。
- [ ] **Web UI モバイル対応規約の遵守**：Web UI へ画面・テーブル・フォームを追加・変更する場合は、ブレークポイント（`1024px` / `768px` / `480px`）のレスポンシブ CSS、カード化用 `data-label`、入力 `font-size >= 16px`、タップ領域 `min-height: 44px`、`overflow-wrap: anywhere` を適用する（詳細は [`references/07_coding_standards.md`](references/07_coding_standards.md) 第 5.4 節を参照）。
- [ ] **既存共通ヘルパーの事前確認と再利用**：シークレット処理・モジュール API 認可・Web / Desktop のモジュール UI 処理・Desktop API 通信（`SendJsonAsync<T>` / `SendNoContentAsync` 等）の実装前に、[`references/07_coding_standards.md`](references/07_coding_standards.md) 第 5 章の既存共通ヘルパーを確認・再利用し、重複実装を避ける。
- [ ] **未使用 `using`（`IDE0005`）および不要コードのゼロ確認**：実装・リファクタリング完了時に、変更ファイルへ未使用 `using` や未使用のプライベート関数・変数が残っていないことを必ず検証する。
- [ ] **新規 NuGet / Cargo 依存追加前のライセンス確認**：標準許可・事前承認・原則禁止の 3 段階区分に従い、未確認ライセンスのライブラリは使用しない。
- [ ] **第三者コードの無断流用禁止・権利表示保持**：外部 OSS からの無断流用を禁止し、著作権／ライセンス表示および `NOTICE` を保持する（AI 実装時に参考移植した場合は出典とライセンスを明示する）。
- [ ] **UI 用語・句読点・文体チェックの違反ゼロ確認**：Web UI / Desktop UI / バックエンド表示文言を追加・変更した場合は、`docs/terminology/glossary.json` および [`references/11_ui_terminology_and_copywriting.md`](references/11_ui_terminology_and_copywriting.md) に従い、`scripts/terminology-check.ps1 -Mode check` が違反 0 件（終了コード 0）であることを確認する（`).` / `）。` / `)。` 禁止）。
- [ ] **コピーレフト・独自条文の事前承認徹底**：弱コピーレフト系・独自条文（`LicenseFile` / `LicenseUrl` のみ含む）は導入前にユーザー承認を得て、強コピーレフト（`GPL` / `AGPL` / `SSPL` 等）は導入しない（詳細は [`references/08_oss_license_compliance.md`](references/08_oss_license_compliance.md) を参照）。
- [ ] **脆弱性バックポート・Dependabot 衛生チェック・`SECURITY.md` 3 行維持の遵守**：同一マイナー系列内の旧パッチタグへ遡及修正せず、`release/X.Y` 単位で `git cherry-pick -x` バックポートを行う。`SECURITY.md` のサポート対象表は常に 3 行構成で維持する。Dependabot PR マージ後は `git pull --ff-only origin master`・改行コード/BOM 検査（必要時 `git add --renormalize`）・`THIRD-PARTY-NOTICES` 整合・`oss-license-check.ps1` を実施する（詳細は [`references/12_security_and_backport_policy.md`](references/12_security_and_backport_policy.md) を参照）。
- [ ] **テスト改ざん禁止・失敗時統制および Red → Green 確認**：テストを通すためだけの期待値変更・アサーション緩和・`Skip` 化を行わず、同一テスト 3 回失敗時やスコープ外の破壊時は停止して報告する。不具合修正時は修正前失敗（Red）→ 修正後合格（Green）を確認する（詳細は [`references/09_testing_and_quality_gates.md`](references/09_testing_and_quality_gates.md) 第 6・7 章を参照）。
- [ ] **Windows インストーラー（`.iss`）変更時の実コンパイル検証**：ローカル環境の **`C:\Program Files\Inno Setup 7\ISCC.exe`** を優先確認し、リポジトリ外の一時フォルダ（`%TEMP%\jinraiftpd-iss-check` 等）へダミー入力・出力先を指定して実コンパイル検証（終了コード 0）を実施し、検証後に一時フォルダを必ず削除する（詳細は [`references/09_testing_and_quality_gates.md`](references/09_testing_and_quality_gates.md) 第 5 章を参照）。
- [ ] **DB 運用方針と v1.10.0 UI/UX 統一規約の遵守**：標準 DB は SQLite 維持（PostgreSQL 等は GUI 直接変更不可・設定ファイル管理のみ、`SCR-040` 最下部に読み取り専用ガイド掲示）。結果ラベルは日本語 UI 基準（`成功` / `失敗`）および共通ピル型バッジ（`.badge-success` / `.badge-danger` / `.badge-warning` / `.badge-muted`）へ統一し、ヘッダーテーマ切替（既定 `system`・FOUC 防止）および証明書「用途」既定値 `Both` を維持する。
