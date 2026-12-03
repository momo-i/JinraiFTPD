// ============================================================================
// ファイル名 : AdminRecoveryCli.cs
// 機能概要   : 全最高権限管理者ロック時における VirtualFTP.Host.exe CLI リカバリーサブコマンド（admin unlock / reset-password）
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
/// [AdminRecoveryCli] サーバーコンソールから管理者アカウントのロック解除およびパスワード再設定を行う CLI ハンドラです。
/// </summary>
public static class AdminRecoveryCli
{
    /// <summary>
    /// [IsAdminRecoveryCommand] コマンドライン引数が CLI リカバリーサブコマンド（<c>admin ...</c>）かどうかを判定します。
    /// </summary>
    /// <param name="args">プログラム起動引数。</param>
    /// <returns><c>admin</c> サブコマンド指定時は true。</returns>
    public static bool IsAdminRecoveryCommand(string[] args) =>
        args.Length > 0 && string.Equals(args[0], "admin", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// [ExecuteAsync] <c>admin unlock</c> または <c>admin reset-password</c> を実行し、処理結果の終了コードを返します。
    /// </summary>
    /// <param name="args">コマンドライン引数。</param>
    /// <param name="dbProvider">データベースプロバイダ種別。</param>
    /// <param name="connectionString">データベース接続文字列。</param>
    /// <param name="passwordPrompt">対話パスワード入力デリゲート（テスト用差し替え可）。</param>
    /// <param name="stdout">標準出力先。</param>
    /// <param name="stderr">標準エラー出力先。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>成功時は 0、引数不正・対象不在・入力エラー時は 1。</returns>
    public static async Task<int> ExecuteAsync(
        string[] args,
        DatabaseProvider dbProvider,
        string connectionString,
        Func<string, string>? passwordPrompt = null,
        TextWriter? stdout = null,
        TextWriter? stderr = null,
        CancellationToken ct = default)
    {
        TextWriter outWriter = stdout ?? Console.Out;
        TextWriter errWriter = stderr ?? Console.Error;

        if (!TryParseArgs(args, out string subcommand, out string userIdentifier, out string? parseError))
        {
            await errWriter.WriteLineAsync(parseError);
            await errWriter.WriteLineAsync("Usage:");
            await errWriter.WriteLineAsync("  VirtualFTP.Host.exe admin unlock --user <管理者IDまたはユーザー名>");
            await errWriter.WriteLineAsync("  VirtualFTP.Host.exe admin reset-password --user <管理者IDまたはユーザー名>");
            return 1;
        }

        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddVirtualFtpPersistence(new DatabaseOptions(dbProvider, connectionString));
        services.AddSingleton<PasswordHasher>();
        services.AddScoped<IAuditLogService, AuditLogService>();

        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
        await db.Database.EnsureCreatedAsync(ct);
        await db.EnsureSqliteWalModeAsync(ct);
        await db.EnsureSqliteSchemaColumnsAsync(ct);

        AdminUserEntity? admin = await FindAdminAsync(db, userIdentifier, ct);
        if (admin is null)
        {
            await errWriter.WriteLineAsync($"指定された管理者アカウント '{userIdentifier}' が見つかりません。");
            return 1;
        }

        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();

        if (subcommand == "unlock")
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

        var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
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

    /// <summary>
    /// [ExecuteWithContextAsync] 既存の DB コンテキストおよびサービス（統合テストのインメモリ SQLite 等）上で CLI リカバリーサブコマンドを実行します。
    /// </summary>
    /// <param name="args">コマンドライン引数。</param>
    /// <param name="db">構成済み DB コンテキスト。</param>
    /// <param name="hasher">パスワードハッシャー。</param>
    /// <param name="audit">監査ログサービス。</param>
    /// <param name="passwordPrompt">対話パスワード入力デリゲート。</param>
    /// <param name="stdout">標準出力先。</param>
    /// <param name="stderr">標準エラー出力先。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>成功時は 0、失敗時は 1。</returns>
    public static async Task<int> ExecuteWithContextAsync(
        string[] args,
        VirtualFtpDbContext db,
        PasswordHasher hasher,
        IAuditLogService audit,
        Func<string, string>? passwordPrompt = null,
        TextWriter? stdout = null,
        TextWriter? stderr = null,
        CancellationToken ct = default)
    {
        TextWriter outWriter = stdout ?? Console.Out;
        TextWriter errWriter = stderr ?? Console.Error;

        if (!TryParseArgs(args, out string subcommand, out string userIdentifier, out string? parseError))
        {
            await errWriter.WriteLineAsync(parseError);
            return 1;
        }

        AdminUserEntity? admin = await FindAdminAsync(db, userIdentifier, ct);
        if (admin is null)
        {
            await errWriter.WriteLineAsync($"指定された管理者アカウント '{userIdentifier}' が見つかりません。");
            return 1;
        }

        if (subcommand == "unlock")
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

            await outWriter.WriteLineAsync($"管理者 '{admin.Username}' (ID: {admin.Id}) のアカウントロックを解除しました。");
            return 0;
        }

        Func<string, string> readMasked = passwordPrompt ?? (prompt => ReadPasswordMasked(prompt, outWriter));
        string newPass1 = readMasked("新しいパスワード (12文字以上・英大/小/数字/記号のうち3種以上): ");
        string newPass2 = readMasked("新しいパスワード（確認用）: ");

        if (!string.Equals(newPass1, newPass2, StringComparison.Ordinal))
        {
            await errWriter.WriteLineAsync("入力されたパスワードが一致しません。");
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

        await outWriter.WriteLineAsync($"管理者 '{admin.Username}' (ID: {admin.Id}) のパスワードを再設定し、ロックを解除しました。");
        return 0;
    }

    private static bool TryParseArgs(
        string[] args,
        out string subcommand,
        out string userIdentifier,
        out string? errorMessage)
    {
        subcommand = string.Empty;
        userIdentifier = string.Empty;
        errorMessage = null;

        if (args.Length < 2 || !string.Equals(args[0], "admin", StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = "無効な CLI サブコマンドです。";
            return false;
        }

        string cmd = args[1].Trim().ToLowerInvariant();
        if (cmd is not ("unlock" or "reset-password"))
        {
            errorMessage = $"未知の admin サブコマンド '{args[1]}' です（unlock / reset-password のみ対応）。";
            return false;
        }

        subcommand = cmd;
        for (int i = 2; i < args.Length; i++)
        {
            string token = args[i];
            if (token.StartsWith("--password", StringComparison.OrdinalIgnoreCase)
                || token.StartsWith("--pass", StringComparison.OrdinalIgnoreCase)
                || string.Equals(token, "-p", StringComparison.OrdinalIgnoreCase)
                || token.StartsWith("-p=", StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = "セキュリティ保護のため、コマンドライン引数で平文パスワードを渡すことは禁止されています。対話プロンプトから入力してください。";
                return false;
            }

            if (string.Equals(token, "--user", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                userIdentifier = args[++i].Trim();
                continue;
            }

            if (token.StartsWith("--user=", StringComparison.OrdinalIgnoreCase))
            {
                userIdentifier = token["--user=".Length..].Trim();
            }
        }

        if (string.IsNullOrWhiteSpace(userIdentifier))
        {
            errorMessage = "--user <管理者IDまたはユーザー名> を指定してください。";
            return false;
        }

        return true;
    }

    private static async Task<AdminUserEntity?> FindAdminAsync(VirtualFtpDbContext db, string userIdentifier, CancellationToken ct)
    {
        if (Guid.TryParse(userIdentifier, out Guid parsedId))
        {
            return await db.AdminUsers.FirstOrDefaultAsync(a => a.Id == parsedId || a.Username == userIdentifier, ct);
        }

        return await db.AdminUsers.FirstOrDefaultAsync(a => a.Username == userIdentifier, ct);
    }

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

