# 11. UI 用語集・表記統一・ライティング規約

| 項目 | 内容 |
| :--- | :--- |
| **対象システム** | JinraiFTPD（Web UI / Desktop UI / バックエンド表示用メッセージ） |
| **用語集正本 (SSOT)** | [`docs/terminology/glossary.json`](../../../../docs/terminology/glossary.json) |
| **生成ドキュメント** | [`docs/glossary.md`](../../../../docs/glossary.md)（自動生成） |
| **検査・修正ツール** | [`scripts/terminology-check.ps1`](../../../../scripts/terminology-check.ps1) / [`scripts/extract-ui-texts.ps1`](../../../../scripts/extract-ui-texts.ps1) |

---

## 1. 基本方針（Single Source of Truth）

- UI 表示文字列（見出し、メニュー、タブ、ラベル、プレースホルダー、ツールチップ、ボタン、確認ダイアログ、通知・エラーメッセージ、拡張モジュールメタデータ）の表記・句読点・文体は、必ず **`docs/terminology/glossary.json`** を唯一の正本として統一する。
- API の JSON プロパティ名、enum 値、設定キー、モジュール ID などの**プロトコル互換識別子は変更しない**。対象はユーザーが画面上で目にする表示文字列のみとする。
- 用語を追加・変更する場合は、先に `docs/terminology/glossary.json` を更新し、`scripts/terminology-check.ps1 -Mode generate-docs` で `docs/glossary.md` を再生成する。

---

## 2. 禁止パターン・記号統一ルール

1. **閉じカッコ直後の句点・ピリオド禁止**
   - `).` / `）。` / `)。` / `）.` を禁止する。
   - **禁止例（機械的移動）**：`Webhook サーバーの応答を待つ最大秒数です(既定値: 5 秒。)`
   - **推奨例（自然な日本語へ書き直し）**：
     - 値・範囲・既定値：`Webhook サーバーの応答を待つ最大秒数です。1〜60 秒で指定でき、既定値は 5 秒です。`
     - 確認・動作補足：`設定変更を反映するため、新規接続を停止し、進行中の転送完了または最大待機時間経過後にサーバーを再起動します。よろしいですか？`
     - エラー・詳細コード：`サービス操作に失敗しました。終了コード: {proc.ExitCode}`
2. **半角へ統一する記号**
   - カッコ `()`、コロン `:`、アンパサンド ` & `（前後スペース）、省略記号 `...`、補足ラベル `(任意)` / `(必須)`。
   - `.html` / `.axaml` 内では `&amp;` としてエスケープする。
3. **全角を維持する記号**
   - 波ダッシュ `〜`（U+301C）、疑問文末尾の `？`（アイコン `?` を除く）、鍵カッコ `「」`。
4. **句読点の重複禁止**
   - `。。` / `、、` / `。、` / `、。` を禁止する。

---

## 3. 文体・末尾句点ルール

- **説明文・通知・エラー・空状態・確認ダイアログ**：原則「です・ます」調とし、末尾に `。`（疑問文は `？`）を必ず付ける。
- **見出し・ナビ・タブ・ラベル・チェックボックス・ボタン・プレースホルダー**：体言止めまたは動詞止めとし、末尾に `。` を付けない。
- **文体混在の禁止**：1 つのメッセージ内で体言止めと「です・ます」調を混在させない（例：`Step 1 完了。...してください。` → `Step 1 が完了しました。...してください。`）。

---

## 4. 主な統一表記（抜粋）

- `ユーザー`（NG: `ユーザ`）、`オーナーユーザー`（NG: `オーナーユーザ`）、`サーバー`（NG: `サーバ`）
- `既定`（NG: `デフォルト`、誤字 `規定` ※「規定回数」は例外として許可）
- `フィルター`（NG: `フィルタ`）、`プレースホルダー`（NG: `プレースホルダ`）、`再読み込み`（NG: `再読込`）
- `クォータ` / `ディスククォータ`（UI 表示上の `Quota` / `DISK QUOTA` を統一）
- `フォルダ`（NG: `フォルダー`、OS 物理参照等） vs `ディレクトリ`（VFS・設定・プロトコル上の階層）
- `リストア`（バックアップ復元の文脈での `復元` を統一）
- ダッシュボード詳細：`現在の仮想ディレクトリ`、`ダウンロード済み`、`アップロード済み`、`総送信量`、`総受信量`、`起動日時`、`転送状況`、`現在の転送速度`
- 画面見出し：`SCR-050` は `ヘルプ & バージョン情報`、サーバー設定 4 サブメニューは `4. ログファイル分離出力`

---

## 5. 運用コマンド・レビュー時の検証

UI 文言を追加・変更した際は、コミット前に必ず以下を実行して **違反 0 件（終了コード 0）** を確認すること。

```powershell
# 違反チェック（CI / コミット前ゲート）
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/terminology-check.ps1 -Mode check

# 機械的に安全な記号・表記ゆれの一括修正
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/terminology-check.ps1 -Mode fix

# glossary.json から docs/glossary.md を再生成
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/terminology-check.ps1 -Mode generate-docs

# 棚卸しレポートの最新化
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/extract-ui-texts.ps1
```

