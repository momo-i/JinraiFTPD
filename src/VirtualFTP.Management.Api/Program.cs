// ============================================================================
// ファイル名 : Program.cs
// 機能概要   : VirtualFTP 管理 API スタンドアロンホストの起動エントリポイントおよび DB・ミドルウェア初期化処理
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-26
// ============================================================================

using Microsoft.EntityFrameworkCore;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Management.Api;
using VirtualFTP.Management.Api.Endpoints;
using VirtualFTP.Management.Api.Security;

var builder = WebApplication.CreateBuilder(args);

string connStr = builder.Configuration["Database:ConnectionString"] ?? "Data Source=data/virtualftp.db";
builder.Services.AddVirtualFtpPersistence(new DatabaseOptions(DatabaseProvider.Sqlite, connStr));
builder.Services.AddVirtualFtpManagementApi();

var app = builder.Build();

using (IServiceScope scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
    await db.Database.EnsureCreatedAsync();
    await db.EnsureSqliteWalModeAsync();
    await db.EnsureSqliteSchemaColumnsAsync();

    var settingRow = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == "ftp.settings");
    if (settingRow is not null)
    {
        var snapshot = ManagementResourceEndpoints.BuildRuntimeSnapshot(settingRow.Value, settingRow.Generation);
        scope.ServiceProvider.GetRequiredService<ManagementSessionService>().ConfigureSessionTimeout(snapshot.AdminSessionTimeoutSeconds);
    }
}

app.UseVirtualFtpManagementApi();

await app.RunAsync();

/// <summary>
/// [Program] WebApplicationFactory 等の統合テストから参照されるエントリポイント部分クラスです。
/// </summary>
public sealed partial class Program;
