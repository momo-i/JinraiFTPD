// ============================================================================
// ファイル名 : PersistenceServiceCollectionExtensions.cs
// 機能概要   : EF Core データベースプロバイダ設定と DI コンテナ登録用拡張メソッドを提供
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace JinraiFTPD.Infrastructure.Persistence;

/// <summary>
/// 永続化層で使用するデータベースエンジンの種別を表します。
/// </summary>
public enum DatabaseProvider
{
    Sqlite = 0,
    PostgreSQL = 1,
}

/// <summary>
/// [DatabaseOptions] データベース接続プロバイダおよび接続文字列を保持する設定レコードです。
/// </summary>
/// <param name="Provider">使用するデータベースプロバイダ種別。</param>
/// <param name="ConnectionString">データベースへの接続文字列。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
public sealed record DatabaseOptions(
    DatabaseProvider Provider = DatabaseProvider.Sqlite,
    string ConnectionString = "Data Source=data/jinraiftpd.db");

/// <summary>
/// <see cref="IServiceCollection"/> に対して JinraiFTPD の永続化サービスを登録する拡張メソッド群です。
/// </summary>
public static class PersistenceServiceCollectionExtensions
{
    /// <summary>
    /// [AddJinraiFtpdPersistence] 指定された <see cref="DatabaseOptions"/> に基づいて <see cref="JinraiFtpdDbContext"/> を DI コンテナへ登録します。
    /// </summary>
    /// <param name="services">サービス登録先の <see cref="IServiceCollection"/>。</param>
    /// <param name="options">データベースプロバイダと接続文字列の設定。</param>
    /// <returns>登録後の <see cref="IServiceCollection"/>。</returns>
    /// <remarks>
    /// 注意点：未定義の <see cref="DatabaseProvider"/> が指定された場合は <see cref="ArgumentOutOfRangeException"/> をスローします。
    /// </remarks>
    public static IServiceCollection AddJinraiFtpdPersistence(
        this IServiceCollection services,
        DatabaseOptions options)
    {
        services.AddDbContext<JinraiFtpdDbContext>(db =>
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

