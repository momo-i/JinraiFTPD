# 12. 脆弱性対応・バックポート・Dependabot 衛生運用規約

| 項目 | 内容 |
| :--- | :--- |
| **対象システム** | JinraiFTPD（全配布コンポーネント・依存パッケージ・ドキュメント） |
| **サポートポリシー正本** | [`SECURITY.md`](../../../../SECURITY.md) |
| **ライセンス規約** | [`08_oss_license_compliance.md`](08_oss_license_compliance.md) |
| **改行・コメント規約** | [`07_coding_standards.md`](07_coding_standards.md) |

---

## 1. 影響範囲と対象系列の判定ルール

1. **導入バージョンの特定**
   - 脆弱性対象コードまたは依存関係がどのコミット・バージョンから導入されたかを `git log -S`・`git blame`・ロックファイル（`Cargo.lock` / `*.csproj` / `docs/requirements.txt` 等）の履歴から正確に特定する。
2. **サポート対象系列（`release/X.Y`）との照合**
   - [`SECURITY.md`](../../../../SECURITY.md) のサポート対象表（`:white_check_mark:`）と照合し、現在サポート中の**マイナー保守ブランチ（`release/X.Y`）単位**で対応対象を決定する。
   - サポート終了系列（`:x:`）には原則として修正バックポートを行わない（利用者へサポート対象系列へのアップグレードを案内する）。
3. **SemVer 原則（旧パッチタグへの遡及修正禁止）**
   - 同一マイナー系列内の旧パッチタグ（例：`1.4.3` 公開後の `1.4.1` や `1.4.2`）へ遡って修正やタグ付け直しは**絶対に行わない**。
   - 修正は必ず対象マイナー系列の**最新パッチバージョン**（例：`1.4.4`）として提供し、利用者は最新パッチへ更新して解消する。

---

## 2. 複数系列並行サポート時のバックポート手順

複数のマイナー系列（例：`release/1.3` と `release/1.4`）が同時にサポート対象である場合は、以下の順序で安全にバックポートを実施する。

1. **`master`（または開発ブランチ）での先行修正**
   - 修正コード・再現／回帰テストを作成し、全検証ゲートを通過させてコミットする。
2. **対象保守ブランチへの `cherry-pick`**
   - 各サポート対象 `release/X.Y` ブランチへ切り替え、`git cherry-pick -x <commit>` を用いて元コミット ID を記録しながら移植する。
   - 競合が発生した場合は、当該系列の互換性・API 契約を崩さない最小差分で解消し、必ず再現テストで動作確認する。
3. **バージョン・変更履歴の更新と全検証**
   - 各 `release/X.Y` ブランチ上で `VERSION`・`rust/jinraiftpd-engine/Cargo.toml`・`Cargo.lock`・`CHANGELOG.md` を次パッチバージョンへ更新する。
   - コミットおよびタグ発行前に、以下すべての検証が違反ゼロ・警告ゼロ・全合格であることを確認する：
     - `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/terminology-check.ps1 -Mode check`
     - `dotnet build JinraiFTPD.slnx -c Release -p:EnableSingleFileAnalyzer=true -warnaserror`
     - `dotnet test JinraiFTPD.slnx -c Release --no-build --blame-hang-timeout 60s -- xUnit.ParallelizeTestCollections=false`
     - `cargo fmt --manifest-path rust/jinraiftpd-engine/Cargo.toml --check`
     - `cargo clippy --manifest-path rust/jinraiftpd-engine/Cargo.toml --all-targets -- -D warnings`
     - `cargo test --manifest-path rust/jinraiftpd-engine/Cargo.toml`
     - `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/oss-license-check.ps1 -Mode check`
4. **パッチタグ発行と公開**
   - 検証通過後に注釈付きパッチタグ（`vX.Y.Z`）を発行・プッシュし、GitHub Actions（`release.yml`）へ成果物ビルドおよび公開を委ねる。

---

## 3. Dependabot PR マージ後の衛生チェック

GitHub 上で Dependabot 等の自動更新 PR をマージした直後は、次の作業着手前に必ず以下を実施する。

1. **ローカル `master` の fast-forward 同期**
   - `git status` がクリーンであることを確認し、`git checkout master` → `git pull --ff-only origin master` を実行する。
2. **改行コード・BOM の検査と正規化**
   - Bot が編集したファイル（`docs/requirements.txt`・`*.csproj`・`Cargo.toml`・`Cargo.lock`・`*.yml` 等）について、`CRLF`（`.sh` / `.service` は `LF`）・UTF-8 BOM なしが維持されているか確認する。
   - Git インデックス側に `i/crlf` が混入して不要な差分が出る場合は、作業ツリーを CRLF へ整えたうえで `git add --renormalize <file>` で `.gitattributes` 準拠の状態へ戻す。
3. **ライセンス通知・依存チェック**
   - 新規依存追加や主要ライセンス変更がないことを確認し、固定バージョン記載がある場合は `THIRD-PARTY-NOTICES.md` / `packaging/THIRD-PARTY-DOCS-NOTICES.txt` を整合させる。
   - `dotnet restore JinraiFTPD.slnx` 後に `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/oss-license-check.ps1 -Mode check` を実行して `PASSED` を確認する。

---

## 4. `SECURITY.md` サポート対象バージョン表の表記ルール

- `SECURITY.md`（日本語・英語の両セクション）のサポート対象バージョン表は、マイナーリリース時に表が肥大化しないよう **常に 3 行構成** を維持すること：
  1. 最新安定版マイナー系列（例：`1.9.x`）— `✅ サポート対象`
  2. 直前の保守対象マイナー系列（例：`1.8.x`）— `✅ 保守対象 (セキュリティ修正のみバックポート)`
  3. それ以前の全サポート終了系列（例：`< 1.8.0`）— `❌ サポート終了 (1.9.x への移行を推奨)`
- 新しいマイナーバージョンをリリースする際は、1 つ古い保守対象を 3 行目の `< X.Y.0` へ統合し、過去のサポート終了系列を個別行で残さないこと。（例：`1.10.0` リリース時は `1.10.x` / `1.9.x` / `< 1.9.0` の 3 行構成へ繰り上げる。）

