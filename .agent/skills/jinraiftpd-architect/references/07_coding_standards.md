# 07. 共通ドキュメントコメント規約（ファイルヘッダ・関数/メソッドヘッダ）

## 1. 適用範囲と除外対象
- **対象ソースファイル**：リポジトリ内の C#（`.cs`）、Rust（`.rs`）、および JavaScript（`.js` / `wwwroot/index.html` 内 `<script>`）ソースコード。
- **除外対象**：自動生成ファイル（`obj/`、`bin/`、`target/`、`*.g.cs`、`*.Designer.cs`）およびサードパーティライブラリ。

---

## 2. ファイルヘッダ共通項目
すべての対象ソースファイルの先頭（`wwwroot/index.html` の場合は `<script>` タグ直後）に、以下の 5 項目を日本語で記載する。

| 項目 | 記載内容 |
| :--- | :--- |
| **ファイル名** | 対象ファイルのベース名（例：`ExampleService.cs`、`example.rs`、`index.html (Management UI Script)`） |
| **機能概要** | そのファイル／モジュールが担う責務・機能の概要（日本語 1 行） |
| **作成者** | ローカル Git 設定の `user.name`（取得できない場合は `JinraiFTPD Contributors`） |
| **作成日** | 初回作成日（`YYYY-MM-DD` 形式、Git 履歴または作成当日日付） |
| **更新日** | 最終更新日（`YYYY-MM-DD` 形式。既存ファイル修正時は必ず**当日の日付**へ更新する） |

---

## 3. 言語別フォーマット定義

### 3.1 C# (`.cs`)
- **ファイルヘッダ**（ファイル先頭 1 行目に配置）：
```csharp
// ============================================================================
// ファイル名 : ExampleService.cs
// 機能概要   : ○○機能を提供するサービスクラス
// 作成者     : <Author>
// 作成日     : YYYY-MM-DD
// 更新日     : YYYY-MM-DD
// ============================================================================
```

- **関数・メソッドヘッダ（XML ドキュメントコメント）**：
  - `public` / `internal` / `private` / `protected` を問わず、主要な全メソッドおよびコンストラクタの直前（`[Fact]` / `[RelayCommand]` / `[ObservableProperty]` 等の属性がある場合は属性の直前）に配置する。
```csharp
/// <summary>
/// [関数名] 処理の概要を記述します。
/// </summary>
/// <param name="arg1">引数の説明。</param>
/// <returns>戻り値の説明（void の場合は省略可）。</returns>
/// <remarks>
/// 注意点：スレッドセーフ性、発生し得る例外、null 許容条件、副作用など。特記事項がなければ「特になし」。
/// </remarks>
```
- **C# 実装上の注意点（`<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` 準拠）**：
  - XML コメント本文中の `<`, `>`, `&` は必ず `&lt;`, `&gt;`, `&amp;` にエスケープすること。
  - `<param name="...">` は実際の仮引数名と完全一致させること。
  - トップレベルステートメント（`Program.cs` 等）の実行文自体には `///` を付与しないこと（CS1587 警告防止）。

---

### 3.2 Rust (`.rs`)
- **ファイルヘッダ**（ファイル先頭 1 行目に配置）：
```rust
//! ============================================================================
//! ファイル名 : example.rs
//! 機能概要   : ○○処理を担うモジュール
//! 作成者     : <Author>
//! 作成日     : YYYY-MM-DD
//! 更新日     : YYYY-MM-DD
//! ============================================================================
```

- **関数・メソッドヘッダ（Rustdoc 形式）**：
  - `pub` / `pub(crate)` / 非公開を問わず、主要な全 `fn` / `async fn`（`impl` メソッドおよびテスト関数含む）の直前（`#[...]` 属性の直前）に配置する。
```rust
/// [関数名] 処理の概要を記述します。
///
/// # 引数
/// * `arg1` - 引数の説明
///
/// # 戻り値
/// 戻り値の説明（Result の場合は Ok / Err の条件）
///
/// # 注意点
/// 非同期ロックの取得順序、パニック条件、キャンセル時の挙動など。
```
- **Rust 実装上の注意点（`cargo clippy --all-targets -- -D warnings` 準拠）**：
  - `///` ドキュメントコメントと対象アイテム（または `#[...]` 属性）の間に空行を入れないこと（`clippy::empty_line_after_doc_comments` 防止）。
  - `use` 文やローカル文には `///` コメントを付与しないこと。

---

### 3.3 JavaScript (`.js` / `wwwroot/index.html`)
- **ファイルヘッダ**（`.js` 先頭または `wwwroot/index.html` 内 `<script>` タグ直後に配置）：
```javascript
/**
 * @file index.html (Management UI Script)
 * @description ○○機能を提供するフロントエンドスクリプト
 * @author <Author>
 * @created YYYY-MM-DD
 * @updated YYYY-MM-DD
 */
```

- **関数ヘッダ（JSDoc 形式）**：
  - 全 `function` / `async function` および主要な名前付きヘルパー関数（`v`, `out`, `esc`, `copyGuid` 等）の直前に配置する。
```javascript
/**
 * [関数名] 処理の概要を記述します。
 * @param {string} arg1 - 引数の説明
 * @returns {Promise<void>} 戻り値の説明
 * @note 注意点（DOM 要素の存在前提、非同期競合など）
 */
```
- **JavaScript 実装上の注意点**：
  - JSDoc コメント内にリテラル `*/` を含めないこと。

---

## 4. 改行コード規約（CRLF 統一）

- **基本原則**：
  - リポジトリ内のテキストファイル（`.cs`, `.html`, `.js`, `.css`, `.json`, `.xaml`, `.axaml`, `.md`, `.ps1`, `.csproj`, `.props`, `.slnx`, `.proto`, `.rs`, `.toml`, `.yml`, `.yaml`, `.txt`, `.editorconfig`, `.gitattributes`, `.gitignore` 等）の改行コードは **`CRLF`（`\r\n`）** に統一し、LF との混在を残さないこと。
  - **例外**：Linux 向け POSIX シェルスクリプト（`*.sh`）および systemd ユニットファイル（`*.service`）のみ **`LF`（`\n`）** を維持する。
- **恒久対策 ＆ 自動検証**：
  - リポジトリ直下の `.editorconfig`（`end_of_line = crlf`）および `.gitattributes`（`* text=auto eol=crlf` および拡張子別指定）によって改行コードを強制する。
  - `JinraiFTPD.UnitTests`（`UT_WEBUI_EOL_001`）にて `wwwroot/index.html` に単独の LF（`\r` を伴わない `\n`）および単独 CR が混在していないことを自動検証する。

---

## 5. ファイル分割・重複防止・共通ヘルパー利用規約

### 5.1 ファイル肥大化防止の基準
- 新規・既存を問わず、1 ファイルの目安を概ね 800〜1,000 行以内とし、複数ドメインの責務が混在する場合はドメイン別の `partial` クラスまたは専用ファイルへ分割すること。
- 管理 API エンドポイントは機能ドメイン別の `ManagementResourceEndpoints.<Domain>.cs` へ配置し、`ManagementResourceEndpoints.cs` へ直接ベタ書きで追記しないこと。
- Desktop 画面ロジックは既存の `MainWindowViewModel.<Domain>.cs` パターンに従い `partial` 分割すること。
- Desktop の管理 API クライアントは機能ドメイン別の `ManagementApiClient.<Domain>.cs` へ配置し、DTO は `Models/ManagementApi*Dtos.cs` へ整理すること。
- Rust エンジンの制御サーバー（`rust/jinraiftpd-engine/src/server/`）に新規 FTP コマンドや処理を追加する場合は、`server/mod.rs` へ直接追記せず、責務・コマンド群別のサブモジュール（`session.rs` / `auth.rs` / `data_channel.rs` / `listing.rs` / `transfer.rs` / `file_ops.rs` 等）へ配置すること。
- Web 管理 UI（`src/JinraiFTPD.Management.Api/wwwroot/`）は `JinraiFTPD.Management.Api` へ埋め込みリソースとして組み込み、`JinraiFTPD.Host.exe` 単体から配信すること（外部 `wwwroot` フォルダの配布を行わない）。
- `wwwroot/index.html` には HTML マークアップ構造のみを記述し、インライン `<style>` / `<script>` ブロックを追加してはならない。CSS は `wwwroot/css/*.css`、JavaScript は責務別の `wwwroot/js/*.js` へ配置し、各ファイル概ね 800〜1,000 行以内を目安とすること。

### 5.2 既存共通ヘルパーの再利用ルール（コピペ・重複実装禁止）
- 類似機能を実装する前に、以下の既存共通ヘルパーを確認・再利用すること：
  - シークレット判定・マスク・維持／クリア：`JinraiFTPD.Contracts.Security.SecretMaskingHelper`
  - モジュール管理 API の RBAC 認可判定：`JinraiFTPD.Contracts.Security.ModuleEndpointAuthorization`
  - Web UI モジュール画面のシークレット入力欄・疎通確認：`createSecretFieldGroup` / `runModuleHealthCheck`
  - Desktop モジュール画面のシークレット解決・疎通確認：`MainWindowViewModel.Modules.cs` 内の共通ヘルパー（`ResolveSecretForUpdate`、`RunModuleHealthCheckAsync` 等）
  - Desktop の管理 API 通信：新規 API 呼び出しは必ず `ManagementApiClient.cs` の共通ヘルパー（`SendCoreAsync` / `SendJsonAsync<T>` / `SendNoContentAsync` / `EnsureSuccessOrThrowAsync` / `SendTextDownloadAsync` / `SendBinaryDownloadAsync` 等）を経由し、各メソッド内での個別 401 検知・エラー JSON 解析のコピペを禁止する。
- モジュール層（`src/Modules/*`）からの共通化は外部依存ゼロの `JinraiFTPD.Contracts` 配下に限定し、`JinraiFTPD.Host` や `JinraiFTPD.Management.Api` への逆参照を絶対に作らないこと。

### 5.3 不要コード・`using` の即時整理
- 実装完了時に、変更ファイルへ未使用 `using`（`IDE0005`）および未使用のプライベート関数・変数が残っていないことを必ず確認すること。

### 5.4 Web UI モバイル対応規約
- 新規画面・テーブル・フォームを Web UI へ追加する際は、`wwwroot/css/responsive.css` または `wwwroot/css/responsive-screens.css`（1 ファイル 800 行目安を超えないよう責務別分割）へブレークポイント（`1024px` / `768px` / `480px`）対応を必ず含めること。
- データテーブルには `.mobile-card-table` クラスおよび各 `<td>` への `data-label` 属性を付与し、モバイル幅（`<= 768px`）で横スクロール不要な縦積みカード表示へ変換できること。
- モバイル幅では入力欄 `font-size >= 16px`（iOS 自動ズーム防止）、主要ボタン・リンク・チェックボックスのタップ領域 `min-height: 44px`、パス・ドメイン・ハッシュ等の長文折り返し（`overflow-wrap: anywhere`）を徹底し、デスクトップ幅（`> 1024px`）のレイアウトへ副作用を出さないこと。
- 共通ピル型バッジ（`.badge-success` / `.badge-danger` / `.badge-warning` / `.badge-muted`）およびヘッダーのテーマ切替コントロール（`data-theme`・`system` 既定・FOUC 防止早期適用）は、ライト／ダーク両テーマおよびモバイル縦積みカード表示（`.mobile-card-table`）で視認性とレイアウトが崩れないこと。
