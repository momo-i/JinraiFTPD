# 08. OSS ライセンス管理規約（第三者著作物・依存ライブラリ審査基準）

## 1. 基本方針 ＆ ライセンス 3 段階区分

JinraiFTPD は **MIT ライセンス** で公開される、C# (.NET 10) + Rust ハイブリッド型のバイナリ配布ソフトウェアです。すべての依存ライブラリ・外部アセット・参考コードについて、以下を絶対原則とします。

- **ライセンス条件が確認できない第三者コード・ライブラリは一切使用しない。**
- すべての外部 OSS 依存は、以下の **3 段階区分** に従って事前確認・記録・通知対応を行う。

| 区分 | 方針 | 対象ライセンス（SPDX 識別子等） |
| :--- | :--- | :--- |
| **標準許可** | 事前承認不要。<br>ただし著作権表示・`NOTICE`・ライセンス条文同梱等の通知義務は必ず遵守する。 | `MIT`, `MIT-0`, `Apache-2.0`, `Apache-2.0 WITH LLVM-exception`, `BSD-2-Clause`, `BSD-3-Clause`, `ISC`, `Zlib`, `0BSD`, `BSL-1.0`, `Unlicense`, `PostgreSQL`, `Unicode-3.0`, `Unicode-DFS-2016`, `CDLA-Permissive-2.0`, `MS-PL`, `CC0-1.0`<br>※ 上記のみから成る複合 `OR` / `AND` 式、および `OR` で上記を選択できるマルチライセンス（例: `MIT OR Apache-2.0 OR LGPL-2.1-or-later`）を含む。 |
| **事前承認制** | **導入前に必ずユーザーへ報告し、明示的な承認を得ること。** | `MPL-2.0`, `LGPL-*`（`OR` で Permissive 側を選択できないもの）, `EPL-*`, `CPL-*` 等の弱コピーレフト系<br>独自条文・非標準ライセンス、および `<license type="file">` / 旧 `<licenseUrl>` のみ / `license_file` のみで個別条文確認が必要なパッケージ |
| **原則禁止** | **導入不可。** 代替ライブラリまたは自前実装を採用する。 | `GPL-*`, `AGPL-*`, `SSPL-*` 等の強コピーレフト系<br>ライセンス不明・未記載、商用利用制限付き、再配布制限付き・非オープンソース条項付きコード |

> **注記（複合式・`Apache-2.0 / MIT` 表記の扱い）**
> `fnv` 等の古いクレートは SPDX 非準拠の `/` 区切り表記（例: `Apache-2.0 / MIT`）を持つ場合があります。CI 検証（`deny.toml` 等）で誤検知しないよう、個別確認のうえ明示的な許可例外として記録します。

---

## 2. OSS 利用時の記録

新規に依存ライブラリを追加する際、またはユーザーの承認を得て第三者コード・アセットを利用する際は、以下の 7 項目を確認・記録すること。

| 記録項目 | 内容 |
| :--- | :--- |
| **OSS 名称** | パッケージ ID / クレート名 / リソース名 |
| **バージョン** | 固定バージョン（またはコミットハッシュ） |
| **配布元 URL** | 公式リポジトリまたはレジストリ URL |
| **ライセンス名称** | SPDX 識別子または実条文のライセンス名 |
| **利用目的** | どの機能・レイヤーで使用するか |
| **変更の有無** | 無改変か、パッチ・改変を伴うか |
| **必要な対応** | 著作権表示の保持、`NOTICE` 同梱、ライセンス全文同梱、ソース公開義務の有無など |

- **依存ライブラリ（NuGet / Cargo）**: 自動生成台帳（`THIRD-PARTY-NOTICES.md` および SBOM）で一元管理する。
- **直接流用コード片・手動バンドルアセット**: 原則禁止だが、承認を得て導入した場合はリポジトリ内の記録または該当ファイル先頭へ出典・ライセンス・改変有無を手動で明記する。

---

## 3. ソースコード流用時のルール

1. **直接流用の原則禁止**: GitHub、技術記事、Q&A サイト、既存 OSS からのコード直接流用は原則禁止とする。やむを得ず流用・移植する必要がある場合は、事前に元リポジトリとライセンスを確認し、ユーザーへ報告・承認を得ること。
2. **権利表示の保持**: 承認を得て利用する第三者コード・ファイルについて、元の著作権表示（`Copyright`）・ライセンス表示・`NOTICE` ファイルを削除・改変しないこと。
3. **AI 実装時の出典・ライセンス明示**: AI エージェントによる実装時に既存 OSS のコードを流用・参考移植した可能性がある場合は、隠さず出典 URL とライセンス種別を明示し、流用有無を調査すること。

---

## 4. 禁止事項

- ライセンス不明・未確認のコード、ライブラリ、画像、フォント、アイコンの無断利用。
- 著作権表示・`NOTICE` 欠落、再配布条件違反などのライセンス条件違反。
- 既存コード・パッケージに含まれる著作権表示／ライセンス表示の削除・改変。
- `GPL` / `AGPL` / `SSPL` 等の強コピーレフト系ライセンスの無断取り込み。
- 外部 CDN（`unpkg` / `jsdelivr` / Google Fonts 等）への無断依存追加（Web 管理 UI は完全埋め込み・オフライン動作前提）。

---

## 5. 管理対象成果物（自動生成・CI ゲート）

以下の成果物と自動検証ゲートを運用する。

| 成果物 | ファイル名 / コマンド | 用途 |
| :--- | :--- | :--- |
| **第三者ライセンス通知** | `THIRD-PARTY-NOTICES.md`（`scripts/oss-license-check.ps1 -Mode generate` で生成） | 全配布パッケージ（Windows ZIP / インストーラー / Linux tar.gz / RPM / DEB）へ `LICENSE.txt` とともに同梱。 |
| **Rust 許可リスト検証** | `rust/jinraiftpd-engine/deny.toml`（`cargo deny --manifest-path rust/jinraiftpd-engine/Cargo.toml check licenses`） | CI（`quality-check`）で未許可ライセンス・コピーレフト・不明クレートの混入を自動ブロック。 |
| **統合ライセンス＆台帳検証** | `scripts/oss-license-check.ps1 -Mode check` | CI（`quality-check`）およびローカルで NuGet / Cargo 全依存の適合性と `THIRD-PARTY-NOTICES.md` の最新性を自動検証。 |
| **ソフトウェア部品表（SBOM）** | `JinraiFTPD-v<version>-sbom.cdx.json`（CycloneDX JSON） | `release.yml` で `anchore/sbom-action@v0` により自動生成し、`SHA256SUMS.txt` 検証および GitHub Releases へ添付。 |

---

## 6. 開発完了時の確認

すべての実装・依存更新・リリース作業の完了前に、以下を必ず確認すること。

- [ ] 新規追加・バージョン更新した NuGet / Cargo 依存ライブラリのライセンスが「標準許可」または「承認済み」に該当すること。
- [ ] 自前コード・`wwwroot/`・画像／アイコン等のアセットに、第三者著作物の無断混入がないこと。
- [ ] 未確認または判断に迷う OSS・ライセンスがある場合、**開発完了とせず必ずユーザーへ報告** すること。

---

## 7. 参考：初回実測ベースライン（2026-12-22 監査結果）

- **自前ソースコード／アセット**: 第三者コードの流用・外部 CDN 依存は未検出。
- **NuGet（`.NET 10`）**: 配布対象 **74 件**（`MIT`: 59 / `Apache-2.0`: 10 / `PostgreSQL`: 2 / `BSD-3-Clause`: 1 / `ISC`: 1 / `FILE:LICENSE`: 1［`Avalonia.Angle.Windows.Natives` = BSD-3-Clause］）、テスト専用 **19 件**（`MIT`: 10 / `Apache-2.0`: 8 / `licenseUrl`: 1［`xunit.abstractions` = Apache-2.0］）。
- **Rust（`Cargo.lock` 解決済み）**: 実行バイナリ／ビルド対象 **158 件**（通常依存 **126 件** + ビルド専用 **32 件** / dev 専用 **0 件**）。強コピーレフト必須依存なし。`r-efi`（ビルド専用）は `MIT OR Apache-2.0 OR LGPL-2.1-or-later` のマルチライセンスのため `MIT` / `Apache-2.0` 側を選択して利用可能。`fnv` は非 SPDX 表記 `Apache-2.0 / MIT` のため `deny.toml` で例外指定が必要。
- **Step 2 実装済み項目**: `rust/jinraiftpd-engine/Cargo.toml` の `license = "MIT"` 是正、`rust/jinraiftpd-engine/deny.toml` 新設、`scripts/oss-license-check.ps1` による自動検証と `THIRD-PARTY-NOTICES.md` 決定論的生成、全配布パッケージへの `LICENSE.txt` / `THIRD-PARTY-NOTICES.md` 同梱、および GitHub Actions（`release.yml`）へのライセンスゲート＆CycloneDX SBOM 生成・検証統合を完了。

