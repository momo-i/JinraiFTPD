// ============================================================================
// ファイル名 : S3StorageProvider.cs
// 機能概要   : AWS S3 / MinIO / Cloudflare R2 等の S3 互換ストレージ向け REST API クライアント兼 IStorageProvider 実装
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml.Linq;
using JinraiFTPD.Core;
using JinraiFTPD.Storage.Abstractions;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Module.Storage.S3;

/// <summary>
/// [S3StorageProvider] 純粋 .NET 10 <see cref="HttpClient"/> と <see cref="AwsSigV4Signer"/> を用いて S3 互換オブジェクトストレージを操作する <see cref="IStorageProvider"/> 実装です。
/// </summary>
public sealed class S3StorageProvider : RemoteStorageProviderBase
{
    private readonly S3ResolvedMountConfig _config;
    private readonly S3ModuleOptions _moduleOptions;
    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger? _logger;

    /// <summary>
    /// [S3StorageProvider] 解決済みマウント構成・モジュールオプション・HTTP クライアントを用いてインスタンスを初期化します。
    /// </summary>
    public S3StorageProvider(
        S3ResolvedMountConfig config,
        S3ModuleOptions moduleOptions,
        HttpClient httpClient,
        string? stagingDirectory = null,
        TimeProvider? timeProvider = null,
        ILogger? logger = null)
        : base(stagingDirectory)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _moduleOptions = moduleOptions ?? throw new ArgumentNullException(nameof(moduleOptions));
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger;
    }

    /// <inheritdoc />
    public override string ProviderName => S3StorageProviderFactory.S3ProviderType;

    /// <inheritdoc />
    public override StorageCapabilities Capabilities { get; } = new(
        SupportsAtomicRename: false,
        SupportsAppend: true,
        SupportsRandomWriteResume: true,
        SupportsPosixPermissions: false,
        SupportsDirectLocalPath: false,
        SupportsDirectoryCreation: true,
        SupportsRename: true,
        IsReadOnly: false);

    /// <inheritdoc />
    public override async Task<VfsResult<StorageEntryInfo>> GetEntryAsync(string relativePath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (!TryNormalizeValidRelativePath(relativePath, allowRoot: true, out string normRel))
        {
            return VfsResult<StorageEntryInfo>.Failure(ErrorCode.PathInvalid, "Invalid relative path.");
        }

        if (string.IsNullOrEmpty(normRel))
        {
            return VfsResult<StorageEntryInfo>.Success(
                new StorageEntryInfo(string.Empty, string.Empty, IsDirectory: true, SizeBytes: 0, _timeProvider.GetUtcNow()));
        }

        string objectKey = ResolveObjectKey(normRel);
        string leafName = ExtractLeafName(normRel);

        using HttpRequestMessage headReq = CreateSignedRequest(
            HttpMethod.Head,
            objectKey: objectKey,
            ensureTrailingSlash: false,
            queryParams: null,
            payloadHashHex: AwsSigV4Signer.EmptyPayloadHash);

        using HttpResponseMessage headResp = await SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (headResp.IsSuccessStatusCode)
        {
            long size = headResp.Content.Headers.ContentLength ?? 0;
            DateTimeOffset modified = headResp.Content.Headers.LastModified ?? _timeProvider.GetUtcNow();
            return VfsResult<StorageEntryInfo>.Success(
                new StorageEntryInfo(leafName, normRel, IsDirectory: false, size, modified));
        }

        if (headResp.StatusCode != HttpStatusCode.NotFound)
        {
            return MapHttpFailure<StorageEntryInfo>(headResp.StatusCode, "HEAD", await ReadSafeBodyAsync(headResp, ct).ConfigureAwait(false));
        }

        string dirPrefix = objectKey + "/";
        VfsResult<S3ListPage> listRes = await ListObjectsV2PageAsync(dirPrefix, delimiter: null, maxKeys: 1, continuationToken: null, ct).ConfigureAwait(false);
        if (!listRes.IsSuccess || listRes.Value is null)
        {
            return VfsResult<StorageEntryInfo>.Failure(listRes.ErrorCode, listRes.DebugMessage);
        }

        if (listRes.Value.Objects.Count > 0 || listRes.Value.CommonPrefixes.Count > 0)
        {
            DateTimeOffset modified = listRes.Value.Objects.Count > 0
                ? listRes.Value.Objects[0].LastModifiedUtc
                : _timeProvider.GetUtcNow();
            return VfsResult<StorageEntryInfo>.Success(
                new StorageEntryInfo(leafName, normRel, IsDirectory: true, SizeBytes: 0, modified));
        }

        return VfsResult<StorageEntryInfo>.Failure(ErrorCode.PathNotFound, "Entry not found.");
    }

    /// <inheritdoc />
    public override async IAsyncEnumerable<StorageEntryInfo> ListDirectoryAsync(
        string relativePath,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (!TryNormalizeValidRelativePath(relativePath, allowRoot: true, out string normDir))
        {
            yield break;
        }

        string resolvedPrefix = ResolveObjectKey(normDir);
        string dirPrefix = string.IsNullOrEmpty(resolvedPrefix) ? string.Empty : resolvedPrefix + "/";
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        string? continuationToken = null;

        do
        {
            ct.ThrowIfCancellationRequested();
            VfsResult<S3ListPage> pageResult = await ListObjectsV2PageAsync(
                dirPrefix,
                delimiter: "/",
                maxKeys: null,
                continuationToken,
                ct).ConfigureAwait(false);

            if (!pageResult.IsSuccess || pageResult.Value is null)
            {
                _logger?.LogWarning(
                    "S3 ListDirectoryAsync stopped for prefix '{Prefix}' ({ErrorCode}: {Debug}).",
                    dirPrefix,
                    pageResult.ErrorCode,
                    pageResult.DebugMessage);
                yield break;
            }

            foreach (string commonPrefix in pageResult.Value.CommonPrefixes)
            {
                if (!commonPrefix.StartsWith(dirPrefix, StringComparison.Ordinal))
                {
                    continue;
                }

                string sub = commonPrefix[dirPrefix.Length..].TrimEnd('/');
                if (string.IsNullOrEmpty(sub) || sub.Contains('/') || !seenNames.Add(sub))
                {
                    continue;
                }

                string entryRel = string.IsNullOrEmpty(normDir) ? sub : $"{normDir}/{sub}";
                yield return new StorageEntryInfo(sub, entryRel, IsDirectory: true, SizeBytes: 0, _timeProvider.GetUtcNow());
            }

            foreach (S3ObjectSummary obj in pageResult.Value.Objects)
            {
                if (!obj.Key.StartsWith(dirPrefix, StringComparison.Ordinal))
                {
                    continue;
                }

                // 現在ディレクトリ自身の 0 バイトマーカーおよび配下オブジェクトは除外
                if (string.Equals(obj.Key, dirPrefix, StringComparison.Ordinal) || obj.Key.EndsWith('/'))
                {
                    continue;
                }

                string leaf = obj.Key[dirPrefix.Length..];
                if (string.IsNullOrEmpty(leaf) || leaf.Contains('/') || !seenNames.Add(leaf))
                {
                    continue;
                }

                string entryRel = string.IsNullOrEmpty(normDir) ? leaf : $"{normDir}/{leaf}";
                yield return new StorageEntryInfo(leaf, entryRel, IsDirectory: false, obj.SizeBytes, obj.LastModifiedUtc);
            }

            continuationToken = pageResult.Value.IsTruncated ? pageResult.Value.NextContinuationToken : null;
        }
        while (!string.IsNullOrEmpty(continuationToken));
    }

    /// <inheritdoc />
    public override async Task<VfsResult<StorageEntryInfo>> CreateDirectoryAsync(string relativePath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (!TryNormalizeValidRelativePath(relativePath, allowRoot: false, out string normRel))
        {
            return VfsResult<StorageEntryInfo>.Failure(ErrorCode.PathInvalid, "Invalid directory path.");
        }

        string objectKey = ResolveObjectKey(normRel);
        using HttpRequestMessage putReq = CreateSignedRequest(
            HttpMethod.Put,
            objectKey: objectKey,
            ensureTrailingSlash: true,
            queryParams: null,
            payloadHashHex: AwsSigV4Signer.EmptyPayloadHash);
        putReq.Content = new ByteArrayContent(Array.Empty<byte>());

        using HttpResponseMessage resp = await SendAsync(putReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return MapHttpFailure<StorageEntryInfo>(resp.StatusCode, "PUT directory marker", await ReadSafeBodyAsync(resp, ct).ConfigureAwait(false));
        }

        return VfsResult<StorageEntryInfo>.Success(
            new StorageEntryInfo(ExtractLeafName(normRel), normRel, IsDirectory: true, SizeBytes: 0, _timeProvider.GetUtcNow()));
    }

    /// <inheritdoc />
    protected override async Task<VfsResult> DeleteRemoteEntryAsync(string relativePath, bool directoryOnly, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (!TryNormalizeValidRelativePath(relativePath, allowRoot: false, out string normRel))
        {
            return VfsResult.Failure(ErrorCode.PathInvalid, "Invalid path.");
        }

        string objectKey = ResolveObjectKey(normRel);
        if (directoryOnly)
        {
            string dirPrefix = objectKey + "/";
            VfsResult<S3ListPage> listRes = await ListObjectsV2PageAsync(dirPrefix, delimiter: null, maxKeys: 2, continuationToken: null, ct).ConfigureAwait(false);
            if (!listRes.IsSuccess || listRes.Value is null)
            {
                return VfsResult.Failure(listRes.ErrorCode, listRes.DebugMessage);
            }

            if (listRes.Value.Objects.Count == 0 && listRes.Value.CommonPrefixes.Count == 0)
            {
                using HttpRequestMessage fileProbe = CreateSignedRequest(
                    HttpMethod.Head,
                    objectKey,
                    ensureTrailingSlash: false,
                    queryParams: null,
                    AwsSigV4Signer.EmptyPayloadHash);
                using HttpResponseMessage probeResp = await SendAsync(fileProbe, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (probeResp.IsSuccessStatusCode)
                {
                    return VfsResult.Failure(ErrorCode.PathConflict, "Target is a file.");
                }

                return VfsResult.Failure(ErrorCode.PathNotFound, "Directory not found.");
            }

            bool hasNonMarkerChild = listRes.Value.CommonPrefixes.Count > 0 ||
                listRes.Value.Objects.Any(o => !string.Equals(o.Key, dirPrefix, StringComparison.Ordinal));
            if (hasNonMarkerChild)
            {
                return VfsResult.Failure(ErrorCode.PathConflict, "Directory is not empty.");
            }

            return await DeleteSingleObjectAsync(objectKey, ensureTrailingSlash: true, ct).ConfigureAwait(false);
        }

        using HttpRequestMessage headReq = CreateSignedRequest(
            HttpMethod.Head,
            objectKey,
            ensureTrailingSlash: false,
            queryParams: null,
            AwsSigV4Signer.EmptyPayloadHash);
        using HttpResponseMessage headResp = await SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (headResp.StatusCode == HttpStatusCode.NotFound)
        {
            return VfsResult.Failure(ErrorCode.PathNotFound, "Entry not found.");
        }

        if (!headResp.IsSuccessStatusCode)
        {
            return MapHttpFailure(headResp.StatusCode, "HEAD before DELETE", await ReadSafeBodyAsync(headResp, ct).ConfigureAwait(false));
        }

        return await DeleteSingleObjectAsync(objectKey, ensureTrailingSlash: false, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public override async Task<VfsResult<StorageEntryInfo>> MoveEntryAsync(
        string sourceRelativePath,
        string destinationRelativePath,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (!TryNormalizeValidRelativePath(sourceRelativePath, allowRoot: false, out string normSrc) ||
            !TryNormalizeValidRelativePath(destinationRelativePath, allowRoot: false, out string normDst))
        {
            return VfsResult<StorageEntryInfo>.Failure(ErrorCode.PathInvalid, "Invalid source or destination path.");
        }

        if (string.Equals(normSrc, normDst, StringComparison.Ordinal))
        {
            return VfsResult<StorageEntryInfo>.Failure(ErrorCode.PathConflict, "Source and destination paths are identical.");
        }

        VfsResult<StorageEntryInfo> srcProbe = await GetEntryAsync(normSrc, ct).ConfigureAwait(false);
        if (!srcProbe.IsSuccess || srcProbe.Value is null)
        {
            return VfsResult<StorageEntryInfo>.Failure(srcProbe.ErrorCode, srcProbe.DebugMessage);
        }

        VfsResult<StorageEntryInfo> dstProbe = await GetEntryAsync(normDst, ct).ConfigureAwait(false);
        if (dstProbe.IsSuccess)
        {
            return VfsResult<StorageEntryInfo>.Failure(ErrorCode.PathConflict, "Destination already exists.");
        }

        string srcKey = ResolveObjectKey(normSrc);
        string dstKey = ResolveObjectKey(normDst);

        if (!srcProbe.Value.IsDirectory)
        {
            VfsResult copyRes = await CopyObjectAsync(srcKey, dstKey, ct).ConfigureAwait(false);
            if (!copyRes.IsSuccess)
            {
                return VfsResult<StorageEntryInfo>.Failure(copyRes.ErrorCode, copyRes.DebugMessage);
            }

            VfsResult deleteRes = await DeleteSingleObjectAsync(srcKey, ensureTrailingSlash: false, ct).ConfigureAwait(false);
            if (!deleteRes.IsSuccess)
            {
                return VfsResult<StorageEntryInfo>.Failure(deleteRes.ErrorCode, deleteRes.DebugMessage);
            }

            return VfsResult<StorageEntryInfo>.Success(
                new StorageEntryInfo(
                    ExtractLeafName(normDst),
                    normDst,
                    IsDirectory: false,
                    srcProbe.Value.SizeBytes,
                    _timeProvider.GetUtcNow()));
        }

        string srcDirPrefix = srcKey + "/";
        string dstDirPrefix = dstKey + "/";
        int maxRename = _moduleOptions.GetEffectiveMaxRenameObjects();
        var sourceKeys = new List<string>();
        string? continuationToken = null;

        do
        {
            VfsResult<S3ListPage> page = await ListObjectsV2PageAsync(srcDirPrefix, delimiter: null, maxKeys: null, continuationToken, ct).ConfigureAwait(false);
            if (!page.IsSuccess || page.Value is null)
            {
                return VfsResult<StorageEntryInfo>.Failure(page.ErrorCode, page.DebugMessage);
            }

            foreach (S3ObjectSummary obj in page.Value.Objects)
            {
                sourceKeys.Add(obj.Key);
                if (sourceKeys.Count > maxRename)
                {
                    return VfsResult<StorageEntryInfo>.Failure(
                        ErrorCode.AccessDenied,
                        $"ディレクトリ内のオブジェクト数が上限({maxRename} 件)を超えているためリネームできません。");
                }
            }

            continuationToken = page.Value.IsTruncated ? page.Value.NextContinuationToken : null;
        }
        while (!string.IsNullOrEmpty(continuationToken));

        foreach (string key in sourceKeys)
        {
            if (!key.StartsWith(srcDirPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            string suffix = key[srcDirPrefix.Length..];
            string targetKey = dstDirPrefix + suffix;
            VfsResult copyRes = await CopyObjectAsync(key, targetKey, ct).ConfigureAwait(false);
            if (!copyRes.IsSuccess)
            {
                return VfsResult<StorageEntryInfo>.Failure(copyRes.ErrorCode, copyRes.DebugMessage);
            }
        }

        foreach (string key in sourceKeys)
        {
            VfsResult delRes = await DeleteSingleObjectAsync(key, ensureTrailingSlash: false, ct).ConfigureAwait(false);
            if (!delRes.IsSuccess)
            {
                return VfsResult<StorageEntryInfo>.Failure(delRes.ErrorCode, delRes.DebugMessage);
            }
        }

        return VfsResult<StorageEntryInfo>.Success(
            new StorageEntryInfo(ExtractLeafName(normDst), normDst, IsDirectory: true, SizeBytes: 0, _timeProvider.GetUtcNow()));
    }

    /// <inheritdoc />
    public override async Task<VfsResult> DownloadToFileAsync(
        string relativePath,
        string destinationLocalPath,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (!TryNormalizeValidRelativePath(relativePath, allowRoot: false, out string normRel))
        {
            return VfsResult.Failure(ErrorCode.PathInvalid, "Invalid relative path.");
        }

        string objectKey = ResolveObjectKey(normRel);
        using HttpRequestMessage req = CreateSignedRequest(
            HttpMethod.Get,
            objectKey: objectKey,
            ensureTrailingSlash: false,
            queryParams: null,
            payloadHashHex: AwsSigV4Signer.EmptyPayloadHash);

        using HttpResponseMessage resp = await SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return MapHttpFailure(resp.StatusCode, "GET object", await ReadSafeBodyAsync(resp, ct).ConfigureAwait(false));
        }

        bool succeeded = false;
        try
        {
            string? dir = Path.GetDirectoryName(destinationLocalPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            await using var fs = new FileStream(
                destinationLocalPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 131_072,
                useAsync: true);

            await resp.Content.CopyToAsync(fs, ct).ConfigureAwait(false);
            await fs.FlushAsync(ct).ConfigureAwait(false);
            succeeded = true;
            return VfsResult.Success();
        }
        finally
        {
            if (!succeeded)
            {
                try
                {
                    if (File.Exists(destinationLocalPath))
                    {
                        File.Delete(destinationLocalPath);
                    }
                }
                catch
                {
                    // Best-effort partial file cleanup
                }
            }
        }
    }

    /// <inheritdoc />
    public override async Task<VfsResult<StorageEntryInfo>> UploadFromFileAsync(
        string relativePath,
        string sourceLocalPath,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (!TryNormalizeValidRelativePath(relativePath, allowRoot: false, out string normRel))
        {
            return VfsResult<StorageEntryInfo>.Failure(ErrorCode.PathInvalid, "Invalid relative path.");
        }

        if (string.IsNullOrWhiteSpace(sourceLocalPath) || !File.Exists(sourceLocalPath))
        {
            return VfsResult<StorageEntryInfo>.Failure(ErrorCode.PathNotFound, "Source staging file not found.");
        }

        string objectKey = ResolveObjectKey(normRel);
        long fileSize = new FileInfo(sourceLocalPath).Length;
        long threshold = _moduleOptions.GetEffectiveMultipartThresholdBytes();

        if (fileSize < threshold)
        {
            return await PutSingleObjectFromFileAsync(normRel, objectKey, sourceLocalPath, fileSize, ct).ConfigureAwait(false);
        }

        return await UploadMultipartFromFileAsync(normRel, objectKey, sourceLocalPath, fileSize, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public override async Task<StorageConnectionTestResult> TestConnectionAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        string prefix = string.IsNullOrEmpty(_config.NormalizedPrefix) ? string.Empty : _config.NormalizedPrefix + "/";
        var query = new List<KeyValuePair<string, string>>
        {
            new("list-type", "2"),
            new("max-keys", "1"),
        };
        if (!string.IsNullOrEmpty(prefix))
        {
            query.Add(new("prefix", prefix));
        }

        try
        {
            using HttpRequestMessage req = CreateSignedRequest(
                HttpMethod.Get,
                objectKey: null,
                ensureTrailingSlash: false,
                queryParams: query,
                payloadHashHex: AwsSigV4Signer.EmptyPayloadHash);

            using HttpResponseMessage resp = await SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                return StorageConnectionTestResult.Ok($"接続テストに成功しました(S3 バケット: {_config.Bucket})。");
            }

            string body = await ReadSafeBodyAsync(resp, ct).ConfigureAwait(false);
            string summary = ExtractS3ErrorSummary(resp.StatusCode, body);
            return StorageConnectionTestResult.Fail($"接続テストに失敗しました(S3 バケット: {_config.Bucket}): {summary}");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return StorageConnectionTestResult.Fail($"接続テストに失敗しました(S3 バケット: {_config.Bucket}): {ex.Message}");
        }
    }

    private async Task<VfsResult<StorageEntryInfo>> PutSingleObjectFromFileAsync(
        string normRel,
        string objectKey,
        string sourceLocalPath,
        long fileSize,
        CancellationToken ct)
    {
        string payloadHash;
        await using (var hashStream = new FileStream(sourceLocalPath, FileMode.Open, FileAccess.Read, FileShare.Read, 131_072, useAsync: true))
        {
            payloadHash = await AwsSigV4Signer.ComputeSha256HexAsync(hashStream, ct).ConfigureAwait(false);
        }

        await using var uploadStream = new FileStream(sourceLocalPath, FileMode.Open, FileAccess.Read, FileShare.Read, 131_072, useAsync: true);
        using var content = new StreamContent(uploadStream, 131_072);
        content.Headers.ContentLength = fileSize;
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

        using HttpRequestMessage putReq = CreateSignedRequest(
            HttpMethod.Put,
            objectKey: objectKey,
            ensureTrailingSlash: false,
            queryParams: null,
            payloadHashHex: payloadHash);
        putReq.Content = content;

        using HttpResponseMessage resp = await SendAsync(putReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return MapHttpFailure<StorageEntryInfo>(resp.StatusCode, "PUT object", await ReadSafeBodyAsync(resp, ct).ConfigureAwait(false));
        }

        return VfsResult<StorageEntryInfo>.Success(
            new StorageEntryInfo(ExtractLeafName(normRel), normRel, IsDirectory: false, fileSize, _timeProvider.GetUtcNow()));
    }

    private async Task<VfsResult<StorageEntryInfo>> UploadMultipartFromFileAsync(
        string normRel,
        string objectKey,
        string sourceLocalPath,
        long fileSize,
        CancellationToken ct)
    {
        // 1. InitiateMultipartUpload (POST /{key}?uploads)
        KeyValuePair<string, string>[] initQuery = [new("uploads", string.Empty)];
        using HttpRequestMessage initReq = CreateSignedRequest(
            HttpMethod.Post,
            objectKey: objectKey,
            ensureTrailingSlash: false,
            queryParams: initQuery,
            payloadHashHex: AwsSigV4Signer.EmptyPayloadHash);
        initReq.Content = new ByteArrayContent(Array.Empty<byte>());

        using HttpResponseMessage initResp = await SendAsync(initReq, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        string initBody = await ReadSafeBodyAsync(initResp, ct).ConfigureAwait(false);
        if (!initResp.IsSuccessStatusCode)
        {
            return MapHttpFailure<StorageEntryInfo>(initResp.StatusCode, "InitiateMultipartUpload", initBody);
        }

        string? uploadId = ExtractXmlElementValue(initBody, "UploadId");
        if (string.IsNullOrWhiteSpace(uploadId))
        {
            return VfsResult<StorageEntryInfo>.Failure(ErrorCode.InternalError, "S3 InitiateMultipartUpload did not return UploadId.");
        }

        long partSize = _moduleOptions.GetEffectiveMultipartPartSizeBytes();
        var completedParts = new List<(int PartNumber, string ETag)>();

        try
        {
            // 2. UploadPart (PUT /{key}?partNumber={n}&uploadId={id})
            await using var fs = new FileStream(sourceLocalPath, FileMode.Open, FileAccess.Read, FileShare.Read, 131_072, useAsync: true);
            long offset = 0;
            int partNumber = 1;

            while (offset < fileSize)
            {
                ct.ThrowIfCancellationRequested();
                long chunkLen = Math.Min(partSize, fileSize - offset);

                fs.Position = offset;
                string partHash;
                await using (var hashSlice = new SubReadStream(fs, chunkLen))
                {
                    partHash = await AwsSigV4Signer.ComputeSha256HexAsync(hashSlice, ct).ConfigureAwait(false);
                }

                fs.Position = offset;
                await using var uploadSlice = new SubReadStream(fs, chunkLen);
                using var partContent = new StreamContent(uploadSlice, 131_072);
                partContent.Headers.ContentLength = chunkLen;
                partContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

                KeyValuePair<string, string>[] partQuery =
                [
                    new("partNumber", partNumber.ToString(CultureInfo.InvariantCulture)),
                    new("uploadId", uploadId),
                ];
                using HttpRequestMessage partReq = CreateSignedRequest(
                    HttpMethod.Put,
                    objectKey: objectKey,
                    ensureTrailingSlash: false,
                    queryParams: partQuery,
                    payloadHashHex: partHash);
                partReq.Content = partContent;

                using HttpResponseMessage partResp = await SendAsync(partReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!partResp.IsSuccessStatusCode)
                {
                    string errBody = await ReadSafeBodyAsync(partResp, ct).ConfigureAwait(false);
                    await BestEffortAbortMultipartUploadAsync(objectKey, uploadId).ConfigureAwait(false);
                    return MapHttpFailure<StorageEntryInfo>(partResp.StatusCode, $"UploadPart #{partNumber}", errBody);
                }

                string? etag = partResp.Headers.ETag?.Tag;
                if (string.IsNullOrWhiteSpace(etag) && partResp.Headers.TryGetValues("ETag", out IEnumerable<string>? etags))
                {
                    etag = etags.FirstOrDefault();
                }

                if (string.IsNullOrWhiteSpace(etag))
                {
                    await BestEffortAbortMultipartUploadAsync(objectKey, uploadId).ConfigureAwait(false);
                    return VfsResult<StorageEntryInfo>.Failure(ErrorCode.InternalError, $"S3 UploadPart #{partNumber} did not return ETag.");
                }

                completedParts.Add((partNumber, etag));
                offset += chunkLen;
                partNumber++;
            }

            // 3. CompleteMultipartUpload (POST /{key}?uploadId={id})
            var completeDoc = new XDocument(
                new XElement("CompleteMultipartUpload",
                    completedParts.Select(p =>
                        new XElement("Part",
                            new XElement("PartNumber", p.PartNumber),
                            new XElement("ETag", p.ETag)))));
            string completeXml = completeDoc.ToString(SaveOptions.DisableFormatting);
            byte[] completeBytes = Encoding.UTF8.GetBytes(completeXml);
            string completeHash = AwsSigV4Signer.ComputeSha256Hex(completeBytes);

            KeyValuePair<string, string>[] completeQuery = [new("uploadId", uploadId)];
            using HttpRequestMessage completeReq = CreateSignedRequest(
                HttpMethod.Post,
                objectKey: objectKey,
                ensureTrailingSlash: false,
                queryParams: completeQuery,
                payloadHashHex: completeHash);
            completeReq.Content = new ByteArrayContent(completeBytes);
            completeReq.Content.Headers.ContentType = new MediaTypeHeaderValue("application/xml");

            using HttpResponseMessage completeResp = await SendAsync(completeReq, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
            string completeBody = await ReadSafeBodyAsync(completeResp, ct).ConfigureAwait(false);
            if (!completeResp.IsSuccessStatusCode || ContainsXmlErrorElement(completeBody))
            {
                await BestEffortAbortMultipartUploadAsync(objectKey, uploadId).ConfigureAwait(false);
                return MapHttpFailure<StorageEntryInfo>(
                    completeResp.IsSuccessStatusCode ? HttpStatusCode.InternalServerError : completeResp.StatusCode,
                    "CompleteMultipartUpload",
                    completeBody);
            }

            return VfsResult<StorageEntryInfo>.Success(
                new StorageEntryInfo(ExtractLeafName(normRel), normRel, IsDirectory: false, fileSize, _timeProvider.GetUtcNow()));
        }
        catch
        {
            await BestEffortAbortMultipartUploadAsync(objectKey, uploadId).ConfigureAwait(false);
            throw;
        }
    }

    private async Task BestEffortAbortMultipartUploadAsync(string objectKey, string uploadId)
    {
        try
        {
            using var abortCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            KeyValuePair<string, string>[] abortQuery = [new("uploadId", uploadId)];
            using HttpRequestMessage abortReq = CreateSignedRequest(
                HttpMethod.Delete,
                objectKey: objectKey,
                ensureTrailingSlash: false,
                queryParams: abortQuery,
                payloadHashHex: AwsSigV4Signer.EmptyPayloadHash);
            using HttpResponseMessage _ = await SendAsync(abortReq, HttpCompletionOption.ResponseHeadersRead, abortCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Best-effort S3 AbortMultipartUpload failed for key '{Key}' (UploadId={UploadId}).", objectKey, uploadId);
        }
    }

    private async Task<VfsResult> CopyObjectAsync(string srcKey, string dstKey, CancellationToken ct)
    {
        string encodedCopySource = $"/{AwsSigV4Signer.UriEncode(_config.Bucket, encodeSlash: true)}/{AwsSigV4Signer.UriEncode(srcKey, encodeSlash: false)}";
        var extraHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["x-amz-copy-source"] = encodedCopySource,
        };

        using HttpRequestMessage req = CreateSignedRequest(
            HttpMethod.Put,
            objectKey: dstKey,
            ensureTrailingSlash: false,
            queryParams: null,
            payloadHashHex: AwsSigV4Signer.EmptyPayloadHash,
            extraAmzHeaders: extraHeaders);
        req.Content = new ByteArrayContent(Array.Empty<byte>());

        using HttpResponseMessage resp = await SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        string body = await ReadSafeBodyAsync(resp, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode || ContainsXmlErrorElement(body))
        {
            return MapHttpFailure(
                resp.IsSuccessStatusCode ? HttpStatusCode.InternalServerError : resp.StatusCode,
                "CopyObject",
                body);
        }

        return VfsResult.Success();
    }

    private async Task<VfsResult> DeleteSingleObjectAsync(string objectKey, bool ensureTrailingSlash, CancellationToken ct)
    {
        using HttpRequestMessage req = CreateSignedRequest(
            HttpMethod.Delete,
            objectKey: objectKey,
            ensureTrailingSlash: ensureTrailingSlash,
            queryParams: null,
            payloadHashHex: AwsSigV4Signer.EmptyPayloadHash);

        using HttpResponseMessage resp = await SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode && resp.StatusCode != HttpStatusCode.NoContent)
        {
            return MapHttpFailure(resp.StatusCode, "DELETE object", await ReadSafeBodyAsync(resp, ct).ConfigureAwait(false));
        }

        return VfsResult.Success();
    }

    private async Task<VfsResult<S3ListPage>> ListObjectsV2PageAsync(
        string? prefix,
        string? delimiter,
        int? maxKeys,
        string? continuationToken,
        CancellationToken ct)
    {
        var query = new List<KeyValuePair<string, string>>
        {
            new("list-type", "2"),
        };

        if (!string.IsNullOrEmpty(prefix))
        {
            query.Add(new("prefix", prefix));
        }

        if (!string.IsNullOrEmpty(delimiter))
        {
            query.Add(new("delimiter", delimiter));
        }

        if (maxKeys.HasValue)
        {
            query.Add(new("max-keys", maxKeys.Value.ToString(CultureInfo.InvariantCulture)));
        }

        if (!string.IsNullOrEmpty(continuationToken))
        {
            query.Add(new("continuation-token", continuationToken));
        }

        using HttpRequestMessage req = CreateSignedRequest(
            HttpMethod.Get,
            objectKey: null,
            ensureTrailingSlash: false,
            queryParams: query,
            payloadHashHex: AwsSigV4Signer.EmptyPayloadHash);

        using HttpResponseMessage resp = await SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        string body = await ReadSafeBodyAsync(resp, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return MapHttpFailure<S3ListPage>(resp.StatusCode, "ListObjectsV2", body);
        }

        try
        {
            XDocument doc = XDocument.Parse(body);
            XElement root = doc.Root ?? throw new InvalidOperationException("Empty ListObjectsV2 XML.");

            var objects = new List<S3ObjectSummary>();
            foreach (XElement contentEl in root.Elements().Where(e => e.Name.LocalName == "Contents"))
            {
                string key = contentEl.Elements().FirstOrDefault(e => e.Name.LocalName == "Key")?.Value ?? string.Empty;
                string sizeStr = contentEl.Elements().FirstOrDefault(e => e.Name.LocalName == "Size")?.Value ?? "0";
                string modStr = contentEl.Elements().FirstOrDefault(e => e.Name.LocalName == "LastModified")?.Value ?? string.Empty;

                _ = long.TryParse(sizeStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out long size);
                DateTimeOffset modified = DateTimeOffset.TryParse(modStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset ts)
                    ? ts
                    : _timeProvider.GetUtcNow();
                objects.Add(new S3ObjectSummary(key, size, modified));
            }

            var commonPrefixes = new List<string>();
            foreach (XElement cpEl in root.Elements().Where(e => e.Name.LocalName == "CommonPrefixes"))
            {
                string? cp = cpEl.Elements().FirstOrDefault(e => e.Name.LocalName == "Prefix")?.Value;
                if (!string.IsNullOrEmpty(cp))
                {
                    commonPrefixes.Add(cp);
                }
            }

            string isTruncatedStr = root.Elements().FirstOrDefault(e => e.Name.LocalName == "IsTruncated")?.Value ?? "false";
            bool isTruncated = string.Equals(isTruncatedStr.Trim(), "true", StringComparison.OrdinalIgnoreCase);
            string? nextToken = root.Elements().FirstOrDefault(e => e.Name.LocalName == "NextContinuationToken")?.Value;

            return VfsResult<S3ListPage>.Success(new S3ListPage(objects, commonPrefixes, isTruncated, nextToken));
        }
        catch (Exception ex)
        {
            return VfsResult<S3ListPage>.Failure(ErrorCode.InternalError, $"Failed to parse S3 ListObjectsV2 XML: {ex.Message}");
        }
    }

    private HttpRequestMessage CreateSignedRequest(
        HttpMethod method,
        string? objectKey,
        bool ensureTrailingSlash,
        IReadOnlyList<KeyValuePair<string, string>>? queryParams,
        string payloadHashHex,
        IReadOnlyDictionary<string, string>? extraAmzHeaders = null)
    {
        (Uri targetUri, string canonicalUri, string canonicalQuery) = BuildRequestTarget(objectKey, ensureTrailingSlash, queryParams);
        var req = new HttpRequestMessage(method, targetUri);
        AwsSigV4Signer.SignHttpRequest(
            req,
            canonicalUri,
            canonicalQuery,
            payloadHashHex,
            _config.AccessKeyId,
            _config.SecretAccessKey,
            _config.Region,
            _timeProvider.GetUtcNow(),
            extraAmzHeaders);
        return req;
    }

    internal (Uri TargetUri, string CanonicalUri, string CanonicalQuery) BuildRequestTarget(
        string? unencodedObjectKey,
        bool ensureTrailingSlash,
        IReadOnlyList<KeyValuePair<string, string>>? queryParams)
    {
        bool usePathStyle = _config.ForcePathStyle || ShouldFallbackToPathStyle(_config.EndpointUri);
        string basePath = _config.EndpointUri.AbsolutePath.TrimEnd('/');

        string authority;
        var canonicalPathSb = new StringBuilder();
        if (!string.IsNullOrEmpty(basePath))
        {
            canonicalPathSb.Append(basePath);
        }

        if (usePathStyle)
        {
            authority = _config.EndpointUri.IsDefaultPort
                ? _config.EndpointUri.Host
                : $"{_config.EndpointUri.Host}:{_config.EndpointUri.Port}";
            canonicalPathSb.Append('/');
            canonicalPathSb.Append(AwsSigV4Signer.UriEncode(_config.Bucket, encodeSlash: true));
        }
        else
        {
            string host = $"{_config.Bucket}.{_config.EndpointUri.Host}";
            authority = _config.EndpointUri.IsDefaultPort
                ? host
                : $"{host}:{_config.EndpointUri.Port}";
        }

        if (!string.IsNullOrEmpty(unencodedObjectKey))
        {
            string trimmedKey = unencodedObjectKey.Trim('/');
            if (!string.IsNullOrEmpty(trimmedKey))
            {
                canonicalPathSb.Append('/');
                canonicalPathSb.Append(AwsSigV4Signer.UriEncode(trimmedKey, encodeSlash: false));
                if (ensureTrailingSlash)
                {
                    canonicalPathSb.Append('/');
                }
            }
        }
        else if (canonicalPathSb.Length == 0)
        {
            canonicalPathSb.Append('/');
        }

        string canonicalUri = canonicalPathSb.ToString();
        string canonicalQuery = AwsSigV4Signer.BuildCanonicalQueryString(queryParams);
        string fullUrl = string.IsNullOrEmpty(canonicalQuery)
            ? $"{_config.EndpointUri.Scheme}://{authority}{canonicalUri}"
            : $"{_config.EndpointUri.Scheme}://{authority}{canonicalUri}?{canonicalQuery}";

        return (new Uri(fullUrl, UriKind.Absolute), canonicalUri, canonicalQuery);
    }

    private string ResolveObjectKey(string normalizedRelativePath)
    {
        if (string.IsNullOrEmpty(_config.NormalizedPrefix))
        {
            return normalizedRelativePath;
        }

        if (string.IsNullOrEmpty(normalizedRelativePath))
        {
            return _config.NormalizedPrefix;
        }

        return $"{_config.NormalizedPrefix}/{normalizedRelativePath}";
    }

    private static string ExtractLeafName(string normalizedRelativePath)
    {
        int lastSlash = normalizedRelativePath.LastIndexOf('/');
        return lastSlash >= 0 ? normalizedRelativePath[(lastSlash + 1)..] : normalizedRelativePath;
    }

    private static bool ShouldFallbackToPathStyle(Uri endpointUri)
    {
        string host = endpointUri.Host.Trim('[', ']');
        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || IPAddress.TryParse(host, out _);
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage req,
        HttpCompletionOption completionOption,
        CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(_moduleOptions.GetEffectiveTimeoutSeconds()));
        return await _httpClient.SendAsync(req, completionOption, timeoutCts.Token).ConfigureAwait(false);
    }

    private static async Task<string> ReadSafeBodyAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        try
        {
            return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static VfsResult<T> MapHttpFailure<T>(HttpStatusCode statusCode, string operation, string body)
    {
        VfsResult mapped = MapHttpFailure(statusCode, operation, body);
        return VfsResult<T>.Failure(mapped.ErrorCode, mapped.DebugMessage);
    }

    private static VfsResult MapHttpFailure(HttpStatusCode statusCode, string operation, string body)
    {
        string detail = ExtractS3ErrorSummary(statusCode, body);
        ErrorCode code = statusCode switch
        {
            HttpStatusCode.NotFound => ErrorCode.PathNotFound,
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => ErrorCode.AccessDenied,
            HttpStatusCode.Conflict => ErrorCode.PathConflict,
            HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout => ErrorCode.StorageTimeout,
            HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable => ErrorCode.StorageUnavailable,
            _ => ErrorCode.InternalError,
        };
        return VfsResult.Failure(code, $"S3 {operation} failed: {detail}");
    }

    private static string ExtractS3ErrorSummary(HttpStatusCode statusCode, string body)
    {
        string? xmlCode = ExtractXmlElementValue(body, "Code");
        string? xmlMessage = ExtractXmlElementValue(body, "Message");
        if (!string.IsNullOrWhiteSpace(xmlCode) || !string.IsNullOrWhiteSpace(xmlMessage))
        {
            return $"HTTP {(int)statusCode} ({xmlCode ?? "S3Error"}): {xmlMessage ?? statusCode.ToString()}";
        }

        return $"HTTP {(int)statusCode} ({statusCode})";
    }

    private static string? ExtractXmlElementValue(string? xml, string localName)
    {
        if (string.IsNullOrWhiteSpace(xml))
        {
            return null;
        }

        try
        {
            var doc = XDocument.Parse(xml);
            return doc.Descendants().FirstOrDefault(e => e.Name.LocalName == localName)?.Value?.Trim();
        }
        catch
        {
            return null;
        }
    }

    private static bool ContainsXmlErrorElement(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
        {
            return false;
        }

        try
        {
            var doc = XDocument.Parse(xml);
            return doc.Root is not null && (
                doc.Root.Name.LocalName == "Error" ||
                doc.Descendants().Any(e => e.Name.LocalName == "Error"));
        }
        catch
        {
            return false;
        }
    }

    private sealed record S3ObjectSummary(string Key, long SizeBytes, DateTimeOffset LastModifiedUtc);

    private sealed record S3ListPage(
        IReadOnlyList<S3ObjectSummary> Objects,
        IReadOnlyList<string> CommonPrefixes,
        bool IsTruncated,
        string? NextContinuationToken);

    private sealed class SubReadStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _maxLength;
        private long _remaining;

        public SubReadStream(Stream inner, long maxLength)
        {
            _inner = inner;
            _maxLength = maxLength;
            _remaining = maxLength;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _maxLength;
        public override long Position
        {
            get => _maxLength - _remaining;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_remaining <= 0 || count <= 0)
            {
                return 0;
            }

            int toRead = (int)Math.Min(count, _remaining);
            int read = _inner.Read(buffer, offset, toRead);
            _remaining -= read;
            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_remaining <= 0 || buffer.Length == 0)
            {
                return 0;
            }

            int toRead = (int)Math.Min(buffer.Length, _remaining);
            int read = await _inner.ReadAsync(buffer[..toRead], cancellationToken).ConfigureAwait(false);
            _remaining -= read;
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

