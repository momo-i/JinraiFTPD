# 08. Rust コーディング規約 (tokio / tonic / rustls)

- **パニック完全禁止**：本番コード（`src/` 配下、`#[cfg(test)]` 除外）における `.unwrap()`、`.expect()`、`panic!()`、`todo!()`、`unimplemented!()` を厳禁とする。すべて `?` または `match` で処理する。
- **unsafe 制限**：`unsafe` ブロックは原則禁止。やむを得ず OS ソケット設定等で使う場合は `// SAFETY:` コメントで不変条件を明記する。
- **非同期ランタイム保護**：Tokio ワーカースレッド上での `std::fs` や同期ブロッキング呼び出しを禁止する。ファイル操作はすべて C# Host への gRPC 経由で行う。
- **バッファ上限・階層キャンセル**：コマンド行バッファ上限は `MAX_COMMAND_LINE_LEN = 4096`。接続・転送タスクには `tokio_util::sync::CancellationToken` を階層的に紐付ける。
- **エラー型・機密マスク**：エラー型は `thiserror` で定義し、`tracing` ログ出力時は `PASS` 引数やトークンを `***REDACTED***` へ自動マスクする。
- **CI品質ゲート**：`cargo fmt --check` および `cargo clippy --all-targets -- -D warnings`（警告ゼロ）を必須とする。
- **ファイルヘッダ・関数ドキュメントコメント**：新規作成・既存修正時は共通規約 [07_coding_standards.md](07_coding_standards.md) に従い、`//!` ファイルヘッダ（および修正時の更新日）と `///` Rustdoc コメント（`# 引数` / `# 戻り値` / `# 注意点`）を必ず記載・最新化すること。
