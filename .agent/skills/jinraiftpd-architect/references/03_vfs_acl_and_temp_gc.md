# 03. VFS・Union Mount・ACL・HandleTable・一時ファイルGC・OSハンドル走査仕様

## 1. 仮想パス正規化パイプライン（6段階）
1. **制御文字検査**：`NUL (0x00)` および ASCII 制御文字（`0x01〜0x1F`, `0x7F`）を即 `ERROR_CODE_PATH_INVALID` で拒否。
2. **区切り文字統一**：`\` を `/` へ置換し、先頭が `/` でない場合はセッションの `current_virtual_cwd` を前置。
3. **トラバーサル解決**：`/` で分割して `.` を除去、`..` 出現時はスタックを1段ポップし、ルート `/` より上への遡及試行は拒否。
4. **一時ファイル隠蔽保護**：セグメントが `.vftp.part.*.tmp` に一致する場合はクライアントからの直接指定を拒否。
5. **危険ファイル名検査**：Windows 予約デバイス名（`CON`, `PRN`, `AUX`, `NUL`, `COM1..9`, `LPT1..9`、拡張子付き含む）、末尾ドット/スペース、NTFS代替データストリーム（`:`）を全OS共通で拒否。
6. **マウント境界解決**：最長一致アルゴリズムで `mounts` テーブルと照合し、対象 `MountId` と `ProviderRelativePath` を確定。

## 2. 複数物理パス統合（Union Mount）＆ 親仮想ディレクトリの自動合成
- **複数物理パスのマージ（Union Mount）**：
  - 1つの仮想パス（例：`/document`）に対し、`mounts.provider_config_enc` 上でセミコロン `;` 区切り（例：`D:\document;E:\document;G:\wordfile\docs`）により複数の物理ディレクトリを登録順で紐付け可能とする（単一パス設定とも完全後方互換）。
  - `DbVfsContextProvider` は各物理パスに対して `SafeHandleNavigator` ベースの `LocalStorageProvider` を生成し、`MountContext.StorageProvider`（先頭）および `AdditionalProviders`（`AllProviders`）として保持する。
  - **ディレクトリ列挙（`ListDirectoryUnionAsync` / `LIST` / `MLSD`）**：対象マウントの全 `AllProviders` を登録順に走査して統合一覧を返す。同名ファイル・同名サブディレクトリが複数物理パスに存在する場合は**登録順の先頭パスを優先**して重複排除する（一時ファイルは除外）。
  - **ファイル操作の解決**：`GetEntryUnionAsync` / `OpenRead` / `DeleteEntry` / `MoveEntry` は対象が存在する物理パスを登録順の先頭から探索して実行する。新規アップロード（`OpenWrite`）・ディレクトリ作成（`CreateDirectory`）は先頭の書き込み可能物理パスへ作成する。
- **親仮想ディレクトリの自動合成**：
  - `/` 等の親仮想ディレクトリ自体が明示的にマウントされておらず、配下のサブパス（例：`/document` や `/Upload`）のみがマウントされている場合でも、配下に許可された有効マウントが存在すれば `EngineIpcService` が親仮想ディレクトリを自動合成する。
  - これにより `CWD /` / `LIST /` / `MLSD /` が `550 File or directory not found` にならず、子マウント名（`document` 等）を仮想ディレクトリとして列挙できる。また明示マウントされた親ディレクトリ列挙時も子マウント名を統合マージする。なお未マウントの合成親ディレクトリへの直接書き込み（`MKD` / `STOR` 等）は拒否する。

## 3. 統合アクセス権評価モデル（個別ACL優先 ＋ オーナー/グループ基本パーミッション）
`AclEvaluator.EvaluateWithOwnerFallback` により、以下の2段階で判定する：
1. **個別詳細 ACL ルール優先評価**：
   - ルート `/` から対象パスまでの全祖先パスを走査し、対象ユーザーまたは所属グループに適用される個別 `acl_entries` が1件以上存在する場合、従来どおり階層 ACL モデルで評価する：
     1. **Explicit Deny（最優先）**：全祖先階層を通じてユーザーまたは所属グループのどちらか一方でも `Deny` があれば即 `false`。
     2. **User Allow（第2優先）**
     3. **Group Allow（第3優先）**：所属グループの許可権限の和集合。
     4. **Default Deny（既定動作）**
2. **オーナー / グループ / その他 基本パーミッション（個別ACL未設定時）**：
   - 個別 `acl_entries` が該当プリンシパルに適用されない場合、マウントに定義された 3区分×基本権限マスクで判定する：
     - `OwnerUserId` 一致時：`owner_permissions_mask`
     - `OwnerGroupId` がユーザー所属グループに含まれる場合：`group_permissions_mask`
     - その他のユーザー：`other_permissions_mask`
   - マウントの `enforce_read_on_cwd_and_list` が有効な場合、`List` 権限チェック時に `Read` 権限もあわせて要求する。
- **権限ビットマスク**：`1=Read, 2=List, 4=Write, 8=Delete, 16=Rename, 32=CreateDir`。

## 4. HandleTable と一時ファイル GC
- **`HandleTable`**：`ConcurrentDictionary<string, ActiveHandleContext>` で管理。Handle ID は `RandomNumberGenerator.GetBytes(32)` の Base64Url（256bitエントロピー）。`engine_id`・`session_token`・`transfer_id` にバインドし、Engine再起動時やセッション失効時に一括削除する。
- **一時ファイル管理**：アップロード中は `.vftp.part.<transfer_id>.tmp` へ書き込み、`ListDirectory` / `GetEntry` 応答では VFS 層で除外（完全隠蔽）。Quota計算には一時ファイルサイズも算入する。
- **自動GC (`TempFileGarbageCollectorService`)**：Host起動10秒後および以降60分間隔で全マウント（Union Mount の全物理パスを含む）を走査し、アクティブハンドルに紐付かず最終更新から保持期間（既定24時間）を超過した一時ファイルを削除し `audit_logs` へ記録する。

## 5. OSハンドルベース安全走査 (`JinraiFTPD.Storage.Local`)
- マウントルートディレクトリの `SafeFileHandle` を起点に、相対パスセグメントを1階層ずつオープンする：
  - **Linux**：`openat` with `O_NOFOLLOW | O_DIRECTORY | O_CLOEXEC`。
  - **Windows**：`CreateFileW` with `FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT` で再解析ポイントを検査し、マウント境界外へのリンク脱出・TOCTOUを遮断する。

## 6. ディスク容量テレメトリ取得時の安全制御（v1.10.0 拡張）
- ダッシュボードのストレージ容量監視（`GET /api/v1/system/telemetry/storage`）では、CPU・メモリ取得とは別間隔のキャッシュ（既定 60 秒）で物理ドライブ（重複排除）および登録済み VFS マウント（Local / SMB / S3 等）の容量・到達可否を収集する。
- SMB/UNC 共有先や外部ストレージは応答遅延によるスレッド枯渇・UI ハングを防ぐため、個別 **3 秒タイムアウト**（`telemetry.storage.smb_timeout_sec`）で打ち切り、`reachable: false`（`statusCode: "TIMEOUT"`）として他マウントや VFS 本体処理へ波及させない。
