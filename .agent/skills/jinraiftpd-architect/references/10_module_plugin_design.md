# JinraiFTPD モジュール・プラグイン拡張アーキテクチャ設計書

| 項目 | 内容 |
| :--- | :--- |
| **対象システム** | JinraiFTPD（.NET 10 Host + Rust FTPS Engine） |
| **文書種別** | 拡張アーキテクチャ設計書・段階的導入ロードマップ |
| **版数** | v1.1（v1.10.0 テレメトリ・統計連携・最新設計書体系整合版） |
| **作成日 / 改訂日** | 2026-12-15 / 2027-01-01 |
| **上位・関連設計書** | 要件定義書 v0.3 / 基本設計書 v0.4 / 詳細設計書 v0.3 / テスト設計書 v0.3（`UT-026`） |

---

## 1. 目的と設計方針

### 1.1 背景と目的
JinraiFTPD は v1.0.0〜v1.9.6 を通じてコア機能（FTPS サーバー、VFS/ACL、TLS 証明書管理、暗号化バックアップ、監査ログ、Web/Desktop 管理 UI）および公式モジュール（S3 互換ストレージ、ClamAV 連携等）を実装し、v1.10.0 以降へ向けて監視・統計・UI 統合を進めている。
今後、ストレージ追加（S3 互換等）、外部認証（LDAP/OIDC）、ウイルススキャン連携などの新機能を **1 機能単位で安全かつ疎結合に追加・保守できる拡張基盤** を定義する。

### 1.2 基本方針（ハイブリッド拡張モデル）
FTPS サーバーは外部ネットワークに公開するセキュリティ境界であり、かつ SingleFile 配布（Windows/Linux）を前提としているため、以下の **2 層ハイブリッド構成** を採用する。

1. **内部機能追加：モジュラーモノリス（`IJinraiModule`）**
   - 公式機能やコアに近い拡張（ストレージ、認証、管理機能）は 1 機能＝1 プロジェクトとして分離し、共通契約（Contract）経由で Host へ組み込む。
   - SingleFile 配布・AOT/トリミング互換性・型安全性・テスト容易性を維持する。
2. **外部拡張：プロセス外プラグイン（gRPC / Webhook / CLI）**
   - サードパーティ連携や高リスク処理（ウイルススキャン、外部変換、カスタム通知）はプロセス外へ委譲し、プラグインのクラッシュやメモリリークがサーバー本体へ波及しない構造とする。

### 1.3 非目標（スコープ外）
- **後方互換と信頼境界の厳守**：モジュール導入・更新においても既存の SQLite DB スキーマ・設定ファイル・API 契約・証明書 `usage` 等の後方互換性を破壊しない（外部 DB 接続先の GUI 直接変更禁止・資格情報非露出を含む）。
- **未署名 DLL の無制限な動的ロード（`AssemblyLoadContext`）は除外**：SingleFile 環境での依存解決の複雑化および任意コード実行リスクを避けるため、未署名サードパーティ DLL の同一プロセス内動的ロードは行わない。

---

## 2. 全体アーキテクチャ

```text
+-------------------------------------------------------------------+
| JinraiFTPD.Host (コア起動・DIコンテナ・モジュールローダー)         |
|  ├── JinraiFTPD.Contracts (IJinraiModule / IFtpEventHook 契約)    |
|  ├── Core Modules (必須機能: VFS / Auth / Management API)         |
|  └── Optional Modules (1機能=1プロジェクトで着脱可能)             |
|       ├── JinraiFTPD.Module.Storage.S3                            |
|       ├── JinraiFTPD.Module.Auth.Ldap                             |
|       ├── JinraiFTPD.Module.Security.ClamAv                       |
|       └── JinraiFTPD.Module.PluginBridge (外部プラグイン橋渡し)   |
+-------------------------------+-----------------------------------+
                                | (IPC / Local gRPC / Webhook / CLI)
                                v
+-------------------------------------------------------------------+
| External Plugins (プロセス外・言語非依存・OS権限分離)              |
|  ├── カスタムウイルススキャナー (Python / Go / Rust 等)            |
|  └── 外部業務システム連携エージェント                              |
+-------------------------------------------------------------------+
```

---

## 3. コアインターフェース設計（`JinraiFTPD.Contracts`）

### 3.1 モジュール定義契約（`IJinraiModule`）
すべての追加モジュールは以下のインターフェースを実装し、自身の DI 登録・API ルート登録・ライフサイクルを自己完結させる。

```csharp
namespace JinraiFTPD.Contracts.Modules;

public sealed record JinraiModuleManifest(
    string Id,                  // 例: "jinrai.storage.s3"
    string Name,                // 例: "S3互換ストレージ"
    string Version,             // 例: "1.10.0"
    string Category,            // "Storage" | "Auth" | "Security" | "Notification" | "System"
    string Description,
    bool DefaultEnabled = false,
    IReadOnlyList<string>? Dependencies = null);

public interface IJinraiModule
{
    JinraiModuleManifest Manifest { get; }

    /// <summary>モジュール固有のサービス・設定・フックを DI コンテナへ登録</summary>
    void ConfigureServices(IServiceCollection services, IConfiguration moduleConfig);

    /// <summary>モジュール固有の管理 API エンドポイントを登録（任意）</summary>
    void MapEndpoints(IEndpointRouteBuilder endpoints) { }

    /// <summary>サーバー起動時の初期化処理（任意）</summary>
    Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>サーバー停止時のクリーンアップ処理（任意）</summary>
    Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
```

### 3.2 イベントフック契約（`IFtpEventHook`）
Rust エンジンから IPC 経由で Host へ通知される操作イベントに対し、モジュールが介入・検証・後処理を行うための共通フックを定義する。

```csharp
namespace JinraiFTPD.Contracts.Hooks;

public enum HookFailurePolicy
{
    FailOpen,   // フック失敗・タイムアウト時は処理を続行（通知系など）
    FailClose   // フック失敗・タイムアウト時は操作を拒否（ウイルススキャン・認可系など）
}

public sealed record HookResult(
    bool Allow,
    int? FtpStatusCode = null,  // 拒否時の FTP 応答コード（例: 550, 553）
    string? Message = null)     // クライアントへ返すメッセージ
{
    public static HookResult Ok() => new(true);
    public static HookResult Deny(int statusCode, string message) => new(false, statusCode, message);
}

public interface IFtpEventHook
{
    string HookId { get; }
    int Priority => 100; // 小さい値ほど先に実行
    HookFailurePolicy FailurePolicy => HookFailurePolicy.FailOpen;
    TimeSpan Timeout => TimeSpan.FromSeconds(5);

    Task<HookResult> OnPreLoginAsync(FtpLoginContext ctx, CancellationToken ct) => Task.FromResult(HookResult.Ok());
    Task OnPostLoginAsync(FtpLoginContext ctx, CancellationToken ct) => Task.CompletedTask;

    Task<HookResult> OnPreUploadAsync(FtpTransferContext ctx, CancellationToken ct) => Task.FromResult(HookResult.Ok());
    Task OnPostUploadAsync(FtpTransferContext ctx, CancellationToken ct) => Task.CompletedTask;

    Task<HookResult> OnPreDeleteAsync(FtpPathContext ctx, CancellationToken ct) => Task.FromResult(HookResult.Ok());
    Task OnPostDeleteAsync(FtpPathContext ctx, CancellationToken ct) => Task.CompletedTask;
}
```

### 3.3 ドメイン別拡張ポイント（既存抽象化の活用）
イベントフックに加え、以下の 3 領域は既存の抽象化レイヤーを拡張ポイントとして標準化する。

| 領域 | インターフェース / 連携先 | 拡張例・v1.10.0 連携要件 |
| :--- | :--- | :--- |
| **ストレージ** | `IStorageProvider`（既存 `Storage.Abstractions` 拡張） | S3 互換 / MinIO、Azure Blob、SMB/CIFS。ダッシュボードのストレージ容量テレメトリ（`/api/v1/system/telemetry/storage`）では **3 秒タイムアウト＋キャッシュ制御** に従い、応答遅延時に UI をハングさせないこと。 |
| **認証** | `IAuthProvider` | LDAP / Active Directory、OIDC / OAuth2。ログイン成否は日次ロールアップ（Access 統計）および自動 IP ブロックと連動する。 |
| **通知** | `INotificationChannel` | Slack / Discord / Teams、メール、Syslog（非同期・クールダウン付・資格情報暗号化）。 |
| **監視・統計** | `IFtpEventHook` → `daily_rollup_stats` | 転送完了・認証イベントをフックして SQLite 日次ロールアップ統計（`SCR-048`）へ低負荷で積み上げる（`FailurePolicy = FailOpen` により統計書込失敗でも本番転送を阻害しない）。 |

---

## 4. ディレクトリ・設定構成案

### 4.1 ソリューション構成

```text
src/
├── JinraiFTPD.Contracts/          # IJinraiModule, IFtpEventHook 等
├── JinraiFTPD.Host/               # モジュールローダー・DI 構成
├── ... (既存コアプロジェクト群)
└── Modules/                       # 1機能＝1プロジェクトで独立管理
    ├── JinraiFTPD.Module.Notifications/
    ├── JinraiFTPD.Module.Storage.S3/
    ├── JinraiFTPD.Module.Auth.Ldap/
    └── JinraiFTPD.Module.PluginBridge/
```

### 4.2 設定ファイルによる有効化・個別設定
既存の `server-config.json`（または独立した `modules.json`）で、再ビルドなしに各モジュールの有効/無効と固有設定を切り替えられるようにする。

```json
{
  "Modules": {
    "jinrai.storage.s3": {
      "Enabled": true,
      "Settings": {
        "Endpoint": "https://s3.example.com",
        "Region": "ap-northeast-1"
      }
    },
    "jinrai.security.clamav": {
      "Enabled": false,
      "Settings": {
        "Host": "127.0.0.1",
        "Port": 3310,
        "FailurePolicy": "FailClose"
      }
    }
  }
}
```

---

## 5. 実行時ライフサイクルとフェイルセーフ設計

1. **依存順ロード（トポロジカルソート）**
   - 起動時に `Manifest.Dependencies` を解決し、依存先モジュールから順に `ConfigureServices` / `StartAsync` を実行する。循環依存や必須依存の欠落がある場合は起動時に明確なエラーログを出力して安全に停止する（テスト設計書 v0.3 `UT-026` で自動検証）。
2. **フックの例外隔離とタイムアウト制御**
   - `FtpEventHookDispatcher` が全フックを `Priority` 順に実行し、個別に `CancellationTokenSource(hook.Timeout)` と `try-catch` でラップする。
   - 例外またはタイムアウト発生時は監査ログへ記録し、`FailurePolicy`（`FailOpen` / `FailClose`）に従って続行または安全に拒否する。
3. **プロセス外プラグイン（`PluginBridge`）のセキュリティ**
   - 外部プラグインとの通信はループバック（`127.0.0.1`）または Unix Domain Socket / Named Pipe に限定し、共有シークレットトークンによる認証を必須とする。

---

## 6. 管理 UI（Web UI / Desktop）との連携

- **モジュール一覧 API**：`GET /api/v1/modules` を新設し、組み込まれている全モジュールの `Manifest`・稼働状態（`Enabled` / `Disabled` / `Error`）を返す。
- **管理画面表示・バッジ統一**：管理画面の設定エリアへ組み込みモジュール一覧を表示し、稼働状態は他画面（`SCR-020` / `SCR-043` / `SCR-047`）と共通のピル型バッジ（有効＝緑、無効＝グレー、エラー＝赤）で統一表現する。
- **UI 拡張の段階化**：v1.1 ではモジュール固有設定の JSON/フォーム表示を共通コンポーネントで扱い、複雑な専用画面が必要な公式モジュールのみ Web UI / Desktop 側にビューを追加する。

---

## 7. 段階的導入ロードマップ（実績反映・最新計画）

| フェーズ | バージョン / 状態 | 主な実施内容 | マイルストーン / 状況 |
| :--- | :--- | :--- | :--- |
| **Phase 0**<br>正式版リリース | `v1.0.0`<br>（完了済） | ・コア機能の Win/Linux 実機検証・セキュリティ強化<br>・ドキュメント・セキュリティポリシー整備・正式版リリース | 完了（2026年12月達成） |
| **Phase 1**<br>モジュール基盤導入 | `v1.1.0`<br>（完了済） | ・`IJinraiModule` / `IFtpEventHook` 契約およびローダー実装<br>・ディスパッチャ導入・CI/CD リリース自動化 | 完了（2026年12月達成） |
| **Phase 2**<br>公式モジュール拡充 | `v1.2.x` 〜 `v1.9.6`<br>（完了・継続） | ・S3 互換ストレージ、ClamAV 連携、クラスタ同期、バックアップ/通知強化<br>・OWASP ZAP DAST 検証・必須/推奨システム要件整備 | 完了（`v1.9.6` リリース済） |
| **Phase 2.5（現行）**<br>監視・統計・UI統合 | `v1.10.0`<br>（次期目標） | ・テレメトリ拡張（S3/SMB 3秒タイムアウト対応）<br>・日次ロールアップ統計（`IFtpEventHook` 連動）・動的レイアウト<br>・`GET /api/v1/modules` 整合および UI/バッジ統一 | 設計完了・実装待機中 |
| **Phase 3**<br>外部プラグイン開放 | `v1.11.x` / `v2.x` 以降<br>（将来計画） | ・`Module.PluginBridge`（ローカル gRPC / Webhook / CLI フック）実装<br>・プラグイン開発者向け SDK / 仕様書公開<br>・（必要時のみ）署名検証付き動的ロードの検討 | 将来拡張フェーズ |
