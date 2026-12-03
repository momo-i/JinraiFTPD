// ============================================================================
// ファイル名 : AdminRecoveryCli.cs
// 機能概要   : VirtualFTP.Host.exe の管理者復旧サブコマンド（admin unlock / reset-password / reset-mfa）実行ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-03
// 更新日     : 2026-12-03
// ============================================================================

using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VirtualFTP.Application.Auditing;
using VirtualFTP.Infrastructure.Auditing;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Infrastructure.Persistence.Entities;
using VirtualFTP.Management.Api.Security;
using VirtualFTP.Management.Api.Validation;

namespace VirtualFTP.Host;

/// <summary>
/// [AdminRecoveryCli] サーバーコンソールから管理者アカウントのロック解除・パスワード再設定・MFA（パスキー/TOTP）リセットを行う CLI ハンドラです。
/// </summary>
public static class AdminRecoveryCli
{
    /// <summary>
    /// [IsAdminRecoveryCommand] コマンドライン引数が管理者復旧 CLI サブコマンド（<c>admin ...</c>）を含むかどうかを判定します。
    /// </summary>
    /// <param name="args">プログラム起動引数。</param>
    /// <returns><c>admin</c> 系の実行モードまたはエラー・ヘルプへ遷移する場合は true。</returns>
    public static bool IsAdminRecoveryCommand(string[] args)
    {
        HostCliParseResult parsed = HostCli.Parse(args);
        return parsed.Mode is HostCliMode.AdminUnlock or HostCliMode.AdminResetPassword or HostCliMode.AdminResetMfa
            || (parsed.HelpTopic is HostCliHelpTopic.Admin or HostCliHelpTopic.AdminUnlock or HostCliHelpTopic.AdminResetPassword or HostCliHelpTopic.AdminResetMfa);
    }

    /// <summary>
    /// [ExecuteAsync] 生のコマンドライン引数を統一パーサー（<see cref="HostCli.Parse"/>）で解析し、管理サブコマンドを実行します。
    /// </summary>
    /// <param name="args">コマンドライン引数。</param>
    /// <param name="dbProvider">データベースプロバイダ種別。</param>
    /// <param name="connectionString">データベース接続文字列。</param>
    /// <param name="passwordPrompt">対話パスワード入力デリゲート（テスト用差し替え可）。</param>
    /// <param name="confirmPrompt">確認プロンプト入力デリゲート（テスト用差し替え可）。</param>
    /// <param name="stdout">標準出力先。</param>
    /// <param name="stderr">標準エラー出力先。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>成功時は 0、引数不正・対象不在・入力エラー・キャンセル時は 1。</returns>
    public static async Task<int> ExecuteAsync(
        string[] args,
        DatabaseProvider dbProvider,
        string connectionString,
        Func<string, string>? passwordPrompt = null,
        TextWriter? stdout = null,
        TextWriter? stderr = null,
        CancellationToken ct = default,
        Func<string, string>? confirmPrompt = null)
    {
        HostCliParseResult parsed = HostCli.Parse(args);
        string effectiveConnStr = HostCli.ApplyDataDirToSqliteConnectionString(dbProvider, connectionString, parsed.DataDir);
        return await HostCli.ExecuteAsync(
            parsed,
            dbProvider,
            effectiveConnStr,
            passwordPrompt: passwordPrompt,
            confirmPrompt: confirmPrompt,
            stdout: stdout,
            stderr: stderr,
            ct: ct);
    }

    /// <summary>
    /// [ExecuteParsedAsync] 既に <see cref="HostCli.Parse"/> 済みの管理者復旧コマンドを独立 DI コンテナ経由で実行します。
    /// </summary>
    /// <param name="parsed">解析済み CLI コマンド。</param>
    /// <param name="dbProvider">データベースプロバイダ種別。</param>
    /// <param name="connectionString">解決済みデータベース接続文字列。</param>
    /// <param name="passwordPrompt">対話パスワード入力デリゲート。</param>
    /// <param name="confirmPrompt">対話確認入力デリゲート。</param>
    /// <param name="outWriter">標準出力先。</param>
    /// <param name="errWriter">標準エラー出力先。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>成功時は 0、失敗時は 1。</returns>
    internal static async Task<int> ExecuteParsedAsync(
        HostCliParseResult parsed,
        DatabaseProvider dbProvider,
        string connectionString,
        Func<string, string>? passwordPrompt,
        Func<string, string>? confirmPrompt,
        TextWriter outWriter,
        TextWriter errWriter,
        CancellationToken ct)
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddVirtualFtpPersistence(new DatabaseOptions(dbProvider, connectionString));
        services.AddSingleton<PasswordHasher>();
        services.AddSingleton<TotpService>();
        services.AddScoped<IAuditLogService, AuditLogService>();

        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
        await db.Database.EnsureCreatedAsync(ct);
        await db.EnsureSqliteWalModeAsync(ct);
        await db.EnsureSqliteSchemaColumnsAsync(ct);

        var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
        var totpService = scope.ServiceProvider.GetRequiredService<TotpService>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();

        return await ExecuteCoreAsync(
            parsed,
            db,
            hasher,
            totpService,
            audit,
            passwordPrompt,
            confirmPrompt,
            outWriter,
            errWriter,
            ct);
    }

    /// <summary>
    /// [ExecuteWithContextAsync] 既存の DB コンテキストおよびサービス（単体/統合テストのインメモリ SQLite 等）上で CLI リカバリーサブコマンドを実行します。
    /// </summary>
    /// <param name="args">コマンドライン引数。</param>
    /// <param name="db">構成済み DB コンテキスト。</param>
    /// <param name="hasher">パスワードハッシャー。</param>
    /// <param name="audit">監査ログサービス。</param>
    /// <param name="passwordPrompt">対話パスワード入力デリゲート。</param>
    /// <param name="stdout">標準出力先。</param>
    /// <param name="stderr">標準エラー出力先。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="totpService">TOTP シークレット生成サービス（省略時は新規インスタンス）。</param>
    /// <param name="confirmPrompt">対話確認入力デリゲート（省略時は標準入力）。</param>
    /// <returns>成功時は 0、失敗時は 1。</returns>
    public static async Task<int> ExecuteWithContextAsync(
        string[] args,
        VirtualFtpDbContext db,
        PasswordHasher hasher,
        IAuditLogService audit,
        Func<string, string>? passwordPrompt = null,
        TextWriter? stdout = null,
        TextWriter? stderr = null,
        CancellationToken ct = default,
        TotpService? totpService = null,
        Func<string, string>? confirmPrompt = null)
    {
        TextWriter outWriter = stdout ?? Console.Out;
        TextWriter errWriter = stderr ?? Console.Error;

        HostCliParseResult parsed = HostCli.Parse(args);
        if (parsed.Mode == HostCliMode.Error)
        {
            if (!string.IsNullOrWhiteSpace(parsed.ErrorMessage))
            {
                await errWriter.WriteLineAsync(parsed.ErrorMessage);
                await errWriter.WriteLineAsync();
            }

            await errWriter.WriteLineAsync(HostCli.FormatUsage(parsed.HelpTopic));
            return 1;
        }

        if (parsed.Mode is HostCliMode.Help or HostCliMode.Version)
        {
            return await HostCli.ExecuteAsync(
                parsed,
                DatabaseProvider.Sqlite,
                "Data Source=:memory:",
                stdout: outWriter,
                stderr: errWriter,
                ct: ct);
        }

        if (parsed.Mode is not (HostCliMode.AdminUnlock or HostCliMode.AdminResetPassword or HostCliMode.AdminResetMfa))
        {
            await errWriter.WriteLineAsync("無効な管理者復旧コマンドです。");
            await errWriter.WriteLineAsync();
            await errWriter.WriteLineAsync(HostCli.FormatUsage(HostCliHelpTopic.Admin));
            return 1;
        }

        return await ExecuteCoreAsync(
            parsed,
            db,
            hasher,
            totpService ?? new TotpService(),
            audit,
            passwordPrompt,
            confirmPrompt,
            outWriter,
            errWriter,
            ct);
    }

    /// <summary>
    /// [ExecuteCoreAsync] 解析済みの管理者復旧アクション（unlock / reset-password / reset-mfa）を実行する共通コア実装です。
    /// </summary>
    /// <param name="parsed">解析済みコマンド。</param>
    /// <param name="db">DB コンテキスト。</param>
    /// <param name="hasher">パスワードハッシャー。</param>
    /// <param name="totpService">TOTP サービス。</param>
    /// <param name="audit">監査ログサービス。</param>
    /// <param name="passwordPrompt">対話パスワード入力デリゲート。</param>
    /// <param name="confirmPrompt">対話確認入力デリゲート。</param>
    /// <param name="outWriter">標準出力先。</param>
    /// <param name="errWriter">標準エラー出力先。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>終了コード（0 または 1）。</returns>
    private static async Task<int> ExecuteCoreAsync(
        HostCliParseResult parsed,
        VirtualFtpDbContext db,
        PasswordHasher hasher,
        TotpService totpService,
        IAuditLogService audit,
        Func<string, string>? passwordPrompt,
        Func<string, string>? confirmPrompt,
        TextWriter outWriter,
        TextWriter errWriter,
        CancellationToken ct)
    {
        string userIdentifier = parsed.UserIdentifier ?? string.Empty;
        AdminUserEntity? admin = await FindAdminAsync(db, userIdentifier, ct);
        if (admin is null)
        {
            await errWriter.WriteLineAsync($"指定された管理者アカウント '{userIdentifier}' が見つかりません。");
            return 1;
        }

        if (parsed.Mode == HostCliMode.AdminUnlock)
        {
            admin.IsLocked = false;
            admin.LockedUntil = null;
            admin.FailedLoginCount = 0;
            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(
                new AuditLogEntryInput(
                    "CLI",
                    "console",
                    "127.0.0.1",
                    "CLI_RECOVERY",
                    $"admin:{admin.Username}",
                    "Success",
                    JsonSerializer.Serialize(new { subcommand = "unlock", adminId = admin.Id })),
                ct);

            await outWriter.WriteLineAsync($"管理者 '{admin.Username}' (ID: {admin.Id}) のアカウントロックを解除し、失敗回数をリセットしました。");
            return 0;
        }

        if (parsed.Mode == HostCliMode.AdminResetPassword)
        {
            Func<string, string> readMasked = passwordPrompt ?? (prompt => ReadPasswordMasked(prompt, outWriter));
            string newPass1 = readMasked("新しいパスワード (12文字以上・英大/小/数字/記号のうち3種以上): ");
            string newPass2 = readMasked("新しいパスワード（確認用）: ");

            if (!string.Equals(newPass1, newPass2, StringComparison.Ordinal))
            {
                await errWriter.WriteLineAsync("入力されたパスワードが一致しません。変更を中止しました。");
                return 1;
            }

            if (string.IsNullOrEmpty(newPass1)
                || newPass1.Length < 12
                || newPass1.Length > 128
                || !BootstrapRequestValidator.HasThreeCharacterClasses(newPass1))
            {
                await errWriter.WriteLineAsync("パスワード要件を満たしていません（12〜128文字、かつ英大文字・英小文字・数字・記号のうち3種類以上が必要）。");
                return 1;
            }

            admin.PasswordHash = hasher.HashPassword(newPass1);
            admin.IsLocked = false;
            admin.LockedUntil = null;
            admin.FailedLoginCount = 0;
            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(
                new AuditLogEntryInput(
                    "CLI",
                    "console",
                    "127.0.0.1",
                    "CLI_RECOVERY",
                    $"admin:{admin.Username}",
                    "Success",
                    JsonSerializer.Serialize(new { subcommand = "reset-password", adminId = admin.Id })),
                ct);

            await outWriter.WriteLineAsync($"管理者 '{admin.Username}' (ID: {admin.Id}) のパスワードを再設定し、アカウントロックを解除しました。");
            return 0;
        }

        if (parsed.Mode == HostCliMode.AdminResetMfa)
        {
            if (!parsed.AssumeYes)
            {
                string promptText = $"管理者 {admin.Username} (ID: {admin.Id}) の TOTP と登録済みパスキーをすべてリセットしますか？ [y/N]: ";
                await outWriter.WriteAsync(promptText);
                await outWriter.FlushAsync(ct);

                string answer = (confirmPrompt is not null
                    ? confirmPrompt(promptText)
                    : Console.ReadLine() ?? string.Empty).Trim();

                if (!string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(answer, "yes", StringComparison.OrdinalIgnoreCase))
                {
                    await outWriter.WriteLineAsync("操作をキャンセルしました。");
                    return 1;
                }
            }

            List<AdminWebAuthnCredentialEntity> existingPasskeys = await db.AdminWebAuthnCredentials
                .Where(c => c.AdminUserId == admin.Id)
                .ToListAsync(ct);
            int removedCount = existingPasskeys.Count;
            if (removedCount > 0)
            {
                db.AdminWebAuthnCredentials.RemoveRange(existingPasskeys);
            }

            string newSecret = totpService.GenerateSecretBase32();
            admin.TotpSecretEnc = newSecret;
            admin.TotpEnabled = true;
            admin.IsLocked = false;
            admin.LockedUntil = null;
            admin.FailedLoginCount = 0;
            await db.SaveChangesAsync(ct);

            string otpauthUri = TotpQrHelper.CreateOtpauthUri(admin.Username, newSecret);

            // Secret/URI must never be persisted to audit logs (security invariant #6)
            await audit.RecordAsync(
                new AuditLogEntryInput(
                    "CLI",
                    "console",
                    "127.0.0.1",
                    "CLI_RECOVERY",
                    $"admin:{admin.Username}",
                    "Success",
                    JsonSerializer.Serialize(new
                    {
                        subcommand = "reset-mfa",
                        adminId = admin.Id,
                        removedPasskeys = removedCount,
                    })),
                ct);

            await outWriter.WriteLineAsync($"管理者 '{admin.Username}' (ID: {admin.Id}) の MFA 設定をリセットしました（削除されたパスキー: {removedCount} 件、ロック状態も解除）。");
            await outWriter.WriteLineAsync($"新しい TOTP セットアップキー (Base32): {newSecret}");
            await outWriter.WriteLineAsync($"otpauth URI: {otpauthUri}");
            return 0;
        }

        await errWriter.WriteLineAsync($"サポートされていない操作です: {parsed.Mode}");
        return 1;
    }

    /// <summary>
    /// [FindAdminAsync] GUID またはユーザー名で管理者エンティティを検索します。
    /// </summary>
    /// <param name="db">DB コンテキスト。</param>
    /// <param name="userIdentifier">管理者 GUID 文字列またはユーザー名。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>一致した管理者エンティティ。存在しない場合は null。</returns>
    private static async Task<AdminUserEntity?> FindAdminAsync(VirtualFtpDbContext db, string userIdentifier, CancellationToken ct)
    {
        if (Guid.TryParse(userIdentifier, out Guid parsedId))
        {
            return await db.AdminUsers.FirstOrDefaultAsync(a => a.Id == parsedId || a.Username == userIdentifier, ct);
        }

        return await db.AdminUsers.FirstOrDefaultAsync(a => a.Username == userIdentifier, ct);
    }

    /// <summary>
    /// [ReadPasswordMasked] コンソールからエコーバックをマスク（<c>*</c>）しながらパスワードを 1 行読み取ります。
    /// </summary>
    /// <param name="prompt">表示するプロンプト文字列。</param>
    /// <param name="outWriter">出力先ライター。</param>
    /// <returns>入力された平文パスワード文字列。</returns>
    private static string ReadPasswordMasked(string prompt, TextWriter outWriter)
    {
        outWriter.Write(prompt);
        outWriter.Flush();

        if (Console.IsInputRedirected)
        {
            return Console.ReadLine() ?? string.Empty;
        }

        var sb = new StringBuilder();
        while (true)
        {
            ConsoleKeyInfo key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                outWriter.WriteLine();
                return sb.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (sb.Length > 0)
                {
                    sb.Length--;
                    outWriter.Write("\b \b");
                    outWriter.Flush();
                }

                continue;
            }

            if (!char.IsControl(key.KeyChar))
            {
                sb.Append(key.KeyChar);
                outWriter.Write('*');
                outWriter.Flush();
            }
        }
    }
}
