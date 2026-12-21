// ============================================================================
// ファイル名 : MainWindowViewModel.Help.cs
// 機能概要   : システム情報・ヘルプガイド・CLI リファレンス・OSS ライセンス表示ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-21
// ============================================================================

using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// システム情報・ヘルプガイド・CLI リファレンス・OSS ライセンス表示ロジック
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>
    /// [HelpTipItem] SCR-050 メニュー別操作ガイドの1項目を表します。
    /// </summary>
    /// <param name="Title">対象画面およびタイトル。</param>
    /// <param name="Details">操作ガイド本文。</param>
    public sealed record HelpTipItem(string Title, string Details);

    /// <summary>
    /// [CliCommandItem] SCR-050 CLI 保守・緊急復旧コマンド早見表の1行を表します。
    /// </summary>
    /// <param name="Command">実行コマンド文字列。</param>
    /// <param name="Description">コマンド用途の説明。</param>
    public sealed record CliCommandItem(string Command, string Description);

    /// <summary>
    /// [OssLicenseItem] SCR-050 OSS ライセンス一覧の1行を表します。
    /// </summary>
    /// <param name="LibraryName">ライブラリ・プロジェクト名。</param>
    /// <param name="License">ライセンス種別。</param>
    /// <param name="Description">主な用途。</param>
    public sealed record OssLicenseItem(string LibraryName, string License, string Description);

    public IReadOnlyList<HelpTipItem> HelpTipItems { get; } =
    [
        new(
            "ダッシュボード(ライブ監視・システムログ・切断制御)",
            "上部ペインで INFO 以上のシステムログをリアルタイム確認でき、DEBUG/TRACE はファイルログへ自動分離されます。左下ツリーから接続中クライアントを選択すると詳細インスペクターが表示され、強制切断(Kick)も実行できます。"),
        new(
            "FTP ユーザー・グループ・Union VFS マウント & ACL",
            "マウント設定では物理パスを ; 区切りで複数指定することで Union VFS として統合表示できます。ユーザー/グループ単位の詳細権限(Read/List/Write/Delete/Rename/Mkdir)、3日間一時アカウント、ロック解除もここから操作します。"),
        new(
            "ストレージ管理(Quota・一時ファイル手動 GC)",
            "対象ユーザー/グループをドロップダウンから選び、MB / GB / TB 単位またはプリセット(100 MB〜100 GB)で上限容量を設定します。下段の「手動 GC を実行」で、転送中断等により残留した一時ファイルを解放できます。"),
        new(
            "サーバー設定(待受設定・ACL・ロック・多重ログイン・表示タイムゾーン)",
            "管理画面待受 IP・ポートを変更した場合はサーバー再起動が必要です。バインド失敗時は自動的に 127.0.0.1:8443 へフォールバックします。IP/CIDR/ホスト名 ACL、アカウントロック閾値、多重ログイン制御(Allow / 後勝ち / 先勝ち)、表示タイムゾーンは保存後即時に反映されます。"),
        new(
            "管理者 & 資格情報(TOTP・パスキー・アクティブセッション)",
            "TOTP(認証アプリ+バックアップコード)に加えて、Windows Hello や YubiKey 等のパスキー(FIDO2 / WebAuthn)を複数登録して MFA に併用・フォールバックできます。アクティブセッション一覧から別端末セッションの強制ログアウトも可能です。"),
        new(
            "監査ログ & 検証",
            "初期状態では適用中タイムゾーンの「当日」が表示されます。開始日〜終了日・カテゴリ・結果・キーワード・ページ送り(既定 50 件)で履歴を絞り込め、「ハッシュチェーン整合性検証を実行」により SHA-256 連鎖の改ざん有無を検証できます。"),
        new(
            "モジュール管理",
            "ホストへ組み込まれた公式拡張モジュールの一覧・バージョン・カテゴリ・稼働状態(有効 / 無効 / 異常)・依存関係・エラー詳細を確認できます。機密値は自動マスクされた状態で設定 JSON をプレビューできます。"),
    ];

    public IReadOnlyList<CliCommandItem> CliCommandItems { get; } =
    [
        new("JinraiFTPD.Host.exe help", "全サブコマンドとグローバルオプションの一覧・ヘルプを表示します。"),
        new("JinraiFTPD.Host.exe version", "JinraiFTPD Host / .NET ランタイム / 同梱 Rust エンジンのバージョンを表示します。"),
        new("JinraiFTPD.Host.exe admin unlock --user <管理者ID>", "連続失敗等でロックされた管理者アカウントのロック状態と失敗回数を解除します。"),
        new("JinraiFTPD.Host.exe admin reset-password --user <管理者ID>", "対話マスク入力で管理者パスワードを再設定し、ロックを解除します。"),
        new("JinraiFTPD.Host.exe admin reset-mfa --user <管理者ID>", "パスキー削除・TOTP 再発行・ロック解除を実行し、再設定用 URI を表示します。"),
        new("JinraiFTPD.Host.exe --data-dir <パス>", "指定したデータディレクトリ(DB・証明書・トークン格納先)でサーバーを起動します。"),
    ];

    public IReadOnlyList<OssLicenseItem> OssLicenseItems { get; } =
    [
        new("ASP.NET Core / .NET 10 Runtime", "MIT", "管理 API / Web UI ホスティング・基盤ランタイム"),
        new("Avalonia UI", "MIT", "クロスプラットフォーム デスクトップ管理コンソール UI"),
        new("CommunityToolkit.Mvvm", "MIT", "デスクトップ UI の MVVM バインディング・コマンド基盤"),
        new("Entity Framework Core / Microsoft.Data.Sqlite / Npgsql", "MIT / PostgreSQL", "SQLite WAL / PostgreSQL データ永続化層"),
        new("Fido2 / Fido2.AspNet (Fido2NetLib)", "MIT", "WebAuthn / FIDO2 パスキーチャレンジ検証"),
        new("FluentValidation / QRCoder / BouncyCastle.Cryptography", "Apache-2.0 / MIT", "入力検証・TOTP QR 生成・X.509/TLS 暗号処理"),
        new("Rust / Tokio / Rustls / Tonic (Protobuf / gRPC)", "MIT / Apache-2.0", "高速非同期 FTP/FTPS データプレーンエンジン & IPC"),
    ];

    /// <summary>Desktop 管理アプリのビルドバージョン文字列を取得します。</summary>
    public string DesktopAppVersion { get; } = ResolveDesktopAppVersion();

    [ObservableProperty]
    private string _systemProductName = "JinraiFTPD";

    [ObservableProperty]
    private string _systemHostVersion = "-";

    [ObservableProperty]
    private string _systemEngineVersion = "-";

    [ObservableProperty]
    private string _systemDotnetRuntime = "-";

    [ObservableProperty]
    private string _systemOsDescription = "-";

    [ObservableProperty]
    private string _systemDataDirectory = "-";

    [ObservableProperty]
    private string _systemServerStartedAtDisplay = "-";

    [ObservableProperty]
    private string _helpCopyFeedbackMessage = string.Empty;


    /// <summary>
    /// [LoadSystemInfoAsync] 認証済み管理者向けに GET /api/v1/system/info を呼び出し SCR-050 表示項目を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task LoadSystemInfoAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        DesktopSystemInfo? info = await _apiClient.GetSystemInfoAsync(ct);
        if (info is null)
        {
            HelpCopyFeedbackMessage = _apiClient.LastErrorMessage ?? "システム情報の取得に失敗しました。";
            OperationFeedback = HelpCopyFeedbackMessage;
            return;
        }

        _lastSystemInfo = info;
        SystemProductName = string.IsNullOrWhiteSpace(info.ProductName) ? "JinraiFTPD" : info.ProductName;
        SystemHostVersion = info.HostVersion;
        SystemEngineVersion = info.EngineVersion;
        SystemDotnetRuntime = info.DotnetRuntime;
        SystemOsDescription = info.OsDescription;
        SystemDataDirectory = info.DataDirectory;
        SystemServerStartedAtDisplay = FormatUiDateTime(info.ServerStartedAtUtc, "yyyy/MM/dd HH:mm:ss");
        OperationFeedback = "システム・バージョン情報を更新しました。";
    });

    /// <summary>
    /// [BuildEnvironmentInfoCopyText] 不具合報告や調査用に貼り付けやすい整形済み環境情報テキストを生成します。
    /// </summary>
    /// <returns>環境情報サマリーテキスト。</returns>
    public string BuildEnvironmentInfoCopyText()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Product        : {SystemProductName}");
        sb.AppendLine($"Desktop App    : {DesktopAppVersion}");
        sb.AppendLine($"Host Version   : {SystemHostVersion}");
        sb.AppendLine($"Rust Engine    : {SystemEngineVersion}");
        sb.AppendLine($".NET Runtime   : {SystemDotnetRuntime}");
        sb.AppendLine($"OS             : {SystemOsDescription}");
        sb.AppendLine($"DataDirectory  : {SystemDataDirectory}");
        sb.AppendLine($"ServerStarted  : {SystemServerStartedAtDisplay} (TimeZone: {ActiveDisplayTimeZone})");
        sb.Append($"Endpoint       : {ConnectedServerUrl}");
        return sb.ToString();
    }

    /// <summary>
    /// [CopyEnvironmentInfoAsync] 整形済み環境情報テキストをクリップボードへコピーし通知メッセージを表示します。
    /// </summary>
    [RelayCommand]
    public async Task CopyEnvironmentInfoAsync()
    {
        string text = BuildEnvironmentInfoCopyText();
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(text);
        }

        HelpCopyFeedbackMessage = "環境情報をクリップボードへコピーしました。";
        OperationFeedback = HelpCopyFeedbackMessage;
    }

    /// <summary>
    /// [CopyCliCommandAsync] 指定された CLI 復旧コマンドをクリップボードへコピーします。
    /// </summary>
    /// <param name="command">コピー対象の CLI コマンド文字列。</param>
    [RelayCommand]
    public async Task CopyCliCommandAsync(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(command);
        }

        HelpCopyFeedbackMessage = $"コピーしました: {command}";
        OperationFeedback = HelpCopyFeedbackMessage;
    }

    /// <summary>
    /// [ResolveDesktopAppVersion] Desktop アセンブリのバージョン文字列を解決します。
    /// </summary>
    private static string ResolveDesktopAppVersion()
        => AppVersionInfo.Resolve(typeof(MainWindowViewModel).Assembly);

}
