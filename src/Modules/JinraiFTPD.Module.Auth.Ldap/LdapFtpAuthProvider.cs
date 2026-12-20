// ============================================================================
// ファイル名 : LdapFtpAuthProvider.cs
// 機能概要   : Search+Bind / Direct Bind・グループマッピング・必須グループ制約を備えた LDAP IFtpAuthProvider 実装
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

using JinraiFTPD.Contracts.Auth;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Module.Auth.Ldap;

/// <summary>
/// [LdapFtpAuthProvider] LDAP / Active Directory と連携する <see cref="IFtpAuthProvider"/> 実装です。
/// </summary>
/// <remarks>
/// 注意点：空ユーザー名・空パスワードは LDAP へ通信せず即座に拒否します。
/// パスワードおよび <see cref="LdapOptions.BindPassword"/> はログ・例外メッセージ・返却値へ一切出力しません。
/// </remarks>
public sealed class LdapFtpAuthProvider(
    LdapOptions options,
    ILdapClient client,
    ILogger<LdapFtpAuthProvider>? logger = null) : IFtpAuthProvider
{
    /// <summary>プロバイダ識別子。</summary>
    public const string LdapProviderId = "ldap";

    private readonly LdapOptions _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly ILdapClient _client = client ?? throw new ArgumentNullException(nameof(client));

    /// <inheritdoc />
    public string ProviderId => LdapProviderId;

    /// <inheritdoc />
    public string DisplayName => "LDAP / Active Directory";

    /// <inheritdoc />
    public int Priority => _options.Priority;

    /// <inheritdoc />
    public TimeSpan Timeout => TimeSpan.FromSeconds(_options.GetEffectiveTimeoutSeconds());

    /// <inheritdoc />
    public async Task<FtpAuthResult> AuthenticateAsync(FtpAuthRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrEmpty(request.Password))
        {
            return FtpAuthResult.InvalidCredentials("Username and password are required.");
        }

        string username = request.Username.Trim();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(Timeout);

        try
        {
            await using ILdapConnection conn = await _client.ConnectAsync(timeoutCts.Token).ConfigureAwait(false);
            return _options.IsDirectBindMode
                ? await AuthenticateDirectBindAsync(conn, username, request.Password, timeoutCts.Token).ConfigureAwait(false)
                : await AuthenticateSearchAndBindAsync(conn, username, request.Password, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger?.LogError("LDAP 認証要求がタイムアウトしました(user={Username}, timeout={TimeoutSeconds}s)。", username, _options.GetEffectiveTimeoutSeconds());
            return FtpAuthResult.Unavailable("LDAP authentication timed out.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogError("LDAP 認証処理中に通信またはプロトコル例外が発生しました(user={Username}, type={ExceptionType})。", username, ex.GetType().Name);
            return FtpAuthResult.Unavailable($"LDAP error ({ex.GetType().Name}).");
        }
    }

    /// <summary>
    /// [AuthenticateSearchAndBindAsync] サービスアカウント Bind → ユーザー検索 → 実ユーザー DN Bind の順で認証を実行します。
    /// </summary>
    private async Task<FtpAuthResult> AuthenticateSearchAndBindAsync(
        ILdapConnection conn,
        string username,
        string password,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(_options.BindDn))
        {
            LdapBindResult svcBind = await conn.BindAsync(_options.BindDn.Trim(), _options.BindPassword ?? string.Empty, ct)
                .ConfigureAwait(false);
            if (!svcBind.IsSuccess)
            {
                logger?.LogError("LDAP サービスアカウント Bind に失敗しました(resultCode={ResultCode})。", svcBind.ResultCode);
                return FtpAuthResult.Unavailable($"LDAP service bind failed (resultCode={svcBind.ResultCode}).");
            }
        }

        string userFilterTemplate = string.IsNullOrWhiteSpace(_options.UserSearchFilter)
            ? LdapOptions.DefaultUserFilter
            : _options.UserSearchFilter;
        string escapedUser = LdapFilterEncoder.EscapeFilterValue(username);
        string userFilter = userFilterTemplate.Replace("{username}", escapedUser, StringComparison.Ordinal);

        LdapSearchResult searchRes = await conn.SearchAsync(
            _options.BaseDn.Trim(),
            _options.GetSearchScope(),
            userFilter,
            BuildUserAttributes(),
            sizeLimit: 2,
            ct).ConfigureAwait(false);

        if (searchRes.ResultCode != 0 && searchRes.Entries.Count == 0)
        {
            logger?.LogError("LDAP ユーザー検索に失敗しました(resultCode={ResultCode})。", searchRes.ResultCode);
            return FtpAuthResult.Unavailable($"LDAP user search failed (resultCode={searchRes.ResultCode}).");
        }

        if (searchRes.Entries.Count == 0)
        {
            return FtpAuthResult.UserNotFound("User not found in LDAP directory.");
        }

        if (searchRes.Entries.Count > 1)
        {
            logger?.LogWarning("LDAP 検索でユーザー '{Username}' が複数件一致したため認証を拒否しました。", username);
            return FtpAuthResult.InvalidCredentials("Ambiguous LDAP user match.");
        }

        LdapEntry entry = searchRes.Entries[0];
        if (string.IsNullOrWhiteSpace(entry.Dn))
        {
            return FtpAuthResult.InvalidCredentials("LDAP entry DN is empty.");
        }

        LdapBindResult userBind = await conn.BindAsync(entry.Dn, password, ct).ConfigureAwait(false);
        if (!userBind.IsSuccess)
        {
            return MapBindFailure(userBind.ResultCode);
        }

        // グループ検索が構成されている場合、必要ならサービスアカウントで再 Bind してから検索する
        IReadOnlyList<string> searchedGroups = [];
        if (!string.IsNullOrWhiteSpace(_options.GroupSearchFilter))
        {
            if (!string.IsNullOrWhiteSpace(_options.BindDn))
            {
                LdapBindResult rebind = await conn.BindAsync(_options.BindDn.Trim(), _options.BindPassword ?? string.Empty, ct)
                    .ConfigureAwait(false);
                if (!rebind.IsSuccess)
                {
                    logger?.LogWarning("LDAP グループ検索前のサービスアカウント再 Bind に失敗しました(resultCode={ResultCode})。", rebind.ResultCode);
                }
            }

            searchedGroups = await SearchExternalGroupsAsync(conn, entry.Dn, username, ct).ConfigureAwait(false);
        }

        return FinalizeIdentity(entry, entry.Dn, username, searchedGroups);
    }

    /// <summary>
    /// [AuthenticateDirectBindAsync] <see cref="LdapOptions.UserDnTemplate"/> を展開してユーザー DN / UPN で直接 Bind します。
    /// </summary>
    private async Task<FtpAuthResult> AuthenticateDirectBindAsync(
        ILdapConnection conn,
        string username,
        string password,
        CancellationToken ct)
    {
        string userDn;
        try
        {
            userDn = LdapDnHelper.ExpandUserDnTemplate(_options.UserDnTemplate, username);
        }
        catch (ArgumentException)
        {
            return FtpAuthResult.InvalidCredentials("Invalid username format.");
        }

        LdapBindResult bindRes = await conn.BindAsync(userDn, password, ct).ConfigureAwait(false);
        if (!bindRes.IsSuccess)
        {
            return MapBindFailure(bindRes.ResultCode);
        }

        LdapEntry? entry = null;
        IReadOnlyList<string> searchedGroups = [];
        if (!string.IsNullOrWhiteSpace(_options.BaseDn))
        {
            try
            {
                string filterTemplate = string.IsNullOrWhiteSpace(_options.UserSearchFilter)
                    ? LdapOptions.DefaultUserFilter
                    : _options.UserSearchFilter;
                string escapedUser = LdapFilterEncoder.EscapeFilterValue(username);
                string searchFilter = filterTemplate.Replace("{username}", escapedUser, StringComparison.Ordinal);

                LdapSearchResult searchRes = await conn.SearchAsync(
                    _options.BaseDn.Trim(),
                    _options.GetSearchScope(),
                    searchFilter,
                    BuildUserAttributes(),
                    sizeLimit: 1,
                    ct).ConfigureAwait(false);
                if (searchRes.Entries.Count == 1)
                {
                    entry = searchRes.Entries[0];
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning("Direct Bind 後の属性取得に失敗したため基本情報のみを使用します(type={ExceptionType})。", ex.GetType().Name);
            }

            if (!string.IsNullOrWhiteSpace(_options.GroupSearchFilter))
            {
                searchedGroups = await SearchExternalGroupsAsync(conn, entry?.Dn ?? userDn, username, ct).ConfigureAwait(false);
            }
        }

        return FinalizeIdentity(entry, entry?.Dn ?? userDn, username, searchedGroups);
    }

    /// <summary>
    /// [SearchExternalGroupsAsync] <see cref="LdapOptions.GroupSearchFilter"/> により追加の所属グループを検索します。
    /// </summary>
    private async Task<IReadOnlyList<string>> SearchExternalGroupsAsync(
        ILdapConnection conn,
        string userDn,
        string username,
        CancellationToken ct)
    {
        string baseDn = _options.GetEffectiveGroupSearchBaseDn();
        if (string.IsNullOrWhiteSpace(baseDn) || string.IsNullOrWhiteSpace(_options.GroupSearchFilter))
        {
            return [];
        }

        try
        {
            string escapedDn = LdapFilterEncoder.EscapeFilterValue(userDn);
            string escapedUser = LdapFilterEncoder.EscapeFilterValue(username);
            string filter = _options.GroupSearchFilter
                .Replace("{userDn}", escapedDn, StringComparison.Ordinal)
                .Replace("{username}", escapedUser, StringComparison.Ordinal);

            string nameAttr = string.IsNullOrWhiteSpace(_options.GroupNameAttribute) ? "cn" : _options.GroupNameAttribute.Trim();
            LdapSearchResult res = await conn.SearchAsync(
                baseDn,
                LdapSearchScope.Subtree,
                filter,
                [nameAttr],
                sizeLimit: LdapBerCodec.MaxSearchEntries,
                ct).ConfigureAwait(false);

            var groups = new List<string>(res.Entries.Count * 2);
            foreach (LdapEntry entry in res.Entries)
            {
                if (!string.IsNullOrWhiteSpace(entry.Dn))
                {
                    groups.Add(entry.Dn.Trim());
                }

                string? name = entry.GetFirstString(nameAttr);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    groups.Add(name.Trim());
                }
            }

            return groups;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning("LDAP 追加グループ検索に失敗しました(type={ExceptionType})。", ex.GetType().Name);
            return [];
        }
    }

    /// <summary>
    /// [FinalizeIdentity] グループマッピング・<see cref="LdapOptions.RequiredGroups"/> 検証を行い、認証成功結果を組み立てます。
    /// </summary>
    private FtpAuthResult FinalizeIdentity(
        LdapEntry? entry,
        string userDn,
        string username,
        IReadOnlyList<string> searchedGroups)
    {
        string memberOfAttr = string.IsNullOrWhiteSpace(_options.GroupMemberOfAttribute) ? "memberOf" : _options.GroupMemberOfAttribute.Trim();
        var externalGroups = new List<string>();
        var seenExternal = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (entry is not null)
        {
            foreach (string rawGroup in entry.GetStrings(memberOfAttr))
            {
                string trimmed = rawGroup.Trim();
                if (trimmed.Length > 0 && seenExternal.Add(trimmed))
                {
                    externalGroups.Add(trimmed);
                }
            }
        }

        foreach (string g in searchedGroups)
        {
            string trimmed = g.Trim();
            if (trimmed.Length > 0 && seenExternal.Add(trimmed))
            {
                externalGroups.Add(trimmed);
            }
        }

        var mappedGroups = new List<string>();
        var seenMapped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var matchTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string extGroup in externalGroups)
        {
            matchTokens.Add(extGroup);
            string cn = LdapDnHelper.ExtractFirstRdnValue(extGroup);
            if (!string.IsNullOrWhiteSpace(cn))
            {
                matchTokens.Add(cn);
            }

            string? mapped = null;
            if (_options.GroupMapping.TryGetValue(extGroup, out string? dnMapped) && !string.IsNullOrWhiteSpace(dnMapped))
            {
                mapped = dnMapped.Trim();
            }
            else if (!string.IsNullOrWhiteSpace(cn) && _options.GroupMapping.TryGetValue(cn, out string? cnMapped) && !string.IsNullOrWhiteSpace(cnMapped))
            {
                mapped = cnMapped.Trim();
            }
            else if (!string.IsNullOrWhiteSpace(cn))
            {
                mapped = cn;
            }

            if (!string.IsNullOrWhiteSpace(mapped) && seenMapped.Add(mapped))
            {
                mappedGroups.Add(mapped);
                matchTokens.Add(mapped);
            }
        }

        if (!string.IsNullOrWhiteSpace(_options.DefaultGroup))
        {
            string defGroup = _options.DefaultGroup.Trim();
            if (seenMapped.Add(defGroup))
            {
                mappedGroups.Add(defGroup);
            }
        }

        if (_options.RequiredGroups is { Count: > 0 })
        {
            bool satisfied = _options.RequiredGroups
                .Where(g => !string.IsNullOrWhiteSpace(g))
                .Any(req => matchTokens.Contains(req.Trim()));
            if (!satisfied)
            {
                return FtpAuthResult.InvalidCredentials("User is not a member of any required LDAP group.");
            }
        }

        string subjectIdAttr = string.IsNullOrWhiteSpace(_options.SubjectIdAttribute) ? "entryUUID" : _options.SubjectIdAttribute.Trim();
        string subjectId = entry?.GetSubjectIdString(subjectIdAttr) ?? userDn;
        if (string.IsNullOrWhiteSpace(subjectId))
        {
            subjectId = username;
        }

        string displayNameAttr = string.IsNullOrWhiteSpace(_options.DisplayNameAttribute) ? "displayName" : _options.DisplayNameAttribute.Trim();
        string displayName = entry?.GetFirstString(displayNameAttr)
            ?? entry?.GetFirstString("cn")
            ?? username;

        string userLevel = LdapOptions.IsValidUserLevel(_options.DefaultUserLevel) && !string.IsNullOrWhiteSpace(_options.DefaultUserLevel)
            ? _options.DefaultUserLevel.Trim()
            : "Normal";
        string homePath = string.IsNullOrWhiteSpace(_options.DefaultHomeVirtualPath)
            ? "/"
            : _options.DefaultHomeVirtualPath.Trim();

        return FtpAuthResult.Succeeded(new FtpExternalIdentity(
            ProviderId: LdapProviderId,
            ExternalSubjectId: subjectId,
            Username: username,
            DisplayName: displayName,
            ExternalGroups: externalGroups,
            MappedLocalGroupNames: mappedGroups,
            UserLevel: userLevel,
            HomeVirtualPath: homePath));
    }

    /// <summary>
    /// [BuildUserAttributes] ユーザー検索時に要求する属性リストを構築します。
    /// </summary>
    private string[] BuildUserAttributes()
    {
        var attrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "cn" };
        if (!string.IsNullOrWhiteSpace(_options.SubjectIdAttribute))
        {
            attrs.Add(_options.SubjectIdAttribute.Trim());
        }

        if (!string.IsNullOrWhiteSpace(_options.DisplayNameAttribute))
        {
            attrs.Add(_options.DisplayNameAttribute.Trim());
        }

        if (!string.IsNullOrWhiteSpace(_options.GroupMemberOfAttribute))
        {
            attrs.Add(_options.GroupMemberOfAttribute.Trim());
        }

        return [.. attrs];
    }

    /// <summary>
    /// [MapBindFailure] LDAP BindResponse の resultCode を適切な <see cref="FtpAuthResult"/> へ変換します。
    /// </summary>
    private static FtpAuthResult MapBindFailure(int resultCode) =>
        resultCode is 49 or 32 or 34 or 53
            ? FtpAuthResult.InvalidCredentials($"LDAP bind rejected (resultCode={resultCode}).")
            : FtpAuthResult.Unavailable($"LDAP bind failed (resultCode={resultCode}).");
}

