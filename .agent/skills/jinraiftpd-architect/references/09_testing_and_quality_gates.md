# 09. 自動テスト仕様 ＆ CI品質ゲート (テスト設計書 v0.1 準拠)

機能実装時は、以下のテストID体系に沿って自動テストコードを同時に作成・更新すること。

## 1. 単体テスト (Unit Tests)
- **C# (`UT-001`〜`010`)**：`VfsPathNormalizer`（相対解決、トラバーサル、Windows予約名・ADS、一時ファイル直指定拒否）、`AclEvaluator`（Explicit Deny最優先、継承、Default Deny）、`QuotaCalculator`（一時ファイル算入）、`VfsDirectoryFilter`（一時ファイル隠蔽）、`AuditHashChain`（改ざん検知）。
- **Rust (`UT-101`〜`107`)**：コマンド行4,096B上限、制御文字拒否、未認証拒否、コマンド順序違反（`RNFR`/`RNTO`）、データチャネル未準備拒否、`ErrorCode`⇔FTPコード変換、`PASS` ログマスク。

## 2. 結合テスト (Integration Tests: `IT-001`〜`009`)
- Named Pipe / UDS 経由 `RegisterEngine` バージョン検証、`RETR` ストリーミング転送、`STOR` 3フェーズ書き込み・原子的リネーム、`CommitWrite` 冪等性、切断時 `AbortWrite` 即時削除、`REST` 転送再開、孤立一時ファイルGC（24時間超過削除）、Engine再起動後旧Handle拒否、`WatchEngineEvents` 強制切断。

## 3. セキュリティテスト (Security Tests: `ST-001`〜`009` — 100%合格必須)
- `ST-001` シンボリックリンク/ジャンクション脱出遮断、`ST-002` PORT/EPRT Bounce拒否、`ST-003` PASV IP不一致ハイジャック拒否、`ST-004` 平文FTP/PROT C拒否、`ST-005` TLS 1.0/1.1・弱暗号拒否、`ST-006` 他ユーザーHandle流用拒否、`ST-007` 管理API 5回失敗ロックアウト、`ST-008` RBAC権限昇格防止、`ST-009` Ed25519ナンスリプレイ防止。

## 4. 互換性・UI E2E・負荷障害テスト (`CT-001〜002`, `UI-001〜005`, `PT-001〜005`)
- FileZilla / WinSCP での Explicit FTPS データ接続 TLS セッション再利用成立（`CT-001`）。
- 2,000同時制御接続維持（`PT-001`）、低速クライアント接続時の HTTP/2 バックプレッシャーメモリ抑制（`PT-003`）、Engine強制終了からの自動回復（`PT-004`）、Host停止時の `421` 安全縮退（`PT-005`）。

## 5. Windows インストーラー（`installer/jinraiftpd.iss`）実コンパイル検証
- ローカル環境の Inno Setup コンパイラパスは **`C:\Program Files\Inno Setup 7\ISCC.exe`** を最優先で確認する（未検出時のみ `C:\Program Files (x86)\Inno Setup 6\ISCC.exe` や `PATH` を探索する）。
- `.iss` を変更した際は、リポジトリ外の一時ディレクトリ（例: `%TEMP%\jinraiftpd-iss-check`）に最小ダミー入力（`server` / `desktop`）および一時出力先を用意し、以下のように実コンパイル検証を実行すること（Pascal Script の宣言順・型・`CustomMessages`・`[Run]` フラグの完全検証）:
  ```powershell
  & "C:\Program Files\Inno Setup 7\ISCC.exe" "/DServerSourceDir=$srv" "/DDesktopSourceDir=$desk" "/O$out" "installer\jinraiftpd.iss"
  ```
- 終了コード `0` を確認した後、一時ディレクトリは必ず削除し、リポジトリ内にビルド成果物を一切残さないこと。
