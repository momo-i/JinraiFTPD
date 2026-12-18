// ============================================================================
// ファイル名 : StorageProviderContracts.cs
// 機能概要   : 外部モジュールからストレージプロバイダを登録・検証・生成するための契約型およびレジストリインターフェースを定義します。
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

namespace JinraiFTPD.Storage.Abstractions;

/// <summary>
/// [StorageProviderDescriptor] 管理 API および UI 向けに利用可能なストレージプロバイダの概要情報を表すレコードです。
/// </summary>
/// <param name="ProviderType">大文字・小文字を区別しないプロバイダ種別識別子（例：<c>Local</c>, <c>S3</c>）。</param>
/// <param name="DisplayName">管理画面表示用の日本語名称。</param>
/// <param name="Description">プロバイダの機能概要説明。</param>
/// <param name="SupportsMultiplePaths">セミコロン区切りの複数パス指定（ユニオン VFS）に対応するかどうか。</param>
public sealed record StorageProviderDescriptor(
    string ProviderType,
    string DisplayName,
    string Description,
    bool SupportsMultiplePaths);

/// <summary>
/// [StorageMountContext] ストレージプロバイダファクトリへ渡される単一マウントの構成コンテキストです。
/// </summary>
/// <param name="MountId">マウントの一意識別子。</param>
/// <param name="VirtualPath">マウント先の正規化済み仮想パス。</param>
/// <param name="ProviderType">プロバイダ種別識別子。</param>
/// <param name="RootPathOrConfig">マウント設定文字列（ローカルパスまたはプロバイダ固有 JSON 等）。</param>
/// <param name="IsReadOnly">読み取り専用マウントかどうか。</param>
/// <param name="IsEnabled">有効なマウントかどうか。</param>
/// <param name="StagingDirectory">リモートプロバイダが一時ステージングファイル配置に使用するローカル作業ディレクトリ（任意）。</param>
public sealed record StorageMountContext(
    Guid MountId,
    string VirtualPath,
    string ProviderType,
    string RootPathOrConfig,
    bool IsReadOnly,
    bool IsEnabled,
    string? StagingDirectory = null);

/// <summary>
/// [StorageConfigValidationResult] マウント構成文字列の検証結果を表すレコードです。
/// </summary>
/// <param name="IsValid">設定が妥当である場合は <see langword="true"/>。</param>
/// <param name="Errors">検証エラー発生時のエラーメッセージ一覧。</param>
public sealed record StorageConfigValidationResult(
    bool IsValid,
    IReadOnlyList<string> Errors)
{
    /// <summary>
    /// [Success] 検証成功を表す結果を生成します。
    /// </summary>
    public static StorageConfigValidationResult Success() => new(true, Array.Empty<string>());

    /// <summary>
    /// [Failure] 検証失敗を表す結果を生成します。
    /// </summary>
    /// <param name="errors">失敗理由メッセージ配列。</param>
    public static StorageConfigValidationResult Failure(params string[] errors) =>
        new(false, errors.Where(e => !string.IsNullOrWhiteSpace(e)).ToArray());
}

/// <summary>
/// [StorageConnectionTestResult] マウント先の接続・権限疎通テスト結果を表すレコードです。
/// </summary>
/// <param name="Success">接続テストに成功した場合は <see langword="true"/>。</param>
/// <param name="Message">管理 UI 表示用の結果メッセージ。</param>
public sealed record StorageConnectionTestResult(bool Success, string Message)
{
    /// <summary>
    /// [Ok] 接続テスト成功結果を生成します。
    /// </summary>
    /// <param name="message">成功メッセージ。</param>
    public static StorageConnectionTestResult Ok(string message) => new(true, message);

    /// <summary>
    /// [Fail] 接続テスト失敗結果を生成します。
    /// </summary>
    /// <param name="message">失敗メッセージ。</param>
    public static StorageConnectionTestResult Fail(string message) => new(false, message);
}

/// <summary>
/// [ILocalPathStorageProvider] ローカルディスク上の安全なハンドル走査と直接ルートパスを提供するローカル専用ストレージプロバイダ契約です。
/// </summary>
public interface ILocalPathStorageProvider : IStorageProvider
{
    /// <summary>マウントルートとなるローカルファイルシステムの絶対パスを取得します。</summary>
    string MountRootPath { get; }
}

/// <summary>
/// [IStorageProviderFactory] 外部モジュールや組み込み実装からストレージプロバイダインスタンスを生成・検証するファクトリ契約です。
/// </summary>
public interface IStorageProviderFactory
{
    /// <summary>大文字・小文字を区別しない一意のプロバイダ種別識別子を取得します（例：<c>Local</c>, <c>S3</c>）。</summary>
    string ProviderType { get; }

    /// <summary>管理画面表示用のプロバイダ名を取得します。</summary>
    string DisplayName { get; }

    /// <summary>プロバイダの説明文を取得します。</summary>
    string Description { get; }

    /// <summary>セミコロン区切りの複数パス指定（ユニオン VFS）に対応するかどうかを取得します。</summary>
    bool SupportsMultiplePaths { get; }

    /// <summary>
    /// [Descriptor] このファクトリが提供する <see cref="StorageProviderDescriptor"/> を取得します。
    /// </summary>
    StorageProviderDescriptor Descriptor => new(ProviderType, DisplayName, Description, SupportsMultiplePaths);

    /// <summary>
    /// [ValidateConfig] 指定されたルートパスまたは構成文字列（JSON 等）の妥当性を検証します。
    /// </summary>
    /// <param name="rootPathOrConfig">検証対象の構成文字列。</param>
    /// <returns>検証結果を表す <see cref="StorageConfigValidationResult"/>。</returns>
    StorageConfigValidationResult ValidateConfig(string rootPathOrConfig);

    /// <summary>
    /// [Create] 指定されたマウントコンテキストから <see cref="IStorageProvider"/> インスタンスを生成します。
    /// </summary>
    /// <param name="mountContext">マウント構成情報。</param>
    /// <returns>生成された <see cref="IStorageProvider"/>。</returns>
    IStorageProvider Create(StorageMountContext mountContext);

    /// <summary>
    /// [MaskConfigForDisplay] 構成文字列に含まれるシークレットやアクセスキー等を <c>********</c> にマスクした表示用文字列を返します。
    /// </summary>
    /// <param name="rootPathOrConfig">元の構成文字列。</param>
    /// <returns>マスク済みの表示・監査ログ用構成文字列。</returns>
    string MaskConfigForDisplay(string rootPathOrConfig);

    /// <summary>
    /// [MergeMaskedConfig] クライアントから送信されたマスク済み構成（<c>********</c> を含む）へ、既存の保存済みシークレット値を安全にマージします。
    /// </summary>
    /// <param name="incomingConfig">クライアントから送信された構成文字列。</param>
    /// <param name="existingConfig">DB 等に保存されている既存の生構成文字列（存在しない場合は <see langword="null"/>）。</param>
    /// <returns>既定シークレットが保持・マージされた構成文字列。</returns>
    string MergeMaskedConfig(string incomingConfig, string? existingConfig) => incomingConfig;

    /// <summary>
    /// [TestConnectionAsync] 指定されたマウント構成に対して接続・認証・到達性の疎通テストを非同期で実行します。
    /// </summary>
    /// <param name="mountContext">テスト対象のマウント構成コンテキスト。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>疎通テスト結果を表す <see cref="StorageConnectionTestResult"/>。</returns>
    async Task<StorageConnectionTestResult> TestConnectionAsync(
        StorageMountContext mountContext,
        CancellationToken ct = default)
    {
        StorageConfigValidationResult validation = ValidateConfig(mountContext.RootPathOrConfig);
        if (!validation.IsValid)
        {
            string msg = validation.Errors.Count > 0
                ? string.Join(" / ", validation.Errors)
                : "構成設定が不正です。";
            return StorageConnectionTestResult.Fail(msg);
        }

        IStorageProvider provider = Create(mountContext);
        try
        {
            return await provider.TestConnectionAsync(ct);
        }
        finally
        {
            if (provider is IAsyncDisposable asyncDisposable)
            {
                await asyncDisposable.DisposeAsync();
            }
            else if (provider is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }
}

/// <summary>
/// [IStorageProviderRegistry] DI コンテナへ登録されたすべての <see cref="IStorageProviderFactory"/> を集約・解決するレジストリ契約です。
/// </summary>
public interface IStorageProviderRegistry
{
    /// <summary>
    /// [TryGetFactory] 指定されたプロバイダ種別に対応するファクトリを解決します。未指定または空白の場合は既定プロバイダ（<c>Local</c>）として扱います。
    /// </summary>
    /// <param name="providerType">解決対象のプロバイダ種別（大文字・小文字区別なし）。</param>
    /// <param name="factory">見つかった場合は対応する <see cref="IStorageProviderFactory"/>。</param>
    /// <returns>登録済みファクトリが見つかった場合は <see langword="true"/>。</returns>
    bool TryGetFactory(string? providerType, out IStorageProviderFactory? factory);

    /// <summary>
    /// [GetRegisteredProviders] 利用可能なすべてのストレージプロバイダ概要一覧を取得します。
    /// </summary>
    /// <returns><see cref="StorageProviderDescriptor"/> の読み取り専用リスト。</returns>
    IReadOnlyList<StorageProviderDescriptor> GetRegisteredProviders();
}

