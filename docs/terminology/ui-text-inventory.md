# UI 文言棚卸し・表記ゆれ調査レポート（v1.4.3 Step 1）

- **生成日時**: 2026-12-26 09:30:22 +09:00
- **抽出スクリプト**: `scripts/extract-ui-texts.ps1`
- **目的**: Web UI / Desktop UI / バックエンドの全 UI 表示文言を網羅抽出し、表記ゆれ・句読点・文体・画面間差異を整理する（本ステップは調査のみ、既存コード変更なし）。

## 概要サマリー

| レイヤー | 抽出件数（延べ） | ユニーク文言数 |
| :--- | ---: | ---: |
| Web UI | 2180 | 1712 |
| Desktop UI | 2172 | 1751 |
| バックエンド | 958 | 862 |
| **合計** | **5310** | **3231** |

| 自動検出カテゴリ | 検出件数 |
| :--- | ---: |
| 1.1 閉じカッコ直後の句点（）。 / )。 / ). 等） | 0 |
| 1.2 全角・半角カッコ／記号の混在（1 文字列内） | 0 |
| 1.3 文体混在（です・ます調と体言止め） | 0 |
| 1.4 末尾句点 。 の有無不統一 | 0 |
| 1.5 誤字・記号／補足ラベル揺れ候補 | 4 |
| 2.1 表記ゆれ・同義語グループ（2 バリエーション以上） | 13 |

### 全体の記号使用傾向（日本語 UI 文言対象）

| 記号種別 | 半角 | 全角 | 備考 |
| :--- | ---: | ---: | :--- |
| カッコ () / （） | 1098 | 0 | 両方多用。Step 2 で方針統一を推奨 |
| コロン : / ： | 948 | 0 | URL・時刻・書式指定子を除外 |
| アンパサンド & / ＆ | 86 | 0 | 見出し・ナビで混在あり |
| 感嘆符 ! / ！ | 3 | 0 | - |
| 疑問符 ? / ？ | 12 | 35 | - |
| 波ダッシュ 〜 / ～ / ~ | 0 | 106 (U+301C) / 0 (U+FF5E) | 範囲表記 |
| 省略記号 ... / … | 81 | 0 | 比較 URL は除外 |
| (任意) / （任意） | 64 | 0 | フォーム補足ラベル |
| (必須) / （必須） | 15 | 0 | フォーム補足ラベル |

---

## セクション 1：自動検出された「小さな修正候補（句読点・記号・文体）」一覧

### 1.1 閉じカッコ直後の句点（`）。` / `)。` / `).` 等） (0)

検出なし。

### 1.2 全角・半角カッコ／記号の混在（1 文字列内） (0)

検出なし。

### 1.3 説明文・通知文での文体混在（です・ます調 vs 体言止め） (0)

検出なし。

### 1.4 末尾句点 `。` の有無不統一 (0)

検出なし。

### 1.5 誤字・記号／補足ラベル揺れ候補 (4)

| 現在の文言 | 出現箇所 | 違和感の種類 | 修正案 |
| :--- | :--- | :--- | :--- |
| ログイン失敗が規定回数に達したため、この IP アドレスは一時的にブロックされています。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:149` (バックエンド) | 用語確認（規定回数：正用可） | 「規定回数」は設定ルール上の回数として正用可。必要に応じて「しきい値」等との統一を検討。 |
| ログイン失敗が規定回数に達したため、この IP アドレスは一時的にブロックされています。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:309` (バックエンド) | 用語確認（規定回数：正用可） | 「規定回数」は設定ルール上の回数として正用可。必要に応じて「しきい値」等との統一を検討。 |
| ログイン失敗が規定回数に達したため、この IP アドレスは一時的にブロックされています。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:1042` (バックエンド) | 用語確認（規定回数：正用可） | 「規定回数」は設定ルール上の回数として正用可。必要に応じて「しきい値」等との統一を検討。 |
| ログイン失敗が規定回数に達したため、この IP アドレスは一時的にブロックされています。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:1116` (バックエンド) | 用語確認（規定回数：正用可） | 「規定回数」は設定ルール上の回数として正用可。必要に応じて「しきい値」等との統一を検討。 |

---

## セクション 2：表記ゆれ・同義語グループ一覧

### 2.1 用語・表記ゆれグループ比較表

| グループ | 検出区分 | 表記バリエーションと出現回数 | 代表出現箇所 |
| :--- | :--- | :--- | :--- |
| フォルダ / フォルダー / ディレクトリ | Curated | `フォルダ`: 58 / `ディレクトリ`: 62 | フォルダ: src/JinraiFTPD.Management.Api/wwwroot/index.html:215, ディレクトリ: src/JinraiFTPD.Management.Api/wwwroot/index.html:568 |
| 更新 / アップデート / 再読込 / 再読み込み / リロード / 最新化 | Curated | `更新`: 103 / `アップデート`: 22 / `再読み込み`: 52 | 更新: src/JinraiFTPD.Management.Api/wwwroot/index.html:332, アップデート: src/JinraiFTPD.Management.Api/wwwroot/index.html:2826, 再読み込み: src/JinraiFTPD.Management.Api/wwwroot/index.html:37 |
| 削除 / クリア / リセット / 解除 / 破棄 / 除去 | Curated | `削除`: 175 / `クリア`: 25 / `リセット`: 10 / `解除`: 60 / `破棄`: 6 | 削除: src/JinraiFTPD.Management.Api/wwwroot/index.html:222, クリア: src/JinraiFTPD.Management.Api/wwwroot/index.html:339, リセット: src/JinraiFTPD.Management.Api/wwwroot/index.html:652 |
| 有効 / 有効化 / ON | Curated | `有効`: 151 / `有効化`: 28 | 有効: src/JinraiFTPD.Management.Api/wwwroot/index.html:469, 有効化: src/JinraiFTPD.Management.Api/wwwroot/index.html:473 |
| 無効 / 無効化 / OFF | Curated | `無効`: 51 / `無効化`: 19 | 無効: src/JinraiFTPD.Management.Api/wwwroot/index.html:1346, 無効化: src/JinraiFTPD.Management.Api/wwwroot/index.html:1343 |
| 保存 / 適用 / 登録 / 追加 / 作成 | Curated | `保存`: 146 / `適用`: 42 / `登録`: 122 / `追加`: 60 / `作成`: 92 | 保存: src/JinraiFTPD.Management.Api/wwwroot/index.html:283, 適用: src/JinraiFTPD.Management.Api/wwwroot/index.html:1728, 登録: src/JinraiFTPD.Management.Api/wwwroot/index.html:134 |
| 確認 / チェック / 検証 / テスト / 疎通確認 / 接続テスト | Curated | `確認`: 174 / `チェック`: 18 / `検証`: 163 / `テスト`: 31 / `疎通確認`: 11 / `接続テスト`: 25 | 確認: src/JinraiFTPD.Management.Api/wwwroot/index.html:103, チェック: src/JinraiFTPD.Management.Api/wwwroot/index.html:574, 検証: src/JinraiFTPD.Management.Api/wwwroot/index.html:91 |
| キャンセル / 取消 / 取り消し / 中止 | Curated | `キャンセル`: 59 / `中止`: 21 | キャンセル: src/JinraiFTPD.Management.Api/wwwroot/index.html:476, 中止: src/JinraiFTPD.Management.Api/wwwroot/index.html:1844 |
| 既定 / デフォルト / 規定 | Curated | `既定`: 164 / `規定`: 4 | 既定: src/JinraiFTPD.Management.Api/wwwroot/index.html:256, 規定: src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:149 |
| 権限 / アクセス権 | Curated | `権限`: 45 / `アクセス権`: 8 | 権限: src/JinraiFTPD.Management.Api/wwwroot/index.html:520, アクセス権: src/JinraiFTPD.Management.Api/wwwroot/index.html:816 |
| リストア / 復元 | Curated | `リストア`: 37 / `復元`: 3 | リストア: src/JinraiFTPD.Management.Api/wwwroot/index.html:92, 復元: src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:258 |
| エラー / 失敗 | Curated | `エラー`: 89 / `失敗`: 340 | エラー: src/JinraiFTPD.Management.Api/wwwroot/index.html:342, 失敗: src/JinraiFTPD.Management.Api/wwwroot/index.html:1462 |
| 設定 / 構成 | Curated | `設定`: 309 / `構成`: 16 | 設定: src/JinraiFTPD.Management.Api/wwwroot/index.html:73, 構成: src/JinraiFTPD.Management.Api/wwwroot/index.html:1950 |

### 2.2 Web UI vs Desktop UI 画面・機能別 文言対比表

| 画面・機能 | 対象要素 | Web UI | Desktop UI | 差異・備考 |
| :--- | :--- | :--- | :--- | :--- |
| SCR-001 (共通ナビ・ヘッダー・認証) | サイドメニュー | (-) | 接続先サーバー選択 | 片方のみ |
| SCR-002 (共通ナビ・ヘッダー・認証) | サイドメニュー | 初回セットアップ | 初回セットアップ | 一致 |
| SCR-003 (共通ナビ・ヘッダー・認証) | サイドメニュー | 管理者ログイン | 管理者ログイン | 一致 |
| SCR-010 (ダッシュボード) | サイドメニュー | ダッシュボード | ダッシュボード | 一致 |
| SCR-020 (FTP ユーザー管理) | サイドメニュー | FTPユーザー管理 | FTPユーザー管理 | 一致 |
| SCR-030 (VFS ＆ マウント管理) | サイドメニュー | VFS & マウント管理 | VFS & マウント管理 | 一致 |
| SCR-032 (ストレージ管理) | サイドメニュー | ストレージ管理 | ストレージ管理 | 一致 |
| SCR-040 (サーバー設定) | サイドメニュー | サーバー設定 | サーバー設定 | 一致 |
| SCR-041 (TLS 証明書管理) | サイドメニュー | TLS証明書管理 | TLS証明書管理 | 一致 |
| SCR-042 (管理者＆資格情報) | サイドメニュー | 管理者 & 資格情報 | 管理者 & 資格情報 | 一致 |
| SCR-043 (監査ログ) | サイドメニュー | 監査ログ & 検証 | 監査ログ & 検証 | 一致 |
| SCR-044 (バックアップ＆リストア) | サイドメニュー | バックアップ & リストア | バックアップ & リストア | 一致 |
| SCR-045 (モジュール管理) | サイドメニュー | モジュール管理 | モジュール管理 | 一致 |
| SCR-050 (ヘルプ＆バージョン情報) | サイドメニュー | ヘルプ & バージョン情報 | ヘルプ & バージョン情報 | 一致 |
| SCR-002 (共通ナビ・ヘッダー・認証) | 画面見出し | 初回セットアップウィザード | (-) | 片方のみ |
| SCR-003 (共通ナビ・ヘッダー・認証) | 画面見出し | 管理者ログイン | (-) | 片方のみ |
| SCR-010 (ダッシュボード) | 画面見出し | ダッシュボード | (-) | 片方のみ |
| SCR-020 (FTP ユーザー管理) | 画面見出し | FTPユーザー管理 | (-) | 片方のみ |
| SCR-030 (VFS ＆ マウント管理) | 画面見出し | VFS & マウント管理 | (-) | 片方のみ |
| SCR-032 (ストレージ管理) | 画面見出し | ストレージ管理 | ストレージ管理 | 一致 |
| SCR-040 (サーバー設定) | 画面見出し | サーバー設定 | (-) | 片方のみ |
| SCR-041 (TLS 証明書管理) | 画面見出し | TLS証明書管理 | (-) | 片方のみ |
| SCR-042 (管理者＆資格情報) | 画面見出し | 管理者・認証資格情報・アクティブセッション管理 | (-) | 片方のみ |
| SCR-043 (監査ログ) | 画面見出し | 監査ログ & 検証 | 監査ログ & 検証 | 一致 |
| SCR-044 (バックアップ＆リストア) | 画面見出し | バックアップ & リストア | (-) | 片方のみ |
| SCR-045 (モジュール管理) | 画面見出し | モジュール管理 | モジュール管理 | 一致 |
| SCR-050 (ヘルプ＆バージョン情報) | 画面見出し | ヘルプ & バージョン情報 | ヘルプ & バージョン情報 | 一致 |
| サーバー設定 1 | セクション見出し | 1. 基本ネットワーク・ポート・TLS・IP チェック設定 (submenu: 1. 基本ネットワーク・TLS) | 1. 基本ネットワーク・ポート・TLS・IP チェック設定 | **Web サブメニューと差異** |
| サーバー設定 2 | セクション見出し | 2. 接続制限・タイムアウト・プロトコル挙動オプション (submenu: 2. 接続制限・プロトコル) | 2. 接続制限・タイムアウト・プロトコル挙動オプション | **Web サブメニューと差異** |
| サーバー設定 3 | セクション見出し | 3. 転送量クォータ制御 & マルチ IP 管理 (submenu: 3. クォータ & マルチ IP) | 3. 転送量クォータ制御 & マルチ IP 管理 | **Web サブメニューと差異** |
| サーバー設定 4 | セクション見出し | 4. ログファイル分離出力設定 (submenu: 4. ログファイル分離出力) | 4. ログファイル分離出力設定 | **Web サブメニューと差異** |
| サーバー設定 5 | セクション見出し | 5. 管理画面待受設定 (submenu: 5. 管理画面待受・許可リスト) | 5. 管理画面待受設定 | **Web サブメニューと差異** |
| サーバー設定 6 | セクション見出し | 6. アカウントロック & 管理画面多重ログイン設定 (submenu: 6. アカウントロック & 多重ログイン) | 6. アカウントロック & 管理画面多重ログイン設定 | **Web サブメニューと差異** |
| サーバー設定 7 | セクション見出し | 7. 表示タイムゾーン設定 (submenu: 7. 表示タイムゾーン) | 7. 表示タイムゾーン設定 | **Web サブメニューと差異** |
| サーバー設定 8 | セクション見出し | 8. イベント通知設定(Webhook / メール) (submenu: 8. イベント通知(Webhook / メール)) | 8. イベント通知設定(Webhook / メール) | **Web サブメニューと差異** |
| サーバー設定 9 | セクション見出し | 9. 自動 IP ブロック設定(ブルートフォース対策) (submenu: 9. 自動 IP ブロック) | 9. 自動 IP ブロック設定(ブルートフォース対策) | **Web サブメニューと差異** |
| サーバー設定 10 | セクション見出し | 10. ログローテーション設定 | 10. ログローテーション設定 | 一致 |

---

## セクション 3：画面／機能カテゴリ別 全 UI 文言カタログ

※ 同一カテゴリ・同一レイヤー・同一種別内で完全一致する文言は 1 行に集約し、出現箇所を最大 4 件（超過分は「他 N 件」）として表示しています。

### 共通ナビ・ヘッダー・認証 (465)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | テキスト | JinraiFTPD | `src/JinraiFTPD.Management.Api/wwwroot/index.html:6`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:59`, `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:942` |
| Web UI | 属性 | JinraiFTPD | `src/JinraiFTPD.Management.Api/wwwroot/index.html:19`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:57` |
| Web UI | テキスト | 管理者ログイン | `src/JinraiFTPD.Management.Api/wwwroot/index.html:21`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:30`, `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:149` |
| Web UI | テキスト | 未ログイン | `src/JinraiFTPD.Management.Api/wwwroot/index.html:24`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:32`, `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:35` |
| Web UI | ボタン | ログアウト | `src/JinraiFTPD.Management.Api/wwwroot/index.html:25`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:33` |
| Web UI | 属性 | メニューを開く | `src/JinraiFTPD.Management.Api/wwwroot/index.html:29` |
| Web UI | テキスト | 管理画面の TLS 証明書が切り替わりました。新しい証明書で再接続するため、ページを再読み込みしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:37` |
| Web UI | ボタン | 今すぐ再読み込み | `src/JinraiFTPD.Management.Api/wwwroot/index.html:39` |
| Web UI | ボタン | 閉じる | `src/JinraiFTPD.Management.Api/wwwroot/index.html:40` |
| Web UI | 見出し | サーバーとの接続が切断されました | `src/JinraiFTPD.Management.Api/wwwroot/index.html:45` |
| Web UI | テキスト | サーバーとの接続が切断されました。再接続を待機しています...(3秒ごとに自動再試行) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:46`, `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:272` |
| Web UI | ボタン | 今すぐ再試行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:48` |
| Web UI | テキスト | Management Console | `src/JinraiFTPD.Management.Api/wwwroot/index.html:60` |
| Web UI | 属性 | メニューを閉じる | `src/JinraiFTPD.Management.Api/wwwroot/index.html:63` |
| Web UI | ナビ | 初回セットアップ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:65` |
| Web UI | ナビ | 管理者ログイン | `src/JinraiFTPD.Management.Api/wwwroot/index.html:66` |
| Web UI | ナビ | ダッシュボード | `src/JinraiFTPD.Management.Api/wwwroot/index.html:67` |
| Web UI | ナビ | FTPユーザー管理 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:68` |
| Web UI | ナビ | VFS & マウント管理 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:69` |
| Web UI | ナビ | ストレージ管理 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:70` |
| Web UI | ナビ | サーバー設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:73` |
| Web UI | ツールチップ | サーバー設定のセクション一覧を展開 / 折りたたみ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:74` |
| Web UI | ナビ | 1. 基本ネットワーク・TLS | `src/JinraiFTPD.Management.Api/wwwroot/index.html:77` |
| Web UI | ナビ | 2. 接続制限・プロトコル | `src/JinraiFTPD.Management.Api/wwwroot/index.html:78` |
| Web UI | ナビ | 3. クォータ & マルチ IP | `src/JinraiFTPD.Management.Api/wwwroot/index.html:79` |
| Web UI | ナビ | 4. ログファイル分離出力 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:80` |
| Web UI | ナビ | 5. 管理画面待受・許可リスト | `src/JinraiFTPD.Management.Api/wwwroot/index.html:81` |
| Web UI | ナビ | 6. アカウントロック & 多重ログイン | `src/JinraiFTPD.Management.Api/wwwroot/index.html:82` |
| Web UI | ナビ | 7. 表示タイムゾーン | `src/JinraiFTPD.Management.Api/wwwroot/index.html:83` |
| Web UI | ナビ | 8. イベント通知(Webhook / メール) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:84` |
| Web UI | ナビ | 9. 自動 IP ブロック | `src/JinraiFTPD.Management.Api/wwwroot/index.html:85` |
| Web UI | ナビ | 10. ログローテーション設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:86` |
| Web UI | ナビ | TLS証明書管理 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:89` |
| Web UI | ナビ | 管理者 & 資格情報 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:90` |
| Web UI | ナビ | 監査ログ & 検証 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:91` |
| Web UI | ナビ | バックアップ & リストア | `src/JinraiFTPD.Management.Api/wwwroot/index.html:92` |
| Web UI | ナビ | モジュール管理 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:93` |
| Web UI | テキスト | NEW | `src/JinraiFTPD.Management.Api/wwwroot/index.html:94` |
| Web UI | テキスト | ヘルプ & バージョン情報 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:94`, `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:160` |
| Web UI | 属性 | 新しいバージョンがあります | `src/JinraiFTPD.Management.Api/wwwroot/index.html:94` |
| Web UI | ボタン | 詳細を確認 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:103` |
| Web UI | 属性 | スヌーズ日数 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:104` |
| Web UI | ラベル | 1日後 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:105` |
| Web UI | ラベル | 3日後 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:106` |
| Web UI | ラベル | 7日後 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:107` |
| Web UI | ボタン | 後で通知 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:109` |
| Web UI | ボタン | このバージョンをスキップ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:110` |
| Web UI | 見出し | 初回セットアップウィザード | `src/JinraiFTPD.Management.Api/wwwroot/index.html:114` |
| Web UI | テキスト | Step 1/6: 管理者 & MFA | `src/JinraiFTPD.Management.Api/wwwroot/index.html:116` |
| Web UI | テキスト | Step 2/6: FTPグループ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:117` |
| Web UI | テキスト | Step 3/6: FTP管理ユーザー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:118` |
| Web UI | テキスト | Step 4/6: 仮想ルート / | `src/JinraiFTPD.Management.Api/wwwroot/index.html:119` |
| Web UI | テキスト | Step 5/6: FTPS証明書 (任意) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:120` |
| Web UI | テキスト | Step 6/6: ネットワーク設定 (任意) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:121` |
| Web UI | テキスト | Step 1/6 (必須): Web/Desktop 管理者アカウント作成 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:127` |
| Web UI | プレースホルダー | bootstrap.token の値 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:128` |
| Web UI | プレースホルダー | SuperAdmin ユーザー名 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:129` |
| Web UI | プレースホルダー | パスワード (12文字以上・3種) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:130` |
| Web UI | ボタン | 初期管理者を作成して MFA 設定へ進む | `src/JinraiFTPD.Management.Api/wwwroot/index.html:131` |
| Web UI | テキスト | Step 1/6: Authenticator 登録 & 6桁コード疎通確認 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:134` |
| Web UI | テキスト | 認証アプリで QR コードを読み取るか、シークレットキーを手動登録してください。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:135` |
| Web UI | 属性 | TOTP QR Code | `src/JinraiFTPD.Management.Api/wwwroot/index.html:137` |
| Web UI | ボタン | コピー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:142` |
| Web UI | ボタン | バックアップコードをすべてコピー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:151` |
| Web UI | プレースホルダー | 6 桁の TOTP コード | `src/JinraiFTPD.Management.Api/wwwroot/index.html:157` |
| Web UI | ボタン | MFA を確認 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:158` |
| Web UI | テキスト | 検証をスキップしてログイン画面へ移動 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:159` |
| Web UI | テキスト | ※ パスキーは本番の接続先ドメイン確定後に、管理画面の「管理者 & 資格情報」から登録できます。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:160`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:166` |
| Web UI | ボタン | 次へ(Step 2: FTP 初期グループ作成) > | `src/JinraiFTPD.Management.Api/wwwroot/index.html:168` |
| Web UI | テキスト | Step 2/6 (必須): FTP 初期グループ作成(管理グループ & 一般グループ) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:176` |
| Web UI | テキスト | FTP管理グループ名: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:177` |
| Web UI | テキスト | FTP一般グループ名: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:178` |
| Web UI | ボタン | < 戻る | `src/JinraiFTPD.Management.Api/wwwroot/index.html:180`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:203`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:248`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:266` 他 1 件 |
| Web UI | ボタン | 次へ > | `src/JinraiFTPD.Management.Api/wwwroot/index.html:181`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:204`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:249`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:268` |
| Web UI | テキスト | Step 3/6 (必須): FTP 管理ユーザー作成(FTPS 接続用) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:187` |
| Web UI | テキスト | FTPユーザー名: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:188` |
| Web UI | テキスト | パスワード: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:189` |
| Web UI | プレースホルダー | 8文字以上 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:189` |
| Web UI | ボタン | 自動 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:190` |
| Web UI | ラベル | Root | `src/JinraiFTPD.Management.Api/wwwroot/index.html:193` |
| Web UI | ラベル | Super | `src/JinraiFTPD.Management.Api/wwwroot/index.html:194` |
| Web UI | ラベル | Normal | `src/JinraiFTPD.Management.Api/wwwroot/index.html:195` |
| Web UI | ラベル | Guest | `src/JinraiFTPD.Management.Api/wwwroot/index.html:196` |
| Web UI | テキスト | Step 4/6 (必須): 仮想FTPルート(/)& 物理パス設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:210` |
| Web UI | テキスト | 仮想パス: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:211` |
| Web UI | ラベル | 物理パス(; 区切りで複数指定可): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:212` |
| Web UI | 属性 | サーバー上のフォルダを参照して追加 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:215` |
| Web UI | ツールチップ | サーバー上のフォルダを参照して追加 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:215` |
| Web UI | テキスト | 物理フォルダが存在しない場合は自動作成する | `src/JinraiFTPD.Management.Api/wwwroot/index.html:218` |
| Web UI | テキスト | オーナーユーザー: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:219` |
| Web UI | テキスト | オーナーグループ: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:220` |
| Web UI | ラベル | 削除 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:222` |
| Web UI | ラベル | リスト | `src/JinraiFTPD.Management.Api/wwwroot/index.html:222` |
| Web UI | ラベル | 書き込み | `src/JinraiFTPD.Management.Api/wwwroot/index.html:222` |
| Web UI | ラベル | 区分 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:222` |
| Web UI | ラベル | 読み取り | `src/JinraiFTPD.Management.Api/wwwroot/index.html:222` |
| Web UI | テキスト | オーナー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:225` |
| Web UI | テキスト | 同じグループ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:232` |
| Web UI | テキスト | 他のグループ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:239` |
| Web UI | テキスト | Step 5/6 (任意): FTPS サーバー証明書設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:255` |
| Web UI | テキスト | 自動生成された自己署名 TLS 証明書を使用する(既定) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:256` |
| Web UI | テキスト | 独自の TLS 証明書(PFX または PEM 証明書+秘密鍵)をインポートする | `src/JinraiFTPD.Management.Api/wwwroot/index.html:257` |
| Web UI | プレースホルダー | 証明書表示名 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:259` |
| Web UI | テキスト | PFX Base64 (任意・PEMと排他): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:260` |
| Web UI | プレースホルダー | PFX ファイルの Base64(または下欄に PEM を貼付) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:260` |
| Web UI | プレースホルダー | PFX パスワード(任意) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:261` |
| Web UI | テキスト | PEM 証明書: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:262` |
| Web UI | プレースホルダー | -----BEGIN CERTIFICATE----- | `src/JinraiFTPD.Management.Api/wwwroot/index.html:262` |
| Web UI | テキスト | PEM 秘密鍵: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:263` |
| Web UI | プレースホルダー | -----BEGIN PRIVATE KEY----- | `src/JinraiFTPD.Management.Api/wwwroot/index.html:263` |
| Web UI | ボタン | スキップして次へ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:267` |
| Web UI | テキスト | Step 6/6 (任意): ネットワーク・セキュリティ基本設定 & 完了 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:274` |
| Web UI | プレースホルダー | 例: 203.0.113.10 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:277` |
| Web UI | ボタン | スキップしてダッシュボードへ完了 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:282` |
| Web UI | ボタン | 設定を保存してダッシュボードへ完了 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:283` |
| Web UI | 見出し | 管理者ログイン | `src/JinraiFTPD.Management.Api/wwwroot/index.html:291` |
| Web UI | ボタン | パスキーでログイン | `src/JinraiFTPD.Management.Api/wwwroot/index.html:294`, `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:694` |
| Web UI | テキスト | または ID・パスワードでログイン | `src/JinraiFTPD.Management.Api/wwwroot/index.html:297` |
| Web UI | プレースホルダー | Username | `src/JinraiFTPD.Management.Api/wwwroot/index.html:302` |
| Web UI | プレースホルダー | Password | `src/JinraiFTPD.Management.Api/wwwroot/index.html:303` |
| Web UI | ボタン | ログイン | `src/JinraiFTPD.Management.Api/wwwroot/index.html:304` |
| Web UI | テキスト | 二要素認証(MFA):パスキー(Windows Hello / セキュリティキー) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:308` |
| Web UI | ボタン | パスキーで認証(Windows Hello / セキュリティキー) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:309` |
| Web UI | テキスト | TOTP アプリの 6 桁コードで認証する | `src/JinraiFTPD.Management.Api/wwwroot/index.html:310` |
| Web UI | プレースホルダー | 6桁 TOTP または リカバリーコード | `src/JinraiFTPD.Management.Api/wwwroot/index.html:317` |
| Web UI | ボタン | MFA 検証 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:318` |
| Web UI | テキスト | パスキーで認証する | `src/JinraiFTPD.Management.Api/wwwroot/index.html:319` |
| Web UI | テキスト | セッションが終了しました。タイムアウト、強制ログアウト、またはサーバー再起動が発生した可能性があります。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:94`, `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:370` |
| Web UI | テキスト | 初回セットアップウィザード | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:148` |
| Web UI | テキスト | ダッシュボード | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:150` |
| Web UI | テキスト | FTPユーザー管理 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:151` |
| Web UI | テキスト | VFS & マウント管理 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:152` |
| Web UI | テキスト | ストレージ管理 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:153` |
| Web UI | テキスト | サーバー設定 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:154` |
| Web UI | テキスト | TLS証明書管理 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:155` |
| Web UI | テキスト | 管理者 & 資格情報 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:156` |
| Web UI | テキスト | 監査ログ & 検証 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:157` |
| Web UI | テキスト | バックアップ & リストア | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:158` |
| Web UI | テキスト | モジュール管理 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:159` |
| Web UI | テキスト | status-screen | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:195` |
| Web UI | テキスト | bs-err | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:222`, `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:244`, `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:269`, `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:277` 他 8 件 |
| Web UI | メッセージ | bs-err | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:247`, `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:279`, `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:283`, `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:314` 他 5 件 |
| Web UI | テキスト | bs-secret-text | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:249` |
| Web UI | テキスト | bs-otpauth-text | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:250` |
| Web UI | テキスト | bs-copy-msg | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:252`, `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:88` |
| Web UI | テキスト | 6 桁の TOTP コードを入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:277` |
| Web UI | テキスト | FTP管理グループ名とFTP一般グループ名を入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:310` |
| Web UI | テキスト | FTPユーザー名と8文字以上のパスワードを入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:350` |
| Web UI | テキスト | 物理パスを入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:396` |
| Web UI | メッセージ | 初期セットアップ完了サマリー :接続先ポート ${esc(ftpPort)} / FTP管理ユーザー ${esc(setupFtpUsername)} / 仮想ルート / 物理パス ${esc(setupRootPhysPath)} | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:504` |
| Web UI | テキスト | パスキーは https://localhost:8443/ またはドメイン名でアクセス時に利用できます。ID・パスワードでログインしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:625` |
| Web UI | ボタン | 認証中... | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:632` |
| Web UI | メッセージ | パスキー認証オプションの取得に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:638` |
| Web UI | テキスト | パスキー認証がキャンセルされました。再度お試しいただくか、ID・パスワードでログインしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:654` |
| Web UI | メッセージ | パスキー認証に失敗しました。再度お試しいただくか、ID・パスワードでログインしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:681` |
| Web UI | テキスト | パスキー認証がキャンセルされたか、タイムアウトしました。再度お試しいただくか、ID・パスワードでログインしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:685` |
| Web UI | テキスト | 現在の接続先ではパスキーを利用できません。ドメイン名または localhost で接続するか、ID・パスワードでログインしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:687` |
| Web UI | テキスト | パスキー認証に失敗しました。再度お試しいただくか、ID・パスワードでログインしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:689` |
| Web UI | メッセージ | ログインに失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:709` |
| Web UI | テキスト | パスキーは https://localhost:8443/ またはドメイン名でアクセス時に利用できます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:739` |
| Web UI | テキスト | 先にユーザー名・パスワードでログインしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:744` |
| Web UI | テキスト | パスキー認証オプションの取得に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:750` |
| Web UI | テキスト | パスキー認証がキャンセルされました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:765` |
| Web UI | テキスト | パスキー認証に失敗しました。TOTP での認証もお試しください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:792` |
| Web UI | テキスト | パスキー認証がキャンセルされたか失敗しました: | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:796` |
| Web UI | メッセージ | MFA 検証に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:809` |
| Web UI | ラベル | メニューを閉じる | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:964` |
| Web UI | ラベル | aria-label | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:964`, `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:985` |
| Web UI | ラベル | メニューを開く | `src/JinraiFTPD.Management.Api/wwwroot/js/auth.js:985` |
| Web UI | テキスト | Host: Disconnected / Engine: Disconnected | `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:102` |
| Web UI | テキスト | Host: Running / Engine: Disconnected | `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:105` |
| Web UI | テキスト | Host: Running / Engine: Connected | `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:108` |
| Web UI | テキスト | サーバーへ再接続しました。再度ログインしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:201` |
| Web UI | テキスト | サーバーへ再接続しました。ログインしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:212` |
| Web UI | テキスト | サーバーへの再接続を確認しています... | `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:269` |
| Web UI | テキスト | ACME 検証処理がタイムアウトしました。サーバーは稼働中です。DNS の反映状態を確認して再試行してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:322` |
| Web UI | テキスト | API リクエストがタイムアウトしました。しばらく待ってから再試行してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:323` |
| Web UI | メッセージ | 管理画面の TLS 証明書が切り替わりました。新しい証明書で再接続するため、ページを再読み込みしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:338` |
| Web UI | メッセージ | サーバーとの接続が切断されました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:350` |
| Web UI | ツールチップ | string | `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:393` |
| Web UI | テキスト | auto | `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:505` |
| Web UI | テキスト | プレビュー: ${nowFormatted} (ブラウザ自動: ${resolved}) | `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:506` |
| Web UI | テキスト | プレビュー: ${nowFormatted} (${resolved}) | `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:507` |
| Web UI | テキスト | ・${esc(e)} | `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:663` |
| Web UI | テキスト | 無制限 | `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:694` |
| Web UI | テキスト | コマンドのコピーに失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:744` |
| Web UI | テキスト | コピーしました: ${cmd} | `src/JinraiFTPD.Management.Api/wwwroot/js/core.js:744` |
| Desktop UI | メッセージ | UIエラー: {e.Exception.Message} | `src/JinraiFTPD.Desktop/App.axaml.cs:46` |
| Desktop UI | メッセージ | 証明書 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.cs:79` |
| Desktop UI | メッセージ | ACME 検証処理がタイムアウトしました。サーバーは稼働中です。DNS の反映状態を確認して再試行してください。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.cs:197` |
| Desktop UI | メッセージ | 通信タイムアウト: {ex.Message} | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.cs:201` |
| Desktop UI | メッセージ | パスキー登録オプションの応答が空です。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.cs:790` |
| Desktop UI | メッセージ | パスキー認証オプションの応答が空です。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.cs:834` |
| Desktop UI | メッセージ | IP '{ipAddress}' をブロックしました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.SecurityAndLogs.cs:41` |
| Desktop UI | メッセージ | IP '{ipAddress}' のブロックを解除しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.SecurityAndLogs.cs:52` |
| Desktop UI | メッセージ | すべての IP ブロックを解除しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.SecurityAndLogs.cs:108` |
| Desktop UI | メッセージ | 現在の環境では Windows WebAuthn API を利用できません。 | `src/JinraiFTPD.Desktop/Services/WindowsWebAuthnService.cs:122`, `src/JinraiFTPD.Desktop/Services/WindowsWebAuthnService.cs:151` |
| Desktop UI | メッセージ | パスキー登録 | `src/JinraiFTPD.Desktop/Services/WindowsWebAuthnService.cs:317` |
| Desktop UI | メッセージ | パスキー登録呼び出しに失敗しました: {ex.Message} | `src/JinraiFTPD.Desktop/Services/WindowsWebAuthnService.cs:341` |
| Desktop UI | メッセージ | パスキー認証 | `src/JinraiFTPD.Desktop/Services/WindowsWebAuthnService.cs:418` |
| Desktop UI | メッセージ | パスキー認証呼び出しに失敗しました: {ex.Message} | `src/JinraiFTPD.Desktop/Services/WindowsWebAuthnService.cs:448` |
| Desktop UI | メッセージ | {actionName}がユーザーによりキャンセルされました。 | `src/JinraiFTPD.Desktop/Services/WindowsWebAuthnService.cs:564` |
| Desktop UI | メッセージ | {actionName}に失敗しました (0x{hresult:X8}): {ex.Message} | `src/JinraiFTPD.Desktop/Services/WindowsWebAuthnService.cs:569` |
| Desktop UI | メッセージ | {actionName}に失敗しました。エラーコードは HRESULT: 0x{hresult:X8} です。 | `src/JinraiFTPD.Desktop/Services/WindowsWebAuthnService.cs:570` |
| Desktop UI | メッセージ | サーバーと同じ PC 上で初回セットアップ(初期管理者作成)を行う際に、data/ フォルダ内のワンタイムトークン(Local Bootstrap Token)を使って接続するための機能です。初回セットアップ完了後の通常利用や、別の PC 上のサーバーへ接続する場合は使用しません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:45` |
| Desktop UI | メッセージ | 未ログイン | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:113`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:176`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:182`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:184` 他 4 件 |
| Desktop UI | メッセージ | ログアウトしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:130` |
| Desktop UI | メッセージ | 接続履歴から '{removedUrl}' を削除しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:229` |
| Desktop UI | メッセージ | 保留中の MFA チャレンジがありません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:452` |
| Desktop UI | メッセージ | パスキーは https://localhost:8443/ またはドメイン名で接続時に利用できます。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:459`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:580` |
| Desktop UI | メッセージ | 現在の環境では Windows ネイティブ パスキー API を利用できません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:466`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:587` |
| Desktop UI | メッセージ | パスキー認証オプションの取得に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:473` |
| Desktop UI | メッセージ | パスキー認証に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:481` |
| Desktop UI | メッセージ | パスキー MFA 認証が完了しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:498` |
| Desktop UI | メッセージ | パスキー認証のサーバー検証に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:502` |
| Desktop UI | メッセージ | 登録済みのパスキーはありません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:564` |
| Desktop UI | メッセージ | 登録済みパスキー: {items.Count} 件 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:565` |
| Desktop UI | メッセージ | Windows Hello / セキュリティキー | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:593` |
| Desktop UI | メッセージ | パスキー登録オプションを取得しています... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:596` |
| Desktop UI | メッセージ | パスキー登録オプションの取得に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:600` |
| Desktop UI | メッセージ | Windows Hello / セキュリティキーの承認をお待ちしています... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:605` |
| Desktop UI | メッセージ | パスキー登録に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:610` |
| Desktop UI | メッセージ | パスキーのサーバー保存に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:623` |
| Desktop UI | メッセージ | パスキー「{saved.DeviceName}」を登録しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:637` |
| Desktop UI | メッセージ | パスキーの削除に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:657` |
| Desktop UI | メッセージ | パスキー「{item.DeviceName}」を削除しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:664` |
| Desktop UI | メッセージ | Windows 10/11 以外の環境ではネイティブパスキーを利用できません。TOTP または Web 管理 UI をご利用ください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:677` |
| Desktop UI | メッセージ | パスキーは https://localhost:8443/ またはドメイン名で接続時に利用できます。IP アドレス直接接続では利用できません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Auth.cs:685` |
| Desktop UI | ラベル | 次へ(Step 2: FTP 初期グループ作成) > | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:127` |
| Desktop UI | メッセージ | 未初期化のため初回セットアップへ遷移しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:154` |
| Desktop UI | メッセージ | サーバー状態の取得に失敗しました。接続先を確認してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:181` |
| Desktop UI | メッセージ | サーバー未接続: {ex.Message} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:194` |
| Desktop UI | メッセージ | Step 1 が完了しました。認証アプリで QR コードを登録し、6桁コードで疎通確認してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:258` |
| Desktop UI | メッセージ | 初回セットアップに失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:262` |
| Desktop UI | メッセージ | TOTP 認証は完了済みです。Step 2/6 へ進みました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:305` |
| Desktop UI | メッセージ | 認証アプリに表示された 6 桁の TOTP コードを入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:311` |
| Desktop UI | メッセージ | ログイン検証に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:318` |
| Desktop UI | メッセージ | MFA トークンが取得できませんでした。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:326` |
| Desktop UI | メッセージ | 6 桁 TOTP コードの検証に失敗しました。コードを確認して再試行してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:333` |
| Desktop UI | メッセージ | TOTP 認証の設定が完了しました。Step 2/6(FTP 初期グループ作成)へ進みました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:350` |
| Desktop UI | メッセージ | Step {SetupStep}/6 に戻りました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:365` |
| Desktop UI | メッセージ | Step 2/6 へ進みました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:381` |
| Desktop UI | メッセージ | FTP管理グループ名とFTP一般グループ名を入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:398` |
| Desktop UI | メッセージ | FTP管理グループの作成に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:410` |
| Desktop UI | メッセージ | FTP一般グループの作成に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:418` |
| Desktop UI | メッセージ | Step 2 が完了しました。Step 3 で FTP 管理ユーザーを作成してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:428` |
| Desktop UI | メッセージ | FTPユーザー名と8文字以上のパスワードを入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:459` |
| Desktop UI | メッセージ | FTP 管理ユーザーの更新に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:485` |
| Desktop UI | メッセージ | FTP 管理ユーザーの作成に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:494` |
| Desktop UI | メッセージ | Step 3 が完了しました。Step 4 で仮想ルート / の物理パスを設定してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:506` |
| Desktop UI | メッセージ | 物理パスを入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:522` |
| Desktop UI | メッセージ | 仮想ルートマウントの更新に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:548` |
| Desktop UI | メッセージ | 仮想ルートマウントの登録に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:557` |
| Desktop UI | メッセージ | Step 4 が完了しました。Step 5 で FTPS 証明書を設定(またはスキップ)してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:569` |
| Desktop UI | メッセージ | Step 5 をスキップしました。Step 6: ネットワーク設定を確認してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:582` |
| Desktop UI | メッセージ | 証明書のインポートに失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:608` |
| Desktop UI | メッセージ | Step 5 が完了しました。Step 6 でネットワーク設定を確認してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:614` |
| Desktop UI | メッセージ | サーバー設定の保存に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:668` |
| Desktop UI | メッセージ | 初期セットアップ完了: 接続先ポート {SetupFtpPort} / FTP管理ユーザー {SetupFtpUsername} / 仮想ルート {SetupMountVirtualPath} 物理パス {SetupMountPhysicalPaths} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:673` |
| Desktop UI | メッセージ | TOTP シークレット(Base32)をクリップボードにコピーしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:695` |
| Desktop UI | メッセージ | バックアップコードをすべてクリップボードにコピーしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:714` |
| Desktop UI | メッセージ | 管理者ログイン画面へ進みました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.BootstrapWizard.cs:730` |
| Desktop UI | メッセージ | 管理画面の TLS 証明書が切り替わりました。新しい証明書で再接続してください。ステージングや自己署名証明書の場合は『自己署名 TLS 証明書を許可』設定を確認してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:217` |
| Desktop UI | ラベル | 接続先サーバー選択 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:257` |
| Desktop UI | ナビ | 接続先サーバー選択 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:265` |
| Desktop UI | ナビ | 初回セットアップ | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:266` |
| Desktop UI | ナビ | 管理者ログイン | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:267` |
| Desktop UI | ナビ | ダッシュボード | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:268` |
| Desktop UI | ナビ | FTPユーザー管理 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:269` |
| Desktop UI | ナビ | VFS & マウント管理 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:270` |
| Desktop UI | ナビ | ストレージ管理 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:271` |
| Desktop UI | ナビ | サーバー設定 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:272` |
| Desktop UI | ナビ | TLS証明書管理 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:273` |
| Desktop UI | ナビ | 管理者 & 資格情報 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:274` |
| Desktop UI | ナビ | 監査ログ & 検証 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:275` |
| Desktop UI | ナビ | バックアップ & リストア | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:276` |
| Desktop UI | ナビ | モジュール管理 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:277` |
| Desktop UI | ナビ | ヘルプ & バージョン情報 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:278` |
| Desktop UI | メッセージ | セッションが終了しました。タイムアウト、強制ログアウト、またはサーバー再起動が発生した可能性があります。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:497` |
| Desktop UI | メッセージ | 有効な接続先 HTTPS URL が設定されていません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:593` |
| Desktop UI | メッセージ | 新しい証明書での再接続に失敗しました。『自己署名 TLS 証明書を許可』設定を確認してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:613` |
| Desktop UI | メッセージ | 新しい管理画面証明書へ再接続しました。再度ログインしてください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:630` |
| Desktop UI | メッセージ | 新しい管理画面 TLS 証明書で再接続しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:635` |
| Desktop UI | メッセージ | サーバーとの接続が切断されました。再接続を待機しています... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:677` |
| Desktop UI | メッセージ | サーバーとの接続が切断されました。原因: {reason}。再接続を待機しています... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:678` |
| Desktop UI | メッセージ | 接続先サーバーを選択または変更してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:714` |
| Desktop UI | メッセージ | 応答なし | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:743` |
| Desktop UI | メッセージ | サーバーへ再接続しました。未初期化のため初回設定へ移動します。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:776` |
| Desktop UI | メッセージ | セッション再確認タイムアウト | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:788` |
| Desktop UI | メッセージ | サーバーへ再接続しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:799` |
| Desktop UI | メッセージ | サーバーへ再接続しました。再度ログインしてください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:804` |
| Desktop UI | メッセージ | サーバーへ再接続しました。ログインしてください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:819` |
| Desktop UI | メッセージ | サーバーから切断しました。接続先サーバーを選択してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:895` |
| Desktop UI | メッセージ | ・{e} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:1056` |
| Desktop UI | メッセージ | 現在時刻プレビュー: {DisplayTimeZoneHelper.FormatPreview(DateTimeOffset.UtcNow, tz)} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:1091` |
| Desktop UI | メッセージ | 管理 API エラー (HTTP {(int)ex.StatusCode!}): {ex.Message} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:1225` |
| Desktop UI | メッセージ | リクエストがタイムアウトまたはキャンセルされました。サーバーは稼働中ですので再試行してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:1229` |
| Desktop UI | メッセージ | 通信・処理エラー: {ex.Message} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs:1237` |
| Desktop UI | メッセージ | 正常 | `src/JinraiFTPD.Desktop/ViewModels/Models/MainWindowViewModelItems.cs:122` |
| Desktop UI | ラベル | 生成されたスクリプトを保存 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml.cs:81` |
| Desktop UI | ラベル | 暗号化バックアップ (.jfbak) を選択 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml.cs:96` |
| Desktop UI | ラベル | 暗号化バックアップの保存先を選択 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml.cs:114` |
| Desktop UI | ラベル | 保存先ファイルを選択 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml.cs:136` |
| Desktop UI | 見出し | JinraiFTPD | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:25`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:49` |
| Desktop UI | ボタン | ログアウト | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:31` |
| Desktop UI | ボタン | サーバー切断 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:32` |
| Desktop UI | テキスト | Management Console | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:50` |
| Desktop UI | ツールチップ | サーバー設定のセクション一覧を展開 / 折りたたみ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:72` |
| Desktop UI | ツールチップ | 新しいバージョンが利用可能です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:83` |
| Desktop UI | 見出し | NEW | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:84` |
| Desktop UI | 見出し | 管理画面の TLS 証明書が切り替わりました | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:129` |
| Desktop UI | ラベル | 自己署名 TLS 証明書を許可(ステージング・自己署名証明書用) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:131` |
| Desktop UI | ボタン | 再接続 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:133` |
| Desktop UI | ボタン | 接続先設定へ戻る | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:134`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:150` |
| Desktop UI | ボタン | 閉じる | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:135` |
| Desktop UI | 見出し | サーバーとの接続が切断されました | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:146` |
| Desktop UI | テキスト | サーバーとの接続が切断されました。再接続を待機しています...(3秒ごとに自動再試行) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:147` |
| Desktop UI | ボタン | 今すぐ再試行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:149` |
| Desktop UI | ボタン | 詳細を確認 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:182` |
| Desktop UI | ボタン | 後で通知 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:192` |
| Desktop UI | ボタン | このバージョンをスキップ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:193` |
| Desktop UI | テキスト | 接続先サーバー URL(手入力または過去履歴から選択): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:201` |
| Desktop UI | プレースホルダー | 接続先 URL (https://127.0.0.1:8443) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:204` |
| Desktop UI | プレースホルダー | 接続履歴から選択 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:207` |
| Desktop UI | ラベル | 履歴削除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:213` |
| Desktop UI | ツールチップ | 現在入力または選択されている URL を接続履歴から削除します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:216` |
| Desktop UI | ラベル | 自己署名 TLS 証明書を許可 (開発用) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:218` |
| Desktop UI | ボタン | 接続先設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:219` |
| Desktop UI | 見出し | 初回ローカル初期化用(詳細) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:226` |
| Desktop UI | プレースホルダー | Local Bootstrap Token | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:230` |
| Desktop UI | ボタン | ローカルOS自動接続 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:231` |
| Desktop UI | テキスト | JinraiFTPD 初回セットアップウィザード ({0}) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:263` |
| Desktop UI | テキスト | Step 1/6 (必須): Web/Desktop 管理者アカウント作成 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:269` |
| Desktop UI | プレースホルダー | bootstrap.token | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:270` |
| Desktop UI | プレースホルダー | SuperAdmin ユーザー名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:271` |
| Desktop UI | プレースホルダー | パスワード (12文字以上・3種) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:272` |
| Desktop UI | ボタン | 初期管理者を作成して MFA 設定へ進む | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:273` |
| Desktop UI | テキスト | Step 1/6: Authenticator 登録 & 6桁コード疎通確認 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:277` |
| Desktop UI | テキスト | 認証アプリで QR コードを読み取るか、シークレットキーを手動登録してください。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:278` |
| Desktop UI | テキスト | TOTP シークレット (Base32): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:282` |
| Desktop UI | ボタン | シークレットをコピー | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:285` |
| Desktop UI | テキスト | otpauth URI: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:287` |
| Desktop UI | テキスト | バックアップコード(リカバリーコード): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:289` |
| Desktop UI | ボタン | バックアップコードをすべてコピー | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:291` |
| Desktop UI | テキスト | 認証アプリに表示された 6 桁の TOTP コードを入力して登録を確認してください: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:294` |
| Desktop UI | プレースホルダー | 6 桁の TOTP コード | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:295` |
| Desktop UI | ボタン | MFA を確認 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:297` |
| Desktop UI | ボタン | 検証をスキップしてログイン画面へ移動 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:298` |
| Desktop UI | テキスト | ※ パスキーは本番の接続先ドメイン確定後に、管理画面の「管理者 & 資格情報」から登録できます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:300`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:306` |
| Desktop UI | テキスト | ✓ TOTP 認証の設定が完了しました。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:304` |
| Desktop UI | テキスト | Step 2/6 (必須): FTP 初期グループ作成(管理グループ & 一般グループ) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:315` |
| Desktop UI | プレースホルダー | FTP管理グループ名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:316` |
| Desktop UI | プレースホルダー | FTP一般グループ名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:317` |
| Desktop UI | ボタン | < 戻る | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:319`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:343`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:402`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:420` 他 1 件 |
| Desktop UI | ボタン | 次へ > | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:320`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:344`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:403`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:422` |
| Desktop UI | テキスト | Step 3/6 (必須): FTP 管理ユーザー作成(FTPS 接続用) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:326` |
| Desktop UI | プレースホルダー | FTP ユーザー名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:327` |
| Desktop UI | プレースホルダー | パスワード (8文字以上) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:329` |
| Desktop UI | ボタン | 自動 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:330` |
| Desktop UI | プレースホルダー | 所属グループ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:334` |
| Desktop UI | テキスト | Step 4/6 (必須): 仮想FTPルート(/)& 物理パス設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:350` |
| Desktop UI | プレースホルダー | 仮想パス (/) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:351` |
| Desktop UI | プレースホルダー | 物理パス(; 区切りで複数指定可 例: D:\ftproot) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:353` |
| Desktop UI | ツールチップ | サーバー上のフォルダを参照して追加 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:358` |
| Desktop UI | ラベル | 物理フォルダが存在しない場合は自動作成する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:362` |
| Desktop UI | プレースホルダー | オーナーユーザー | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:364` |
| Desktop UI | プレースホルダー | オーナーグループ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:371` |
| Desktop UI | テキスト | 区分 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:380` |
| Desktop UI | テキスト | 読み取り | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:381` |
| Desktop UI | テキスト | 書き込み | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:382` |
| Desktop UI | テキスト | 削除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:383` |
| Desktop UI | テキスト | リスト | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:384` |
| Desktop UI | テキスト | オーナー | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:385` |
| Desktop UI | テキスト | 同じグループ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:390` |
| Desktop UI | テキスト | 他のグループ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:395` |
| Desktop UI | テキスト | Step 5/6 (任意): FTPS サーバー証明書設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:409` |
| Desktop UI | ラベル | 自動生成された自己署名 TLS 証明書を使用する(既定) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:410` |
| Desktop UI | ラベル | 独自の TLS 証明書(PFX または PEM 証明書＋秘密鍵)をインポートする | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:411` |
| Desktop UI | プレースホルダー | 証明書表示名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:413` |
| Desktop UI | プレースホルダー | PFX Base64 (任意・PEMと排他) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:414` |
| Desktop UI | プレースホルダー | PFX パスワード (任意) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:415` |
| Desktop UI | プレースホルダー | PEM 証明書 (-----BEGIN CERTIFICATE-----) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:416` |
| Desktop UI | プレースホルダー | PEM 秘密鍵 (-----BEGIN PRIVATE KEY-----) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:417` |
| Desktop UI | ボタン | スキップして次へ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:421` |
| Desktop UI | テキスト | Step 6/6 (任意): ネットワーク・セキュリティ基本設定 & 完了 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:428` |
| Desktop UI | テキスト | Explicit FTPS Port: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:430` |
| Desktop UI | テキスト | PASV Min: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:432` |
| Desktop UI | テキスト | PASV Max: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:434` |
| Desktop UI | プレースホルダー | PASV 外部公開 IP アドレス(任意・空欄時は自動判定) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:437` |
| Desktop UI | テキスト | 最大同時接続数: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:439` |
| Desktop UI | テキスト | アイドルタイムアウト (秒): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:441` |
| Desktop UI | ボタン | スキップしてダッシュボードへ完了 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:446` |
| Desktop UI | ボタン | 設定を保存してダッシュボードへ完了 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:447` |
| Desktop UI | テキスト | 管理者ログイン | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:454` |
| Desktop UI | プレースホルダー | ユーザー名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:458` |
| Desktop UI | プレースホルダー | パスワード | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:459` |
| Desktop UI | ボタン | ログイン | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:460` |
| Desktop UI | テキスト | 二要素認証(MFA):パスキー(Windows Hello / セキュリティキー) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:464` |
| Desktop UI | ボタン | パスキーで認証(Windows Hello / セキュリティキー) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:467` |
| Desktop UI | ボタン | TOTP アプリの 6 桁コードで認証する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:468` |
| Desktop UI | テキスト | または TOTP アプリの 6 桁コード / リカバリーコードで認証: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:472` |
| Desktop UI | プレースホルダー | 6桁 TOTP / リカバリーコード | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:473` |
| Desktop UI | ボタン | MFA 検証(TOTP / リカバリー) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:474` |

### ダッシュボード (329)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | ダッシュボード | `src/JinraiFTPD.Management.Api/wwwroot/index.html:326` |
| Web UI | テキスト | リアルタイム更新 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:332`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:368` |
| Web UI | ラベル | 2秒 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:334`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:371` |
| Web UI | ラベル | 5秒 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:335`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:372` |
| Web UI | ラベル | 10秒 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:336`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:373` |
| Web UI | ボタン | 更新 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:338`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:375` |
| Web UI | ボタン | ログクリア | `src/JinraiFTPD.Management.Api/wwwroot/index.html:339` |
| Web UI | ラベル | INFO (操作・ログイン・警告・エラー) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:342` |
| Web UI | ラベル | NOTICE (ログイン・警告・エラー) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:343` |
| Web UI | ラベル | WARN (異常・エラーのみ) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:344` |
| Web UI | ラベル | ERROR (エラーのみ) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:345` |
| Web UI | テキスト | 自動最下部スクロール | `src/JinraiFTPD.Management.Api/wwwroot/index.html:348` |
| Web UI | テキスト | SYSTEM LOG(直近 200 件・INFO 以上・転送/VFS/ログイン/警告ライブ表示) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:353` |
| Web UI | テキスト | 送信(Out): 0.00 KB/s | `src/JinraiFTPD.Management.Api/wwwroot/index.html:362` |
| Web UI | テキスト | 受信(In): 0.00 KB/s | `src/JinraiFTPD.Management.Api/wwwroot/index.html:363` |
| Web UI | テキスト | 総送信: 0.00 KB | `src/JinraiFTPD.Management.Api/wwwroot/index.html:364` |
| Web UI | テキスト | 総受信: 0.00 KB | `src/JinraiFTPD.Management.Api/wwwroot/index.html:365` |
| Web UI | ラベル | 1秒 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:370` |
| Web UI | ラベル | 1分 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:378` |
| Web UI | ラベル | 5分 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:379` |
| Web UI | ラベル | 10分 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:380` |
| Web UI | テキスト | 送信(Out) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:390` |
| Web UI | テキスト | 受信(In) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:391` |
| Web UI | ボタン | セッション強制切断 (Kick) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:401` |
| Web UI | ボタン | セッション強制切断(Kick) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:405` |
| Web UI | テキスト | サーバー詳細ステータス | `src/JinraiFTPD.Management.Api/wwwroot/index.html:411` |
| Web UI | ラベル | 数(値) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:414` |
| Web UI | ラベル | 設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:414` |
| Web UI | テキスト | 現在 OS サービス未登録 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:425` |
| Web UI | ボタン | コマンドをコピー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:432` |
| Web UI | テキスト | 通常稼働 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:442`, `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:142` |
| Web UI | ボタン | 状態更新 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:443` |
| Web UI | テキスト | 接続中セッション数: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:454` |
| Web UI | テキスト | 進行中ファイル転送数: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:455` |
| Web UI | テキスト | 稼働状態: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:456` |
| Web UI | テキスト | メンテナンス開始: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:457` |
| Web UI | テキスト | メンテナンス理由(任意): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:464` |
| Web UI | プレースホルダー | 例: バージョンアップ作業 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:465` |
| Web UI | ボタン | メンテナンスモードを有効にする | `src/JinraiFTPD.Management.Api/wwwroot/index.html:469` |
| Web UI | ボタン | メンテナンスモードを解除する | `src/JinraiFTPD.Management.Api/wwwroot/index.html:470` |
| Web UI | テキスト | メンテナンスモードを有効にすると新規 FTP 接続・ログインが拒否されますが、進行中の転送は継続されます。有効化しますか？ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:473` |
| Web UI | ボタン | はい、有効にする | `src/JinraiFTPD.Management.Api/wwwroot/index.html:475` |
| Web UI | ボタン | キャンセル | `src/JinraiFTPD.Management.Api/wwwroot/index.html:476`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:496`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:503` |
| Web UI | テキスト | 最大待機時間(秒): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:484` |
| Web UI | ボタン | サーバーを安全に再起動 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:489` |
| Web UI | ボタン | サーバーを安全に停止(プロセス終了) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:490` |
| Web UI | テキスト | 設定変更を反映するため、新規接続を停止し、進行中の転送完了または最大待機時間経過後にサーバーを再起動します。よろしいですか？ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:493` |
| Web UI | ボタン | はい、再起動を実行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:495` |
| Web UI | テキスト | サーバープロセスを完全に終了します。停止後は管理 UI へのアクセスもできなくなり、手動での再起動が必要です。よろしいですか？ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:500` |
| Web UI | ボタン | はい、停止を実行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:502` |
| Web UI | テキスト | サーバーを再起動しています... | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3122`, `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:381` |
| Web UI | テキスト | 進行中の転送完了と再起動の完了を待機しています(自動復帰します) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3123`, `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:382` |
| Web UI | テキスト | 経過時間: 0 秒 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3124`, `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:383` |
| Web UI | ボタン | ページを再読み込み | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3125` |
| Web UI | テキスト | トラフィックデータを収集中です... | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:320` |
| Web UI | テキスト | ${esc(timeText)} 送信(Out): ${esc(formatTrafficRate(pt.outBytesPerSec))} 受信(In): ${esc(formatTrafficRate(pt.inBytesPerSec))} | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:392` |
| Web UI | ボタン | 強制切断 (Kick) | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:473` |
| Web UI | テキスト | ├ ${esc(c.username)} : ${esc(c.lastCommand \|\| 'IDLE')} IP: ${esc(c.clientIp \|\| '-')} 転送: ${esc(c.transferDisplay \|\| '0/0 bytes')} ${mobileKickBtn} | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:475` |
| Web UI | テキスト | Windows サービス稼働中 | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:491` |
| Web UI | テキスト | systemd 稼働中 | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:492` |
| Web UI | テキスト | コンソール起動中 | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:493` |
| Web UI | テキスト | 常駐運用を行う場合は、管理者権限の PowerShell またはコマンドプロンプトから以下のサービス登録コマンドを実行してください。セキュリティ保護のため、Web 管理画面からの直接登録は無効化されています。 | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:523` |
| Web UI | テキスト | 常駐運用を行う場合は、管理者権限のターミナルから以下のサービス登録コマンドを実行してください。セキュリティ保護のため、Web 管理画面からの直接登録は無効化されています。 | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:524` |
| Web UI | テキスト | サービス登録コマンドをコピーしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:540` |
| Web UI | テキスト | クリップボードへコピーできませんでした。コマンドを選択して手動でコピーしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:545` |
| Web UI | テキスト | セッション詳細情報: ${c.username} (${c.clientIp}) | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:564` |
| Web UI | テキスト | 接続元 IP | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:566` |
| Web UI | テキスト | ドメイン | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:567` |
| Web UI | テキスト | コメント | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:568` |
| Web UI | テキスト | 現在の仮想ディレクトリ | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:569` |
| Web UI | テキスト | 最後のダウンロードスピード | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:570` |
| Web UI | テキスト | 最後のアップロードスピード | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:571` |
| Web UI | テキスト | トータルダウンロード | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:572` |
| Web UI | テキスト | トータルアップロード | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:573` |
| Web UI | テキスト | 転送状況 | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:574` |
| Web UI | テキスト | クライアントタイプ | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:575` |
| Web UI | テキスト | 現在の転送速度 | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:576` |
| Web UI | テキスト | 転送残り時間 | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:577` |
| Web UI | テキスト | 接続時間 | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:578` |
| Web UI | テキスト | 無活動時間 | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:579` |
| Web UI | テキスト | レート | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:580` |
| Web UI | テキスト | ダウンロード済み | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:581` |
| Web UI | テキスト | アップロード済み | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:582` |
| Web UI | テキスト | レベル | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:583` |
| Web UI | テキスト | グループ | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:584` |
| Web UI | テキスト | 登録済み(${dashSystemStatus.serviceName \|\| 'JinraiFTPD'}) | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:593` |
| Web UI | テキスト | 未登録 | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:594` |
| Web UI | テキスト | サーバー詳細ステータス: [${s.serverName}] FTP | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:596` |
| Web UI | テキスト | 動作モード | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:598` |
| Web UI | テキスト | OS サービス登録 | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:599` |
| Web UI | テキスト | アドレス | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:600` |
| Web UI | テキスト | ポート | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:602` |
| Web UI | テキスト | 最大ユーザー | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:603` |
| Web UI | テキスト | タイムアウト | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:604` |
| Web UI | テキスト | 起動日時 | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:605` |
| Web UI | テキスト | サーバー状態 | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:606` |
| Web UI | テキスト | 総送信量 | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:607` |
| Web UI | テキスト | 総受信量 | `src/JinraiFTPD.Management.Api/wwwroot/js/dashboard.js:608` |
| Web UI | テキスト | サーバー再起動処理中: 進行中の FTP 転送完了後に再起動します(理由: ${reason}) | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:40` |
| Web UI | テキスト | サーバー再起動処理中: 進行中の FTP 転送完了後に構成を再読み込みして再起動します。 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:41` |
| Web UI | テキスト | サーバー停止処理中: 進行中の FTP 転送完了後に終了します(理由: ${reason}) | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:47` |
| Web UI | テキスト | サーバー停止処理中: 進行中の FTP 転送完了後にサーバーを終了します。 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:48` |
| Web UI | テキスト | メンテナンスモード稼働中: 新規 FTP 接続を停止しています(理由: ${reason}) | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:54` |
| Web UI | テキスト | メンテナンスモード稼働中: 新規 FTP 接続を停止しています。 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:55` |
| Web UI | テキスト | 再起動処理中 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:127` |
| Web UI | テキスト | 停止処理中 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:132` |
| Web UI | テキスト | メンテナンス中 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:137` |
| Web UI | テキスト | サーバー再起動処理中 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:153` |
| Web UI | テキスト | サーバー停止処理中 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:156` |
| Web UI | テキスト | 安全に停止可能 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:159` |
| Web UI | テキスト | 転送完了待ち | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:162` |
| Web UI | テキスト | 通常稼働中 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:165` |
| Web UI | テキスト | datetime-sec | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:170` |
| Web UI | テキスト | メンテナンスモードを有効にしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:241` |
| Web UI | テキスト | メンテナンスモードを解除しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:264` |
| Web UI | テキスト | 最大待機時間は 0〜600 秒の範囲で入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:281`, `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:294` |
| Web UI | テキスト | モジュール設定変更の反映 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:323` |
| Web UI | テキスト | 経過時間: ${sec} 秒 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:392` |
| Web UI | テキスト | 再起動確認タイムアウト | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:401` |
| Web UI | テキスト | 再起動の完了確認がタイムアウトしました。ページを再読み込みして稼働状況を確認してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:402` |
| Web UI | テキスト | サーバーの再起動が完了しました。再度ログインしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:420` |
| Web UI | メッセージ | サーバーの再起動が完了しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:436` |
| Web UI | テキスト | 安全なサーバー停止を開始しました。進行中の転送完了後、サーバーを終了します。 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:497` |
| Web UI | メッセージ | システム情報の取得に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:515` |
| Web UI | テキスト | JinraiFTPD | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:535` |
| Web UI | テキスト | sysinfo-product | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:535` |
| Web UI | テキスト | sysinfo-host-ver | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:536` |
| Web UI | テキスト | Unknown | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:537` |
| Web UI | テキスト | sysinfo-engine-ver | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:537` |
| Web UI | テキスト | sysinfo-dotnet | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:538` |
| Web UI | テキスト | sysinfo-os | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:539` |
| Web UI | テキスト | sysinfo-data-dir | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:540` |
| Web UI | テキスト | sysinfo-started-at | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:541` |
| Web UI | テキスト | 環境情報をクリップボードへコピーしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:579` |
| Web UI | テキスト | クリップボードへのコピーに失敗しました。ブラウザ権限をご確認ください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/maintenance.js:580` |
| Desktop UI | メッセージ | アップデート情報の取得に失敗しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Dashboard.cs:90` |
| Desktop UI | メッセージ | アップデート確認の実行に失敗しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Dashboard.cs:100` |
| Desktop UI | メッセージ | アップデート確認設定の保存に失敗しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Dashboard.cs:114` |
| Desktop UI | メッセージ | 通知抑制設定の更新に失敗しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Dashboard.cs:129` |
| Desktop UI | ラベル | 未対応のサービス操作 '{subcommand}' です。 | `src/JinraiFTPD.Desktop/Services/OsServiceElevatedRunner.cs:51` |
| Desktop UI | メッセージ | ホスト実行ファイル '{hostExe}' が見つかりません。同一ディレクトリに配置してから再試行してください。 | `src/JinraiFTPD.Desktop/Services/OsServiceElevatedRunner.cs:59` |
| Desktop UI | メッセージ | 現在の OS では Desktop からのサービス登録昇格はサポートされていません。 | `src/JinraiFTPD.Desktop/Services/OsServiceElevatedRunner.cs:92` |
| Desktop UI | メッセージ | 権限昇格プロセスの起動に失敗しました。 | `src/JinraiFTPD.Desktop/Services/OsServiceElevatedRunner.cs:98` |
| Desktop UI | メッセージ | 認証がキャンセルされたか pkexec が利用できません。端末から sudo 経由で実行してください。 | `src/JinraiFTPD.Desktop/Services/OsServiceElevatedRunner.cs:109` |
| Desktop UI | メッセージ | サービス操作に失敗しました。終了コード: {proc.ExitCode} | `src/JinraiFTPD.Desktop/Services/OsServiceElevatedRunner.cs:112` |
| Desktop UI | メッセージ | 管理者権限(UAC)の許可がキャンセルされました。 | `src/JinraiFTPD.Desktop/Services/OsServiceElevatedRunner.cs:116` |
| Desktop UI | メッセージ | サービス操作の実行中にエラーが発生しました: {ex.Message} | `src/JinraiFTPD.Desktop/Services/OsServiceElevatedRunner.cs:120` |
| Desktop UI | メッセージ | 2秒 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:93`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:100` |
| Desktop UI | メッセージ | 5秒 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:94`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:101` |
| Desktop UI | メッセージ | 10秒 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:95`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:102` |
| Desktop UI | メッセージ | 1秒 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:99` |
| Desktop UI | メッセージ | 1分 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:106` |
| Desktop UI | メッセージ | 5分 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:107` |
| Desktop UI | メッセージ | 10分 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:108` |
| Desktop UI | メッセージ | INFO (操作・ログイン・警告・エラー) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:112` |
| Desktop UI | メッセージ | NOTICE (ログイン・警告・エラー) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:113` |
| Desktop UI | メッセージ | WARN (異常・エラーのみ) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:114` |
| Desktop UI | メッセージ | ERROR (エラーのみ) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:115` |
| Desktop UI | メッセージ | 未取得 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:121` |
| Desktop UI | ラベル | サーバー詳細ステータス | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:129` |
| Desktop UI | ラベル | セッション詳細情報: {c.Username} ({c.ClientIp}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:604` |
| Desktop UI | メッセージ | 接続元 IP | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:605` |
| Desktop UI | メッセージ | ドメイン | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:606` |
| Desktop UI | メッセージ | コメント | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:607` |
| Desktop UI | メッセージ | 現在の仮想ディレクトリ | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:608` |
| Desktop UI | メッセージ | 最後のダウンロードスピード | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:609` |
| Desktop UI | メッセージ | 最後のアップロードスピード | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:610` |
| Desktop UI | メッセージ | トータルダウンロード | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:611` |
| Desktop UI | メッセージ | トータルアップロード | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:612` |
| Desktop UI | メッセージ | 転送状況 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:613` |
| Desktop UI | メッセージ | クライアントタイプ | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:614` |
| Desktop UI | メッセージ | 現在の転送速度 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:615` |
| Desktop UI | メッセージ | 転送残り時間 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:616` |
| Desktop UI | メッセージ | 接続時間 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:617` |
| Desktop UI | メッセージ | 無活動時間 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:618` |
| Desktop UI | メッセージ | レート | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:619` |
| Desktop UI | メッセージ | ダウンロード済み | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:620` |
| Desktop UI | メッセージ | アップロード済み | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:621` |
| Desktop UI | メッセージ | レベル | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:622` |
| Desktop UI | メッセージ | グループ | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:623` |
| Desktop UI | ラベル | サーバー詳細ステータス: [{s.ServerName}] FTP | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:629` |
| Desktop UI | メッセージ | アドレス | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:630` |
| Desktop UI | メッセージ | ポート | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:632` |
| Desktop UI | メッセージ | 最大ユーザー | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:633` |
| Desktop UI | メッセージ | タイムアウト | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:634` |
| Desktop UI | メッセージ | 起動日時 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:635` |
| Desktop UI | メッセージ | サーバー状態 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:636` |
| Desktop UI | メッセージ | 総送信量 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:637` |
| Desktop UI | メッセージ | 総受信量 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:638` |
| Desktop UI | メッセージ | 対象セッションを強制切断 (Kick) しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:659` |
| Desktop UI | メッセージ | セッション強制切断に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Dashboard.cs:664` |
| Desktop UI | ラベル | 通常稼働 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:33`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:583` |
| Desktop UI | メッセージ | 通常稼働中 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:38`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:612` |
| Desktop UI | ラベル | サーバーを再起動しています... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:69`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:361` |
| Desktop UI | メッセージ | 進行中の転送完了と再起動の完了を待機しています(自動復帰します) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:70`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:362` |
| Desktop UI | メッセージ | 経過時間: 0 秒 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:71`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:363` |
| Desktop UI | メッセージ | メンテナンスモードの有効化に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:146` |
| Desktop UI | メッセージ | メンテナンスモードを有効にしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:152` |
| Desktop UI | メッセージ | メンテナンスモードの解除に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:172` |
| Desktop UI | メッセージ | メンテナンスモードを解除しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:178` |
| Desktop UI | メッセージ | 最大待機時間は 0〜600 秒の範囲で入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:196`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:227` |
| Desktop UI | メッセージ | モジュール設定変更の反映 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:285` |
| Desktop UI | メッセージ | 安全なサーバー再起動の開始に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:341` |
| Desktop UI | ラベル | 再起動確認タイムアウト | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:380` |
| Desktop UI | メッセージ | 再起動の完了確認がタイムアウトしました。手動で再読み込みして稼働状況を確認してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:381` |
| Desktop UI | メッセージ | 経過時間: {(int)stopwatch.Elapsed.TotalSeconds} 秒 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:386` |
| Desktop UI | メッセージ | サーバーの再起動が完了しました。再度ログインしてください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:394` |
| Desktop UI | メッセージ | サーバーの再起動が完了しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:412` |
| Desktop UI | メッセージ | 安全なサーバー停止の開始に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:477` |
| Desktop UI | メッセージ | 安全なサーバー停止を開始しました。進行中の転送完了後、サーバーを終了します。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:484` |
| Desktop UI | メッセージ | サーバー再起動処理中: 進行中の FTP 転送完了後に構成を再読み込みして再起動します。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:525` |
| Desktop UI | メッセージ | サーバー再起動処理中: 進行中の FTP 転送完了後に再起動します(理由: {reason}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:526` |
| Desktop UI | メッセージ | サーバー停止処理中: 進行中の FTP 転送完了後にサーバーを終了します。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:534` |
| Desktop UI | メッセージ | サーバー停止処理中: 進行中の FTP 転送完了後に終了します(理由: {reason}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:535` |
| Desktop UI | メッセージ | メンテナンスモード稼働中: 新規 FTP 接続を停止しています。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:543` |
| Desktop UI | メッセージ | メンテナンスモード稼働中: 新規 FTP 接続を停止しています(理由: {reason}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:544` |
| Desktop UI | ラベル | 再起動処理中 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:565` |
| Desktop UI | ラベル | 停止処理中 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:571` |
| Desktop UI | ラベル | メンテナンス中 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:577` |
| Desktop UI | メッセージ | サーバー再起動処理中 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:592` |
| Desktop UI | メッセージ | サーバー停止処理中 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:597` |
| Desktop UI | メッセージ | 安全に停止可能 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:602` |
| Desktop UI | メッセージ | 転送完了待ち | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Maintenance.cs:607` |
| Desktop UI | メッセージ | Windows サービス稼働中 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:88` |
| Desktop UI | メッセージ | systemd 稼働中 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:89` |
| Desktop UI | メッセージ | コンソール起動中 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:90` |
| Desktop UI | メッセージ | 登録済み({OsServiceName}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:95` |
| Desktop UI | メッセージ | 未登録 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:95` |
| Desktop UI | メッセージ | 常駐運用を行う場合は、下の「サービスとして登録」ボタン、または管理者権限の PowerShell・コマンドプロンプトから以下のコマンドを実行してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:116` |
| Desktop UI | メッセージ | 常駐運用を行う場合は、下の「サービスとして登録」ボタン、または管理者権限のターミナルから以下のコマンドを実行してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:117` |
| Desktop UI | ラベル | リモートサーバーへ接続中のため、Desktop UI からの OS サービス登録・制御ボタンは無効化されています。対象サーバーの管理者権限 PowerShell またはコマンドプロンプトで {OsServiceInstallCommandDisplay} を実行してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:121` |
| Desktop UI | ラベル | リモートサーバーへ接続中のため、Desktop UI からの OS サービス登録・制御ボタンは無効化されています。対象サーバーのターミナルで {OsServiceInstallCommandDisplay} を実行してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:122` |
| Desktop UI | メッセージ | リモート接続先の OS サービス操作は実行できません。対象サーバー上で直接 CLI コマンドを実行してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:190` |
| Desktop UI | メッセージ | OS サービス操作には SuperAdmin 権限が必要です。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:196` |
| Desktop UI | メッセージ | 不明なサービス操作が指定されました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:203` |
| Desktop UI | メッセージ | 管理者権限へ昇格して '{OsServiceName}' を OS サービスとして登録し自動起動を有効化します。続行しますか？ | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:210` |
| Desktop UI | メッセージ | 管理者権限へ昇格して '{OsServiceName}' サービスを停止・登録解除します。設定とデータベースは保持されます。続行しますか？ | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:211` |
| Desktop UI | メッセージ | 管理者権限へ昇格して '{OsServiceName}' サービスを開始します。続行しますか？ | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:212` |
| Desktop UI | メッセージ | 管理者権限へ昇格して稼働中の '{OsServiceName}' サービスを停止します。接続が一時切断される場合があります。続行しますか？ | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:213` |
| Desktop UI | メッセージ | OS サービス操作に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:255` |
| Desktop UI | メッセージ | '{OsServiceName}' を OS サービスとして登録しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:270` |
| Desktop UI | メッセージ | '{OsServiceName}' の OS サービス登録を解除しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:271` |
| Desktop UI | メッセージ | '{OsServiceName}' サービスを開始しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:272` |
| Desktop UI | メッセージ | '{OsServiceName}' サービスを停止しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:273` |
| Desktop UI | メッセージ | OS サービス操作を完了しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.OsService.cs:274` |
| Desktop UI | ラベル | リアルタイム更新 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:487`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:552` |
| Desktop UI | ボタン | 更新 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:495`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:560` |
| Desktop UI | ボタン | ログクリア | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:496` |
| Desktop UI | テキスト | 表示ログレベル: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:497` |
| Desktop UI | ラベル | 自動最下部スクロール | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:505` |
| Desktop UI | テキスト | SYSTEM LOG(直近 200 件・INFO 以上・転送/VFS/ログイン/警告ライブ表示) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:512` |
| Desktop UI | テキスト | 転送トラフィック | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:533` |
| Desktop UI | テキスト | 送信(Out): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:535` |
| Desktop UI | テキスト | 受信(In): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:539` |
| Desktop UI | テキスト | 総送信: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:543` |
| Desktop UI | テキスト | 総受信: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:547` |
| Desktop UI | テキスト | 表示レンジ: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:561` |
| Desktop UI | テキスト | 送信(Out) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:613` |
| Desktop UI | テキスト | 受信(In) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:617` |
| Desktop UI | ボタン | 強制切断 (Kick) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:629` |
| Desktop UI | テキスト | SERVER BROWSER | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:630` |
| Desktop UI | 見出し | セッション強制切断(Kick) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:635` |
| Desktop UI | 見出し | 設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:652` |
| Desktop UI | 見出し | 数(値) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:653` |
| Desktop UI | テキスト | メンテナンスモード & サーバー再起動 / 停止 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:678` |
| Desktop UI | ボタン | 状態更新 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:688`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:812` |
| Desktop UI | ボタン | 状態を更新 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:703` |
| Desktop UI | ボタン | 閉じる | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:704` |
| Desktop UI | テキスト | 安全なサーバー停止を開始しました。サーバー終了に伴い管理画面との接続が切断されます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:709` |
| Desktop UI | テキスト | 接続中セッション数 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:715` |
| Desktop UI | テキスト | 進行中ファイル転送数 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:719` |
| Desktop UI | テキスト | 稼働状態 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:723` |
| Desktop UI | テキスト | メンテナンス開始 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:727` |
| Desktop UI | テキスト | メンテナンスモード切替 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:736` |
| Desktop UI | テキスト | メンテナンス理由(任意): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:737` |
| Desktop UI | プレースホルダー | 例: バージョンアップ作業 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:738` |
| Desktop UI | ボタン | メンテナンスモードを有効にする | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:740` |
| Desktop UI | ボタン | メンテナンスモードを解除する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:745` |
| Desktop UI | テキスト | メンテナンスモードを有効にすると新規 FTP 接続・ログインが拒否されますが、進行中の転送は継続されます。有効化しますか？ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:751` |
| Desktop UI | ボタン | はい、有効にする | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:753` |
| Desktop UI | ボタン | キャンセル | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:754`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:785`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:794`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:875` |
| Desktop UI | テキスト | 安全なサーバー再起動 / 停止 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:763` |
| Desktop UI | テキスト | 最大待機時間(秒): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:764` |
| Desktop UI | ボタン | サーバーを安全に再起動 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:767` |
| Desktop UI | ボタン | サーバーを安全に停止(プロセス終了) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:773` |
| Desktop UI | テキスト | 設定変更を反映するため、新規接続を停止し、進行中の転送完了または最大待機時間経過後にサーバーを再起動します。よろしいですか？ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:782` |
| Desktop UI | ボタン | はい、再起動を実行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:784` |
| Desktop UI | テキスト | サーバープロセスを完全に終了します。停止後は管理 UI へのアクセスもできなくなり、手動での再起動が必要です。よろしいですか？ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:791` |
| Desktop UI | ボタン | はい、停止を実行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:793` |
| Desktop UI | テキスト | OS サービス管理 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:808` |
| Desktop UI | テキスト | 動作モード | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:824` |
| Desktop UI | テキスト | OS サービス登録 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:828` |
| Desktop UI | テキスト | 接続先種別 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:832` |
| Desktop UI | テキスト | OS サービス登録案内(コンソール起動中) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:839` |
| Desktop UI | ボタン | サービスとして登録 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:850` |
| Desktop UI | ボタン | サービス登録を解除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:856` |
| Desktop UI | ボタン | サービス開始 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:860` |
| Desktop UI | ボタン | サービス停止 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:864` |
| Desktop UI | ボタン | はい、実行する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:874` |
| バックエンド | メッセージ | グレースフル停止を実行中 | `src/JinraiFTPD.Core/Maintenance/MaintenanceCoordinator.cs:352` |
| バックエンド | メッセージ | サーバー再起動を実行中 | `src/JinraiFTPD.Core/Maintenance/MaintenanceCoordinator.cs:383` |
| バックエンド | メッセージ | 確認間隔は {UpdateCheckSettings.MinIntervalHours}〜{UpdateCheckSettings.MaxIntervalHours} 時間の範囲で指定してください。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Dashboard.cs:116` |

### FTP ユーザー管理 (276)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | FTPユーザー管理 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:512` |
| Web UI | ラベル | ユーザー名 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:519` |
| Web UI | ラベル | 権限レベル | `src/JinraiFTPD.Management.Api/wwwroot/index.html:520` |
| Web UI | ラベル | グループ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:521` |
| Web UI | ラベル | 状態 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:522` |
| Web UI | ラベル | 有効期限 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:523` |
| Web UI | ラベル | 最終ログイン | `src/JinraiFTPD.Management.Api/wwwroot/index.html:524` |
| Web UI | ラベル | アップロード量 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:525` |
| Web UI | ラベル | ダウンロード量 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:526` |
| Web UI | ラベル | ロック状態 / 操作 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:527` |
| Web UI | ボタン | 追加 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:534`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:657` |
| Web UI | ボタン | 削除 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:535` |
| Web UI | ボタン | 再読み込み | `src/JinraiFTPD.Management.Api/wwwroot/index.html:536`, `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:220` |
| Web UI | ボタン | 詳細編集 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:537` |
| Web UI | ボタン | 許可 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:538` |
| Web UI | ボタン | 禁止 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:539` |
| Web UI | ボタン | グループ変更 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:540` |
| Web UI | テキスト | 新規 FTP ユーザー追加ウィザード ( | `src/JinraiFTPD.Management.Api/wwwroot/index.html:546` |
| Web UI | テキスト | Step 1 / 4 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:546` |
| Web UI | テキスト | Step 1: アカウント・パスワード・グループ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:548` |
| Web UI | テキスト | ユーザー名: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:549` |
| Web UI | プレースホルダー | 例: alice | `src/JinraiFTPD.Management.Api/wwwroot/index.html:549` |
| Web UI | テキスト | パスワード: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:550` |
| Web UI | プレースホルダー | 8文字以上 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:550` |
| Web UI | ボタン | 自動 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:551`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:628` |
| Web UI | テキスト | グループ: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:552`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:629` |
| Web UI | プレースホルダー | 新規グループ名(任意) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:555` |
| Web UI | テキスト | Step 2: 権限レベル選択 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:558` |
| Web UI | テキスト | Root - 制限無し:サーバー管理者向け | `src/JinraiFTPD.Management.Api/wwwroot/index.html:559` |
| Web UI | テキスト | Super - 最小制限付き:グループ管理者向け | `src/JinraiFTPD.Management.Api/wwwroot/index.html:560` |
| Web UI | テキスト | Normal - 中程度の制限付き:通常ユーザー向け(既定) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:561` |
| Web UI | テキスト | Guest - 最大制限付き | `src/JinraiFTPD.Management.Api/wwwroot/index.html:562` |
| Web UI | テキスト | Step 3: 使用するファイルシステム | `src/JinraiFTPD.Management.Api/wwwroot/index.html:565` |
| Web UI | テキスト | サーバーVFSの設定を使用(既定:ホームパス / ) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:566` |
| Web UI | テキスト | ユーザー別の設定を使用 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:567`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:664` |
| Web UI | テキスト | ユーザーのホームディレクトリ: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:568` |
| Web UI | テキスト | Step 4: その他のオプション | `src/JinraiFTPD.Management.Api/wwwroot/index.html:573` |
| Web UI | テキスト | IP チェックを使わない | `src/JinraiFTPD.Management.Api/wwwroot/index.html:574`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:645` |
| Web UI | テキスト | 最大ユーザー数制限を無視する | `src/JinraiFTPD.Management.Api/wwwroot/index.html:575`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:646` |
| Web UI | テキスト | 帯域制限(KB/s): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:576` |
| Web UI | テキスト | 一時的なアカウント(3日後に自動的に消去) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:578` |
| Web UI | ボタン | キャンセル | `src/JinraiFTPD.Management.Api/wwwroot/index.html:582`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:675` |
| Web UI | ボタン | < 戻る | `src/JinraiFTPD.Management.Api/wwwroot/index.html:583` |
| Web UI | ボタン | 次へ > | `src/JinraiFTPD.Management.Api/wwwroot/index.html:584` |
| Web UI | ボタン | 完了 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:585` |
| Web UI | 見出し | グループ変更・グループ管理 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:593` |
| Web UI | テキスト | 対象ユーザー: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:596` |
| Web UI | テキスト | 所属グループ選択: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:597` |
| Web UI | ボタン | 所属グループを保存 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:600` |
| Web UI | テキスト | グループ新規作成 / 削除 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:602` |
| Web UI | プレースホルダー | 新規グループ名 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:603` |
| Web UI | プレースホルダー | 説明 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:604` |
| Web UI | ボタン | グループ作成 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:605` |
| Web UI | ラベル | メンバー数 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:607` |
| Web UI | ラベル | 操作 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:607` |
| Web UI | ラベル | グループ名 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:607` |
| Web UI | ラベル | 説明 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:607` |
| Web UI | ボタン | 閉じる | `src/JinraiFTPD.Management.Api/wwwroot/index.html:611` |
| Web UI | 見出し | FTPユーザー詳細編集 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:619` |
| Web UI | テキスト | 最終ログイン: - | `src/JinraiFTPD.Management.Api/wwwroot/index.html:625` |
| Web UI | テキスト | パスワード(空欄なら変更なし): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:627` |
| Web UI | プレースホルダー | 変更する場合のみ入力 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:627` |
| Web UI | テキスト | 権限レベル: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:633` |
| Web UI | ラベル | Root | `src/JinraiFTPD.Management.Api/wwwroot/index.html:635` |
| Web UI | ラベル | Super | `src/JinraiFTPD.Management.Api/wwwroot/index.html:636` |
| Web UI | ラベル | Normal | `src/JinraiFTPD.Management.Api/wwwroot/index.html:637` |
| Web UI | ラベル | Guest | `src/JinraiFTPD.Management.Api/wwwroot/index.html:638` |
| Web UI | テキスト | メモ: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:641` |
| Web UI | テキスト | 有効期限: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:642` |
| Web UI | テキスト | アカウントを有効にする | `src/JinraiFTPD.Management.Api/wwwroot/index.html:644` |
| Web UI | テキスト | ダウンロード帯域上限 (KB/s): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:647` |
| Web UI | テキスト | アップロード帯域上限 (KB/s): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:648` |
| Web UI | ボタン | リセット | `src/JinraiFTPD.Management.Api/wwwroot/index.html:652` |
| Web UI | プレースホルダー | 例: 192.168.1.* または !192.168.1.50 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:656` |
| Web UI | テキスト | 使用するファイルシステム | `src/JinraiFTPD.Management.Api/wwwroot/index.html:662` |
| Web UI | テキスト | サーバーVFSの設定を使用(ホームパス / ) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:663` |
| Web UI | テキスト | ホーム仮想パス: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:665` |
| Web UI | ボタン | VFS & マウント管理へ移動 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:669` |
| Web UI | ボタン | 保存 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:676` |
| Web UI | テキスト | 正常 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:50`, `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:54` |
| Web UI | テキスト | ロック中(無期限) | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:51` |
| Web UI | テキスト | ロック中(残り ${hrs}時間${mins}分) | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:58` |
| Web UI | テキスト | ・${esc(e)} | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:85`, `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:463` |
| Web UI | テキスト | 無効 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:135` |
| Web UI | テキスト | 有効 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:135` |
| Web UI | テキスト | 無期限 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:136` |
| Web UI | ボタン | ${formatLockBadgeHtml(u.isLocked, u.lockedUntilUtc)} ロック解除 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:139` |
| Web UI | テキスト | ユーザー '${username}' のロックを解除しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:168` |
| Web UI | ボタン | 読込中... | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:197` |
| Web UI | メッセージ | FTPユーザー一覧の取得に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:204` |
| Web UI | テキスト | FTPユーザー一覧を更新しました(${updatedTime}) | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:213` |
| Web UI | メッセージ | FTPユーザー一覧の取得に失敗しました: ${ex?.message \|\| ex} | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:216` |
| Web UI | メッセージ | 操作対象のユーザーを選択してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:231`, `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:254`, `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:497`, `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:623` |
| Web UI | ダイアログ | ユーザー '${targetName}' を削除しますか？ | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:236` |
| Web UI | テキスト | ユーザー '${targetName}' を削除しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:244` |
| Web UI | テキスト | ユーザー '${targetName}' を有効にしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:266` |
| Web UI | テキスト | ユーザー '${targetName}' を無効にしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:267` |
| Web UI | テキスト | - (グループなし) - | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:279` |
| Web UI | テキスト | wiz-err | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:308`, `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:387`, `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:389`, `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:400` |
| Web UI | テキスト | wiz-step-label | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:370` |
| Web UI | テキスト | ユーザー名と8文字以上のパスワードを入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:389` |
| Web UI | メッセージ | wiz-err | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:405`, `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:433` |
| Web UI | テキスト | ユーザー '${r.data.username}' を作成しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:437` |
| Web UI | テキスト | grp-target-user | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:503` |
| Web UI | テキスト | ${esc(g.name)} ${esc(descText)} ${memberCounts[g.id] \|\| 0} 削除 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:535` |
| Web UI | テキスト | ユーザー '${targetName}' の所属グループを '${grp.name}' に変更しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:562` |
| Web UI | テキスト | ユーザー '${targetName}' の所属グループを解除しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:563` |
| Web UI | メッセージ | グループ名を入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:579` |
| Web UI | テキスト | グループ '${createdName}' を作成しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:592` |
| Web UI | テキスト | グループ '${resolvedName}' を削除しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:612` |
| Web UI | テキスト | det-err | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:657` |
| Web UI | テキスト | det-last-online | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:659` |
| Web UI | テキスト | det-up-bytes | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:672`, `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:748` |
| Web UI | テキスト | det-down-bytes | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:673`, `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:749` |
| Web UI | テキスト | det-vfs-summary | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:683` |
| Web UI | ボタン | ${esc(p)} 削除 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:702` |
| Web UI | テキスト | 新規グループ名を入力してください: | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:730` |
| Web UI | メッセージ | det-err | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:799` |
| Web UI | テキスト | ユーザー '${u.username}' の設定を保存しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/users-groups.js:803` |
| Desktop UI | ラベル | 再読み込み | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:73` |
| Desktop UI | ラベル | 読込中... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:73` |
| Desktop UI | メッセージ | 無効 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:131` |
| Desktop UI | メッセージ | 有効 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:131` |
| Desktop UI | メッセージ | 無期限 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:132` |
| Desktop UI | メッセージ | ・{e} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:159`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.Modals.cs:336` |
| Desktop UI | メッセージ | 操作対象のユーザーを選択してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:187`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:392`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:448`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.Modals.cs:367` 他 1 件 |
| Desktop UI | メッセージ | FTP ユーザーのロック解除に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:197` |
| Desktop UI | メッセージ | ユーザー '{uname}' のロックを解除しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:204` |
| Desktop UI | メッセージ | 正常 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:214`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:225` |
| Desktop UI | メッセージ | ロック中(無期限) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:219` |
| Desktop UI | メッセージ | ロック中(残り {hrs}時間{mins}分) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:231` |
| Desktop UI | メッセージ | FTPユーザー一覧を更新しました({timeText}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:312` |
| Desktop UI | メッセージ | FTPユーザー一覧の取得に失敗しました: {ex.Message} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:317` |
| Desktop UI | メッセージ | ユーザー作成に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:371` |
| Desktop UI | メッセージ | ユーザー '{NewFtpUsername}' を作成しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:376` |
| Desktop UI | メッセージ | ユーザー削除に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:402` |
| Desktop UI | メッセージ | ユーザー '{uname}' を削除しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:410` |
| Desktop UI | メッセージ | ユーザー状態の変更に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:458` |
| Desktop UI | メッセージ | ユーザー '{uname}' を有効にしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:466` |
| Desktop UI | メッセージ | ユーザー '{uname}' を無効にしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:467` |
| Desktop UI | メッセージ | グループ名を入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:506` |
| Desktop UI | メッセージ | グループの作成に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:515` |
| Desktop UI | メッセージ | グループ '{trimmedName}' を作成しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.cs:524` |
| Desktop UI | メッセージ | ユーザー名と8文字以上のパスワードを入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.Modals.cs:222` |
| Desktop UI | メッセージ | 新規グループの作成に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.Modals.cs:280` |
| Desktop UI | メッセージ | ユーザー作成に失敗しました。入力内容を確認してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.Modals.cs:311` |
| Desktop UI | メッセージ | ユーザー '{created.Username}' を作成しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.Modals.cs:320` |
| Desktop UI | メッセージ | 所属グループの変更に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.Modals.cs:406` |
| Desktop UI | メッセージ | ユーザー '{uname}' の所属グループを '{selectedGrp.Name}' に変更しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.Modals.cs:413` |
| Desktop UI | メッセージ | ユーザー '{uname}' の所属グループを解除しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.Modals.cs:414` |
| Desktop UI | メッセージ | グループの削除に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.Modals.cs:438` |
| Desktop UI | メッセージ | グループ '{groupName}' を削除しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.Modals.cs:445` |
| Desktop UI | メッセージ | マウント未設定 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.Modals.cs:524` |
| Desktop UI | メッセージ | グループ '{created.Name}' を作成しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.Modals.cs:584` |
| Desktop UI | メッセージ | 累計転送量をリセットしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.Modals.cs:606` |
| Desktop UI | メッセージ | ユーザー詳細の保存に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.Modals.cs:667` |
| Desktop UI | メッセージ | ユーザー '{savedName}' の設定を保存しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.UsersAndGroups.Modals.cs:676` |
| Desktop UI | ボタン | ユーザー名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:894` |
| Desktop UI | ボタン | 権限レベル | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:895` |
| Desktop UI | ボタン | グループ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:896` |
| Desktop UI | ボタン | 状態 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:897` |
| Desktop UI | ボタン | 有効期限 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:898` |
| Desktop UI | ボタン | 最終ログイン | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:899` |
| Desktop UI | ボタン | アップロード量 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:900` |
| Desktop UI | ボタン | ダウンロード量 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:901` |
| Desktop UI | テキスト | ロック状態 / 操作 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:902` |
| Desktop UI | ボタン | 追加 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:928`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1099` |
| Desktop UI | ボタン | 削除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:929`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1035`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1100` |
| Desktop UI | ボタン | 詳細編集 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:931` |
| Desktop UI | ボタン | 許可 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:932` |
| Desktop UI | ボタン | 禁止 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:933` |
| Desktop UI | ボタン | ロック解除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:934` |
| Desktop UI | ボタン | グループ変更 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:935` |
| Desktop UI | テキスト | 新規 FTP ユーザー追加ウィザード (Step {0} / 4) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:941` |
| Desktop UI | テキスト | Step 1: アカウント・パスワード・グループ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:943` |
| Desktop UI | プレースホルダー | ユーザー名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:944` |
| Desktop UI | プレースホルダー | パスワード (8文字以上) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:946` |
| Desktop UI | ボタン | 自動 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:947`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1064` |
| Desktop UI | プレースホルダー | グループを選択 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:950` |
| Desktop UI | プレースホルダー | 新規グループ名(任意) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:957` |
| Desktop UI | テキスト | Step 2: 権限レベル選択 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:961` |
| Desktop UI | ラベル | Root - 制限無し:サーバー管理者向け | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:962` |
| Desktop UI | ラベル | Super - 最小制限付き:グループ管理者向け | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:963` |
| Desktop UI | ラベル | Normal - 中程度の制限付き:通常ユーザー向け(既定) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:964` |
| Desktop UI | ラベル | Guest - 最大制限付き | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:965` |
| Desktop UI | テキスト | Step 3: 使用するファイルシステム | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:968` |
| Desktop UI | ラベル | サーバーVFSの設定を使用(既定:ホームパス / ) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:969` |
| Desktop UI | ラベル | ユーザー別の設定を使用 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:970`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1109` |
| Desktop UI | プレースホルダー | ユーザーのホームディレクトリ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:971` |
| Desktop UI | テキスト | Step 4: その他のオプション | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:974` |
| Desktop UI | ラベル | IP チェックを使わない | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:975`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1084` |
| Desktop UI | ラベル | 最大ユーザー数制限を無視する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:976`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1085` |
| Desktop UI | ラベル | 帯域制限(KB/s) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:978` |
| Desktop UI | ラベル | 一時的なアカウント(3日後に自動的に消去) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:981` |
| Desktop UI | ボタン | キャンセル | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:984`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1117` |
| Desktop UI | ボタン | < 戻る | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:985` |
| Desktop UI | ボタン | 次へ > | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:986` |
| Desktop UI | ボタン | 完了 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:987` |
| Desktop UI | 見出し | グループ変更・グループ管理 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:995` |
| Desktop UI | プレースホルダー | 所属グループを選択 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1003` |
| Desktop UI | ボタン | 所属グループを保存 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1010` |
| Desktop UI | ボタン | 閉じる | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1011` |
| Desktop UI | プレースホルダー | 新規グループ名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1014`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1074` |
| Desktop UI | プレースホルダー | 説明 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1015` |
| Desktop UI | ボタン | グループ作成 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1016` |
| Desktop UI | テキスト | グループ名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1022` |
| Desktop UI | テキスト | 説明 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1023` |
| Desktop UI | テキスト | メンバー数 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1024` |
| Desktop UI | テキスト | 操作 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1025` |
| Desktop UI | テキスト | {}{0} 名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1034` |
| Desktop UI | 見出し | FTPユーザー詳細編集 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1048` |
| Desktop UI | テキスト | 最終ログイン: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1060` |
| Desktop UI | プレースホルダー | パスワード(空欄なら変更なし) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1063` |
| Desktop UI | プレースホルダー | グループ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1067` |
| Desktop UI | プレースホルダー | メモ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1078` |
| Desktop UI | ラベル | 有効期限 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1080` |
| Desktop UI | プレースホルダー | YYYY-MM-DD | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1081` |
| Desktop UI | ラベル | アカウントを有効にする | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1083` |
| Desktop UI | テキスト | ダウンロード帯域上限 (KB/s): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1087` |
| Desktop UI | テキスト | アップロード帯域上限 (KB/s): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1089` |
| Desktop UI | テキスト | アップロード量: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1093` |
| Desktop UI | テキスト | ダウンロード量: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1094` |
| Desktop UI | ボタン | リセット | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1095` |
| Desktop UI | プレースホルダー | IP 許可/拒否 (!IP) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1098` |
| Desktop UI | テキスト | 使用するファイルシステム | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1107` |
| Desktop UI | ラベル | サーバーVFSの設定を使用(ホームパス / ) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1108` |
| Desktop UI | プレースホルダー | ホーム仮想パス | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1110` |
| Desktop UI | テキスト | 仮想マウント・権限概要: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1111` |
| Desktop UI | ボタン | VFS & マウント管理へ移動 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1113` |
| Desktop UI | ボタン | 保存 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1118` |
| バックエンド | メッセージ | 新規作成時はパスワード(8文字以上)が必須です。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.UsersAndGroups.cs:67` |
| バックエンド | メッセージ | ユーザー名 '{username}' は既に存在します。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.UsersAndGroups.cs:71` |
| バックエンド | メッセージ | 管理者 '{target.Username}' のアカウントロックを解除しました。操作者: {GetActorId(http)} | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.UsersAndGroups.cs:344` |
| バックエンド | メッセージ | FTP ユーザー '{target.Username}' のアカウントロックを解除しました。操作者: {GetActorId(http)} | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.UsersAndGroups.cs:376` |
| バックエンド | メッセージ | グループ名を入力してください。 | `src/JinraiFTPD.Management.Api/Services/FtpGroupManagementService.cs:56` |
| バックエンド | メッセージ | グループ名に使用できない制御文字が含まれています。 | `src/JinraiFTPD.Management.Api/Services/FtpGroupManagementService.cs:62` |
| バックエンド | メッセージ | グループ名は 128 文字以内で入力してください。 | `src/JinraiFTPD.Management.Api/Services/FtpGroupManagementService.cs:67` |
| バックエンド | メッセージ | 説明に使用できない制御文字が含まれています。 | `src/JinraiFTPD.Management.Api/Services/FtpGroupManagementService.cs:75` |
| バックエンド | メッセージ | 説明は 512 文字以内で入力してください。 | `src/JinraiFTPD.Management.Api/Services/FtpGroupManagementService.cs:80` |
| バックエンド | メッセージ | グループ名 '{name}' はすでに登録されています。別のグループ名を指定してください。 | `src/JinraiFTPD.Management.Api/Services/FtpGroupManagementService.cs:103`, `src/JinraiFTPD.Management.Api/Services/FtpGroupManagementService.cs:129` |
| バックエンド | メッセージ | 対象のグループが見つかりません。 | `src/JinraiFTPD.Management.Api/Services/FtpGroupManagementService.cs:152` |

### VFS ＆ マウント管理 (394)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | VFS & マウント管理 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:683` |
| Web UI | ボタン | 追加 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:690`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:3055` |
| Web UI | ボタン | 削除 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:691` |
| Web UI | ボタン | 更新 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:692`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:3042` |
| Web UI | テキスト | ストレージプロバイダ: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:703`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:862` |
| Web UI | ラベル | Local - ローカルディスク | `src/JinraiFTPD.Management.Api/wwwroot/index.html:705`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:864` |
| Web UI | ラベル | 物理的なパス(; 区切りで複数指定可): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:713` |
| Web UI | プレースホルダー | 例: D:\document;E:\document;G:\wordfile\docs | `src/JinraiFTPD.Management.Api/wwwroot/index.html:715`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:874` |
| Web UI | 属性 | サーバー上のフォルダを参照して追加 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:716`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:875` |
| Web UI | ツールチップ | サーバー上のフォルダを参照して追加 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:716`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:875` |
| Web UI | テキスト | S3 互換ストレージ設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:720` |
| Web UI | テキスト | Bucket (必須): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:721`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:880` |
| Web UI | プレースホルダー | 例: my-ftp-bucket | `src/JinraiFTPD.Management.Api/wwwroot/index.html:722`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:881` |
| Web UI | テキスト | Prefix (任意): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:724`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:883` |
| Web UI | プレースホルダー | 例: ftp/team-a | `src/JinraiFTPD.Management.Api/wwwroot/index.html:725`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:884` |
| Web UI | テキスト | Endpoint (任意): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:727`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:886` |
| Web UI | プレースホルダー | 空欄時は S3 モジュール既定値を使用 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:728`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:731`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:734`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:887` 他 3 件 |
| Web UI | テキスト | Region (任意): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:730`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:889` |
| Web UI | テキスト | AccessKeyId (任意): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:733`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:892` |
| Web UI | ラベル | SecretAccessKey (任意): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:738` |
| Web UI | テキスト | 設定済み(変更時のみ入力) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:739` |
| Web UI | プレースホルダー | 変更する場合のみ新しいシークレットを入力 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:745` |
| Web UI | テキスト | ForcePathStyle: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:748`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:898` |
| Web UI | ラベル | モジュール既定値を使用 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:750`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:900` |
| Web UI | ラベル | Path-Style を強制 (MinIO / 互換向け) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:751`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:901` |
| Web UI | ラベル | Virtual-Hosted-Style | `src/JinraiFTPD.Management.Api/wwwroot/index.html:752`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:902` |
| Web UI | テキスト | 仮想的なパス: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:757`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:906` |
| Web UI | プレースホルダー | /document | `src/JinraiFTPD.Management.Api/wwwroot/index.html:758` |
| Web UI | テキスト | 読み取り専用 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:760` |
| Web UI | テキスト | 有効 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:761` |
| Web UI | ラベル | 削除 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:773`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:915` |
| Web UI | ラベル | リスト | `src/JinraiFTPD.Management.Api/wwwroot/index.html:773`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:915` |
| Web UI | ラベル | 書き込み | `src/JinraiFTPD.Management.Api/wwwroot/index.html:773`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:915` |
| Web UI | ラベル | 区分 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:773`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:915` |
| Web UI | ラベル | 読み取り | `src/JinraiFTPD.Management.Api/wwwroot/index.html:773`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:915` |
| Web UI | テキスト | オーナー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:776`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:918` |
| Web UI | テキスト | 同じグループからのユーザー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:783` |
| Web UI | テキスト | 他のグループからのユーザー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:790` |
| Web UI | テキスト | ディスククォータ を使う (KB): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:801` |
| Web UI | テキスト | スピード制限 DL (KB/s): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:802` |
| Web UI | テキスト | UL (KB/s): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:803` |
| Web UI | テキスト | 読み取りフラグは CWD と LIST も強制する | `src/JinraiFTPD.Management.Api/wwwroot/index.html:804` |
| Web UI | ボタン | 接続テスト | `src/JinraiFTPD.Management.Api/wwwroot/index.html:808` |
| Web UI | ボタン | 保存 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:809` |
| Web UI | テキスト | 個別ユーザー・グループ詳細 ACL 設定(基本アクセス権より優先) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:816` |
| Web UI | プレースホルダー | / (仮想パス) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:823` |
| Web UI | ラベル | Deny | `src/JinraiFTPD.Management.Api/wwwroot/index.html:828` |
| Web UI | ラベル | Allow | `src/JinraiFTPD.Management.Api/wwwroot/index.html:828` |
| Web UI | テキスト | Read(1) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:830` |
| Web UI | テキスト | List(2) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:831` |
| Web UI | テキスト | Write(4) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:832` |
| Web UI | テキスト | Delete(8) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:833` |
| Web UI | テキスト | Rename(16) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:834` |
| Web UI | テキスト | CreateDir(32) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:835` |
| Web UI | ボタン | ACL 追加 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:838`, `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:169` |
| Web UI | ボタン | キャンセル | `src/JinraiFTPD.Management.Api/wwwroot/index.html:839`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:943`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:3054` |
| Web UI | ボタン | 再読み込み | `src/JinraiFTPD.Management.Api/wwwroot/index.html:844` |
| Web UI | ラベル | 権限マスク | `src/JinraiFTPD.Management.Api/wwwroot/index.html:847` |
| Web UI | ラベル | 操作 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:847` |
| Web UI | ラベル | 効果 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:847` |
| Web UI | ラベル | 仮想パス | `src/JinraiFTPD.Management.Api/wwwroot/index.html:847` |
| Web UI | ラベル | 対象ユーザー・グループ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:847` |
| Web UI | テキスト | 仮想パス追加ウィザード ( | `src/JinraiFTPD.Management.Api/wwwroot/index.html:858` |
| Web UI | テキスト | Step 1 / 2 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:858` |
| Web UI | テキスト | Step 1: ストレージプロバイダと対象パス・バケットの指定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:860` |
| Web UI | ラベル | 物理的なパス(; 区切りで複数パス統合可): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:872` |
| Web UI | テキスト | SecretAccessKey (任意): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:895` |
| Web UI | プレースホルダー | 例: /document | `src/JinraiFTPD.Management.Api/wwwroot/index.html:907` |
| Web UI | テキスト | Step 2: オーナーおよび基本アクセス権の設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:911` |
| Web UI | テキスト | オーナーユーザー: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:912` |
| Web UI | テキスト | オーナーグループ: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:913` |
| Web UI | テキスト | 同じグループから | `src/JinraiFTPD.Management.Api/wwwroot/index.html:925` |
| Web UI | テキスト | 他のグループから | `src/JinraiFTPD.Management.Api/wwwroot/index.html:932` |
| Web UI | ボタン | < 戻る | `src/JinraiFTPD.Management.Api/wwwroot/index.html:944` |
| Web UI | ボタン | 次へ > | `src/JinraiFTPD.Management.Api/wwwroot/index.html:945` |
| Web UI | ボタン | 完了 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:946` |
| Web UI | 見出し | フォルダの参照 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3037` |
| Web UI | テキスト | ダブルクリックまたは「開く」で下位階層へ移動します。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3038` |
| Web UI | ボタン | ⬆ 上の階層へ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3041` |
| Web UI | テキスト | 現在位置: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3043` |
| Web UI | テキスト | 選択中のパス: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3050` |
| Web UI | テキスト | ローカルディスク | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:10`, `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:82` |
| Web UI | テキスト | - (未指定) - | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:59`, `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:60` |
| Web UI | ラベル | ${currentDetail} (モジュール無効) | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:91` |
| Web UI | テキスト | 変更する場合のみ新しいシークレットを入力 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:307` |
| Web UI | テキスト | 空欄時は S3 モジュール既定値を使用 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:308` |
| Web UI | テキスト | fb-error | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:420` |
| Web UI | テキスト | 読み込み中... | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:447` |
| Web UI | メッセージ | フォルダ一覧の取得に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:453` |
| Web UI | テキスト | サーバーのドライブ一覧 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:465` |
| Web UI | テキスト | fb-current-path | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:465` |
| Web UI | ラベル | ドライブ一覧 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:502` |
| Web UI | テキスト | サブフォルダがありません(現在のフォルダを追加する場合は「追加」を押してください) | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:547` |
| Web UI | テキスト | 利用可能なドライブが見つかりませんでした。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:548` |
| Web UI | テキスト | ${icon} ${esc(e.label \|\| e.name)} ${subText} 開く ▸ | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:556` |
| Web UI | テキスト | (未選択) | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:607` |
| Web UI | テキスト | フォルダパスを設定しました: ${selected} | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:629` |
| Web UI | テキスト | すでに追加済みのパスです。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:642`, `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:651` |
| Web UI | テキスト | 物理パスを追加しました: ${selected} | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:644`, `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:654` |
| Web UI | テキスト | 接続テストに成功しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:728` |
| Web UI | テキスト | 仮想パス設定を保存しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:763` |
| Web UI | テキスト | 仮想パスを削除しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:784` |
| Web UI | テキスト | mwiz-err | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:805`, `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:843`, `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:846`, `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:851` 他 1 件 |
| Web UI | テキスト | mwiz-step-label | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:827` |
| Web UI | テキスト | 仮想パスを入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:846` |
| Web UI | テキスト | S3 バケット名 (Bucket) を入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:851` |
| Web UI | テキスト | 物理パスと仮想パスを入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:855` |
| Web UI | メッセージ | mwiz-err | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs.js:903` |
| Web UI | テキスト | -- ユーザー / グループを選択 -- | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:82` |
| Web UI | テキスト | [ユーザー] ${u.username} | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:85` |
| Web UI | テキスト | [ユーザー] ${esc(u.username)} | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:86` |
| Web UI | テキスト | [グループ] ${g.name} | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:91` |
| Web UI | テキスト | [グループ] ${esc(g.name)} | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:92` |
| Web UI | メッセージ | ACL 一覧の取得に失敗しました: ${esc(extractApiError(aRes))} | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:109` |
| Web UI | テキスト | ユーザー | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:115` |
| Web UI | テキスト | グループ | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:115` |
| Web UI | ラベル | ${esc(a.virtualPathPrefix)} ${esc(label)} ${esc(a.effect)} ${a.permissionsMask} 編集 削除 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:118` |
| Web UI | テキスト | [${normType === 'Group' ? 'グループ' : 'ユーザー'}] ${entry.principalId} | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:138`, `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:245` |
| Web UI | テキスト | ACL 編集 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:156` |
| Web UI | テキスト | acl-form-title | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:156`, `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:168` |
| Web UI | ボタン | ACL 更新 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:157` |
| Web UI | ボタン | btn-acl-submit | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:157`, `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:169` |
| Web UI | テキスト | ACL 追加 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:168` |
| Web UI | テキスト | 対象仮想パスは "/" から始まる有効なパスを指定してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:193` |
| Web UI | テキスト | 対象ユーザー・グループを選択してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:196` |
| Web UI | テキスト | ACL ルールを追加しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:231` |
| Web UI | テキスト | ACL ルールを更新しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:231` |
| Web UI | ダイアログ | 仮想パス '${entry.virtualPathPrefix}' の対象 '${label}' の ACL を削除しますか？ | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:246` |
| Web UI | テキスト | ACL ルールを削除しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:261` |
| Web UI | テキスト | 未登録 (${shortId}...) | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:392` |
| Web UI | テキスト | 設定されているクォータはありません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:403` |
| Web UI | テキスト | ${badge} ${esc(name)} ${esc(maxLabel)} ${usageHtml} ${esc(updatedStr)} 編集 削除 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:433` |
| Web UI | テキスト | 対象「${resolveQuotaPrincipalName(item.principalType, item.principalId)}」を編集フォームへ読み込みました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:466` |
| Web UI | ダイアログ | 「${label}」のクォータ設定を削除しますか？ | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:477` |
| Web UI | メッセージ | クォータの削除に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:480` |
| Web UI | テキスト | 「${label}」のクォータ設定を削除しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:483` |
| Web UI | メッセージ | クォータ一覧の取得に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:509` |
| Web UI | テキスト | 対象ユーザーまたはグループを選択してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:526` |
| Web UI | テキスト | 上限容量は 0 以上の数値を指定してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:532` |
| Web UI | メッセージ | クォータ設定の保存に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:543` |
| Web UI | テキスト | 「${name}」のクォータ上限(${formatStorageBytes(maxBytes, true)})を保存しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:547` |
| Web UI | テキスト | エラー | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:569` |
| Web UI | テキスト | 成功 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:569` |
| Web UI | テキスト | datetime-sec | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:575` |
| Web UI | テキスト | ${Number(d.deletedTempFiles ?? 0)} 件 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:576` |
| Web UI | テキスト | 手動 GC の実行に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:583` |
| Web UI | ボタン | 手動 GC を実行中... | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:597` |
| Web UI | ボタン | 手動 GC を実行 | `src/JinraiFTPD.Management.Api/wwwroot/js/vfs-acl-quotas.js:611` |
| Desktop UI | メッセージ | 接続テストに失敗しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Vfs.cs:134`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:370` |
| Desktop UI | メッセージ | 接続テスト結果の解析に失敗しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Vfs.cs:158` |
| Desktop UI | メッセージ | サーバーのドライブ一覧 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.FolderBrowser.cs:81` |
| Desktop UI | メッセージ | (未選択) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.FolderBrowser.cs:88` |
| Desktop UI | メッセージ | 利用可能なドライブが見つかりませんでした。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.FolderBrowser.cs:98` |
| Desktop UI | メッセージ | サブフォルダがありません(現在のフォルダを追加する場合は「追加」を押してください) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.FolderBrowser.cs:99` |
| Desktop UI | メッセージ | フォルダ一覧の取得に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.FolderBrowser.cs:175` |
| Desktop UI | メッセージ | Webroot パスを設定しました: {AcmeWebrootPath} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.FolderBrowser.cs:284` |
| Desktop UI | メッセージ | 配置先フォルダを設定しました: {AcmeHookDeployDirectory} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.FolderBrowser.cs:292` |
| Desktop UI | メッセージ | すでに追加済みのパスです。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.FolderBrowser.cs:312`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:294` |
| Desktop UI | メッセージ | 物理パスを追加しました: {result.NormalizedAddedPath} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.FolderBrowser.cs:313` |
| Desktop UI | メッセージ | ドライブ一覧 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.FolderBrowser.cs:338` |
| Desktop UI | ラベル | ACL 追加 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:145`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:148` |
| Desktop UI | ラベル | ACL 編集 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:145` |
| Desktop UI | ラベル | ACL 更新 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:148` |
| Desktop UI | メッセージ | 仮想パス '{PendingDeleteAcl.VirtualPathPrefix}' の対象 '{PendingDeleteAcl.PrincipalLabel}' の ACL を削除しますか？ | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:174` |
| Desktop UI | メッセージ | 接続テストに成功しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:364` |
| Desktop UI | メッセージ | 仮想パス設定を保存しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:409`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:410` |
| Desktop UI | メッセージ | 仮想パス設定の保存に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:416` |
| Desktop UI | メッセージ | 仮想パスを削除しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:440`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:441` |
| Desktop UI | メッセージ | 仮想パスの削除に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:447` |
| Desktop UI | メッセージ | 仮想パスを入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:503` |
| Desktop UI | メッセージ | S3 バケット名 (Bucket) を入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:510` |
| Desktop UI | メッセージ | 物理パスと仮想パスを入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:516` |
| Desktop UI | メッセージ | 仮想パスの作成に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:552` |
| Desktop UI | メッセージ | 仮想パス {created.VirtualPath} を作成しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:559` |
| Desktop UI | メッセージ | [ユーザー] {u.Username} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:599`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:600` |
| Desktop UI | メッセージ | [グループ] {g.Name} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:605`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:606` |
| Desktop UI | ラベル | ユーザー | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:633` |
| Desktop UI | ラベル | グループ | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:633` |
| Desktop UI | メッセージ | ACL 設定を {Acls.Count} 件読み込みました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:647` |
| Desktop UI | メッセージ | 対象仮想パスは "/" から始まる有効なパスを指定してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:713` |
| Desktop UI | メッセージ | 対象ユーザー・グループを選択してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:718` |
| Desktop UI | メッセージ | ACL 設定の保存に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:750` |
| Desktop UI | メッセージ | ACL ルールを追加しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:762` |
| Desktop UI | メッセージ | ACL ルールを更新しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:762` |
| Desktop UI | メッセージ | ACL ルールの削除に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:803` |
| Desktop UI | メッセージ | ACL ルールを削除しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Vfs.cs:815` |
| Desktop UI | メッセージ | ローカルディスク | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.VfsStorage.cs:41`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.VfsStorage.cs:133` |
| Desktop UI | メッセージ | サーバー上のローカルまたはマウント済みディレクトリ | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.VfsStorage.cs:41`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.VfsStorage.cs:133` |
| Desktop UI | メッセージ | モジュール既定値を使用 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.VfsStorage.cs:53` |
| Desktop UI | メッセージ | Path-Style を強制 (MinIO / 互換向け) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.VfsStorage.cs:54` |
| Desktop UI | テキスト | 登録済み仮想パス | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1130` |
| Desktop UI | ボタン | 追加 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1151`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5608` |
| Desktop UI | ボタン | 削除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1152`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1476` |
| Desktop UI | ボタン | 更新 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1153`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5524` |
| Desktop UI | テキスト | 選択中の仮想パス詳細設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1161` |
| Desktop UI | テキスト | ストレージプロバイダ: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1168`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1320` |
| Desktop UI | テキスト | S3 モジュールが無効です。モジュール管理で有効化してサーバーを再起動してください。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1179` |
| Desktop UI | テキスト | 物理的なパス(; 区切りで複数指定可): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1185` |
| Desktop UI | プレースホルダー | 例: D:\document;E:\document;G:\wordfile\docs | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1187` |
| Desktop UI | ツールチップ | サーバー上のフォルダを参照して追加 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1192`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1335` |
| Desktop UI | テキスト | S3 互換ストレージ設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1205` |
| Desktop UI | テキスト | Bucket (必須): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1207` |
| Desktop UI | プレースホルダー | 例: my-ftp-bucket | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1208` |
| Desktop UI | テキスト | Prefix (任意): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1210` |
| Desktop UI | プレースホルダー | 例: ftp/team-a | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1211` |
| Desktop UI | テキスト | Endpoint (任意): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1213` |
| Desktop UI | プレースホルダー | 空欄時は S3 モジュール既定値を使用 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1214`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1217`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1220` |
| Desktop UI | テキスト | Region (任意): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1216` |
| Desktop UI | テキスト | AccessKeyId (任意): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1219` |
| Desktop UI | テキスト | SecretAccessKey: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1222` |
| Desktop UI | テキスト | 設定済み(変更時のみ入力) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1226` |
| Desktop UI | ラベル | シークレットをクリア(モジュール既定値を使用) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1228` |
| Desktop UI | プレースホルダー | 変更する場合のみ新しいシークレットを入力 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1236` |
| Desktop UI | テキスト | ForcePathStyle: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1239` |
| Desktop UI | プレースホルダー | 仮想的なパス (/document) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1248` |
| Desktop UI | ラベル | 読み取り専用 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1249` |
| Desktop UI | ラベル | 有効 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1250` |
| Desktop UI | プレースホルダー | オーナーユーザー | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1253`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1355` |
| Desktop UI | プレースホルダー | オーナーグループ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1260`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1362` |
| Desktop UI | テキスト | 基本アクセス権(個別 ACL 未設定時に適用): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1269` |
| Desktop UI | テキスト | 区分 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1271`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1371` |
| Desktop UI | テキスト | 読み取り | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1272`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1372` |
| Desktop UI | テキスト | 書き込み | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1273`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1373` |
| Desktop UI | テキスト | 削除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1274`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1374` |
| Desktop UI | テキスト | リスト | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1275`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1375` |
| Desktop UI | テキスト | オーナー | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1277`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1377` |
| Desktop UI | テキスト | 同じグループからのユーザー | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1283` |
| Desktop UI | テキスト | 他のグループからのユーザー | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1289` |
| Desktop UI | テキスト | DISK QUOTA (KB): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1297` |
| Desktop UI | テキスト | DL (KB/s): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1299` |
| Desktop UI | テキスト | UL (KB/s): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1301` |
| Desktop UI | ラベル | 読み取りフラグは CWD と LIST も強制する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1304` |
| Desktop UI | ボタン | 接続テスト | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1306` |
| Desktop UI | ボタン | 保存 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1307` |
| Desktop UI | テキスト | 仮想パス追加ウィザード (Step {0} / 2) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1316` |
| Desktop UI | テキスト | Step 1: ストレージプロバイダと対象パス・バケットの指定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1318` |
| Desktop UI | テキスト | S3 互換ストレージを追加するにはモジュール管理で有効化してください。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1324` |
| Desktop UI | プレースホルダー | 物理的なパス (例: D:\document;E:\document;G:\wordfile\docs) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1330` |
| Desktop UI | プレースホルダー | Bucket (必須・例: my-ftp-bucket) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1340` |
| Desktop UI | プレースホルダー | Prefix (任意・例: ftp/team-a) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1341` |
| Desktop UI | プレースホルダー | Endpoint (任意・空欄時はモジュール既定値を使用) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1342` |
| Desktop UI | プレースホルダー | Region (任意・空欄時はモジュール既定値を使用) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1343` |
| Desktop UI | プレースホルダー | AccessKeyId (任意・空欄時はモジュール既定値を使用) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1344` |
| Desktop UI | プレースホルダー | SecretAccessKey (任意・空欄時はモジュール既定値を使用) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1345` |
| Desktop UI | プレースホルダー | 仮想的なパス (例: /document) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1350` |
| Desktop UI | テキスト | Step 2: オーナーおよび基本アクセス権の設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1353` |
| Desktop UI | テキスト | 同じグループから | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1383` |
| Desktop UI | テキスト | 他のグループから | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1389` |
| Desktop UI | ボタン | キャンセル | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1397`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1440`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1447`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5607` |
| Desktop UI | ボタン | < 戻る | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1398` |
| Desktop UI | ボタン | 次へ > | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1399` |
| Desktop UI | ボタン | 完了 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1400` |
| Desktop UI | 見出し | 個別ユーザー・グループ詳細 ACL 設定(基本アクセス権より優先) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1406` |
| Desktop UI | プレースホルダー | マウント候補を選択 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1416` |
| Desktop UI | プレースホルダー | 対象仮想パス (/) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1417` |
| Desktop UI | テキスト | 対象ユーザー・グループ: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1420` |
| Desktop UI | プレースホルダー | ユーザー / グループを選択 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1421` |
| Desktop UI | ラベル | Read | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1431` |
| Desktop UI | ラベル | List | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1432` |
| Desktop UI | ラベル | Write | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1433` |
| Desktop UI | ラベル | Delete | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1434` |
| Desktop UI | ラベル | Rename | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1435` |
| Desktop UI | ラベル | CreateDir | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1436` |
| Desktop UI | ボタン | ACL 一覧再読み込み | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1441` |
| Desktop UI | ボタン | はい、削除する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1446` |
| Desktop UI | テキスト | 仮想パス | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1454` |
| Desktop UI | テキスト | 対象ユーザー・グループ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1455` |
| Desktop UI | テキスト | 効果 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1456` |
| Desktop UI | テキスト | 権限マスク | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1457` |
| Desktop UI | テキスト | 操作 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1458` |
| Desktop UI | ボタン | 編集 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1470` |
| Desktop UI | 見出し | フォルダの参照 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5517` |
| Desktop UI | テキスト | ダブルクリックまたは「開く」で下位階層へ移動 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5518` |
| Desktop UI | ボタン | ⬆ 上の階層へ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5523` |
| Desktop UI | テキスト | 現在位置: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5525` |
| Desktop UI | ラベル | 開く ▸ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5577` |
| Desktop UI | テキスト | 選択中のパス: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5600` |
| バックエンド | メッセージ | 上限容量は 0 以上の数値を指定してください。 | `src/JinraiFTPD.Core/StorageSizeHelper.cs:59` |
| バックエンド | メッセージ | 指定された容量が大きすぎます。 | `src/JinraiFTPD.Core/StorageSizeHelper.cs:76`, `src/JinraiFTPD.Core/StorageSizeHelper.cs:85` |
| バックエンド | メッセージ | 無制限 | `src/JinraiFTPD.Core/StorageSizeHelper.cs:125` |
| バックエンド | メッセージ | ストレージプロバイダ '{requestedProviderType}' は登録されていないか、対応モジュールが無効化されています。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Vfs.cs:105`, `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Vfs.cs:240` |
| バックエンド | メッセージ | 対象種別 (principalType) は User または Group を指定してください。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Vfs.cs:476` |
| バックエンド | メッセージ | 有効な対象 (principalId) を選択してください。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Vfs.cs:478` |
| バックエンド | メッセージ | 上限バイト数 (maxBytes) は 0 以上を指定してください。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Vfs.cs:480` |
| バックエンド | メッセージ | 指定されたクォータ設定が見つかりません。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Vfs.cs:538` |
| バックエンド | メッセージ | 物理パスが指定されていません。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Vfs.cs:571` |
| バックエンド | メッセージ | 物理パスに制御文字が含まれています。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Vfs.cs:579` |
| バックエンド | メッセージ | 物理パスにパストラバーサル (..) は指定できません。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Vfs.cs:586` |
| バックエンド | メッセージ | 物理パス '{rawPath}' は絶対パスで指定してください。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Vfs.cs:592` |
| バックエンド | メッセージ | ドライブまたはルートパス '{root}' が存在しません。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Vfs.cs:599` |
| バックエンド | メッセージ | 物理フォルダ '{rawPath}' の作成に失敗しました: {ex.Message} | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Vfs.cs:613` |
| バックエンド | メッセージ | リクエストされたパスが不正です。 | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:52` |
| バックエンド | メッセージ | フォルダへのアクセス権限がありません。 | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:54` |
| バックエンド | メッセージ | 指定されたフォルダが見つかりません。 | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:56` |
| バックエンド | メッセージ | サーバー側フォルダの参照に失敗しました。 | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:58` |
| バックエンド | メッセージ | パスに不正な制御文字が含まれています。 | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:89` |
| バックエンド | メッセージ | フォルダへのアクセス権限がありません: {candidate} | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:111` |
| バックエンド | メッセージ | 指定されたパス形式が不正です: {candidate} | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:118` |
| バックエンド | メッセージ | 指定されたパスはフォルダではありません: {fullPath} | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:126` |
| バックエンド | メッセージ | 指定されたフォルダが見つかりません: {fullPath} | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:135` |
| バックエンド | メッセージ | フォルダへのアクセス権限がありません: {dirInfo.FullName} | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:180` |
| バックエンド | メッセージ | 指定されたフォルダが見つかりません: {dirInfo.FullName} | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:187` |
| バックエンド | メッセージ | フォルダを読み取れません ({ex.Message}): {dirInfo.FullName} | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:194` |
| バックエンド | ラベル | ルートディレクトリ (/) | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:226` |
| バックエンド | メッセージ | ローカル ディスク | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:312` |
| バックエンド | メッセージ | ネットワーク ドライブ | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:313` |
| バックエンド | メッセージ | リムーバブル ディスク | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:314` |
| バックエンド | メッセージ | 光学ドライブ | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:315` |
| バックエンド | メッセージ | RAM ディスク | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:316` |
| バックエンド | メッセージ | ドライブ | `src/JinraiFTPD.Management.Api/Services/FilesystemBrowseService.cs:317` |
| バックエンド | メッセージ | 同じ仮想パスと対象ユーザー・グループの ACL はすでに登録されています。変更する場合は一覧から「編集」を行ってください。 | `src/JinraiFTPD.Management.Api/Services/VfsAclManagementService.cs:31` |
| バックエンド | メッセージ | ストレージプロバイダ '{requestedType}' は登録されていないか、対応モジュールが無効化されています。 | `src/JinraiFTPD.Management.Api/Services/VfsAclManagementService.cs:67` |
| バックエンド | メッセージ | 接続テストに失敗しました({factory.ProviderType}): {ex.Message} | `src/JinraiFTPD.Management.Api/Services/VfsAclManagementService.cs:97` |
| バックエンド | メッセージ | 指定された ACL ルールが見つかりません。 | `src/JinraiFTPD.Management.Api/Services/VfsAclManagementService.cs:211`, `src/JinraiFTPD.Management.Api/Services/VfsAclManagementService.cs:261` |
| バックエンド | メッセージ | 対象仮想パスは "/" から始まる有効なパスを指定してください。 | `src/JinraiFTPD.Management.Api/Services/VfsAclManagementService.cs:357` |
| バックエンド | メッセージ | 対象種別は User または Group を指定してください。 | `src/JinraiFTPD.Management.Api/Services/VfsAclManagementService.cs:369` |
| バックエンド | メッセージ | 対象ユーザー・グループを選択してください。 | `src/JinraiFTPD.Management.Api/Services/VfsAclManagementService.cs:374` |
| バックエンド | メッセージ | 効果は Allow または Deny を指定してください。 | `src/JinraiFTPD.Management.Api/Services/VfsAclManagementService.cs:386` |
| バックエンド | メッセージ | 権限マスクは 0〜63 の範囲で指定してください。 | `src/JinraiFTPD.Management.Api/Services/VfsAclManagementService.cs:391` |

### ファイル保持ポリシー (252)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | ファイル保持ポリシー (自動アーカイブ・手動削除) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1037` |
| Web UI | ボタン | 一覧更新 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1039` |
| Web UI | ボタン | 有効アーカイブを一括実行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1040` |
| Web UI | テキスト | 定期アーカイブを有効にする (削除ポリシーは常に手動のみ) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1052` |
| Web UI | テキスト | 実行間隔 (分): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1055` |
| Web UI | テキスト | 最大処理件数/回: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1059` |
| Web UI | ボタン | スケジュール保存 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1062` |
| Web UI | 見出し | 保持ポリシーの新規作成 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1066` |
| Web UI | テキスト | ルール名 * | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1069` |
| Web UI | プレースホルダー | 例: 古いログを ZIP 退避 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1070` |
| Web UI | テキスト | 対象 VFS パス * | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1073` |
| Web UI | ラベル | -- マウント選択 -- | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1077` |
| Web UI | テキスト | 保持日数 (1〜3650 日) * | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1082` |
| Web UI | テキスト | 日時判定基準 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1086` |
| Web UI | ラベル | 最終更新日時 (UTC) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1088` |
| Web UI | ラベル | 作成日時 (UTC) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1089` |
| Web UI | テキスト | アクション | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1093` |
| Web UI | ラベル | ArchiveZip (ZIP 圧縮退避・自動実行可) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1095` |
| Web UI | ラベル | ArchiveMove (階層維持移動・自動実行可) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1096` |
| Web UI | ラベル | Delete (削除・手動実行のみ) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1097` |
| Web UI | テキスト | アーカイブ先パス (絶対物理パスまたは VFS パス) * | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1101` |
| Web UI | プレースホルダー | 例: /archive または D:\ftp-archive | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1102` |
| Web UI | テキスト | 対象ファイルパターン (カンマ区切り) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1105` |
| Web UI | プレースホルダー | *.log, *.bak | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1106` |
| Web UI | テキスト | 除外パターン (カンマ区切り・任意) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1109` |
| Web UI | プレースホルダー | *.keep, important/* | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1110` |
| Web UI | テキスト | サブディレクトリも対象にする | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1119` |
| Web UI | テキスト | 処理後に空サブディレクトリを削除する (ルート・退避先は保護) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1123` |
| Web UI | テキスト | 定期アーカイブを有効にする | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1127`, `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:78` |
| Web UI | ボタン | ポリシーを作成 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1131`, `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:91` |
| Web UI | ボタン | 編集キャンセル | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1132` |
| Web UI | 見出し | 登録済み保持ポリシー一覧 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1136` |
| Web UI | ラベル | ルール名 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1141`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:1195` |
| Web UI | ラベル | 対象パス | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1142` |
| Web UI | ラベル | 保持日数 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1143` |
| Web UI | ラベル | アクション | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1144`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:1196` |
| Web UI | ラベル | 定期実行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1145` |
| Web UI | ラベル | 操作 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1146` |
| Web UI | テキスト | 登録されている保持ポリシーはありません。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1150`, `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:217` |
| Web UI | テキスト | この操作は元に戻せません。事前に「テスト実行 (Dry-Run)」で対象ファイルを確認してください。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1157` |
| Web UI | テキスト | 対象ファイルが完全に削除されることを理解しました。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1160` |
| Web UI | ボタン | 削除を確定実行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1163` |
| Web UI | ボタン | キャンセル | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1164` |
| Web UI | 見出し | Dry-Run プレビュー結果 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1170` |
| Web UI | ボタン | 閉じる | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1171` |
| Web UI | ラベル | 相対パス | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1178` |
| Web UI | ラベル | サイズ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1179` |
| Web UI | ラベル | 基準日時 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1180` |
| Web UI | ラベル | 予定アクション | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1181` |
| Web UI | 見出し | 直近の実行履歴 (最新 50 件) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1189` |
| Web UI | ラベル | 実行日時 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1194` |
| Web UI | ラベル | トリガー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1197` |
| Web UI | ラベル | 状態 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1198` |
| Web UI | ラベル | 件数 / 容量 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1199` |
| Web UI | ラベル | 概要 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1200` |
| Web UI | テキスト | 実行履歴はありません。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1204`, `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:301` |
| Web UI | テキスト | 有効化フラグ (※ 削除ポリシーは定期実行対象外・手動のみ) | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:77` |
| Web UI | テキスト | 保持ポリシーの新規作成 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:89` |
| Web UI | テキスト | 保持ポリシーを編集: ${p.name} | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:121` |
| Web UI | ボタン | 変更を保存 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:123` |
| Web UI | テキスト | -- マウント選択 -- | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:193` |
| Web UI | テキスト | (${m.providerType}: 未対応) | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:198` |
| Web UI | テキスト | ${p.retentionDays} 日 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:238` |
| Web UI | テキスト | Delete (手動のみ) | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:246` |
| Web UI | テキスト | ArchiveMove | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:249` |
| Web UI | テキスト | ArchiveZip | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:252` |
| Web UI | テキスト | Delete | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:258` |
| Web UI | テキスト | 対象外 (手動のみ) | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:259` |
| Web UI | テキスト | 無効 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:260` |
| Web UI | テキスト | 有効 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:260` |
| Web UI | ボタン | テスト実行 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:277` |
| Web UI | ボタン | 手動実行 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:278` |
| Web UI | ボタン | 編集 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:279` |
| Web UI | ボタン | 削除 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:280` |
| Web UI | テキスト | ${h.processedCount \|\| 0} 件 / ${formatRetentionBytes(h.reclaimedBytes)} | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:319` |
| Web UI | メッセージ | スケジュール設定の保存に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:345` |
| Web UI | テキスト | 定期アーカイブ設定を保存しました。${checkIntervalMinutes} 分間隔・上限 ${maxFilesPerRun} 件で実行されます。削除ポリシーは常に手動のみです。 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:349` |
| Web UI | テキスト | 定期アーカイブ設定を無効として保存しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:350` |
| Web UI | メッセージ | 保持ポリシーの保存に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:387` |
| Web UI | テキスト | 保持ポリシーを作成しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:390` |
| Web UI | テキスト | 保持ポリシーを更新しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:390` |
| Web UI | ダイアログ | 保持ポリシー「${policy.name}」の定義を削除しますか？(実ファイルは削除されません) | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:405` |
| Web UI | メッセージ | 保持ポリシーの削除に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:412` |
| Web UI | テキスト | 保持ポリシー「${policy.name}」を削除しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:416` |
| Web UI | メッセージ | テスト実行 (Dry-Run) に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:436` |
| Web UI | テキスト | テスト実行完了: ${r.data.summaryMessage} | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:440` |
| Web UI | テキスト | Dry-Run プレビュー: ${result.policyName \|\| '-'} | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:457` |
| Web UI | テキスト | 対象となるファイルはありません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:466` |
| Web UI | テキスト | td | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:472` |
| Web UI | テキスト | 手動削除の最終確認: 「${policy.name}」 (${policy.targetVirtualPath}) | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:504` |
| Web UI | メッセージ | 保持ポリシーの実行に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:560` |
| Web UI | テキスト | 実行を完了しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:563` |
| Web UI | メッセージ | アーカイブ一括実行に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:582` |
| Web UI | テキスト | 有効なアーカイブポリシーを一括実行しました。${r.data.length} 件を評価しました。削除ポリシーは常に対象外です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/retention.js:585` |
| Desktop UI | メッセージ | 保持ポリシースケジュール設定の取得に失敗しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Retention.cs:21` |
| Desktop UI | メッセージ | 保持ポリシースケジュール設定の保存に失敗しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Retention.cs:32` |
| Desktop UI | メッセージ | 保持ポリシー一覧の取得に失敗しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Retention.cs:40` |
| Desktop UI | メッセージ | 保持ポリシーの作成に失敗しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Retention.cs:51` |
| Desktop UI | メッセージ | 保持ポリシーの更新に失敗しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Retention.cs:63` |
| Desktop UI | メッセージ | 保持ポリシーの削除に失敗しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Retention.cs:71`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:373` |
| Desktop UI | メッセージ | 保持ポリシーのテスト実行 (Dry-Run) に失敗しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Retention.cs:79` |
| Desktop UI | メッセージ | 保持ポリシーの手動実行に失敗しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Retention.cs:91` |
| Desktop UI | メッセージ | アーカイブ一括実行に失敗しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Retention.cs:102`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:460` |
| Desktop UI | メッセージ | 保持ポリシー実行履歴の取得に失敗しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Retention.cs:110` |
| Desktop UI | ラベル | 保持ポリシーの新規作成 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:90`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:345` |
| Desktop UI | ラベル | ポリシーを作成 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:93`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:346` |
| Desktop UI | メッセージ | {r.ProcessedCount} 件 / {FormatBytes(r.ReclaimedBytes)} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:233` |
| Desktop UI | メッセージ | スケジュール設定の保存に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:257` |
| Desktop UI | メッセージ | 定期アーカイブ設定を保存しました。{saved.CheckIntervalMinutes} 分間隔・上限 {saved.MaxFilesPerRun} 件で実行されます。削除ポリシーは常に手動のみです。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:265` |
| Desktop UI | メッセージ | 定期アーカイブ設定を無効として保存しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:266` |
| Desktop UI | メッセージ | 保持ポリシーの保存に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:304` |
| Desktop UI | メッセージ | 保持ポリシーを更新しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:308` |
| Desktop UI | メッセージ | 保持ポリシーを作成しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:308` |
| Desktop UI | ラベル | 保持ポリシーを編集: {p.Name} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:325` |
| Desktop UI | ラベル | 変更を保存 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:326` |
| Desktop UI | メッセージ | 保持ポリシー「{row.Policy.Name}」を削除しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:378` |
| Desktop UI | メッセージ | テスト実行 (Dry-Run) に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:400` |
| Desktop UI | メッセージ | 有効なアーカイブポリシーを一括実行しました。{results.Count} 件を評価しました。削除ポリシーは常に対象外です。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:464` |
| Desktop UI | メッセージ | 保持ポリシーの実行に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:491` |
| Desktop UI | ラベル | Dry-Run プレビュー: {res.PolicyName} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:506` |
| Desktop UI | ラベル | Delete (手動のみ) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:526` |
| Desktop UI | メッセージ | 無効 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:530` |
| Desktop UI | メッセージ | 有効 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:530` |
| Desktop UI | メッセージ | 対象外 (手動のみ) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:530` |
| Desktop UI | メッセージ | {p.RetentionDays} 日 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Retention.cs:531` |
| Desktop UI | 見出し | ファイル保持ポリシー (自動アーカイブ・手動削除) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1630` |
| Desktop UI | ボタン | 一覧更新 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1631` |
| Desktop UI | ボタン | 有効アーカイブを一括実行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1632` |
| Desktop UI | テキスト | ファイルの自動削除は一切行いません。定期実行・一括実行の対象は ArchiveMove / ArchiveZip のみです。Delete ポリシーは個別手動実行かつ確認チェック時のみ実行できます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1634` |
| Desktop UI | ラベル | 定期アーカイブを有効にする (削除ポリシーは常に手動のみ) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1649` |
| Desktop UI | テキスト | 間隔(分): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1654` |
| Desktop UI | テキスト | 最大件数/回: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1658` |
| Desktop UI | ボタン | スケジュール保存 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1661` |
| Desktop UI | テキスト | ルール名 * | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1671` |
| Desktop UI | プレースホルダー | 例: 古いログを ZIP 退避 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1672` |
| Desktop UI | テキスト | 対象 VFS パス * | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1675` |
| Desktop UI | プレースホルダー | マウント選択 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1678` |
| Desktop UI | テキスト | 保持日数 (1〜3650 日) * | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1689` |
| Desktop UI | テキスト | 日時判定基準 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1693` |
| Desktop UI | テキスト | アクション | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1698`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1741` |
| Desktop UI | テキスト | アーカイブ先パス (絶対物理パス / VFS パス) * | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1702` |
| Desktop UI | プレースホルダー | 例: /archive または D:\ftp-archive | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1703` |
| Desktop UI | テキスト | 対象ファイルパターン (カンマ区切り) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1707` |
| Desktop UI | プレースホルダー | *.log, *.bak | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1708` |
| Desktop UI | テキスト | 除外パターン (カンマ区切り・任意) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1711` |
| Desktop UI | プレースホルダー | *.keep, important/* | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1712` |
| Desktop UI | テキスト | 注意: 削除 (Delete) は自動実行・一括実行されず、個別手動実行かつ確認時のみ実行されます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1717` |
| Desktop UI | ラベル | サブディレクトリも対象にする | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1721` |
| Desktop UI | ラベル | 空サブディレクトリを削除する (ルート・退避先保護) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1722` |
| Desktop UI | ラベル | 定期アーカイブを有効にする | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1723` |
| Desktop UI | ボタン | 編集キャンセル | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1727` |
| Desktop UI | テキスト | 登録済み保持ポリシー一覧 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1733` |
| Desktop UI | テキスト | ルール名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1738` |
| Desktop UI | テキスト | 対象パス | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1739` |
| Desktop UI | テキスト | 保持日数 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1740` |
| Desktop UI | テキスト | 定期実行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1742` |
| Desktop UI | テキスト | 操作 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1743` |
| Desktop UI | ボタン | テスト | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1760` |
| Desktop UI | ボタン | 実行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1761` |
| Desktop UI | ボタン | 編集 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1762` |
| Desktop UI | ボタン | 削除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1763` |
| Desktop UI | テキスト | 登録されている保持ポリシーはありません。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1771` |
| Desktop UI | テキスト | 手動削除の最終確認: 「{0}」 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1778` |
| Desktop UI | テキスト | この操作は元に戻せません。事前にテスト実行 (Dry-Run) で対象ファイルを確認してください。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1779` |
| Desktop UI | ラベル | 対象ファイルが完全に削除されることを理解しました | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1780` |
| Desktop UI | ボタン | 削除を確定実行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1782` |
| Desktop UI | ボタン | キャンセル | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1783` |
| Desktop UI | ボタン | 閉じる | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1793` |
| Desktop UI | テキスト | 直近の実行履歴 (最新 50 件) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1814` |
| Desktop UI | テキスト | 実行履歴はありません。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1836` |
| バックエンド | メッセージ | 不正な物理パスが指定されたため拒否しました。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:82` |
| バックエンド | メッセージ | JinraiFTPD 自身の保護ディレクトリまたはその配下 ('{protectedNorm}') は操作できません。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:124` |
| バックエンド | メッセージ | JinraiFTPD 自身の保護ディレクトリ ('{protectedNorm}') を包含する親ディレクトリ ('{normalized}') は操作できません。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:130` |
| バックエンド | メッセージ | ドライブルート ('{normalized}') は安全ガードにより操作できません。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:148` |
| バックエンド | メッセージ | UNC ルート ('{normalized}') は安全ガードにより操作できません。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:154` |
| バックエンド | メッセージ | OS システム重要ディレクトリまたはその配下 ('{sysNorm}') は安全ガードにより操作できません。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:183` |
| バックエンド | メッセージ | OS 共有データルート直下 ('{appDataNorm}') は安全ガードにより操作できません。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:193` |
| バックエンド | メッセージ | OS システム重要ディレクトリまたはその配下 ('{blocked}') は安全ガードにより操作できません。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:205`, `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:252` |
| バックエンド | メッセージ | システム重要ルート直下 ('{blocked}') は安全ガードにより操作できません。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:215` |
| バックエンド | メッセージ | 一時ディレクトリルート直下 ('{tempNorm}') は安全ガードにより操作できません。配下の専用サブディレクトリを指定してください。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:226`, `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:272` |
| バックエンド | メッセージ | ファイルシステムルート ('/') は安全ガードにより操作できません。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:243` |
| バックエンド | メッセージ | システム重要ルート直下 ('{exact}') は安全ガードにより操作できません。配下の専用データディレクトリを指定してください。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:262` |
| バックエンド | メッセージ | パスが空のため拒否しました。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:290` |
| バックエンド | メッセージ | パスに制御文字が含まれているため拒否しました。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:299` |
| バックエンド | メッセージ | パスにパストラバーサル '..' が含まれているため拒否しました。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:306` |
| バックエンド | メッセージ | Windows デバイスパス・拡張プレフィックス ('\\?\', '\\.\') は安全ガードにより拒否しました。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:319` |
| バックエンド | メッセージ | Windows の絶対物理パスまたは UNC パスではないため拒否しました。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:330` |
| バックエンド | メッセージ | 物理パスの正規化に失敗したため拒否しました。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:342`, `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:385` |
| バックエンド | メッセージ | Linux / Unix パスにバックスラッシュ '\' を含めることはできません。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:367` |
| バックエンド | メッセージ | Linux / Unix の絶対パス ('/' 始まり) ではないため拒否しました。 | `src/JinraiFTPD.Core/RetentionPathSafetyGuard.cs:373` |
| バックエンド | メッセージ | リクエスト JSON の形式が不正です。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Retention.cs:158`, `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Retention.cs:192` |
| バックエンド | メッセージ | 対象が見つかりません。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Retention.cs:224` |
| バックエンド | メッセージ | 処理が競合しています。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Retention.cs:225` |
| バックエンド | メッセージ | リクエストが不正です。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Retention.cs:226` |
| バックエンド | メッセージ | 実行間隔は {VfsRetentionSchedulerSettings.MinIntervalMinutes}〜{VfsRetentionSchedulerSettings.MaxIntervalMinutes} 分の範囲で指定してください。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:110` |
| バックエンド | メッセージ | 1 回の最大処理件数は {VfsRetentionSchedulerSettings.MinMaxFilesPerRun}〜{VfsRetentionSchedulerSettings.MaxMaxFilesPerRun} 件の範囲で指定してください。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:118` |
| バックエンド | メッセージ | 指定された保持ポリシーが見つかりません。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:271`, `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:329`, `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:418` |
| バックエンド | メッセージ | 別の保持ポリシー処理が実行中です。完了後に再試行してください。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:404`, `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:475` |
| バックエンド | メッセージ | 自動削除禁止ガードにより、削除ポリシーの定期・一括実行をスキップしました。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:430` |
| バックエンド | ダイアログ | 削除アクションの本番実行には明示的な確認フラグ (confirmDelete: true) が必須です。事前にテスト実行 (Dry-Run) で対象ファイルを確認してください。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:440` |
| バックエンド | メッセージ | 自動削除禁止ガードにより、削除ポリシーは定期・一括実行から除外されました。削除は手動実行のみ可能です。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:503` |
| バックエンド | メッセージ | 対象マウントの解決に失敗しました。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:571` |
| バックエンド | メッセージ | マウント '{mount.VirtualPath}' は読み取り専用のためスキップしました。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:577` |
| バックエンド | メッセージ | 安全ガードにより実行を拒否しました: {targetSafetyErr} | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:593` |
| バックエンド | メッセージ | 対象ディレクトリが存在しないためスキップしました: {targetRootFull} | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:598` |
| バックエンド | メッセージ | アーカイブ先ディレクトリを解決できませんでした。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:607` |
| バックエンド | メッセージ | 安全ガードによりアーカイブ先への実行を拒否しました: {destSafetyErr} | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:620` |
| バックエンド | メッセージ | アーカイブ先と対象ディレクトリが同一のため実行を中止しました。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:625` |
| バックエンド | メッセージ | テスト実行完了: 対象 {matchedFiles.Count} 件 (上限 {maxFilesPerRun} 件に到達)・見込み対象容量 {reclaimedBytes:N0} バイト (変更なし) | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:785` |
| バックエンド | メッセージ | テスト実行完了: 対象 {matchedFiles.Count} 件・見込み対象容量 {reclaimedBytes:N0} バイト (変更なし) | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:786` |
| バックエンド | メッセージ | {policy.Action} 完了: 処理 {processed} 件 / スキップ {skipped} 件 / エラー {errors} 件 / 空ディレクトリ削除 {removedDirs} 件 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:966` |
| バックエンド | メッセージ | {policy.Action} 完了: 処理 {processed} 件 / スキップ {skipped} 件 / エラー {errors} 件 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:967` |
| バックエンド | メッセージ | (上限 {maxFilesPerRun} 件に到達) | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:970` |
| バックエンド | メッセージ | ルール名は 1〜128 文字で入力してください。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1141` |
| バックエンド | メッセージ | 対象 VFS 仮想パスが不正です。'/' 始まりの仮想パスを指定してください。ドライブ文字 ':'・バックスラッシュ '\'・'..'・制御文字は使用できません。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1147` |
| バックエンド | メッセージ | アクションは Delete / ArchiveMove / ArchiveZip のいずれかを指定してください。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1153` |
| バックエンド | メッセージ | 判定基準は LastWriteTimeUtc または CreationTimeUtc を指定してください。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1159` |
| バックエンド | メッセージ | 保持日数は {VfsRetentionSchedulerSettings.MinRetentionDays}〜{VfsRetentionSchedulerSettings.MaxRetentionDays} 日の範囲で指定してください。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1164` |
| バックエンド | メッセージ | 対象パスは安全ガードにより設定できません: {targetSafetyErr} | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1179` |
| バックエンド | メッセージ | アーカイブアクション(ArchiveMove / ArchiveZip)ではアーカイブ先パスが必須です。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1186` |
| バックエンド | メッセージ | アーカイブ先パスにパストラバーサル '..' や制御文字を含めることはできません。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1191`, `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1320` |
| バックエンド | メッセージ | アーカイブ先パスに対象ディレクトリ自身を指定することはできません。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1196` |
| バックエンド | メッセージ | アーカイブ先パスは安全ガードにより設定できません: {destSafetyErr} | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1211` |
| バックエンド | メッセージ | アーカイブ先パスが対象ディレクトリと同一物理パスを指しているため保存できません。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1216` |
| バックエンド | メッセージ | 対象 VFS 仮想パスが不正です。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1241` |
| バックエンド | メッセージ | 対象仮想パス '{normalizedTarget}' に対応する有効な VFS マウントが見つかりません。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1268` |
| バックエンド | メッセージ | マウント '{bestMount.VirtualPath}' のストレージ種別 ({providerType}) は保持ポリシー実行に未対応のためスキップしました。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1274` |
| バックエンド | メッセージ | マウント '{bestMount.VirtualPath}' に物理パスが設定されていません。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1280` |
| バックエンド | メッセージ | 解決対象の相対パスに不正な文字またはルート指定が含まれているため拒否しました。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1293` |
| バックエンド | メッセージ | 解決された物理パスがマウントルート外を指しているため拒否しました。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1302` |
| バックエンド | メッセージ | アーカイブ先パスが未指定です。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1314` |
| バックエンド | メッセージ | アーカイブ先の VFS パス '{trimmed}' を解決できませんでした。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1344` |
| バックエンド | メッセージ | アーカイブ先パスは絶対物理パスまたは '/' で始まる VFS 仮想パスを指定してください。 | `src/JinraiFTPD.Management.Api/Services/VfsRetentionService.cs:1350` |

### ストレージ管理 (77)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | ストレージ管理 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:955` |
| Web UI | ボタン | 一覧更新 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:956` |
| Web UI | ラベル | User(FTP ユーザー) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:963` |
| Web UI | ラベル | Group(FTP グループ) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:964` |
| Web UI | ラベル | MB | `src/JinraiFTPD.Management.Api/wwwroot/index.html:979` |
| Web UI | ラベル | GB | `src/JinraiFTPD.Management.Api/wwwroot/index.html:980` |
| Web UI | ラベル | TB | `src/JinraiFTPD.Management.Api/wwwroot/index.html:981` |
| Web UI | テキスト | プリセット: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:983` |
| Web UI | ボタン | 100 MB | `src/JinraiFTPD.Management.Api/wwwroot/index.html:985` |
| Web UI | ボタン | 1 GB | `src/JinraiFTPD.Management.Api/wwwroot/index.html:986` |
| Web UI | ボタン | 10 GB | `src/JinraiFTPD.Management.Api/wwwroot/index.html:987` |
| Web UI | ボタン | 100 GB | `src/JinraiFTPD.Management.Api/wwwroot/index.html:988` |
| Web UI | ボタン | クォータを保存 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:990` |
| Web UI | 見出し | 登録済みクォータ一覧 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:994` |
| Web UI | ラベル | 対象種別 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:999` |
| Web UI | ラベル | 対象名 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1000` |
| Web UI | ラベル | 上限容量 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1001` |
| Web UI | ラベル | 現在使用量・使用率 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1002` |
| Web UI | ラベル | 更新日時 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1003` |
| Web UI | ラベル | 操作 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1004` |
| Web UI | テキスト | 設定されているクォータはありません。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1008` |
| Web UI | 見出し | 一時ファイル手動 GC | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1016` |
| Web UI | ボタン | 手動 GC を実行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1017` |
| Web UI | テキスト | 実行日時: - | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1025` |
| Web UI | テキスト | 0 件 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1028` |
| Web UI | テキスト | 削除ファイル数: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1028` |
| Web UI | テキスト | 0 B | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1029` |
| Web UI | テキスト | 解放された容量: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1029` |
| Desktop UI | ラベル | 手動 GC を実行中... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:110` |
| Desktop UI | ラベル | 手動 GC を実行 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:110` |
| Desktop UI | メッセージ | 0 件 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:134`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:319` |
| Desktop UI | メッセージ | クォータ設定を {QuotaRows.Count} 件読み込みました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:180` |
| Desktop UI | メッセージ | 対象ユーザーまたはグループを選択してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:210` |
| Desktop UI | メッセージ | 上限容量の入力が不正です。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:217` |
| Desktop UI | メッセージ | クォータ設定の保存に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:227` |
| Desktop UI | メッセージ | 「{SelectedQuotaPrincipal.DisplayName}」のクォータ上限({StorageSizeHelper.FormatBytes(bytes, true)})を保存しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:231` |
| Desktop UI | メッセージ | 対象「{row.PrincipalDisplayName}」を編集フォームへ読み込みました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:252` |
| Desktop UI | メッセージ | クォータ設定の削除に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:289` |
| Desktop UI | メッセージ | 「{target.PrincipalDisplayName}」のクォータ設定を削除しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:293` |
| Desktop UI | ラベル | エラー | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:313` |
| Desktop UI | メッセージ | 手動 GC の実行に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:321` |
| Desktop UI | メッセージ | 手動 GC 完了: 削除 {res.DeletedTempFiles} 件 / 解放 {StorageSizeHelper.FormatBytes(res.FreedBytes)} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:328` |
| Desktop UI | メッセージ | 未登録 ({q.PrincipalId.ToString("D")[..8]}...) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:422`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:423` |
| Desktop UI | ラベル | 成功 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:460` |
| Desktop UI | メッセージ | {res.DeletedTempFiles} 件 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Quotas.cs:466` |
| Desktop UI | 見出し | ストレージ管理 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1501` |
| Desktop UI | ボタン | 一覧更新 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1502` |
| Desktop UI | テキスト | 対象種別: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1513` |
| Desktop UI | テキスト | 対象選択: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1517` |
| Desktop UI | ラベル | 無制限 (0) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1526` |
| Desktop UI | テキスト | 上限容量: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1530` |
| Desktop UI | テキスト | プリセット: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1535` |
| Desktop UI | ボタン | 100 MB | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1536` |
| Desktop UI | ボタン | 1 GB | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1537` |
| Desktop UI | ボタン | 10 GB | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1538` |
| Desktop UI | ボタン | 100 GB | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1539` |
| Desktop UI | ボタン | クォータを保存 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1541` |
| Desktop UI | ダイアログ | 「{0}」のクォータ設定を削除しますか？ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1548` |
| Desktop UI | ボタン | 削除を実行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1549` |
| Desktop UI | ボタン | キャンセル | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1550` |
| Desktop UI | テキスト | 登録済みクォータ一覧 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1554` |
| Desktop UI | テキスト | 対象種別 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1559` |
| Desktop UI | テキスト | 対象名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1560` |
| Desktop UI | テキスト | 上限容量 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1561` |
| Desktop UI | テキスト | 現在使用量・使用率 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1562` |
| Desktop UI | テキスト | 更新日時 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1563` |
| Desktop UI | テキスト | 操作 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1564` |
| Desktop UI | ボタン | 編集 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1584` |
| Desktop UI | ボタン | 削除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1585` |
| Desktop UI | テキスト | 設定されているクォータはありません。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1593` |
| Desktop UI | 見出し | 一時ファイル手動 GC | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1603` |
| Desktop UI | テキスト | アップロード中断などで残留した一時ファイルをスキャンし、不要ファイルを解放します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1606` |
| Desktop UI | テキスト | 実行日時: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1614` |
| Desktop UI | テキスト | 削除ファイル数: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1617` |
| Desktop UI | テキスト | 解放された容量: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1618` |

### サーバー設定 1 (70)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | 1. 基本ネットワーク・ポート・TLS・IP チェック設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1219` |
| Web UI | ラベル | サーバー待受プロトコル: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1223` |
| Web UI | テキスト | IPv4 & IPv6 両方(既定) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1225` |
| Web UI | テキスト | IPv4 のみ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1226` |
| Web UI | テキスト | IPv6 のみ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1227` |
| Web UI | テキスト | IPv4 待受 IP | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1231` |
| Web UI | テキスト | 全て (0.0.0.0) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1233` |
| Web UI | テキスト | ループバック (127.0.0.1) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1234` |
| Web UI | テキスト | カスタム | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1235`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:1252` |
| Web UI | プレースホルダー | 例: 192.168.1.10 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1238` |
| Web UI | ラベル | -- サーバー保有 IP から選択 -- | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1241`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:1258` |
| Web UI | テキスト | IPv6 待受 IP | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1248` |
| Web UI | テキスト | 全て (::) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1250` |
| Web UI | テキスト | ループバック (::1) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1251` |
| Web UI | プレースホルダー | 例: 2001:db8::1 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1255` |
| Web UI | ラベル | サーバー表示名 / Welcome バナー名: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1265` |
| Web UI | ラベル | TLS バージョンポリシー: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1269` |
| Web UI | ラベル | TLS 1.2 / 1.3 (推奨) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1271` |
| Web UI | ラベル | TLS 1.3 のみ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1272` |
| Web UI | ラベル | PASV 外部公開 IP: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1276` |
| Web UI | プレースホルダー | 自動判定時は空欄 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1277` |
| Web UI | テキスト | IP オート設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1278` |
| Web UI | テキスト | Explicit FTPS 有効化 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1283` |
| Web UI | テキスト | Implicit FTPS 有効化 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1287` |
| Web UI | テキスト | 平文 FTP 許可 (非推奨) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1291` |
| Web UI | テキスト | PROT P 必須 (データチャネル TLS) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1295` |
| Web UI | テキスト | 接続中(厳格) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1299` |
| Web UI | テキスト | ログイン後 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1300` |
| Web UI | テキスト | チェックしない | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1301` |
| Web UI | ラベル | 無限 (0秒 / 既定) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1306` |
| Web UI | ラベル | 30秒 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1307` |
| Web UI | ラベル | 1分 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1308` |
| Web UI | ラベル | 5分 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1309` |
| Web UI | ラベル | 10分 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1310` |
| Web UI | ラベル | 30分 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1311` |
| Web UI | ラベル | 60分 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1312` |
| Web UI | ラベル | 任意の分数指定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1313` |
| Desktop UI | 見出し | 1. 基本ネットワーク・ポート・TLS・IP チェック設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1852` |
| Desktop UI | テキスト | サーバー待受プロトコル: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1857` |
| Desktop UI | ラベル | IPv4 & IPv6 両方(既定) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1859` |
| Desktop UI | ラベル | IPv4 のみ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1860` |
| Desktop UI | ラベル | IPv6 のみ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1861` |
| Desktop UI | テキスト | IPv4 待受 IP | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1866` |
| Desktop UI | ラベル | 全て (0.0.0.0) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1868` |
| Desktop UI | ラベル | ループバック (127.0.0.1) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1869` |
| Desktop UI | ラベル | カスタム | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1870`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1887` |
| Desktop UI | プレースホルダー | 例: 192.168.1.10 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1874` |
| Desktop UI | プレースホルダー | サーバー保有 IP から選択 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1875`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1892` |
| Desktop UI | テキスト | IPv6 待受 IP | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1883` |
| Desktop UI | ラベル | 全て (::) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1885` |
| Desktop UI | ラベル | ループバック (::1) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1886` |
| Desktop UI | プレースホルダー | 例: 2001:db8::1 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1891` |
| Desktop UI | テキスト | サーバー表示名 / Welcome バナー名: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1899` |
| Desktop UI | テキスト | TLS バージョンポリシー: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1901` |
| Desktop UI | テキスト | PASV 外部公開 IP (空欄時は自動判定): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1909` |
| Desktop UI | ラベル | IP オート設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1912` |
| Desktop UI | ラベル | Explicit FTPS 有効化 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1917` |
| Desktop UI | ラベル | Implicit FTPS 有効化 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1921` |
| Desktop UI | ラベル | 平文 FTP 許可 (非推奨) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1925` |
| Desktop UI | ラベル | PROT P 必須 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1929` |
| Desktop UI | テキスト | IP チェックセキュリティ: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1931` |
| Desktop UI | ラベル | 接続中(厳格) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1933` |
| Desktop UI | ラベル | ログイン後 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1934` |
| Desktop UI | ラベル | チェックしない | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1935` |
| Desktop UI | テキスト | 管理画面セッションタイムアウト: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1937` |
| Desktop UI | テキスト | 分 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1947` |

### サーバー設定 2 (27)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | 2. 接続制限・タイムアウト・プロトコル挙動オプション | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1325` |
| Web UI | テキスト | 最大通常ユーザー数: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1328` |
| Web UI | テキスト | 同一 IP 最大同時接続数 (0=無制限): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1329` |
| Web UI | テキスト | アイドル切断時間 (秒): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1335` |
| Web UI | テキスト | 全体 DL 速度制限 (KB/s, 0=無制限): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1336` |
| Web UI | テキスト | 全体 UL 速度制限 (KB/s, 0=無制限): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1337` |
| Web UI | テキスト | 隠しファイル (. 始まり) を表示する | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1340` |
| Web UI | テキスト | データ接続のクライアント IP 一致をチェックする (PASV ハイジャック防止) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1341` |
| Web UI | テキスト | ドメイン名逆引き参照を有効にする | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1342` |
| Web UI | テキスト | NOOP コマンドを無効化 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1343` |
| Web UI | テキスト | アップロードの CRC32 / ハッシュ整合性チェック | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1344` |
| Web UI | テキスト | 読み取り許可の無いファイルも一覧表示する | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1345` |
| Web UI | テキスト | ※ 匿名ユーザー(Anonymous)許可はセキュリティ不変条件に基づき無効固定です。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1346` |
| Desktop UI | 見出し | 2. 接続制限・タイムアウト・プロトコル挙動オプション | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1957` |
| Desktop UI | テキスト | 最大通常ユーザー数: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1961` |
| Desktop UI | テキスト | 同一 IP 最大同時接続数 (0=無制限): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1965` |
| Desktop UI | テキスト | PASV ポート範囲: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1969` |
| Desktop UI | テキスト | アイドル切断時間 (秒): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1975` |
| Desktop UI | テキスト | 全体 DL 速度制限 (KB/s, 0=無制限): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1979` |
| Desktop UI | テキスト | 全体 UL 速度制限 (KB/s, 0=無制限): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1983` |
| Desktop UI | ラベル | 隠しファイル (.) 始まりを表示する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1988` |
| Desktop UI | ラベル | データ接続のクライアント IP 一致をチェックする (PASV ハイジャック防止) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1989` |
| Desktop UI | ラベル | ドメイン名逆引き参照を有効にする | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1990` |
| Desktop UI | ラベル | NOOP コマンドを無効化 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1991` |
| Desktop UI | ラベル | アップロードの CRC32 / ハッシュ整合性チェック | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1992` |
| Desktop UI | ラベル | 読み取り許可の無いファイルも一覧表示する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1993` |
| Desktop UI | テキスト | ※ 匿名ユーザー(Anonymous)許可はセキュリティ不変条件により無効固定です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1994` |

### サーバー設定 3 (24)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | 3. 転送量クォータ制御 & マルチ IP 管理 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1353` |
| Web UI | テキスト | 受信量上限を有効化: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1357` |
| Web UI | テキスト | 送信量上限を有効化: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1362` |
| Web UI | テキスト | マルチ IP を使ってデータ接続を自動振り分けする | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1367` |
| Web UI | プレースホルダー | 例: 203.0.113.10 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1373` |
| Web UI | ボタン | 追加 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1374`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:1380` |
| Web UI | プレースホルダー | 例: 198.51.100.5 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1379` |
| Desktop UI | 見出し | 3. 転送量クォータ制御 & マルチ IP 管理 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2003` |
| Desktop UI | ラベル | 受信量上限を有効化 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2006` |
| Desktop UI | テキスト | 上限 MB: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2008`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2015` |
| Desktop UI | テキスト | 時間窓 (分): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2010`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2017` |
| Desktop UI | ラベル | 送信量上限を有効化 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2013` |
| Desktop UI | ラベル | マルチ IP を使ってデータ接続を自動振り分けする | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2020` |
| Desktop UI | テキスト | 追加サーバー IP リスト: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2023` |
| Desktop UI | プレースホルダー | 例: 203.0.113.10 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2025` |
| Desktop UI | ボタン | 追加 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2026`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2033` |
| Desktop UI | ボタン | 選択削除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2027`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2034` |
| Desktop UI | テキスト | 除外する IP リスト: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2030` |
| Desktop UI | プレースホルダー | 例: 198.51.100.5 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2032` |

### サーバー設定 4 (17)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | 4. ログファイル分離出力設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1389` |
| Web UI | テキスト | ファイルログ出力を有効にする | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1392` |
| Web UI | テキスト | 出力先ディレクトリ: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1393` |
| Web UI | ラベル | TRACE | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1399` |
| Web UI | ラベル | DEBUG | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1400` |
| Web UI | ラベル | INFO | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1401` |
| Web UI | ラベル | NOTICE | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1402` |
| Web UI | ラベル | WARN | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1403` |
| Web UI | ラベル | ERROR | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1404` |
| Web UI | ラベル | FATAL | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1405` |
| Web UI | テキスト | 通常ログは jinraiftpd-YYYYMMDD.log、アクセスログは jinraiftpd-access-YYYYMMDD.log、詳細デバッグログは jinraiftpd-debug-YYYYMMDD.log へ日次切替で出力されます。保持日数・GZip 圧縮・最大サイズは下部の「10. ログローテーション設定」で管理します。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1408` |
| Desktop UI | 見出し | 4. ログファイル分離出力設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2045` |
| Desktop UI | ラベル | ファイルログ出力を有効にする | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2048` |
| Desktop UI | テキスト | 出力先ディレクトリ: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2050` |
| Desktop UI | プレースホルダー | logs | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2051` |
| Desktop UI | テキスト | ファイル出力ログレベル: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2056` |
| Desktop UI | テキスト | ※ 通常ログは logs/jinraiftpd-YYYYMMDD.log、アクセスログは logs/jinraiftpd-access-YYYYMMDD.log、DEBUG/TRACE は logs/jinraiftpd-debug-YYYYMMDD.log へ出力されます。保持日数・GZip 圧縮・最大サイズは「10. ログローテーション設定」で管理します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2059` |

### サーバー設定 5 (22)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | 5. 管理画面待受設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1415` |
| Web UI | テキスト | 待受 IP アドレスモード: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1418` |
| Web UI | テキスト | ローカルホストのみ(127.0.0.1, ::1)【既定・推奨】 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1419` |
| Web UI | テキスト | すべてのアドレス(0.0.0.0) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1420` |
| Web UI | テキスト | カスタム指定(複数 IP アドレスをカンマまたは改行区切りで入力) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1421` |
| Web UI | プレースホルダー | 例: 127.0.0.1, 192.168.1.10 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1423` |
| Web UI | ラベル | 管理画面 HTTPS ポート番号(既定 8443): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1428` |
| Web UI | 見出し | 管理画面アクセス許可リスト(IP / CIDR / ホスト名) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1441` |
| Web UI | プレースホルダー | 1行に1エントリを入力 例: 192.168.1.0/24 192.168.1.50 admin-pc.local | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1452` |
| Desktop UI | 見出し | 5. 管理画面待受設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2068` |
| Desktop UI | テキスト | 待受 IP アドレスモード: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2071` |
| Desktop UI | ラベル | ローカルホストのみ(127.0.0.1, ::1)【既定・推奨】 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2072` |
| Desktop UI | ラベル | すべてのアドレス(0.0.0.0) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2073` |
| Desktop UI | ラベル | カスタム指定(複数 IP アドレスをカンマまたは改行区切りで入力) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2074` |
| Desktop UI | プレースホルダー | 例: 127.0.0.1, 192.168.1.10 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2075` |
| Desktop UI | テキスト | 管理画面 HTTPS ポート番号(既定 8443): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2078` |
| Desktop UI | テキスト | ※ 設定された待受アドレスまたはポートで起動時バインドに失敗した場合は、ロックアウト防止のため自動的に 127.0.0.1:8443 へフォールバックします。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2080` |
| Desktop UI | テキスト | 管理画面アクセス許可リスト(IP / CIDR / ホスト名) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2087` |
| Desktop UI | テキスト | 現在の接続元: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2088` |
| Desktop UI | ラベル | ローカルホスト(127.0.0.1 / ::1)を常に許可する(ロックアウト防止・推奨) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2089` |
| Desktop UI | テキスト | 警告: 0.0.0.0/0 または ::/0 が含まれているため、すべてのネットワークからの管理画面アクセスが許可されます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2091` |
| Desktop UI | プレースホルダー | 1行に1エントリ(例: 192.168.1.0/24 / 192.168.1.50 / admin-pc.local) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2093` |

### サーバー設定 6 (32)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | 6. アカウントロック & 管理画面多重ログイン設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1458` |
| Web UI | テキスト | 管理画面アカウントロック設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1461` |
| Web UI | テキスト | 連続失敗による管理アカウントロックを有効にする | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1462` |
| Web UI | テキスト | 回 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1463`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:1469` |
| Web UI | テキスト | 最大連続失敗回数: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1463`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:1469` |
| Web UI | テキスト | 時間 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1464`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:1470` |
| Web UI | テキスト | ロック期間: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1464`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:1470` |
| Web UI | テキスト | (0 = 無期限) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1464`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:1470` |
| Web UI | テキスト | FTPS アカウントロック設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1467` |
| Web UI | テキスト | 連続失敗による FTPS アカウントロックを有効にする | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1468` |
| Web UI | テキスト | 管理画面の多重ログイン制御 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1475` |
| Web UI | ラベル | 許可(複数端末・Web/Desktop 同時ログイン可)【既定】 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1477` |
| Web UI | ラベル | 単一セッション(後勝ち:新しいログイン時に古いセッションを自動切断) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1478` |
| Web UI | ラベル | 単一セッション(先勝ち:ログイン中は他端末からの新規ログインを拒否) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1479` |
| Desktop UI | 見出し | 6. アカウントロック & 管理画面多重ログイン設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2100` |
| Desktop UI | テキスト | 管理画面アカウントロック設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2103` |
| Desktop UI | ラベル | 連続失敗によるアカウントロックを有効にする | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2104`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2117` |
| Desktop UI | テキスト | 最大失敗回数: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2106`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2119` |
| Desktop UI | テキスト | ロック期間(時間): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2110`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2123` |
| Desktop UI | テキスト | 0=無期限 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2112`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2125` |
| Desktop UI | テキスト | FTPS アカウントロック設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2116` |
| Desktop UI | テキスト | 管理画面の多重ログイン制御: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2130` |
| Desktop UI | テキスト | 注意: タイムアウトが無限の場合、ブラウザを閉じると再ログインできなくなる可能性があります。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2139` |

### サーバー設定 7 (13)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | 7. 表示タイムゾーン設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1488` |
| Web UI | ラベル | auto (クライアントOS / ブラウザ自動) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1495` |
| Web UI | ラベル | UTC (協定世界時) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1496` |
| Web UI | ラベル | Asia/Tokyo (JST / UTC+09:00) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1497` |
| Web UI | ラベル | America/New_York (EST / EDT) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1498` |
| Web UI | ラベル | America/Los_Angeles (PST / PDT) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1499` |
| Web UI | ラベル | Europe/London (GMT / BST) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1500` |
| Web UI | ラベル | Europe/Berlin (CET / CEST) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1501` |
| Web UI | ラベル | Asia/Singapore (SGT / UTC+08:00) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1502` |
| Web UI | ラベル | Australia/Sydney (AEST / AEDT) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1503` |
| Desktop UI | 見出し | 7. 表示タイムゾーン設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2147` |
| Desktop UI | テキスト | DB 内の保存形式(UTC ISO 8601)および監査ログのハッシュ計算は変更せず、管理 UI 上の日時表示のみを指定タイムゾーンへ変換します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2148` |
| Desktop UI | テキスト | 表示タイムゾーン: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2150` |

### サーバー設定 8 (68)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | 8. イベント通知設定(Webhook / メール) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1512` |
| Web UI | テキスト | 通知トリガー選択 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1518` |
| Web UI | テキスト | TLS 証明書の自動更新失敗 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1520` |
| Web UI | テキスト | TLS 証明書の有効期限切れ警告(残日数しきい値到達) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1521` |
| Web UI | テキスト | ログイン連続失敗の検知(ブルートフォース警告) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1522` |
| Web UI | テキスト | サーバー起動・停止 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1523` |
| Web UI | テキスト | ストレージ容量・一時ファイル警告 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1524` |
| Web UI | テキスト | (既定: 300 秒 = 5 分 / 0 で無効) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1529` |
| Web UI | テキスト | Webhook 通知設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1535` |
| Web UI | テキスト | Webhook 種別: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1540` |
| Web UI | ラベル | Discord | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1542` |
| Web UI | ラベル | Slack | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1543` |
| Web UI | ラベル | 汎用 JSON | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1544` |
| Web UI | テキスト | Webhook URL: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1549` |
| Web UI | プレースホルダー | https://discord.com/api/webhooks/... | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1550` |
| Web UI | ボタン | Webhook テスト送信 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1554` |
| Web UI | テキスト | HMAC-SHA256 署名付き JSON 送信や FTP イベント個別指定など、高度なカスタム Webhook 連携を利用したい場合は、モジュール管理の「カスタム Webhook 通知」を使用してください。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1558` |
| Web UI | ボタン | カスタム Webhook 通知(モジュール管理)を開く | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1559` |
| Web UI | テキスト | メール通知設定(SMTP) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1564` |
| Web UI | テキスト | SMTP サーバー: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1569` |
| Web UI | プレースホルダー | smtp.example.com | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1570` |
| Web UI | テキスト | ポート: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1572` |
| Web UI | テキスト | 暗号化方式: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1577` |
| Web UI | ラベル | STARTTLS | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1579` |
| Web UI | ラベル | SSL/TLS(SMTPS) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1580` |
| Web UI | ラベル | なし | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1581` |
| Web UI | テキスト | 認証ユーザー名: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1586` |
| Web UI | プレースホルダー | 任意 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1587` |
| Web UI | テキスト | 認証パスワード: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1589` |
| Web UI | プレースホルダー | 変更時のみ入力 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1590` |
| Web UI | テキスト | 送信元メールアドレス(From): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1594` |
| Web UI | プレースホルダー | jinraiftpd@example.com | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1595` |
| Web UI | テキスト | 送信先メールアドレス(To: カンマ区切りで複数指定可): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1599` |
| Web UI | プレースホルダー | ops@example.com, admin@example.com | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1600` |
| Web UI | ボタン | メールテスト送信 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1604` |
| Desktop UI | 見出し | 8. イベント通知設定(Webhook / メール) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2166` |
| Desktop UI | テキスト | サーバー運用イベントを非同期バックグラウンドで Discord / Slack / 汎用 JSON Webhook および SMTP メールへ通知します。通知失敗時もサーバー本体処理は継続します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2167` |
| Desktop UI | テキスト | 通知トリガー選択 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2171` |
| Desktop UI | ラベル | TLS 証明書の自動更新失敗 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2173` |
| Desktop UI | ラベル | TLS 証明書の有効期限切れ警告(残日数しきい値到達) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2174` |
| Desktop UI | ラベル | ログイン連続失敗の検知(ブルートフォース警告) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2175` |
| Desktop UI | ラベル | サーバー起動・停止 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2176` |
| Desktop UI | ラベル | ストレージ容量・一時ファイル警告 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2177` |
| Desktop UI | テキスト | 同一イベント連続送信抑止(クールダウン): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2180` |
| Desktop UI | テキスト | 秒 (既定: 300 秒 = 5 分 / 0 で無効) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2182` |
| Desktop UI | テキスト | Webhook 通知設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2190` |
| Desktop UI | ラベル | Webhook 通知を有効にする | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2191` |
| Desktop UI | テキスト | Webhook 種別: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2193` |
| Desktop UI | テキスト | Webhook URL: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2205` |
| Desktop UI | プレースホルダー | https://discord.com/api/webhooks/... | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2206` |
| Desktop UI | ボタン | Webhook テスト送信 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2208` |
| Desktop UI | テキスト | HMAC-SHA256 署名付き JSON 送信や FTP イベント個別指定など、高度なカスタム Webhook 連携を利用したい場合は、モジュール管理の「カスタム Webhook 通知」を使用してください。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2226` |
| Desktop UI | ボタン | カスタム Webhook 通知(モジュール管理)を開く | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2230` |
| Desktop UI | テキスト | メール通知設定(SMTP) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2244` |
| Desktop UI | ラベル | メール通知を有効にする | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2245` |
| Desktop UI | テキスト | SMTP サーバー: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2248` |
| Desktop UI | プレースホルダー | smtp.example.com | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2249` |
| Desktop UI | テキスト | ポート: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2252` |
| Desktop UI | テキスト | 暗号化方式: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2257` |
| Desktop UI | テキスト | 認証ユーザー名: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2270` |
| Desktop UI | プレースホルダー | 任意 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2271` |
| Desktop UI | テキスト | 認証パスワード: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2274` |
| Desktop UI | プレースホルダー | 変更時のみ入力 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2275` |
| Desktop UI | テキスト | 送信元メールアドレス(From): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2280` |
| Desktop UI | プレースホルダー | jinraiftpd@example.com | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2281` |
| Desktop UI | テキスト | 送信先メールアドレス(To: カンマ区切りで複数指定可): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2284` |
| Desktop UI | プレースホルダー | ops@example.com, admin@example.com | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2285` |
| Desktop UI | ボタン | メールテスト送信 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2287` |

### サーバー設定 9 (58)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | 9. 自動 IP ブロック設定(ブルートフォース対策) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1613` |
| Web UI | テキスト | 自動 IP ブロックを有効にする | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1620` |
| Web UI | テキスト | 失敗回数のしきい値(回): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1623` |
| Web UI | テキスト | 監視対象時間(分): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1626` |
| Web UI | テキスト | ブロック期間(分 / 0 で手動解除まで無期限): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1629` |
| Web UI | テキスト | FTP ログイン失敗 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1635` |
| Web UI | テキスト | 管理画面ログイン失敗 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1636` |
| Web UI | ラベル | ホワイトリスト IP / CIDR(カンマまたは改行区切り): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1639` |
| Web UI | テキスト | ※ ループバックアドレス(127.0.0.1 / ::1)はロックアウト防止のため、ホワイトリスト編集に関わらず常にブロック対象外です。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1641` |
| Web UI | 見出し | 現在ブロック中の IP 一覧 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1647` |
| Web UI | ボタン | 再読み込み | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1649` |
| Web UI | ボタン | すべて解除 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1650` |
| Web UI | テキスト | 現在ブロック中のすべての IP アドレスを解除しますか？ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1658` |
| Web UI | ボタン | すべて解除を実行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1660` |
| Web UI | ボタン | キャンセル | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1661` |
| Web UI | テキスト | 手動ブロック IP アドレス: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1666` |
| Web UI | プレースホルダー | 例: 203.0.113.50 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1667` |
| Web UI | テキスト | 理由(任意): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1669` |
| Web UI | プレースホルダー | 不審なアクセス等 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1670` |
| Web UI | テキスト | 期間(分 / 0 で無期限): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1672` |
| Web UI | ボタン | ブロック追加 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1675` |
| Web UI | ラベル | IP アドレス | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1682` |
| Web UI | ラベル | 種別(自動 / 手動) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1683` |
| Web UI | ラベル | 理由 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1684` |
| Web UI | ラベル | ブロック開始 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1685` |
| Web UI | ラベル | 解除予定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1686` |
| Web UI | ラベル | 操作 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1687` |
| Desktop UI | 見出し | 9. 自動 IP ブロック設定(ブルートフォース対策) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2308` |
| Desktop UI | テキスト | 監視対象時間内の連続ログイン失敗がしきい値に達した接続元 IP アドレスを自動的にブロックし、FTPS・管理画面ログインから遮断します。ループバック (127.0.0.1 / ::1) は常に保護されます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2309` |
| Desktop UI | ラベル | 自動 IP ブロックを有効にする | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2313` |
| Desktop UI | テキスト | 失敗回数のしきい値(回): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2316` |
| Desktop UI | テキスト | 監視対象時間(分): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2320` |
| Desktop UI | テキスト | ブロック期間(分 / 0 で手動解除まで無期限): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2324` |
| Desktop UI | テキスト | 監視対象: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2329` |
| Desktop UI | ラベル | FTP ログイン失敗 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2330` |
| Desktop UI | ラベル | 管理画面ログイン失敗 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2331` |
| Desktop UI | テキスト | ホワイトリスト IP / CIDR(カンマまたは改行区切り): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2334` |
| Desktop UI | テキスト | ※ ループバックアドレス(127.0.0.1 / ::1)はロックアウト防止のため、ホワイトリスト編集に関わらず常にブロック対象外です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2339` |
| Desktop UI | テキスト | 現在ブロック中の IP 一覧 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2347` |
| Desktop UI | ボタン | 再読み込み | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2349` |
| Desktop UI | ボタン | すべて解除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2350` |
| Desktop UI | テキスト | 現在ブロック中のすべての IP アドレスを解除しますか？ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2383` |
| Desktop UI | ボタン | すべて解除を実行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2385` |
| Desktop UI | ボタン | キャンセル | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2386` |
| Desktop UI | テキスト | 手動ブロック IP アドレス: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2393` |
| Desktop UI | プレースホルダー | 例: 203.0.113.50 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2394` |
| Desktop UI | テキスト | 理由(任意): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2397` |
| Desktop UI | プレースホルダー | 不審なアクセス等 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2398` |
| Desktop UI | テキスト | 期間(分 / 0=無期限): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2401` |
| Desktop UI | ラベル | ブロック追加 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2405` |
| Desktop UI | 見出し | IP アドレス | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2415` |
| Desktop UI | 見出し | 種別 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2416` |
| Desktop UI | 見出し | 理由 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2417` |
| Desktop UI | 見出し | ブロック開始 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2418` |
| Desktop UI | 見出し | 解除予定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2419` |
| Desktop UI | 見出し | 操作 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2420` |
| Desktop UI | テキスト | 現在ブロック中の IP アドレスはありません。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2425` |
| Desktop UI | ラベル | 解除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2451` |

### サーバー設定 10 (20)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | 10. ログローテーション設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1698` |
| Web UI | テキスト | アクセスログ・システムログの保持日数(日): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1702` |
| Web UI | テキスト | 設定範囲は 0〜3650 日です。0 を指定した場合は期限による自動削除を行わず無期限で保持します。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1706` |
| Web UI | テキスト | 古いログを GZip 圧縮してアーカイブする | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1708` |
| Web UI | テキスト | 当日以外の過去ログを自動的に .gz 形式で圧縮してディスク容量を節約します。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1710` |
| Web UI | テキスト | 1 ファイルあたりの最大サイズ(MB): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1714` |
| Web UI | テキスト | 上限を超過した場合は同日内でも .1.log 形式で連番ローテーションを行います。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1718` |
| Web UI | テキスト | ConfigGeneration: - | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1726` |
| Web UI | ボタン | キャンセル(再読み込み) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1727` |
| Web UI | ボタン | OK(保存して即時適用) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1728` |
| Desktop UI | 見出し | 10. ログローテーション設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2474` |
| Desktop UI | テキスト | アクセスログ・システムログの保持日数(日): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2478` |
| Desktop UI | テキスト | ※ 設定範囲は 0〜3650 日です。0 を指定した場合は期限による自動削除を行わず無期限で保持します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2481` |
| Desktop UI | ラベル | 古いログを GZip 圧縮してアーカイブする | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2482` |
| Desktop UI | テキスト | ※ 当日以外の過去ログを自動的に .gz 形式で圧縮してディスク容量を節約します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2483` |
| Desktop UI | テキスト | 1 ファイルあたりの最大サイズ(MB): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2487` |
| Desktop UI | テキスト | ※ 上限を超過した場合は同日内でも .1.log 形式で連番ローテーションを行います。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2490` |
| Desktop UI | テキスト | 監査ログ(データベースのハッシュチェーン)は改ざん検証の整合性を維持するため自動削除の対象外です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2492` |
| Desktop UI | ボタン | キャンセル(再読み込み) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2502` |
| Desktop UI | ボタン | OK(保存して即時適用) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2503` |

### サーバー設定 (138)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | サーバー設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1212` |
| Web UI | テキスト | なし | `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:24` |
| Web UI | テキスト | -- サーバー保有 IP から選択 -- | `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:294`, `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:299` |
| Web UI | テキスト | ネットワークインターフェースに存在しません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:316` |
| Web UI | テキスト | hidden | `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:324`, `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:328` |
| Web UI | テキスト | s-current-client-ip | `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:363`, `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:532` |
| Web UI | テキスト | settings-gen-badge | `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:414`, `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:543` |
| Web UI | テキスト | 管理画面セッションタイムアウトの任意分数は 1 分以上の数値を指定してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:432` |
| Web UI | テキスト | 管理画面の待受 IP アドレスを 1 件以上指定してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:437` |
| Web UI | テキスト | サーバー設定を保存しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:517` |
| Web UI | テキスト | ConfigGeneration: ${r.data.generation} (管理待受設定変更: サーバー再起動後に反映) | `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:544` |
| Web UI | テキスト | ConfigGeneration: ${r.data.generation} (適用済み) | `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:545` |
| Web UI | テキスト | (設定済み - 空欄のまま保存すると維持) | `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:577` |
| Web UI | テキスト | 未設定(任意) | `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:578` |
| Web UI | テキスト | [設定済み] | `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:581` |
| Web UI | テキスト | Webhook テスト通知を送信しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:659` |
| Web UI | テキスト | テストメールを送信しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/settings.js:689` |
| Desktop UI | メッセージ | Webhook テスト送信に失敗しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Settings.cs:183` |
| Desktop UI | メッセージ | Webhook テスト通知を送信しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Settings.cs:184` |
| Desktop UI | メッセージ | メールテスト送信に失敗しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Settings.cs:211` |
| Desktop UI | メッセージ | テストメールを送信しました。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Settings.cs:212` |
| Desktop UI | メッセージ | 1. 基本ネットワーク・TLS | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Notifications.cs:61` |
| Desktop UI | メッセージ | 2. 接続制限・プロトコル | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Notifications.cs:62` |
| Desktop UI | メッセージ | 3. クォータ & マルチ IP | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Notifications.cs:63` |
| Desktop UI | メッセージ | 4. ログ出力・ローテーション | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Notifications.cs:64` |
| Desktop UI | メッセージ | 5. 管理画面待受・許可リスト | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Notifications.cs:65` |
| Desktop UI | メッセージ | 6. アカウントロック & 多重ログイン | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Notifications.cs:66` |
| Desktop UI | メッセージ | 7. 表示タイムゾーン | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Notifications.cs:67` |
| Desktop UI | メッセージ | 8. イベント通知(Webhook / メール) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Notifications.cs:68` |
| Desktop UI | メッセージ | 9. 自動 IP ブロック | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Notifications.cs:69` |
| Desktop UI | メッセージ | 10. ログローテーション設定 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Notifications.cs:70` |
| Desktop UI | メッセージ | 汎用 JSON | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Notifications.cs:77` |
| Desktop UI | メッセージ | なし | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Notifications.cs:84` |
| Desktop UI | メッセージ | [設定済み - 空欄のまま保存すると既存パスワードを維持] | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Notifications.cs:137` |
| Desktop UI | メッセージ | [未設定] | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Notifications.cs:138` |
| Desktop UI | メッセージ | サーバー設定 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Notifications.cs:190` |
| Desktop UI | メッセージ | TLS 1.2 / 1.3 (推奨) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:34` |
| Desktop UI | メッセージ | TLS 1.3 のみ | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:35` |
| Desktop UI | メッセージ | 無限 (0秒 / 既定) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:214` |
| Desktop UI | メッセージ | 30秒 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:215` |
| Desktop UI | メッセージ | 1分 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:216` |
| Desktop UI | メッセージ | 5分 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:217` |
| Desktop UI | メッセージ | 10分 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:218` |
| Desktop UI | メッセージ | 30分 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:219` |
| Desktop UI | メッセージ | 60分 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:220` |
| Desktop UI | メッセージ | 任意の分数指定 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:221` |
| Desktop UI | メッセージ | 許可(複数端末・Web/Desktop 同時ログイン可)【既定】 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:244` |
| Desktop UI | メッセージ | 単一セッション(後勝ち:新しいログイン時に古いセッションを自動切断) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:245` |
| Desktop UI | メッセージ | 単一セッション(先勝ち:ログイン中は他端末からの新規ログインを拒否) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:246` |
| Desktop UI | メッセージ | 無効 (削除しない) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:306` |
| Desktop UI | メッセージ | 1週間 (7日) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:307` |
| Desktop UI | メッセージ | 1か月 (30日) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:308` |
| Desktop UI | メッセージ | 1年 (365日) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:309` |
| Desktop UI | メッセージ | サーバー設定の取得に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:417` |
| Desktop UI | メッセージ | Generation={d.Generation} のサーバー設定を読み込みました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:513` |
| Desktop UI | メッセージ | 管理画面の待受 IP アドレスを 1 件以上指定してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:533` |
| Desktop UI | メッセージ | サーバー設定の保存に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:617` |
| Desktop UI | メッセージ | 管理画面の待受アドレス/ポート変更はサーバー再起動後に反映されます。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:647` |
| Desktop UI | メッセージ | ConfigGeneration: {saved.Generation} (要再起動) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:650` |
| Desktop UI | メッセージ | ConfigGeneration: {saved.Generation} (即時適用済み) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:651` |
| Desktop UI | メッセージ | ConfigGeneration={saved.Generation} でサーバー設定を保存しました。管理画面の待受アドレス/ポート変更はサーバー再起動後に反映されます。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:653` |
| Desktop UI | メッセージ | ConfigGeneration={saved.Generation} でサーバー設定を保存・適用しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:654` |
| Desktop UI | メッセージ | ネットワークインターフェースに存在しません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Settings.cs:700` |
| Desktop UI | 見出し | セキュリティ警告: 平文 FTP は認証情報やデータが暗号化されません。Explicit FTPS の利用を強く推奨します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:1846` |
| バックエンド | メッセージ | FTP 制御ポート | `src/JinraiFTPD.Core/Configuration/ServerPortConfig.cs:41` |
| バックエンド | メッセージ | Implicit FTPS ポート | `src/JinraiFTPD.Core/Configuration/ServerPortConfig.cs:42` |
| バックエンド | メッセージ | 管理 Web UI ポート | `src/JinraiFTPD.Core/Configuration/ServerPortConfig.cs:43` |
| バックエンド | メッセージ | PASV 最小ポート | `src/JinraiFTPD.Core/Configuration/ServerPortConfig.cs:44` |
| バックエンド | メッセージ | PASV 最大ポート | `src/JinraiFTPD.Core/Configuration/ServerPortConfig.cs:45` |
| バックエンド | メッセージ | PASV ポート範囲 {PasvMinPort}〜{PasvMaxPort} が不正です。最小ポートは最大ポート以下である必要があります。 | `src/JinraiFTPD.Core/Configuration/ServerPortConfig.cs:49` |
| バックエンド | メッセージ | FTP 制御ポート({FtpPort})と Implicit FTPS ポート({ImplicitFtpsPort})が重複しています。 | `src/JinraiFTPD.Core/Configuration/ServerPortConfig.cs:54` |
| バックエンド | メッセージ | FTP 制御ポート({FtpPort})と管理 Web UI ポート({ManagementPort})が重複しています。 | `src/JinraiFTPD.Core/Configuration/ServerPortConfig.cs:59` |
| バックエンド | メッセージ | Implicit FTPS ポート({ImplicitFtpsPort})と管理 Web UI ポート({ManagementPort})が重複しています。 | `src/JinraiFTPD.Core/Configuration/ServerPortConfig.cs:64` |
| バックエンド | メッセージ | FTP 制御ポート({FtpPort})が PASV ポート範囲({PasvMinPort}〜{PasvMaxPort})と重複しています。 | `src/JinraiFTPD.Core/Configuration/ServerPortConfig.cs:71` |
| バックエンド | メッセージ | Implicit FTPS ポート({ImplicitFtpsPort})が PASV ポート範囲({PasvMinPort}〜{PasvMaxPort})と重複しています。 | `src/JinraiFTPD.Core/Configuration/ServerPortConfig.cs:76` |
| バックエンド | メッセージ | 管理 Web UI ポート({ManagementPort})が PASV ポート範囲({PasvMinPort}〜{PasvMaxPort})と重複しています。 | `src/JinraiFTPD.Core/Configuration/ServerPortConfig.cs:81` |
| バックエンド | メッセージ | {label}({port})は 1〜65535 の範囲で指定してください。 | `src/JinraiFTPD.Core/Configuration/ServerPortConfig.cs:92` |
| バックエンド | メッセージ | ポート番号は 1〜65535 の範囲で指定してください。 | `src/JinraiFTPD.Core/Network/PortAvailabilityChecker.cs:51` |
| バックエンド | メッセージ | 他のプロセスによってすでに使用されています。 | `src/JinraiFTPD.Core/Network/PortAvailabilityChecker.cs:100` |
| バックエンド | メッセージ | OS 予約ポート(Hyper-V / WSL2 除外範囲等)または権限不足によりバインドできません。 | `src/JinraiFTPD.Core/Network/PortAvailabilityChecker.cs:101` |
| バックエンド | メッセージ | 汎用json | `src/JinraiFTPD.Core/Notifications/NotificationModels.cs:75`, `src/JinraiFTPD.Core/Notifications/NotificationModels.cs:86` |
| バックエンド | メッセージ | 汎用 json | `src/JinraiFTPD.Core/Notifications/NotificationModels.cs:75`, `src/JinraiFTPD.Core/Notifications/NotificationModels.cs:86` |
| バックエンド | メッセージ | なし | `src/JinraiFTPD.Core/Notifications/NotificationModels.cs:106`, `src/JinraiFTPD.Core/Notifications/NotificationModels.cs:117` |
| バックエンド | モジュール定義 | JinraiFTPD コア通知基盤(Webhook / SMTP) | `src/JinraiFTPD.Host/Modules/CoreNotificationChannelBridge.cs:48` |
| バックエンド | メッセージ | 現在の接続元 IP が許可リストに含まれていないため保存できません。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Settings.cs:94` |
| バックエンド | メッセージ | Webhook 種別は Discord / Slack / 汎用 JSON のいずれかを選択してください。 | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:136` |
| バックエンド | メッセージ | Webhook URL は http:// または https:// で始まる有効な URL を指定してください。 | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:143`, `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:120` |
| バックエンド | ラベル | テスト通知(Webhook) | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:149` |
| バックエンド | メッセージ | JinraiFTPD 管理画面からの Webhook テスト送信です。時刻: {timeProvider.GetUtcNow():yyyy-MM-dd HH:mm:ss} UTC | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:150` |
| バックエンド | メッセージ | SMTP サーバーのホスト名または IP アドレスを入力してください。 | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:172`, `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:190` |
| バックエンド | メッセージ | SMTP ポート番号は 1〜65535 の範囲で指定してください。 | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:177`, `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:195` |
| バックエンド | メッセージ | SMTP 暗号化方式は STARTTLS / SSL/TLS(SMTPS) / なし のいずれかを選択してください。 | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:182` |
| バックエンド | メッセージ | 送信元メールアドレス(From)の形式が正しくありません。 | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:187`, `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:200` |
| バックエンド | メッセージ | 有効な送信先メールアドレス(To)をカンマ区切りで 1 件以上指定してください。 | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:193` |
| バックエンド | メッセージ | サーバー名: {normalizedServer} | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:199` |
| バックエンド | メッセージ | イベント種別: Test | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:200` |
| バックエンド | メッセージ | 重要度: Info | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:201` |
| バックエンド | メッセージ | 発生日時(UTC): {now:yyyy-MM-dd HH:mm:ss} UTC | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:202` |
| バックエンド | メッセージ | JinraiFTPD 管理画面からの SMTP テストメール送信です。このメールが受信できていれば SMTP 設定は正常に動作しています。 | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:203` |
| バックエンド | メッセージ | [{normalizedServer}] テストメール通知(JinraiFTPD) | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:213` |
| バックエンド | メッセージ | サーバー名: {server} | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:284` |
| バックエンド | メッセージ | イベント種別: {evt.EventType} | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:285` |
| バックエンド | メッセージ | 重要度: {evt.Severity} | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:286` |
| バックエンド | メッセージ | 発生日時(UTC): {evt.TimestampUtc.ToUniversalTime():yyyy-MM-dd HH:mm:ss} UTC | `src/JinraiFTPD.Management.Api/Services/EventNotificationService.cs:287` |
| バックエンド | メッセージ | Webhook 通知を送信しました(HTTP {(int)response.StatusCode}) | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:132` |
| バックエンド | メッセージ | Webhook 送信に失敗しました({detail}) | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:153` |
| バックエンド | メッセージ | Webhook 接続がタイムアウトしました({uri.Host}) | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:157` |
| バックエンド | メッセージ | Webhook サーバー({uri.Host})への接続に失敗しました: {ex.Message} | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:161` |
| バックエンド | メッセージ | Webhook 送信中にエラーが発生しました({uri.Host}): {ex.Message} | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:165` |
| バックエンド | メッセージ | 有効な送信先メールアドレス(To)を 1 件以上指定してください。 | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:205` |
| バックエンド | メッセージ | SMTP サーバー({host}:{message.Port})からの初期応答が不正です({greetCode} {greetText}) | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:246` |
| バックエンド | メッセージ | SMTP EHLO コマンドが拒否されました({ehloCode} {ehloText}) | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:254` |
| バックエンド | メッセージ | SMTP サーバーが STARTTLS に対応していないか拒否しました({startTlsCode} {startTlsText}) | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:262` |
| バックエンド | メッセージ | STARTTLS 昇格後の EHLO に失敗しました({ehloCode} {ehloText}) | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:282` |
| バックエンド | メッセージ | 送信元アドレス(MAIL FROM)が SMTP サーバーに拒否されました({mailCode} {mailText}) | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:304` |
| バックエンド | メッセージ | 送信先アドレス({recipient})が SMTP サーバーに拒否されました({rcptCode} {rcptText}) | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:312` |
| バックエンド | メッセージ | メール本文送信(DATA)を開始できませんでした({dataCode} {dataText}) | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:319` |
| バックエンド | メッセージ | メールの受け付けに失敗しました({sentCode} {sentText}) | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:329` |
| バックエンド | メッセージ | テストメールを送信しました({string.Join(", ", message.ToAddresses)}) | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:341` |
| バックエンド | メッセージ | SMTP サーバー({host}:{message.Port})への接続または送信がタイムアウトしました。 | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:353` |
| バックエンド | メッセージ | SMTP サーバーとの TLS 証明書検証またはハンドシェイクに失敗しました: {ex.Message} | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:357` |
| バックエンド | メッセージ | SMTP サーバー({host}:{message.Port})へ接続できませんでした({ex.SocketErrorCode}): {ex.Message} | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:361` |
| バックエンド | メッセージ | SMTP 通信エラーが発生しました({host}:{message.Port}): {ex.Message} | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:365` |
| バックエンド | メッセージ | メール送信中に予期しないエラーが発生しました: {ex.Message} | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:369` |
| バックエンド | メッセージ | SMTP 認証に失敗しました(ユーザー名またはパスワードを確認してください: {code} {text}) | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:422` |
| バックエンド | メッセージ | SMTP 認証に失敗しました({code} {text}) | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:423` |
| バックエンド | メッセージ | SMTP サーバーが応答の途中で接続を閉じました。 | `src/JinraiFTPD.Management.Api/Services/NotificationTransports.cs:446` |

### TLS 証明書管理 (1018)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | TLS証明書管理 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1736` |
| Web UI | ボタン | 再読み込み | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1739`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:87` |
| Web UI | テキスト | 検証エラー詳細ログを表示 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1744` |
| Web UI | ボタン | ログをコピー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1746`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:1781` |
| Web UI | テキスト | 検証実行中... | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1756`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:210` |
| Web UI | ボタン | パネルを閉じる(非表示) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1759`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:1785` |
| Web UI | ボタン | ログをクリア | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1760`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:1786` |
| Web UI | テキスト | 対象ドメイン: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1770` |
| Web UI | テキスト | 試行回数: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1771` |
| Web UI | テキスト | 0 秒 / 180 秒 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1772`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:155` |
| Web UI | テキスト | 経過時間: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1772` |
| Web UI | テキスト | 最新 ACME ステータス: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1773` |
| Web UI | テキスト | 時系列診断ログ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1780` |
| Web UI | 見出し | FTPS サーバー用証明書 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1793` |
| Web UI | テキスト | 読み込み中... | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1794`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:1798`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:1821`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:633` 他 2 件 |
| Web UI | 見出し | 管理画面(Web UI / API)用証明書 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1797` |
| Web UI | 見出し | 登録済み TLS 証明書一覧 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1804` |
| Web UI | ラベル | 進捗 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1809` |
| Web UI | ラベル | 表示名 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1810` |
| Web UI | ラベル | 用途 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1811` |
| Web UI | ラベル | ドメイン (CN / SAN) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1812` |
| Web UI | ラベル | 発行者 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1813` |
| Web UI | ラベル | 取得方式 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1814` |
| Web UI | ラベル | 有効期限(残り日数) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1815` |
| Web UI | ラベル | 状態 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1816` |
| Web UI | ラベル | 操作 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1817` |
| Web UI | ボタン | 無料証明書を取得 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1830` |
| Web UI | ボタン | 既存証明書を手動インポート | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1831` |
| Web UI | ボタン | ウィザードを中止 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1844` |
| Web UI | 属性 | ACME 無料証明書取得ウィザード進行状況 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1849` |
| Web UI | テキスト | 1. CA & 基本情報 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1850` |
| Web UI | テキスト | 2. 認証方式の選択 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1851` |
| Web UI | テキスト | 3. 方式別の詳細設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1852` |
| Web UI | テキスト | 4. 更新設定 & 確認・実行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1853` |
| Web UI | テキスト | CA プロバイダ: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1868` |
| Web UI | ラベル | Let's Encrypt(本番: acme-v02) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1870` |
| Web UI | ラベル | Let's Encrypt(ステージング / テスト用) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1871` |
| Web UI | ラベル | ZeroSSL(DV90 + EAB 必須 / 実験的・動作保証なし) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1872` |
| Web UI | ラベル | カスタム ACME Directory URL | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1873` |
| Web UI | テキスト | カスタム ACME Directory URL: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1877` |
| Web UI | プレースホルダー | https://ca.example.com/acme/directory | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1878` |
| Web UI | テキスト | ZeroSSL EAB KID: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1882` |
| Web UI | プレースホルダー | EAB Key Identifier | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1883` |
| Web UI | テキスト | ZeroSSL EAB HMAC Key (Base64Url): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1885` |
| Web UI | プレースホルダー | EAB HMAC Key | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1886` |
| Web UI | テキスト | ZeroSSL EAB 認証情報の自動取得 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1891` |
| Web UI | テキスト | ZeroSSL API キー: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1901` |
| Web UI | プレースホルダー | ZeroSSL Developer API Key | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1902` |
| Web UI | ボタン | EAB を自動取得 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1906`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:523` |
| Web UI | ボタン | 前回の EAB を再利用 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1907` |
| Web UI | テキスト | ZeroSSL 管理画面から手動で EAB を取得する手順 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1917` |
| Web UI | テキスト | ZeroSSL 管理画面(https://app.zerossl.com/)へログインします。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1919` |
| Web UI | テキスト | 左側メニューの 「Developer」 を開きます。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1920` |
| Web UI | テキスト | ページ下部の 「EAB Credentials for ACME Clients」 セクションにある 「Generate」 ボタンをクリックします。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1921` |
| Web UI | テキスト | 生成された EAB KID と EAB HMAC Key をコピーし、上の入力欄へ貼り付けます。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1922` |
| Web UI | テキスト | 適用用途: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1926` |
| Web UI | ラベル | FTPS サーバー用 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1928`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2213` |
| Web UI | ラベル | 管理画面 HTTPS 用 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1929`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2214` |
| Web UI | ラベル | FTPS & 管理画面 両方 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1930`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2215` |
| Web UI | テキスト | 証明書表示名(空欄時は自動命名): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1935` |
| Web UI | プレースホルダー | 例: Let's Encrypt 本番 FTPS | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1936` |
| Web UI | テキスト | 連絡先メールアドレス(必須): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1938` |
| Web UI | プレースホルダー | admin@example.com | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1939` |
| Web UI | テキスト | 対象ドメイン名(必須・カンマ区切りで複数指定可): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1941` |
| Web UI | プレースホルダー | ftp.example.com, files.example.com | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1942` |
| Web UI | テキスト | サーバーのネットワーク構成に合わせて、ドメイン所有権の確認(チャレンジ)方式を選択してください。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1950` |
| Web UI | 見出し | HTTP-01(内蔵待受)設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1998` |
| Web UI | テキスト | 内蔵 HTTP-01 待受ポート (1〜65535): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:1999` |
| Web UI | テキスト | 認証時のみ一時リスナーを起動し、/.well-known/acme-challenge/{token} へ応答します。ファイアウォール/ルーターでポート 80 をこの PC へ転送してください。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2002` |
| Web UI | 見出し | HTTP-01(Webroot / 共有フォルダ配置)設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2006` |
| Web UI | ラベル | Webroot / 共有フォルダパス(例: \\web-pc\webroot): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2007` |
| Web UI | プレースホルダー | 例: C:\inetpub\wwwroot または \\web-pc\webroot | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2009` |
| Web UI | ツールチップ | サーバー上のフォルダを参照して選択 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2010` |
| Web UI | テキスト | リバースプロキシ転送(Kestrel 内蔵応答)のみを使用する | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2012` |
| Web UI | テキスト | 指定パス配下の .well-known/acme-challenge/ へ検証ファイルを自動作成し完了後に削除します。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2013` |
| Web UI | 見出し | DNS-01(手動 TXT レコード登録・2 ステップ)について | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2017` |
| Web UI | 見出し | 外部フックスクリプト詳細設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2025` |
| Web UI | ボタン | モード A: 既存スクリプトパスを直接指定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2027` |
| Web UI | ボタン | モード B: サンプルスクリプト生成ビルダー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2028` |
| Web UI | ラベル | dns-01 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2035`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2116` |
| Web UI | ラベル | http-01 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2036`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2117` |
| Web UI | テキスト | 認証開始フック (create スクリプト / 実行ファイル・必須): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2039` |
| Web UI | プレースホルダー | 例: C:\JinraiFTPD\scripts\acme-create.ps1 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2040` |
| Web UI | テキスト | クリーンアップフック (cleanup スクリプト・任意): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2042` |
| Web UI | プレースホルダー | 例: C:\JinraiFTPD\scripts\acme-cleanup.ps1 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2043` |
| Web UI | テキスト | 追加引数テンプレート(任意): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2045` |
| Web UI | プレースホルダー | 例: -Domain {domain} -Value {value} | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2046` |
| Web UI | テキスト | 実行時環境変数: JINRAI_ACME_DOMAIN, JINRAI_ACME_TOKEN, JINRAI_ACME_VALUE, JINRAI_ACME_CHALLENGE_TYPE | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2048` |
| Web UI | テキスト | サンプルテンプレート選択: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2053` |
| Web UI | ラベル | 1. DNS-01: Windows DNS サーバー(PowerShell) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2055` |
| Web UI | ラベル | 2. DNS-01: BIND / Linux DNS(nsupdate 呼び出し PowerShell) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2056` |
| Web UI | ラベル | 3. HTTP-01: 別 Web サーバーへファイル転送(SMB 共有フォルダ / scp 経由 PowerShell) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2057` |
| Web UI | ラベル | 4. HTTP-01: Tera Term マクロ(別 Linux Web サーバー向け SSH 自動配置・4ファイル) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2058` |
| Web UI | ラベル | 5. DNS-01: Tera Term マクロ(別 Linux DNS サーバー向け SSH nsupdate 実行・4ファイル) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2059` |
| Web UI | ラベル | 6. 汎用カスタムテンプレート(PowerShell) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2060` |
| Web UI | テキスト | DNS サーバー名 / IP: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2066` |
| Web UI | テキスト | DNS ゾーン名: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2067` |
| Web UI | テキスト | TSIG 秘密鍵ファイルパス: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2068` |
| Web UI | テキスト | nsupdate 実行ファイルパス: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2069` |
| Web UI | テキスト | 転送方式: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2074` |
| Web UI | ラベル | SMB 共有フォルダ経由 (\\web-pc\webroot) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2076` |
| Web UI | ラベル | scp / ssh 経由 (user@host:/var/www/html) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2077` |
| Web UI | テキスト | 転送先 Webroot パス: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2080` |
| Web UI | テキスト | SSH 秘密鍵ファイルパス: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2083` |
| Web UI | テキスト | 接続先ホスト名 / IP: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2089` |
| Web UI | テキスト | SSH ポート: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2090` |
| Web UI | テキスト | SSH ユーザー名: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2091` |
| Web UI | テキスト | SSH 認証方式: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2092` |
| Web UI | ラベル | 秘密鍵認証(推奨) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2094` |
| Web UI | ラベル | パスワード認証(手動プレースホルダー出力) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2095` |
| Web UI | テキスト | 秘密鍵ファイルパス: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2098` |
| Web UI | テキスト | パスフレーズ保存ファイル(任意): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2100`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:405` |
| Web UI | プレースホルダー | 例: C:\JinraiFTPD\scripts\passwd.dat | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2101` |
| Web UI | テキスト | 秘密鍵にパスフレーズがある場合、Tera Term の getpassword で使用するパスワードファイルのパスを指定します。未作成の場合は初回実行時に Tera Term 側で入力ダイアログが表示され、暗号化保存されます。パスフレーズなしの鍵の場合は空欄にしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2102`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:411` |
| Web UI | テキスト | ttpmacro.exe パス(Tera Term 5 既定): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2104` |
| Web UI | プレースホルダー | 例: C:\Program Files\teraterm5\ttpmacro.exe | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2105` |
| Web UI | テキスト | 旧版例: C:\Program Files (x86)\teraterm\ttpmacro.exe(実行時は既定候補を自動フォールバック探索します) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2106` |
| Web UI | テキスト | リモート Webroot パス: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2108` |
| Web UI | テキスト | リモート TSIG 鍵パス(任意): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2109` |
| Web UI | ラベル | サーバー側配置先フォルダ(各ファイルをダウンロード後に保存するサーバー上のパス): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2127` |
| Web UI | プレースホルダー | 例: C:\JinraiFTPD\scripts | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2129` |
| Web UI | ツールチップ | サーバー上のフォルダを参照 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2130` |
| Web UI | ボタン | 配置先パスをフック設定へ自動セット | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2131` |
| Web UI | 見出し | 自動更新・適用オプション | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2145` |
| Web UI | テキスト | 有効期限の | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2146` |
| Web UI | テキスト | (手動 DNS-01 は自動更新不可) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2148` |
| Web UI | テキスト | 取得完了後すぐに適用する | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2149` |
| Web UI | 見出し | 入力内容の確認サマリー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2152` |
| Web UI | ボタン | 無料証明書を取得する | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2159` |
| Web UI | ボタン | ← 戻る | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2166` |
| Web UI | テキスト | ステップ 1 / 4 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2168` |
| Web UI | ボタン | 次へ → | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2170` |
| Web UI | 見出し | DNS-01 手動チャレンジ待機中(ステップ 2) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2176` |
| Web UI | テキスト | 以下の TXT レコードを DNS サーバーへ登録し、反映後に「DNS 登録完了・検証を実行」を押してください。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2177` |
| Web UI | ボタン | BIND9 形式でコピー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2184` |
| Web UI | テキスト | ※ ゾーンファイルへ追記後、SOA シリアルを更新して rndc reload 等で反映してください。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2187` |
| Web UI | テキスト | 反映確認コマンド例: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2189` |
| Web UI | ボタン | コマンドをコピー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2191` |
| Web UI | ボタン | DNS 登録完了・検証を実行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2199` |
| Web UI | ボタン | 認証状況を再確認 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2200`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:364` |
| Web UI | テキスト | 証明書表示名: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2210` |
| Web UI | プレースホルダー | 例: 社内ワイルドカード証明書 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2210` |
| Web UI | テキスト | 用途: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2211` |
| Web UI | テキスト | 登録後すぐに適用する | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2218` |
| Web UI | ボタン | ファイルから読み込み (.pem / .crt) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2222` |
| Web UI | プレースホルダー | -----BEGIN CERTIFICATE----- | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2223` |
| Web UI | ボタン | ファイルから読み込み (.key / .pem) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2228` |
| Web UI | プレースホルダー | -----BEGIN PRIVATE KEY----- | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2229` |
| Web UI | ボタン | 証明書内容をプレビュー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2232` |
| Web UI | ボタン | 証明書インポート | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2233` |
| Web UI | 見出し | インポート証明書プレビュー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2238` |
| Web UI | テキスト | PEM 証明書を読み込むか貼り付けると、ドメイン名(CN / SAN)・発行者・有効期限・秘密鍵整合性をここに表示します。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2239` |
| Web UI | 見出し | ACME 証明書の失効(Revoke) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3063` |
| Web UI | テキスト | 対象証明書を CA へ失効通知します。失効後は元に戻せず、新しい証明書に切り替えるまで TLS 接続に使用できなくなります。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3064` |
| Web UI | テキスト | 失効理由 (RFC 5280): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3066` |
| Web UI | ラベル | 0: Unspecified(理由指定なし) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3068` |
| Web UI | ラベル | 1: KeyCompromise(秘密鍵の漏洩・侵害) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3069` |
| Web UI | ラベル | 4: Superseded(新しい証明書へ置換済み) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3070` |
| Web UI | ラベル | 5: CessationOfOperation(運用停止・廃止) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3071` |
| Web UI | テキスト | 失効後にそのまま同じ設定で再取得する | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3076` |
| Web UI | ボタン | キャンセル | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3079`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:3091` |
| Web UI | ボタン | 失効 (Revoke) を実行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3080` |
| Web UI | 見出し | ウィザードを中止してリセット | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3088` |
| Web UI | テキスト | 入力中のウィザード情報および待機中の DNS-01 チャレンジを破棄して最初からやり直しますか？ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3089` |
| Web UI | ボタン | 破棄して最初からやり直す | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3092` |
| Web UI | テキスト | 管理画面の TLS 証明書が切り替わりました。新しい証明書で再接続するため、ページを再読み込みしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:30`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:698`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:735`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:978` 他 3 件 |
| Web UI | テキスト | Host: TLS切替完了(再読み込み推奨) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:37` |
| Web UI | テキスト | ※ 管理画面の証明書が切り替わるため、取得完了後にページの再読み込みやブラウザでのステージング証明書確認が必要になる場合があります。Let's Encrypt ステージング環境のため、ブラウザでは警告が表示されます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:73` |
| Web UI | テキスト | ※ 管理画面の証明書が切り替わるため、取得完了後にページの再読み込みやブラウザの証明書確認が必要になる場合があります。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:74` |
| Web UI | ボタン | 読込中... | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:87` |
| Web UI | テキスト | 対象ドメイン : ${data.targetDomain} | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:173` |
| Web UI | テキスト | 期待 TXT レコード : ${data.expectedTxtRecordName} | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:174` |
| Web UI | テキスト | 期待 TXT 値 : ${data.expectedTxtValue} | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:175` |
| Web UI | テキスト | ACME ステータス : ${data.acmeStatus} | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:176` |
| Web UI | テキスト | CA エラー種別 : ${data.acmeErrorType} | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:177` |
| Web UI | テキスト | CA エラー詳細 : ${data.acmeErrorDetail} | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:178` |
| Web UI | テキスト | --- 時系列診断ログ --- | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:181` |
| Web UI | テキスト | 検証エラー詳細ログをコピーしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:215` |
| Web UI | テキスト | 失効済 (Revoked) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:226` |
| Web UI | テキスト | 認証待機中 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:229` |
| Web UI | テキスト | 期限切れ (${days}日) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:232` |
| Web UI | テキスト | 残り ${days} 日(更新推奨) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:235` |
| Web UI | テキスト | 残り ${days} 日 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:237` |
| Web UI | テキスト | 適用中 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:247` |
| Web UI | テキスト | 待機中 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:248` |
| Web UI | テキスト | 失効済 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:249` |
| Web UI | テキスト | 期限切れ | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:250` |
| Web UI | テキスト | 待機 / 非適用 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:251` |
| Web UI | テキスト | ${esc(title)} 未設定(適用中の証明書はありません) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:266` |
| Web UI | テキスト | 自己署名 (既定) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:272` |
| Web UI | テキスト | ${esc(title)} ${srcBadge} 表示名: ${esc(card.name \|\| '-')} 対象ドメイン (CN/SAN): ${esc(domainsText)} 発行者: ${esc(card.issuer \|\| '-')} 有効期限 (${esc(getDisplayTimeZoneLabel())}): ${esc(expText)} ${formatRemainingDaysBadgeHtml(card.remainingDays ?? 0, card.status)} | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:274` |
| Web UI | テキスト | 実行中 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:299` |
| Web UI | テキスト | 完了 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:300` |
| Web UI | テキスト | 失敗 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:301` |
| Web UI | テキスト | 中止 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:302` |
| Web UI | テキスト | FTPS サーバー用アクティブ証明書 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:314`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:634` |
| Web UI | テキスト | 管理画面(Web UI / API)用アクティブ証明書 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:315`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:638` |
| Web UI | テキスト | 登録済みの証明書はありません(上段の既定自己署名証明書で稼働中) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:321`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:644` |
| Web UI | テキスト | FTPS適用中 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:330` |
| Web UI | テキスト | 管理画面適用中 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:331` |
| Web UI | テキスト | 手動インポート | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:336` |
| Web UI | ボタン | FTPSへ適用 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:359` |
| Web UI | ボタン | 管理画面へ適用 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:360` |
| Web UI | ボタン | DNS検証完了 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:363` |
| Web UI | ボタン | 今すぐ更新/再取得 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:366` |
| Web UI | ボタン | 失効 (Revoke) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:369` |
| Web UI | ボタン | 削除 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:372` |
| Web UI | テキスト | BIND9 ゾーンファイル形式の TXT レコードをコピーしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:450` |
| Web UI | テキスト | 反映確認用 dig コマンドをコピーしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:460` |
| Web UI | テキスト | 対象ドメイン: ${esc(ch.domain)} TXT レコード名: ${esc(ch.recordName)} コピー TXT レコード値: ${esc(ch.txtValue)} コピー | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:489` |
| Web UI | メッセージ | 証明書一覧の取得に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:543` |
| Web UI | テキスト | 管理画面の TLS 証明書が無効状態だったため、フォールバック証明書 ${payload.fallbackManagementCertificateName} へ切り替えました。新しい証明書で再接続するため、ページを再読み込みしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:566` |
| Web UI | テキスト | 管理画面の TLS 証明書が無効状態だったため、フォールバック証明書へ切り替えました。新しい証明書で再接続するため、ページを再読み込みしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:567` |
| Web UI | テキスト | 管理画面の TLS 証明書を再反映しました。新しい証明書で再接続するため、ページを再読み込みしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:568` |
| Web UI | テキスト | システム既定自己署名証明書 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:579` |
| Web UI | テキスト | 無効な FTPS 証明書を検出し、フォールバック証明書(${ftpsTarget})へ切り替えました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:581` |
| Web UI | テキスト | 証明書一覧を更新しました(${updatedTimeStr}) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:588` |
| Web UI | メッセージ | 証明書画面の初期化中に予期しないエラーが発生しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:592` |
| Web UI | メッセージ | 証明書情報の取得に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:611` |
| Web UI | テキスト | FTPS サーバー用アクティブ証明書 読み込み失敗: ${safeErr} | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:614` |
| Web UI | テキスト | 管理画面(Web UI / API)用アクティブ証明書 読み込み失敗: ${safeErr} | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:618` |
| Web UI | テキスト | 証明書一覧の読み込みに失敗しました: ${safeErr}(「再読み込み」ボタンでお試しください) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:622` |
| Web UI | メッセージ | 証明書一覧の読み込みに失敗しました: ${esc(errMsg)} | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:643` |
| Web UI | テキスト | ・${esc(e)} | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:665` |
| Web UI | テキスト | 証明書を ${usage} へ適用しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:709` |
| Web UI | テキスト | ACME 証明書の更新・再取得ジョブを開始しています... | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:726` |
| Web UI | テキスト | バックグラウンドで証明書を更新中です... | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:747` |
| Web UI | テキスト | 証明書を再取得しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:757` |
| Web UI | テキスト | CA へ証明書失効 (Revoke) を要求中です... | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:801` |
| Web UI | メッセージ | 管理画面の TLS 証明書がフォールバック証明書へ切り替わりました。新しい証明書で再接続するため、ページを再読み込みしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:812` |
| Web UI | テキスト | (切替先: ${r.data.fallbackManagementCertificateName}) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:832` |
| Web UI | メッセージ | 管理画面の TLS 証明書がフォールバック証明書へ切り替わりました${fallbackMgmtName}。新しい証明書で再接続するため、ページを再読み込みしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:834` |
| Web UI | メッセージ | 証明書を失効しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:841` |
| Web UI | テキスト | (FTPS フォールバック先: ${r.data.fallbackFtpsCertificateName}) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:843` |
| Web UI | テキスト | 証明書を削除しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:861` |
| Web UI | テキスト | PEM 証明書を入力するとメタデータをプレビューできます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:893` |
| Web UI | テキスト | 秘密鍵未入力 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:910` |
| Web UI | テキスト | 不一致: ${esc(d.errorMessage \|\| '')} | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:911` |
| Web UI | テキスト | 一致 (OK) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:911` |
| Web UI | テキスト | Subject: ${esc(d.subject)} 対象ドメイン: ${esc((d.domains \|\| []).join(', ') \|\| '-')} 発行者: ${esc(d.issuer \|\| '-')} 有効期限 (${esc(getDisplayTimeZoneLabel())}): ${esc(formatDisplayDateTime(d.notAfterUtc, 'datetime-sec'))} ${formatRemainingDaysBadgeHtml(d.remainingDays ?? 0, d.remainingDays 秘密鍵チェック: ${keyStatus} | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:912` |
| Web UI | テキスト | 証明書表示名を入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:933` |
| Web UI | テキスト | 証明書表示名は 256 文字以内で入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:935` |
| Web UI | テキスト | PEM 証明書を入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:938` |
| Web UI | テキスト | PEM 証明書の形式が正しくありません。-----BEGIN CERTIFICATE----- から始まる有効な PEM データを入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:940` |
| Web UI | テキスト | PEM 秘密鍵を入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:943` |
| Web UI | テキスト | PEM 秘密鍵の形式が正しくありません。有効な PEM 形式の秘密鍵データを入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:945` |
| Web UI | テキスト | 証明書 '${r.data?.name \|\| ''}' をインポートしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates.js:988` |
| Web UI | テキスト | 前回の作業途中から再開しています(最終保存: ${formatDisplayDateTime(acmeWizardResumedUtc, 'datetime-sec')}) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:26` |
| Web UI | テキスト | 自動保存済み ${formatDisplayDateTime(acmeWizardLastSavedUtc, 'time-sec')} | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:36` |
| Web UI | テキスト | 前回取得した ZeroSSL EAB 認証情報を入力欄へセットしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:369` |
| Web UI | テキスト | Step 1 右側の「連絡先メールアドレス」欄へ有効なメールアドレスを入力してから実行してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:486` |
| Web UI | テキスト | ZeroSSL API キーを入力してから実行してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:490` |
| Web UI | ボタン | 取得中... | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:497` |
| Web UI | テキスト | ZeroSSL から EAB 認証情報を取得しています... | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:499` |
| Web UI | メッセージ | EAB の自動取得に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:508` |
| Web UI | メッセージ | ${errMsg} 下部の「ZeroSSL 管理画面から手動で EAB を取得する手順」もご確認ください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:509` |
| Web UI | テキスト | ZeroSSL EAB 認証情報を自動取得し、上の EAB KID / HMAC Key 欄へセットしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:518` |
| Web UI | テキスト | カスタム CA を選択した場合は https:// から始まる有効な ACME Directory URL を入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:584` |
| Web UI | テキスト | ZeroSSL を利用する場合は EAB KID および EAB HMAC Key の両方が必須です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:589` |
| Web UI | テキスト | 有効な連絡先メールアドレスを入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:594` |
| Web UI | テキスト | 証明書を取得するドメイン名を 1 つ以上入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:597` |
| Web UI | テキスト | 不正なドメイン形式が含まれています: ${d} | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:601` |
| Web UI | テキスト | 認証(チャレンジ)方式を選択してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:608` |
| Web UI | テキスト | ワイルドカードドメイン (${wildcards.join(', ')}) は HTTP-01 では取得できません。DNS-01 手動または外部フックスクリプトを選択してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:612` |
| Web UI | テキスト | HTTP-01 内蔵待受ポートは 1 〜 65535 の整数で指定してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:620` |
| Web UI | テキスト | HTTP-01(Webroot / 共有フォルダ)では Webroot パスを指定するか、リバースプロキシ専用モードを有効にしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:625` |
| Web UI | テキスト | 外部フックスクリプトの認証開始フック (create) パスを入力してください。モード B の「配置先パスをフック設定へ自動セット」も利用できます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:630` |
| Web UI | テキスト | ワイルドカードドメインを含む場合、外部フックのチャレンジ種別は dns-01 を選択してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:634` |
| Web UI | テキスト | ステップ ${acmeWizardStep} / 4 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:665` |
| Web UI | テキスト | Let's Encrypt(本番: acme-v02) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:715` |
| Web UI | テキスト | Let's Encrypt(ステージング) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:716` |
| Web UI | テキスト | カスタム (${v('acme-custom-url').trim()}) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:718` |
| Web UI | テキスト | HTTP-01(内蔵待受 / ポート ${v('acme-http-port') \|\| 80}) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:721` |
| Web UI | テキスト | HTTP-01(リバースプロキシ専用モード) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:723` |
| Web UI | テキスト | DNS-01(手動 TXT レコード登録・2 ステップ) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:725` |
| Web UI | テキスト | 外部フックスクリプト (${v('acme-hook-ctype')}: ${v('acme-hook-create').trim() \|\| '-'}) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:726` |
| Web UI | テキスト | CA プロバイダ | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:729` |
| Web UI | テキスト | (自動命名) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:730` |
| Web UI | テキスト | 証明書表示名 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:730` |
| Web UI | テキスト | 適用用途 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:731` |
| Web UI | テキスト | 連絡先メール | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:732` |
| Web UI | テキスト | 対象ドメイン | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:733` |
| Web UI | テキスト | 認証方式・設定 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:734` |
| Web UI | テキスト | クリーンアップフック | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:737` |
| Web UI | テキスト | ACME 検証ジョブを開始しています... | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:790` |
| Web UI | テキスト | バックグラウンドで ACME 検証を実行中です... | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:810` |
| Web UI | テキスト | ACME 処理が完了しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:814` |
| Web UI | テキスト | ACME 証明書取得処理で予期しないエラーが発生しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:830` |
| Web UI | テキスト | CA 側の認証状況を再確認しています... | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:862`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:893` |
| Web UI | メッセージ | 認証状況の再確認に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:884` |
| Web UI | テキスト | 認証状況を再確認し、証明書の発行を完了しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:900` |
| Web UI | テキスト | 状況の再確認中にエラーが発生しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:907` |
| Web UI | テキスト | DNS-01 バックグラウンド検証を開始しています... | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:942` |
| Web UI | メッセージ | ACME サーバーによる DNS-01 検証の開始に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:963` |
| Web UI | テキスト | DNS 反映と ACME 検証をバックグラウンドで実行中... | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:972` |
| Web UI | テキスト | DNS-01 証明書の発行が完了しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:979` |
| Web UI | テキスト | DNS-01 検証完了処理中にエラーが発生しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme.js:986` |
| Web UI | テキスト | セキュリティ注意: SSH パスワードは Tera Term の getpassword により passwdfile へ暗号化保存して利用します。未作成の場合は初回のみ対話実行でパスワードを登録し、スクリプトおよびパスワードファイルの NTFS/ACL 権限をサービス実行アカウントのみに限定してください。公開鍵認証の利用を推奨します。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:140` |
| Web UI | テキスト | セキュリティ警告: SSH パスワードは自動埋め込みせず として出力しています。スクリプトを配置先へ保存した後、管理者ご自身でプレースホルダーを実パスワードへ書き換え、配置フォルダ(.ttl/.ps1)の NTFS/ACL 権限をサービス実行アカウントのみに限定してください。公開鍵認証の利用を推奨します。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:141` |
| Web UI | テキスト | セキュリティ注意: 秘密鍵のパスフレーズは Tera Term の getpassword により passwdfile へ暗号化保存して利用します。未作成の場合は初回のみ対話実行でパスフレーズを登録し、秘密鍵・スクリプト・パスワードファイルの NTFS/ACL 権限をサービス実行アカウントのみに限定してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:144` |
| Web UI | テキスト | セキュリティ注意: スクリプトおよび秘密鍵・TSIG 鍵ファイルはサービス実行アカウントのみ読み取り可能なフォルダへ配置し、不要なアカウントからの参照を禁止してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:146`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:157` |
| Web UI | テキスト | Windows DNS TXT レコード作成スクリプト (PowerShell) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:180` |
| Web UI | テキスト | Windows DNS TXT レコード削除スクリプト (PowerShell) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:185` |
| Web UI | テキスト | BIND / nsupdate TXT レコード追加スクリプト (PowerShell) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:207` |
| Web UI | テキスト | BIND / nsupdate TXT レコード削除スクリプト (PowerShell) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:212` |
| Web UI | テキスト | HTTP-01 SMB 共有フォルダ検証ファイル配置スクリプト (PowerShell) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:223` |
| Web UI | テキスト | HTTP-01 SMB 共有フォルダ検証ファイル削除スクリプト (PowerShell) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:228` |
| Web UI | テキスト | HTTP-01 scp ファイル転送スクリプト (PowerShell) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:240` |
| Web UI | テキスト | HTTP-01 SSH ファイル削除スクリプト (PowerShell) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:245` |
| Web UI | テキスト | Tera Term マクロ呼び出しラッパー (Create / PowerShell) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:257`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:311` |
| Web UI | テキスト | Tera Term マクロ呼び出しラッパー (Cleanup / PowerShell) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:262`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:316` |
| Web UI | テキスト | 別 Linux Web サーバー HTTP-01 配置用 Tera Term マクロ (.ttl) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:267` |
| Web UI | テキスト | ; 引数: param2=JINRAI_ACME_DOMAIN, param3=JINRAI_ACME_TOKEN, param4=JINRAI_ACME_VALUE | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:270`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:288`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:324`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:342` |
| Web UI | テキスト | 別 Linux Web サーバー HTTP-01 削除用 Tera Term マクロ (.ttl) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:285` |
| Web UI | テキスト | 別 Linux DNS サーバー nsupdate 追加用 Tera Term マクロ (.ttl) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:321` |
| Web UI | テキスト | 別 Linux DNS サーバー nsupdate 削除用 Tera Term マクロ (.ttl) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:339` |
| Web UI | テキスト | 汎用外部フック認証開始スクリプト (PowerShell) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:369` |
| Web UI | テキスト | 汎用外部フッククリーンアップスクリプト (PowerShell) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:374` |
| Web UI | テキスト | Password | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:403`, `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:409` |
| Web UI | テキスト | パスワード保存ファイル(任意): | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:404` |
| Web UI | テキスト | Tera Term の getpassword で使用するパスワードファイルのパスを指定すると、暗号化保存ファイル経由で接続します。未作成の場合は初回実行時に Tera Term 側で入力ダイアログが表示され、暗号化保存されます。空欄時は手動プレースホルダーが出力されます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:410` |
| Web UI | テキスト | ${esc(f.fileName)} ${esc(f.description)} コピー ダウンロード ${esc(f.content)} | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:425` |
| Web UI | テキスト | ${f.fileName} の内容をクリップボードへコピーしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:454` |
| Web UI | テキスト | ${f.fileName} をダウンロードしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:480` |
| Web UI | テキスト | フック設定へ自動セットしました (${ct}): create=${createPath} / cleanup=${cleanupPath} | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:509` |
| Web UI | テキスト | 外部フック設定へ配置パスを反映しました (${ct}) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-hooks.js:511` |
| Web UI | テキスト | ACME 検証診断ログをコピーしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:104` |
| Web UI | テキスト | 進捗ログなし | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:141` |
| Web UI | テキスト | Succeeded | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:204` |
| Web UI | テキスト | 検証成功・発行完了 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:205` |
| Web UI | テキスト | 検証失敗 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:207` |
| Web UI | テキスト | 中止済み | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:209` |
| Web UI | テキスト | ログをクリア | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:213` |
| Web UI | テキスト | 完了ログを閉じる(クリア) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:213` |
| Web UI | ボタン | エラーログを閉じる(クリア) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:231` |
| Web UI | ボタン | 完了ログを閉じる(クリア) | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:231` |
| Web UI | ボタン | Succeeded | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:231` |
| Web UI | テキスト | ${elapsedSec} 秒 / ${timeoutSec} 秒 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:254` |
| Web UI | テキスト | CA 詳細: ${prog.acmeErrorDetail \|\| ''} ${prog.acmeErrorType ? | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:274` |
| Web UI | テキスト | 案内: ZeroSSL 等の CA 側で検証に時間がかかっている場合があります。しばらく待ってから一覧の「認証状況を再確認」ボタンをお試しください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:276` |
| Web UI | テキスト | ACME 検証に成功し、証明書を発行しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:315` |
| Web UI | テキスト | ACME 検証に失敗しました。詳細は進捗ログをご確認ください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:323` |
| Web UI | メッセージ | 検証進捗のクリアに失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:373` |
| Web UI | メッセージ | ウィザードの中止処理に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:390` |
| Web UI | テキスト | ウィザードを中止し、入力内容・検証進捗および待機中の DNS-01 チャレンジをリセットしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/certificates-acme-progress.js:396` |
| Desktop UI | メッセージ | [Desktop] POST {relativeUrl} が 120 秒でタイムアウトしました。サーバーは稼働中です。 | `src/JinraiFTPD.Desktop/Services/ManagementApiClient.Certificates.cs:307` |
| Desktop UI | メッセージ | 0 秒 / 180 秒 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:58`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:490`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:526` |
| Desktop UI | メッセージ | 完了ログを閉じる(クリア) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:83` |
| Desktop UI | メッセージ | ログをクリア | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:84` |
| Desktop UI | メッセージ | 証明書の発行が完了しました。内容を確認したら「完了ログを閉じる(クリア)」ボタンで非表示にできます。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:90` |
| Desktop UI | メッセージ | ACME 検証ジョブを開始しています... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:120` |
| Desktop UI | メッセージ | バックグラウンドで ACME 検証を実行中です... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:175` |
| Desktop UI | メッセージ | ACME 証明書の取得に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:182` |
| Desktop UI | メッセージ | 検証進捗のクリアに失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:296` |
| Desktop UI | メッセージ | ACME 検証診断ログをクリップボードへコピーしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:321` |
| Desktop UI | メッセージ | この証明書の検証進捗ログはありません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:518` |
| Desktop UI | ラベル | 進捗ログなし | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:520` |
| Desktop UI | メッセージ | 検証成功・発行完了 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:556` |
| Desktop UI | メッセージ | 検証失敗 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:557` |
| Desktop UI | メッセージ | 中止済み | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:558` |
| Desktop UI | メッセージ | 検証実行中... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:559` |
| Desktop UI | メッセージ | {elapsedSec} 秒 / {timeoutSec} 秒 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:566` |
| Desktop UI | メッセージ | CA 詳細: {prog.AcmeErrorDetail ?? string.Empty} {(string.IsNullOrWhiteSpace(prog.AcmeErrorType) ? string.Empty : $ | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:578` |
| Desktop UI | メッセージ | 案内: ZeroSSL 等の CA 側で検証に時間がかかっている場合があります。しばらく待ってから一覧の「認証状況を再確認」ボタンをお試しください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:580` |
| Desktop UI | メッセージ | DNS 反映と ACME 検証を実行中...(最大 180 秒) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:604` |
| Desktop UI | メッセージ | ACME 検証に成功し、証明書を発行しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:626` |
| Desktop UI | メッセージ | ACME 検証に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:635`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:637` |
| Desktop UI | メッセージ | CA 側の認証状況を再確認しています... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:663`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:689` |
| Desktop UI | メッセージ | 認証状況の再確認に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:696` |
| Desktop UI | メッセージ | DNS-01 バックグラウンド検証を開始しています... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:728` |
| Desktop UI | メッセージ | DNS 反映と ACME 検証をバックグラウンドで実行中... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:754` |
| Desktop UI | メッセージ | ACME サーバーによる DNS-01 検証に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeProgress.cs:761` |
| Desktop UI | ラベル | EAB を自動取得 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:73` |
| Desktop UI | ラベル | 取得中... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:73` |
| Desktop UI | ラベル | ステップ {AcmeWizardStep} / 4 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:150` |
| Desktop UI | メッセージ | 1. DNS-01: Windows DNS サーバー(PowerShell) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:176` |
| Desktop UI | メッセージ | 3. HTTP-01: 別 Web サーバーへ転送(SMB / scp PowerShell) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:178` |
| Desktop UI | メッセージ | 4. HTTP-01: Tera Term マクロ(別 Linux Web サーバー SSH 自動配置・4ファイル) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:179` |
| Desktop UI | メッセージ | 5. DNS-01: Tera Term マクロ(別 Linux DNS サーバー SSH nsupdate・4ファイル) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:180` |
| Desktop UI | メッセージ | 6. 汎用カスタムテンプレート(PowerShell) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:181` |
| Desktop UI | メッセージ | パスフレーズ保存ファイル(任意): | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:241` |
| Desktop UI | メッセージ | パスワード保存ファイル(任意): | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:242` |
| Desktop UI | メッセージ | 秘密鍵にパスフレーズがある場合、Tera Term の getpassword で使用するパスワードファイルのパスを指定します。未作成の場合は初回実行時に Tera Term 側で入力ダイアログが表示され、暗号化保存されます。パスフレーズなしの鍵の場合は空欄にしてください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:246` |
| Desktop UI | メッセージ | Tera Term の getpassword で使用するパスワードファイルのパスを指定すると、暗号化保存ファイル経由で接続します。未作成の場合は初回実行時に Tera Term 側で入力ダイアログが表示され、暗号化保存されます。空欄時は手動プレースホルダーが出力されます。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:247` |
| Desktop UI | メッセージ | ※ 管理画面の証明書が切り替わるため、取得完了後に再接続や『自己署名 TLS 証明書を許可』の確認が必要になる場合があります。Let's Encrypt ステージング証明書のため信頼エラーが発生します。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:278` |
| Desktop UI | メッセージ | ※ 管理画面の証明書が切り替わるため、取得完了後に再接続や TLS 証明書の確認が必要になる場合があります。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:279` |
| Desktop UI | メッセージ | Let's Encrypt(本番: acme-v02) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:329` |
| Desktop UI | メッセージ | Let's Encrypt(ステージング / テスト用) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:330` |
| Desktop UI | メッセージ | ZeroSSL(DV90 + EAB 必須 / 実験的・動作保証なし) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:331` |
| Desktop UI | メッセージ | カスタム ACME Directory URL | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:332` |
| Desktop UI | メッセージ | ウィザードの中止処理に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:495` |
| Desktop UI | メッセージ | ウィザードを中止し、入力内容・検証進捗および待機中の DNS-01 チャレンジをリセットしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:506` |
| Desktop UI | メッセージ | 前回取得した ZeroSSL EAB 認証情報を入力欄へセットしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:535` |
| Desktop UI | メッセージ | 前回の作業途中から再開しています(最終保存: {FormatUiDateTime(resumed, "yyyy/MM/dd HH:mm:ss")}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:647` |
| Desktop UI | メッセージ | 自動保存済み {FormatUiDateTime(saved, "HH:mm:ss")} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:656` |
| Desktop UI | メッセージ | Step 1 右側の「連絡先メールアドレス」欄へ有効なメールアドレスを入力してから実行してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:814` |
| Desktop UI | メッセージ | ZeroSSL API キーを入力してから実行してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:821` |
| Desktop UI | メッセージ | ZeroSSL から EAB 認証情報を取得しています... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:827` |
| Desktop UI | メッセージ | ZeroSSL EAB の自動取得に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:838` |
| Desktop UI | メッセージ | {err} 下部の「ZeroSSL 管理画面から手動で EAB を取得する手順」もご確認ください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:840` |
| Desktop UI | メッセージ | ZeroSSL EAB 認証情報を自動取得し、上の EAB KID / HMAC Key 欄へセットしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:851` |
| Desktop UI | メッセージ | フック設定へ自動セットしました ({paths.ChallengeType}): create={paths.CreateScriptPath} / cleanup={paths.CleanupScriptPath} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:874` |
| Desktop UI | メッセージ | 外部フック設定へ配置パスを反映しました ({paths.ChallengeType}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:875` |
| Desktop UI | メッセージ | {file.FileName} の内容をクリップボードへコピーしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:894` |
| Desktop UI | メッセージ | ファイル保存ダイアログは現在の環境では利用できません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:908` |
| Desktop UI | メッセージ | {file.FileName} を保存しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:915` |
| Desktop UI | メッセージ | HTTP-01 内蔵待受 (ポート: {AcmeHttpPort}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:961` |
| Desktop UI | メッセージ | HTTP-01 リバースプロキシ専用 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:962` |
| Desktop UI | メッセージ | DNS-01 手動 TXT レコード登録(2ステップ) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:963` |
| Desktop UI | メッセージ | 外部フックスクリプト ({AcmeHookChallengeType}: {AcmeHookCreateScriptPath.Trim()}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:964` |
| Desktop UI | メッセージ | CA プロバイダ : {caSummary} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:969` |
| Desktop UI | メッセージ | 証明書表示名 : {(string.IsNullOrWhiteSpace(AcmeCertName) ? "(自動命名)" : AcmeCertName.Trim())} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:970` |
| Desktop UI | メッセージ | 適用用途 : {AcmeUsage} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:971` |
| Desktop UI | メッセージ | 連絡先メール : {AcmeEmail.Trim()} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:972` |
| Desktop UI | メッセージ | 対象ドメイン : {(domains.Count > 0 ? string.Join(", ", domains) : "-")} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:973` |
| Desktop UI | メッセージ | 認証方式・詳細: {challengeSummary} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:974` |
| Desktop UI | メッセージ | Cleanupフック : {AcmeHookCleanupScriptPath.Trim()} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.AcmeWizard.cs:977` |
| Desktop UI | メッセージ | 実行中 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:62` |
| Desktop UI | メッセージ | 完了 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:63` |
| Desktop UI | メッセージ | 失敗 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:64` |
| Desktop UI | メッセージ | 中止 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:65` |
| Desktop UI | メッセージ | PEM 証明書を読み込むか貼り付けるとドメイン・有効期限・鍵整合性を表示します。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:93`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:450` |
| Desktop UI | ラベル | 再読み込み | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:117` |
| Desktop UI | ラベル | 読込中... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:117` |
| Desktop UI | メッセージ | 登録済み証明書はありません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:138` |
| Desktop UI | メッセージ | 読み込み中... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:151`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:159`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:372`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:376` |
| Desktop UI | メッセージ | ウィザードドラフトの復元に失敗しました: {draftEx.Message} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:258` |
| Desktop UI | メッセージ | 証明書一覧の取得に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:281` |
| Desktop UI | メッセージ | 管理画面の TLS 証明書が無効状態だったためフォールバック証明書へ切り替わりました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:296` |
| Desktop UI | メッセージ | 管理画面の TLS 証明書が無効状態だったためフォールバック証明書 '{overview.FallbackManagementCertificateName}' へ切り替わりました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:297` |
| Desktop UI | メッセージ | 管理画面の TLS 証明書を再反映しました。新しい証明書で再接続してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:298` |
| Desktop UI | メッセージ | システム既定自己署名証明書 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:321` |
| Desktop UI | メッセージ | 無効な FTPS 証明書を検出し、フォールバック証明書 '{ftpsTarget}' へ切り替えました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:324` |
| Desktop UI | メッセージ | 証明書一覧を更新しました({timeText}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:336` |
| Desktop UI | メッセージ | サーバーへの接続が切断されました: {ex.Message} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:352` |
| Desktop UI | メッセージ | 証明書一覧の読み込みに失敗しました: {ex.Message} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:362` |
| Desktop UI | メッセージ | 取得失敗 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:374`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:378`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:392`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:393` |
| Desktop UI | メッセージ | 未設定 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:374`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:378`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:1054` |
| Desktop UI | メッセージ | 証明書一覧を取得できませんでした: {errorMessage} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:397` |
| Desktop UI | メッセージ | PEM 証明書ファイルを選択 (.pem / .crt) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:419` |
| Desktop UI | メッセージ | PEM 秘密鍵ファイルを選択 (.key / .pem) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:434` |
| Desktop UI | メッセージ | 有効な PEM 証明書として解析できませんでした。形式をご確認ください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:458` |
| Desktop UI | メッセージ | 秘密鍵未入力 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:463` |
| Desktop UI | メッセージ | 不一致 ({errMsg}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:468` |
| Desktop UI | メッセージ | 一致 (OK) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:468` |
| Desktop UI | メッセージ | ドメイン: {string.Join(", ", meta.Domains)} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:475` |
| Desktop UI | メッセージ | 発行者: {meta.Issuer} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:476` |
| Desktop UI | メッセージ | 有効期限: {expStr}(残り {rem} 日) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:477` |
| Desktop UI | メッセージ | 秘密鍵チェック: {keyStatus} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:478` |
| Desktop UI | メッセージ | ・{e} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:497` |
| Desktop UI | メッセージ | 証明書表示名を入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:515` |
| Desktop UI | メッセージ | 証明書表示名は 256 文字以内で入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:519` |
| Desktop UI | メッセージ | PEM 証明書を入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:524` |
| Desktop UI | メッセージ | PEM 証明書の形式が正しくありません。-----BEGIN CERTIFICATE----- から始まる有効な PEM データを入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:528` |
| Desktop UI | メッセージ | PEM 秘密鍵を入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:533` |
| Desktop UI | メッセージ | PEM 秘密鍵の形式が正しくありません。有効な PEM 形式の秘密鍵データを入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:537` |
| Desktop UI | メッセージ | 証明書のインポートに失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:581` |
| Desktop UI | メッセージ | 証明書 '{CertName}' をインポートしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:587` |
| Desktop UI | メッセージ | ACME 証明書の更新・再取得ジョブを開始しています... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:619` |
| Desktop UI | メッセージ | バックグラウンドで証明書を更新中です... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:646` |
| Desktop UI | メッセージ | 証明書の再取得に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:653` |
| Desktop UI | メッセージ | 証明書の失効 (Revoke) に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:743` |
| Desktop UI | メッセージ | 管理画面の TLS 証明書がフォールバック証明書へ切り替わりました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:756` |
| Desktop UI | メッセージ | 管理画面の TLS 証明書がフォールバック証明書 '{res.FallbackManagementCertificateName}' へ切り替わりました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:757` |
| Desktop UI | メッセージ | (FTPS フォールバック先: {res.FallbackFtpsCertificateName}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:776` |
| Desktop UI | メッセージ | 証明書の削除に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:798` |
| Desktop UI | メッセージ | 証明書 '{row.Name}' を削除しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:804` |
| Desktop UI | メッセージ | コピーしました: {value} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:822` |
| Desktop UI | メッセージ | BIND9 ゾーンファイル形式の TXT レコードをコピーしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:839` |
| Desktop UI | メッセージ | 反映確認用 dig コマンドをコピーしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:856` |
| Desktop UI | メッセージ | 検証エラー詳細ログをクリップボードへコピーしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:873` |
| Desktop UI | メッセージ | 対象ドメイン : {err.TargetDomain} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:906` |
| Desktop UI | メッセージ | 期待 TXT レコード : {err.ExpectedTxtRecordName} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:908` |
| Desktop UI | メッセージ | 期待 TXT 値 : {err.ExpectedTxtValue} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:910` |
| Desktop UI | メッセージ | ACME ステータス : {err.AcmeStatus} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:912` |
| Desktop UI | メッセージ | CA エラー種別 : {err.AcmeErrorType} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:914` |
| Desktop UI | メッセージ | CA エラー詳細 : {err.AcmeErrorDetail} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:916` |
| Desktop UI | メッセージ | --- 時系列診断ログ --- | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:920` |
| Desktop UI | メッセージ | 証明書の適用に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:949` |
| Desktop UI | メッセージ | 証明書を {usage} へ適用しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:955` |
| Desktop UI | メッセージ | FTPS適用中 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:997` |
| Desktop UI | メッセージ | 管理画面適用中 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:998` |
| Desktop UI | メッセージ | 手動インポート | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:1003` |
| Desktop UI | メッセージ | 登録済み証明書はありません(上段の既定自己署名証明書で稼働中) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:1048` |
| Desktop UI | メッセージ | 自己署名 (既定) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:1066` |
| Desktop UI | メッセージ | 手動 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:1067` |
| Desktop UI | メッセージ | 失効済 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:1093`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:1104` |
| Desktop UI | メッセージ | 認証待機中 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:1094` |
| Desktop UI | メッセージ | 期限切れ ({days}日) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:1095` |
| Desktop UI | メッセージ | 残り {days} 日 (更新推奨) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:1096` |
| Desktop UI | メッセージ | 残り {days} 日 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:1097` |
| Desktop UI | メッセージ | 適用中 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:1102` |
| Desktop UI | メッセージ | 待機中 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:1103` |
| Desktop UI | メッセージ | 期限切れ | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:1105` |
| Desktop UI | メッセージ | 待機 / 非適用 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Certificates.cs:1106` |
| Desktop UI | 見出し | TLS 証明書管理 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2510` |
| Desktop UI | 見出し | 検証エラー詳細ログを表示 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2537` |
| Desktop UI | ラベル | ログをコピー | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2548`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2639` |
| Desktop UI | テキスト | ACME / CA 検証診断ログ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2552` |
| Desktop UI | ボタン | パネルを閉じる(非表示) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2575`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2661` |
| Desktop UI | 見出し | ACME 検証進捗 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2590` |
| Desktop UI | テキスト | 対象ドメイン: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2616`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2688`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2704`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3302` |
| Desktop UI | テキスト | 試行回数: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2617` |
| Desktop UI | テキスト | 経過時間: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2618` |
| Desktop UI | テキスト | ACME ステータス: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2619` |
| Desktop UI | テキスト | 時系列診断ログ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2643` |
| Desktop UI | 見出し | FTPS サーバー用アクティブ証明書 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2684` |
| Desktop UI | テキスト | 表示名: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2687`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2703` |
| Desktop UI | テキスト | 発行者: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2689`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2705` |
| Desktop UI | テキスト | 有効期限: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2691`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2707` |
| Desktop UI | 見出し | 管理画面(Web UI / API)用アクティブ証明書 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2700` |
| Desktop UI | 見出し | 登録済み TLS 証明書一覧 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2717` |
| Desktop UI | テキスト | 進捗 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2722` |
| Desktop UI | テキスト | 表示名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2723` |
| Desktop UI | テキスト | 用途 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2724` |
| Desktop UI | テキスト | ドメイン | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2725` |
| Desktop UI | テキスト | 発行者 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2726` |
| Desktop UI | テキスト | 取得方式 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2727` |
| Desktop UI | テキスト | 有効期限 / 残日数 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2728` |
| Desktop UI | テキスト | 状態 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2729` |
| Desktop UI | テキスト | 操作 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2730` |
| Desktop UI | テキスト | 証明書一覧を読み込み中... | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2735` |
| Desktop UI | ボタン | FTPS適用 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2779` |
| Desktop UI | ボタン | 管理画面適用 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2793` |
| Desktop UI | ボタン | DNS検証完了 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2807` |
| Desktop UI | ボタン | 認証状況を再確認 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2815`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3350` |
| Desktop UI | ボタン | 更新/再取得 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2825` |
| Desktop UI | ボタン | 失効(Revoke) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2833` |
| Desktop UI | ボタン | 削除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2841` |
| Desktop UI | ボタン | 無料証明書を取得 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2866` |
| Desktop UI | ボタン | 既存証明書を手動インポート | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2867` |
| Desktop UI | ボタン | ウィザードを中止 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2876` |
| Desktop UI | テキスト | 入力中のウィザード情報および待機中の DNS-01 チャレンジを破棄して最初からやり直しますか？ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2886` |
| Desktop UI | ボタン | 破棄して最初からやり直す | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2888` |
| Desktop UI | ボタン | キャンセル | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2889`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5635` |
| Desktop UI | ラベル | 1. CA & 基本情報 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2899`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2903` |
| Desktop UI | ラベル | 2. 認証方式の選択 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2908`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2912` |
| Desktop UI | ラベル | 3. 方式別の詳細設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2917`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2921` |
| Desktop UI | ラベル | 4. 更新設定 & 確認・実行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2925`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2928` |
| Desktop UI | テキスト | レート制限のご注意: 動作テスト時は「LetsEncryptStaging」をご利用ください。本番 CA には週あたりの発行制限があり、証明書を失効 (Revoke) しても本番レート制限はリセットされません。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2939` |
| Desktop UI | テキスト | ZeroSSL に関するご注意: ZeroSSL は現在実験的サポートであり、正常に動作する保証がありません。無料枠ではワイルドカード証明書が発行できない等の制限もあります。本番運用・動作確認には「Let's Encrypt」のご利用を推奨します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2942` |
| Desktop UI | テキスト | CA プロバイダ: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2946` |
| Desktop UI | テキスト | カスタム ACME Directory URL: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2952` |
| Desktop UI | プレースホルダー | https://ca.example.com/acme/directory | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2953` |
| Desktop UI | テキスト | ZeroSSL EAB KID / HMAC Key: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2957` |
| Desktop UI | プレースホルダー | EAB Key Identifier | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2958` |
| Desktop UI | プレースホルダー | EAB HMAC Key (Base64Url) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2959` |
| Desktop UI | テキスト | ZeroSSL EAB 認証情報の自動取得 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2964` |
| Desktop UI | ラベル | メールアドレスで自動取得(アカウント不要・推奨) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2969` |
| Desktop UI | ラベル | ZeroSSL API キーで自動取得(アカウント紐付け) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2975` |
| Desktop UI | プレースホルダー | ZeroSSL API キー (Developer Key) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2977` |
| Desktop UI | ボタン | 前回の EAB を再利用 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2985` |
| Desktop UI | テキスト | 取得した EAB 認証情報は再利用できます。ZeroSSL 側で 1 日あたりの新規発行回数に制限があるため、取得済みの値をそのままお使いいただけます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:2997` |
| Desktop UI | 見出し | ZeroSSL 管理画面から手動で EAB を取得する手順 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3003` |
| Desktop UI | テキスト | 1. ZeroSSL 管理画面(https://app.zerossl.com/)へログインします。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3005` |
| Desktop UI | テキスト | 2. 左側メニューの「Developer」を開きます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3006` |
| Desktop UI | テキスト | 3. ページ下部の「EAB Credentials for ACME Clients」セクションにある「Generate」ボタンをクリックします。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3007` |
| Desktop UI | テキスト | 4. 生成された EAB KID と EAB HMAC Key をコピーし、上の入力欄へ貼り付けます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3008` |
| Desktop UI | テキスト | 適用用途: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3013` |
| Desktop UI | テキスト | 証明書表示名(空欄時は自動命名): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3017` |
| Desktop UI | プレースホルダー | 例: Let's Encrypt 本番 FTPS | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3018` |
| Desktop UI | テキスト | 連絡先メールアドレス(必須): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3019` |
| Desktop UI | プレースホルダー | admin@example.com | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3020` |
| Desktop UI | テキスト | 対象ドメイン名(必須・カンマ区切りで複数指定可): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3021` |
| Desktop UI | プレースホルダー | ftp.example.com, files.example.com | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3022` |
| Desktop UI | テキスト | サーバーのネットワーク構成に合わせて、ドメイン所有権の確認(チャレンジ)方式を選択してください。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3029` |
| Desktop UI | ラベル | ① HTTP-01(内蔵待受) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3037` |
| Desktop UI | テキスト | 推奨環境: 自 PC でポート 80 を受けられる環境向け。認証時のみ一時リスナーを起動し /.well-known/acme-challenge/{token} へ応答します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3039` |
| Desktop UI | ラベル | ② HTTP-01(Webroot / 共有フォルダ配置) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3048` |
| Desktop UI | テキスト | 推奨環境: NAT 内の別 Web サーバー(共有フォルダ配置・リバースプロキシ転送)向け。検証ファイルを自動配置・削除します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3050` |
| Desktop UI | ラベル | ③ DNS-01(手動 TXT レコード登録・2ステップ) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3059` |
| Desktop UI | テキスト | 推奨環境はポート 80 開放不要・ワイルドカード可・手動 2 ステップ方式です。表示される TXT 値を DNS へ登録後、検証を実行します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3061` |
| Desktop UI | ラベル | ④ 外部フックスクリプト(DNS-01 / HTTP-01 自動連携) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3070` |
| Desktop UI | テキスト | 推奨環境: NAT 内の別 DNS / Web サーバーへ自動反映したい環境向け。PowerShell や Tera Term マクロ等で自動連携します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3072` |
| Desktop UI | 見出し | HTTP-01(内蔵待受)設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3082` |
| Desktop UI | テキスト | 待受ポート (1〜65535): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3083` |
| Desktop UI | テキスト | 認証時のみ一時リスナーを起動し /.well-known/acme-challenge/{token} へ応答します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3085` |
| Desktop UI | 見出し | HTTP-01(Webroot / 共有フォルダ配置)設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3091` |
| Desktop UI | テキスト | Webroot / 共有フォルダパス (例: \\web-pc\webroot): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3092` |
| Desktop UI | プレースホルダー | C:\inetpub\wwwroot または \\web-pc\webroot | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3094` |
| Desktop UI | ツールチップ | サーバー上のフォルダを参照して追加 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3095` |
| Desktop UI | ラベル | リバースプロキシ転送(Kestrel 内蔵応答)のみを使用する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3097` |
| Desktop UI | 見出し | DNS-01(手動 TXT レコード登録・2 ステップ) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3103` |
| Desktop UI | テキスト | 追加の事前設定はありません。Step 4 で実行すると表示される _acme-challenge.<domain> TXT レコードを DNS へ登録し、その後「DNS 登録完了・検証を実行」を押してください。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3104` |
| Desktop UI | 見出し | 外部フックスクリプト詳細設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3110` |
| Desktop UI | ボタン | モード A: 既存スクリプトパスを直接指定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3112` |
| Desktop UI | ボタン | モード B: サンプルスクリプト生成ビルダー | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3113` |
| Desktop UI | テキスト | チャレンジ種別: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3118` |
| Desktop UI | テキスト | 認証開始フック (create スクリプト / 実行ファイル・必須): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3120` |
| Desktop UI | プレースホルダー | 例: C:\JinraiFTPD\scripts\acme-create.ps1 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3121` |
| Desktop UI | テキスト | クリーンアップフック (cleanup パス・任意): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3122` |
| Desktop UI | プレースホルダー | 例: C:\JinraiFTPD\scripts\acme-cleanup.ps1 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3123` |
| Desktop UI | テキスト | 追加引数テンプレート(任意): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3124` |
| Desktop UI | プレースホルダー | 例: -Domain {domain} -Value {value} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3125` |
| Desktop UI | テキスト | 実行時環境変数: JINRAI_ACME_DOMAIN / JINRAI_ACME_TOKEN / JINRAI_ACME_VALUE / JINRAI_ACME_CHALLENGE_TYPE | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3126` |
| Desktop UI | テキスト | サンプルテンプレート選択: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3131` |
| Desktop UI | テキスト | DNS サーバー名 / IP: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3143` |
| Desktop UI | テキスト | TSIG 秘密鍵パス: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3145` |
| Desktop UI | テキスト | DNS ゾーン名: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3149` |
| Desktop UI | テキスト | nsupdate 実行ファイルパス: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3151` |
| Desktop UI | テキスト | 転送方式 (Smb / Scp): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3160` |
| Desktop UI | テキスト | 転送先 Webroot パス (例: \\web-pc\webroot): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3164` |
| Desktop UI | テキスト | SSH 秘密鍵ファイルパス: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3169` |
| Desktop UI | テキスト | 接続先 SSH ホスト名 / IP: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3177` |
| Desktop UI | テキスト | SSH ユーザー名: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3179` |
| Desktop UI | テキスト | 秘密鍵ファイルパス: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3181` |
| Desktop UI | プレースホルダー | 例: C:\JinraiFTPD\scripts\passwd.dat | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3184` |
| Desktop UI | テキスト | リモート Webroot パス: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3186` |
| Desktop UI | テキスト | SSH ポート: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3190` |
| Desktop UI | テキスト | SSH 認証方式 (KeyFile 推奨 / Password): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3192` |
| Desktop UI | テキスト | ttpmacro.exe パス(Tera Term 5 既定): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3194` |
| Desktop UI | プレースホルダー | 例: C:\Program Files\teraterm5\ttpmacro.exe | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3195` |
| Desktop UI | テキスト | 旧版例: C:\Program Files (x86)\teraterm\ttpmacro.exe(実行時は自動フォールバック探索) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3196` |
| Desktop UI | テキスト | リモート TSIG 鍵パス(任意): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3197` |
| Desktop UI | テキスト | 想定チャレンジ種別: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3204` |
| Desktop UI | テキスト | サーバー側配置先フォルダ(保存先パスから create / cleanup パスを自動セット): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3216` |
| Desktop UI | プレースホルダー | C:\JinraiFTPD\scripts | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3218` |
| Desktop UI | ツールチップ | サーバー上のフォルダを参照 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3219` |
| Desktop UI | ボタン | 配置先パスをフック設定へ自動セット | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3220` |
| Desktop UI | ボタン | コピー | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3234`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3305`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3309`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3335` |
| Desktop UI | ボタン | 保存 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3237` |
| Desktop UI | 見出し | 自動更新・適用オプション | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3261` |
| Desktop UI | ラベル | 自動更新を有効にする(更新残日数:) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3263` |
| Desktop UI | ラベル | 取得完了後すぐに適用する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3266` |
| Desktop UI | 見出し | 入力内容の確認サマリー | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3271` |
| Desktop UI | ボタン | 無料証明書を取得する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3283` |
| Desktop UI | ボタン | ← 戻る | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3288` |
| Desktop UI | ボタン | 次へ → | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3289` |
| Desktop UI | 見出し | DNS-01 手動チャレンジ待機中(ステップ 2) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3296` |
| Desktop UI | テキスト | TXT レコード名: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3304` |
| Desktop UI | テキスト | TXT 値: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3308` |
| Desktop UI | ボタン | BIND9 形式でコピー | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3321` |
| Desktop UI | 見出し | BIND9 ゾーンファイル形式(コピペ用) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3322` |
| Desktop UI | テキスト | ※ ゾーンファイルへ追記後、SOA シリアルを更新して rndc reload 等で反映してください。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3331` |
| Desktop UI | テキスト | 反映確認コマンド例: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3333` |
| Desktop UI | ボタン | DNS 登録完了・検証を実行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3349` |
| Desktop UI | プレースホルダー | 証明書表示名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3364` |
| Desktop UI | ラベル | 登録後すぐに適用する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3366` |
| Desktop UI | テキスト | PEM 証明書: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3368` |
| Desktop UI | ボタン | ファイルから読み込み (.pem / .crt) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3369` |
| Desktop UI | プレースホルダー | -----BEGIN CERTIFICATE----- | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3371` |
| Desktop UI | テキスト | PEM 秘密鍵: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3373` |
| Desktop UI | ボタン | ファイルから読み込み (.key / .pem) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3374` |
| Desktop UI | プレースホルダー | -----BEGIN PRIVATE KEY----- | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3376` |
| Desktop UI | ボタン | 証明書内容をプレビュー | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3378` |
| Desktop UI | ボタン | 証明書インポート | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3379` |
| Desktop UI | 見出し | インポート証明書プレビュー | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3384` |
| Desktop UI | 見出し | ACME 証明書の失効(Revoke) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5628` |
| Desktop UI | テキスト | CA へ失効通知を送信します。失効後は元に戻せません。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5630` |
| Desktop UI | テキスト | 失効理由 (RFC 5280): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5631` |
| Desktop UI | ラベル | 失効後にそのまま同じ設定で再取得する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5633` |
| Desktop UI | ボタン | 失効 (Revoke) を実行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5636` |
| バックエンド | メッセージ | ACME CA プロバイダまたはカスタム Directory URL を正しく指定してください。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:313`, `src/JinraiFTPD.Core/TlsCertificateHelper.cs:357` |
| バックエンド | メッセージ | ACME Directory URL は https:// から始まる有効な URL を指定してください。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:318`, `src/JinraiFTPD.Core/TlsCertificateHelper.cs:362` |
| バックエンド | メッセージ | ZeroSSL を利用する場合は EAB KID および EAB HMAC Key の両方が必須です。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:325`, `src/JinraiFTPD.Core/TlsCertificateHelper.cs:375` |
| バックエンド | メッセージ | 証明書用途は Ftps / ManagementHttps / Both のいずれかを指定してください。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:331`, `src/JinraiFTPD.Core/TlsCertificateHelper.cs:381` |
| バックエンド | メッセージ | 有効な連絡先メールアドレスを指定してください。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:337`, `src/JinraiFTPD.Core/TlsCertificateHelper.cs:368` |
| バックエンド | メッセージ | 証明書を取得するドメイン名を 1 つ以上指定してください。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:348`, `src/JinraiFTPD.Core/TlsCertificateHelper.cs:399` |
| バックエンド | メッセージ | 不正なドメイン形式が含まれています: {domain} | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:356`, `src/JinraiFTPD.Core/TlsCertificateHelper.cs:407` |
| バックエンド | メッセージ | ドメイン認証(チャレンジ)方式を選択してください。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:378` |
| バックエンド | メッセージ | ワイルドカードドメイン ({domain}) は HTTP-01 では取得できません。DNS-01 手動または外部フックスクリプト(dns-01)を選択してください。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:388` |
| バックエンド | メッセージ | HTTP-01 内蔵待受ポートは 1 〜 65535 の範囲で指定してください。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:417`, `src/JinraiFTPD.Core/TlsCertificateHelper.cs:424` |
| バックエンド | メッセージ | HTTP-01(Webroot / 共有フォルダ)では Webroot パスを指定するか、リバースプロキシ専用モードを有効にしてください。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:424`, `src/JinraiFTPD.Core/TlsCertificateHelper.cs:431` |
| バックエンド | メッセージ | Webroot パスに不正な制御文字が含まれています。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:428`, `src/JinraiFTPD.Core/TlsCertificateHelper.cs:435` |
| バックエンド | メッセージ | 外部フックスクリプト方式では認証開始フック (create) のパスを指定してください。サンプル生成ビルダーの「配置先パスをフック設定へ自動セット」も利用できます。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:438` |
| バックエンド | メッセージ | 認証開始フックパスに不正な制御文字が含まれています。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:442`, `src/JinraiFTPD.Core/TlsCertificateHelper.cs:446` |
| バックエンド | メッセージ | クリーンアップフックパスに不正な制御文字が含まれています。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:447`, `src/JinraiFTPD.Core/TlsCertificateHelper.cs:451` |
| バックエンド | メッセージ | 外部フックのチャレンジ種別は dns-01 または http-01 を指定してください。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:452`, `src/JinraiFTPD.Core/TlsCertificateHelper.cs:456` |
| バックエンド | メッセージ | ワイルドカードドメインを含む場合、外部フックのチャレンジ種別は dns-01 を指定してください。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:457` |
| バックエンド | メッセージ | チャレンジ方式が選択されていません。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:462` |
| バックエンド | メッセージ | Windows DNS TXT レコード作成スクリプト (PowerShell) | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:503` |
| バックエンド | メッセージ | Windows DNS TXT レコード削除スクリプト (PowerShell) | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:504` |
| バックエンド | メッセージ | BIND / nsupdate TXT レコード追加スクリプト (PowerShell) | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:551` |
| バックエンド | メッセージ | BIND / nsupdate TXT レコード削除スクリプト (PowerShell) | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:552` |
| バックエンド | メッセージ | HTTP-01 SMB 共有フォルダ検証ファイル配置スクリプト (PowerShell) | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:586` |
| バックエンド | メッセージ | HTTP-01 SMB 共有フォルダ検証ファイル削除スクリプト (PowerShell) | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:587` |
| バックエンド | メッセージ | HTTP-01 scp ファイル転送スクリプト (PowerShell) | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:625` |
| バックエンド | メッセージ | HTTP-01 SSH ファイル削除スクリプト (PowerShell) | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:626` |
| バックエンド | メッセージ | ; 引数: param2=JINRAI_ACME_DOMAIN, param3=JINRAI_ACME_TOKEN, param4=JINRAI_ACME_VALUE | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:642`, `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:655`, `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:689`, `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:702` |
| バックエンド | メッセージ | Tera Term マクロ呼び出しラッパー (Create / PowerShell) | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:668`, `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:715` |
| バックエンド | メッセージ | Tera Term マクロ呼び出しラッパー (Cleanup / PowerShell) | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:669`, `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:716` |
| バックエンド | メッセージ | 別 Linux Web サーバー HTTP-01 配置用 Tera Term マクロ (.ttl) | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:670` |
| バックエンド | メッセージ | 別 Linux Web サーバー HTTP-01 削除用 Tera Term マクロ (.ttl) | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:671` |
| バックエンド | メッセージ | 別 Linux DNS サーバー nsupdate 追加用 Tera Term マクロ (.ttl) | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:717` |
| バックエンド | メッセージ | 別 Linux DNS サーバー nsupdate 削除用 Tera Term マクロ (.ttl) | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:718` |
| バックエンド | メッセージ | 汎用外部フック認証開始スクリプト (PowerShell) | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:748` |
| バックエンド | メッセージ | 汎用外部フッククリーンアップスクリプト (PowerShell) | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:749` |
| バックエンド | メッセージ | セキュリティ注意: SSH パスワードは Tera Term の getpassword により passwdfile へ暗号化保存して利用します。未作成の場合は初回のみ対話実行でパスワードを登録し、スクリプトおよびパスワードファイルの NTFS/ACL 権限をサービス実行アカウントのみに限定してください。公開鍵認証の利用を推奨します。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:832` |
| バックエンド | メッセージ | セキュリティ警告: SSH パスワードは自動埋め込みせず {PasswordPlaceholder} として出力しています。スクリプトを配置先へ保存した後、管理者ご自身でプレースホルダーを実パスワードへ書き換え、配置フォルダ(.ttl/.ps1)の NTFS/ACL 権限をサービス実行アカウントのみに限定してください。公開鍵認証の利用を推奨します。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:833` |
| バックエンド | メッセージ | セキュリティ注意: 秘密鍵のパスフレーズは Tera Term の getpassword により passwdfile へ暗号化保存して利用します。未作成の場合は初回のみ対話実行でパスフレーズを登録し、秘密鍵・スクリプト・パスワードファイルの NTFS/ACL 権限をサービス実行アカウントのみに限定してください。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:838` |
| バックエンド | メッセージ | セキュリティ注意: スクリプトおよび秘密鍵・TSIG 鍵ファイルはサービス実行アカウントのみ読み取り可能なフォルダへ配置し、不要なアカウントからの参照を禁止してください。 | `src/JinraiFTPD.Core/AcmeHookScriptGenerator.cs:841` |
| バックエンド | メッセージ | 証明書 PEM および秘密鍵 PEM の両方を入力してください。 | `src/JinraiFTPD.Core/TlsCertificateHelper.cs:192` |
| バックエンド | メッセージ | 秘密鍵を証明書へ関連付けられませんでした。 | `src/JinraiFTPD.Core/TlsCertificateHelper.cs:200` |
| バックエンド | メッセージ | 対応していない秘密鍵形式です。RSA または ECDSA PKCS#8 を指定してください。 | `src/JinraiFTPD.Core/TlsCertificateHelper.cs:207` |
| バックエンド | メッセージ | 証明書または秘密鍵の形式が不正か、ペアが一致しません: {ex.Message} | `src/JinraiFTPD.Core/TlsCertificateHelper.cs:214` |
| バックエンド | メッセージ | 証明書と秘密鍵の検証に失敗しました: {ex.Message} | `src/JinraiFTPD.Core/TlsCertificateHelper.cs:218` |
| バックエンド | メッセージ | チャレンジ方式は Http01BuiltIn / Http01Webroot / Dns01Manual / ExternalHook のいずれかを指定してください。 | `src/JinraiFTPD.Core/TlsCertificateHelper.cs:388` |
| バックエンド | メッセージ | ワイルドカードドメイン ({domain}) は HTTP-01 では取得できません。DNS-01 手動または外部フック(dns-01)を選択してください。 | `src/JinraiFTPD.Core/TlsCertificateHelper.cs:413` |
| バックエンド | メッセージ | 外部フックスクリプト方式では認証開始フック(create)の実行ファイル／スクリプトパスが必須です。 | `src/JinraiFTPD.Core/TlsCertificateHelper.cs:442` |
| バックエンド | メッセージ | 自動更新を実行する残日数は 1 〜 90 日の範囲で指定してください。 | `src/JinraiFTPD.Core/TlsCertificateHelper.cs:463` |
| バックエンド | メッセージ | ACME 証明書取得処理中にエラーが発生しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.Acme.cs:119` |
| バックエンド | メッセージ | ZeroSSL EAB の取得に失敗しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.Acme.cs:158` |
| バックエンド | メッセージ | ZeroSSL EAB の自動取得中にエラーが発生しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.Acme.cs:164` |
| バックエンド | メッセージ | ウィザードドラフトの取得中に内部エラーが発生しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.Acme.cs:188` |
| バックエンド | メッセージ | ウィザードドラフトの保存中に内部エラーが発生しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.Acme.cs:213` |
| バックエンド | メッセージ | ウィザードの中止処理中に内部エラーが発生しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.Acme.cs:246` |
| バックエンド | メッセージ | ACME 検証進捗情報の取得中に内部エラーが発生しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.Acme.cs:268` |
| バックエンド | メッセージ | ACME 検証進捗情報のクリア中に内部エラーが発生しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.Acme.cs:291` |
| バックエンド | メッセージ | 認証状況の再確認ジョブ開始中にエラーが発生しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.Acme.cs:356` |
| バックエンド | メッセージ | DNS-01 検証完了ジョブの開始中にエラーが発生しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.Acme.cs:421` |
| バックエンド | メッセージ | 証明書の失効処理中にエラーが発生しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.Acme.cs:458` |
| バックエンド | メッセージ | 指定された証明書が見つかりません。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.Acme.cs:483`, `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:675`, `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:731`, `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:896` 他 3 件 |
| バックエンド | メッセージ | 手動インポート証明書は自動再取得の対象外です。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.Acme.cs:488`, `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1526` |
| バックエンド | メッセージ | 証明書の再取得処理中にエラーが発生しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.Acme.cs:546` |
| バックエンド | メッセージ | 証明書の更新処理中にエラーが発生しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.Acme.cs:584` |
| バックエンド | メッセージ | 現在適用中の証明書は削除できません。先に別の証明書へ切り替えるか、失効(Revoke)を実行してください。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.Acme.cs:608` |
| バックエンド | メッセージ | 証明書一覧の取得中に内部エラーが発生しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.cs:59` |
| バックエンド | メッセージ | 証明書概要情報の取得中に内部エラーが発生しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.cs:90` |
| バックエンド | メッセージ | 証明書の整合性チェック中に内部エラーが発生しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.cs:121` |
| バックエンド | メッセージ | 有効な PEM 形式の証明書として読み込めませんでした。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.cs:140` |
| バックエンド | メッセージ | PFX に秘密鍵が含まれていません。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.cs:216` |
| バックエンド | メッセージ | PFX 証明書の読み込みに失敗しました。パスワードまたは形式を確認してください。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.cs:222` |
| バックエンド | メッセージ | 証明書または秘密鍵の形式が不正です。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.cs:230` |
| バックエンド | メッセージ | 証明書の適用処理中に内部エラーが発生しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.cs:313` |
| バックエンド | メッセージ | 証明書管理操作に失敗しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.Certificates.cs:339` |
| バックエンド | メッセージ | 暗号化データ長が不正です。 | `src/JinraiFTPD.Management.Api/Security/CertificateSecretProtector.cs:98` |
| バックエンド | メッセージ | 適用中の TLS 証明書 '{cert.Name}' の有効期限が切れています。期限: {cert.NotAfter:yyyy-MM-dd HH:mm} UTC | `src/JinraiFTPD.Management.Api/Services/AcmeAutoRenewalHostedService.cs:132` |
| バックエンド | メッセージ | 適用中の TLS 証明書 '{cert.Name}' の有効期限が残り {Math.Max(0, (int)Math.Ceiling(remaining.TotalDays))} 日です。期限: {cert.NotAfter:yyyy-MM-dd HH:mm} UTC | `src/JinraiFTPD.Management.Api/Services/AcmeAutoRenewalHostedService.cs:133` |
| バックエンド | ラベル | TLS 証明書の有効期限警告 | `src/JinraiFTPD.Management.Api/Services/AcmeAutoRenewalHostedService.cs:137` |
| バックエンド | ラベル | TLS 証明書の有効期限切れ検知 | `src/JinraiFTPD.Management.Api/Services/AcmeAutoRenewalHostedService.cs:137` |
| バックエンド | メッセージ | 証明書 '{candidate.Name}' の自動更新に失敗しました: {res.ErrorMessage} | `src/JinraiFTPD.Management.Api/Services/AcmeAutoRenewalHostedService.cs:170`, `src/JinraiFTPD.Management.Api/Services/AcmeAutoRenewalHostedService.cs:175` |
| バックエンド | ラベル | TLS 証明書の自動更新に失敗 | `src/JinraiFTPD.Management.Api/Services/AcmeAutoRenewalHostedService.cs:174` |
| バックエンド | メッセージ | 証明書 '{candidate.Name}' の自動更新中にエラーが発生しました: {ex.Message} | `src/JinraiFTPD.Management.Api/Services/AcmeAutoRenewalHostedService.cs:184` |
| バックエンド | ラベル | TLS 証明書の自動更新中にエラーが発生 | `src/JinraiFTPD.Management.Api/Services/AcmeAutoRenewalHostedService.cs:188` |
| バックエンド | メッセージ | 証明書 '{candidate.Name}' の自動更新中に予期しないエラーが発生しました: {ex.Message} | `src/JinraiFTPD.Management.Api/Services/AcmeAutoRenewalHostedService.cs:189` |
| バックエンド | メッセージ | 無効なアクティブ証明書({string.Join(", ", reasons)})を検出し自動フォールバックしました: {string.Join(" / ", fallback.SummaryParts)} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:302` |
| バックエンド | メッセージ | ACME 証明書取得を開始します (CA={provider}, Challenge={challengeType}, Domains={string.Join(", ", domains)}) | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:477` |
| バックエンド | メッセージ | DNS-01 チャレンジを開始しました。下記の TXT レコードを DNS へ登録後、「DNS 登録完了・検証を実行」を押下してください。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:551` |
| バックエンド | メッセージ | 発行された証明書の PEM 解析に失敗しました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:567`, `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1147` |
| バックエンド | メッセージ | ACME 証明書を取得しました。CA: {provider}, Domains: {string.Join(",", domains)} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:624` |
| バックエンド | メッセージ | ACME 証明書を取得し保存しました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:633` |
| バックエンド | メッセージ | エラー発生: {ex.GetType().Name}: {ex.Message} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:638`, `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1478`, `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1651` |
| バックエンド | メッセージ | ACME 証明書の取得処理に失敗しました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:640` |
| バックエンド | メッセージ | ACME 証明書取得失敗: {errDetails.Message} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:646` |
| バックエンド | メッセージ | この証明書は DNS-01 チャレンジ待機状態ではありません。現在: {entity.Status} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:681`, `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:741` |
| バックエンド | メッセージ | 待機中の DNS-01 オーダー情報が見つかりません。ウィザードを中止して再作成してください。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:688`, `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:752` |
| バックエンド | メッセージ | DNS-01 検証対象証明書の読み込みを開始します (certId={certificateId}) | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:726` |
| バックエンド | メッセージ | 対象の証明書レコードが見つかりませんでした。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:730` |
| バックエンド | メッセージ | 証明書ステータスが PendingChallenge ではありません (status={entity.Status}) | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:740` |
| バックエンド | メッセージ | PendingOrderJson の復元に失敗したか、TXT チャレンジ項目が空です。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:751` |
| バックエンド | メッセージ | 待機オーダーを復元しました (challenges={pending.Challenges.Count}, primaryDomain={primaryChallenge.Domain}, txtRecord={primaryChallenge.RecordName}) | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:761` |
| バックエンド | メッセージ | 保護済み ACME アカウント鍵の復号を実行します。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:767` |
| バックエンド | メッセージ | アカウント秘密鍵または Account URL が空です。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:771` |
| バックエンド | メッセージ | ACME アカウント鍵情報が不足しています。ウィザードを中止して再取得してください。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:772`, `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:932` |
| バックエンド | メッセージ | 対象ドメイン {ch.Domain} ({ch.RecordName}) の DNS-01 チャレンジ検証を CA へ通知します。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:793` |
| バックエンド | メッセージ | DNS-01 検証および証明書保存が完了しました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:829` |
| バックエンド | メッセージ | DNS-01 検証に成功し、証明書を発行しました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:831` |
| バックエンド | メッセージ | DNS-01 検証完了処理が異常終了しました: {ex.GetType().Name}: {ex.Message} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:835` |
| バックエンド | メッセージ | ACME サーバーによる DNS-01 検証に失敗しました。DNS TXT レコードの登録内容・反映状態を確認して再試行してください。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:845` |
| バックエンド | メッセージ | DNS-01 検証完了処理に失敗しました: {errDetails.Message} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:852` |
| バックエンド | メッセージ | 待機中証明書の認証状況再確認を開始します (certId={certificateId}) | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:892` |
| バックエンド | メッセージ | この証明書は認証待機状態ではありません。現在: {entity.Status} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:905` |
| バックエンド | メッセージ | 待機中のオーダー情報が見つかりません。ウィザードを中止して再作成してください。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:915` |
| バックエンド | メッセージ | CA 側の認証・オーダー状況を再確認します (1 回目即時確認) | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:951` |
| バックエンド | メッセージ | ACME オーダーが無効化されています: {oErrDetail ?? "詳細不明"} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:967` |
| バックエンド | メッセージ | CA 側オーダーが ready(全ドメイン認証完了)です。直ちに証明書を発行します。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:978` |
| バックエンド | メッセージ | この ACME オーダーは CA 側で既に発行完了(valid)済みですが、秘密鍵が未保存のため『更新/再取得』または新規取得を行ってください。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:983` |
| バックエンド | メッセージ | ACME ドメイン所有権の検証に失敗しました: {aErrDetail ?? "CA 側検証エラー"} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1015` |
| バックエンド | メッセージ | 対象ドメイン {ch.Domain} ({ch.RecordName}) は未検証 (pending) のため CA へチャレンジ検証通知を送信します。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1037` |
| バックエンド | メッセージ | 対象ドメイン {ch.Domain} は CA 側で既に検証進行中 (challenge.status={challStatus}) のためポーリングを継続します。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1042` |
| バックエンド | メッセージ | すべてのドメイン認証が CA 側で valid になっています。直ちに証明書を発行します。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1049` |
| バックエンド | メッセージ | CA 側の検証がまだ完了していないドメインがあるため最大 180 秒のポーリングを再開します (remainingAuthz={pendingAuthzUrls.Count}) | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1053` |
| バックエンド | メッセージ | 認証状況再確認および証明書の発行保存が完了しました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1083` |
| バックエンド | メッセージ | 認証状況を再確認し、証明書の発行を完了しました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1085` |
| バックエンド | メッセージ | 認証状況の再確認処理が異常終了しました: {ex.GetType().Name}: {ex.Message} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1089` |
| バックエンド | メッセージ | ACME 認証状況の再確認・発行完了に失敗しました。CA 側の状態または DNS TXT レコードをご確認ください。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1099` |
| バックエンド | メッセージ | 認証状況再確認に失敗しました: {errDetails.Message} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1106` |
| バックエンド | メッセージ | 適用用途は Ftps / ManagementHttps / Both を指定してください。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1208` |
| バックエンド | メッセージ | 失効済みの証明書は適用できません。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1221` |
| バックエンド | メッセージ | まだ発行が完了していない証明書は適用できません。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1226` |
| バックエンド | メッセージ | 秘密鍵が存在しないため適用できません。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1232` |
| バックエンド | メッセージ | 証明書の適用処理に失敗しました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1252` |
| バックエンド | メッセージ | 失効理由は Unspecified(0) / KeyCompromise(1) / Superseded(4) / CessationOfOperation(5) のいずれかを指定してください。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1284` |
| バックエンド | メッセージ | この証明書はすでに失効済みです。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1295` |
| バックエンド | メッセージ | 手動インポート証明書は ACME Revoke の対象外です。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1300` |
| バックエンド | メッセージ | ACME アカウント秘密鍵が見つかりません。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1311` |
| バックエンド | メッセージ | ACME 証明書を失効 (Revoke) し自動フォールバックを実行しました。証明書: '{entity.Name}', 理由: {canonicalReason}, {string.Join(" / ", fallbackSummaryParts)} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1414` |
| バックエンド | メッセージ | ACME 証明書を失効 (Revoke) しました。証明書: '{entity.Name}', 理由: {canonicalReason} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1415` |
| バックエンド | メッセージ | (自動フォールバック: {string.Join(" / ", fallbackSummaryParts)}) | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1421` |
| バックエンド | メッセージ | 証明書を失効(理由: {canonicalReason})しました。{fallbackSuffix} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1423` |
| バックエンド | メッセージ | 証明書を失効しましたが、再取得に失敗しました: {reissueOutcome.ErrorMessage}{fallbackSuffix} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1443` |
| バックエンド | メッセージ | 証明書を失効し、新しい DNS-01 チャレンジを開始しました。{fallbackSuffix} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1459` |
| バックエンド | メッセージ | 証明書を失効し、新しい証明書を再取得しました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1460` |
| バックエンド | メッセージ | ACME 証明書の失効 (Revoke) に失敗しました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1480` |
| バックエンド | メッセージ | ACME 証明書 Revoke 失敗: {errDetails.Message} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1486` |
| バックエンド | メッセージ | 証明書に対象ドメイン情報がありません。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1539` |
| バックエンド | メッセージ | ACME 証明書更新を開始します (CA={provider}, Challenge={challengeType}, Domains={string.Join(", ", domains)}) | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1552` |
| バックエンド | メッセージ | DNS-01 再取得チャレンジを開始しました。TXT レコード登録後に検証を完了してください。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1580` |
| バックエンド | メッセージ | 更新された証明書の PEM 解析に失敗しました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1595` |
| バックエンド | メッセージ | ACME 証明書を更新(再取得)しました。証明書: '{entity.Name}', 自動更新: {isAutoRenew} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1643` |
| バックエンド | メッセージ | 証明書を新しい秘密鍵で再取得しました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1647` |
| バックエンド | メッセージ | ACME 証明書の更新(再取得)に失敗しました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1653` |
| バックエンド | メッセージ | ACME 証明書更新失敗(ID={certificateId}): {errDetails.Message} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1659` |
| バックエンド | メッセージ | FTPS/管理画面 HTTPS を '{fc.Entity.Name}' へ切り替えました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1884` |
| バックエンド | メッセージ | FTPS/管理画面 HTTPS を {TlsCertificateRuntimeService.DefaultSelfSignedDisplayName} へ切り替えました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1894` |
| バックエンド | メッセージ | FTPS を '{ftpsChosen.Entity.Name}' へ切り替えました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1906` |
| バックエンド | メッセージ | FTPS を {TlsCertificateRuntimeService.DefaultSelfSignedDisplayName} へ切り替えました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1914` |
| バックエンド | メッセージ | 管理画面 HTTPS を '{mgmtChosen.Entity.Name}' へ切り替えました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1927` |
| バックエンド | メッセージ | 管理画面 HTTPS を {TlsCertificateRuntimeService.DefaultSelfSignedDisplayName} へ切り替えました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:1936` |
| バックエンド | メッセージ | ドメイン {displayDomain} に dns-01 チャレンジが提示されませんでした。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:2229` |
| バックエンド | メッセージ | ドメイン {displayDomain} に {targetAcmeType} チャレンジが見つかりません。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:2289` |
| バックエンド | メッセージ | 外部フックスクリプト (create) を実行します: domain={selected.Domain} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:2318` |
| バックエンド | メッセージ | ACME cleanup フック実行に失敗しました: {ex.Message} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:2406` |
| バックエンド | メッセージ | HTTP-01 一時リスナー (port={port}) の起動に失敗しました: {ex.Message}。リバースプロキシ転送(Kestrel)がある場合は継続します。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:2428` |
| バックエンド | メッセージ | 外部フックスクリプトを起動できませんでした: {trimmedScript} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:2491` |
| バックエンド | メッセージ | 外部フックスクリプト ({action}) が終了コード {proc.ExitCode} で失敗しました: {stdErr.Trim()} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:2500` |
| バックエンド | メッセージ | 保存済みの ACME アカウント鍵または EAB 情報の復号に失敗しました。ウィザードを中止して最初からやり直してください。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:2620` |
| バックエンド | メッセージ | 暗号化データの復号に失敗しました。セキュリティ保護のため詳細は伏せています。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:2625` |
| バックエンド | メッセージ | {summaryMessage} CA との通信または検証ポーリングがタイムアウトしました。 | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:2635` |
| バックエンド | メッセージ | {summaryMessage} CA サーバーへの通信に失敗しました: {ex.Message} | `src/JinraiFTPD.Management.Api/Services/AcmeCertificateOrchestrator.cs:2636` |
| バックエンド | メッセージ | ACME Directory 取得を開始します: {directoryUrl} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:194` |
| バックエンド | メッセージ | ACME Directory 取得に失敗しました: HTTP {(int)resp.StatusCode} type={errType ?? "-"} detail={errDetail ?? ExtractAcmeError(body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:200` |
| バックエンド | メッセージ | ACME Directory の取得に失敗しました ({(int)resp.StatusCode}): {ExtractAcmeError(body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:202` |
| バックエンド | メッセージ | ACME Directory 取得成功 (HTTP {(int)resp.StatusCode}) | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:209` |
| バックエンド | メッセージ | ACME Directory に newNonce がありません。 | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:212` |
| バックエンド | メッセージ | ACME Directory に newAccount がありません。 | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:213` |
| バックエンド | メッセージ | ACME Directory に newOrder がありません。 | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:214` |
| バックエンド | メッセージ | ACME Directory に revokeCert がありません。 | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:215` |
| バックエンド | メッセージ | ACME アカウント登録/確認を実行します (EAB={(string.IsNullOrWhiteSpace(eabKid) ? "なし" : "あり")}) | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:239` |
| バックエンド | メッセージ | ACME アカウント登録失敗: HTTP {(int)res.StatusCode} type={errType ?? "-"} detail={errDetail ?? ExtractAcmeError(res.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:271` |
| バックエンド | メッセージ | ACME アカウント登録に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:273` |
| バックエンド | メッセージ | ACME サーバーがアカウント Location URL を返却しませんでした。 | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:279` |
| バックエンド | メッセージ | ACME アカウント確認完了 (HTTP {(int)res.StatusCode}) | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:280` |
| バックエンド | メッセージ | ACME 新規オーダーを作成します (対象: {string.Join(", ", domains)}) | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:300` |
| バックエンド | メッセージ | ACME オーダー作成失敗: HTTP {(int)res.StatusCode} type={errType ?? "-"} detail={errDetail ?? ExtractAcmeError(res.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:319` |
| バックエンド | メッセージ | ACME オーダー作成に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:321` |
| バックエンド | メッセージ | ACME オーダー応答に Location URL がありません。 | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:329` |
| バックエンド | メッセージ | ACME オーダー応答に finalize URL がありません。 | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:331` |
| バックエンド | メッセージ | ACME オーダー作成完了 (status={status}, authzCount={authzUrls.Count}) | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:344` |
| バックエンド | メッセージ | Authorization 取得失敗 ({authzUrl}): HTTP {(int)res.StatusCode} {errDetail ?? ExtractAcmeError(res.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:369` |
| バックエンド | メッセージ | ACME Authorization 取得に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:371` |
| バックエンド | メッセージ | Authorization 取得完了: domain={displayDomain}, status={authzStatus}, challenges={list.Count} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:397` |
| バックエンド | メッセージ | Order 照会失敗 ({orderUrl}): HTTP {(int)res.StatusCode} {errDetail ?? ExtractAcmeError(res.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:422` |
| バックエンド | メッセージ | ACME オーダー状態の照会に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:424` |
| バックエンド | メッセージ | Order 状態確認結果: status={status} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:438` |
| バックエンド | メッセージ | Authorization 照会失敗 ({authzUrl}): HTTP {(int)res.StatusCode} {errDetail ?? ExtractAcmeError(res.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:463` |
| バックエンド | メッセージ | ACME Authorization の照会に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:465` |
| バックエンド | メッセージ | Authorization 状態確認: domain={domain ?? "-"}, status={authzStatus} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:496` |
| バックエンド | メッセージ | ACME チャレンジ検証通知を送信します: {challengeUrl} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:515` |
| バックエンド | メッセージ | チャレンジ検証通知エラー ({challengeUrl}): HTTP {(int)res.StatusCode} type={errType ?? "-"} detail={errDetail ?? ExtractAcmeError(res.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:521` |
| バックエンド | メッセージ | ACME チャレンジ開始要求に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:523` |
| バックエンド | メッセージ | チャレンジ検証通知を受理しました (HTTP {(int)res.StatusCode}) | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:529` |
| バックエンド | メッセージ | Authorization ポーリング試行 #{attempt} で HTTP エラー: HTTP {(int)res.StatusCode} {errDetail ?? ExtractAcmeError(res.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:569` |
| バックエンド | メッセージ | ACME 検証状態のポーリングに失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:571` |
| バックエンド | メッセージ | Authorization ポーリング試行 #{attempt}: domain={authzDomain ?? "-"}, status={status} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:581` |
| バックエンド | メッセージ | CA がドメイン検証を invalid と判定: domain={authzDomain ?? "-"}, type={errType ?? "-"}, detail={errDetail} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:592` |
| バックエンド | メッセージ | ACME ドメイン所有権の検証に失敗しました: {errDetail} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:594` |
| バックエンド | メッセージ | Authorization 検証ポーリングが {effectiveTimeout.TotalSeconds:0} 秒でタイムアウトしました (domain={authzDomain ?? "-"}, lastStatus={status}) | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:605` |
| バックエンド | メッセージ | ACME ドメイン所有権の検証待機が {effectiveTimeout.TotalSeconds:0} 秒でタイムアウトしました。最終ステータス: {status}。ZeroSSL 等の CA 側で検証に時間がかかっている場合があります。 | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:606` |
| バックエンド | メッセージ | RSA-2048 CSR を生成し Finalize 要求を送信します (対象: {string.Join(", ", domains)}) | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:650` |
| バックエンド | メッセージ | Finalize 要求失敗: HTTP {(int)finRes.StatusCode} type={errType ?? "-"} detail={errDetail ?? ExtractAcmeError(finRes.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:685` |
| バックエンド | メッセージ | ACME 証明書 Finalize に失敗しました ({(int)finRes.StatusCode}): {ExtractAcmeError(finRes.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:687` |
| バックエンド | メッセージ | Order 状態確認 #{orderAttempt}: status={status} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:707` |
| バックエンド | メッセージ | ACME オーダーが無効化されました: type={errType ?? "-"}, detail={errDetail ?? "-"} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:721` |
| バックエンド | メッセージ | ACME 証明書発行オーダーが無効化されました: {errDetail ?? ExtractAcmeError(currentOrderJson)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:723` |
| バックエンド | メッセージ | Order 完了待機が {effectiveTimeout.TotalSeconds:0} 秒でタイムアウトしました。 | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:733` |
| バックエンド | メッセージ | ACME 証明書ダウンロード URL の発行待機がタイムアウトしました。 | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:734` |
| バックエンド | メッセージ | Order 状態確認失敗: HTTP {(int)pollRes.StatusCode} {errDetail ?? ExtractAcmeError(pollRes.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:742` |
| バックエンド | メッセージ | ACME オーダー状態の確認に失敗しました ({(int)pollRes.StatusCode}): {ExtractAcmeError(pollRes.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:744` |
| バックエンド | メッセージ | 発行済み証明書チェーンをダウンロードします。 | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:752` |
| バックエンド | メッセージ | 証明書ダウンロード失敗: HTTP {(int)dlRes.StatusCode} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:766` |
| バックエンド | メッセージ | 発行済み証明書のダウンロードに失敗しました ({(int)dlRes.StatusCode}): {ExtractAcmeError(dlRes.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:768` |
| バックエンド | メッセージ | 証明書チェーン PEM のダウンロードが完了しました。 | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:774` |
| バックエンド | メッセージ | ACME revokeCert 要求を送信します (reason={reasonCode}) | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:795` |
| バックエンド | メッセージ | revokeCert 失敗: HTTP {(int)res.StatusCode} {errDetail ?? ExtractAcmeError(res.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:818` |
| バックエンド | メッセージ | ACME 証明書失効 (Revoke) に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:820` |
| バックエンド | メッセージ | revokeCert 成功 (HTTP {(int)res.StatusCode}) | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:826` |
| バックエンド | メッセージ | Replay-Nonce エラー (HTTP {(int)resp.StatusCode}) を検出したため Nonce を破棄し newNonce から再取得してリトライします ({attempt + 1}/{MaxNonceRetryCount}): {ExtractAcmeError(body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:973` |
| バックエンド | メッセージ | Replay-Nonce エラーのリトライ上限 ({MaxNonceRetryCount} 回) に達しました: {ExtractAcmeError(body)} | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:978` |
| バックエンド | メッセージ | ACME Replay-Nonce の再同期に失敗しました。 | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:984` |
| バックエンド | メッセージ | 保持していた Replay-Nonce が不正な形式のため破棄し、newNonce から再取得します。 | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:1018` |
| バックエンド | メッセージ | HEAD newNonce から有効な Replay-Nonce を取得できなかったため GET newNonce を試行します。 | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:1045` |
| バックエンド | メッセージ | ACME サーバーから有効な Base64Url 形式の Replay-Nonce ヘッダーを取得できませんでした。 | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:1053` |
| バックエンド | メッセージ | 空の応答 | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:1306` |
| バックエンド | メッセージ | CA によるチャレンジ検証に失敗しました。DNS/ファイアウォール設定をご確認ください。 | `src/JinraiFTPD.Management.Api/Services/AcmeV2Client.cs:1370` |
| バックエンド | メッセージ | バックグラウンドで ACME 検証を実行中です... | `src/JinraiFTPD.Management.Api/Services/AcmeVerificationProgressService.cs:143` |
| バックエンド | メッセージ | [{now:HH:mm:ss}Z] バックグラウンド検証ジョブを開始しました (op={operationType}, timeout={resolvedTimeout}s) | `src/JinraiFTPD.Management.Api/Services/AcmeVerificationProgressService.cs:145` |
| バックエンド | メッセージ | ACME 検証および証明書発行が完了しました。 | `src/JinraiFTPD.Management.Api/Services/AcmeVerificationProgressService.cs:378` |
| バックエンド | メッセージ | ACME 検証に失敗しました。 | `src/JinraiFTPD.Management.Api/Services/AcmeVerificationProgressService.cs:385` |
| バックエンド | メッセージ | [{now:HH:mm:ss}Z] 検証ジョブが失敗しました: {job.ErrorSummary} | `src/JinraiFTPD.Management.Api/Services/AcmeVerificationProgressService.cs:400` |
| バックエンド | メッセージ | 検証ジョブが中止されました。 | `src/JinraiFTPD.Management.Api/Services/AcmeVerificationProgressService.cs:417` |
| バックエンド | メッセージ | バックグラウンド ACME 検証ジョブで例外発生: {ex.Message} | `src/JinraiFTPD.Management.Api/Services/AcmeVerificationProgressService.cs:425` |
| バックエンド | メッセージ | ACME 検証ジョブ実行中にエラーが発生しました: {ex.Message} | `src/JinraiFTPD.Management.Api/Services/AcmeVerificationProgressService.cs:433` |
| バックエンド | メッセージ | [{now:HH:mm:ss}Z] 予期しない例外: {ex.GetType().Name}: {ex.Message} | `src/JinraiFTPD.Management.Api/Services/AcmeVerificationProgressService.cs:437` |
| バックエンド | ラベル | システム既定自己署名証明書 | `src/JinraiFTPD.Management.Api/Services/TlsCertificateRuntimeService.cs:104` |
| バックエンド | メッセージ | 証明書に対応する秘密鍵を抽出できませんでした。 | `src/JinraiFTPD.Management.Api/Services/TlsCertificateRuntimeService.cs:169` |
| バックエンド | メッセージ | FTPS 用 TLS 証明書をファイルへ反映しました。証明書: '{entity.Name}' | `src/JinraiFTPD.Management.Api/Services/TlsCertificateRuntimeService.cs:181` |
| バックエンド | メッセージ | 管理画面 HTTPS 用 TLS 証明書を更新しました。証明書: '{entity.Name}' | `src/JinraiFTPD.Management.Api/Services/TlsCertificateRuntimeService.cs:194` |
| バックエンド | メッセージ | FTPS 用 TLS 証明書をシステム既定自己署名証明書へ自動フォールバックしました。 | `src/JinraiFTPD.Management.Api/Services/TlsCertificateRuntimeService.cs:246` |
| バックエンド | メッセージ | 管理画面 HTTPS 用 TLS 証明書をシステム既定自己署名証明書へ自動フォールバックしました。 | `src/JinraiFTPD.Management.Api/Services/TlsCertificateRuntimeService.cs:271` |
| バックエンド | メッセージ | リクエストボディが指定されていません。 | `src/JinraiFTPD.Management.Api/Services/ZeroSslEabService.cs:103` |
| バックエンド | メッセージ | mode は 'email' または 'apiKey' を指定してください。 | `src/JinraiFTPD.Management.Api/Services/ZeroSslEabService.cs:118` |
| バックエンド | メッセージ | ZeroSSL API との通信が 15 秒でタイムアウトしました。しばらく時間をおいて再試行するか、下部の手動取得手順をご利用ください。 | `src/JinraiFTPD.Management.Api/Services/ZeroSslEabService.cs:154` |
| バックエンド | メッセージ | ZeroSSL API サーバーへ接続できませんでした。ネットワーク接続・プロキシ設定をご確認のうえ、必要に応じ手動取得手順をご利用ください。 | `src/JinraiFTPD.Management.Api/Services/ZeroSslEabService.cs:164` |
| バックエンド | メッセージ | 有効な連絡先メールアドレスを入力してください。例: admin@example.com。 | `src/JinraiFTPD.Management.Api/Services/ZeroSslEabService.cs:188` |
| バックエンド | メッセージ | ZeroSSL API キーを入力してください。 | `src/JinraiFTPD.Management.Api/Services/ZeroSslEabService.cs:202` |
| バックエンド | メッセージ | ZeroSSL のレート制限(1日あたりの発行上限等)に達しました。既に取得済みの EAB 認証情報を再利用するか、しばらく待ってから再試行してください。 | `src/JinraiFTPD.Management.Api/Services/ZeroSslEabService.cs:222` |
| バックエンド | メッセージ | ZeroSSL API キーまたは認証情報が無効です。ZeroSSL 管理画面で API キーを確認してください。 | `src/JinraiFTPD.Management.Api/Services/ZeroSslEabService.cs:232` |
| バックエンド | メッセージ | ZeroSSL API から予期しない応答形式を受信しました。HTTP {(int)statusCode}。下部の手動取得手順をご利用ください。 | `src/JinraiFTPD.Management.Api/Services/ZeroSslEabService.cs:250` |
| バックエンド | メッセージ | ZeroSSL API から空の応答を受信しました。HTTP {(int)statusCode} | `src/JinraiFTPD.Management.Api/Services/ZeroSslEabService.cs:262` |
| バックエンド | メッセージ | レート制限 | `src/JinraiFTPD.Management.Api/Services/ZeroSslEabService.cs:273` |
| バックエンド | メッセージ | ZeroSSL の応答に EAB 認証情報(eab_kid / eab_hmac_key)が含まれていませんでした。下部の手動取得手順をご利用ください。 | `src/JinraiFTPD.Management.Api/Services/ZeroSslEabService.cs:292` |
| バックエンド | メッセージ | ZeroSSL API キーが無効です。ZeroSSL 管理画面の Developer メニューで API キーを確認してください。 | `src/JinraiFTPD.Management.Api/Services/ZeroSslEabService.cs:327` |
| バックエンド | メッセージ | ZeroSSL のレート制限(1日あたりの発行上限等)に達しました。取得済みの EAB 認証情報を再利用するか、しばらく時間をおいてお試しください。 | `src/JinraiFTPD.Management.Api/Services/ZeroSslEabService.cs:332` |
| バックエンド | メッセージ | 指定されたメールアドレスでは ZeroSSL EAB を取得できませんでした。別のメールアドレスをお試しいただくか、手動取得手順をご利用ください。 | `src/JinraiFTPD.Management.Api/Services/ZeroSslEabService.cs:337` |
| バックエンド | メッセージ | ZeroSSL API キーでの認証に失敗しました。API キーが正しいか確認してください。 | `src/JinraiFTPD.Management.Api/Services/ZeroSslEabService.cs:342` |
| バックエンド | メッセージ | ZeroSSL から EAB 認証情報を取得できませんでした。HTTP {(int)statusCode}。しばらく時間をおくか、下部の手動取得手順をご利用ください。 | `src/JinraiFTPD.Management.Api/Services/ZeroSslEabService.cs:345` |

### 管理者＆資格情報 (265)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | 管理者・認証資格情報・アクティブセッション管理 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2248` |
| Web UI | 見出し | 管理者アカウント管理 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2250` |
| Web UI | プレースホルダー | ユーザー名 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2252` |
| Web UI | プレースホルダー | パスワード | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2253` |
| Web UI | 属性 | 管理者ロール | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2254` |
| Web UI | ラベル | 運用管理者 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2255` |
| Web UI | ラベル | 監査閲覧者 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2256` |
| Web UI | ラベル | 最高管理者 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2257` |
| Web UI | ボタン | 管理者作成 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2259` |
| Web UI | ボタン | 再読み込み | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2260` |
| Web UI | テキスト | パスワード要件: 12 文字以上、英大文字(A-Z)・英小文字(a-z)・数字(0-9)・記号のうち 3 種類以上を含めてください。空白文字やユーザー名と同じ文字列は使用できません。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2262`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:3102` |
| Web UI | ラベル | ユーザー名 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2269` |
| Web UI | ラベル | ロール | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2270`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2293` |
| Web UI | ラベル | TOTP | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2271` |
| Web UI | ラベル | 失敗回数 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2272` |
| Web UI | ラベル | ロック状態 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2273` |
| Web UI | ラベル | 操作 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2274`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2298`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2324` |
| Web UI | 見出し | 現在のアクティブセッション一覧 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2282` |
| Web UI | ボタン | 更新 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2284` |
| Web UI | ボタン | 自分以外のセッションをすべてログアウト | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2285` |
| Web UI | ラベル | 管理者 ID | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2292` |
| Web UI | ラベル | クライアント種別 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2294` |
| Web UI | ラベル | 接続元 IP | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2295` |
| Web UI | ラベル | ログイン日時 (UTC) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2296` |
| Web UI | ラベル | 最終アクセス日時 (UTC) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2297` |
| Web UI | 見出し | パスキー管理 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2305` |
| Web UI | プレースホルダー | 例: 自宅PC Windows Hello / YubiKey 5C | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2310` |
| Web UI | ボタン | 新しいパスキーを登録 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2311` |
| Web UI | ボタン | パスキー一覧更新 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2312` |
| Web UI | ラベル | デバイス名 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2319` |
| Web UI | ラベル | トランスポート | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2320` |
| Web UI | ラベル | 署名回数 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2321` |
| Web UI | ラベル | 登録日時 (UTC) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2322` |
| Web UI | ラベル | 最終使用日時 (UTC) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2323` |
| Web UI | 見出し | 管理者パスワードの変更 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3100` |
| Web UI | テキスト | 対象管理者: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3101` |
| Web UI | テキスト | 新しいパスワード: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3105` |
| Web UI | プレースホルダー | 12 文字以上・3 文字種以上 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3106` |
| Web UI | テキスト | 新しいパスワード(確認): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3110` |
| Web UI | プレースホルダー | 確認のためもう一度入力 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3111` |
| Web UI | ボタン | キャンセル | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3115` |
| Web UI | ボタン | パスワードを変更 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3116` |
| Web UI | テキスト | 最高管理者 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:18` |
| Web UI | テキスト | 運用管理者 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:19` |
| Web UI | テキスト | 監査閲覧者 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:20` |
| Web UI | テキスト | パスワードを入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:32` |
| Web UI | テキスト | パスワードに制御文字は使用できません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:36` |
| Web UI | テキスト | パスワードに空白文字は使用できません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:39` |
| Web UI | テキスト | パスワードは 12 文字以上で入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:42` |
| Web UI | テキスト | パスワードは 128 文字以内で入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:44` |
| Web UI | テキスト | パスワードには英大文字(A-Z)・英小文字(a-z)・数字(0-9)・記号のうち 3 種類以上を含めてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:52` |
| Web UI | テキスト | パスワードにユーザー名と同じ文字列は設定できません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:56` |
| Web UI | テキスト | ・${esc(e)} | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:78`, `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:117` |
| Web UI | テキスト | 現在ログイン中の自分自身のアカウントは削除できません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:150` |
| Web UI | テキスト | 最高管理者が 1 名のみのため削除できません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:152` |
| Web UI | テキスト | ${esc(username)} ${esc(formatAdminRoleLabel(a.role \|\| ''))} ${a.totpEnabled ? '有効' : '無効'} ${esc(String(a.failedLoginCount ?? 0))} ${formatLockBadgeHtml(!!a.isLocked, a.lockedUntilUtc)} ロック解除 パスワード変更 削除 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:155` |
| Web UI | テキスト | アクティブセッション: ${list.length} 件 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:197` |
| Web UI | テキスト | アクティブなセッションはありません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:199` |
| Web UI | テキスト | 現在のセッション | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:206` |
| Web UI | ボタン | 強制ログアウト | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:207` |
| Web UI | テキスト | ユーザー '${targetUsername}' のセッション (${sessionId}) を強制ログアウトしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:233` |
| Web UI | テキスト | 現在のセッション以外の全管理者セッションを強制ログアウトしますか？ | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:243` |
| Web UI | テキスト | 現在の端末以外の自分自身の他セッションをすべてログアウトしますか？ | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:244` |
| Web UI | テキスト | ${count} 件の他セッションを強制ログアウトしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:253` |
| Web UI | テキスト | 管理者 '${username}' のロックを解除しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:272` |
| Web UI | テキスト | ユーザー名を入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:289` |
| Web UI | テキスト | ユーザー名に使用できない制御文字が含まれています。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:292` |
| Web UI | テキスト | ユーザー名は 128 文字以内で入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:295` |
| Web UI | テキスト | ユーザー名は半角英数字および記号 (._@-) のみ使用できます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:298` |
| Web UI | テキスト | 管理者アカウント '${username}' (${formatAdminRoleLabel(role)}) を作成しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:322` |
| Web UI | テキスト | 確認用パスワードを入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:372` |
| Web UI | テキスト | 新しいパスワードと確認用パスワードが一致しません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:374` |
| Web UI | テキスト | 管理者 '${target.username}' のパスワードを変更し、既存セッション ${revokedCount} 件を無効化しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:394` |
| Web UI | テキスト | 管理者 '${target.username}' のパスワードを変更しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:395` |
| Web UI | ダイアログ | 管理者アカウント '${username}' を削除しますか？この操作は取り消せません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:408` |
| Web UI | テキスト | 管理者アカウント '${username}' を削除しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:419` |
| Web UI | テキスト | パスキーは https://localhost:8443/ またはドメイン名でアクセス時に利用できます。現在は IP アドレスでアクセスしているため新規登録できません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:433` |
| Web UI | テキスト | 現在お使いのブラウザまたは非セキュアコンテキスト(HTTP)では WebAuthn パスキーを利用できません。HTTPS(localhost またはドメイン)でアクセスしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:439` |
| Web UI | テキスト | パスキー一覧の取得に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:459` |
| Web UI | テキスト | 登録済みパスキー: ${items.length} 件 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:464` |
| Web UI | テキスト | 登録済みのパスキーはありません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:464` |
| Web UI | テキスト | ${esc(p.deviceName \|\| '')} ${esc(p.transports \|\| '-')} ${esc(String(p.signCount ?? 0))} ${esc(p.createdAtUtc ? formatDisplayDateTime(p.createdAtUtc, 'datetime-sec') : '-')} ${esc(p.lastUsedAtUtc ? formatDisplayDateTime(p.lastUsedAtUtc, 'datetime-sec') : '-')} 削除 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:466` |
| Web UI | テキスト | ブラウザ パスキー | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:484` |
| Web UI | テキスト | パスキー登録オプションを取得しています... | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:485` |
| Web UI | テキスト | パスキー登録オプションの取得に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:489` |
| Web UI | テキスト | 認証器(Windows Hello / セキュリティキー)での承認をお待ちしています... | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:505` |
| Web UI | テキスト | パスキー登録がキャンセルされました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:508` |
| Web UI | テキスト | パスキーのサーバー検証に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:532` |
| Web UI | テキスト | パスキー「${deviceName}」を登録しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:537` |
| Web UI | メッセージ | パスキー登録がキャンセルされたか失敗しました: | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:539` |
| Web UI | テキスト | パスキー削除に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:552` |
| Web UI | テキスト | パスキーを削除しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/admins.js:556` |
| Desktop UI | メッセージ | 運用管理者 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:22` |
| Desktop UI | メッセージ | 監査閲覧者 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:28` |
| Desktop UI | メッセージ | 最高管理者 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:29` |
| Desktop UI | メッセージ | ・{e} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:132`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:143` |
| Desktop UI | メッセージ | ユーザー名を入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:170` |
| Desktop UI | メッセージ | ユーザー名に使用できない制御文字が含まれています。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:176` |
| Desktop UI | メッセージ | ユーザー名は 128 文字以内で入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:181` |
| Desktop UI | メッセージ | ユーザー名は半角英数字および記号 (._@-) のみ使用できます。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:186` |
| Desktop UI | メッセージ | ロールは 最高管理者・運用管理者・監査閲覧者 のいずれかを選択してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:192` |
| Desktop UI | メッセージ | 管理者アカウントの作成に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:207` |
| Desktop UI | メッセージ | 管理者アカウント '{username}' ({AdminRoleHelper.ToDisplayName(role)}) を作成しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:216` |
| Desktop UI | メッセージ | 管理者一覧を {AdminUserRows.Count} 件更新しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:228` |
| Desktop UI | メッセージ | 管理者アカウントのロック解除に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:249` |
| Desktop UI | メッセージ | 管理者 '{row.Username}' のロックを解除しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:257` |
| Desktop UI | メッセージ | 確認用パスワードを入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:313` |
| Desktop UI | メッセージ | 新しいパスワードと確認用パスワードが一致しません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:318` |
| Desktop UI | メッセージ | パスワードの変更に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:336` |
| Desktop UI | メッセージ | 管理者 '{targetName}' のパスワードを変更し、既存セッション {res.RevokedSessionsCount} 件を無効化しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:344` |
| Desktop UI | メッセージ | 管理者 '{targetName}' のパスワードを変更しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:345` |
| Desktop UI | ダイアログ | 管理者アカウント '{row.Username}' を削除しますか？この操作は取り消せません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:367` |
| Desktop UI | メッセージ | 管理者アカウントの削除に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:406` |
| Desktop UI | メッセージ | 管理者アカウント '{targetName}' を削除しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:414` |
| Desktop UI | メッセージ | アクティブセッションを {ActiveSessionRows.Count} 件更新しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:429` |
| Desktop UI | メッセージ | セッションの強制ログアウトに失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:449` |
| Desktop UI | メッセージ | 管理者 '{row.Username}' のセッション ({row.SessionId}) を強制ログアウトしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:455` |
| Desktop UI | メッセージ | 他セッションの一括ログアウトに失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:489` |
| Desktop UI | メッセージ | {revoked} 件の他セッションを強制ログアウトしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:495` |
| Desktop UI | メッセージ | アクティブセッション: {ActiveSessionRows.Count} 件 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:539` |
| Desktop UI | メッセージ | 現在ログイン中の自分自身のアカウントは削除できません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:557` |
| Desktop UI | メッセージ | 最高管理者が 1 名のみのため削除できません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AdminUsers.cs:558` |
| Desktop UI | テキスト | 管理者アカウント管理 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3397` |
| Desktop UI | プレースホルダー | ユーザー名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3399` |
| Desktop UI | プレースホルダー | パスワード | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3400` |
| Desktop UI | ボタン | 管理者作成 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3402` |
| Desktop UI | ボタン | 再読み込み | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3403` |
| Desktop UI | テキスト | 管理者パスワードの変更: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3414` |
| Desktop UI | プレースホルダー | 新しいパスワード | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3420` |
| Desktop UI | プレースホルダー | 新しいパスワード(確認) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3421` |
| Desktop UI | ボタン | パスワードを変更 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3424` |
| Desktop UI | ボタン | キャンセル | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3425`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3433`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3487` |
| Desktop UI | ボタン | はい、削除する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3432` |
| Desktop UI | テキスト | ユーザー名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3440` |
| Desktop UI | テキスト | ロール | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3441`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3496` |
| Desktop UI | テキスト | 失敗回数 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3442` |
| Desktop UI | テキスト | TOTP | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3443` |
| Desktop UI | テキスト | ロック状態 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3444` |
| Desktop UI | テキスト | 操作 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3445`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3501`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3553` |
| Desktop UI | テキスト | 失敗:{0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3456` |
| Desktop UI | ボタン | ロック解除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3463` |
| Desktop UI | ボタン | パスワード変更 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3464` |
| Desktop UI | ボタン | 削除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3465`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3567` |
| Desktop UI | テキスト | 現在のアクティブセッション一覧 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3478` |
| Desktop UI | ボタン | 更新 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3480` |
| Desktop UI | ボタン | 自分以外のセッションをすべてログアウト | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3481` |
| Desktop UI | テキスト | 現在以外の対象セッションをすべて強制ログアウトしますか？ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3485` |
| Desktop UI | ボタン | はい、すべてログアウト | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3486` |
| Desktop UI | テキスト | 管理者 ID | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3495` |
| Desktop UI | テキスト | クライアント | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3497` |
| Desktop UI | テキスト | 接続元 IP | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3498` |
| Desktop UI | テキスト | ログイン日時 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3499` |
| Desktop UI | テキスト | 最終アクセス日時 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3500` |
| Desktop UI | テキスト | 現在のセッション | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3521` |
| Desktop UI | ボタン | 強制ログアウト | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3523` |
| Desktop UI | テキスト | パスキー管理 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3534` |
| Desktop UI | プレースホルダー | 例: 自宅PC Windows Hello / YubiKey 5C | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3539` |
| Desktop UI | ボタン | 新しいパスキーを登録 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3540` |
| Desktop UI | ボタン | 一覧更新 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3541` |
| Desktop UI | テキスト | デバイス名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3548` |
| Desktop UI | テキスト | トランスポート | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3549` |
| Desktop UI | テキスト | 署名回数 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3550` |
| Desktop UI | テキスト | 登録日時 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3551` |
| Desktop UI | テキスト | 最終使用日時 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3552` |
| バックエンド | メッセージ | パスワード要件: 12 文字以上、英大文字(A-Z)・英小文字(a-z)・数字(0-9)・記号のうち 3 種類以上を含めてください。空白文字やユーザー名と同じ文字列は使用できません。 | `src/JinraiFTPD.Core/AdminPasswordPolicy.cs:24` |
| バックエンド | メッセージ | パスワードを入力してください。 | `src/JinraiFTPD.Core/AdminPasswordPolicy.cs:81` |
| バックエンド | メッセージ | パスワードに制御文字は使用できません。 | `src/JinraiFTPD.Core/AdminPasswordPolicy.cs:87` |
| バックエンド | メッセージ | パスワードに空白文字は使用できません。 | `src/JinraiFTPD.Core/AdminPasswordPolicy.cs:92` |
| バックエンド | メッセージ | パスワードは 12 文字以上で入力してください。 | `src/JinraiFTPD.Core/AdminPasswordPolicy.cs:97` |
| バックエンド | メッセージ | パスワードは 128 文字以内で入力してください。 | `src/JinraiFTPD.Core/AdminPasswordPolicy.cs:101` |
| バックエンド | メッセージ | パスワードには英大文字(A-Z)・英小文字(a-z)・数字(0-9)・記号のうち 3 種類以上を含めてください。 | `src/JinraiFTPD.Core/AdminPasswordPolicy.cs:106` |
| バックエンド | メッセージ | パスワードにユーザー名と同じ文字列は設定できません。 | `src/JinraiFTPD.Core/AdminPasswordPolicy.cs:112` |
| バックエンド | メッセージ | 最高管理者 | `src/JinraiFTPD.Core/AdminPasswordPolicy.cs:152` |
| バックエンド | メッセージ | 運用管理者 | `src/JinraiFTPD.Core/AdminPasswordPolicy.cs:157` |
| バックエンド | メッセージ | 監査閲覧者 | `src/JinraiFTPD.Core/AdminPasswordPolicy.cs:162` |
| バックエンド | ラベル | ローカル DB 認証 | `src/JinraiFTPD.Host/Auth/FtpAuthProviderRegistry.cs:25` |
| バックエンド | メッセージ | FTP 認証プロバイダ '{provider.GetType().Name}' の ProviderId が空です。 | `src/JinraiFTPD.Host/Auth/FtpAuthProviderRegistry.cs:58` |
| バックエンド | メッセージ | FTP 認証プロバイダ ID '{LocalProviderId}' は組み込みローカル認証で予約されているため登録できません。 | `src/JinraiFTPD.Host/Auth/FtpAuthProviderRegistry.cs:64` |
| バックエンド | メッセージ | FTP 認証プロバイダ '{providerId}' が重複登録されています。 | `src/JinraiFTPD.Host/Auth/FtpAuthProviderRegistry.cs:70` |
| バックエンド | メッセージ | CSRF 検証に失敗しました。X-Requested-With ヘッダーまたは同一 Origin が必要です。 | `src/JinraiFTPD.Management.Api/Auth/AdminAuthMiddleware.cs:90` |
| バックエンド | メッセージ | ユーザー名またはパスワードが正しくありません。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:148`, `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:308` |
| バックエンド | メッセージ | ログイン失敗が規定回数に達したため、この IP アドレスは一時的にブロックされています。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:149`, `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:309`, `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:1042`, `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:1116` |
| バックエンド | メッセージ | パスワードは {PasswordHasher.MaxPasswordLength} 文字以下で入力してください。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:158` |
| バックエンド | メッセージ | アカウントロックによる拒否(ユーザー名={admin.Username}, IP={clientIp}) | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:201` |
| バックエンド | メッセージ | 管理者アカウントをロックしました(ユーザー名={admin.Username}, 失敗回数={admin.FailedLoginCount}, IP={clientIp}) | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:219` |
| バックエンド | ラベル | 管理者ログイン連続失敗を検知 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:228`, `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:1207` |
| バックエンド | メッセージ | 管理者アカウント '{admin.Username}' が連続ログイン失敗({admin.FailedLoginCount} 回, IP={clientIp})によりロックされました。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:229` |
| バックエンド | メッセージ | このアカウントはすでに別の端末でログイン中です。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:275`, `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:1418`, `src/JinraiFTPD.Management.Api/Security/ManagementSessionService.cs:401` |
| バックエンド | メッセージ | MFA アカウントロックによる拒否(ユーザー名={admin.Username}, IP={clientIp}) | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:336` |
| バックエンド | メッセージ | 管理者アカウントをロックしました(MFA失敗, ユーザー名={admin.Username}, 失敗回数={admin.FailedLoginCount}, IP={clientIp}) | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:379` |
| バックエンド | メッセージ | セッションが終了しました。タイムアウト、強制ログアウト、またはサーバー再起動が行われました。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:557` |
| バックエンド | メッセージ | 指定されたセッションが見つかりません。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:635` |
| バックエンド | メッセージ | デバイス名は 1〜128 文字の有効な文字列で指定してください。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:789` |
| バックエンド | メッセージ | パスキーの登録検証に失敗しました。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:809` |
| バックエンド | メッセージ | この管理者アカウントにはパスキーが登録されていません。TOTP コードでログインしてください。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:940` |
| バックエンド | メッセージ | パスキー認証に失敗しました。TOTP でログインすることもできます。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:999` |
| バックエンド | メッセージ | リクエストの形式が不正です。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:1071` |
| バックエンド | メッセージ | パスキー認証情報が不正です。再度お試しいただくか、ID・パスワードでログインしてください。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:1150` |
| バックエンド | メッセージ | 管理者アカウントをロックしました(パスキー失敗, ユーザー名={matchedAdmin.Username}, 失敗回数={matchedAdmin.FailedLoginCount}, IP={clientIp}) | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:1198` |
| バックエンド | メッセージ | 管理者アカウント '{matchedAdmin.Username}' がパスキー連続認証失敗({matchedAdmin.FailedLoginCount} 回, IP={clientIp})によりロックされました。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:1208` |
| バックエンド | メッセージ | パスキー認証に失敗しました。再度お試しいただくか、ID・パスワードでログインしてください。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:1242` |
| バックエンド | メッセージ | パスキーアカウントロックによる拒否(ユーザー名={matchedAdmin.Username}, IP={clientIp}) | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:1254` |
| バックエンド | メッセージ | パスキー認証に失敗しました。アカウントがロックされているか、認証情報が無効です。 | `src/JinraiFTPD.Management.Api/Endpoints/AuthEndpoints.cs:1260` |
| バックエンド | メッセージ | パスワードは {MaxPasswordLength} 文字以下である必要があります。 | `src/JinraiFTPD.Management.Api/Security/PasswordHasher.cs:43` |
| バックエンド | メッセージ | パスキーは IP アドレスでは利用できません。https://localhost:8443/ またはドメイン名でアクセスしてください。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:76` |
| バックエンド | メッセージ | Origin ヘッダーの形式が不正です。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:89` |
| バックエンド | メッセージ | リクエスト Origin とサーバー Host が一致しないため、パスキー操作を拒否しました。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:97` |
| バックエンド | メッセージ | パスキーは HTTPS 環境または localhost でのみ利用できます。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:104`, `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:116` |
| バックエンド | メッセージ | パスキー登録チャレンジが見つからないか、既に使用されています。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:209` |
| バックエンド | メッセージ | パスキー登録チャレンジの有効期限(5分)が切れました。再度実行してください。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:214` |
| バックエンド | メッセージ | パスキー登録要求のユーザーまたは Origin が一致しません。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:221` |
| バックエンド | メッセージ | パスキー登録応答の形式が不正です: {ex.Message} | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:232` |
| バックエンド | メッセージ | パスキー登録応答が空です。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:237` |
| バックエンド | メッセージ | パスキー登録の暗号検証に失敗しました: {ex.Message} | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:258` |
| バックエンド | メッセージ | パスキー認証チャレンジが見つからないか、既に使用されています。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:385`, `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:497` |
| バックエンド | メッセージ | パスキー認証チャレンジの有効期限(60秒)が切れました。再度お試しください。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:390` |
| バックエンド | メッセージ | パスキー認証要求の Origin が一致しません。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:396` |
| バックエンド | メッセージ | パスキー認証応答の形式が不正です。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:408` |
| バックエンド | メッセージ | パスキー認証応答に資格情報 ID が含まれていません。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:413` |
| バックエンド | メッセージ | 一致する有効なパスキーが見つかりません。ID・パスワードでログインするか、パスキーを再登録してください。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:420` |
| バックエンド | メッセージ | パスキーのユーザー識別子が一致しないため認証を拒否しました。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:427` |
| バックエンド | メッセージ | パスキーの署名カウンタ不整合(クローンまたはリプレイの疑い)を検出したため認証を拒否しました。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:460`, `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:568` |
| バックエンド | メッセージ | パスキー認証の署名検証に失敗しました。再度お試しいただくか、ID・パスワードでログインしてください。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:467` |
| バックエンド | メッセージ | パスキー認証チャレンジの有効期限(5分)が切れました。再度認証してください。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:502` |
| バックエンド | メッセージ | パスキー認証要求のユーザーまたは Origin が一致しません。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:510` |
| バックエンド | メッセージ | パスキー認証応答の形式が不正です: {ex.Message} | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:522` |
| バックエンド | メッセージ | パスキー認証応答に CredentialId が含まれていません。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:527` |
| バックエンド | メッセージ | 指定されたパスキー資格情報はこの管理者アカウントに登録されていません。 | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:533` |
| バックエンド | メッセージ | パスキー認証の署名検証に失敗しました: {ex.Message} | `src/JinraiFTPD.Management.Api/Security/WebAuthnPasskeyService.cs:575` |
| バックエンド | メッセージ | ユーザー名を入力してください。 | `src/JinraiFTPD.Management.Api/Services/AdminUserManagementService.cs:74` |
| バックエンド | メッセージ | ユーザー名に使用できない制御文字が含まれています。 | `src/JinraiFTPD.Management.Api/Services/AdminUserManagementService.cs:80` |
| バックエンド | メッセージ | ユーザー名は 128 文字以内で入力してください。 | `src/JinraiFTPD.Management.Api/Services/AdminUserManagementService.cs:85` |
| バックエンド | メッセージ | ユーザー名は半角英数字および記号 (._@-) のみ使用できます。 | `src/JinraiFTPD.Management.Api/Services/AdminUserManagementService.cs:90` |
| バックエンド | メッセージ | ロールは 最高管理者・運用管理者・監査閲覧者 のいずれかを選択してください。 | `src/JinraiFTPD.Management.Api/Services/AdminUserManagementService.cs:96` |
| バックエンド | メッセージ | ユーザー名 '{username}' はすでに登録されています。別のユーザー名を指定してください。 | `src/JinraiFTPD.Management.Api/Services/AdminUserManagementService.cs:122`, `src/JinraiFTPD.Management.Api/Services/AdminUserManagementService.cs:156` |
| バックエンド | メッセージ | 管理者アカウント '{admin.Username}' ({AdminRoleHelper.ToDisplayName(admin.Role)}) を作成しました。操作者: {actorId} | `src/JinraiFTPD.Management.Api/Services/AdminUserManagementService.cs:162` |
| バックエンド | メッセージ | 対象の管理者アカウントが見つかりません。 | `src/JinraiFTPD.Management.Api/Services/AdminUserManagementService.cs:212`, `src/JinraiFTPD.Management.Api/Services/AdminUserManagementService.cs:280` |
| バックエンド | メッセージ | 管理者 '{target.Username}' のパスワードを変更しました。失効セッション: {revokedCount}、操作者: {actorId} | `src/JinraiFTPD.Management.Api/Services/AdminUserManagementService.cs:239` |
| バックエンド | メッセージ | 現在ログイン中の自分自身のアカウントは削除できません。 | `src/JinraiFTPD.Management.Api/Services/AdminUserManagementService.cs:291` |
| バックエンド | メッセージ | 最高管理者が 1 名のみのため削除できません。 | `src/JinraiFTPD.Management.Api/Services/AdminUserManagementService.cs:302` |
| バックエンド | メッセージ | 管理者アカウント '{deletedUsername}' を削除しました。失効セッション: {revokedCount}、操作者: {actorId} | `src/JinraiFTPD.Management.Api/Services/AdminUserManagementService.cs:316` |

### 監査ログ (234)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | 監査ログ & 検証 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2334` |
| Web UI | ボタン | ログ再読み込み | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2336` |
| Web UI | ボタン | ハッシュチェーン整合性検証を実行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2337` |
| Web UI | ボタン | 当日 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2360` |
| Web UI | ボタン | 直近7日間 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2361` |
| Web UI | ボタン | 全期間(クリア) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2362` |
| Web UI | テキスト | 0 件 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2363`, `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:296` |
| Web UI | ラベル | すべて | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2368`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2378` |
| Web UI | ラベル | AUTH(認証・MFA・セッション) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2369` |
| Web UI | ラベル | SETTINGS(サーバー設定・TLS・ACL) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2370` |
| Web UI | ラベル | USER(ユーザー・グループ) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2371` |
| Web UI | ラベル | VFS(マウント・権限・クォータ・GC) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2372` |
| Web UI | ラベル | OTHER(その他) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2373` |
| Web UI | ラベル | 成功 (Success) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2379` |
| Web UI | ラベル | 失敗 / 拒否 (Failure / Denied) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2380` |
| Web UI | プレースホルダー | 操作者・IP・アクション・リソース検索... | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2384` |
| Web UI | ラベル | 20 件 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2388` |
| Web UI | ラベル | 50 件 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2389` |
| Web UI | ラベル | 100 件 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2390` |
| Web UI | ラベル | 200 件 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2391` |
| Web UI | ボタン | 検索 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2394` |
| Web UI | ラベル | 日時 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2402` |
| Web UI | ラベル | カテゴリ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2403` |
| Web UI | ラベル | アクション | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2404` |
| Web UI | ラベル | 結果 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2405` |
| Web UI | ラベル | 操作者 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2406` |
| Web UI | ラベル | 接続元 IP | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2407` |
| Web UI | ラベル | 対象リソース | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2408` |
| Web UI | ラベル | エントリハッシュ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2409` |
| Web UI | テキスト | 監査ログを読み込んでください。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2413` |
| Web UI | ボタン | ◀ 前へ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2419` |
| Web UI | テキスト | 全 0 件(ページ 0 / 0) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2420`, `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:295` |
| Web UI | ボタン | 次へ ▶ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2421` |
| Web UI | 見出し | 選択レコード詳細 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2425` |
| Web UI | テキスト | Detail JSON: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2427` |
| Web UI | 見出し | ログエクスポート | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2432` |
| Web UI | 見出し | 1. 監査ログのエクスポート | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2437` |
| Web UI | ボタン | クリア | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2446` |
| Web UI | ラベル | CSV(UTF-8 BOM 付き) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2449` |
| Web UI | ラベル | JSON | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2450` |
| Web UI | ボタン | 監査ログをダウンロード | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2453` |
| Web UI | テキスト | CSV は Excel 文字化け防止のため UTF-8(BOM 付き)で出力し、日時は表示タイムゾーン基準で整形します。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2455` |
| Web UI | 見出し | 2. アクセスログ・システムログファイル一覧 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2461` |
| Web UI | テキスト | 保存先: logs | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2462` |
| Web UI | ボタン | 再読み込み | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2464`, `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:789` |
| Web UI | ラベル | ファイル名 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2470` |
| Web UI | ラベル | 種別 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2471` |
| Web UI | ラベル | 最終更新日時 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2472` |
| Web UI | ラベル | サイズ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2473` |
| Web UI | ラベル | 操作 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2474` |
| Web UI | テキスト | ログファイルを読み込んでください。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2478` |
| Web UI | テキスト | レコード ID | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:97` |
| Web UI | テキスト | 発生日時 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:98` |
| Web UI | テキスト | カテゴリ | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:99` |
| Web UI | テキスト | 結果 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:100` |
| Web UI | テキスト | アクション | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:101` |
| Web UI | テキスト | 操作者 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:102` |
| Web UI | テキスト | 接続元 IP | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:103` |
| Web UI | テキスト | 対象リソース | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:104` |
| Web UI | テキスト | 直前ハッシュ | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:105` |
| Web UI | テキスト | エントリハッシュ | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:106` |
| Web UI | テキスト | audit-detail-json | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:108` |
| Web UI | テキスト | 全 ${auditTotalCount} 件中 ${start}〜${end} 件を表示(ページ ${auditCurrentPage} / ${auditTotalPages}) | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:300` |
| Web UI | テキスト | 指定された期間・条件に一致する監査ログはありません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:319` |
| Web UI | テキスト | 開始日は終了日以前の日付を指定してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:354` |
| Web UI | テキスト | ⚠ 整合性検証の実行に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:439` |
| Web UI | テキスト | 検証時刻: ${verifiedStr} / 検証件数: ${d.checkedCount ?? 0} 件 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:448` |
| Web UI | テキスト | ✓ ハッシュチェーン整合性: 正常(全 ${d.checkedCount ?? 0} 件の改ざんなし) | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:453` |
| Web UI | テキスト | 先頭ハッシュ: ${esc(d.firstEntryHash \|\| '-')} 末尾ハッシュ: ${esc(d.lastEntryHash \|\| '-')} | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:456` |
| Web UI | テキスト | 監査ログレコードはまだ 0 件です。ジェネシス状態で正常です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:457` |
| Web UI | テキスト | ⚠ ハッシュチェーン不整合(改ざんの可能性)を検出しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:461` |
| Web UI | テキスト | 不整合レコード ID: ${esc(d.mismatchRecordId \|\| '-')} 期待された直前ハッシュ: ${esc(d.expectedPrevHash \|\| '-')} 記録されていた直前ハッシュ: ${esc(d.actualPrevHash \|\| '-')} | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:463` |
| Web UI | テキスト | 現在ブロック中の IP アドレスはありません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:535` |
| Web UI | テキスト | 自動 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:541` |
| Web UI | テキスト | 手動 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:541` |
| Web UI | テキスト | 無期限 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:546` |
| Web UI | テキスト | ${safeIp} ${typeLabel} ${esc(item.reason \|\| '-')} ${esc(blockedAt)} ${esc(expiresAt)} 解除 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:548` |
| Web UI | テキスト | ブロック対象の IP アドレスを入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:570` |
| Web UI | テキスト | IP '${ip}' をブロックしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:588` |
| Web UI | テキスト | IP '${ipAddress}' のブロックを解除しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:608` |
| Web UI | テキスト | すべての IP ブロックを解除しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:641` |
| Web UI | テキスト | 開始日は終了日以前を指定してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:672` |
| Web UI | テキスト | セッションがタイムアウトしました。再度ログインしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:692`, `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:811` |
| Web UI | メッセージ | 監査ログ(${fileName})を ${format.toUpperCase()} 形式でエクスポートしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:716` |
| Web UI | メッセージ | function | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:718`, `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:834` |
| Web UI | テキスト | 監査ログのエクスポート中に通信エラーが発生しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:720` |
| Web UI | テキスト | ログファイルはありません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:734` |
| Web UI | テキスト | ${esc(f.fileName \|\| '')} ${esc(f.categoryDisplay \|\| 'システム')} ${esc(modifiedStr)} ${esc(formatBytes(f.sizeBytes ?? 0))} ダウンロード | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:743` |
| Web UI | ボタン | 読込中... | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:766` |
| Web UI | テキスト | 保存先: ${r.data.logDirectory \|\| 'logs'} (${Array.isArray(r.data.files) ? r.data.files.length : 0} 件) | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:778` |
| Web UI | テキスト | ログファイル一覧を更新しました(${ts}) | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:784` |
| Web UI | メッセージ | ログファイル '${fileName}' をダウンロードしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:832` |
| Web UI | テキスト | ログファイルのダウンロード中に通信エラーが発生しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/security-logs.js:836` |
| Desktop UI | メッセージ | 未検証 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:48` |
| Desktop UI | ラベル | 整合性検証: 未実行(上の「ハッシュチェーン整合性検証を実行」を押してください) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:57` |
| Desktop UI | メッセージ | 0 件 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:63`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:124`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:489` |
| Desktop UI | メッセージ | 全 0 件(ページ 0 / 0) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:121`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:488` |
| Desktop UI | メッセージ | 監査ログの取得に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:337` |
| Desktop UI | メッセージ | 指定された期間・条件に一致する監査ログはありません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:343` |
| Desktop UI | メッセージ | 監査ログを読み込みました。{AuditPaginationSummaryText}です。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:344` |
| Desktop UI | メッセージ | 開始日は終了日以前の日付を指定してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:437` |
| Desktop UI | メッセージ | 全 {totalCount} 件中 {start}〜{end} 件を表示(ページ {AuditCurrentPage} / {AuditTotalPages}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:495` |
| Desktop UI | メッセージ | 検証失敗 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:570` |
| Desktop UI | ラベル | ⚠ ハッシュチェーン整合性検証に失敗しました | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:571` |
| Desktop UI | メッセージ | サーバーから検証結果を取得できませんでした。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:574` |
| Desktop UI | メッセージ | {res.CheckedCount} 件 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:584` |
| Desktop UI | ラベル | ✓ ハッシュチェーン整合性: 正常(全 {res.CheckedCount} 件の改ざんなし) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:591` |
| Desktop UI | メッセージ | 先頭ハッシュ: {res.FirstEntryHash ?? "-"} 末尾ハッシュ: {res.LastEntryHash ?? "-"} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:593` |
| Desktop UI | メッセージ | 監査ログレコードは 0 件です。ジェネシス状態で正常です。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:594` |
| Desktop UI | ラベル | ⚠ ハッシュチェーン不整合(改ざんの可能性)を検出しました | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:601` |
| Desktop UI | メッセージ | 不整合レコード ID: {res.MismatchRecordId?.ToString() ?? "-"} 期待値 PrevHash: {res.ExpectedPrevHash ?? "-"} 実測値 PrevHash: {res.ActualPrevHash ?? "-"} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AuditLogs.cs:602` |
| Desktop UI | メッセージ | ブロック中の IP 一覧取得に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.IpBlocks.cs:75` |
| Desktop UI | メッセージ | ブロック対象の IP アドレスを入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.IpBlocks.cs:96` |
| Desktop UI | メッセージ | 手動ブロックの追加に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.IpBlocks.cs:107` |
| Desktop UI | メッセージ | IP ブロックの解除に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.IpBlocks.cs:143` |
| Desktop UI | メッセージ | IP ブロックの一括解除に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.IpBlocks.cs:192` |
| Desktop UI | メッセージ | 手動 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.IpBlocks.cs:237` |
| Desktop UI | メッセージ | 自動 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.IpBlocks.cs:237` |
| Desktop UI | メッセージ | 無期限 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.IpBlocks.cs:243` |
| Desktop UI | メッセージ | CSV(UTF-8 BOM 付き) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.LogExport.cs:56` |
| Desktop UI | ラベル | 保存先: logs | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.LogExport.cs:62` |
| Desktop UI | ラベル | 読込中... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.LogExport.cs:75` |
| Desktop UI | ラベル | 再読み込み | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.LogExport.cs:75` |
| Desktop UI | メッセージ | 開始日は終了日以前を指定してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.LogExport.cs:118` |
| Desktop UI | メッセージ | 監査ログのエクスポートに失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.LogExport.cs:131` |
| Desktop UI | メッセージ | 監査ログの保存をキャンセルしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.LogExport.cs:141` |
| Desktop UI | メッセージ | 監査ログ({dl.FileName})を {format.ToUpperInvariant()} 形式でエクスポートしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.LogExport.cs:146` |
| Desktop UI | メッセージ | ログファイル一覧の取得に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.LogExport.cs:170` |
| Desktop UI | ラベル | 保存先: {list.LogDirectory} ({list.Files.Count} 件) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.LogExport.cs:177` |
| Desktop UI | メッセージ | ログファイルのダウンロードに失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.LogExport.cs:208` |
| Desktop UI | メッセージ | ログファイルの保存をキャンセルしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.LogExport.cs:218` |
| Desktop UI | メッセージ | ログファイル '{dl.FileName}' をダウンロードしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.LogExport.cs:223` |
| Desktop UI | 見出し | 監査ログ & 検証 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3581` |
| Desktop UI | ボタン | ログ再読み込み | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3582` |
| Desktop UI | ボタン | ハッシュチェーン整合性検証を実行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3583` |
| Desktop UI | テキスト | 検証件数: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3591` |
| Desktop UI | テキスト | 検証時刻: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3592` |
| Desktop UI | テキスト | 開始日: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3608` |
| Desktop UI | テキスト | 終了日: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3613` |
| Desktop UI | ボタン | 当日 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3617` |
| Desktop UI | ボタン | 直近7日間 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3618` |
| Desktop UI | ボタン | 全期間(クリア) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3619` |
| Desktop UI | テキスト | カテゴリ: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3625` |
| Desktop UI | テキスト | 結果: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3629` |
| Desktop UI | テキスト | キーワード: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3633` |
| Desktop UI | プレースホルダー | 操作者・IP・アクション・リソース検索... | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3634` |
| Desktop UI | テキスト | 表示件数: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3637` |
| Desktop UI | ボタン | 検索 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3640` |
| Desktop UI | テキスト | 日時 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3650` |
| Desktop UI | テキスト | カテゴリ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3651` |
| Desktop UI | テキスト | アクション | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3652` |
| Desktop UI | テキスト | 結果 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3653` |
| Desktop UI | テキスト | 操作者 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3654` |
| Desktop UI | テキスト | 接続元 IP | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3655` |
| Desktop UI | テキスト | 対象リソース | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3656` |
| Desktop UI | テキスト | ハッシュ先頭 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3657` |
| Desktop UI | テキスト | 指定された期間・条件に一致する監査ログはありません。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3680` |
| Desktop UI | ボタン | ◀ 前へ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3686` |
| Desktop UI | ボタン | 次へ ▶ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3688` |
| Desktop UI | 見出し | 選択レコード詳細 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3694` |
| Desktop UI | テキスト | 発生日時: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3697` |
| Desktop UI | テキスト | 接続元 IP: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3698` |
| Desktop UI | テキスト | カテゴリ: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3701` |
| Desktop UI | テキスト | アクション: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3702` |
| Desktop UI | テキスト | 結果: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3703` |
| Desktop UI | テキスト | 操作者: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3705` |
| Desktop UI | テキスト | 対象リソース: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3706` |
| Desktop UI | テキスト | 直前ハッシュ: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3707` |
| Desktop UI | テキスト | エントリハッシュ: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3708` |
| Desktop UI | テキスト | Detail JSON: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3709` |
| Desktop UI | 見出し | ログエクスポート | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3717` |
| Desktop UI | テキスト | 1. 監査ログのエクスポート | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3728` |
| Desktop UI | テキスト | 開始日(任意): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3731` |
| Desktop UI | テキスト | 終了日(任意): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3736` |
| Desktop UI | ボタン | クリア | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3739` |
| Desktop UI | テキスト | 出力形式: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3741` |
| Desktop UI | ボタン | 監査ログをダウンロード | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3750` |
| Desktop UI | テキスト | CSV は Excel 文字化け防止のため UTF-8(BOM 付き)で出力し、日時は表示タイムゾーン基準で整形します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3752` |
| Desktop UI | テキスト | 2. アクセスログ・システムログファイル一覧 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3760` |
| Desktop UI | 見出し | ファイル名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3775` |
| Desktop UI | 見出し | 種別 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3776` |
| Desktop UI | 見出し | 最終更新日時 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3777` |
| Desktop UI | 見出し | サイズ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3778` |
| Desktop UI | 見出し | 操作 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3779` |
| Desktop UI | ラベル | ダウンロード | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3795` |
| Desktop UI | テキスト | ログファイルはありません。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3806` |
| バックエンド | メッセージ | 現在ブロック中の IP アドレスはありません。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.SecurityAndLogs.cs:140` |
| バックエンド | メッセージ | {count} 件の IP ブロックをすべて解除しました。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.SecurityAndLogs.cs:141` |
| バックエンド | メッセージ | 開始日時 (fromUtc) は有効な UTC ISO 8601 形式で指定してください。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.SecurityAndLogs.cs:156` |
| バックエンド | メッセージ | 終了日時 (toUtc) は有効な UTC ISO 8601 形式で指定してください。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.SecurityAndLogs.cs:167` |
| バックエンド | メッセージ | 開始日時 (fromUtc) は終了日時 (toUtc) 以前を指定してください。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.SecurityAndLogs.cs:174` |
| バックエンド | メッセージ | ページ番号 (page) は 1 以上の整数で指定してください。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.SecurityAndLogs.cs:183` |
| バックエンド | メッセージ | 表示件数 (pageSize) は 10〜500 の整数で指定してください。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.SecurityAndLogs.cs:194` |
| バックエンド | ラベル | 管理画面 | `src/JinraiFTPD.Management.Api/Services/IpBlockService.cs:219` |
| バックエンド | メッセージ | / 最終試行ユーザー: {username.Trim()} | `src/JinraiFTPD.Management.Api/Services/IpBlockService.cs:220` |
| バックエンド | メッセージ | {sourceLabel} ログイン連続失敗({recentFailures} 回 / {policy.WindowMinutes} 分内{userSuffix}) | `src/JinraiFTPD.Management.Api/Services/IpBlockService.cs:221` |
| バックエンド | メッセージ | 無期限(手動解除まで) | `src/JinraiFTPD.Management.Api/Services/IpBlockService.cs:236` |
| バックエンド | メッセージ | ブルートフォース検知により IP を自動ブロックしました(IP={normalizedIp}, 経路={sourceLabel}, 失敗回数={recentFailures}, 解除予定={expiresText}) | `src/JinraiFTPD.Management.Api/Services/IpBlockService.cs:238` |
| バックエンド | ラベル | ブルートフォース攻撃検知による自動 IP ブロック | `src/JinraiFTPD.Management.Api/Services/IpBlockService.cs:261` |
| バックエンド | メッセージ | IP アドレス '{normalizedIp}' ({sourceLabel}) でログイン連続失敗({recentFailures} 回)を検知し、アクセスを自動ブロックしました。解除予定: {expiresText} | `src/JinraiFTPD.Management.Api/Services/IpBlockService.cs:262` |
| バックエンド | メッセージ | 有効な IPv4 または IPv6 アドレスを指定してください。 | `src/JinraiFTPD.Management.Api/Services/IpBlockService.cs:345` |
| バックエンド | メッセージ | ブロック期間は 0(無期限)〜525600 分の範囲で指定してください。 | `src/JinraiFTPD.Management.Api/Services/IpBlockService.cs:350` |
| バックエンド | メッセージ | ループバックアドレス(127.0.0.1 / ::1)は安全保護のためブロック対象に追加できません。 | `src/JinraiFTPD.Management.Api/Services/IpBlockService.cs:355` |
| バックエンド | メッセージ | 現在ログイン中の管理者自身の接続元 IP アドレスはブロック対象に追加できません。 | `src/JinraiFTPD.Management.Api/Services/IpBlockService.cs:360` |
| バックエンド | メッセージ | ホワイトリストに含まれる IP アドレスはブロック対象に追加できません。 | `src/JinraiFTPD.Management.Api/Services/IpBlockService.cs:365` |
| バックエンド | メッセージ | 管理者による手動ブロック | `src/JinraiFTPD.Management.Api/Services/IpBlockService.cs:370` |
| バックエンド | メッセージ | IP '{normalizedTarget}' をブロックしました。 | `src/JinraiFTPD.Management.Api/Services/IpBlockService.cs:393` |
| バックエンド | メッセージ | 有効な IP アドレスを指定してください。 | `src/JinraiFTPD.Management.Api/Services/IpBlockService.cs:412` |
| バックエンド | メッセージ | 指定された IP '{normalizedTarget}' はブロック一覧に存在しません。 | `src/JinraiFTPD.Management.Api/Services/IpBlockService.cs:424` |
| バックエンド | メッセージ | IP '{normalizedTarget}' のブロックを解除しました。 | `src/JinraiFTPD.Management.Api/Services/IpBlockService.cs:443` |
| バックエンド | メッセージ | 出力形式は CSV または JSON を指定してください。 | `src/JinraiFTPD.Management.Api/Services/LogExportService.cs:75` |
| バックエンド | メッセージ | 開始日は終了日以前を指定してください。 | `src/JinraiFTPD.Management.Api/Services/LogExportService.cs:95` |
| バックエンド | メッセージ | 日時,ID,操作者種別,操作者ID,接続元IP,アクション,対象リソース,結果,詳細JSON,直前ハッシュ,エントリハッシュ | `src/JinraiFTPD.Management.Api/Services/LogExportService.cs:121` |
| バックエンド | メッセージ | ログファイル名を指定してください。 | `src/JinraiFTPD.Management.Api/Services/LogExportService.cs:300` |
| バックエンド | メッセージ | 不正なファイル名が指定されました。 | `src/JinraiFTPD.Management.Api/Services/LogExportService.cs:310`, `src/JinraiFTPD.Management.Api/Services/LogExportService.cs:330`, `src/JinraiFTPD.Management.Api/Services/LogExportService.cs:341` |
| バックエンド | メッセージ | 許可されていないパスへのアクセスが拒否されました。 | `src/JinraiFTPD.Management.Api/Services/LogExportService.cs:350`, `src/JinraiFTPD.Management.Api/Services/LogExportService.cs:372` |
| バックエンド | メッセージ | 指定されたログファイルが見つかりません。 | `src/JinraiFTPD.Management.Api/Services/LogExportService.cs:357` |
| バックエンド | メッセージ | シンボリックリンクのログファイルはダウンロードできません。 | `src/JinraiFTPD.Management.Api/Services/LogExportService.cs:366` |
| バックエンド | メッセージ | 終了日の形式が正しくありません。YYYY-MM-DD または ISO 8601 形式で指定してください。 | `src/JinraiFTPD.Management.Api/Services/LogExportService.cs:554` |
| バックエンド | メッセージ | 開始日の形式が正しくありません。YYYY-MM-DD または ISO 8601 形式で指定してください。 | `src/JinraiFTPD.Management.Api/Services/LogExportService.cs:555` |
| バックエンド | メッセージ | アクセス | `src/JinraiFTPD.Management.Api/Services/LogExportService.cs:598` |
| バックエンド | メッセージ | システム | `src/JinraiFTPD.Management.Api/Services/LogExportService.cs:601` |

### バックアップ＆リストア (385)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | バックアップ & リストア | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2487` |
| Web UI | ボタン | バックアップ作成 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2489` |
| Web UI | ボタン | 定期自動バックアップ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2490` |
| Web UI | ボタン | サーバー内バックアップ一覧 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2491` |
| Web UI | ボタン | リストア | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2492` |
| Web UI | テキスト | 一括バックアップ(ログ以外の全項目) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2503` |
| Web UI | テキスト | 項目を個別選択 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2504`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2591`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2743` |
| Web UI | テキスト | サーバー設定(ポート/待受IP/PASV/TLS/タイムゾーン) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2507` |
| Web UI | テキスト | FTPユーザー & グループ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2508`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2595`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2748` |
| Web UI | テキスト | VFS & マウント・ACL | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2509`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2596`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2749` |
| Web UI | テキスト | TLS 証明書(秘密鍵・ACME 設定含む) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2510` |
| Web UI | テキスト | 管理者アカウント(ロール・TOTP 設定含む) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2511` |
| Web UI | テキスト | 暗号化パスフレーズ: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2521` |
| Web UI | プレースホルダー | 12 文字以上 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2522` |
| Web UI | テキスト | 確認用パスフレーズ: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2524`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2608` |
| Web UI | プレースホルダー | 同じパスフレーズを再入力 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2525`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2609` |
| Web UI | ボタン | バックアップをダウンロード | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2528` |
| Web UI | ボタン | 最新状態に更新 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2540` |
| Web UI | テキスト | ドライブ容量: 読み込み中... | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2544` |
| Web UI | テキスト | 最終実行: 未実行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2551`, `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:242` |
| Web UI | テキスト | 定期自動バックアップを有効にする | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2558` |
| Web UI | テキスト | 実行スケジュール: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2561` |
| Web UI | ラベル | 毎日 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2563` |
| Web UI | ラベル | 毎週 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2564` |
| Web UI | テキスト | 曜日: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2567` |
| Web UI | ラベル | 日曜日 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2569` |
| Web UI | ラベル | 月曜日 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2570` |
| Web UI | ラベル | 火曜日 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2571` |
| Web UI | ラベル | 水曜日 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2572` |
| Web UI | ラベル | 木曜日 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2573` |
| Web UI | ラベル | 金曜日 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2574` |
| Web UI | ラベル | 土曜日 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2575` |
| Web UI | テキスト | 実行時刻(HH:mm): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2578` |
| Web UI | テキスト | 保存先ディレクトリ(未作成時は自動作成 / 使用率 80% 以上時は安全のため中断): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2583` |
| Web UI | プレースホルダー | 未入力時はデータディレクトリの backups/auto | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2584` |
| Web UI | テキスト | バックアップ対象 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2588` |
| Web UI | テキスト | 一括(ログ以外の全項目) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2590` |
| Web UI | テキスト | サーバー設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2594`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2747` |
| Web UI | テキスト | TLS 証明書 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2597`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2750` |
| Web UI | テキスト | 管理者アカウント | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2598`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2751` |
| Web UI | テキスト | 暗号化パスフレーズ: 未設定 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2603` |
| Web UI | テキスト | 暗号化パスフレーズ(変更しない場合は空欄): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2605` |
| Web UI | プレースホルダー | 12 文字以上(設定済み時は空欄で維持) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2606` |
| Web UI | テキスト | 保持日数(世代管理): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2615` |
| Web UI | ラベル | 0日(無制限) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2617` |
| Web UI | ラベル | 7日 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2618` |
| Web UI | ラベル | 14日 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2619` |
| Web UI | ラベル | 30日 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2620` |
| Web UI | ラベル | 365日 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2621` |
| Web UI | ラベル | 指定日数 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2622` |
| Web UI | テキスト | 指定日数(1〜3650 日): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2625` |
| Web UI | ボタン | 設定を保存 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2634` |
| Web UI | ボタン | 今すぐバックアップを実行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2635`, `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:404` |
| Web UI | テキスト | 保存先ドライブ: 読み込み中... | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2650` |
| Web UI | ボタン | 再読み込み | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2652`, `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:520` |
| Web UI | テキスト | 日より前のバックアップを削除 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2656` |
| Web UI | テキスト | 最低 1 世代を保護する | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2657` |
| Web UI | ボタン | 削除実行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2658` |
| Web UI | ボタン | はい、削除を実行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2663` |
| Web UI | ボタン | キャンセル | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2664`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2675`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2762` |
| Web UI | ボタン | はい、削除する | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2674` |
| Web UI | ラベル | 選択 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2682` |
| Web UI | ラベル | ファイル名 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2683` |
| Web UI | ラベル | 作成日時 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2684` |
| Web UI | ラベル | サイズ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2685` |
| Web UI | ラベル | 種別 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2686` |
| Web UI | ラベル | 操作 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2687` |
| Web UI | テキスト | 読み込み中... | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2691` |
| Web UI | テキスト | 0 件 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2696` |
| Web UI | テキスト | 選択中: なし | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2700` |
| Web UI | ボタン | 選択したバックアップをプレビュー・リストア | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2701` |
| Web UI | テキスト | リストア元: サーバー内バックアップ - | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2714` |
| Web UI | ボタン | ローカルファイル選択へ切替 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2715` |
| Web UI | テキスト | バックアップファイル (.jfbak): | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2718` |
| Web UI | テキスト | 復号パスフレーズ: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2721` |
| Web UI | プレースホルダー | 作成時に設定したパスフレーズ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2722` |
| Web UI | テキスト | 自動バックアップ用の保存済みパスフレーズを使用する | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2726` |
| Web UI | ボタン | 内容を確認(プレビュー) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2728` |
| Web UI | テキスト | 作成日時: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2734` |
| Web UI | テキスト | アプリバージョン: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2735` |
| Web UI | テキスト | フォーマット: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2736` |
| Web UI | テキスト | 一括リストア(ファイル内の全項目) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2742` |
| Web UI | ボタン | リストアを実行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2755` |
| Web UI | ボタン | はい、リストアを実行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2761` |
| Web UI | ラベル | サーバー設定 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:10` |
| Web UI | ラベル | FTPユーザー & グループ | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:11` |
| Web UI | ラベル | VFS & マウント・ACL | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:12` |
| Web UI | ラベル | TLS 証明書 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:13` |
| Web UI | ラベル | 管理者アカウント | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:14` |
| Web UI | テキスト | 対象カテゴリを 1 つ以上選択してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:94` |
| Web UI | テキスト | 暗号化パスフレーズを入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:97` |
| Web UI | テキスト | パスフレーズは 12 文字以上で入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:99` |
| Web UI | テキスト | 確認用パスフレーズが一致しません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:102`, `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:342` |
| Web UI | テキスト | セッションがタイムアウトしました。再度ログインしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:131`, `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:631` |
| Web UI | テキスト | 暗号化バックアップを作成しました(${fileName}) | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:159` |
| Web UI | テキスト | バックアップの作成中に通信エラーが発生しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:161` |
| Web UI | テキスト | 保存先ドライブ(${d.driveName \|\| '-'})空き容量: ${availStr} / ${totalStr} | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:219` |
| Web UI | テキスト | 使用率 ${pct.toFixed(1)}% | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:222` |
| Web UI | テキスト | 保存先ドライブの使用率が 80% 以上(現在 ${pct.toFixed(1)}%)のため、自動・即時バックアップは停止されます。古いバックアップを削除してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:230` |
| Web UI | テキスト | 最終実行(${dt}) / 状態: ${d.lastRunStatus \|\| '-'} - ${d.lastRunMessage \|\| ''} | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:240` |
| Web UI | テキスト | 暗号化パスフレーズ: 設定済み(変更しない場合は空欄) | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:288` |
| Web UI | テキスト | 暗号化パスフレーズ: 未設定(有効化時に 12 文字以上必須) | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:289` |
| Web UI | テキスト | バックアップ対象カテゴリを 1 つ以上選択してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:335` |
| Web UI | テキスト | 保持日数は 1〜3650 日の範囲で入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:338` |
| Web UI | テキスト | 暗号化パスフレーズは 12 文字以上で入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:341` |
| Web UI | テキスト | 定期自動バックアップ設定を保存しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:374` |
| Web UI | ボタン | 実行中... | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:390` |
| Web UI | テキスト | バックアップを作成しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:400` |
| Web UI | テキスト | 保存先(${data.backupDirectory \|\| '-'}) / ドライブ ${data.driveName \|\| '-'} 使用率 ${pct.toFixed(1)}% (空き: ${formatBytes(data.driveAvailableBytes \|\| 0)}) | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:423` |
| Web UI | テキスト | サーバー内にバックアップファイルはありません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:428` |
| Web UI | テキスト | ${esc(item.fileName)} ${esc(dt)} ${esc(formatBytes(item.sizeBytes))} ${esc(item.kindDisplay)} ダウンロード 削除 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:434` |
| Web UI | テキスト | 全 0 件 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:454` |
| Web UI | テキスト | 全 ${total} 件中 ${from}〜${to} 件を表示(ページ ${current} / ${totalPages}) | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:458` |
| Web UI | ボタン | 前へ | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:467` |
| Web UI | ボタン | = totalPages ? 'disabled' : ''}>次へ | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:482` |
| Web UI | ボタン | 読込中... | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:500` |
| Web UI | テキスト | なし | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:542` |
| Web UI | テキスト | リストア対象のバックアップを一覧から選択してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:552` |
| Web UI | テキスト | bk-res-server-filename | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:560` |
| Web UI | テキスト | ダウンロード中に通信エラーが発生しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:651` |
| Web UI | テキスト | bk-file-del-confirm-msg | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:662` |
| Web UI | テキスト | バックアップファイル '${fileName}' を削除しますか？この操作は取り消せません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:663` |
| Web UI | テキスト | '${fileName}' を削除しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:698` |
| Web UI | テキスト | 削除対象の日数は 1〜3650 日の範囲で入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:715` |
| Web UI | テキスト | bk-prune-confirm-msg | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:719` |
| Web UI | テキスト | ${days} 日より古いバックアップファイルを一括削除しますか？(最新の 1 世代は保護されます) | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:720` |
| Web UI | テキスト | ${days} 日より古いバックアップファイルをすべて一括削除しますか？この操作は取り消せません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:721` |
| Web UI | テキスト | 古いバックアップを削除しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:752` |
| Web UI | テキスト | datetime-sec | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:789` |
| Web UI | テキスト | バックアップファイル(.jfbak)を選択してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:813` |
| Web UI | テキスト | 復号パスフレーズを入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:817` |
| Web UI | テキスト | ・ ${esc(c.displayName)} : ${esc(c.countSummary)} | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:850` |
| Web UI | テキスト | (バックアップに含まれていません) | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:880` |
| Web UI | テキスト | 先に「内容を確認(プレビュー)」を実行してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:906` |
| Web UI | テキスト | リストアするカテゴリを 1 つ以上選択してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:917` |
| Web UI | メッセージ | 選択したカテゴリ(${names})をバックアップの内容で上書きリストアしますか？実行前に現在の設定はサーバー側へ自動退避されます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:923` |
| Web UI | テキスト | なお、管理者アカウントが含まれるため、現在ログイン中のセッションが切れて再ログインが必要になる場合があります。 | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:925` |
| Web UI | テキスト | bk-res-confirm-msg | `src/JinraiFTPD.Management.Api/wwwroot/js/backups.js:928` |
| Desktop UI | メッセージ | 毎日 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:101` |
| Desktop UI | メッセージ | 毎週 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:102` |
| Desktop UI | メッセージ | 日曜日 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:107` |
| Desktop UI | メッセージ | 月曜日 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:108` |
| Desktop UI | メッセージ | 火曜日 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:109` |
| Desktop UI | メッセージ | 水曜日 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:110` |
| Desktop UI | メッセージ | 木曜日 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:111` |
| Desktop UI | メッセージ | 金曜日 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:112` |
| Desktop UI | メッセージ | 土曜日 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:113` |
| Desktop UI | メッセージ | 0日(無制限) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:118` |
| Desktop UI | メッセージ | 7日 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:119` |
| Desktop UI | メッセージ | 14日 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:120` |
| Desktop UI | メッセージ | 30日 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:121` |
| Desktop UI | メッセージ | 365日 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:122` |
| Desktop UI | メッセージ | 指定日数 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:123` |
| Desktop UI | メッセージ | 暗号化パスフレーズ: 未設定 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:140` |
| Desktop UI | メッセージ | ドライブ容量: 未取得 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:146` |
| Desktop UI | メッセージ | 最終実行: 未実行 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:152`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:742` |
| Desktop UI | メッセージ | 保存先ドライブ: 未取得 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:177` |
| Desktop UI | メッセージ | 全 0 件 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:191`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:648` |
| Desktop UI | メッセージ | 定期自動バックアップ設定の取得に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:279` |
| Desktop UI | メッセージ | バックアップ対象カテゴリを 1 つ以上選択してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:303` |
| Desktop UI | メッセージ | 保持日数は 1〜3650 日の範囲で入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:307` |
| Desktop UI | メッセージ | 暗号化パスフレーズは 12 文字以上で入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:313` |
| Desktop UI | メッセージ | 確認用パスフレーズが一致しません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:317`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:202` |
| Desktop UI | メッセージ | 定期自動バックアップ設定の保存に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:348` |
| Desktop UI | メッセージ | 定期自動バックアップ設定を保存しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:356`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:357` |
| Desktop UI | メッセージ | 即時バックアップの実行に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:382` |
| Desktop UI | メッセージ | バックアップファイルのダウンロードに失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:442` |
| Desktop UI | メッセージ | 保存がキャンセルされました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:451`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:234` |
| Desktop UI | メッセージ | バックアップファイルを保存しました({dl.FileName}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:456` |
| Desktop UI | ダイアログ | バックアップファイル '{row.FileName}' を削除しますか？この操作は取り消せません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:468` |
| Desktop UI | メッセージ | バックアップの削除に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:499` |
| Desktop UI | メッセージ | 削除対象の日数は 1〜3650 日の範囲で入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:524` |
| Desktop UI | メッセージ | {BackupFilesPruneDays} 日より古いバックアップファイルを一括削除しますか？(最新の 1 世代は保護されます) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:529` |
| Desktop UI | メッセージ | {BackupFilesPruneDays} 日より古いバックアップファイルをすべて一括削除しますか？この操作は取り消せません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:530` |
| Desktop UI | メッセージ | 古いバックアップの一括削除に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:559` |
| Desktop UI | メッセージ | リストア対象のバックアップを一覧から選択してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:580` |
| Desktop UI | メッセージ | サーバー内バックアップ一覧の取得に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:619` |
| Desktop UI | メッセージ | 保存先({list.BackupDirectory}) / ドライブ {list.DriveName} 使用率 {list.DriveUsagePercent:F1}% (空き: {StorageSizeHelper.FormatBytes(list.DriveAvailableBytes)}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:640` |
| Desktop UI | メッセージ | 全 {list.TotalCount} 件中 {from}〜{to} 件を表示(ページ {list.Page} / {list.TotalPages}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:656` |
| Desktop UI | メッセージ | 暗号化パスフレーズ: 設定済み(変更しない場合は空欄) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:707` |
| Desktop UI | メッセージ | 暗号化パスフレーズ: 未設定(有効化時に 12 文字以上必須) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:708` |
| Desktop UI | メッセージ | 保存先ドライブ({d.DriveName})空き容量: {StorageSizeHelper.FormatBytes(d.DriveAvailableBytes)} / {StorageSizeHelper.FormatBytes(d.DriveTotalBytes)} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:721` |
| Desktop UI | メッセージ | 使用率 {d.DriveUsagePercent:F1}% | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:723` |
| Desktop UI | メッセージ | 保存先ドライブの使用率が 80% 以上(現在 {d.DriveUsagePercent:F1}%)のため、自動・即時バックアップは停止されます。古いバックアップを削除してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:727` |
| Desktop UI | メッセージ | 最終実行({FormatUiDateTime(lastAt, "yyyy/MM/dd HH:mm:ss")}) / 状態: {_lastAutoBackupSettings.LastRunStatus ?? "-"} - {_lastAutoBackupSettings.LastRunMessage ?? string.Empty} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.AutoBackup.cs:741` |
| Desktop UI | メッセージ | サーバー設定 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:27` |
| Desktop UI | メッセージ | FTPユーザー & グループ | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:28` |
| Desktop UI | メッセージ | VFS & マウント・ACL | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:29` |
| Desktop UI | メッセージ | TLS 証明書 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:30` |
| Desktop UI | メッセージ | 管理者アカウント | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:31` |
| Desktop UI | メッセージ | 対象カテゴリを 1 つ以上選択してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:189` |
| Desktop UI | メッセージ | 暗号化パスフレーズを入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:193` |
| Desktop UI | メッセージ | パスフレーズは 12 文字以上で入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:197` |
| Desktop UI | メッセージ | 暗号化バックアップの作成に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:223` |
| Desktop UI | メッセージ | 暗号化バックアップを作成しました({result.FileName}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:241` |
| Desktop UI | メッセージ | バックアップファイル(.jfbak)を選択してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:282` |
| Desktop UI | メッセージ | 復号パスフレーズを入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:286` |
| Desktop UI | メッセージ | バックアップのプレビューに失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:313` |
| Desktop UI | メッセージ | 先に「内容を確認(プレビュー)」を実行してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:356` |
| Desktop UI | メッセージ | リストアするカテゴリを 1 つ以上選択してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:363` |
| Desktop UI | メッセージ | 選択したカテゴリ({names})をバックアップの内容で上書きリストアしますか？実行前に現在の設定はサーバー側へ自動退避されます。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:370` |
| Desktop UI | メッセージ | なお、管理者アカウントが含まれるため、現在ログイン中のセッションが切れて再ログインが必要になる場合があります。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:373` |
| Desktop UI | メッセージ | リストアの実行に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Backups.cs:417` |
| Desktop UI | ボタン | バックアップ作成 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3818` |
| Desktop UI | ボタン | 定期自動バックアップ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3823` |
| Desktop UI | ボタン | サーバー内バックアップ一覧 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3828` |
| Desktop UI | ボタン | リストア | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3833` |
| Desktop UI | テキスト | 1. バックアップ対象の選択(システムログ・監査ログ等のログ/一時データは除外) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3851` |
| Desktop UI | ラベル | 一括バックアップ(ログ以外の全項目) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3853` |
| Desktop UI | ラベル | 項目を個別選択 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3854`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3956`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4190` |
| Desktop UI | ラベル | サーバー設定(ポート/待受IP/PASV/TLS/タイムゾーン) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3858` |
| Desktop UI | ラベル | FTPユーザー & グループ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3859`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3959`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4195` |
| Desktop UI | ラベル | VFS & マウント・ACL | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3860`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3960`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4196` |
| Desktop UI | ラベル | TLS 証明書(秘密鍵・ACME 設定含む) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3861` |
| Desktop UI | ラベル | 管理者アカウント(ロール・TOTP 設定含む) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3862` |
| Desktop UI | テキスト | 2. 暗号化パスフレーズ設定(GZip 圧縮 + AES-256-GCM + PBKDF2-HMAC-SHA256) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3870` |
| Desktop UI | テキスト | 秘密鍵やパスワードハッシュを含むため平文では出力されません。GZip 圧縮後に認証付き暗号化を行います。リストア時に同じパスフレーズが必要です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3871` |
| Desktop UI | プレースホルダー | 暗号化パスフレーズ (12 文字以上) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3873` |
| Desktop UI | プレースホルダー | 確認用パスフレーズ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3874`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3970` |
| Desktop UI | ボタン | バックアップをダウンロード | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3877` |
| Desktop UI | テキスト | 1. 保存先ドライブ容量と最終実行状態 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3895` |
| Desktop UI | ボタン | 最新状態に更新 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3896` |
| Desktop UI | テキスト | 2. 定期自動バックアップ設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3916` |
| Desktop UI | ラベル | 定期自動バックアップを有効にする | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3917` |
| Desktop UI | テキスト | 実行スケジュール: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3921` |
| Desktop UI | テキスト | 曜日: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3931` |
| Desktop UI | テキスト | 実行時刻(HH:mm): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3941` |
| Desktop UI | テキスト | 保存先ディレクトリ(未作成時は自動作成 / 使用率 80% 以上時は安全のため中断): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3947` |
| Desktop UI | プレースホルダー | 未入力時はデータディレクトリの backups/auto | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3948` |
| Desktop UI | テキスト | バックアップ対象 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3953` |
| Desktop UI | ラベル | 一括(ログ以外の全項目) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3955` |
| Desktop UI | ラベル | サーバー設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3958`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4194` |
| Desktop UI | ラベル | TLS 証明書 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3961`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4197` |
| Desktop UI | ラベル | 管理者アカウント | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3962`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4198` |
| Desktop UI | プレースホルダー | 暗号化パスフレーズ (12 文字以上 / 変更なしは空欄) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3969` |
| Desktop UI | テキスト | 保持日数(世代管理): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3976` |
| Desktop UI | テキスト | 指定日数(1〜3650 日): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3986` |
| Desktop UI | ラベル | 最低 1 世代を保護する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3989`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4022` |
| Desktop UI | ボタン | 設定を保存 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3993` |
| Desktop UI | ボタン | 今すぐバックアップを実行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:3994` |
| Desktop UI | テキスト | 1. 手動クリーンアップ(古いバックアップ削除) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4013` |
| Desktop UI | ボタン | 再読み込み | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4016` |
| Desktop UI | テキスト | 日より前のバックアップを削除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4021` |
| Desktop UI | ボタン | 削除実行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4023` |
| Desktop UI | ボタン | はい、削除を実行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4030` |
| Desktop UI | ボタン | キャンセル | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4031`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4047`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4209` |
| Desktop UI | テキスト | 2. サーバー内バックアップ一覧(1 ページ 20 件 / 新しい順) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4040` |
| Desktop UI | ボタン | はい、削除する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4046` |
| Desktop UI | テキスト | 選択 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4056` |
| Desktop UI | テキスト | ファイル名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4057` |
| Desktop UI | テキスト | 作成日時 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4058` |
| Desktop UI | テキスト | サイズ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4059` |
| Desktop UI | テキスト | 種別 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4060` |
| Desktop UI | テキスト | 操作 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4061` |
| Desktop UI | ボタン | DL | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4083` |
| Desktop UI | ツールチップ | ダウンロード | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4084` |
| Desktop UI | ボタン | 削除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4087` |
| Desktop UI | テキスト | サーバー内にバックアップファイルはありません。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4100` |
| Desktop UI | ボタン | 前へ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4112` |
| Desktop UI | ボタン | 次へ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4113` |
| Desktop UI | テキスト | 選択中: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4119` |
| Desktop UI | ラベル | 選択したバックアップをプレビュー・リストア | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4121` |
| Desktop UI | テキスト | 1. バックアップファイル(.jfbak)の選択と内容確認 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4143` |
| Desktop UI | テキスト | リストア元: サーバー内バックアップ ({0}) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4146` |
| Desktop UI | ボタン | ローカルファイル選択へ切替 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4147` |
| Desktop UI | プレースホルダー | .jfbak ファイルを選択してください | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4151` |
| Desktop UI | ボタン | ファイルを選択 (.jfbak) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4152` |
| Desktop UI | ラベル | 自動バックアップ用の保存済みパスフレーズを使用する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4154` |
| Desktop UI | プレースホルダー | 復号パスフレーズ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4158` |
| Desktop UI | ボタン | 内容を確認(プレビュー) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4159` |
| Desktop UI | テキスト | 2. プレビュー結果とリストア範囲の選択 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4166` |
| Desktop UI | テキスト | 作成日時: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4169` |
| Desktop UI | テキスト | アプリバージョン: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4170` |
| Desktop UI | テキスト | フォーマット: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4171` |
| Desktop UI | ラベル | 一括リストア(ファイル内の全項目) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4189` |
| Desktop UI | ボタン | リストアを実行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4202` |
| Desktop UI | ボタン | はい、リストアを実行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4208` |
| バックエンド | メッセージ | ルートドライブを特定できませんでした。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:86` |
| バックエンド | メッセージ | ドライブの準備ができていません。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:92` |
| バックエンド | メッセージ | 実行スケジュールは「毎日」または「毎週」を指定してください。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:268` |
| バックエンド | メッセージ | 曜日の指定が不正です。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:274` |
| バックエンド | メッセージ | 実行時刻は HH:mm 形式(00:00〜23:59)で入力してください。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:280` |
| バックエンド | メッセージ | 保存先ディレクトリに使用できない制御文字が含まれています。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:290` |
| バックエンド | メッセージ | 保存先ディレクトリのパス形式が正しくありません。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:294` |
| バックエンド | メッセージ | バックアップ対象カテゴリを 1 つ以上選択してください。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:316` |
| バックエンド | メッセージ | 不明なカテゴリが指定されました: {c} | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:322`, `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:1184` |
| バックエンド | メッセージ | バックアップ対象は「一括」または「個別選択」を指定してください。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:329` |
| バックエンド | メッセージ | 保持日数は 0(無制限) または 1〜{MaxRetentionDays} 日の範囲で指定してください。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:335` |
| バックエンド | メッセージ | 暗号化パスフレーズに使用できない制御文字が含まれています。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:345` |
| バックエンド | メッセージ | 暗号化パスフレーズは 12 文字以上で入力してください。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:349` |
| バックエンド | メッセージ | 暗号化パスフレーズは 128 文字以下で入力してください。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:353` |
| バックエンド | メッセージ | 確認用パスフレーズが一致しません。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:357`, `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:1136` |
| バックエンド | メッセージ | 定期自動バックアップを有効にするには、12 文字以上の暗号化パスフレーズを設定してください。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:366` |
| バックエンド | メッセージ | 自動バックアップ用の暗号化パスフレーズが未設定のため実行できません。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:428` |
| バックエンド | メッセージ | 保存先ドライブの使用率が 80% 以上(現在 {cap.UsagePercent:F1}%)のため、バックアップを実行できません。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:438` |
| バックエンド | メッセージ | 保存先ドライブの容量を確認できないため、バックアップを実行できません({cap.ErrorMessage ?? "不明なエラー"}) | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:439` |
| バックエンド | ラベル | バックアップ中断: ドライブ容量警告 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:449` |
| バックエンド | メッセージ | {failMsg} (対象ドライブ: {cap.DriveName}) | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:450` |
| バックエンド | ラベル | 定期自動バックアップ | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:506` |
| バックエンド | ラベル | 手動即時バックアップ | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:506` |
| バックエンド | メッセージ | {triggerLabel}を作成しました({fileName} / 古い世代を {prunedCount} 件削除) | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:508` |
| バックエンド | メッセージ | {triggerLabel}を作成しました({fileName}) | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:509` |
| バックエンド | メッセージ | バックアップの作成中にエラーが発生しました: {ex.Message} | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:538` |
| バックエンド | メッセージ | 自動 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:586` |
| バックエンド | メッセージ | 手動退避 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:586` |
| バックエンド | メッセージ | 削除対象の日数は 1〜{MaxRetentionDays} 日の範囲で指定してください。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:622` |
| バックエンド | メッセージ | {req.OlderThanDays} 日より前のバックアップを {deletedNames.Count} 件削除しました(解放容量: {FormatHumanBytes(freedBytes)}) | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:664` |
| バックエンド | メッセージ | {req.OlderThanDays} 日より前の削除対象バックアップはありませんでした。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:665` |
| バックエンド | メッセージ | バックアップファイル '{safeName}' を削除しました。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:736` |
| バックエンド | メッセージ | 指定されたファイル名が不正です。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:833` |
| バックエンド | メッセージ | シンボリックリンクのバックアップファイルは操作できません。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:979`, `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:995` |
| バックエンド | メッセージ | 指定されたバックアップファイルが見つかりません。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:1005` |
| バックエンド | メッセージ | 自動バックアップ用の保存済みパスフレーズが設定されていません。復号パスフレーズを直接入力してください。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:1108` |
| バックエンド | メッセージ | 復号パスフレーズを入力してください。 | `src/JinraiFTPD.Management.Api/Services/AutoBackupService.cs:1117`, `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:1076` |
| バックエンド | メッセージ | パスフレーズは 128 文字以下で入力してください。 | `src/JinraiFTPD.Management.Api/Services/BackupEncryptionService.cs:122` |
| バックエンド | メッセージ | パスフレーズが正しくないか、バックアップファイルが破損しています。 | `src/JinraiFTPD.Management.Api/Services/BackupEncryptionService.cs:126` |
| バックエンド | メッセージ | サーバー設定 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:51` |
| バックエンド | メッセージ | FTPユーザー & グループ | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:52` |
| バックエンド | メッセージ | VFS & マウント・ACL | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:53` |
| バックエンド | メッセージ | TLS 証明書 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:54` |
| バックエンド | メッセージ | 管理者アカウント | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:55` |
| バックエンド | メッセージ | リストア後に有効な最高管理者(SuperAdmin)が 0 名になるため、管理者アカウントのリストアを中止しました。 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:229` |
| バックエンド | メッセージ | リストア処理中にエラーが発生したためロールバックしました: {ex.Message} | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:253` |
| バックエンド | メッセージ | 実行前の設定をサーバー側へ自動退避しました({preRestoreFileName}) | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:264` |
| バックエンド | メッセージ | 管理画面の待受アドレスまたはポート設定が変更されたため、反映にはサーバー再起動が必要です。 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:277` |
| バックエンド | メッセージ | サーバー設定をランタイムへ反映しました。 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:281` |
| バックエンド | メッセージ | TLS 証明書をリストアしました。管理画面用証明書が切り替わった場合はページを再読み込み(Desktop は再接続)してください。 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:314` |
| バックエンド | メッセージ | TLS 証明書をリストアしました。 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:318` |
| バックエンド | メッセージ | FTPユーザーおよびグループ設定をリストアしました。 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:324` |
| バックエンド | メッセージ | VFS マウントおよび ACL 設定をリストアしました。 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:329` |
| バックエンド | メッセージ | 管理者アカウントをリストアしました。変更内容によっては現在のログインセッションが無効になり再ログインが必要になる場合があります。 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:335` |
| バックエンド | メッセージ | リストアが完了しました(リストアカテゴリ: {selected.Count} 件 / 事前自動退避: {preRestoreFileName}) | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:347` |
| バックエンド | メッセージ | バックアップファイル(.jfbak)を選択してください。 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:1072` |
| バックエンド | メッセージ | 暗号化パスフレーズを入力してください。 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:1116` |
| バックエンド | メッセージ | パスフレーズに使用できない制御文字が含まれています。 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:1122` |
| バックエンド | メッセージ | パスフレーズは 12 文字以上で入力してください。 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:1127` |
| バックエンド | メッセージ | バックアップファイルにリストア可能なカテゴリが含まれていません。 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:1156` |
| バックエンド | メッセージ | バックアップ・リストア方式は「一括」または「個別選択」を指定してください。 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:1164` |
| バックエンド | メッセージ | 対象カテゴリを 1 つ以上選択してください。 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:1176` |
| バックエンド | メッセージ | 選択されたカテゴリ '{BackupCategoryIds.GetDisplayName(c)}' はこのバックアップファイルに含まれていません。 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:1188` |
| バックエンド | メッセージ | サーバー設定: あり | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:1220` |
| バックエンド | メッセージ | FTPユーザー: {uc} 件 / グループ: {gc} 件 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:1230` |
| バックエンド | メッセージ | VFS マウント: {mc} 件 / ACL: {ac} 件 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:1240` |
| バックエンド | メッセージ | TLS 証明書: {cc} 件 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:1249` |
| バックエンド | メッセージ | 管理者アカウント: {adm} 件 | `src/JinraiFTPD.Management.Api/Services/BackupRestoreService.cs:1258` |

### モジュール管理 (751)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | モジュール管理 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2772` |
| Web UI | テキスト | 組み込み拡張モジュールの稼働状態・バージョン・依存関係・マスク済み設定を確認できます。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2773` |
| Web UI | ボタン | 再読み込み | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2777`, `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:818` |
| Web UI | テキスト | モジュール設定の変更が保存されています。変更を反映するには JinraiFTPD サーバーを再起動してください。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2782` |
| Web UI | ボタン | 今すぐサーバーを再起動 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2783` |
| Web UI | テキスト | 設定変更を反映するため、新規接続を停止し、進行中の転送完了または最大 60 秒経過後にサーバーを再起動します。よろしいですか？ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2786` |
| Web UI | ボタン | はい、再起動を実行 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2788` |
| Web UI | ボタン | キャンセル | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2789`, `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:137` |
| Web UI | テキスト | モジュール一覧を読み込み中... | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2798` |
| Web UI | テキスト | 組み込まれているモジュールはありません。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2799` |
| Web UI | テキスト | 閲覧専用 (変更は最高管理者のみ可能) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:34` |
| Web UI | テキスト | モジュールを有効にする(次回起動時に反映) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:56` |
| Web UI | ボタン | 保存 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:131`, `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:240` |
| Web UI | テキスト | 設定値の形式が不正です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:149` |
| Web UI | ボタン | 保存中... | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:216` |
| Web UI | テキスト | モジュール設定の保存に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:228` |
| Web UI | メッセージ | モジュール設定を保存しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:233` |
| Web UI | テキスト | モジュール設定の保存中に通信エラーが発生しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:235` |
| Web UI | テキスト | 合計 ${list.length} 件 (有効: ${enabledCount} / 無効: ${disabledCount} / 異常: ${errorCount}) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:293` |
| Web UI | テキスト | General | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:350` |
| Web UI | テキスト | 再起動待ち (次回起動時: ${configuredEnabled ? '有効' : '無効'}) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:375` |
| Web UI | テキスト | / 既定状態: ${mod?.defaultEnabled ? '有効' : '無効'} | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:402` |
| Web UI | テキスト | Discord やメール等の一般的なイベント通知は、サーバー設定の「イベント通知(Webhook / メール)」から設定できます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:420` |
| Web UI | ボタン | イベント通知設定(サーバー設定)を開く | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:427` |
| Web UI | テキスト | 依存モジュール: | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:442` |
| Web UI | テキスト | エラー詳細: | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:459` |
| Web UI | ボタン | 接続テスト (ClamAV 疎通確認) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:480`, `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:661` |
| Web UI | テキスト | モジュールを有効にすると接続テストを実行できます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:488` |
| Web UI | ボタン | 接続テスト (LDAP 疎通確認) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:524`, `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:691` |
| Web UI | テキスト | モジュールを有効化して再起動すると接続テストを実行できます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:532` |
| Web UI | テキスト | 設定を編集 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:555` |
| Web UI | テキスト | 設定詳細を表示 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:555` |
| Web UI | テキスト | 編集を閉じる | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:556` |
| Web UI | テキスト | 設定詳細を閉じる | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:556` |
| Web UI | ボタン | 確認中... | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:605` |
| Web UI | テキスト | 疎通確認に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:627` |
| Web UI | テキスト | 接続テストに失敗しました: ${reason} (確認時刻: ${checkedAt}) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:628` |
| Web UI | テキスト | 通信エラーが発生しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:635` |
| Web UI | テキスト | 接続テストに失敗しました: ${reason} | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:636` |
| Web UI | テキスト | 不明 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:665` |
| Web UI | テキスト | 接続正常 (ClamAV: ${ver} / 接続種別: ${endpointType} / 確認時刻: ${checkedAt}) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:668` |
| Web UI | テキスト | 接続失敗: ClamAV (clamd) へ接続できませんでした(接続種別: ${endpointType} / 確認時刻: ${checkedAt}) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:673` |
| Web UI | テキスト | 失敗 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:695`, `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:696` |
| Web UI | テキスト | 成功 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:695` |
| Web UI | テキスト | 確認済み | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:696` |
| Web UI | テキスト | 接続正常 (方式: ${secMode} / 接続先: ${endpoint} / Bind: ${bindText} / BaseDN: ${baseDnText} / 応答時間: ${latencyMs} ms / 確認時刻: ${checkedAt}) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:702` |
| Web UI | テキスト | LDAP サーバーへ接続できませんでした。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:705` |
| Web UI | テキスト | 接続失敗: ${detail} (方式: ${secMode} / 接続先: ${endpoint} / Bind: ${bindText} / BaseDN: ${baseDnText} / 確認時刻: ${checkedAt}) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:708` |
| Web UI | ボタン | 読込中... | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:784` |
| Web UI | テキスト | モジュール一覧の取得に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:793` |
| Web UI | テキスト | モジュール一覧を更新しました(${r.data.length} 件) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:805` |
| Web UI | テキスト | モジュール一覧の取得中に通信エラーが発生しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules.js:811` |
| Web UI | ツールチップ | イベント通知を JSON POST で送信する先 URL です。本番環境では https:// を指定してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:20` |
| Web UI | ツールチップ | 通知先 Webhook URL | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:20` |
| Web UI | ツールチップ | リクエストの HMAC-SHA256 署名生成に使用する秘密鍵です。受信側で送信元を検証できます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:21` |
| Web UI | ツールチップ | 署名シークレット (任意) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:21` |
| Web UI | ツールチップ | Webhook 通知を送信する対象イベントを選択します。未選択時は通知が送られません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:22` |
| Web UI | ツールチップ | 通知イベント | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:22` |
| Web UI | ツールチップ | Webhook サーバーの応答を待つ最大秒数です。1〜60 秒で指定でき、既定値は 5 秒です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:23` |
| Web UI | ツールチップ | 送信タイムアウト (秒) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:23` |
| Web UI | ツールチップ | 開発・検証向けに暗号化なしの http:// URL を許可します。本番環境ではオフを推奨します。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:24` |
| Web UI | ツールチップ | 平文 HTTP 接続を許可する (開発・検証用) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:24` |
| Web UI | ツールチップ | 通知本文に含めるサーバー識別名です。空欄の場合はサーバーの既定名が使用されます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:25` |
| Web UI | ツールチップ | 送信元サーバー名 (任意) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:25` |
| Web UI | ツールチップ | ClamAV (clamd) のホスト名または IP アドレスです。既定値は 127.0.0.1 です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:28` |
| Web UI | ツールチップ | 接続先ホスト | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:28` |
| Web UI | ツールチップ | clamd の TCP 待受ポート番号です。1〜65535 で指定でき、既定値は 3310 です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:29` |
| Web UI | ツールチップ | 接続先ポート | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:29`, `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:51` |
| Web UI | ツールチップ | Linux 環境で clamd とローカル通信する場合に指定します。指定時は TCP 接続より優先されます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:30` |
| Web UI | ツールチップ | Unix ドメインソケットパス (任意) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:30` |
| Web UI | ツールチップ | clamd との接続およびスキャン完了を待つ最大秒数です。1〜300 秒で指定でき、既定値は 30 秒です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:31` |
| Web UI | ツールチップ | 接続・スキャンタイムアウト (秒) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:31` |
| Web UI | ツールチップ | clamd 停止・タイムアウト・エラー発生時の挙動を指定します。安全重視なら「アップロードを拒否(安全側)」を選択してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:32` |
| Web UI | ツールチップ | スキャン障害時の動作 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:32` |
| Web UI | ツールチップ | ウイルススキャンを実行するファイルサイズ上限です。既定値は 26214400 バイト(約 25 MiB)です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:33` |
| Web UI | ツールチップ | 最大スキャンサイズ (バイト) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:33` |
| Web UI | ツールチップ | 最大スキャンサイズを超えるファイルがアップロードされた際の挙動を指定します。スキャンせず通す場合は「スキャンをスキップして許可」を選択してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:34` |
| Web UI | ツールチップ | 最大サイズ超過時の動作 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:34` |
| Web UI | ツールチップ | clamd へストリーミング送信する 1 回あたりのバイト数です。4096〜1048576 で指定でき、既定値は 65536 です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:35` |
| Web UI | ツールチップ | 転送チャンクサイズ (バイト) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:35` |
| Web UI | ツールチップ | MinIO や Wasabi 等の S3 互換ストレージ URL です。AWS S3 標準エンドポイント利用時は空欄にできます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:38` |
| Web UI | ツールチップ | 既定エンドポイント URL (任意) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:38` |
| Web UI | ツールチップ | AWS SigV4 署名で使用する既定リージョン名です。既定値は us-east-1 です。例: ap-northeast-1。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:39` |
| Web UI | ツールチップ | 既定リージョン | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:39` |
| Web UI | ツールチップ | 各 S3 マウントで未指定時に使用されるアクセスキー ID です。マウントごとに個別設定することもできます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:40` |
| Web UI | ツールチップ | 既定アクセスキー ID (任意) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:40` |
| Web UI | ツールチップ | 各 S3 マウントで未指定時に使用されるシークレットキーです。保存時はマスク表示され、変更時のみ入力します。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:41` |
| Web UI | ツールチップ | 既定シークレットアクセスキー (任意) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:41` |
| Web UI | ツールチップ | endpoint/bucket 形式の URL を使用します。MinIO 等の自己ホスト型 S3 互換サービスではオンを推奨します。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:42` |
| Web UI | ツールチップ | 既定で Path-Style URL を使用する (MinIO 等向け) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:42` |
| Web UI | ツールチップ | S3 API リクエスト 1 回あたりのタイムアウト秒数です。5〜600 秒で指定でき、既定値は 60 秒です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:43` |
| Web UI | ツールチップ | 通信タイムアウト (秒) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:43` |
| Web UI | ツールチップ | このサイズを超えるアップロードでマルチパート転送を開始します。既定値は 16777216 バイト(約 16 MiB)です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:44` |
| Web UI | ツールチップ | マルチパート開始しきい値 (バイト) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:44` |
| Web UI | ツールチップ | マルチパート転送の 1 パートあたりのサイズです。S3 仕様により最小 5 MiB (5242880 バイト) 以上を指定してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:45` |
| Web UI | ツールチップ | マルチパート分割サイズ (バイト・最小 5 MiB) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:45` |
| Web UI | ツールチップ | ディレクトリ名変更・移動時に一括コピー削除するオブジェクト数上限です。1〜100000 で指定でき、既定値は 1000 です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:46` |
| Web UI | ツールチップ | ディレクトリ移動の最大オブジェクト数 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:46` |
| Web UI | ツールチップ | LDAP / Active Directory サーバーのホスト名または IP アドレスです。例: ldap.example.com。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:49` |
| Web UI | ツールチップ | 接続先ホスト (必須) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:49` |
| Web UI | ツールチップ | 通信暗号化方式を選択します。通常は「LDAPS (推奨・既定ポート 636)」または「StartTLS」を選択してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:50` |
| Web UI | ツールチップ | 接続暗号化方式 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:50` |
| Web UI | ツールチップ | LDAP サーバーの TCP ポート番号です。既定値は LDAPS が 636、StartTLS / 平文が 389 です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:51` |
| Web UI | ツールチップ | TLS 証明書検証をスキップします。検証環境以外での有効化は中間者攻撃のリスクがあるため非推奨です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:52` |
| Web UI | ツールチップ | 自己署名・未検証の証明書を許可する | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:52` |
| Web UI | ツールチップ | LDAP サーバーとの接続・バインド・検索を待つ最大秒数です。1〜120 秒で指定でき、既定値は 10 秒です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:53` |
| Web UI | ツールチップ | 接続・検索タイムアウト (秒) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:53` |
| Web UI | ツールチップ | ユーザー検索を開始するディレクトリ DN です。Search+Bind モードでは必須です。例: dc=example,dc=com。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:54` |
| Web UI | ツールチップ | ベース DN (検索起点) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:54` |
| Web UI | ツールチップ | ユーザー検索時に使用する参照専用アカウントの DN です。匿名検索や Direct Bind では空欄にできます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:55` |
| Web UI | ツールチップ | バインド DN (任意・サービスアカウント) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:55` |
| Web UI | ツールチップ | バインド DN 用のパスワードです。保存時はマスク表示され、変更時のみ入力します。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:56` |
| Web UI | ツールチップ | バインドパスワード (任意) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:56` |
| Web UI | ツールチップ | 指定すると検索を省略し {username} を展開した DN で直接認証します。空欄時は Search+Bind モードになります。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:57` |
| Web UI | ツールチップ | ユーザー DN テンプレート (任意・Direct Bind 用) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:57` |
| Web UI | ツールチップ | ログイン名からユーザーを検索する LDAP フィルターです。{username} プレースホルダーを含めてください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:58` |
| Web UI | ツールチップ | ユーザー検索フィルター | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:58` |
| Web UI | ツールチップ | ベース DN からの検索対象階層を指定します。通常は「配下すべて」を選択します。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:59` |
| Web UI | ツールチップ | ユーザー検索範囲 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:59` |
| Web UI | ツールチップ | ユーザーを永続識別する属性名です。OpenLDAP は entryUUID、AD は objectGUID が一般的です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:60` |
| Web UI | ツールチップ | 外部ユーザー一意 ID 属性 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:60` |
| Web UI | ツールチップ | 管理画面や監査ログに表示するユーザー名の LDAP 属性名です。既定値は displayName です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:61` |
| Web UI | ツールチップ | 表示名属性 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:61` |
| Web UI | ツールチップ | ユーザーエントリ上で所属グループ DN を保持する属性名です。既定値は memberOf です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:62` |
| Web UI | ツールチップ | 所属グループ参照属性 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:62` |
| Web UI | ツールチップ | グループを別途検索する場合の起点 DN です。空欄時はベース DN が使用されます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:63` |
| Web UI | ツールチップ | グループ検索ベース DN (任意) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:63` |
| Web UI | ツールチップ | memberOf が使えない環境でグループ検索に用いるフィルターです。{userDn} 等を指定できます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:64` |
| Web UI | ツールチップ | グループ検索フィルター (任意) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:64` |
| Web UI | ツールチップ | グループエントリからグループ名を取り出す属性名です。既定値は cn です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:65` |
| Web UI | ツールチップ | グループ名属性 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:65` |
| Web UI | ツールチップ | 1 行 1 件で「外部グループ名または DN => JinraiFTPD グループ名」形式で対応付けます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:66` |
| Web UI | ツールチップ | グループマッピング (任意) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:66` |
| Web UI | ツールチップ | すべての LDAP 認証ユーザーに自動付与する JinraiFTPD グループ名です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:67` |
| Web UI | ツールチップ | 既定所属グループ (任意) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:67` |
| Web UI | ツールチップ | 1 行 1 グループで指定します。1 件以上設定すると、いずれかに所属するユーザーのみログインできます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:68` |
| Web UI | ツールチップ | ログイン必須グループ (任意) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:68` |
| Web UI | ツールチップ | LDAP 認証ユーザーへ割り当てる既定の権限レベルです。通常は「一般ユーザー」を選択します。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:69` |
| Web UI | ツールチップ | 既定ユーザー権限レベル | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:69` |
| Web UI | ツールチップ | LDAP ユーザーのログイン直後に移動する仮想ディレクトリパスです。既定値は / です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:70` |
| Web UI | ツールチップ | 既定ホーム仮想パス | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:70` |
| Web UI | ツールチップ | 値が小さいほど先に評価されます。ローカル認証 (100) の後に評価する場合は既定値 200 を維持してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:71` |
| Web UI | ツールチップ | 認証プロバイダ優先度 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:71` |
| Web UI | ツールチップ | 専用フォームを持たないモジュールの設定を JSON オブジェクト形式で編集します。マスク値 "********" はそのまま送信すると既存値が維持されます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:74` |
| Web UI | ツールチップ | モジュール設定 (JSON 形式) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:74` |
| Web UI | ラベル | ${labelText} の説明を表示 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:280` |
| Web UI | ラベル | aria-label | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:280` |
| Web UI | テキスト | 許可 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:318`, `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:337`, `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:759`, `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:760` |
| Web UI | テキスト | 拒否 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:318`, `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:337`, `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:759`, `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:760` |
| Web UI | ラベル | 有効 (Enabled) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:394` |
| Web UI | ラベル | 異常 (Error) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:397` |
| Web UI | ラベル | 無効 (Disabled) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:399` |
| Web UI | テキスト | 設定項目なし | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:413` |
| Web UI | テキスト | モジュール設定を表示(機密値はマスク済み) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:425` |
| Web UI | メッセージ | グループマッピング ${i + 1} 行目の形式が不正です。「外部グループ名またはDN => JinraiFTPDグループ名」形式で入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:502` |
| Web UI | メッセージ | グループマッピング ${i + 1} 行目では「=>」の左右両方にグループ名または DN を指定してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:507` |
| Web UI | テキスト | 設定済み(変更時のみ入力) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:559` |
| Web UI | テキスト | 変更する場合のみ新しいシークレットを入力 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:620`, `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:869` |
| Web UI | テキスト | 任意(HMAC-SHA256 署名シークレット) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:621` |
| Web UI | テキスト | シークレットをクリア | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:622`, `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:871` |
| Web UI | ラベル | ログイン | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:640` |
| Web UI | ラベル | アップロード | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:641` |
| Web UI | ラベル | ファイル削除 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:642` |
| Web UI | ラベル | マルウェア検知 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:643` |
| Web UI | ラベル | 平文許可 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:669` |
| Web UI | ラベル | 平文拒否 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:669` |
| Web UI | テキスト | 任意(未指定時はサーバー既定名) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:673` |
| Web UI | テキスト | 任意(例: /run/clamav/clamd.ctl) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:734` |
| Web UI | テキスト | アップロードを拒否(安全側) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:771` |
| Web UI | テキスト | スキャンせずアップロードを許可 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:772` |
| Web UI | テキスト | 目安: 約 ${(n / (1024 * 1024)).toFixed(2)} MiB | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:783`, `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:891` |
| Web UI | テキスト | 1 以上のバイト数を入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:784`, `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:892` |
| Web UI | テキスト | 上限超過ファイルを拒否 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:792` |
| Web UI | テキスト | スキャンをスキップして許可 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:793` |
| Web UI | テキスト | 例: https://s3.ap-northeast-1.amazonaws.com / http://127.0.0.1:9000 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:856` |
| Web UI | テキスト | 任意(IAM アクセスキー ID) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:862` |
| Web UI | テキスト | 任意(シークレットアクセスキー) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:870` |
| Web UI | テキスト | 目安: 約 ${(n / (1024 * 1024)).toFixed(2)} MiB (最小 5 MiB = 5242880 バイト以上) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:905` |
| Web UI | テキスト | S3 仕様により最小 5 MiB (5242880 バイト) 以上が必要です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:906` |
| Web UI | テキスト | ① 接続・TLS 設定 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1030` |
| Web UI | テキスト | 例: ldap.example.com | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1031` |
| Web UI | テキスト | LDAPS (推奨・既定ポート 636) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1035` |
| Web UI | テキスト | StartTLS (暗号化昇格・既定ポート 389) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1036` |
| Web UI | テキスト | 平文通信 (非推奨・既定ポート 389) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1037` |
| Web UI | テキスト | 平文 LDAP はパスワードが暗号化されません。LDAPS または StartTLS の利用を強く推奨します。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1041` |
| Web UI | ラベル | 未検証許可 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1059` |
| Web UI | ラベル | 未検証拒否 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1059` |
| Web UI | テキスト | サーバー証明書の検証が無効化されます。テスト環境以外での利用は非推奨です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1063` |
| Web UI | テキスト | ② ディレクトリ検索・バインド設定 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1090` |
| Web UI | テキスト | 例: dc=example,dc=com | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1091` |
| Web UI | テキスト | 例: cn=readonly,dc=example,dc=com | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1094` |
| Web UI | テキスト | 変更する場合のみ新しいパスワードを入力 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1101` |
| Web UI | テキスト | 任意(バインド DN 指定時に使用) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1102` |
| Web UI | テキスト | パスワードをクリア | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1103` |
| Web UI | テキスト | 空欄時は Search+Bind モード (例: uid={username},ou=users,dc=example,dc=com) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1108` |
| Web UI | テキスト | 配下すべて | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1115` |
| Web UI | テキスト | 直下のみ | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1116` |
| Web UI | テキスト | 基準 DN のみ | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1117` |
| Web UI | テキスト | 例: entryUUID / objectGUID | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1121` |
| Web UI | テキスト | ③ グループ・権限マッピング | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1128` |
| Web UI | テキスト | 空欄時はベース DN を使用 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1132` |
| Web UI | テキスト | 例: (&(objectClass=groupOfNames)(member={userDn})) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1135` |
| Web UI | テキスト | 1 行 1 件で「外部グループ名または DN => JinraiFTPD グループ名」形式で入力してください。DN 内に = が含まれるため => で区切ります。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1143` |
| Web UI | プレースホルダー | 例: CN=FTP Admins,OU=Groups,DC=example,DC=com => ftp-admins | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1148` |
| Web UI | テキスト | 任意(全 LDAP ユーザーに付与する既定グループ) | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1151` |
| Web UI | テキスト | 1 行 1 グループで入力してください。1 件以上指定すると、いずれかに所属するユーザーのみログインできます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1156` |
| Web UI | プレースホルダー | 例: ftp-users | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1161` |
| Web UI | テキスト | 一般ユーザー | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1165` |
| Web UI | テキスト | ゲスト | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1166` |
| Web UI | テキスト | 上位ユーザー | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1167` |
| Web UI | テキスト | 管理者権限 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1168` |
| Web UI | テキスト | 機密値が "********" の項目はそのまま送信すると既存のシークレットが保持されます。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1255` |
| Web UI | メッセージ | モジュール設定は JSON オブジェクト形式で入力してください。 | `src/JinraiFTPD.Management.Api/wwwroot/js/modules-editors.js:1267` |
| Desktop UI | メッセージ | アップロードを拒否(安全側) | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:38` |
| Desktop UI | メッセージ | スキャンせずアップロードを許可 | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:39` |
| Desktop UI | メッセージ | 上限超過ファイルを拒否 | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:45` |
| Desktop UI | メッセージ | スキャンをスキップして許可 | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:46` |
| Desktop UI | メッセージ | LDAPS (推奨・既定ポート 636) | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:52` |
| Desktop UI | メッセージ | StartTLS (暗号化昇格・既定ポート 389) | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:53` |
| Desktop UI | メッセージ | 平文通信 (非推奨・既定ポート 389) | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:54` |
| Desktop UI | メッセージ | 配下すべて | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:60` |
| Desktop UI | メッセージ | 直下のみ | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:61` |
| Desktop UI | メッセージ | 基準 DN のみ | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:62` |
| Desktop UI | メッセージ | 一般ユーザー | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:68` |
| Desktop UI | メッセージ | ゲスト | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:69` |
| Desktop UI | メッセージ | 上位ユーザー | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:70` |
| Desktop UI | メッセージ | 管理者権限 | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:71` |
| Desktop UI | ラベル | 平文拒否 | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:179` |
| Desktop UI | ラベル | 平文許可 | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:179` |
| Desktop UI | メッセージ | 平文拒否 | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:182`, `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:185`, `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:188` |
| Desktop UI | メッセージ | 平文許可 | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:182`, `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:185`, `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:188` |
| Desktop UI | ラベル | 未検証許可 | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:191` |
| Desktop UI | ラベル | 未検証拒否 | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:191` |
| Desktop UI | メッセージ | 未検証拒否 | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:194`, `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:197`, `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:200` |
| Desktop UI | メッセージ | 未検証許可 | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:194`, `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:197`, `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:200` |
| Desktop UI | ラベル | 拒否 | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:240` |
| Desktop UI | ラベル | 許可 | `src/JinraiFTPD.Desktop/ViewModels/DesktopModuleRowItem.Presentation.cs:241` |
| Desktop UI | メッセージ | 有効 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:398` |
| Desktop UI | メッセージ | 無効 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:398` |
| Desktop UI | ラベル | 再起動待ち (次回起動時: {(ConfiguredEnabled ? "有効" : "無効")}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:412` |
| Desktop UI | メッセージ | 目安: 約 {mib:F2} MiB | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:671`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:751` |
| Desktop UI | メッセージ | 1 以上のバイト数を入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:674`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:754` |
| Desktop UI | メッセージ | 目安: 約 {mib:F2} MiB (最小 5 MiB = 5242880 バイト以上) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:686` |
| Desktop UI | メッセージ | S3 仕様により最小 5 MiB (5242880 バイト) 以上が必要です。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:689` |
| Desktop UI | ラベル | 接続テスト (ClamAV 疎通確認) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:706` |
| Desktop UI | ラベル | 確認中... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:706`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:792` |
| Desktop UI | メッセージ | 編集を閉じる | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:728` |
| Desktop UI | メッセージ | 設定を編集 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:728` |
| Desktop UI | メッセージ | 設定詳細を表示 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:729` |
| Desktop UI | メッセージ | 設定詳細を閉じる | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:729` |
| Desktop UI | ラベル | 保存 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:735` |
| Desktop UI | ラベル | 保存中... | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:735` |
| Desktop UI | ラベル | 接続テスト (LDAP 疎通確認) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:792` |
| Desktop UI | メッセージ | TimeoutSeconds には整数を入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:929`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:965`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1001`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1058` |
| Desktop UI | メッセージ | Port には整数を入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:959`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1052` |
| Desktop UI | メッセージ | MaxScanSizeBytes には整数を入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:971` |
| Desktop UI | メッセージ | ChunkSizeBytes には整数を入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:977` |
| Desktop UI | メッセージ | MultipartThresholdBytes には整数を入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1007` |
| Desktop UI | メッセージ | MultipartPartSizeBytes には整数を入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1013` |
| Desktop UI | メッセージ | MultipartPartSizeBytes は 5 MiB(5242880 バイト)以上を指定してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1019` |
| Desktop UI | メッセージ | MaxRenameObjects には整数を入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1025` |
| Desktop UI | メッセージ | Priority には整数を入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1064` |
| Desktop UI | メッセージ | GroupMapping の形式が不正です。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1070` |
| Desktop UI | メッセージ | Settings は JSON オブジェクト形式で入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1115` |
| Desktop UI | メッセージ | Settings JSON の構文が不正です: {ex.Message} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1130` |
| Desktop UI | メッセージ | GroupMapping {i + 1} 行目の形式が不正です。「外部グループ名またはDN => JinraiFTPDグループ名」形式で入力してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1224` |
| Desktop UI | メッセージ | GroupMapping {i + 1} 行目では「=>」の左右両方にグループ名または DN を指定してください。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1232` |
| Desktop UI | メッセージ | 有効 (Enabled) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1425` |
| Desktop UI | メッセージ | 異常 (Error) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1430` |
| Desktop UI | メッセージ | 無効 (Disabled) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1433` |
| Desktop UI | メッセージ | モジュール管理 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1512` |
| Desktop UI | メッセージ | モジュールの有効化および設定変更は最高管理者(SuperAdmin)のみ操作できます。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1568` |
| Desktop UI | メッセージ | 入力内容が不正です。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1579` |
| Desktop UI | メッセージ | モジュール設定の保存に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1596` |
| Desktop UI | メッセージ | モジュール設定を保存しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1602` |
| Desktop UI | メッセージ | モジュール設定の保存中にエラーが発生しました: {ex.Message} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1606` |
| Desktop UI | メッセージ | モジュール一覧の取得に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1649` |
| Desktop UI | メッセージ | 合計 {items.Count} 件 (有効: {enabledCount} / 無効: {disabledCount} / 異常: {errorCount}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1698` |
| Desktop UI | メッセージ | モジュール一覧を更新しました({items.Count} 件) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1705` |
| Desktop UI | メッセージ | モジュール一覧の取得に失敗しました: {ex.Message} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1713` |
| Desktop UI | メッセージ | 不明 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1746` |
| Desktop UI | メッセージ | 接続正常 (ClamAV: {versionText} / 接続種別: {endpointType} / 確認時刻: {checkedAt}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1747` |
| Desktop UI | メッセージ | 接続失敗: ClamAV (clamd) へ接続できませんでした(接続種別: {endpointType} / 確認時刻: {checkedAt}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1750` |
| Desktop UI | メッセージ | 成功 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1778` |
| Desktop UI | メッセージ | 失敗 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1778`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1779` |
| Desktop UI | メッセージ | 確認済み | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1779` |
| Desktop UI | メッセージ | 接続正常 (方式: {secMode} / 接続先: {endpoint} / Bind: {bindText} / BaseDN: {baseDnText} / 応答時間: {res.LatencyMs} ms / 確認時刻: {checkedAt}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1782` |
| Desktop UI | メッセージ | LDAP サーバーへ接続できませんでした。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1785` |
| Desktop UI | メッセージ | 接続失敗: {detail} (方式: {secMode} / 接続先: {endpoint} / Bind: {bindText} / BaseDN: {baseDnText} / 確認時刻: {checkedAt}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1786` |
| Desktop UI | メッセージ | 疎通確認に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1820` |
| Desktop UI | メッセージ | 接続テストに失敗しました: {reason} (確認時刻: {checkedAt}) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1822` |
| Desktop UI | メッセージ | 接続テストに失敗しました: {ex.Message} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Modules.cs:1831` |
| Desktop UI | 見出し | モジュール管理 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4222` |
| Desktop UI | テキスト | 組み込み拡張モジュールの稼働状態・バージョン・依存関係・マスク済み設定を確認できます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4223` |
| Desktop UI | ボタン | 再読み込み | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4234`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4295` |
| Desktop UI | テキスト | モジュール設定の変更が保存されています。変更を反映するには JinraiFTPD サーバーを再起動してください。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4251` |
| Desktop UI | ラベル | 今すぐサーバーを再起動 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4258` |
| Desktop UI | テキスト | 設定変更を反映するため、新規接続を停止し、進行中の転送完了または最大 60 秒経過後にサーバーを再起動します。よろしいですか？ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4272` |
| Desktop UI | ボタン | はい、再起動を実行 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4277` |
| Desktop UI | ボタン | キャンセル | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4278`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5218` |
| Desktop UI | ボタン | 閉じる | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4296` |
| Desktop UI | テキスト | モジュールの有効化および設定変更は最高管理者(SuperAdmin)のみ操作できます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4306` |
| Desktop UI | テキスト | モジュール一覧を読み込み中... | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4318` |
| Desktop UI | テキスト | 組み込まれているモジュールはありません。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4329` |
| Desktop UI | テキスト | 既定状態: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4380` |
| Desktop UI | テキスト | Discord やメール等の一般的なイベント通知は、サーバー設定の「イベント通知(Webhook / メール)」から設定できます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4392` |
| Desktop UI | ボタン | イベント通知設定(サーバー設定)を開く | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4396` |
| Desktop UI | テキスト | 依存モジュール: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4406` |
| Desktop UI | テキスト | エラー詳細: {0} | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4418` |
| Desktop UI | テキスト | モジュールを有効にすると接続テストを実行できます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4433` |
| Desktop UI | テキスト | モジュールを有効化して再起動すると接続テストを実行できます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4461` |
| Desktop UI | テキスト | 閲覧専用 (変更は最高管理者のみ可能) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4503` |
| Desktop UI | ラベル | モジュールを有効にする(次回起動時に反映) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4521` |
| Desktop UI | ツールチップ | 有効にすると次回サーバー起動時からこのモジュールが読み込まれます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4524` |
| Desktop UI | ツールチップ | イベント通知を JSON POST で送信する先 URL です。本番環境では https:// を指定してください。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4532`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4533`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4537` |
| Desktop UI | テキスト | 通知先 Webhook URL | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4532` |
| Desktop UI | プレースホルダー | https://hooks.example.com/services/... | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4537` |
| Desktop UI | ツールチップ | リクエストの HMAC-SHA256 署名生成に使用する秘密鍵です。受信側で送信元を検証できます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4543`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4544`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4567` |
| Desktop UI | テキスト | 署名シークレット (任意) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4543` |
| Desktop UI | テキスト | 設定済み(変更時のみ入力) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4554`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4805`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4998` |
| Desktop UI | ラベル | シークレットをクリア | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4556`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4807` |
| Desktop UI | プレースホルダー | 変更する場合のみ新しいシークレットを入力 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4569`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4820` |
| Desktop UI | ツールチップ | Webhook 通知を送信する対象イベントを選択します。未選択時は通知が送られません。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4574`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4575` |
| Desktop UI | テキスト | 通知イベント | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4574` |
| Desktop UI | ラベル | ログイン | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4580` |
| Desktop UI | ラベル | アップロード | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4581` |
| Desktop UI | ラベル | ファイル削除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4582` |
| Desktop UI | ラベル | マルウェア検知 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4583` |
| Desktop UI | ツールチップ | Webhook サーバーの応答を待つ最大秒数です。1〜60 秒で指定でき、既定値は 5 秒です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4589`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4590`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4594` |
| Desktop UI | テキスト | 送信タイムアウト (秒) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4589` |
| Desktop UI | ラベル | 平文 HTTP 接続を許可する (開発・検証用) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4598` |
| Desktop UI | ツールチップ | 開発・検証向けに暗号化なしの http:// URL を許可します。本番環境ではオフを推奨します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4601`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4603` |
| Desktop UI | ツールチップ | 通知本文に含めるサーバー識別名です。空欄の場合はサーバーの既定名が使用されます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4620`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4621`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4625` |
| Desktop UI | テキスト | 送信元サーバー名 (任意) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4620` |
| Desktop UI | プレースホルダー | 未指定時はサーバー既定名 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4625` |
| Desktop UI | ツールチップ | ClamAV (clamd) のホスト名または IP アドレスです。既定値は 127.0.0.1 です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4633`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4634`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4638` |
| Desktop UI | テキスト | 接続先ホスト | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4633` |
| Desktop UI | ツールチップ | clamd の TCP 待受ポート番号です。1〜65535 で指定でき、既定値は 3310 です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4642`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4643`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4647` |
| Desktop UI | テキスト | 接続先ポート | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4642`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4917` |
| Desktop UI | テキスト | Unix ドメインソケットパス (任意) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4651` |
| Desktop UI | ツールチップ | Linux 環境で clamd とローカル通信する場合に指定します。指定時は TCP 接続より優先されます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4651`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4652`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4656` |
| Desktop UI | プレースホルダー | 任意(例: /run/clamav/clamd.ctl) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4656` |
| Desktop UI | ツールチップ | clamd との接続およびスキャン完了を待つ最大秒数です。1〜300 秒で指定でき、既定値は 30 秒です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4660`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4661`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4665` |
| Desktop UI | テキスト | 接続・スキャンタイムアウト (秒) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4660` |
| Desktop UI | ツールチップ | clamd 停止・タイムアウト・エラー発生時の挙動を指定します。安全重視なら「アップロードを拒否(安全側)」を選択してください。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4669`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4670`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4681` |
| Desktop UI | テキスト | スキャン障害時の動作 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4669` |
| Desktop UI | ツールチップ | ウイルススキャンを実行するファイルサイズ上限です。既定値は 26214400 バイト(約 25 MiB)です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4706`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4707`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4712` |
| Desktop UI | テキスト | 最大スキャンサイズ (バイト) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4706` |
| Desktop UI | ツールチップ | 最大スキャンサイズを超えるファイルがアップロードされた際の挙動を指定します。スキャンせず通す場合は「スキャンをスキップして許可」を選択してください。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4716`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4717`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4728` |
| Desktop UI | テキスト | 最大サイズ超過時の動作 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4716` |
| Desktop UI | ツールチップ | clamd へストリーミング送信する 1 回あたりのバイト数です。4096〜1048576 で指定でき、既定値は 65536 です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4753`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4754`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4758` |
| Desktop UI | テキスト | 転送チャンクサイズ (バイト) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4753` |
| Desktop UI | ツールチップ | MinIO や Wasabi 等の S3 互換ストレージ URL です。AWS S3 標準エンドポイント利用時は空欄にできます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4766`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4767`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4771` |
| Desktop UI | テキスト | 既定エンドポイント URL (任意) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4766` |
| Desktop UI | プレースホルダー | https://s3.ap-northeast-1.amazonaws.com | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4771` |
| Desktop UI | ツールチップ | AWS SigV4 署名で使用する既定リージョン名です。既定値は us-east-1 です。例: ap-northeast-1。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4775`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4776`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4780` |
| Desktop UI | テキスト | 既定リージョン | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4775` |
| Desktop UI | プレースホルダー | us-east-1 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4780` |
| Desktop UI | ツールチップ | 各 S3 マウントで未指定時に使用されるアクセスキー ID です。マウントごとに個別設定することもできます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4784`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4785`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4789` |
| Desktop UI | テキスト | 既定アクセスキー ID (任意) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4784` |
| Desktop UI | プレースホルダー | IAM アクセスキー ID | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4789` |
| Desktop UI | テキスト | 既定シークレットアクセスキー (任意) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4794` |
| Desktop UI | ツールチップ | 各 S3 マウントで未指定時に使用されるシークレットキーです。保存時はマスク表示され、変更時のみ入力します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4794`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4795`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4818` |
| Desktop UI | ラベル | 既定で Path-Style URL を使用する (MinIO 等向け) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4823` |
| Desktop UI | ツールチップ | endpoint/bucket 形式の URL を使用します。MinIO 等の自己ホスト型 S3 互換サービスではオンを推奨します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4826`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4828` |
| Desktop UI | テキスト | 通信タイムアウト (秒) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4834` |
| Desktop UI | ツールチップ | S3 API リクエスト 1 回あたりのタイムアウト秒数です。5〜600 秒で指定でき、既定値は 60 秒です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4834`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4835`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4839` |
| Desktop UI | ツールチップ | このサイズを超えるアップロードでマルチパート転送を開始します。既定値は 16777216 バイト(約 16 MiB)です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4843`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4844`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4849` |
| Desktop UI | テキスト | マルチパート開始しきい値 (バイト) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4843` |
| Desktop UI | ツールチップ | マルチパート転送の 1 パートあたりのサイズです。S3 仕様により最小 5 MiB (5242880 バイト) 以上を指定してください。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4853`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4854`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4859` |
| Desktop UI | テキスト | マルチパート分割サイズ (バイト・最小 5 MiB) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4853` |
| Desktop UI | テキスト | ディレクトリ移動の最大オブジェクト数 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4863` |
| Desktop UI | ツールチップ | ディレクトリ名変更・移動時に一括コピー削除するオブジェクト数上限です。1〜100000 で指定でき、既定値は 1000 です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4863`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4864`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4868` |
| Desktop UI | 見出し | ① 接続・TLS 設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4874` |
| Desktop UI | テキスト | 接続先ホスト (必須) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4877` |
| Desktop UI | ツールチップ | LDAP / Active Directory サーバーのホスト名または IP アドレスです。例: ldap.example.com。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4877`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4878`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4882` |
| Desktop UI | プレースホルダー | ldap.example.com | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4882` |
| Desktop UI | テキスト | 接続暗号化方式 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4886` |
| Desktop UI | ツールチップ | 通信暗号化方式を選択します。通常は「LDAPS (推奨・既定ポート 636)」または「StartTLS」を選択してください。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4886`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4887`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4894` |
| Desktop UI | テキスト | 平文 LDAP はパスワードが暗号化されません。LDAPS または StartTLS の利用を強く推奨します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4910` |
| Desktop UI | ツールチップ | LDAP サーバーの TCP ポート番号です。既定値は LDAPS が 636、StartTLS / 平文が 389 です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4917`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4918`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4922` |
| Desktop UI | ラベル | 自己署名・未検証の証明書を許可する | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4925` |
| Desktop UI | ツールチップ | TLS 証明書検証をスキップします。検証環境以外での有効化は中間者攻撃のリスクがあるため非推奨です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4928`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4930` |
| Desktop UI | テキスト | サーバー証明書の検証が無効化されます。テスト環境以外での利用は非推奨です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4950` |
| Desktop UI | テキスト | 接続・検索タイムアウト (秒) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4957` |
| Desktop UI | ツールチップ | LDAP サーバーとの接続・バインド・検索を待つ最大秒数です。1〜120 秒で指定でき、既定値は 10 秒です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4957`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4958`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4962` |
| Desktop UI | 見出し | ② ディレクトリ検索・バインド設定 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4965` |
| Desktop UI | ツールチップ | ユーザー検索を開始するディレクトリ DN です。Search+Bind モードでは必須です。例: dc=example,dc=com。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4968`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4969`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4973` |
| Desktop UI | テキスト | ベース DN (検索起点) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4968` |
| Desktop UI | プレースホルダー | dc=example,dc=com | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4973` |
| Desktop UI | ツールチップ | ユーザー検索時に使用する参照専用アカウントの DN です。匿名検索や Direct Bind では空欄にできます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4977`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4978`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4982` |
| Desktop UI | テキスト | バインド DN (任意・サービスアカウント) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4977` |
| Desktop UI | プレースホルダー | cn=readonly,dc=example,dc=com | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4982` |
| Desktop UI | テキスト | バインドパスワード (任意) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4987` |
| Desktop UI | ツールチップ | バインド DN 用のパスワードです。保存時はマスク表示され、変更時のみ入力します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4987`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:4988`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5011` |
| Desktop UI | ラベル | パスワードをクリア | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5000` |
| Desktop UI | プレースホルダー | 変更する場合のみ新しいパスワードを入力 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5013` |
| Desktop UI | テキスト | ユーザー DN テンプレート (任意・Direct Bind 用) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5017` |
| Desktop UI | ツールチップ | 指定すると検索を省略し {username} を展開した DN で直接認証します。空欄時は Search+Bind モードになります。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5017`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5018`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5022` |
| Desktop UI | プレースホルダー | 空欄時は Search+Bind モード (例: uid={username},ou=users,dc=example,dc=com) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5022` |
| Desktop UI | ツールチップ | ログイン名からユーザーを検索する LDAP フィルターです。{username} プレースホルダーを含めてください。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5026`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5027`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5031` |
| Desktop UI | テキスト | ユーザー検索フィルター | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5026` |
| Desktop UI | ツールチップ | ベース DN からの検索対象階層を指定します。通常は「配下すべて」を選択します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5035`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5036`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5043` |
| Desktop UI | テキスト | ユーザー検索範囲 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5035` |
| Desktop UI | テキスト | 外部ユーザー一意 ID 属性 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5055` |
| Desktop UI | ツールチップ | ユーザーを永続識別する属性名です。OpenLDAP は entryUUID、AD は objectGUID が一般的です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5055`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5056`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5060` |
| Desktop UI | プレースホルダー | entryUUID / objectGUID | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5060` |
| Desktop UI | ツールチップ | 管理画面や監査ログに表示するユーザー名の LDAP 属性名です。既定値は displayName です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5064`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5065`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5069` |
| Desktop UI | テキスト | 表示名属性 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5064` |
| Desktop UI | プレースホルダー | displayName | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5069` |
| Desktop UI | 見出し | ③ グループ・権限マッピング | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5072` |
| Desktop UI | テキスト | 所属グループ参照属性 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5075` |
| Desktop UI | ツールチップ | ユーザーエントリ上で所属グループ DN を保持する属性名です。既定値は memberOf です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5075`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5076`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5080` |
| Desktop UI | プレースホルダー | memberOf | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5080` |
| Desktop UI | テキスト | グループ検索ベース DN (任意) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5084` |
| Desktop UI | ツールチップ | グループを別途検索する場合の起点 DN です。空欄時はベース DN が使用されます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5084`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5085`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5089` |
| Desktop UI | プレースホルダー | 空欄時はベース DN を使用 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5089` |
| Desktop UI | ツールチップ | memberOf が使えない環境でグループ検索に用いるフィルターです。{userDn} 等を指定できます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5093`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5094`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5098` |
| Desktop UI | テキスト | グループ検索フィルター (任意) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5093` |
| Desktop UI | プレースホルダー | (&(objectClass=groupOfNames)(member={userDn})) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5098` |
| Desktop UI | ツールチップ | グループエントリからグループ名を取り出す属性名です。既定値は cn です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5102`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5103`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5107` |
| Desktop UI | テキスト | グループ名属性 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5102` |
| Desktop UI | プレースホルダー | cn | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5107` |
| Desktop UI | テキスト | グループマッピング (任意) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5111` |
| Desktop UI | ツールチップ | 1 行 1 件で「外部グループ名または DN => JinraiFTPD グループ名」形式で対応付けます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5111`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5112`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5122` |
| Desktop UI | テキスト | 1 行 1 件で「外部グループ名または DN => JinraiFTPD グループ名」形式で入力してください。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5116` |
| Desktop UI | プレースホルダー | CN=FTP Admins,OU=Groups,DC=example,DC=com => ftp-admins | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5123` |
| Desktop UI | ツールチップ | すべての LDAP 認証ユーザーに自動付与する JinraiFTPD グループ名です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5127`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5128`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5132` |
| Desktop UI | テキスト | 既定所属グループ (任意) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5127` |
| Desktop UI | テキスト | ログイン必須グループ (任意) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5136` |
| Desktop UI | ツールチップ | 1 行 1 グループで指定します。1 件以上設定すると、いずれかに所属するユーザーのみログインできます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5136`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5137`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5147` |
| Desktop UI | テキスト | 1 行 1 グループで入力してください(指定時はいずれかへの所属が必須) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5141` |
| Desktop UI | プレースホルダー | ftp-users | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5148` |
| Desktop UI | テキスト | 既定ユーザー権限レベル | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5152` |
| Desktop UI | ツールチップ | LDAP 認証ユーザーへ割り当てる既定の権限レベルです。通常は「一般ユーザー」を選択します。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5152`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5153`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5160` |
| Desktop UI | ツールチップ | LDAP ユーザーのログイン直後に移動する仮想ディレクトリパスです。既定値は / です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5172`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5173`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5177` |
| Desktop UI | テキスト | 既定ホーム仮想パス | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5172` |
| Desktop UI | テキスト | 認証プロバイダ優先度 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5181` |
| Desktop UI | ツールチップ | 値が小さいほど先に評価されます。ローカル認証 (100) の後に評価する場合は既定値 200 を維持してください。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5181`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5182`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5186` |
| Desktop UI | テキスト | モジュール設定 (JSON 形式) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5193` |
| Desktop UI | ツールチップ | 専用フォームを持たないモジュールの設定を JSON オブジェクト形式で編集します。マスク値 "********" はそのまま送信すると既存値が維持されます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5193`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5194`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5208` |
| Desktop UI | テキスト | 機密値が "********" の項目はそのまま送信すると既存のシークレットが保持されます。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5198` |
| Desktop UI | 見出し | モジュール設定を表示(機密値はマスク済み) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5226` |
| Desktop UI | テキスト | 設定項目なし | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5241` |
| バックエンド | メッセージ | リクエスト JSON の形式が不正です。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:89`, `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:90` |
| バックエンド | メッセージ | リクエストボディが空です。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:106`, `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:107` |
| バックエンド | メッセージ | メンテナンス理由に使用できない制御文字が含まれています。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:189` |
| バックエンド | メッセージ | メンテナンス理由は 200 文字以内で入力してください。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:193` |
| バックエンド | メッセージ | メンテナンスモードを有効にしました。新規 FTP 接続の受付を停止しています。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:211` |
| バックエンド | メッセージ | メンテナンスモードを有効にしました(理由: {snap.Reason}) | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:212` |
| バックエンド | メッセージ | メンテナンスモードを解除しました。新規 FTP 接続の受付を再開しています。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:213` |
| バックエンド | ラベル | メンテナンスモードを解除しました | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:224` |
| バックエンド | ラベル | メンテナンスモードを開始しました | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:224` |
| バックエンド | メッセージ | 最大待機時間は 0〜600 秒の範囲で指定してください。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:248`, `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:411` |
| バックエンド | メッセージ | 停止理由に使用できない制御文字が含まれています。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:255` |
| バックエンド | メッセージ | 停止理由は 200 文字以内で入力してください。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:259` |
| バックエンド | メッセージ | すでにサーバーの再起動処理が進行中です。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:265`, `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:428` |
| バックエンド | メッセージ | すでにサーバーの停止処理が進行中です。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:266`, `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:429` |
| バックエンド | メッセージ | グレースフル停止を開始しました。進行中の転送完了後、サーバーを安全に終了します。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:282` |
| バックエンド | メッセージ | 管理 API からグレースフル停止が要求されました(最大待機時間: {timeoutSec} 秒) | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:284` |
| バックエンド | ラベル | グレースフル停止を開始しました | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:292` |
| バックエンド | メッセージ | グレースフル停止を開始しました(最大待機時間: {timeoutSec} 秒 / 操作者: {actorId}) | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:293` |
| バックエンド | メッセージ | ローカル DB 認証 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:358` |
| バックエンド | メッセージ | 再起動理由に使用できない制御文字が含まれています。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:418` |
| バックエンド | メッセージ | 再起動理由は 200 文字以内で入力してください。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:422` |
| バックエンド | メッセージ | サーバーの安全な再起動を開始しました。進行中の転送完了後、構成を再読み込みして再起動します。 | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:445` |
| バックエンド | メッセージ | 管理 API から安全なサーバー再起動が要求されました(最大待機時間: {maxWaitSec} 秒 / BootId: {lifecycle.BootId}) | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:447` |
| バックエンド | ラベル | 安全なサーバー再起動を開始しました | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:455` |
| バックエンド | メッセージ | 安全なサーバー再起動を開始しました(最大待機時間: {maxWaitSec} 秒 / 操作者: {actorId}) | `src/JinraiFTPD.Management.Api/Endpoints/ManagementResourceEndpoints.MaintenanceAndModules.cs:456` |
| バックエンド | メッセージ | 指定されたモジュール '{trimmedId}' は見つかりません。 | `src/JinraiFTPD.Management.Api/Services/ModuleConfigurationService.cs:91` |
| バックエンド | メッセージ | モジュール設定を保存しました。変更を反映するにはサーバーを再起動してください。 | `src/JinraiFTPD.Management.Api/Services/ModuleConfigurationService.cs:137` |
| バックエンド | メッセージ | モジュール設定を保存しました。 | `src/JinraiFTPD.Management.Api/Services/ModuleConfigurationService.cs:138` |
| バックエンド | メッセージ | 依存モジュール '{depId}' が登録されていないため '{targetId}' を有効化できません。 | `src/JinraiFTPD.Management.Api/Services/ModuleConfigurationService.cs:191` |
| バックエンド | メッセージ | 依存モジュール '{depStatus.Manifest.Id}' が無効です。先に '{depStatus.Manifest.Id}' を有効化してください。 | `src/JinraiFTPD.Management.Api/Services/ModuleConfigurationService.cs:198` |
| バックエンド | メッセージ | 有効なモジュール '{other.Manifest.Id}' が '{targetId}' に依存しているため無効化できません。先に '{other.Manifest.Id}' を無効化してください。 | `src/JinraiFTPD.Management.Api/Services/ModuleConfigurationService.cs:227` |
| バックエンド | メッセージ | settings は JSON オブジェクト形式で指定してください。 | `src/JinraiFTPD.Management.Api/Services/ModuleConfigurationService.cs:279` |
| バックエンド | メッセージ | settings の JSON サイズが上限({MaxSettingsJsonBytes} bytes)を超えています。 | `src/JinraiFTPD.Management.Api/Services/ModuleConfigurationService.cs:286` |
| バックエンド | メッセージ | settings の解析に失敗しました。 | `src/JinraiFTPD.Management.Api/Services/ModuleConfigurationService.cs:300` |
| バックエンド | メッセージ | settings のネスト深度が上限({MaxSettingsDepth})を超えています。 | `src/JinraiFTPD.Management.Api/Services/ModuleConfigurationService.cs:321` |
| バックエンド | メッセージ | settings の項目数が上限({MaxSettingsKeyCount})を超えています。 | `src/JinraiFTPD.Management.Api/Services/ModuleConfigurationService.cs:332` |
| バックエンド | メッセージ | 設定キー名 '{key}' の形式が不正です。 | `src/JinraiFTPD.Management.Api/Services/ModuleConfigurationService.cs:343` |
| バックエンド | メッセージ | LDAP BER シーケンスタグ(0x30)が期待されましたが 0x{header[0]:X2} を受信しました。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapBerCodec.cs:304` |
| バックエンド | メッセージ | 不定長 BER LDAP メッセージはサポートされていません。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapBerCodec.cs:321` |
| バックエンド | メッセージ | LDAP BER 長さフィールドが長すぎます: {numLenBytes} bytes | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapBerCodec.cs:326` |
| バックエンド | メッセージ | LDAP メッセージサイズ ({parsed} bytes) が上限 {maxMessageBytes} bytes を超えています。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapBerCodec.cs:340` |
| バックエンド | メッセージ | LDAP メッセージ全体サイズ ({totalLength} bytes) が上限 {maxMessageBytes} bytes を超えています。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapBerCodec.cs:350` |
| バックエンド | メッセージ | LDAP サーバーとの接続が予期せず切断されました。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapBerCodec.cs:454` |
| バックエンド | メッセージ | LDAP StartTLS 昇格に失敗しました。resultCode: {decoded.ResultCode}。平文フォールバックを拒否し切断します。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapClient.cs:152` |
| バックエンド | メッセージ | LDAP サービスアカウント Bind に失敗しました。resultCode: {bindRes.ResultCode} | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapClient.cs:202` |
| バックエンド | メッセージ | LDAP 接続は確立しましたが Base DN 検索に失敗しました。resultCode: {searchRes.ResultCode} | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapClient.cs:226` |
| バックエンド | メッセージ | LDAP サーバーへの接続を確認しました。モード: {mode} / {sw.ElapsedMilliseconds} ms | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapClient.cs:236` |
| バックエンド | メッセージ | LDAP サーバー接続確認がタイムアウトしました。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapClient.cs:248` |
| バックエンド | メッセージ | LDAP サーバーへ接続できませんでした: {ex.GetType().Name} | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapClient.cs:260` |
| バックエンド | メッセージ | BindResponse が期待されましたが予期しないタグ({decoded.OperationTag})を受信しました。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapClient.cs:325` |
| バックエンド | メッセージ | Search 応答で予期しないタグ({decoded.OperationTag})を受信しました。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapClient.cs:388` |
| バックエンド | メッセージ | UserDnTemplate には {username} プレースホルダーを含めてください。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapDnHelper.cs:71`, `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapModule.cs:226`, `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapOptions.cs:318` |
| バックエンド | メッセージ | ユーザー名に制御文字を含めることはできません。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapDnHelper.cs:78` |
| バックエンド | メッセージ | LDAP フィルターが空です。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapFilterEncoder.cs:275` |
| バックエンド | メッセージ | LDAP フィルター末尾に余分な文字があります。位置: {pos} | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapFilterEncoder.cs:283` |
| バックエンド | メッセージ | LDAP フィルターのネストが深すぎます。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapFilterEncoder.cs:296` |
| バックエンド | メッセージ | '(' が期待されます。位置: {pos} | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapFilterEncoder.cs:301` |
| バックエンド | メッセージ | LDAP フィルターが途中で終了しています。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapFilterEncoder.cs:307` |
| バックエンド | メッセージ | 論理演算子配下に子フィルターがありません。位置: {pos} | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapFilterEncoder.cs:353` |
| バックエンド | メッセージ | 属性名が空です。位置: {attrStart} | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapFilterEncoder.cs:373` |
| バックエンド | メッセージ | 無効な属性名 '{attr}' です。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapFilterEncoder.cs:378` |
| バックエンド | メッセージ | フィルター演算子が不足しています。位置: {pos} | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapFilterEncoder.cs:383` |
| バックエンド | メッセージ | 未対応のフィルター演算子 '{s[pos]}' が位置 {pos} にあります。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapFilterEncoder.cs:406` |
| バックエンド | メッセージ | フィルター値内に未エスケープの '(' があります。位置: {pos} | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapFilterEncoder.cs:423`, `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapFilterEncoder.cs:483` |
| バックエンド | メッセージ | 比較フィルターに未エスケープの '*' は使用できません。位置: {pos} | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapFilterEncoder.cs:488` |
| バックエンド | メッセージ | 不完全な 16 進エスケープがあります。位置: {pos} | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapFilterEncoder.cs:517` |
| バックエンド | メッセージ | 不正な 16 進エスケープ '{s.Substring(pos, 3)}' です。位置: {pos} | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapFilterEncoder.cs:524` |
| バックエンド | メッセージ | ')' が期待されます。位置: {pos} | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapFilterEncoder.cs:555` |
| バックエンド | メッセージ | LDAP / Active Directory 認証 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapModule.cs:76` |
| バックエンド | モジュール定義 | Active Directory / OpenLDAP 等の LDAP v3 ディレクトリと連携して FTP / FTPS ユーザー認証およびグループマッピングを行います。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapModule.cs:79` |
| バックエンド | メッセージ | LDAP を有効化するには Host の指定が必須です。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapModule.cs:164` |
| バックエンド | メッセージ | Port は {LdapOptions.MinPort}〜{LdapOptions.MaxPort} の整数で指定してください。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapModule.cs:173` |
| バックエンド | メッセージ | SecurityMode は Ldaps / StartTls / Plain のいずれかを指定してください。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapModule.cs:179`, `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapOptions.cs:284` |
| バックエンド | メッセージ | TimeoutSeconds は {LdapOptions.MinTimeoutSeconds}〜{LdapOptions.MaxTimeoutSeconds} の整数で指定してください。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapModule.cs:188` |
| バックエンド | メッセージ | UserSearchScope は Subtree / OneLevel / Base のいずれかを指定してください。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapModule.cs:194`, `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapOptions.cs:323` |
| バックエンド | メッセージ | Search+Bind モードで有効化するには BaseDn の指定が必須です。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapModule.cs:203` |
| バックエンド | メッセージ | UserSearchFilter には {username} プレースホルダーを含めてください。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapModule.cs:210`, `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapOptions.cs:302` |
| バックエンド | メッセージ | UserSearchFilter の構文が不正です: {ex.Message} | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapModule.cs:220`, `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapOptions.cs:312` |
| バックエンド | メッセージ | GroupSearchFilter の構文が不正です: {ex.Message} | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapModule.cs:241`, `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapOptions.cs:337` |
| バックエンド | メッセージ | DefaultUserLevel は Root / Super / Normal / Guest のいずれかを指定してください。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapModule.cs:248`, `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapOptions.cs:343` |
| バックエンド | メッセージ | DefaultHomeVirtualPath は '/' から始まる仮想パスを指定してください。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapModule.cs:254`, `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapOptions.cs:348` |
| バックエンド | メッセージ | Priority には整数を指定してください。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapModule.cs:261` |
| バックエンド | メッセージ | SecurityMode '{SecurityMode}' は無効です。Ldaps / StartTls / Plain のいずれかを指定してください。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapOptions.cs:161` |
| バックエンド | メッセージ | UserSearchScope '{UserSearchScope}' は無効です。Subtree / OneLevel / Base のいずれかを指定してください。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapOptions.cs:207` |
| バックエンド | メッセージ | Host は必須です。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapOptions.cs:274` |
| バックエンド | メッセージ | Port は {MinPort}〜{MaxPort} の整数で指定してください。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapOptions.cs:279` |
| バックエンド | メッセージ | TimeoutSeconds は {MinTimeoutSeconds}〜{MaxTimeoutSeconds} の整数で指定してください。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapOptions.cs:289`, `src/Modules/JinraiFTPD.Module.Storage.S3/S3ModuleOptions.cs:131` |
| バックエンド | メッセージ | Search+Bind モードでは BaseDn が必須です。 | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapOptions.cs:296` |
| バックエンド | メッセージ | LDAP モジュール設定が不正です: {string.Join(" / ", errors)} | `src/Modules/JinraiFTPD.Module.Auth.Ldap/LdapOptions.cs:353` |
| バックエンド | ラベル | FTP ログイン失敗 | `src/Modules/JinraiFTPD.Module.Notifications/NotificationFtpEventHook.cs:112` |
| バックエンド | ラベル | FTP ログイン成功 | `src/Modules/JinraiFTPD.Module.Notifications/NotificationFtpEventHook.cs:112` |
| バックエンド | メッセージ | ユーザー '{ctx.Username}' が {ctx.RemoteIp} からログインしました。 | `src/Modules/JinraiFTPD.Module.Notifications/NotificationFtpEventHook.cs:114` |
| バックエンド | メッセージ | ユーザー '{ctx.Username}' の {ctx.RemoteIp} からのログインが失敗しました。 | `src/Modules/JinraiFTPD.Module.Notifications/NotificationFtpEventHook.cs:115` |
| バックエンド | ラベル | FTP ファイルアップロード失敗 | `src/Modules/JinraiFTPD.Module.Notifications/NotificationFtpEventHook.cs:158` |
| バックエンド | ラベル | FTP ファイルアップロード完了 | `src/Modules/JinraiFTPD.Module.Notifications/NotificationFtpEventHook.cs:158` |
| バックエンド | メッセージ | ユーザー '{ctx.Username}' が '{ctx.VirtualPath}' ({ctx.FileSizeBytes.ToString(CultureInfo.InvariantCulture)} bytes) をアップロードしました。 | `src/Modules/JinraiFTPD.Module.Notifications/NotificationFtpEventHook.cs:160` |
| バックエンド | メッセージ | ユーザー '{ctx.Username}' による '{ctx.VirtualPath}' のアップロードが失敗しました。 | `src/Modules/JinraiFTPD.Module.Notifications/NotificationFtpEventHook.cs:161` |
| バックエンド | メッセージ | ファイル | `src/Modules/JinraiFTPD.Module.Notifications/NotificationFtpEventHook.cs:203` |
| バックエンド | メッセージ | ディレクトリ | `src/Modules/JinraiFTPD.Module.Notifications/NotificationFtpEventHook.cs:203` |
| バックエンド | ラベル | FTP {targetKind}削除失敗 | `src/Modules/JinraiFTPD.Module.Notifications/NotificationFtpEventHook.cs:204` |
| バックエンド | ラベル | FTP {targetKind}削除完了 | `src/Modules/JinraiFTPD.Module.Notifications/NotificationFtpEventHook.cs:204` |
| バックエンド | メッセージ | ユーザー '{ctx.Username}' が '{ctx.VirtualPath}' を削除しました。 | `src/Modules/JinraiFTPD.Module.Notifications/NotificationFtpEventHook.cs:206` |
| バックエンド | メッセージ | ユーザー '{ctx.Username}' による '{ctx.VirtualPath}' の削除が失敗しました。 | `src/Modules/JinraiFTPD.Module.Notifications/NotificationFtpEventHook.cs:207` |
| バックエンド | メッセージ | カスタム Webhook 通知 | `src/Modules/JinraiFTPD.Module.Notifications/NotificationsModule.cs:51` |
| バックエンド | モジュール定義 | FTP イベント(ログイン・アップロード・削除・マルウェア検知)発生時に、外部 HTTP(S) エンドポイントへカスタム JSON Webhook(HMAC-SHA256 署名対応)を送信します。 | `src/Modules/JinraiFTPD.Module.Notifications/NotificationsModule.cs:54` |
| バックエンド | メッセージ | TimeoutSeconds は {WebhookNotificationOptions.MinTimeoutSeconds}〜{WebhookNotificationOptions.MaxTimeoutSeconds} の整数で指定してください。 | `src/Modules/JinraiFTPD.Module.Notifications/NotificationsModule.cs:145` |
| バックエンド | メッセージ | AllowInsecureHttp は真偽値(true/false)で指定してください。 | `src/Modules/JinraiFTPD.Module.Notifications/NotificationsModule.cs:151` |
| バックエンド | メッセージ | 設定値の型が不正です: {ex.Message} | `src/Modules/JinraiFTPD.Module.Notifications/NotificationsModule.cs:166`, `src/Modules/JinraiFTPD.Module.Security.ClamAv/ClamAvModule.cs:290`, `src/Modules/JinraiFTPD.Module.Storage.S3/S3StorageModule.cs:172` |
| バックエンド | メッセージ | WebhookUrl の指定が不正です: {uriError} | `src/Modules/JinraiFTPD.Module.Notifications/NotificationsModule.cs:172` |
| バックエンド | モジュール定義 | カスタム Webhook 通知 | `src/Modules/JinraiFTPD.Module.Notifications/WebhookNotificationChannel.cs:71` |
| バックエンド | ラベル | マルウェアを検知しました(ClamAV) | `src/Modules/JinraiFTPD.Module.Security.ClamAv/ClamAvFtpEventHook.cs:156` |
| バックエンド | メッセージ | ユーザー '{ctx.Username}' ({ctx.RemoteIp}) がアップロードした '{ctx.VirtualPath}' からマルウェア ({safeThreatName}) を検知し、配置を拒否しました。 | `src/Modules/JinraiFTPD.Module.Security.ClamAv/ClamAvFtpEventHook.cs:157` |
| バックエンド | メッセージ | ClamAV ウイルススキャン | `src/Modules/JinraiFTPD.Module.Security.ClamAv/ClamAvModule.cs:74` |
| バックエンド | モジュール定義 | アップロード確定前に ClamAV (clamd) へストリーム送信してウイルススキャンを行い、マルウェア検知時に配置を拒否します。 | `src/Modules/JinraiFTPD.Module.Security.ClamAv/ClamAvModule.cs:77` |
| バックエンド | メッセージ | Port は {ClamAvOptions.MinPort}〜{ClamAvOptions.MaxPort} の整数で指定してください。 | `src/Modules/JinraiFTPD.Module.Security.ClamAv/ClamAvModule.cs:245` |
| バックエンド | メッセージ | TimeoutSeconds は {ClamAvOptions.MinTimeoutSeconds}〜{ClamAvOptions.MaxTimeoutSeconds} の整数で指定してください。 | `src/Modules/JinraiFTPD.Module.Security.ClamAv/ClamAvModule.cs:255` |
| バックエンド | メッセージ | MaxScanSizeBytes は 1 以上の整数で指定してください。 | `src/Modules/JinraiFTPD.Module.Security.ClamAv/ClamAvModule.cs:263` |
| バックエンド | メッセージ | ChunkSizeBytes は {ClamAvOptions.MinChunkSizeBytes}〜{ClamAvOptions.MaxChunkSizeBytes} の整数で指定してください。 | `src/Modules/JinraiFTPD.Module.Security.ClamAv/ClamAvModule.cs:272` |
| バックエンド | メッセージ | ClamAV 設定が不正です。 | `src/Modules/JinraiFTPD.Module.Security.ClamAv/ClamAvModule.cs:295` |
| バックエンド | メッセージ | {keyName} には FailClose または FailOpen を指定してください。 | `src/Modules/JinraiFTPD.Module.Security.ClamAv/ClamAvModule.cs:313` |
| バックエンド | メッセージ | DefaultRegion は空白や制御文字を含まない有効なリージョン名を指定してください。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3ModuleOptions.cs:119`, `src/Modules/JinraiFTPD.Module.Storage.S3/S3StorageModule.cs:150` |
| バックエンド | メッセージ | DefaultAccessKeyId と DefaultSecretAccessKey は両方指定するか、両方空にしてください。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3ModuleOptions.cs:126`, `src/Modules/JinraiFTPD.Module.Storage.S3/S3StorageModule.cs:157` |
| バックエンド | メッセージ | MultipartThresholdBytes は 1 以上の整数で指定してください。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3ModuleOptions.cs:136`, `src/Modules/JinraiFTPD.Module.Storage.S3/S3StorageModule.cs:113` |
| バックエンド | メッセージ | MultipartPartSizeBytes は S3 仕様の最小パート長である {minPart} バイト(5 MiB)以上を指定してください。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3ModuleOptions.cs:142` |
| バックエンド | メッセージ | MaxRenameObjects は 1〜{MaxAllowedRenameObjects} の整数で指定してください。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3ModuleOptions.cs:147` |
| バックエンド | メッセージ | S3 エンドポイント URL を指定してください。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3ModuleOptions.cs:171` |
| バックエンド | メッセージ | エンドポイント URL に制御文字を含めることはできません。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3ModuleOptions.cs:178` |
| バックエンド | メッセージ | エンドポイント URL は有効な絶対 URI(例:https://s3.ap-northeast-1.amazonaws.com)で指定してください。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3ModuleOptions.cs:184` |
| バックエンド | メッセージ | エンドポイント URL のスキームは http または https のみ許可されています。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3ModuleOptions.cs:191` |
| バックエンド | メッセージ | エンドポイント URL にユーザー名やパスワード(userinfo)を含めることはできません。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3ModuleOptions.cs:197` |
| バックエンド | メッセージ | S3 マウント構成 JSON が空です。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3MountConfig.cs:87` |
| バックエンド | メッセージ | S3 マウント構成は JSON オブジェクト形式で指定してください。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3MountConfig.cs:97` |
| バックエンド | メッセージ | S3 マウント構成 JSON の構文が不正です: {ex.Message} | `src/Modules/JinraiFTPD.Module.Storage.S3/S3MountConfig.cs:105` |
| バックエンド | メッセージ | S3 マウント構成 JSON を解析できませんでした。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3MountConfig.cs:111` |
| バックエンド | メッセージ | Bucket には 3〜63 文字の小文字英数字・ハイフン・ドットからなる有効なバケット名を指定してください。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3MountConfig.cs:120` |
| バックエンド | メッセージ | Prefix の形式が不正です。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3MountConfig.cs:125` |
| バックエンド | メッセージ | S3 エンドポイント URL が不正です。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3MountConfig.cs:134` |
| バックエンド | メッセージ | Region は空白や制御文字を含まない有効なリージョン名を指定してください。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3MountConfig.cs:142` |
| バックエンド | メッセージ | AccessKeyId と SecretAccessKey は両方指定するか、両方省略してください。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3MountConfig.cs:149` |
| バックエンド | メッセージ | 認証キーに制御文字を含めることはできません。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3MountConfig.cs:153` |
| バックエンド | メッセージ | [マスク済み不正構成] | `src/Modules/JinraiFTPD.Module.Storage.S3/S3MountConfig.cs:210` |
| バックエンド | メッセージ | Prefix に制御文字や NUL 文字を含めることはできません。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3MountConfig.cs:360` |
| バックエンド | メッセージ | Prefix にパストラバーサル (. または ..) を指定することはできません。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3MountConfig.cs:375` |
| バックエンド | メッセージ | S3 互換ストレージ | `src/Modules/JinraiFTPD.Module.Storage.S3/S3StorageModule.cs:51` |
| バックエンド | モジュール定義 | AWS S3 / MinIO / Cloudflare R2 等の S3 互換オブジェクトストレージを VFS マウントバックエンドとして利用可能にします。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3StorageModule.cs:54` |
| バックエンド | メッセージ | TimeoutSeconds は {S3ModuleOptions.MinTimeoutSeconds}〜{S3ModuleOptions.MaxTimeoutSeconds} の整数で指定してください。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3StorageModule.cs:105` |
| バックエンド | メッセージ | MultipartPartSizeBytes は S3 仕様の最小パート長である {S3ModuleOptions.MinMultipartPartSizeBytes} バイト(5 MiB)以上を指定してください。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3StorageModule.cs:121` |
| バックエンド | メッセージ | MaxRenameObjects は 1〜{S3ModuleOptions.MaxAllowedRenameObjects} の整数で指定してください。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3StorageModule.cs:130` |
| バックエンド | メッセージ | DefaultForcePathStyle には true または false を指定してください。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3StorageModule.cs:137` |
| バックエンド | メッセージ | ディレクトリ内のオブジェクト数が上限({maxRename} 件)を超えているためリネームできません。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3StorageProvider.cs:378` |
| バックエンド | メッセージ | 接続テストに成功しました。S3 バケット: {_config.Bucket} | `src/Modules/JinraiFTPD.Module.Storage.S3/S3StorageProvider.cs:541` |
| バックエンド | メッセージ | 接続テストに失敗しました(S3 バケット: {_config.Bucket}): {summary} | `src/Modules/JinraiFTPD.Module.Storage.S3/S3StorageProvider.cs:546` |
| バックエンド | メッセージ | 接続テストに失敗しました(S3 バケット: {_config.Bucket}): {ex.Message} | `src/Modules/JinraiFTPD.Module.Storage.S3/S3StorageProvider.cs:554` |
| バックエンド | モジュール定義 | S3 互換ストレージ (AWS S3 / MinIO / R2) | `src/Modules/JinraiFTPD.Module.Storage.S3/S3StorageProviderFactory.cs:69` |
| バックエンド | モジュール定義 | AWS S3 / MinIO / Cloudflare R2 等の S3 互換オブジェクトストレージを VFS マウントバックエンドとして接続します。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3StorageProviderFactory.cs:72` |
| バックエンド | メッセージ | S3 マウント構成が不正です。 | `src/Modules/JinraiFTPD.Module.Storage.S3/S3StorageProviderFactory.cs:97` |

### ヘルプ＆バージョン情報 (304)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| Web UI | 見出し | ヘルプ & バージョン情報 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2806` |
| Web UI | ボタン | 最新情報に更新 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2808` |
| Web UI | ボタン | 環境情報をコピー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2809` |
| Web UI | テキスト | JinraiFTPD | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2814` |
| Web UI | テキスト | 製品名: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2814` |
| Web UI | テキスト | Host バージョン: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2815` |
| Web UI | テキスト | Rust Engine バージョン: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2816` |
| Web UI | テキスト | .NET ランタイム: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2817` |
| Web UI | テキスト | OS / アーキテクチャ: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2818` |
| Web UI | テキスト | サーバー起動日時: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2819` |
| Web UI | テキスト | データディレクトリ: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2820` |
| Web UI | 見出し | アップデート確認 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2826` |
| Web UI | ボタン | 今すぐ確認 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2827`, `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:548` |
| Web UI | 属性 | 通知を閉じる | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2831`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2835` |
| Web UI | テキスト | 現在バージョン: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2838` |
| Web UI | テキスト | 最新バージョン: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2839` |
| Web UI | テキスト | 未確認 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2840`, `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:428` |
| Web UI | テキスト | ステータス: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2840` |
| Web UI | テキスト | 最終確認日時: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2841` |
| Web UI | テキスト | 公開日時: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2842` |
| Web UI | ボタン | 通知抑制を解除 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2846` |
| Web UI | テキスト | GitHub Releases を開く | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2851` |
| Web UI | 属性 | スヌーズ期間 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2855` |
| Web UI | ラベル | 1日後 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2856` |
| Web UI | ラベル | 3日後 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2857` |
| Web UI | ラベル | 7日後 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2858` |
| Web UI | ラベル | 14日後 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2859` |
| Web UI | ラベル | 30日後 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2860` |
| Web UI | ボタン | 後で通知 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2862` |
| Web UI | ボタン | このバージョンをスキップ | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2863` |
| Web UI | テキスト | 起動時・定期アップデート確認を有効にする | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2869` |
| Web UI | テキスト | 確認間隔: | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2872` |
| Web UI | ラベル | 1 時間ごと | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2874` |
| Web UI | ラベル | 6 時間ごと | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2875` |
| Web UI | ラベル | 12 時間ごと | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2876` |
| Web UI | ラベル | 24 時間ごと | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2877` |
| Web UI | ラベル | 72 時間ごと | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2878` |
| Web UI | ラベル | 168 時間ごと (7 日) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2879` |
| Web UI | テキスト | 設定変更は最高管理者のみ可能です。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2882` |
| Web UI | 見出し | 各メニューの使い方 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2887` |
| Web UI | テキスト | ダッシュボード(ライブ監視・システムログ・切断制御) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2889` |
| Web UI | テキスト | FTP ユーザー・グループ・Union VFS マウント & ACL | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2895` |
| Web UI | テキスト | ストレージ管理(クォータ・一時ファイル手動 GC) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2901` |
| Web UI | テキスト | サーバー設定(待受設定・ACL・ロック・多重ログイン・表示タイムゾーン) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2907` |
| Web UI | テキスト | 管理者 & 資格情報(TOTP・パスキー・アクティブセッション) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2913` |
| Web UI | テキスト | 監査ログ & 検証 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2919` |
| Web UI | テキスト | メンテナンスモード & サーバー再起動 / 停止 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2925` |
| Web UI | テキスト | モジュール管理 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2931` |
| Web UI | テキスト | スマートフォン・タブレットからのモバイル操作 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2937` |
| Web UI | 見出し | CLI 保守・緊急復旧コマンド早見表 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2946` |
| Web UI | ラベル | コマンド | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2956`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2963`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2968`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2973` 他 3 件 |
| Web UI | ラベル | 用途・説明 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2957`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2964`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2969`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2974` 他 3 件 |
| Web UI | ラベル | 操作 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2958`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2965`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2970`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2975` 他 3 件 |
| Web UI | テキスト | JinraiFTPD.Host.exe help | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2963` |
| Web UI | テキスト | 全サブコマンドとグローバルオプションのヘルプを表示します。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2964` |
| Web UI | ボタン | コピー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2965`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2970` |
| Web UI | テキスト | JinraiFTPD.Host.exe version | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2968` |
| Web UI | テキスト | Host / .NET / 同梱 Rust Engine のバージョン情報を表示します。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2969` |
| Web UI | テキスト | JinraiFTPD.Host.exe admin unlock --user <管理者ID> | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2973` |
| Web UI | テキスト | ロックされた管理者アカウントのロック状態と失敗回数を解除します。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2974` |
| Web UI | テキスト | コピー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2975`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2980`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2985`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2990` |
| Web UI | ボタン | ')">コピー | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2975`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2980`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2985`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:2990` |
| Web UI | テキスト | JinraiFTPD.Host.exe admin reset-password --user <管理者ID> | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2978` |
| Web UI | テキスト | 対話マスク入力で管理者パスワードを再設定し、ロックを解除します。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2979` |
| Web UI | テキスト | JinraiFTPD.Host.exe admin reset-mfa --user <管理者ID> | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2983` |
| Web UI | テキスト | パスキー削除・TOTP シークレット再発行・ロック解除を実行し復旧用 QR 用 URI を表示します。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2984` |
| Web UI | テキスト | JinraiFTPD.Host.exe --data-dir <パス> | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2988` |
| Web UI | テキスト | 指定したデータディレクトリ(DB・証明書・トークン格納先)でサーバーを起動します。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2989` |
| Web UI | 見出し | 接続・セキュリティの注意点 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:2998` |
| Web UI | テキスト | パスキー(WebAuthn / FIDO2)のアクセス先制約: ブラウザ仕様上、IP アドレス直接指定(例: https://127.0.0.1:8443/ や LAN IP)ではパスキーを利用できません。必ず https://localhost:8443/ または有効なドメイン名(HTTPS)でアクセスしてください。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3000` |
| Web UI | テキスト | FTPS パッシブモード(PASV)ポートの開放: ファイアウォール/ルーターでは制御ポート(Explicit 21 / Implicit 990 等)だけでなく、設定された PASV ポート範囲(既定 50000〜50100)の開放が必要です。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3001` |
| Web UI | テキスト | 自己署名証明書と初期ローカルホスト限定バインド: 初回構築時の管理画面はセキュリティ保護のため 127.0.0.1 / ::1 のみ待ち受けます。リモート管理を行う場合は自己署名証明書または正式な証明書をクライアントへ信頼登録した上で、「サーバー設定」で待受アドレスおよび IP/CIDR アクセス許可リストを構成してください。 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3002` |
| Web UI | 見出し | OSS ライセンス & 謝辞 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3007` |
| Web UI | ラベル | ライブラリ / プロジェクト | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3012`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:3018`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:3019`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:3020` 他 4 件 |
| Web UI | ラベル | ライセンス | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3013`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:3018`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:3019`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:3020` 他 4 件 |
| Web UI | ラベル | 主な用途 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3014`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:3018`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:3019`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:3020` 他 4 件 |
| Web UI | テキスト | 管理 API / Web UI ホスティング・基盤ランタイム | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3018` |
| Web UI | テキスト | MIT | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3018`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:3019`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:3020`, `src/JinraiFTPD.Management.Api/wwwroot/index.html:3022` |
| Web UI | テキスト | ASP.NET Core / .NET 10 Runtime | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3018` |
| Web UI | テキスト | クロスプラットフォーム デスクトップ管理コンソール UI | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3019` |
| Web UI | テキスト | Avalonia UI | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3019` |
| Web UI | テキスト | デスクトップ UI の MVVM バインディング・コマンド基盤 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3020` |
| Web UI | テキスト | CommunityToolkit.Mvvm | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3020` |
| Web UI | テキスト | SQLite WAL / PostgreSQL データ永続化層 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3021` |
| Web UI | テキスト | MIT / PostgreSQL | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3021` |
| Web UI | テキスト | Entity Framework Core / Microsoft.Data.Sqlite / Npgsql | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3021` |
| Web UI | テキスト | WebAuthn / FIDO2 パスキーチャレンジ検証 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3022` |
| Web UI | テキスト | Fido2 / Fido2.AspNet (Fido2NetLib) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3022` |
| Web UI | テキスト | 設定検証・TOTP QR コード生成・X.509/TLS 暗号処理 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3023` |
| Web UI | テキスト | Apache-2.0 / MIT | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3023` |
| Web UI | テキスト | FluentValidation / QRCoder / BouncyCastle.Cryptography | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3023` |
| Web UI | テキスト | 高速非同期 FTP/FTPS データプレーンエンジン & IPC | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3024` |
| Web UI | テキスト | MIT / Apache-2.0 | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3024` |
| Web UI | テキスト | Rust / Tokio / Rustls / Tonic (Protobuf / gRPC) | `src/JinraiFTPD.Management.Api/wwwroot/index.html:3024` |
| Web UI | テキスト | 新しいバージョン (v${status.latestVersion}) が利用可能です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:290`, `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:362` |
| Web UI | テキスト | 新しいバージョンが利用可能です。 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:291`, `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:363` |
| Web UI | テキスト | アップデート確認は無効に設定されています。 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:358` |
| Web UI | テキスト | 更新がありません。(キャッシュ済みの最新確認結果です) | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:371` |
| Web UI | テキスト | 更新がありません。 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:372` |
| Web UI | テキスト | datetime-sec | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:402`, `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:403` |
| Web UI | テキスト | スキップ中 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:409` |
| Web UI | テキスト | スヌーズ中 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:412` |
| Web UI | テキスト | 新バージョンあり | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:415` |
| Web UI | テキスト | 最新です | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:419` |
| Web UI | テキスト | 無効 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:422` |
| Web UI | テキスト | 確認エラー | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:425` |
| Web UI | テキスト | v${verLabel} をスキップ中です(さらに新しいバージョンが出ると再通知されます) | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:439` |
| Web UI | テキスト | ${untilLabel} までスヌーズ中です(さらに新しいバージョンが出ると自動解除されます) | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:442` |
| Web UI | テキスト | 新しいバージョンが利用可能です。${titleSuffix} | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:458` |
| Web UI | メッセージ | アップデート情報の取得に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:503`, `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:511` |
| Web UI | ボタン | 確認中... | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:529` |
| Web UI | メッセージ | アップデート確認に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:534` |
| Web UI | メッセージ | アップデート確認中に通信エラーが発生しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:543` |
| Web UI | メッセージ | アップデート確認設定の保存に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:575` |
| Web UI | テキスト | 定期アップデート確認を有効にしました。間隔: ${r.data.checkIntervalHours} 時間ごとです。 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:581` |
| Web UI | テキスト | 起動時・定期アップデート確認を無効にしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:582` |
| Web UI | メッセージ | アップデート確認設定の保存中に通信エラーが発生しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:584` |
| Web UI | メッセージ | 通知抑制設定の更新に失敗しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:613` |
| Web UI | テキスト | v${r.data.skippedVersion \|\| r.data.latestVersion \|\| '-'} の更新通知をスキップしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:619` |
| Web UI | テキスト | ${Number(options.snoozeDays \|\| 3)} 日間、更新通知をスヌーズしました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:621` |
| Web UI | テキスト | 更新通知の抑制設定を解除しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:623` |
| Web UI | メッセージ | 通知抑制設定の更新中に通信エラーが発生しました。 | `src/JinraiFTPD.Management.Api/wwwroot/js/update-notifications.js:626` |
| Desktop UI | メッセージ | ダッシュボード(ライブ監視・システムログ・切断制御) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:49` |
| Desktop UI | メッセージ | 上部ペインで INFO 以上のシステムログをリアルタイム確認でき、DEBUG/TRACE はファイルログへ自動分離されます。左下ツリーから接続中クライアントを選択すると詳細インスペクターが表示され、強制切断(Kick)も実行できます。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:50` |
| Desktop UI | メッセージ | FTP ユーザー・グループ・Union VFS マウント & ACL | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:52` |
| Desktop UI | メッセージ | マウント設定では物理パスを ; 区切りで複数指定することで Union VFS として統合表示できます。ユーザー/グループ単位の詳細権限(Read/List/Write/Delete/Rename/Mkdir)、3日間一時アカウント、ロック解除もここから操作します。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:53` |
| Desktop UI | メッセージ | ストレージ管理(クォータ・一時ファイル手動 GC) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:55` |
| Desktop UI | メッセージ | 対象ユーザー/グループをドロップダウンから選び、MB / GB / TB 単位またはプリセット(100 MB〜100 GB)で上限容量を設定します。下段の「手動 GC を実行」で、転送中断等により残留した一時ファイルを解放できます。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:56` |
| Desktop UI | メッセージ | サーバー設定(待受設定・ACL・ロック・多重ログイン・表示タイムゾーン) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:58` |
| Desktop UI | メッセージ | 管理画面待受 IP・ポートを変更した場合はサーバー再起動が必要です。バインド失敗時は自動的に 127.0.0.1:8443 へフォールバックします。IP/CIDR/ホスト名 ACL、アカウントロック閾値、多重ログイン制御(Allow / 後勝ち / 先勝ち)、表示タイムゾーンは保存後即時に反映されます。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:59` |
| Desktop UI | メッセージ | 管理者 & 資格情報(TOTP・パスキー・アクティブセッション) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:61` |
| Desktop UI | メッセージ | TOTP(認証アプリ+バックアップコード)に加えて、Windows Hello や YubiKey 等のパスキー(FIDO2 / WebAuthn)を複数登録して MFA に併用・フォールバックできます。アクティブセッション一覧から別端末セッションの強制ログアウトも可能です。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:62` |
| Desktop UI | メッセージ | 監査ログ & 検証 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:64` |
| Desktop UI | メッセージ | 初期状態では適用中タイムゾーンの「当日」が表示されます。開始日〜終了日・カテゴリ・結果・キーワード・ページ送り(既定 50 件)で履歴を絞り込め、「ハッシュチェーン整合性検証を実行」により SHA-256 連鎖の改ざん有無を検証できます。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:65` |
| Desktop UI | メッセージ | モジュール管理 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:67` |
| Desktop UI | メッセージ | ホストへ組み込まれた公式拡張モジュールの一覧・バージョン・カテゴリ・稼働状態(有効 / 無効 / 異常)・依存関係・エラー詳細を確認できます。機密値は自動マスクされた状態で設定 JSON をプレビューできます。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:68` |
| Desktop UI | メッセージ | 全サブコマンドとグローバルオプションの一覧・ヘルプを表示します。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:73` |
| Desktop UI | メッセージ | JinraiFTPD Host / .NET ランタイム / 同梱 Rust エンジンのバージョンを表示します。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:74` |
| Desktop UI | メッセージ | 連続失敗等でロックされた管理者アカウントのロック状態と失敗回数を解除します。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:75` |
| Desktop UI | メッセージ | JinraiFTPD.Host.exe admin unlock --user <管理者ID> | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:75` |
| Desktop UI | メッセージ | JinraiFTPD.Host.exe admin reset-password --user <管理者ID> | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:76` |
| Desktop UI | メッセージ | 対話マスク入力で管理者パスワードを再設定し、ロックを解除します。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:76` |
| Desktop UI | メッセージ | パスキー削除・TOTP 再発行・ロック解除を実行し、再設定用 URI を表示します。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:77` |
| Desktop UI | メッセージ | JinraiFTPD.Host.exe admin reset-mfa --user <管理者ID> | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:77` |
| Desktop UI | メッセージ | JinraiFTPD.Host.exe --data-dir <パス> | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:78` |
| Desktop UI | メッセージ | 指定したデータディレクトリ(DB・証明書・トークン格納先)でサーバーを起動します。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:78` |
| Desktop UI | メッセージ | 管理 API / Web UI ホスティング・基盤ランタイム | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:83` |
| Desktop UI | メッセージ | クロスプラットフォーム デスクトップ管理コンソール UI | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:84` |
| Desktop UI | メッセージ | デスクトップ UI の MVVM バインディング・コマンド基盤 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:85` |
| Desktop UI | メッセージ | SQLite WAL / PostgreSQL データ永続化層 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:86` |
| Desktop UI | メッセージ | WebAuthn / FIDO2 パスキーチャレンジ検証 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:87` |
| Desktop UI | メッセージ | 入力検証・TOTP QR 生成・X.509/TLS 暗号処理 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:88` |
| Desktop UI | メッセージ | 高速非同期 FTP/FTPS データプレーンエンジン & IPC | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:89` |
| Desktop UI | メッセージ | 1日後 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:134`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:142` |
| Desktop UI | メッセージ | 3日後 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:135`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:143` |
| Desktop UI | メッセージ | 7日後 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:136`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:144` |
| Desktop UI | メッセージ | 14日後 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:145` |
| Desktop UI | メッセージ | 30日後 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:146` |
| Desktop UI | メッセージ | 未確認 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:189`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:678` |
| Desktop UI | メッセージ | システム情報の取得に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:247` |
| Desktop UI | メッセージ | システム・バージョン情報を更新しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:261` |
| Desktop UI | メッセージ | アップデート確認に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:302` |
| Desktop UI | メッセージ | アップデート確認は無効に設定されています。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:345` |
| Desktop UI | メッセージ | 新しいバージョン (v{status.LatestVersion}) が利用可能です。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:351`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:608` |
| Desktop UI | メッセージ | 新しいバージョンが利用可能です。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:352`, `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:609` |
| Desktop UI | メッセージ | 更新がありません。(キャッシュ済みの最新確認結果です) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:359` |
| Desktop UI | メッセージ | 更新がありません。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:360` |
| Desktop UI | メッセージ | アップデート確認設定の保存に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:380` |
| Desktop UI | メッセージ | 定期アップデート確認を有効にしました。間隔: {status.CheckIntervalHours} 時間ごとです。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:387` |
| Desktop UI | メッセージ | 起動時・定期アップデート確認を無効にしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:388` |
| Desktop UI | メッセージ | ブラウザの起動に失敗しました: {ex.Message} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:431` |
| Desktop UI | メッセージ | ヘルプ & バージョン情報 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:447` |
| Desktop UI | メッセージ | 通知抑制設定の更新に失敗しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:506` |
| Desktop UI | メッセージ | v{status.SkippedVersion ?? status.LatestVersion ?? "-"} の更新通知をスキップしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:514` |
| Desktop UI | メッセージ | {snoozeDays ?? UpdateCheckSettings.DefaultSnoozeDays} 日間、更新通知をスヌーズしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:515` |
| Desktop UI | メッセージ | 更新通知の抑制設定を解除しました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:516` |
| Desktop UI | メッセージ | v{skipVer} をスキップ中です(さらに新しいバージョンが出ると再通知されます) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:614` |
| Desktop UI | メッセージ | {untilStr} までスヌーズ中です(さらに新しいバージョンが出ると自動解除されます) | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:621` |
| Desktop UI | メッセージ | スキップ中 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:649` |
| Desktop UI | メッセージ | スヌーズ中 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:650` |
| Desktop UI | メッセージ | 新バージョンあり | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:650` |
| Desktop UI | メッセージ | 最新です | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:657` |
| Desktop UI | メッセージ | 無効 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:664` |
| Desktop UI | メッセージ | 確認エラー | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:671` |
| Desktop UI | メッセージ | 環境情報をクリップボードへコピーしました。 | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:735` |
| Desktop UI | メッセージ | コピーしました: {command} | `src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.Help.cs:752` |
| Desktop UI | 見出し | ヘルプ & バージョン情報 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5258` |
| Desktop UI | ボタン | 最新情報に更新 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5259` |
| Desktop UI | ボタン | 環境情報をコピー | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5260` |
| Desktop UI | テキスト | 製品名: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5269` |
| Desktop UI | テキスト | Desktop アプリバージョン: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5271` |
| Desktop UI | テキスト | Host バージョン: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5274` |
| Desktop UI | テキスト | Rust Engine バージョン: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5276` |
| Desktop UI | テキスト | .NET ランタイム: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5279` |
| Desktop UI | テキスト | OS / アーキテクチャ: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5281` |
| Desktop UI | テキスト | サーバー起動日時: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5284` |
| Desktop UI | テキスト | データディレクトリ: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5286` |
| Desktop UI | 見出し | アップデート確認 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5297` |
| Desktop UI | ボタン | 今すぐ確認 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5298` |
| Desktop UI | ツールチップ | 通知を閉じる | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5304`, `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5310` |
| Desktop UI | テキスト | 現在バージョン: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5316` |
| Desktop UI | テキスト | 最新バージョン: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5318` |
| Desktop UI | テキスト | ステータス: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5321` |
| Desktop UI | テキスト | 最終確認日時: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5331` |
| Desktop UI | テキスト | 公開日時: | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5334` |
| Desktop UI | ボタン | 通知抑制を解除 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5342` |
| Desktop UI | テキスト | 新しいバージョンが利用可能です ({0}) | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5349` |
| Desktop UI | ボタン | リリースページを開く | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5350` |
| Desktop UI | ボタン | 後で通知 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5379` |
| Desktop UI | ボタン | このバージョンをスキップ | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5380` |
| Desktop UI | ラベル | 起動時・定期アップデート確認を有効にする | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5386` |
| Desktop UI | テキスト | 確認間隔(時間): | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5389` |
| Desktop UI | ボタン | 設定を保存 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5394` |
| Desktop UI | テキスト | 設定変更は最高管理者のみ可能です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5397` |
| Desktop UI | 見出し | 各メニューの使い方 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5409` |
| Desktop UI | 見出し | CLI 保守・緊急復旧コマンド早見表 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5425` |
| Desktop UI | テキスト | 全最高権限管理者がロックされた場合や MFA 端末を紛失した場合は、サーバーコンソールから以下を実行してください。実行時はサーバー本体は起動しません。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5426` |
| Desktop UI | テキスト | コマンド | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5431` |
| Desktop UI | テキスト | 用途・説明 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5432` |
| Desktop UI | テキスト | 操作 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5433` |
| Desktop UI | ボタン | コピー | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5443` |
| Desktop UI | 見出し | 接続・セキュリティの注意点 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5457` |
| Desktop UI | テキスト | • パスキー(WebAuthn / FIDO2)はブラウザ仕様上 IP アドレス直打ち不可(https://localhost:8443/ または有効なドメイン名でアクセスが必要)です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5458` |
| Desktop UI | テキスト | • FTPS 接続時は制御ポート(21 / 990 等)だけでなく、パッシブポート範囲(既定 50000〜50100)のファイアウォール開放が必要です。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5459` |
| Desktop UI | テキスト | • 初回構築時はセキュリティ保護のため管理画面が 127.0.0.1 / ::1 限定バインドとなります。リモート管理時は自己署名証明書等のクライアント信頼設定と「サーバー設定」での待受・許可リスト構成を行ってください。 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5460` |
| Desktop UI | 見出し | OSS ライセンス & 謝辞 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5467` |
| Desktop UI | テキスト | ライブラリ / プロジェクト | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5472` |
| Desktop UI | テキスト | ライセンス | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5473` |
| Desktop UI | テキスト | 主な用途 | `src/JinraiFTPD.Desktop/Views/MainWindow.axaml:5474` |
| バックエンド | メッセージ | 確認間隔は {UpdateCheckSettings.MinIntervalHours}〜{UpdateCheckSettings.MaxIntervalHours} 時間の範囲で指定してください。 | `src/JinraiFTPD.Management.Api/Services/UpdateCheckService.cs:202` |
| バックエンド | メッセージ | action は skip / snooze / clear のいずれかを指定してください。 | `src/JinraiFTPD.Management.Api/Services/UpdateCheckService.cs:266` |
| バックエンド | メッセージ | スキップ対象の有効なバージョンを指定できませんでした。 | `src/JinraiFTPD.Management.Api/Services/UpdateCheckService.cs:288` |
| バックエンド | メッセージ | snoozeDays は {UpdateCheckSettings.MinSnoozeDays}〜{UpdateCheckSettings.MaxSnoozeDays} 日の範囲で指定してください。 | `src/JinraiFTPD.Management.Api/Services/UpdateCheckService.cs:308` |
| バックエンド | メッセージ | GitHub API のレート制限により確認を一時スキップしました。HTTP {(int)response.StatusCode} | `src/JinraiFTPD.Management.Api/Services/UpdateCheckService.cs:474` |
| バックエンド | メッセージ | GitHub Releases API がエラー応答を返しました。HTTP {(int)response.StatusCode} | `src/JinraiFTPD.Management.Api/Services/UpdateCheckService.cs:482` |
| バックエンド | メッセージ | GitHub Releases 応答の JSON 形式が不正です。 | `src/JinraiFTPD.Management.Api/Services/UpdateCheckService.cs:491` |
| バックエンド | メッセージ | GitHub Releases 応答に有効なバージョンタグが含まれていません。 | `src/JinraiFTPD.Management.Api/Services/UpdateCheckService.cs:499` |
| バックエンド | メッセージ | GitHub Releases への接続がタイムアウトしました。 | `src/JinraiFTPD.Management.Api/Services/UpdateCheckService.cs:532` |
| バックエンド | メッセージ | ネットワークエラーまたは DNS 解決失敗により更新確認できませんでした。 | `src/JinraiFTPD.Management.Api/Services/UpdateCheckService.cs:538` |
| バックエンド | メッセージ | GitHub Releases 応答の JSON 解析に失敗しました。 | `src/JinraiFTPD.Management.Api/Services/UpdateCheckService.cs:544` |
| バックエンド | メッセージ | アップデート確認処理中に予期しないエラーが発生しました。 | `src/JinraiFTPD.Management.Api/Services/UpdateCheckService.cs:550` |

### バックエンド共通 API メッセージ・その他 (71)

| レイヤー | 種別 | 文言 | 出現箇所 |
| :--- | :--- | :--- | :--- |
| バックエンド | メッセージ | auto (クライアントOS / ブラウザ自動) | `src/JinraiFTPD.Core/DisplayTimeZoneHelper.cs:32` |
| バックエンド | メッセージ | UTC (協定世界時) | `src/JinraiFTPD.Core/DisplayTimeZoneHelper.cs:33` |
| バックエンド | メッセージ | 開始日は終了日以前の日付を指定してください。 | `src/JinraiFTPD.Core/DisplayTimeZoneHelper.cs:191` |
| バックエンド | メッセージ | 管理画面アクセス拒否 (403 Forbidden): ClientIP={clientIp}, Path={path} | `src/JinraiFTPD.Management.Api/Auth/ManagementAccessControlMiddleware.cs:60` |
| バックエンド | メッセージ | この接続元からの管理画面アクセスは許可されていません。 | `src/JinraiFTPD.Management.Api/Auth/ManagementAccessControlMiddleware.cs:88` |
| バックエンド | メッセージ | サーバー内部で予期しないエラーが発生しました。時間をおいて再度お試しください。 | `src/JinraiFTPD.Management.Api/Security/GlobalExceptionHandlingMiddleware.cs:22` |
| バックエンド | メッセージ | リソースプレフィックスを空にすることはできません。 | `src/JinraiFTPD.Management.Api/StaticAssets/EmbeddedWebRootFileProvider.cs:285` |
| バックエンド | メッセージ | リソースプレフィックスに有効なパス文字が含まれていません。 | `src/JinraiFTPD.Management.Api/StaticAssets/EmbeddedWebRootFileProvider.cs:291` |
| バックエンド | メッセージ | 埋め込みリソース '{entry.ManifestName}' を取得できませんでした。 | `src/JinraiFTPD.Management.Api/StaticAssets/EmbeddedWebRootFileProvider.cs:366` |
| バックエンド | メッセージ | ディレクトリに対して読み取りストリームは作成できません。 | `src/JinraiFTPD.Management.Api/StaticAssets/EmbeddedWebRootFileProvider.cs:388` |
| バックエンド | メッセージ | ユーザー名は必須です。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:93` |
| バックエンド | メッセージ | ユーザー名に制御文字は使用できません。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:95` |
| バックエンド | メッセージ | ユーザー名は 1〜128 文字で入力してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:97` |
| バックエンド | メッセージ | ユーザー名は半角英数字および記号 (._-) のみ使用できます。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:99` |
| バックエンド | メッセージ | パスワードは 8 文字以上で入力してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:103` |
| バックエンド | メッセージ | パスワードは 128 文字以下で入力してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:105` |
| バックエンド | メッセージ | ホーム仮想パスは '/' で始まる有効な POSIX 仮想パスを指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:110` |
| バックエンド | メッセージ | ユーザーレベルは Root / Super / Normal / Guest のいずれかを指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:119` |
| バックエンド | メッセージ | 仮想パスは "/" から始まる有効な POSIX パスを指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:141` |
| バックエンド | メッセージ | ストレージパスまたは構成設定を入力してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:145` |
| バックエンド | メッセージ | ストレージパスまたは構成設定に制御文字を含めることはできません。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:147` |
| バックエンド | メッセージ | ストレージプロバイダ '{requestedType}' は登録されていないか、対応モジュールが無効化されています。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:159` |
| バックエンド | メッセージ | ストレージプロバイダ '{factory.ProviderType}' の構成設定が不正です。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:175` |
| バックエンド | メッセージ | 管理画面待受アドレス (managementBindAddresses) には 1 件以上の有効な IPv4 または IPv6 アドレス(0.0.0.0 / :: 含む)を指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:222` |
| バックエンド | メッセージ | 待受 IP (bindAddress) は有効な IPv4 または IPv6 アドレスを指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:237` |
| バックエンド | メッセージ | 待受プロトコル (bindIpFamily) は 'Both' / 'IPv4' / 'IPv6' のいずれかを指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:241` |
| バックエンド | メッセージ | IPv4 待受モード (ipv4BindMode) は 'All' / 'Loopback' / 'Custom' のいずれかを指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:245` |
| バックエンド | メッセージ | IPv6 待受モード (ipv6BindMode) は 'All' / 'Loopback' / 'Custom' のいずれかを指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:249` |
| バックエンド | メッセージ | IPv4 カスタム待受 IP (ipv4CustomAddress) には有効な IPv4 アドレスを指定してください。IPv6 アドレスは指定できません。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:262` |
| バックエンド | メッセージ | 指定された IP アドレス ({req.Ipv4CustomAddress?.Trim()}) はこのサーバーのネットワークインターフェースに存在しません。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:282` |
| バックエンド | メッセージ | IPv6 カスタム待受 IP (ipv6CustomAddress) には有効な IPv6 アドレスを指定してください。IPv4 アドレスは指定できません。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:295` |
| バックエンド | メッセージ | 指定された IP アドレス ({req.Ipv6CustomAddress?.Trim()}) はこのサーバーのネットワークインターフェースに存在しません。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:316` |
| バックエンド | メッセージ | TLS バージョンポリシーは 'Tls12And13' または 'Tls13Only' を指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:325` |
| バックエンド | メッセージ | IP チェックモードは 'Strict', 'AfterLogin', 'None' のいずれかを指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:329` |
| バックエンド | メッセージ | PASV 外部公開 IP は有効な IPv4 または IPv6 アドレスを指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:333` |
| バックエンド | メッセージ | 追加サーバー IP リストに無効な IP アドレスが含まれています。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:344` |
| バックエンド | メッセージ | 除外 IP リストに無効なエントリが含まれています。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:348` |
| バックエンド | メッセージ | ログ出力先ディレクトリ (logDirectory) が不正です。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:352` |
| バックエンド | メッセージ | ファイル出力ログレベル (fileLogLevel) は TRACE / DEBUG / INFO / NOTICE / WARN / ERROR / FATAL のいずれかを指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:356` |
| バックエンド | メッセージ | 1 ファイルあたりの最大サイズ(MB)は 1〜10240 MB の範囲で指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:360` |
| バックエンド | メッセージ | アクセスログ・システムログの保持日数(日)は 0(無期限)〜3650 日の範囲で指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:364` |
| バックエンド | メッセージ | 管理画面セッションタイムアウト (adminSessionTimeoutSeconds) は 0(無限)または 30〜31536000 秒で指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:368` |
| バックエンド | メッセージ | 管理画面アクセス許可リスト (managementAllowedClients) に無効な IP / CIDR / ホスト名が含まれています。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:372` |
| バックエンド | メッセージ | ローカルホスト許可が無効な場合、管理画面アクセス許可リストに 1 件以上のエントリが必要です。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:380` |
| バックエンド | メッセージ | 管理画面アカウントロック閾値 (adminMaxFailedAttempts) は 1〜1000 回で指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:384` |
| バックエンド | メッセージ | 管理画面アカウントロック時間 (adminLockoutDurationHours) は 0(無期限)〜87600 時間で指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:388` |
| バックエンド | メッセージ | FTPS アカウントロック閾値 (ftpMaxFailedAttempts) は 1〜1000 回で指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:392` |
| バックエンド | メッセージ | FTPS アカウントロック時間 (ftpLockoutDurationHours) は 0(無期限)〜87600 時間で指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:396` |
| バックエンド | メッセージ | 管理画面の多重ログイン制御 (adminConcurrentSessionPolicy) は Allow / SingleLatestWins / SingleFirstWins のいずれかを指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:400` |
| バックエンド | メッセージ | 表示タイムゾーン (displayTimeZone) は auto、UTC、または有効な IANA タイムゾーン識別子を指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:404` |
| バックエンド | メッセージ | 通知クールダウン秒数 (notificationCooldownSeconds) は 0〜86400 秒で指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:408` |
| バックエンド | メッセージ | Webhook 種別 (notificationWebhookType) は Discord / Slack / 汎用 JSON のいずれかを指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:412` |
| バックエンド | メッセージ | Webhook 通知を有効にする場合は、http:// または https:// で始まる有効な Webhook URL を指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:428` |
| バックエンド | メッセージ | SMTP ポート番号 (notificationSmtpPort) は 1〜65535 の範囲で指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:432` |
| バックエンド | メッセージ | SMTP 暗号化方式 (notificationSmtpSecurity) は StartTls / SslTls / None のいずれかを指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:436` |
| バックエンド | メッセージ | メール通知を有効にする場合は、有効な SMTP サーバーホスト名または IP アドレスを指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:449` |
| バックエンド | メッセージ | 送信元メールアドレス (From) の形式が正しくありません。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:462` |
| バックエンド | メッセージ | 送信先メールアドレス (To) はカンマ区切りで 1 件以上の有効なメールアドレスを指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:476` |
| バックエンド | メッセージ | 自動 IP ブロックの失敗回数しきい値は 1〜100 回の範囲で指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:480` |
| バックエンド | メッセージ | 自動 IP ブロックの監視対象時間は 1〜1440 分の範囲で指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:484` |
| バックエンド | メッセージ | 自動 IP ブロック期間は 0(無期限)〜525600 分の範囲で指定してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:488` |
| バックエンド | メッセージ | 自動 IP ブロックのホワイトリストに無効な IP アドレスまたは CIDR 表記が含まれています。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:492` |
| バックエンド | メッセージ | 証明書表示名を入力してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:511` |
| バックエンド | メッセージ | 証明書表示名に使用できない制御文字が含まれています。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:512` |
| バックエンド | メッセージ | 証明書表示名は 256 文字以内で入力してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:513` |
| バックエンド | メッセージ | 用途を選択してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:517` |
| バックエンド | メッセージ | 用途の指定が正しくありません。FTPS サーバー用、管理画面 HTTPS 用、または両方を選択してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:519` |
| バックエンド | メッセージ | PEM 証明書を入力してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:523` |
| バックエンド | メッセージ | PEM 証明書の形式が正しくありません。-----BEGIN CERTIFICATE----- から始まる有効な PEM データを入力してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:525` |
| バックエンド | メッセージ | PEM 秘密鍵を入力してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:530` |
| バックエンド | メッセージ | PEM 秘密鍵の形式が正しくありません。有効な PEM 形式の秘密鍵データを入力してください。 | `src/JinraiFTPD.Management.Api/Validation/ApiValidators.cs:532` |

