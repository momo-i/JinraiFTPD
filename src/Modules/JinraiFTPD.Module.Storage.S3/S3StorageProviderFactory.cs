// ============================================================================
// ファイル名 : S3StorageProviderFactory.cs
// 機能概要   : S3 互換ストレージマウントの検証・生成・マスキングを担う IStorageProviderFactory 実装を提供します。
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

using JinraiFTPD.Storage.Abstractions;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Module.Storage.S3;

/// <summary>
/// [S3StorageProviderFactory] <c>S3</c> プロバイダ種別に対して構成検証・マスク・<see cref="S3StorageProvider"/> 生成を提供するファクトリクラスです。
/// </summary>
public sealed class S3StorageProviderFactory : IStorageProviderFactory, IDisposable
{
    /// <summary>S3 互換ストレージのプロバイダ種別識別子。</summary>
    public const string S3ProviderType = "S3";

    private readonly S3ModuleOptions _moduleOptions;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly TimeProvider _timeProvider;
    private readonly ILoggerFactory? _loggerFactory;

    /// <summary>
    /// [S3StorageProviderFactory] モジュールオプションおよび共有 HTTP クライアント設定でファクトリを初期化します。
    /// </summary>
    /// <param name="moduleOptions">S3 モジュール既定設定オプション。</param>
    /// <param name="httpClient">テスト等で外部から差し替える場合の <see cref="HttpClient"/>（省略時は共有ソケットプール付きクライアントを内部生成）。</param>
    /// <param name="timeProvider">署名時刻取得用プロバイダ（省略時はシステム時刻）。</param>
    /// <param name="loggerFactory">診断ロガーファクトリ（任意）。</param>
    public S3StorageProviderFactory(
        S3ModuleOptions? moduleOptions = null,
        HttpClient? httpClient = null,
        TimeProvider? timeProvider = null,
        ILoggerFactory? loggerFactory = null)
    {
        _moduleOptions = moduleOptions ?? new S3ModuleOptions();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _loggerFactory = loggerFactory;

        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            var handler = new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                AllowAutoRedirect = false,
            };
            _httpClient = new HttpClient(handler, disposeHandler: true)
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };
            _ownsHttpClient = true;
        }
    }

    /// <inheritdoc />
    public string ProviderType => S3ProviderType;

    /// <inheritdoc />
    public string DisplayName => "S3 互換ストレージ (AWS S3 / MinIO / R2)";

    /// <inheritdoc />
    public string Description => "AWS S3 / MinIO / Cloudflare R2 等の S3 互換オブジェクトストレージを VFS マウントバックエンドとして接続します。";

    /// <inheritdoc />
    public bool SupportsMultiplePaths => false;

    /// <inheritdoc />
    public StorageConfigValidationResult ValidateConfig(string rootPathOrConfig)
    {
        S3MountConfigParser.TryParseAndResolve(rootPathOrConfig, _moduleOptions, out _, out StorageConfigValidationResult validation);
        return validation;
    }

    /// <inheritdoc />
    public IStorageProvider Create(StorageMountContext mountContext)
    {
        ArgumentNullException.ThrowIfNull(mountContext);

        if (!S3MountConfigParser.TryParseAndResolve(
            mountContext.RootPathOrConfig,
            _moduleOptions,
            out S3ResolvedMountConfig? resolved,
            out StorageConfigValidationResult validation) || resolved is null)
        {
            string message = validation.Errors.Count > 0
                ? string.Join(" / ", validation.Errors)
                : "S3 マウント構成が不正です。";
            throw new InvalidOperationException(message);
        }

        return new S3StorageProvider(
            resolved,
            _moduleOptions,
            _httpClient,
            mountContext.StagingDirectory,
            _timeProvider,
            _loggerFactory?.CreateLogger<S3StorageProvider>());
    }

    /// <inheritdoc />
    public string MaskConfigForDisplay(string rootPathOrConfig) =>
        S3MountConfigParser.MaskConfigForDisplay(rootPathOrConfig);

    /// <inheritdoc />
    public string MergeMaskedConfig(string incomingConfig, string? existingConfig) =>
        S3MountConfigParser.MergeMaskedConfig(incomingConfig, existingConfig);

    /// <summary>
    /// [Dispose] ファクトリが所有する内部 <see cref="HttpClient"/> を破棄します。
    /// </summary>
    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}

