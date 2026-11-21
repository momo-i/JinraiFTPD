using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace VirtualFTP.Infrastructure.Persistence;

public enum DatabaseProvider
{
    Sqlite = 0,
    PostgreSQL = 1,
}

public sealed record DatabaseOptions(
    DatabaseProvider Provider = DatabaseProvider.Sqlite,
    string ConnectionString = "Data Source=data/virtualftp.db");

public static class PersistenceServiceCollectionExtensions
{
    public static IServiceCollection AddVirtualFtpPersistence(
        this IServiceCollection services,
        DatabaseOptions options)
    {
        services.AddDbContext<VirtualFtpDbContext>(db =>
        {
            switch (options.Provider)
            {
                case DatabaseProvider.Sqlite:
                    db.UseSqlite(options.ConnectionString);
                    break;
                case DatabaseProvider.PostgreSQL:
                    db.UseNpgsql(options.ConnectionString);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(options), options.Provider, "Unsupported database provider.");
            }
        });

        return services;
    }
}

