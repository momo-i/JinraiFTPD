# 07. C# コーディング規約 (.NET 10 / EF Core / ASP.NET Core / Avalonia)

- **コンパイラ設定**：全プロジェクトで `<Nullable>enable</Nullable>` と `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` を有効化し警告ゼロを維持する。
- **スタイル**：ファイルスコープ名前空間（`namespace VirtualFTP.Vfs;`）必須。継承を意図しない具象クラスには `sealed` を付与する。
- **不変性とDI**：値オブジェクト・DTOは `record` / `readonly record struct` を使用し、DIには Primary Constructor を標準とする。
- **非同期処理**：I/Oメソッド末尾に `Async` を付与し、`CancellationToken ct = default` を最下層まで伝播させる。`.Result` / `.Wait()` 禁止。
- **メモリ効率**：チャンク転送では `ArrayPool<byte>`、`Memory<byte>`、`System.IO.Pipelines` を使用し、転送ループ内の `byte[]` 新規確保を避ける。
- **Resultパターン**：業務エラー（権限拒否、パス不正、Quota超過等）は例外ではなく `VfsResult<T>`（`ErrorCode` 内包）で返却する。
- **ログ・DB・UI**：`ILogger` はメッセージテンプレート形式のみ使用（機密マスク必須）。EF Core 読み取りクエリには `AsNoTracking()` を明示。Avalonia UI は厳格な MVVM（`CommunityToolkit.Mvvm`）に従い Code-Behind への業務ロジック記述を禁止する。
- **ファイルヘッダ・関数ドキュメントコメント**：新規作成・既存修正時は共通規約 [07_coding_standards.md](07_coding_standards.md) に従い、ファイルヘッダ（および修正時の更新日）と XML ドキュメントコメント（`<summary>` / `<param>` / `<returns>` / `<remarks>`）を必ず記載・最新化すること。
