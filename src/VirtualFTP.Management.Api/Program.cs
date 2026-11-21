using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Management.Api;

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
}

app.UseVirtualFtpManagementApi();

await app.RunAsync();

public sealed partial class Program;
