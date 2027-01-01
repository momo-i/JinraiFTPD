# AGENTS.md — JinraiFTPD エージェント共通運用ガイド

本ファイルは、複数ツール（Antigravity / Codex 等）が共通で参照する薄い入口および絶対禁止事項（Hard Guardrails）を定義します。

## 1. 必読スキル案内

作業着手前に、必ず公式スキル [`.agent/skills/jinraiftpd-architect/SKILL.md`](.agent/skills/jinraiftpd-architect/SKILL.md) を参照してください。
- **6 つのアーキテクチャ不変条件（Invariants）**
- **詳細リファレンス・ルーティング表**（変更領域に応じた `references/*.md` の段階的開示）
- **実装ルール・チェックリスト**（ファイル／関数ヘッダ、ファイル分割、用語統一、OSS ライセンス等）

## 2. 絶対禁止事項（Hard Guardrails）

- **無断リリース・Push 禁止**: 明示的なリリース指示がない限り、`VERSION` / `rust/jinraiftpd-engine/Cargo.toml` / `CHANGELOG.md` の変更、`master` / `release/*` への統合、`git push`、タグ作成を行わないこと。
- **外部依存の無断追加禁止**: 新規 NuGet / Cargo パッケージや外部 CDN を無断追加しないこと。必要な場合は [`.agent/skills/jinraiftpd-architect/references/08_oss_license_compliance.md`](.agent/skills/jinraiftpd-architect/references/08_oss_license_compliance.md) に従い事前報告・承認を得ること。
- **テスト改ざん禁止**: テストを通すためだけの期待値変更・アサーション削除／緩和・`Skip` 化・回避用条件分岐を禁止すること（詳細は [`.agent/skills/jinraiftpd-architect/references/09_testing_and_quality_gates.md`](.agent/skills/jinraiftpd-architect/references/09_testing_and_quality_gates.md) 第 6 章を参照）。
- **信頼境界・機密情報保護**: Rust エンジン（`rust/jinraiftpd-engine`）側へ実体 OS パス・DB 接続・ACL 判定・ストレージ資格情報を置かないこと。ログ・トレース・API 応答・例外メッセージへパスワード・秘密鍵・トークン等の機密情報を出力しないこと。
- **DB 接続先の GUI 直接変更禁止**: 標準データベースは組み込み SQLite（WAL モード）とし、PostgreSQL 等の外部 DB 接続先は設定ファイル管理のみとする。GUI／API 経由で DB 種別・接続文字列を変更する機能や平文返却を追加しないこと（`SCR-040` 最下部へ読み取り専用ガイドのみ掲示）。
- **Web UI ゼロインライン**: `src/JinraiFTPD.Management.Api/wwwroot/index.html` へインライン `<style>` / `<script>` / `style=` / `onclick=` 属性を追加しないこと。JS の DOM 更新は `document.createElement` + `textContent` のみ、イベント登録は `addEventListener` とし、`.innerHTML` と `window.confirm` を禁止すること。
- **大型 AXAML 保護**: `src/JinraiFTPD.Desktop/Views/MainWindow.axaml`（512 KB 超）を編集した後は、XML 整形式および `</Window>` 終端の欠落がないことを必ず検証すること。
- **改行コード・BOM**: 通常ファイルは **CRLF・UTF-8 BOM なし**、Linux 向け `*.sh` / `*.service` のみ **LF・UTF-8 BOM なし** を維持すること。

## 3. コミット前必須検証ゲート

変更領域に応じて以下を実行し、**違反 0 / 警告 0 / 全合格** を確認してからコミットしてください。

### 共通（.NET / UI / ドキュメント）
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/terminology-check.ps1 -Mode check
dotnet build JinraiFTPD.slnx -c Release -p:EnableSingleFileAnalyzer=true -warnaserror
dotnet test JinraiFTPD.slnx -c Release --no-build --blame-hang-timeout 60s -- xUnit.ParallelizeTestCollections=false
```

### Rust 変更時（`rust/jinraiftpd-engine/`）
```powershell
cargo fmt --manifest-path rust/jinraiftpd-engine/Cargo.toml --check
cargo clippy --manifest-path rust/jinraiftpd-engine/Cargo.toml --all-targets -- -D warnings
cargo test --manifest-path rust/jinraiftpd-engine/Cargo.toml
cargo deny --manifest-path rust/jinraiftpd-engine/Cargo.toml check licenses
cargo audit --file rust/jinraiftpd-engine/Cargo.lock
```

### 依存関係・リリース変更時
```powershell
dotnet restore JinraiFTPD.slnx
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/oss-license-check.ps1 -Mode check
```

### ドキュメント変更時（一時 Python venv 使用・完了後必ず削除）
```powershell
mkdocs build -f mkdocs.yml --strict
mkdocs build -f mkdocs.offline.yml --strict
```
（※ 一時 venv およびビルド出力ディレクトリは作業完了後に必ず削除し、リポジトリ内に残さないこと）

