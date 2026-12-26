<#
.SYNOPSIS
  Extract all UI-facing texts across Web UI, Desktop UI, and Backend sources
  and generate a terminology/inconsistency inventory report.
.DESCRIPTION
  File       : extract-ui-texts.ps1
  Overview   : Reusable UI text extraction and terminology audit script for JinraiFTPD (v1.4.3 Step 1/2).
  Author     : momo-i
  Created    : 2026-12-26
  Updated    : 2026-12-26

  Note: Kept pure ASCII (UTF-8 without BOM, CRLF) using \uXXXX escapes decoded
  at runtime so Windows PowerShell 5.1 (CP932) parses it identically everywhere.
#>
[CmdletBinding()]
param(
    [string]$RepoRoot = '',
    [string]$OutputReportPath = 'docs/terminology/ui-text-inventory.md',
    [string]$OutputJsonPath = '',
    [switch]$NoReport
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# ============================================================================
# Helpers: Encoding, Unicode Escape, Line Lookup, Markdown Formatting
# ============================================================================

function Decode-U {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return $Text }
    return [System.Text.RegularExpressions.Regex]::Unescape($Text)
}

function Read-Utf8Text {
    param([string]$Path)
    return [System.IO.File]::ReadAllText($Path, [System.Text.Encoding]::UTF8)
}

function Write-Utf8Crlf {
    param(
        [string]$Path,
        [string]$Content
    )
    $dir = Split-Path -Parent $Path
    if (-not [string]::IsNullOrEmpty($dir) -and -not (Test-Path $dir)) {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
    }
    $normalized = $Content -replace "`r`n", "`n" -replace "`r", "`n" -replace "`n", "`r`n"
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($Path, $normalized, $utf8NoBom)
}

function Get-LineOffsets {
    param([string]$Content)
    $offsets = New-Object System.Collections.Generic.List[int]
    $offsets.Add(0)
    $idx = $Content.IndexOf([char]10)
    while ($idx -ge 0) {
        $offsets.Add($idx + 1)
        $idx = $Content.IndexOf([char]10, $idx + 1)
    }
    return ,$offsets.ToArray()
}

function Get-LineNumber {
    param(
        [int[]]$LineOffsets,
        [int]$Index
    )
    $pos = [System.Array]::BinarySearch($LineOffsets, $Index)
    if ($pos -ge 0) { return $pos + 1 }
    return (-$pos - 1)
}

function Get-RelativeRepoPath {
    param(
        [string]$Root,
        [string]$FullPath
    )
    $normRoot = $Root.TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
    if ($FullPath.StartsWith($normRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $FullPath.Substring($normRoot.Length).Replace('\', '/')
    }
    return $FullPath.Replace('\', '/')
}

function Normalize-DisplayText {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return '' }
    $t = $Text -replace '\r\n|\r|\n', ' '
    $t = $t -replace '\s+', ' '
    return $t.Trim()
}

function Escape-MdCell {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return '' }
    $t = Normalize-DisplayText $Text
    $t = $t.Replace('|', '\|')
    $t = $t.Replace('`', '''')
    return $t
}

function Mask-NonNewline {
    param([string]$Segment)
    return [System.Text.RegularExpressions.Regex]::Replace($Segment, '[^\r\n]', ' ')
}

function Mask-Interpolations {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return '' }
    # Replace JS ${...} and C# {...} (excluding literal placeholder tokens like {username} or {0})
    $t = [System.Text.RegularExpressions.Regex]::Replace($Text, '\$\{[^{}]*(?:\{[^{}]*\}[^{}]*)*\}', '__EXPR__')
    $t = [System.Text.RegularExpressions.Regex]::Replace($t, '\{\{[^}]+\}\}', '__EXPR__')
    $t = [System.Text.RegularExpressions.Regex]::Replace($t, '\{[A-Za-z_][A-Za-z0-9_.\[\]\(\),?:\s"-]*\}', '__EXPR__')
    return $t
}

function Strip-UrlsForPunctCheck {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return '' }
    $t = [System.Text.RegularExpressions.Regex]::Replace($Text, 'https?://[^\s\)\uFF09\u3001\u3002,"''`<>]+', '__URL__')
    $t = [System.Text.RegularExpressions.Regex]::Replace($t, 'wss?://[^\s\)\uFF09\u3001\u3002,"''`<>]+', '__URL__')
    $t = [System.Text.RegularExpressions.Regex]::Replace($t, 'mailto:[^\s\)\uFF09\u3001\u3002,"''`<>]+', '__URL__')
    $t = [System.Text.RegularExpressions.Regex]::Replace($t, '[A-Za-z]:\\[^\s\)\uFF09\u3001\u3002,"''`<>]*', '__PATH__')
    $t = [System.Text.RegularExpressions.Regex]::Replace($t, '\b\d{1,2}:\d{2}(?::\d{2})?\b', '__TIME__')
    $t = [System.Text.RegularExpressions.Regex]::Replace($t, '\{[0-9]+:[^}]+\}', '__FMT__')
    $t = [System.Text.RegularExpressions.Regex]::Replace($t, '\[::\]|::1', '__IP__')
    $t = [System.Text.RegularExpressions.Regex]::Replace($t, 'v?\d+\.\d+\.\d+\.\.\.v?\d+\.\d+\.\d+', '__RANGE__')
    return $t
}

function Has-Japanese {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return $false }
    return [System.Text.RegularExpressions.Regex]::IsMatch($Text, '[\u3040-\u309F\u30A0-\u30FF\u4E00-\u9FFF]')
}

function Is-NoiseText {
    param([string]$Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return $true }
    $t = $Text.Trim()
    if ($t.Length -eq 0) { return $true }
    # Pure punctuation, symbols, digits, whitespace
    if ($t -match '^[\s\d\p{P}\p{S}_]+$') { return $true }
    # Pure placeholder / interpolation
    if ($t -match '^(\$\{[^}]+\}|\{[^}]+\}|__EXPR__)$') { return $true }
    return $false
}

function Unescape-JsString {
    param([string]$Raw)
    if ([string]::IsNullOrEmpty($Raw)) { return '' }
    $s = $Raw
    $s = $s.Replace('\n', ' ')
    $s = $s.Replace('\r', '')
    $s = $s.Replace('\t', ' ')
    $s = $s.Replace('\"', '"')
    $s = $s.Replace("\'", "'")
    $s = $s.Replace('\`', '`')
    $s = $s.Replace('\\', '\')
    return $s
}

function Unescape-CSharpString {
    param([string]$Raw, [bool]$IsVerbatim)
    if ([string]::IsNullOrEmpty($Raw)) { return '' }
    if ($IsVerbatim) {
        return $Raw.Replace('""', '"')
    }
    $s = $Raw
    $s = $s.Replace('\n', ' ')
    $s = $s.Replace('\r', '')
    $s = $s.Replace('\t', ' ')
    $s = $s.Replace('\"', '"')
    $s = $s.Replace('\\', '\')
    return $s
}

# ============================================================================
# Unicode Dictionary (100% ASCII script safe on PS 5.1 CP932)
# ============================================================================

$U = @{
    CatCommon    = Decode-U '\u5171\u901A\u30CA\u30D3\u30FB\u30D8\u30C3\u30C0\u30FC\u30FB\u8A8D\u8A3C'
    CatDash      = Decode-U '\u30C0\u30C3\u30B7\u30E5\u30DC\u30FC\u30C9'
    CatUsers     = Decode-U 'FTP \u30E6\u30FC\u30B6\u30FC\u7BA1\u7406'
    CatVfs       = Decode-U 'VFS \uFF06 \u30DE\u30A6\u30F3\u30C8\u7BA1\u7406'
    CatRet       = Decode-U '\u30D5\u30A1\u30A4\u30EB\u4FDD\u6301\u30DD\u30EA\u30B7\u30FC'
    CatStorage   = Decode-U '\u30B9\u30C8\u30EC\u30FC\u30B8\u7BA1\u7406'
    CatSetBase   = Decode-U '\u30B5\u30FC\u30D0\u30FC\u8A2D\u5B9A'
    CatCert      = Decode-U 'TLS \u8A3C\u660E\u66F8\u7BA1\u7406'
    CatAdmin     = Decode-U '\u7BA1\u7406\u8005\uFF06\u8CC7\u683C\u60C5\u5831'
    CatAudit     = Decode-U '\u76E3\u67FB\u30ED\u30B0'
    CatBackup    = Decode-U '\u30D0\u30C3\u30AF\u30A2\u30C3\u30D7\uFF06\u30EA\u30B9\u30C8\u30A2'
    CatMod       = Decode-U '\u30E2\u30B8\u30E5\u30FC\u30EB\u7BA1\u7406'
    CatHelp      = Decode-U '\u30D8\u30EB\u30D7\uFF06\u30D0\u30FC\u30B8\u30E7\u30F3\u60C5\u5831'
    CatBackend   = Decode-U '\u30D0\u30C3\u30AF\u30A8\u30F3\u30C9\u5171\u901A API \u30E1\u30C3\u30BB\u30FC\u30B8\u30FB\u305D\u306E\u4ED6'

    SecPrefix    = Decode-U '\u30BB\u30AF\u30B7\u30E7\u30F3'
    RetMarker    = Decode-U '\u30D5\u30A1\u30A4\u30EB\u4FDD\u6301\u30DD\u30EA\u30B7\u30FC'
    OptMarker    = Decode-U '\u4EFB\u610F'
    ReqMarker    = Decode-U '\u5FC5\u9808'
    DefaultTypo  = Decode-U '\u898F\u5B9A'
    DefaultRight = Decode-U '\u65E2\u5B9A'
    NoticeWord   = Decode-U '\u901A\u77E5'
    DesuMasuPat  = (Decode-U '(?:\u3067\u3059|\u307E\u3059|\u307E\u3057\u305F|\u307E\u305B\u3093|\u3067\u3057\u305F|\u304F\u3060\u3055\u3044|\u3067\u304D\u307E\u3059|\u306A\u308A\u307E\u3059|\u3042\u308A\u307E\u3059|\u3044\u307E\u3059|\u3057\u307E\u3059|\u3055\u308C\u307E\u3059|\u884C\u3044\u307E\u3059|\u304A\u304D\u307E\u3059|\u3067\u304D\u307E\u305B\u3093|\u3057\u3066\u304F\u3060\u3055\u3044)')

    LayerWeb     = 'Web UI'
    LayerDesktop = 'Desktop UI'
    LayerBackend = Decode-U '\u30D0\u30C3\u30AF\u30A8\u30F3\u30C9'

    KindNav      = Decode-U '\u30CA\u30D3'
    KindHeading  = Decode-U '\u898B\u51FA\u3057'
    KindTab      = Decode-U '\u30BF\u30D6'
    KindButton   = Decode-U '\u30DC\u30BF\u30F3'
    KindLabel    = Decode-U '\u30E9\u30D9\u30EB'
    KindPlaceholder = Decode-U '\u30D7\u30EC\u30FC\u30B9\u30DB\u30EB\u30C0\u30FC'
    KindTooltip  = Decode-U '\u30C4\u30FC\u30EB\u30C1\u30C3\u30D7'
    KindText     = Decode-U '\u30C6\u30AD\u30B9\u30C8'
    KindDialog   = Decode-U '\u30C0\u30A4\u30A2\u30ED\u30B0'
    KindMessage  = Decode-U '\u30E1\u30C3\u30BB\u30FC\u30B8'
    KindMeta     = Decode-U '\u30E2\u30B8\u30E5\u30FC\u30EB\u5B9A\u7FA9'
    KindAttr     = Decode-U '\u5C5E\u6027'
    KindBanner   = Decode-U '\u30D0\u30CA\u30FC'

    IssueCpHalf     = Decode-U '\u9589\u3058\u30AB\u30C3\u30B3\u76F4\u5F8C\u306E\u53E5\u70B9\uFF08\u534A\u89D2\uFF09'
    IssueCpFull     = Decode-U '\u9589\u3058\u30AB\u30C3\u30B3\u76F4\u5F8C\u306E\u53E5\u70B9\uFF08\u5168\u89D2\uFF09'
    IssueCpDot      = Decode-U '\u9589\u3058\u30AB\u30C3\u30B3\u76F4\u5F8C\u306E\u30D4\u30EA\u30AA\u30C9'
    IssueParenMix   = Decode-U '\u5168\u89D2\u30FB\u534A\u89D2\u30AB\u30C3\u30B3\u6DF7\u5728'
    IssueSymMix     = Decode-U '\u5168\u89D2\u30FB\u534A\u89D2\u8A18\u53F7\u6DF7\u5728'
    IssueToneMix    = Decode-U '\u6587\u4F53\u6DF7\u5728\uFF08\u3067\u3059\u30FB\u307E\u3059\u8ABF\u3068\u4F53\u8A00\u6B62\u3081\uFF09'
    IssueNoPeriod   = Decode-U '\u3067\u3059\u30FB\u307E\u3059\u6587\u306E\u672B\u5C3E\u53E5\u70B9\u629C\u3051'
    IssueShortDot   = Decode-U '\u77ED\u6587\u30FB\u898B\u51FA\u3057\u30FB\u30DC\u30BF\u30F3\u306E\u672B\u5C3E\u53E5\u70B9'
    IssueTypo       = Decode-U '\u8AA4\u5B57\u5019\u88DC\uFF08\u898F\u5B9A\u2192\u65E2\u5B9A\uFF09'
    IssueTypoCount  = Decode-U '\u7528\u8A9E\u78BA\u8A8D\uFF08\u898F\u5B9A\u56DE\u6570\uFF1A\u6B63\u7528\u53EF\uFF09'
    IssueTilde      = Decode-U '\u6CE2\u30C0\u30C3\u30B7\u30E5/\u30C1\u30EB\u30C0\u6DF7\u5728'
    IssueEllipsis   = Decode-U '\u7701\u7565\u8A18\u53F7\u4E0D\u7D71\u4E00\uFF08... \u3068 \u2026\uFF09'
    IssueDupPunct   = Decode-U '\u91CD\u8907\u53E5\u8AAD\u70B9'
    IssueOptBracket = Decode-U '\u88DC\u8DB3\u30E9\u30D9\u30EB\u62EC\u5F27\u8868\u8A18\u63FA\u308C\uFF08\u4EFB\u610F/\u5FC5\u9808\uFF09'

    HintCp       = Decode-U '\u53E5\u70B9\u3092\u9589\u3058\u30AB\u30C3\u30B3\u306E\u524D\uFF08\u4F8B\uFF1A`\u301C\u3002\uFF09`\uFF09\u3078\u79FB\u52D5\u3059\u308B\u304B\u3001\u30AB\u30C3\u30B3\u5185\u306E\u88DC\u8DB3\u3092\u898B\u76F4\u3057\u3066\u304F\u3060\u3055\u3044\u3002'
    HintParen    = Decode-U '\u5168\u89D2\u30AB\u30C3\u30B3 `\uFF08\uFF09` \u307E\u305F\u306F\u534A\u89D2\u30AB\u30C3\u30B3 `()` \u306E\u3069\u3061\u3089\u304B\u306B\u7D71\u4E00\u3057\u3066\u304F\u3060\u3055\u3044\u3002'
    HintSym      = Decode-U '\u5168\u89D2\u8A18\u53F7\uFF08`\uFF1A`/`\uFF01`/`\uFF1F`/`\uFF06`\uFF09\u3068\u534A\u89D2\u8A18\u53F7\uFF08`:`/`!`/`?`/`&`\uFF09\u3092\u898F\u7D04\u306B\u5408\u308F\u305B\u3066\u7D71\u4E00\u3057\u3066\u304F\u3060\u3055\u3044\u3002'
    HintTone     = Decode-U '\u540C\u4E00\u30E1\u30C3\u30BB\u30FC\u30B8\u5185\u3067\u300C\u3067\u3059\u30FB\u307E\u3059\u300D\u8ABF\u307E\u305F\u306F\u4F53\u8A00\u6B62\u3081\u306B\u7D71\u4E00\u3057\u3066\u304F\u3060\u3055\u3044\u3002'
    HintNoPeriod = Decode-U '\u8AAC\u660E\u30FB\u901A\u77E5\u30FB\u30A8\u30E9\u30FC\u6587\u306E\u672B\u5C3E\u306B `\u3002` \u3092\u4ED8\u4E0E\u3057\u3066\u304F\u3060\u3055\u3044\u3002'
    HintShortDot = Decode-U '\u898B\u51FA\u3057\u30FB\u30E9\u30D9\u30EB\u30FB\u30DC\u30BF\u30F3\u3067\u306F\u672B\u5C3E\u306E `\u3002` \u3092\u524A\u9664\u3059\u308B\u3053\u3068\u3092\u691C\u8A0E\u3057\u3066\u304F\u3060\u3055\u3044\u3002'
    HintTypo     = Decode-U '\u30C7\u30D5\u30A9\u30EB\u30C8\u5024\u306E\u610F\u5473\u3067\u3042\u308C\u3070 `\u65E2\u5B9A` \u3078\u4FEE\u6B63\u3057\u3066\u304F\u3060\u3055\u3044\u3002'
    HintTilde    = Decode-U '\u7BC4\u56F2\u8868\u8A18\u306F `\u301C` (U+301C) \u307E\u305F\u306F `~` \u306E\u3069\u3061\u3089\u304B\u3078\u7D71\u4E00\u3057\u3066\u304F\u3060\u3055\u3044\u3002'
    HintEllipsis = Decode-U '`...` \u307E\u305F\u306F `\u2026` \u306E\u3069\u3061\u3089\u304B\u3078\u7D71\u4E00\u3057\u3066\u304F\u3060\u3055\u3044\u3002'
    HintDupPunct = Decode-U '\u91CD\u8907\u3057\u3066\u3044\u308B\u53E5\u8AAD\u70B9\u3092 1 \u3064\u306B\u3057\u3066\u304F\u3060\u3055\u3044\u3002'
    HintOptBrk   = Decode-U '`\uFF08\u4EFB\u610F\uFF09` / `(\u4EFB\u610F)`\u3001`\uFF08\u5FC5\u9808\uFF09` / `(\u5FC5\u9808)` \u306E\u62EC\u5F27\u7A2E\u5225\u3068\u524D\u30B9\u30DA\u30FC\u30B9\u3092\u7D71\u4E00\u3057\u3066\u304F\u3060\u3055\u3044\u3002'
}

$CategoryOrder = @(
    $U.CatCommon,
    $U.CatDash,
    $U.CatUsers,
    $U.CatVfs,
    $U.CatRet,
    $U.CatStorage,
    "$($U.CatSetBase) 1",
    "$($U.CatSetBase) 2",
    "$($U.CatSetBase) 3",
    "$($U.CatSetBase) 4",
    "$($U.CatSetBase) 5",
    "$($U.CatSetBase) 6",
    "$($U.CatSetBase) 7",
    "$($U.CatSetBase) 8",
    "$($U.CatSetBase) 9",
    "$($U.CatSetBase) 10",
    $U.CatSetBase,
    $U.CatCert,
    $U.CatAdmin,
    $U.CatAudit,
    $U.CatBackup,
    $U.CatMod,
    $U.CatHelp,
    $U.CatBackend
)

# Resolve RepoRoot
if ([string]::IsNullOrWhiteSpace($RepoRoot)) {
    $RepoRoot = Split-Path -Parent $PSScriptRoot
}
$RepoRoot = (Resolve-Path $RepoRoot).Path

# Master extracted items list
$Items = New-Object System.Collections.Generic.List[object]

function Add-UiItem {
    param(
        [string]$Layer,
        [string]$Category,
        [string]$Kind,
        [string]$File,
        [int]$Line,
        [string]$Text,
        [string]$SubTag = ''
    )
    $clean = Normalize-DisplayText $Text
    if (Is-NoiseText $clean) { return }
    # Ignore pure code-like strings without Japanese unless explicitly tagged as UI label/nav/title
    $Items.Add([pscustomobject]@{
        Layer    = $Layer
        Category = $Category
        Kind     = $Kind
        File     = $File
        Line     = $Line
        Text     = $clean
        SubTag   = $SubTag
    })
}

# ============================================================================
# Category Mappers
# ============================================================================

function Get-CategoryFromScreenId {
    param([string]$ScreenId)
    switch ($ScreenId) {
        'SCR-001' { return $U.CatCommon }
        'SCR-002' { return $U.CatCommon }
        'SCR-003' { return $U.CatCommon }
        'SCR-010' { return $U.CatDash }
        'SCR-020' { return $U.CatUsers }
        'SCR-030' { return $U.CatVfs }
        'SCR-032' { return $U.CatStorage }
        'SCR-040' { return $U.CatSetBase }
        'SCR-041' { return $U.CatCert }
        'SCR-042' { return $U.CatAdmin }
        'SCR-043' { return $U.CatAudit }
        'SCR-044' { return $U.CatBackup }
        'SCR-045' { return $U.CatMod }
        'SCR-050' { return $U.CatHelp }
        default   { return $U.CatCommon }
    }
}

function Get-CategoryFromFilePath {
    param(
        [string]$RelPath,
        [string]$Layer
    )
    $name = [System.IO.Path]::GetFileName($RelPath).ToLowerInvariant()
    $lower = $RelPath.ToLowerInvariant()

    if ($Layer -eq $U.LayerWeb) {
        switch -Regex ($name) {
            '^app\.js$'                  { return $U.CatCommon }
            '^auth\.js$'                 { return $U.CatCommon }
            '^core\.js$'                 { return $U.CatCommon }
            '^dashboard\.js$'            { return $U.CatDash }
            '^maintenance\.js$'          { return $U.CatDash }
            '^users-groups\.js$'         { return $U.CatUsers }
            '^vfs.*\.js$'                { return $U.CatVfs }
            '^retention\.js$'            { return $U.CatRet }
            '^settings\.js$'             { return $U.CatSetBase }
            '^certificates.*\.js$'       { return $U.CatCert }
            '^admins\.js$'               { return $U.CatAdmin }
            '^security-logs\.js$'        { return $U.CatAudit }
            '^backups\.js$'              { return $U.CatBackup }
            '^modules.*\.js$'            { return $U.CatMod }
            '^update-notifications\.js$' { return $U.CatHelp }
            default                      { return $U.CatCommon }
        }
    }

    if ($Layer -eq $U.LayerDesktop) {
        switch -Regex ($name) {
            'dashboard|osservice|maintenance' { return $U.CatDash }
            'usersandgroups'                  { return $U.CatUsers }
            'vfs|aclmatrix|folderbrowser'     { return $U.CatVfs }
            'retention'                       { return $U.CatRet }
            'quota'                           { return $U.CatStorage }
            'settings|notifications'          { return $U.CatSetBase }
            'certificate|acme'                { return $U.CatCert }
            'adminusers'                      { return $U.CatAdmin }
            'auditlogs|logexport|ipblock'     { return $U.CatAudit }
            'backup'                          { return $U.CatBackup }
            'module'                          { return $U.CatMod }
            'help|releasenotesmarkdown'       { return $U.CatHelp }
            'auth|login|bootstrap|serverprofile|mainwindowviewmodel\.cs$|app\.axaml' { return $U.CatCommon }
            default                           { return $U.CatCommon }
        }
    }

    # Backend
    if ($lower -match '^src/modules/') { return $U.CatMod }
    switch -Regex ($name) {
        'module'                          { return $U.CatMod }
        'retention'                       { return $U.CatRet }
        'updatecheck|updateversion|systeminfo|releasenotes' { return $U.CatHelp }
        'backup'                          { return $U.CatBackup }
        'certificate|acme|zerossl|tlscert' { return $U.CatCert }
        'auditlog|logexport|logrotation|ipblock|securityandlogs' { return $U.CatAudit }
        'adminuser|auth|passkey|webauthn|totp|ed25519|password|lockout|session' { return $U.CatAdmin }
        'usersandgroups|ftpgroup'         { return $U.CatUsers }
        'vfs|filesystem|quota|storage|temp' { return $U.CatVfs }
        'notification|settings|bind|port' { return $U.CatSetBase }
        'dashboard|traffic|systemservice|maintenance' { return $U.CatDash }
        default                           { return $U.CatBackend }
    }
}

# ============================================================================
# Tracked Collections for Web vs Desktop Side-by-Side Comparison
# ============================================================================

$WebNavItems      = New-Object System.Collections.Generic.List[object]
$DesktopNavItems  = New-Object System.Collections.Generic.List[object]
$WebScreenHeads   = @{}
$DeskScreenHeads  = @{}
$WebSecSubmenu    = @{}
$WebSecHeads      = @{}
$DeskSecHeads     = @{}
$WebTabs          = @{}
$DeskTabs         = @{}

# ============================================================================
# 1. Extract Web UI: index.html
# ============================================================================

$indexPath = Join-Path $RepoRoot 'src/JinraiFTPD.Management.Api/wwwroot/index.html'
if (Test-Path $indexPath) {
    $rel = Get-RelativeRepoPath $RepoRoot $indexPath
    $raw = Read-Utf8Text $indexPath
    $lines = $raw -split "`r?`n"

    $currentCat = $U.CatCommon
    $currentScr = ''
    $inIgnoredBlock = $false
    $inComment = $false
    $inNav = $false
    $inRetSubSection = $false

    $attrRx = [regex]'(?<name>placeholder|title|aria-label|data-label|data-tooltip|data-help|alt)\s*=\s*"(?<val>[^"]*)"'
    $tagTextRx = [regex]'<(?<tag>[a-zA-Z0-9]+)(?<attrs>[^>]*)>(?<text>[^<]*)</\k<tag>>'

    for ($i = 0; $i -lt $lines.Count; $i++) {
        $lineNo = $i + 1
        $line = $lines[$i]

        # Handle multi-line script/style ignore
        if ($inIgnoredBlock) {
            if ($line -match '</(script|style)>') { $inIgnoredBlock = $false }
            continue
        }
        if ($line -match '<(script|style)\b' -and $line -notmatch '</(script|style)>') {
            $inIgnoredBlock = $true
            continue
        }
        $work = [regex]::Replace($line, '<(script|style)\b[\s\S]*?</(script|style)>', '')

        # Strip HTML comments while preserving state
        if ($inComment) {
            $endIdx = $work.IndexOf('-->')
            if ($endIdx -ge 0) {
                $work = $work.Substring($endIdx + 3)
                $inComment = $false
            } else {
                continue
            }
        }
        while ($work.Contains('<!--')) {
            $sIdx = $work.IndexOf('<!--')
            $eIdx = $work.IndexOf('-->', $sIdx + 4)
            if ($eIdx -ge 0) {
                $work = $work.Substring(0, $sIdx) + $work.Substring($eIdx + 3)
            } else {
                $work = $work.Substring(0, $sIdx)
                $inComment = $true
                break
            }
        }

        if ($work -match '<nav\s+id="sidebar"') {
            $inNav = $true
            $currentCat = $U.CatCommon
            $currentScr = 'NAV'
        }
        if ($inNav -and $work -match '</nav>') {
            $inNav = $false
        }

        # Detect screen section boundaries
        if ($work -match '<section\s+id="(SCR-\d+)"') {
            $currentScr = $Matches[1]
            $currentCat = Get-CategoryFromScreenId $currentScr
            $inRetSubSection = $false
        }
        # Detect SCR-040 sub-sections 1..10
        if ($work -match 'id="scr040-sec-(\d+)"') {
            $currentCat = "$($U.CatSetBase) $($Matches[1])"
        }
        # Detect Retention subsection inside SCR-032
        if ($currentScr -eq 'SCR-032' -and $work.Contains($U.RetMarker)) {
            $inRetSubSection = $true
            $currentCat = $U.CatRet
        }
        if ($work -match 'id="(folder-browser-modal|cert-revoke-modal|acme-wiz-abort-modal|admin-password-modal|server-restart-overlay|server-disconnected-overlay)"') {
            $modalId = $Matches[1]
            switch ($modalId) {
                'folder-browser-modal'      { $currentCat = $U.CatVfs }
                'cert-revoke-modal'         { $currentCat = $U.CatCert }
                'acme-wiz-abort-modal'      { $currentCat = $U.CatCert }
                'admin-password-modal'      { $currentCat = $U.CatAdmin }
                'server-restart-overlay'    { $currentCat = $U.CatDash }
                'server-disconnected-overlay' { $currentCat = $U.CatCommon }
            }
        }
        if ($work -match 'id="global-(maintenance|update)-banner"') {
            $currentCat = $U.CatCommon
        }

        # Capture sidebar nav buttons & submenu items
        if ($inNav) {
            if ($work -match 'data-scr="(SCR-\d+)"[^>]*>(?<inner>.*?)</button>') {
                $scrId = $Matches[1]
                $innerTxt = [System.Net.WebUtility]::HtmlDecode(([regex]::Replace($Matches['inner'], '<[^>]+>', ' ')))
                $innerTxt = Normalize-DisplayText ($innerTxt -replace '\s*NEW\s*$', '')
                if (-not [string]::IsNullOrEmpty($innerTxt)) {
                    $WebNavItems.Add([pscustomobject]@{ ScreenId = $scrId; Text = $innerTxt; Line = $lineNo })
                }
            }
            if ($work -match 'data-scr040-section="scr040-sec-(\d+)"[^>]*>(?<inner>[^<]+)</button>') {
                $secNo = $Matches[1]
                $secTxt = Normalize-DisplayText ([System.Net.WebUtility]::HtmlDecode($Matches['inner']))
                $WebSecSubmenu[$secNo] = $secTxt
            }
        }

        # Capture SCR-041 / SCR-044 tab buttons
        if ($work -match 'id="(cert-tab-btn-[a-z]+|backup-tab-btn-[a-z]+)"[^>]*>(?<inner>[^<]+)</button>') {
            $tabKey = $Matches[1]
            $WebTabs[$tabKey] = Normalize-DisplayText ([System.Net.WebUtility]::HtmlDecode($Matches['inner']))
        }

        # Capture Attributes
        foreach ($m in $attrRx.Matches($work)) {
            $attrName = $m.Groups['name'].Value
            $val = Normalize-DisplayText ([System.Net.WebUtility]::HtmlDecode($m.Groups['val'].Value))
            if (Is-NoiseText $val) { continue }
            $kind = switch ($attrName) {
                'placeholder'  { $U.KindPlaceholder }
                'title'        { $U.KindTooltip }
                'data-tooltip' { $U.KindTooltip }
                'data-help'    { $U.KindTooltip }
                'aria-label'   { $U.KindAttr }
                'data-label'   { $U.KindLabel }
                default        { $U.KindAttr }
            }
            Add-UiItem -Layer $U.LayerWeb -Category $currentCat -Kind $kind -File $rel -Line $lineNo -Text $val -SubTag $attrName
        }

        # Capture text inside tags (collapse inline phrasing tags inside same-line block/label elements first)
        $workCollapsed = [regex]::Replace($work, '</?(?:strong|b|em|i|code|small|u|kbd)\b[^>]*>', '')
        $lineWithoutAttrs = [regex]::Replace($workCollapsed, '<([a-zA-Z0-9]+)\b[^>]*>', '<$1>')
        foreach ($m in $tagTextRx.Matches($lineWithoutAttrs)) {
            $tag = $m.Groups['tag'].Value.ToLowerInvariant()
            $txt = Normalize-DisplayText ([System.Net.WebUtility]::HtmlDecode($m.Groups['text'].Value))
            if (Is-NoiseText $txt) { continue }
            if ($tag -in @('code', 'pre') -and -not (Has-Japanese $txt)) { continue }
            $kind = switch -Regex ($tag) {
                '^h[1-6]$'  { $U.KindHeading }
                '^button$'  { if ($inNav) { $U.KindNav } else { $U.KindButton } }
                '^label$'   { $U.KindLabel }
                '^th$'      { $U.KindLabel }
                '^option$'  { $U.KindLabel }
                default     { $U.KindText }
            }
            Add-UiItem -Layer $U.LayerWeb -Category $currentCat -Kind $kind -File $rel -Line $lineNo -Text $txt -SubTag $tag

            if ($tag -eq 'h2' -and $currentScr -match '^SCR-\d+$' -and -not $WebScreenHeads.ContainsKey($currentScr)) {
                $WebScreenHeads[$currentScr] = $txt
            }
            if ($tag -eq 'h3' -and $currentCat -match '^' + [regex]::Escape($U.CatSetBase) + ' (\d+)$') {
                $secNo = $Matches[1]
                if (-not $WebSecHeads.ContainsKey($secNo)) {
                    $WebSecHeads[$secNo] = $txt
                }
            }
        }

        # Catch standalone text segments between '>' and '<' that weren't matched by same-line <tag>...</tag>
        $parts = [regex]::Matches($workCollapsed, '>(?<txt>[^<>]+)<')
        $already = New-Object System.Collections.Generic.HashSet[string]
        foreach ($m in $tagTextRx.Matches($lineWithoutAttrs)) {
            [void]$already.Add((Normalize-DisplayText ([System.Net.WebUtility]::HtmlDecode($m.Groups['text'].Value))))
        }
        foreach ($pm in $parts) {
            $txt = Normalize-DisplayText ([System.Net.WebUtility]::HtmlDecode($pm.Groups['txt'].Value))
            if (Is-NoiseText $txt) { continue }
            if ($already.Contains($txt)) { continue }
            if ($txt -match '^[\u3001\u3002\)\uFF09]') { continue }
            if (-not (Has-Japanese $txt) -and $txt.Length -lt 2) { continue }
            Add-UiItem -Layer $U.LayerWeb -Category $currentCat -Kind $U.KindText -File $rel -Line $lineNo -Text $txt -SubTag 'text'
        }
    }
}

# ============================================================================
# 2. Extract Web UI: wwwroot/js/*.js
# ============================================================================

$jsTokenRx = [regex]::new(
    '(?<comment>//[^\n]*|/\*[\s\S]*?\*/)|(?<tmpl>`(?:\\.|[^`\\])*`)|(?<dstr>"(?:\\.|[^"\\\r\n])*")|(?<sstr>''(?:\\.|[^''\\\r\n])*'')',
    [System.Text.RegularExpressions.RegexOptions]::Compiled
)
$jsFiles = Get-ChildItem -Path (Join-Path $RepoRoot 'src/JinraiFTPD.Management.Api/wwwroot/js') -Filter '*.js' -File | Sort-Object Name

foreach ($f in $jsFiles) {
    $rel = Get-RelativeRepoPath $RepoRoot $f.FullName
    $raw = Read-Utf8Text $f.FullName
    $offsets = Get-LineOffsets $raw
    $lines = $raw -split "`r?`n"
    $cat = Get-CategoryFromFilePath $rel $U.LayerWeb

    foreach ($m in $jsTokenRx.Matches($raw)) {
        if ($m.Groups['comment'].Success) { continue }
        $rawLit = ''
        if ($m.Groups['tmpl'].Success) {
            $rawLit = $m.Groups['tmpl'].Value.Substring(1, $m.Groups['tmpl'].Value.Length - 2)
        } elseif ($m.Groups['dstr'].Success) {
            $rawLit = $m.Groups['dstr'].Value.Substring(1, $m.Groups['dstr'].Value.Length - 2)
        } elseif ($m.Groups['sstr'].Success) {
            $rawLit = $m.Groups['sstr'].Value.Substring(1, $m.Groups['sstr'].Value.Length - 2)
        } else {
            continue
        }

        $lineNo = Get-LineNumber $offsets $m.Index
        $srcLine = if ($lineNo -ge 1 -and $lineNo -le $lines.Count) { $lines[$lineNo - 1] } else { '' }
        if ($srcLine -match '\bconsole\.(log|warn|error|info|debug)\s*\(') { continue }
        if ($srcLine -match '\bnew RegExp\b') { continue }

        $val = Unescape-JsString $rawLit
        $valClean = Normalize-DisplayText $val
        if (Is-NoiseText $valClean) { continue }

        $hasJp = Has-Japanese $valClean
        $isExplicitUiEnglish = $false
        if (-not $hasJp) {
            if ($srcLine -match '(\.textContent|\.placeholder|\.title|setAttribute\s*\(\s*[''"](?:aria-label|data-label|title|placeholder)[''"]|^\s*(?:label|tooltip|displayName|description|title)\s*:|\b(?:confirm|alert|showToast|toast)\s*\()' -and $valClean -match '^[A-Za-z][A-Za-z0-9\s&/\-\.\(\):,\+]+$' -and $valClean.Length -le 60) {
                $isExplicitUiEnglish = $true
            }
        }
        if (-not $hasJp -and -not $isExplicitUiEnglish) { continue }

        # Skip pure HTML tag wrapper strings containing only markup/interpolations
        $plainNoTags = [regex]::Replace($valClean, '<[^>]+>', ' ')
        $plainNoTags = Normalize-DisplayText $plainNoTags
        if (Is-NoiseText $plainNoTags) { continue }
        if ($hasJp -and -not (Has-Japanese $plainNoTags)) { continue }

        # Determine kind from context
        $kind = $U.KindText
        if ($srcLine -match '\bconfirm\s*\(|\balert\s*\(') { $kind = $U.KindDialog }
        elseif ($srcLine -match 'placeholder\s*[:=]') { $kind = $U.KindPlaceholder }
        elseif ($srcLine -match 'tooltip|help\s*:|\.title\s*=') { $kind = $U.KindTooltip }
        elseif ($srcLine -match 'label\s*:|aria-label|data-label') { $kind = $U.KindLabel }
        elseif ($srcLine -match 'toast|setFeedback|setError|setMsg|setStatus|message\s*:|Error\(|errMsg|msg\s*=|banner') { $kind = $U.KindMessage }
        elseif ($srcLine -match 'button|btn') { $kind = $U.KindButton }

        # Strip embedded HTML tags in JS template strings for readability & clean punctuation checks
        $displayTxt = if ($valClean -match '<[a-zA-Z/]') {
            Normalize-DisplayText ([System.Net.WebUtility]::HtmlDecode($plainNoTags))
        } else {
            $valClean
        }

        Add-UiItem -Layer $U.LayerWeb -Category $cat -Kind $kind -File $rel -Line $lineNo -Text $displayTxt -SubTag 'js'
    }
}

# ============================================================================
# 3. Extract Desktop UI: *.axaml
# ============================================================================

$axamlFiles = Get-ChildItem -Path (Join-Path $RepoRoot 'src/JinraiFTPD.Desktop') -Recurse -Filter '*.axaml' -File |
    Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } | Sort-Object FullName

$axAttrRx = [regex]'(?<name>Text|Content|Header|Title|Watermark|PlaceholderText|ToolTip\.Tip|AutomationProperties\.Name|OffContent|OnContent)\s*=\s*"(?<val>[^"]*)"'
$axInnerRx = [regex]'<(?<tag>TextBlock|Run|Button|ComboBoxItem|Label|CheckBox|RadioButton|MenuItem|ToolTip)\b[^>]*>(?<txt>[^<]+)</\k<tag>>'

foreach ($f in $axamlFiles) {
    $rel = Get-RelativeRepoPath $RepoRoot $f.FullName
    $raw = Read-Utf8Text $f.FullName
    $lines = $raw -split "`r?`n"

    $currentCat = $U.CatCommon
    $currentScr = ''
    $inComment = $false

    for ($i = 0; $i -lt $lines.Count; $i++) {
        $lineNo = $i + 1
        $line = $lines[$i]

        # Track screen/section comments BEFORE stripping comments
        if ($line -match '<!--\s*(SCR-\d+)') {
            $currentScr = $Matches[1]
            $currentCat = Get-CategoryFromScreenId $currentScr
        }
        if ($line -match '<!--\s*' + [regex]::Escape($U.SecPrefix) + '\s*(\d+)\s*:') {
            $currentCat = "$($U.CatSetBase) $($Matches[1])"
        }
        if ($currentScr -eq 'SCR-032' -and $line.Contains($U.RetMarker)) {
            $currentCat = $U.CatRet
        }
        if ($line -match 'Server Folder Browser Modal') {
            $currentCat = $U.CatVfs
        }
        if ($line -match 'Certificate Revoke Confirmation Modal') {
            $currentCat = $U.CatCert
        }

        # Strip XML comments
        $work = $line
        if ($inComment) {
            $endIdx = $work.IndexOf('-->')
            if ($endIdx -ge 0) {
                $work = $work.Substring($endIdx + 3)
                $inComment = $false
            } else {
                continue
            }
        }
        while ($work.Contains('<!--')) {
            $sIdx = $work.IndexOf('<!--')
            $eIdx = $work.IndexOf('-->', $sIdx + 4)
            if ($eIdx -ge 0) {
                $work = $work.Substring(0, $sIdx) + $work.Substring($eIdx + 3)
            } else {
                $work = $work.Substring(0, $sIdx)
                $inComment = $true
                break
            }
        }

        foreach ($m in $axAttrRx.Matches($work)) {
            $attrName = $m.Groups['name'].Value
            $valRaw = $m.Groups['val'].Value
            if ($valRaw -match '^\{.*\}$') {
                if ($valRaw -match "StringFormat='([^']+)'") {
                    $fmtTxt = Normalize-DisplayText ([System.Net.WebUtility]::HtmlDecode($Matches[1]))
                    if (-not (Is-NoiseText $fmtTxt) -and (Has-Japanese $fmtTxt)) {
                        $fmtKind = if ($fmtTxt -match '[\?\uFF1F]$') { $U.KindDialog } else { $U.KindText }
                        Add-UiItem -Layer $U.LayerDesktop -Category $currentCat -Kind $fmtKind -File $rel -Line $lineNo -Text $fmtTxt -SubTag "$attrName`:StringFormat"
                    }
                }
                continue
            }
            $val = Normalize-DisplayText ([System.Net.WebUtility]::HtmlDecode($valRaw))
            if (Is-NoiseText $val) { continue }
            if ($val -match '^\{.*\}$') { continue }

            $kind = switch ($attrName) {
                'Watermark'                 { $U.KindPlaceholder }
                'PlaceholderText'           { $U.KindPlaceholder }
                'ToolTip.Tip'               { $U.KindTooltip }
                'Header'                    { $U.KindHeading }
                'Title'                     { $U.KindHeading }
                'AutomationProperties.Name' { $U.KindAttr }
                'Content'                   {
                    if ($work -match '<Button\b') { $U.KindButton }
                    elseif ($work -match '<(TabItem)\b') { $U.KindTab }
                    else { $U.KindLabel }
                }
                'Text'                      {
                    if ($work -match 'FontWeight="Bold"|FontSize="1[6-9]"|FontSize="2\d"') { $U.KindHeading } else { $U.KindText }
                }
                default                     { $U.KindLabel }
            }

            Add-UiItem -Layer $U.LayerDesktop -Category $currentCat -Kind $kind -File $rel -Line $lineNo -Text $val -SubTag $attrName

            # Capture Desktop screen headings & Server Settings section headings (check multi-line element context too)
            $ctx = $work
            if ($i + 1 -lt $lines.Count) { $ctx += ' ' + $lines[$i + 1] }
            if ($i + 2 -lt $lines.Count) { $ctx += ' ' + $lines[$i + 2] }
            if ($attrName -eq 'Text' -and $currentScr -match '^SCR-\d+$' -and $ctx -match 'FontSize="1[6-9]"|FontSize="2\d"' -and -not $DeskScreenHeads.ContainsKey($currentScr)) {
                $DeskScreenHeads[$currentScr] = $val
            }
            if ($attrName -eq 'Text' -and $val -match '^(\d{1,2})\.\s+' -and $currentCat -match '^' + [regex]::Escape($U.CatSetBase) + ' (\d+)$') {
                $secNo = $Matches[1]
                if (-not $DeskSecHeads.ContainsKey($secNo)) {
                    $DeskSecHeads[$secNo] = $val
                }
            }
            if ($attrName -eq 'Content' -and $work -match '<Button\b' -and $currentScr -in @('SCR-041', 'SCR-044')) {
                if ($val -match '^(?:\u7121\u6599|\u65E2\u5B58|ACME|\u30D0\u30C3\u30AF\u30A2\u30C3\u30D7|\u5B9A\u671F\u81EA\u52D5|\u30B5\u30FC\u30D0\u30FC\u5185|\u30EA\u30B9\u30C8\u30A2)') {
                    $key = "$currentScr`:$lineNo"
                    $DeskTabs[$key] = $val
                }
            }
        }

        foreach ($m in $axInnerRx.Matches($work)) {
            $tag = $m.Groups['tag'].Value
            $txtRaw = $m.Groups['txt'].Value
            if ($txtRaw -match '^\{.*\}$') { continue }
            $txt = Normalize-DisplayText ([System.Net.WebUtility]::HtmlDecode($txtRaw))
            if (Is-NoiseText $txt) { continue }
            $kind = if ($tag -eq 'Button') { $U.KindButton } elseif ($tag -eq 'ToolTip') { $U.KindTooltip } else { $U.KindText }
            Add-UiItem -Layer $U.LayerDesktop -Category $currentCat -Kind $kind -File $rel -Line $lineNo -Text $txt -SubTag $tag
        }
    }
}

# ============================================================================
# 4. Extract C# Strings: Desktop (*.cs) & Backend (*.cs)
# ============================================================================

$csTokenRx = [regex]::new(
    '(?<comment>//[^\n]*|/\*[\s\S]*?\*/)|(?<raw>\$?"""[\s\S]*?""")|(?<iverb>\$@"(?:""|\{[^{}]*\}|[^"])*"|@\$"(?:""|\{[^{}]*\}|[^"])*")|(?<verb>@"(?:""|[^"])*")|(?<interp>\$"(?:\\.|(?:\{[^{}\r\n]*\})|[^"\\\r\n])*")|(?<str>"(?:\\.|[^"\\\r\n])*")|(?<char>''(?:\\.|[^''\\])*'')',
    [System.Text.RegularExpressions.RegexOptions]::Compiled
)

function Extract-CSharpFile {
    param(
        [string]$FullPath,
        [string]$Layer
    )
    $rel = Get-RelativeRepoPath $RepoRoot $FullPath
    $raw = Read-Utf8Text $FullPath
    if (-not (Has-Japanese $raw) -and $rel -notmatch 'MainWindowViewModel\.cs$|Module\.cs$') {
        return
    }
    $offsets = Get-LineOffsets $raw
    $lines = $raw -split "`r?`n"
    $defaultCat = Get-CategoryFromFilePath $rel $Layer

    foreach ($m in $csTokenRx.Matches($raw)) {
        if ($m.Groups['comment'].Success -or $m.Groups['char'].Success) { continue }
        $isVerb = $false
        $rawLit = ''
        if ($m.Groups['raw'].Success) {
            $v = $m.Groups['raw'].Value
            if ($v.StartsWith('$"""')) { $rawLit = $v.Substring(4, $v.Length - 7) }
            else { $rawLit = $v.Substring(3, $v.Length - 6) }
            $isVerb = $true
        } elseif ($m.Groups['iverb'].Success) {
            $rawLit = $m.Groups['iverb'].Value.Substring(3, $m.Groups['iverb'].Value.Length - 4)
            $isVerb = $true
        } elseif ($m.Groups['verb'].Success) {
            $rawLit = $m.Groups['verb'].Value.Substring(2, $m.Groups['verb'].Value.Length - 3)
            $isVerb = $true
        } elseif ($m.Groups['interp'].Success) {
            $rawLit = $m.Groups['interp'].Value.Substring(2, $m.Groups['interp'].Value.Length - 3)
        } elseif ($m.Groups['str'].Success) {
            $rawLit = $m.Groups['str'].Value.Substring(1, $m.Groups['str'].Value.Length - 2)
        } else {
            continue
        }

        $lineNo = Get-LineNumber $offsets $m.Index
        $srcLine = if ($lineNo -ge 1 -and $lineNo -le $lines.Count) { $lines[$lineNo - 1] } else { '' }

        # Skip logger calls and debug/console diagnostics
        if ($srcLine -match '\b(LogInformation|LogWarning|LogError|LogDebug|LogTrace|LogCritical|_logger\.Log|logger\.Log|Debug\.WriteLine|Trace\.WriteLine)\b') { continue }

        $val = Normalize-DisplayText (Unescape-CSharpString $rawLit $isVerb)
        if (Is-NoiseText $val) { continue }
        if (-not (Has-Japanese $val)) { continue }

        $cat = $defaultCat
        # Capture Desktop nav items from MainWindowViewModel.cs
        if ($rel -eq 'src/JinraiFTPD.Desktop/ViewModels/MainWindowViewModel.cs' -and $srcLine -match 'new\(\s*"(SCR-\d+)"\s*,\s*"([^"]+)"\s*\)') {
            $navScr = $Matches[1]
            $navTxt = $Matches[2]
            $DesktopNavItems.Add([pscustomobject]@{ ScreenId = $navScr; Text = $navTxt; Line = $lineNo })
            $cat = $U.CatCommon
            Add-UiItem -Layer $Layer -Category $cat -Kind $U.KindNav -File $rel -Line $lineNo -Text $val -SubTag $navScr
            continue
        }

        # Determine kind
        $kind = $U.KindMessage
        if ($rel -match 'src/Modules/' -and $srcLine -match '\b(DisplayName|Description)\s*:|\bDisplayName\s*=>|\bDescription\s*=>') {
            $kind = $U.KindMeta
        } elseif ($srcLine -match '\b(DisplayName|Description)\s*=>|\bDisplayName\s*:\s*"') {
            $kind = $U.KindMeta
        } elseif ($srcLine -match '(Tooltip|ToolTip|HelpText|Hint|Description)\s*(=>|[:=])') {
            $kind = $U.KindTooltip
        } elseif ($srcLine -match '(Label|Title|Header|DisplayName|BadgeText)\s*(=>|[:=])') {
            $kind = $U.KindLabel
        } elseif ($srcLine -match '(Placeholder|Watermark)\s*(=>|[:=])') {
            $kind = $U.KindPlaceholder
        } elseif ($srcLine -match '(Confirm|Dialog|Prompt)') {
            $kind = $U.KindDialog
        } elseif ($srcLine -match 'WithMessage\s*\(|BadRequest|Problem\(|errors\.Add|Message\s*[:=]|ErrorMessage\s*[:=]|StatusMessage|FeedbackMessage|throw\s+new') {
            $kind = $U.KindMessage
        } elseif ($Layer -eq $U.LayerDesktop -and $srcLine -match 'Button|Command') {
            $kind = $U.KindLabel
        }

        Add-UiItem -Layer $Layer -Category $cat -Kind $kind -File $rel -Line $lineNo -Text $val -SubTag 'cs'
    }
}

# Desktop .cs files
$deskCsFiles = Get-ChildItem -Path (Join-Path $RepoRoot 'src/JinraiFTPD.Desktop') -Recurse -Filter '*.cs' -File |
    Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } | Sort-Object FullName
foreach ($f in $deskCsFiles) {
    Extract-CSharpFile -FullPath $f.FullName -Layer $U.LayerDesktop
}

# Backend .cs files
$backendRoots = @(
    (Join-Path $RepoRoot 'src/Modules'),
    (Join-Path $RepoRoot 'src/JinraiFTPD.Management.Api'),
    (Join-Path $RepoRoot 'src/JinraiFTPD.Application'),
    (Join-Path $RepoRoot 'src/JinraiFTPD.Core'),
    (Join-Path $RepoRoot 'src/JinraiFTPD.Contracts'),
    (Join-Path $RepoRoot 'src/JinraiFTPD.Host/Auth'),
    (Join-Path $RepoRoot 'src/JinraiFTPD.Host/Modules')
)
$backendCsFiles = foreach ($root in $backendRoots) {
    if (Test-Path $root) {
        Get-ChildItem -Path $root -Recurse -Filter '*.cs' -File |
            Where-Object { $_.FullName -notmatch '[\\/](bin|obj|wwwroot)[\\/]' }
    }
}
$backendCsFiles = $backendCsFiles | Sort-Object FullName -Unique
foreach ($f in $backendCsFiles) {
    Extract-CSharpFile -FullPath $f.FullName -Layer $U.LayerBackend
}

# ============================================================================
# 5. Anomaly Detection (Section 1)
# ============================================================================

$IssuesCp     = New-Object System.Collections.Generic.List[object]
$IssuesSym    = New-Object System.Collections.Generic.List[object]
$IssuesTone   = New-Object System.Collections.Generic.List[object]
$IssuesPeriod = New-Object System.Collections.Generic.List[object]
$IssuesMisc   = New-Object System.Collections.Generic.List[object]

$cpSeen     = New-Object System.Collections.Generic.HashSet[string]
$symSeen    = New-Object System.Collections.Generic.HashSet[string]
$toneSeen   = New-Object System.Collections.Generic.HashSet[string]
$periodSeen = New-Object System.Collections.Generic.HashSet[string]
$miscSeen   = New-Object System.Collections.Generic.HashSet[string]

$periodChar = Decode-U '\u3002'
$commaChar  = Decode-U '\u3001'
$fwOpenP    = Decode-U '\uFF08'
$fwCloseP   = Decode-U '\uFF09'
$fwColon    = Decode-U '\uFF1A'
$fwBang     = Decode-U '\uFF01'
$fwQ        = Decode-U '\uFF1F'
$fwAmp      = Decode-U '\uFF06'
$waveDash   = Decode-U '\u301C'
$fwTilde    = Decode-U '\uFF5E'
$ellipsis   = Decode-U '\u2026'

$statsSymbols = @{
    HalfParen  = 0; FullParen = 0
    HalfColon  = 0; FullColon = 0
    HalfAmp    = 0; FullAmp   = 0
    HalfBang   = 0; FullBang  = 0
    HalfQ      = 0; FullQ     = 0
    WaveDash   = 0; FwTilde   = 0; AsciiTilde = 0
    Dots3      = 0; Ellipsis  = 0
    OptHalf    = 0; OptFull   = 0
    ReqHalf    = 0; ReqFull   = 0
}

foreach ($item in $Items) {
    $rawTxt = $item.Text
    $loc = "$($item.File):$($item.Line)"
    $masked = Strip-UrlsForPunctCheck (Mask-Interpolations $rawTxt)

    # Global symbol counts (Japanese UI strings only to avoid counting pure English code labels)
    if (Has-Japanese $rawTxt) {
        if ($masked -match '\([^\)]*\)') { $statsSymbols.HalfParen++ }
        if ($masked -match "$fwOpenP[^$fwCloseP]*$fwCloseP") { $statsSymbols.FullParen++ }
        if ($masked -match ':') { $statsSymbols.HalfColon++ }
        if ($masked -match $fwColon) { $statsSymbols.FullColon++ }
        if ($masked -match '&') { $statsSymbols.HalfAmp++ }
        if ($masked -match $fwAmp) { $statsSymbols.FullAmp++ }
        if ($masked -match '!') { $statsSymbols.HalfBang++ }
        if ($masked -match $fwBang) { $statsSymbols.FullBang++ }
        if ($masked -match '\?') { $statsSymbols.HalfQ++ }
        if ($masked -match $fwQ) { $statsSymbols.FullQ++ }
        if ($masked -match $waveDash) { $statsSymbols.WaveDash++ }
        if ($masked -match $fwTilde) { $statsSymbols.FwTilde++ }
        if ($masked -match '~') { $statsSymbols.AsciiTilde++ }
        if ($masked -match '\.\.\.') { $statsSymbols.Dots3++ }
        if ($masked -match $ellipsis) { $statsSymbols.Ellipsis++ }
        if ($masked -match "\($($U.OptMarker)\)") { $statsSymbols.OptHalf++ }
        if ($masked -match "$fwOpenP$($U.OptMarker)$fwCloseP") { $statsSymbols.OptFull++ }
        if ($masked -match "\($($U.ReqMarker)\)") { $statsSymbols.ReqHalf++ }
        if ($masked -match "$fwOpenP$($U.ReqMarker)$fwCloseP") { $statsSymbols.ReqFull++ }
    }

    if (-not (Has-Japanese $rawTxt)) { continue }

    # 1.1 Closing parenthesis immediately followed by period
    if ($masked -match "\)$periodChar") {
        $key = "$loc|cpHalf|$rawTxt"
        if ($cpSeen.Add($key)) {
            $suggested = $rawTxt -replace "\)$periodChar", "$periodChar)"
            $IssuesCp.Add([pscustomobject]@{ Text = $rawTxt; Location = $loc; Layer = $item.Layer; Kind = $U.IssueCpHalf; Suggestion = $U.HintCp })
        }
    } elseif ($masked -match "$fwCloseP$periodChar") {
        $key = "$loc|cpFull|$rawTxt"
        if ($cpSeen.Add($key)) {
            $IssuesCp.Add([pscustomobject]@{ Text = $rawTxt; Location = $loc; Layer = $item.Layer; Kind = $U.IssueCpFull; Suggestion = $U.HintCp })
        }
    } elseif ($masked -match "(\)|$fwCloseP)\.(?!\.)") {
        $key = "$loc|cpDot|$rawTxt"
        if ($cpSeen.Add($key)) {
            $IssuesCp.Add([pscustomobject]@{ Text = $rawTxt; Location = $loc; Layer = $item.Layer; Kind = $U.IssueCpDot; Suggestion = $U.HintCp })
        }
    }

    # 1.2 Full-width vs Half-width mixing within the same string
    $hasHalfP = ($masked -match '\(' -and $masked -match '\)')
    $hasFullP = ($masked -match $fwOpenP -and $masked -match $fwCloseP)
    if ($hasHalfP -and $hasFullP) {
        $key = "$loc|paren|$rawTxt"
        if ($symSeen.Add($key)) {
            $IssuesSym.Add([pscustomobject]@{ Text = $rawTxt; Location = $loc; Layer = $item.Layer; Kind = $U.IssueParenMix; Suggestion = $U.HintParen })
        }
    }
    $mixedSym = $false
    if (($masked -match ':' -and $masked -match $fwColon) -or
        ($masked -match '&' -and $masked -match $fwAmp) -or
        ($masked -match '!' -and $masked -match $fwBang) -or
        ($masked -match '\?' -and $masked -match $fwQ)) {
        $mixedSym = $true
    }
    if ($mixedSym) {
        $key = "$loc|sym|$rawTxt"
        if ($symSeen.Add($key)) {
            $IssuesSym.Add([pscustomobject]@{ Text = $rawTxt; Location = $loc; Layer = $item.Layer; Kind = $U.IssueSymMix; Suggestion = $U.HintSym })
        }
    }

    # 1.3 Mixed tone within multi-sentence strings (desu/masu + taigendome)
    $sentences = @($masked -split $periodChar | ForEach-Object { $_.Trim() } | Where-Object { $_.Length -ge 4 -and (Has-Japanese $_) })
    if ($sentences.Count -ge 2) {
        $hasPolite = $false
        $hasPlain  = $false
        foreach ($s in $sentences) {
            $sNoParen = [regex]::Replace($s, "(\([^)]*\)|$fwOpenP[^$fwCloseP]*$fwCloseP)$", '').Trim()
            if ([string]::IsNullOrEmpty($sNoParen)) { continue }
            if ($sNoParen -match "$($U.DesuMasuPat)$") {
                $hasPolite = $true
            } elseif ($sNoParen -match '[\u4E00-\u9FFF\u30A0-\u30FF]$') {
                $hasPlain = $true
            }
        }
        if ($hasPolite -and $hasPlain) {
            $key = "$loc|tone|$rawTxt"
            if ($toneSeen.Add($key)) {
                $IssuesTone.Add([pscustomobject]@{ Text = $rawTxt; Location = $loc; Layer = $item.Layer; Kind = $U.IssueToneMix; Suggestion = $U.HintTone })
            }
        }
    }

    # 1.4 Trailing period inconsistencies
    $trimNoExpr = $masked.Trim()
    $endsWithPeriod = $trimNoExpr.EndsWith($periodChar)
    if (-not $endsWithPeriod -and $item.Kind -in @($U.KindMessage, $U.KindTooltip, $U.KindText, $U.KindDialog)) {
        if ($trimNoExpr.Length -ge 10 -and $trimNoExpr -match "$($U.DesuMasuPat)$" -and $trimNoExpr -notmatch '[\?\uFF1F!\uFF01:\uFF1A]$') {
            $key = "$loc|nop|$rawTxt"
            if ($periodSeen.Add($key)) {
                $IssuesPeriod.Add([pscustomobject]@{ Text = $rawTxt; Location = $loc; Layer = $item.Layer; Kind = $U.IssueNoPeriod; Suggestion = $U.HintNoPeriod })
            }
        }
    } elseif ($endsWithPeriod -and $item.Kind -in @($U.KindHeading, $U.KindButton, $U.KindNav, $U.KindTab, $U.KindLabel, $U.KindPlaceholder)) {
        if ($trimNoExpr.Length -le 24) {
            $key = "$loc|sd|$rawTxt"
            if ($periodSeen.Add($key)) {
                $IssuesPeriod.Add([pscustomobject]@{ Text = $rawTxt; Location = $loc; Layer = $item.Layer; Kind = $U.IssueShortDot; Suggestion = $U.HintShortDot })
            }
        }
    }

    # 1.5 Misc: typo, tilde, ellipsis, duplicate punct, (optional)/(required)
    if ($rawTxt.Contains($U.DefaultTypo)) {
        $key = "$loc|typo|$rawTxt"
        if ($miscSeen.Add($key)) {
            $isLegitCount = $rawTxt.Contains((Decode-U '\u898F\u5B9A\u56DE\u6570'))
            $issueKind = if ($isLegitCount) { $U.IssueTypoCount } else { $U.IssueTypo }
            $issueHint = if ($isLegitCount) { Decode-U '\u300C\u898F\u5B9A\u56DE\u6570\u300D\u306F\u8A2D\u5B9A\u30EB\u30FC\u30EB\u4E0A\u306E\u56DE\u6570\u3068\u3057\u3066\u6B63\u7528\u53EF\u3002\u5FC5\u8981\u306B\u5FDC\u3058\u3066\u300C\u3057\u304D\u3044\u5024\u300D\u7B49\u3068\u306E\u7D71\u4E00\u3092\u691C\u8A0E\u3002' } else { $U.HintTypo }
            $IssuesMisc.Add([pscustomobject]@{ Text = $rawTxt; Location = $loc; Layer = $item.Layer; Kind = $issueKind; Suggestion = $issueHint })
        }
    }
    if (($masked -match $waveDash -and $masked -match '~') -or ($masked -match $fwTilde)) {
        $key = "$loc|tilde|$rawTxt"
        if ($miscSeen.Add($key)) {
            $IssuesMisc.Add([pscustomobject]@{ Text = $rawTxt; Location = $loc; Layer = $item.Layer; Kind = $U.IssueTilde; Suggestion = $U.HintTilde })
        }
    }
    if ($masked -match '\.\.\.' -and $masked -match $ellipsis) {
        $key = "$loc|ell|$rawTxt"
        if ($miscSeen.Add($key)) {
            $IssuesMisc.Add([pscustomobject]@{ Text = $rawTxt; Location = $loc; Layer = $item.Layer; Kind = $U.IssueEllipsis; Suggestion = $U.HintEllipsis })
        }
    }
    if ($masked -match "($periodChar$periodChar|$commaChar$commaChar|$periodChar$commaChar|$commaChar$periodChar)") {
        $key = "$loc|dup|$rawTxt"
        if ($miscSeen.Add($key)) {
            $IssuesMisc.Add([pscustomobject]@{ Text = $rawTxt; Location = $loc; Layer = $item.Layer; Kind = $U.IssueDupPunct; Suggestion = $U.HintDupPunct })
        }
    }
    if (($masked -match "\($($U.OptMarker)\)" -and $masked -match "$fwOpenP$($U.OptMarker)$fwCloseP") -or
        ($masked -match "\($($U.ReqMarker)\)" -and $masked -match "$fwOpenP$($U.ReqMarker)$fwCloseP")) {
        $key = "$loc|opt|$rawTxt"
        if ($miscSeen.Add($key)) {
            $IssuesMisc.Add([pscustomobject]@{ Text = $rawTxt; Location = $loc; Layer = $item.Layer; Kind = $U.IssueOptBracket; Suggestion = $U.HintOptBrk })
        }
    }
}

# ============================================================================
# 6. Terminology & Variation Analysis (Section 2.1)
# ============================================================================

$CuratedGroups = @(
    @{ Name = Decode-U '\u30E6\u30FC\u30B6\u30FC / \u30E6\u30FC\u30B6'; Variants = @(
        @{ Label = Decode-U '\u30E6\u30FC\u30B6\u30FC'; Pattern = Decode-U '\u30E6\u30FC\u30B6\u30FC' },
        @{ Label = Decode-U '\u30E6\u30FC\u30B6'; Pattern = Decode-U '\u30E6\u30FC\u30B6(?!\u30FC)' }
    )},
    @{ Name = Decode-U '\u30B5\u30FC\u30D0\u30FC / \u30B5\u30FC\u30D0'; Variants = @(
        @{ Label = Decode-U '\u30B5\u30FC\u30D0\u30FC'; Pattern = Decode-U '\u30B5\u30FC\u30D0\u30FC' },
        @{ Label = Decode-U '\u30B5\u30FC\u30D0'; Pattern = Decode-U '\u30B5\u30FC\u30D0(?!\u30FC)' }
    )},
    @{ Name = Decode-U '\u30D5\u30A9\u30EB\u30C0 / \u30D5\u30A9\u30EB\u30C0\u30FC / \u30C7\u30A3\u30EC\u30AF\u30C8\u30EA'; Variants = @(
        @{ Label = Decode-U '\u30D5\u30A9\u30EB\u30C0'; Pattern = Decode-U '\u30D5\u30A9\u30EB\u30C0(?!\u30FC)' },
        @{ Label = Decode-U '\u30D5\u30A9\u30EB\u30C0\u30FC'; Pattern = Decode-U '\u30D5\u30A9\u30EB\u30C0\u30FC' },
        @{ Label = Decode-U '\u30C7\u30A3\u30EC\u30AF\u30C8\u30EA'; Pattern = Decode-U '\u30C7\u30A3\u30EC\u30AF\u30C8\u30EA' }
    )},
    @{ Name = Decode-U '\u30ED\u30B0\u30A4\u30F3 / \u30B5\u30A4\u30F3\u30A4\u30F3'; Variants = @(
        @{ Label = Decode-U '\u30ED\u30B0\u30A4\u30F3'; Pattern = Decode-U '\u30ED\u30B0\u30A4\u30F3' },
        @{ Label = Decode-U '\u30B5\u30A4\u30F3\u30A4\u30F3'; Pattern = Decode-U '\u30B5\u30A4\u30F3\u30A4\u30F3' }
    )},
    @{ Name = Decode-U '\u30ED\u30B0\u30A2\u30A6\u30C8 / \u30B5\u30A4\u30F3\u30A2\u30A6\u30C8'; Variants = @(
        @{ Label = Decode-U '\u30ED\u30B0\u30A2\u30A6\u30C8'; Pattern = Decode-U '\u30ED\u30B0\u30A2\u30A6\u30C8' },
        @{ Label = Decode-U '\u30B5\u30A4\u30F3\u30A2\u30A6\u30C8'; Pattern = Decode-U '\u30B5\u30A4\u30F3\u30A2\u30A6\u30C8' }
    )},
    @{ Name = Decode-U '\u66F4\u65B0 / \u30A2\u30C3\u30D7\u30C7\u30FC\u30C8 / \u518D\u8AAD\u8FBC / \u518D\u8AAD\u307F\u8FBC\u307F / \u30EA\u30ED\u30FC\u30C9 / \u6700\u65B0\u5316'; Variants = @(
        @{ Label = Decode-U '\u66F4\u65B0'; Pattern = Decode-U '\u66F4\u65B0' },
        @{ Label = Decode-U '\u30A2\u30C3\u30D7\u30C7\u30FC\u30C8'; Pattern = Decode-U '\u30A2\u30C3\u30D7\u30C7\u30FC\u30C8' },
        @{ Label = Decode-U '\u518D\u8AAD\u8FBC'; Pattern = Decode-U '\u518D\u8AAD\u8FBC' },
        @{ Label = Decode-U '\u518D\u8AAD\u307F\u8FBC\u307F'; Pattern = Decode-U '\u518D\u8AAD\u307F\u8FBC\u307F' },
        @{ Label = Decode-U '\u30EA\u30ED\u30FC\u30C9'; Pattern = Decode-U '\u30EA\u30ED\u30FC\u30C9' },
        @{ Label = Decode-U '\u6700\u65B0\u5316'; Pattern = Decode-U '\u6700\u65B0\u5316' }
    )},
    @{ Name = Decode-U '\u524A\u9664 / \u30AF\u30EA\u30A2 / \u30EA\u30BB\u30C3\u30C8 / \u89E3\u9664 / \u7834\u68C4 / \u9664\u53BB'; Variants = @(
        @{ Label = Decode-U '\u524A\u9664'; Pattern = Decode-U '\u524A\u9664' },
        @{ Label = Decode-U '\u30AF\u30EA\u30A2'; Pattern = Decode-U '\u30AF\u30EA\u30A2' },
        @{ Label = Decode-U '\u30EA\u30BB\u30C3\u30C8'; Pattern = Decode-U '\u30EA\u30BB\u30C3\u30C8' },
        @{ Label = Decode-U '\u89E3\u9664'; Pattern = Decode-U '\u89E3\u9664' },
        @{ Label = Decode-U '\u7834\u68C4'; Pattern = Decode-U '\u7834\u68C4' },
        @{ Label = Decode-U '\u9664\u53BB'; Pattern = Decode-U '\u9664\u53BB' }
    )},
    @{ Name = Decode-U '\u6709\u52B9 / \u6709\u52B9\u5316 / ON'; Variants = @(
        @{ Label = Decode-U '\u6709\u52B9'; Pattern = Decode-U '\u6709\u52B9(?!\u5316)' },
        @{ Label = Decode-U '\u6709\u52B9\u5316'; Pattern = Decode-U '\u6709\u52B9\u5316' },
        @{ Label = 'ON'; Pattern = '\bON\b' }
    )},
    @{ Name = Decode-U '\u7121\u52B9 / \u7121\u52B9\u5316 / OFF'; Variants = @(
        @{ Label = Decode-U '\u7121\u52B9'; Pattern = Decode-U '\u7121\u52B9(?!\u5316)' },
        @{ Label = Decode-U '\u7121\u52B9\u5316'; Pattern = Decode-U '\u7121\u52B9\u5316' },
        @{ Label = 'OFF'; Pattern = '\bOFF\b' }
    )},
    @{ Name = Decode-U '\u4FDD\u5B58 / \u9069\u7528 / \u767B\u9332 / \u8FFD\u52A0 / \u4F5C\u6210'; Variants = @(
        @{ Label = Decode-U '\u4FDD\u5B58'; Pattern = Decode-U '\u4FDD\u5B58' },
        @{ Label = Decode-U '\u9069\u7528'; Pattern = Decode-U '\u9069\u7528' },
        @{ Label = Decode-U '\u767B\u9332'; Pattern = Decode-U '\u767B\u9332' },
        @{ Label = Decode-U '\u8FFD\u52A0'; Pattern = Decode-U '\u8FFD\u52A0' },
        @{ Label = Decode-U '\u4F5C\u6210'; Pattern = Decode-U '\u4F5C\u6210' }
    )},
    @{ Name = Decode-U '\u78BA\u8A8D / \u30C1\u30A7\u30C3\u30AF / \u691C\u8A3C / \u30C6\u30B9\u30C8 / \u758E\u901A\u78BA\u8A8D / \u63A5\u7D9A\u30C6\u30B9\u30C8'; Variants = @(
        @{ Label = Decode-U '\u78BA\u8A8D'; Pattern = Decode-U '(?<!\u758E\u901A)\u78BA\u8A8D' },
        @{ Label = Decode-U '\u30C1\u30A7\u30C3\u30AF'; Pattern = Decode-U '\u30C1\u30A7\u30C3\u30AF' },
        @{ Label = Decode-U '\u691C\u8A3C'; Pattern = Decode-U '\u691C\u8A3C' },
        @{ Label = Decode-U '\u30C6\u30B9\u30C8'; Pattern = Decode-U '(?<!\u63A5\u7D9A)\u30C6\u30B9\u30C8' },
        @{ Label = Decode-U '\u758E\u901A\u78BA\u8A8D'; Pattern = Decode-U '\u758E\u901A\u78BA\u8A8D' },
        @{ Label = Decode-U '\u63A5\u7D9A\u30C6\u30B9\u30C8'; Pattern = Decode-U '\u63A5\u7D9A\u30C6\u30B9\u30C8' }
    )},
    @{ Name = Decode-U '\u30AD\u30E3\u30F3\u30BB\u30EB / \u53D6\u6D88 / \u53D6\u308A\u6D88\u3057 / \u4E2D\u6B62'; Variants = @(
        @{ Label = Decode-U '\u30AD\u30E3\u30F3\u30BB\u30EB'; Pattern = Decode-U '\u30AD\u30E3\u30F3\u30BB\u30EB' },
        @{ Label = Decode-U '\u53D6\u6D88'; Pattern = Decode-U '\u53D6\u6D88' },
        @{ Label = Decode-U '\u53D6\u308A\u6D88\u3057'; Pattern = Decode-U '\u53D6\u308A\u6D88\u3057' },
        @{ Label = Decode-U '\u4E2D\u6B62'; Pattern = Decode-U '\u4E2D\u6B62' }
    )},
    @{ Name = Decode-U '\u65E2\u5B9A / \u30C7\u30D5\u30A9\u30EB\u30C8 / \u898F\u5B9A'; Variants = @(
        @{ Label = Decode-U '\u65E2\u5B9A'; Pattern = Decode-U '\u65E2\u5B9A' },
        @{ Label = Decode-U '\u30C7\u30D5\u30A9\u30EB\u30C8'; Pattern = Decode-U '\u30C7\u30D5\u30A9\u30EB\u30C8' },
        @{ Label = Decode-U '\u898F\u5B9A'; Pattern = Decode-U '\u898F\u5B9A' }
    )},
    @{ Name = Decode-U '\u30AF\u30A9\u30FC\u30BF / \u30AF\u30AA\u30FC\u30BF / Quota'; Variants = @(
        @{ Label = Decode-U '\u30AF\u30A9\u30FC\u30BF'; Pattern = Decode-U '\u30AF\u30A9\u30FC\u30BF' },
        @{ Label = Decode-U '\u30AF\u30AA\u30FC\u30BF'; Pattern = Decode-U '\u30AF\u30AA\u30FC\u30BF' },
        @{ Label = 'Quota'; Pattern = '\bQuota\b' }
    )},
    @{ Name = Decode-U '\u30D1\u30B9\u30AD\u30FC / Passkey'; Variants = @(
        @{ Label = Decode-U '\u30D1\u30B9\u30AD\u30FC'; Pattern = Decode-U '\u30D1\u30B9\u30AD\u30FC' },
        @{ Label = 'Passkey'; Pattern = '\bPasskey\b' }
    )},
    @{ Name = Decode-U '\u30D7\u30EC\u30FC\u30B9\u30DB\u30EB\u30C0 / \u30D7\u30EC\u30FC\u30B9\u30DB\u30EB\u30C0\u30FC'; Variants = @(
        @{ Label = Decode-U '\u30D7\u30EC\u30FC\u30B9\u30DB\u30EB\u30C0'; Pattern = Decode-U '\u30D7\u30EC\u30FC\u30B9\u30DB\u30EB\u30C0(?!\u30FC)' },
        @{ Label = Decode-U '\u30D7\u30EC\u30FC\u30B9\u30DB\u30EB\u30C0\u30FC'; Pattern = Decode-U '\u30D7\u30EC\u30FC\u30B9\u30DB\u30EB\u30C0\u30FC' }
    )},
    @{ Name = Decode-U '\u30D8\u30C3\u30C0 / \u30D8\u30C3\u30C0\u30FC'; Variants = @(
        @{ Label = Decode-U '\u30D8\u30C3\u30C0'; Pattern = Decode-U '\u30D8\u30C3\u30C0(?!\u30FC)' },
        @{ Label = Decode-U '\u30D8\u30C3\u30C0\u30FC'; Pattern = Decode-U '\u30D8\u30C3\u30C0\u30FC' }
    )},
    @{ Name = Decode-U '\u30D5\u30A3\u30EB\u30BF / \u30D5\u30A3\u30EB\u30BF\u30FC'; Variants = @(
        @{ Label = Decode-U '\u30D5\u30A3\u30EB\u30BF'; Pattern = Decode-U '\u30D5\u30A3\u30EB\u30BF(?!\u30FC)' },
        @{ Label = Decode-U '\u30D5\u30A3\u30EB\u30BF\u30FC'; Pattern = Decode-U '\u30D5\u30A3\u30EB\u30BF\u30FC' }
    )},
    @{ Name = Decode-U '\u30D1\u30E9\u30E1\u30FC\u30BF / \u30D1\u30E9\u30E1\u30FC\u30BF\u30FC'; Variants = @(
        @{ Label = Decode-U '\u30D1\u30E9\u30E1\u30FC\u30BF'; Pattern = Decode-U '\u30D1\u30E9\u30E1\u30FC\u30BF(?!\u30FC)' },
        @{ Label = Decode-U '\u30D1\u30E9\u30E1\u30FC\u30BF\u30FC'; Pattern = Decode-U '\u30D1\u30E9\u30E1\u30FC\u30BF\u30FC' }
    )},
    @{ Name = Decode-U '\u30D7\u30ED\u30D0\u30A4\u30C0 / \u30D7\u30ED\u30D0\u30A4\u30C0\u30FC'; Variants = @(
        @{ Label = Decode-U '\u30D7\u30ED\u30D0\u30A4\u30C0'; Pattern = Decode-U '\u30D7\u30ED\u30D0\u30A4\u30C0(?!\u30FC)' },
        @{ Label = Decode-U '\u30D7\u30ED\u30D0\u30A4\u30C0\u30FC'; Pattern = Decode-U '\u30D7\u30ED\u30D0\u30A4\u30C0\u30FC' }
    )},
    @{ Name = Decode-U '\u30D6\u30E9\u30A6\u30B6 / \u30D6\u30E9\u30A6\u30B6\u30FC'; Variants = @(
        @{ Label = Decode-U '\u30D6\u30E9\u30A6\u30B6'; Pattern = Decode-U '\u30D6\u30E9\u30A6\u30B6(?!\u30FC)' },
        @{ Label = Decode-U '\u30D6\u30E9\u30A6\u30B6\u30FC'; Pattern = Decode-U '\u30D6\u30E9\u30A6\u30B6\u30FC' }
    )},
    @{ Name = Decode-U '\u30A4\u30F3\u30B9\u30DA\u30AF\u30BF / \u30A4\u30F3\u30B9\u30DA\u30AF\u30BF\u30FC'; Variants = @(
        @{ Label = Decode-U '\u30A4\u30F3\u30B9\u30DA\u30AF\u30BF'; Pattern = Decode-U '\u30A4\u30F3\u30B9\u30DA\u30AF\u30BF(?!\u30FC)' },
        @{ Label = Decode-U '\u30A4\u30F3\u30B9\u30DA\u30AF\u30BF\u30FC'; Pattern = Decode-U '\u30A4\u30F3\u30B9\u30DA\u30AF\u30BF\u30FC' }
    )},
    @{ Name = Decode-U '\u6A29\u9650 / \u30A2\u30AF\u30BB\u30B9\u6A29'; Variants = @(
        @{ Label = Decode-U '\u6A29\u9650'; Pattern = Decode-U '\u6A29\u9650' },
        @{ Label = Decode-U '\u30A2\u30AF\u30BB\u30B9\u6A29'; Pattern = Decode-U '\u30A2\u30AF\u30BB\u30B9\u6A29' }
    )},
    @{ Name = Decode-U '\u30EA\u30B9\u30C8\u30A2 / \u5FA9\u5143'; Variants = @(
        @{ Label = Decode-U '\u30EA\u30B9\u30C8\u30A2'; Pattern = Decode-U '\u30EA\u30B9\u30C8\u30A2' },
        @{ Label = Decode-U '\u5FA9\u5143'; Pattern = Decode-U '\u5FA9\u5143' }
    )},
    @{ Name = Decode-U '\u30E2\u30B8\u30E5\u30FC\u30EB / \u30D7\u30E9\u30B0\u30A4\u30F3'; Variants = @(
        @{ Label = Decode-U '\u30E2\u30B8\u30E5\u30FC\u30EB'; Pattern = Decode-U '\u30E2\u30B8\u30E5\u30FC\u30EB' },
        @{ Label = Decode-U '\u30D7\u30E9\u30B0\u30A4\u30F3'; Pattern = Decode-U '\u30D7\u30E9\u30B0\u30A4\u30F3' }
    )},
    @{ Name = Decode-U '\u518D\u8D77\u52D5 / \u30EA\u30B9\u30BF\u30FC\u30C8'; Variants = @(
        @{ Label = Decode-U '\u518D\u8D77\u52D5'; Pattern = Decode-U '\u518D\u8D77\u52D5' },
        @{ Label = Decode-U '\u30EA\u30B9\u30BF\u30FC\u30C8'; Pattern = Decode-U '\u30EA\u30B9\u30BF\u30FC\u30C8' }
    )},
    @{ Name = Decode-U '\u505C\u6B62 / \u30B7\u30E3\u30C3\u30C8\u30C0\u30A6\u30F3'; Variants = @(
        @{ Label = Decode-U '\u505C\u6B62'; Pattern = Decode-U '\u505C\u6B62' },
        @{ Label = Decode-U '\u30B7\u30E3\u30C3\u30C8\u30C0\u30A6\u30F3'; Pattern = Decode-U '\u30B7\u30E3\u30C3\u30C8\u30C0\u30A6\u30F3' }
    )},
    @{ Name = Decode-U '\u30A8\u30E9\u30FC / \u5931\u6557'; Variants = @(
        @{ Label = Decode-U '\u30A8\u30E9\u30FC'; Pattern = Decode-U '\u30A8\u30E9\u30FC' },
        @{ Label = Decode-U '\u5931\u6557'; Pattern = Decode-U '\u5931\u6557' }
    )},
    @{ Name = Decode-U '\u8A2D\u5B9A / \u69CB\u6210'; Variants = @(
        @{ Label = Decode-U '\u8A2D\u5B9A'; Pattern = Decode-U '\u8A2D\u5B9A' },
        @{ Label = Decode-U '\u69CB\u6210'; Pattern = Decode-U '\u69CB\u6210' }
    )}
)

$VariantRows = New-Object System.Collections.Generic.List[object]
$coveredStems = New-Object System.Collections.Generic.HashSet[string]

foreach ($grp in $CuratedGroups) {
    $hits = New-Object System.Collections.Generic.List[object]
    $sampleLocs = New-Object System.Collections.Generic.List[string]
    foreach ($v in $grp.Variants) {
        $rx = [regex]::new($v.Pattern, [System.Text.RegularExpressions.RegexOptions]::Compiled)
        $cnt = 0
        $firstLoc = ''
        foreach ($it in $Items) {
            if (-not (Has-Japanese $it.Text) -and $v.Label -notmatch '^[A-Za-z]+$') { continue }
            $mc = $rx.Matches($it.Text).Count
            if ($mc -gt 0) {
                $cnt += $mc
                if ([string]::IsNullOrEmpty($firstLoc)) { $firstLoc = "$($it.File):$($it.Line)" }
            }
        }
        if ($cnt -gt 0) {
            $hits.Add([pscustomobject]@{ Label = $v.Label; Count = $cnt; FirstLoc = $firstLoc })
            if ($sampleLocs.Count -lt 3) { $sampleLocs.Add("$($v.Label): $firstLoc") }
            $stem = $v.Label -replace '\u30FC$', ''
            [void]$coveredStems.Add($stem)
        }
    }
    if ($hits.Count -ge 2) {
        $VariantRows.Add([pscustomobject]@{
            Group   = $grp.Name
            Source  = 'Curated'
            Hits    = $hits
            Samples = ($sampleLocs -join ', ')
        })
    }
}

# Automatic katakana trailing prolonged-sound-mark (ー) stemmer
$kataRx = [regex]::new('[\u30A1-\u30F6\u30FC]{3,}', [System.Text.RegularExpressions.RegexOptions]::Compiled)
$kataCounts = @{}
$kataFirstLoc = @{}
foreach ($it in $Items) {
    foreach ($m in $kataRx.Matches($it.Text)) {
        $w = $m.Value
        if ($kataCounts.ContainsKey($w)) {
            $kataCounts[$w]++
        } else {
            $kataCounts[$w] = 1
            $kataFirstLoc[$w] = "$($it.File):$($it.Line)"
        }
    }
}
$longMark = Decode-U '\u30FC'
foreach ($w in @($kataCounts.Keys | Sort-Object)) {
    if ($w.EndsWith($longMark)) { continue }
    $withLong = $w + $longMark
    if ($kataCounts.ContainsKey($withLong) -and -not $coveredStems.Contains($w)) {
        $hits = @(
            [pscustomobject]@{ Label = $w; Count = $kataCounts[$w]; FirstLoc = $kataFirstLoc[$w] },
            [pscustomobject]@{ Label = $withLong; Count = $kataCounts[$withLong]; FirstLoc = $kataFirstLoc[$withLong] }
        )
        $VariantRows.Add([pscustomobject]@{
            Group   = "$w / $withLong"
            Source  = 'Auto-Katakana'
            Hits    = $hits
            Samples = "$w`: $($kataFirstLoc[$w]), $withLong`: $($kataFirstLoc[$withLong])"
        })
    }
}

# ============================================================================
# 7. Web vs Desktop Comparison (Section 2.2)
# ============================================================================

$CompareRows = New-Object System.Collections.Generic.List[object]

# Nav items
$webNavMap = @{}
foreach ($n in $WebNavItems) { if (-not $webNavMap.ContainsKey($n.ScreenId)) { $webNavMap[$n.ScreenId] = $n.Text } }
$deskNavMap = @{}
foreach ($n in $DesktopNavItems) { if (-not $deskNavMap.ContainsKey($n.ScreenId)) { $deskNavMap[$n.ScreenId] = $n.Text } }
$allScrIds = @(@($webNavMap.Keys) + @($deskNavMap.Keys) | Sort-Object -Unique)
foreach ($sid in $allScrIds) {
    $w = if ($webNavMap.ContainsKey($sid)) { $webNavMap[$sid] } else { '(-)' }
    $d = if ($deskNavMap.ContainsKey($sid)) { $deskNavMap[$sid] } else { '(-)' }
    $note = if ($w -eq $d) { Decode-U '\u4E00\u81F4' } elseif ($w -eq '(-)' -or $d -eq '(-)') { Decode-U '\u7247\u65B9\u306E\u307F' } else { Decode-U '**\u5DEE\u7570\u3042\u308A**' }
    $CompareRows.Add([pscustomobject]@{ Area = "$sid ($(Get-CategoryFromScreenId $sid))"; Element = Decode-U '\u30B5\u30A4\u30C9\u30E1\u30CB\u30E5\u30FC'; Web = $w; Desktop = $d; Note = $note })
}

# Screen headings
$allHeadIds = @(@($WebScreenHeads.Keys) + @($DeskScreenHeads.Keys) | Sort-Object -Unique)
foreach ($sid in $allHeadIds) {
    $w = if ($WebScreenHeads.ContainsKey($sid)) { $WebScreenHeads[$sid] } else { '(-)' }
    $d = if ($DeskScreenHeads.ContainsKey($sid)) { $DeskScreenHeads[$sid] } else { '(-)' }
    $note = if ($w -eq $d) { Decode-U '\u4E00\u81F4' } elseif ($w -eq '(-)' -or $d -eq '(-)') { Decode-U '\u7247\u65B9\u306E\u307F' } else { Decode-U '**\u5DEE\u7570\u3042\u308A**' }
    $CompareRows.Add([pscustomobject]@{ Area = "$sid ($(Get-CategoryFromScreenId $sid))"; Element = Decode-U '\u753B\u9762\u898B\u51FA\u3057'; Web = $w; Desktop = $d; Note = $note })
}

# Server Settings sections 1..10 (including Web submenu!)
for ($sec = 1; $sec -le 10; $sec++) {
    $k = "$sec"
    $wSub = if ($WebSecSubmenu.ContainsKey($k)) { $WebSecSubmenu[$k] } else { '(-)' }
    $wHdr = if ($WebSecHeads.ContainsKey($k)) { $WebSecHeads[$k] } else { '(-)' }
    $dHdr = if ($DeskSecHeads.ContainsKey($k)) { $DeskSecHeads[$k] } else { '(-)' }
    $wCombined = if ($wSub -ne '(-)' -and $wSub -ne $wHdr) { "$wHdr (submenu: $wSub)" } else { $wHdr }
    $note = if ($wHdr -eq $dHdr -and ($wSub -eq '(-)' -or $wSub -eq $wHdr)) {
        Decode-U '\u4E00\u81F4'
    } elseif ($wHdr -eq $dHdr) {
        Decode-U '**Web \u30B5\u30D6\u30E1\u30CB\u30E5\u30FC\u3068\u5DEE\u7570**'
    } else {
        Decode-U '**\u5DEE\u7570\u3042\u308A**'
    }
    $CompareRows.Add([pscustomobject]@{ Area = "$($U.CatSetBase) $k"; Element = Decode-U '\u30BB\u30AF\u30B7\u30E7\u30F3\u898B\u51FA\u3057'; Web = $wCombined; Desktop = $dHdr; Note = $note })
}

# ============================================================================
# 8. Optional JSON Export (for Step 2 Reuse)
# ============================================================================

if (-not [string]::IsNullOrWhiteSpace($OutputJsonPath)) {
    $jsonFull = if ([System.IO.Path]::IsPathRooted($OutputJsonPath)) { $OutputJsonPath } else { Join-Path $RepoRoot $OutputJsonPath }
    $payload = [pscustomobject]@{
        GeneratedAt = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss zzz')
        Totals      = [pscustomobject]@{
            All     = $Items.Count
            Web     = ($Items | Where-Object { $_.Layer -eq $U.LayerWeb }).Count
            Desktop = ($Items | Where-Object { $_.Layer -eq $U.LayerDesktop }).Count
            Backend = ($Items | Where-Object { $_.Layer -eq $U.LayerBackend }).Count
        }
        SymbolStats = $statsSymbols
        Issues      = [pscustomobject]@{
            ClosingParenPeriod = $IssuesCp
            SymbolMixing       = $IssuesSym
            ToneMixing         = $IssuesTone
            TrailingPeriod     = $IssuesPeriod
            Misc               = $IssuesMisc
        }
        Variants    = $VariantRows
        Comparisons = $CompareRows
        Items       = $Items
    }
    $jsonText = $payload | ConvertTo-Json -Depth 6
    Write-Utf8Crlf -Path $jsonFull -Content $jsonText
}

# ============================================================================
# 9. Markdown Report Generation (docs/terminology/ui-text-inventory.md)
# ============================================================================

$webCount  = @($Items | Where-Object { $_.Layer -eq $U.LayerWeb }).Count
$deskCount = @($Items | Where-Object { $_.Layer -eq $U.LayerDesktop }).Count
$backCount = @($Items | Where-Object { $_.Layer -eq $U.LayerBackend }).Count
$uniqAll   = @($Items | Select-Object -ExpandProperty Text -Unique).Count
$uniqWeb   = @($Items | Where-Object { $_.Layer -eq $U.LayerWeb } | Select-Object -ExpandProperty Text -Unique).Count
$uniqDesk  = @($Items | Where-Object { $_.Layer -eq $U.LayerDesktop } | Select-Object -ExpandProperty Text -Unique).Count
$uniqBack  = @($Items | Where-Object { $_.Layer -eq $U.LayerBackend } | Select-Object -ExpandProperty Text -Unique).Count

if (-not $NoReport) {
    $reportFull = if ([System.IO.Path]::IsPathRooted($OutputReportPath)) { $OutputReportPath } else { Join-Path $RepoRoot $OutputReportPath }
    $sb = New-Object System.Text.StringBuilder

    [void]$sb.AppendLine((Decode-U '# UI \u6587\u8A00\u68DA\u5378\u3057\u30FB\u8868\u8A18\u3086\u308C\u8ABF\u67FB\u30EC\u30DD\u30FC\u30C8\uFF08v1.4.3 Step 1\uFF09'))
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine((Decode-U "- **\u751F\u6210\u65E5\u6642**: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz')"))
    [void]$sb.AppendLine((Decode-U '- **\u62BD\u51FA\u30B9\u30AF\u30EA\u30D7\u30C8**: `scripts/extract-ui-texts.ps1`'))
    [void]$sb.AppendLine((Decode-U '- **\u76EE\u7684**: Web UI / Desktop UI / \u30D0\u30C3\u30AF\u30A8\u30F3\u30C9\u306E\u5168 UI \u8868\u793A\u6587\u8A00\u3092\u7DB2\u7F85\u62BD\u51FA\u3057\u3001\u8868\u8A18\u3086\u308C\u30FB\u53E5\u8AAD\u70B9\u30FB\u6587\u4F53\u30FB\u753B\u9762\u9593\u5DEE\u7570\u3092\u6574\u7406\u3059\u308B\uFF08\u672C\u30B9\u30C6\u30C3\u30D7\u306F\u8ABF\u67FB\u306E\u307F\u3001\u65E2\u5B58\u30B3\u30FC\u30C9\u5909\u66F4\u306A\u3057\uFF09\u3002'))
    [void]$sb.AppendLine('')

    # Summary Table
    [void]$sb.AppendLine((Decode-U '## \u6982\u8981\u30B5\u30DE\u30EA\u30FC'))
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine((Decode-U '| \u30EC\u30A4\u30E4\u30FC | \u62BD\u51FA\u4EF6\u6570\uFF08\u5EF6\u3079\uFF09 | \u30E6\u30CB\u30FC\u30AF\u6587\u8A00\u6570 |'))
    [void]$sb.AppendLine('| :--- | ---: | ---: |')
    [void]$sb.AppendLine("| $($U.LayerWeb) | $webCount | $uniqWeb |")
    [void]$sb.AppendLine("| $($U.LayerDesktop) | $deskCount | $uniqDesk |")
    [void]$sb.AppendLine("| $($U.LayerBackend) | $backCount | $uniqBack |")
    [void]$sb.AppendLine((Decode-U "| **\u5408\u8A08** | **$($Items.Count)** | **$uniqAll** |"))
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine((Decode-U '| \u81EA\u52D5\u691C\u51FA\u30AB\u30C6\u30B4\u30EA | \u691C\u51FA\u4EF6\u6570 |'))
    [void]$sb.AppendLine('| :--- | ---: |')
    [void]$sb.AppendLine((Decode-U "| 1.1 \u9589\u3058\u30AB\u30C3\u30B3\u76F4\u5F8C\u306E\u53E5\u70B9\uFF08\uFF09\u3002 / )\u3002 / ). \u7B49\uFF09 | $($IssuesCp.Count) |"))
    [void]$sb.AppendLine((Decode-U "| 1.2 \u5168\u89D2\u30FB\u534A\u89D2\u30AB\u30C3\u30B3\uFF0F\u8A18\u53F7\u306E\u6DF7\u5728\uFF081 \u6587\u5B57\u5217\u5185\uFF09 | $($IssuesSym.Count) |"))
    [void]$sb.AppendLine((Decode-U "| 1.3 \u6587\u4F53\u6DF7\u5728\uFF08\u3067\u3059\u30FB\u307E\u3059\u8ABF\u3068\u4F53\u8A00\u6B62\u3081\uFF09 | $($IssuesTone.Count) |"))
    [void]$sb.AppendLine((Decode-U "| 1.4 \u672B\u5C3E\u53E5\u70B9 `\u3002` \u306E\u6709\u7121\u4E0D\u7D71\u4E00 | $($IssuesPeriod.Count) |"))
    [void]$sb.AppendLine((Decode-U "| 1.5 \u8AA4\u5B57\u30FB\u8A18\u53F7\uFF0F\u88DC\u8DB3\u30E9\u30D9\u30EB\u63FA\u308C\u5019\u88DC | $($IssuesMisc.Count) |"))
    [void]$sb.AppendLine((Decode-U "| 2.1 \u8868\u8A18\u3086\u308C\u30FB\u540C\u7FA9\u8A9E\u30B0\u30EB\u30FC\u30D7\uFF082 \u30D0\u30EA\u30A8\u30FC\u30B7\u30E7\u30F3\u4EE5\u4E0A\uFF09 | $($VariantRows.Count) |"))
    [void]$sb.AppendLine('')

    # Global symbol ratio table
    [void]$sb.AppendLine((Decode-U '### \u5168\u4F53\u306E\u8A18\u53F7\u4F7F\u7528\u50BE\u5411\uFF08\u65E5\u672C\u8A9E UI \u6587\u8A00\u5BFE\u8C61\uFF09'))
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine((Decode-U '| \u8A18\u53F7\u7A2E\u5225 | \u534A\u89D2 | \u5168\u89D2 | \u5099\u8003 |'))
    [void]$sb.AppendLine('| :--- | ---: | ---: | :--- |')
    [void]$sb.AppendLine((Decode-U "| \u30AB\u30C3\u30B3 `()` / `\uFF08\uFF09` | $($statsSymbols.HalfParen) | $($statsSymbols.FullParen) | \u4E21\u65B9\u591A\u7528\u3002Step 2 \u3067\u65B9\u91DD\u7D71\u4E00\u3092\u63A8\u5968 |"))
    [void]$sb.AppendLine((Decode-U "| \u30B3\u30ED\u30F3 `:` / `\uFF1A` | $($statsSymbols.HalfColon) | $($statsSymbols.FullColon) | URL\u30FB\u6642\u523B\u30FB\u66F8\u5F0F\u6307\u5B9A\u5B50\u3092\u9664\u5916 |"))
    [void]$sb.AppendLine((Decode-U "| \u30A2\u30F3\u30D1\u30B5\u30F3\u30C9 `&` / `\uFF06` | $($statsSymbols.HalfAmp) | $($statsSymbols.FullAmp) | \u898B\u51FA\u3057\u30FB\u30CA\u30D3\u3067\u6DF7\u5728\u3042\u308A |"))
    [void]$sb.AppendLine((Decode-U "| \u611F\u5606\u7B26 `!` / `\uFF01` | $($statsSymbols.HalfBang) | $($statsSymbols.FullBang) | - |"))
    [void]$sb.AppendLine((Decode-U "| \u7591\u554F\u7B26 `?` / `\uFF1F` | $($statsSymbols.HalfQ) | $($statsSymbols.FullQ) | - |"))
    [void]$sb.AppendLine((Decode-U "| \u6CE2\u30C0\u30C3\u30B7\u30E5 `\u301C` / `\uFF5E` / `~` | $($statsSymbols.AsciiTilde) | $($statsSymbols.WaveDash) (U+301C) / $($statsSymbols.FwTilde) (U+FF5E) | \u7BC4\u56F2\u8868\u8A18 |"))
    [void]$sb.AppendLine((Decode-U "| \u7701\u7565\u8A18\u53F7 `...` / `\u2026` | $($statsSymbols.Dots3) | $($statsSymbols.Ellipsis) | \u6BD4\u8F03 URL \u306F\u9664\u5916 |"))
    [void]$sb.AppendLine((Decode-U "| `(\u4EFB\u610F)` / `\uFF08\u4EFB\u610F\uFF09` | $($statsSymbols.OptHalf) | $($statsSymbols.OptFull) | \u30D5\u30A9\u30FC\u30E0\u88DC\u8DB3\u30E9\u30D9\u30EB |"))
    [void]$sb.AppendLine((Decode-U "| `(\u5FC5\u9808)` / `\uFF08\u5FC5\u9808\uFF09` | $($statsSymbols.ReqHalf) | $($statsSymbols.ReqFull) | \u30D5\u30A9\u30FC\u30E0\u88DC\u8DB3\u30E9\u30D9\u30EB |"))
    [void]$sb.AppendLine('')

    # Section 1
    [void]$sb.AppendLine((Decode-U '---'))
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine((Decode-U '## \u30BB\u30AF\u30B7\u30E7\u30F3 1\uFF1A\u81EA\u52D5\u691C\u51FA\u3055\u308C\u305F\u300C\u5C0F\u3055\u306A\u4FEE\u6B63\u5019\u88DC\uFF08\u53E5\u8AAD\u70B9\u30FB\u8A18\u53F7\u30FB\u6587\u4F53\uFF09\u300D\u4E00\u89A7'))
    [void]$sb.AppendLine('')

    function Write-IssueTable {
        param([string]$Heading, $List)
        [void]$sb.AppendLine("### $Heading ($($List.Count))")
        [void]$sb.AppendLine('')
        if ($List.Count -eq 0) {
            [void]$sb.AppendLine((Decode-U '\u691C\u51FA\u306A\u3057\u3002'))
            [void]$sb.AppendLine('')
            return
        }
        [void]$sb.AppendLine((Decode-U '| \u73FE\u5728\u306E\u6587\u8A00 | \u51FA\u73FE\u7B87\u6240 | \u9055\u548C\u611F\u306E\u7A2E\u985E | \u4FEE\u6B63\u6848 |'))
        [void]$sb.AppendLine('| :--- | :--- | :--- | :--- |')
        foreach ($row in $List) {
            [void]$sb.AppendLine("| $(Escape-MdCell $row.Text) | ``$($row.Location)`` ($($row.Layer)) | $(Escape-MdCell $row.Kind) | $(Escape-MdCell $row.Suggestion) |")
        }
        [void]$sb.AppendLine('')
    }

    Write-IssueTable (Decode-U '1.1 \u9589\u3058\u30AB\u30C3\u30B3\u76F4\u5F8C\u306E\u53E5\u70B9\uFF08`\uFF09\u3002` / `)\u3002` / `).` \u7B49\uFF09') $IssuesCp
    Write-IssueTable (Decode-U '1.2 \u5168\u89D2\u30FB\u534A\u89D2\u30AB\u30C3\u30B3\uFF0F\u8A18\u53F7\u306E\u6DF7\u5728\uFF081 \u6587\u5B57\u5217\u5185\uFF09') $IssuesSym
    Write-IssueTable (Decode-U '1.3 \u8AAC\u660E\u6587\u30FB\u901A\u77E5\u6587\u3067\u306E\u6587\u4F53\u6DF7\u5728\uFF08\u3067\u3059\u30FB\u307E\u3059\u8ABF vs \u4F53\u8A00\u6B62\u3081\uFF09') $IssuesTone
    Write-IssueTable (Decode-U '1.4 \u672B\u5C3E\u53E5\u70B9 `\u3002` \u306E\u6709\u7121\u4E0D\u7D71\u4E00') $IssuesPeriod
    Write-IssueTable (Decode-U '1.5 \u8AA4\u5B57\u30FB\u8A18\u53F7\uFF0F\u88DC\u8DB3\u30E9\u30D9\u30EB\u63FA\u308C\u5019\u88DC') $IssuesMisc

    # Section 2
    [void]$sb.AppendLine('---')
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine((Decode-U '## \u30BB\u30AF\u30B7\u30E7\u30F3 2\uFF1A\u8868\u8A18\u3086\u308C\u30FB\u540C\u7FA9\u8A9E\u30B0\u30EB\u30FC\u30D7\u4E00\u89A7'))
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine((Decode-U '### 2.1 \u7528\u8A9E\u30FB\u8868\u8A18\u3086\u308C\u30B0\u30EB\u30FC\u30D7\u6BD4\u8F03\u8868'))
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine((Decode-U '| \u30B0\u30EB\u30FC\u30D7 | \u691C\u51FA\u533A\u5206 | \u8868\u8A18\u30D0\u30EA\u30A8\u30FC\u30B7\u30E7\u30F3\u3068\u51FA\u73FE\u56DE\u6570 | \u4EE3\u8868\u51FA\u73FE\u7B87\u6240 |'))
    [void]$sb.AppendLine('| :--- | :--- | :--- | :--- |')
    foreach ($vr in $VariantRows) {
        $hitDesc = ($vr.Hits | ForEach-Object { "``$($_.Label)``: $($_.Count)" }) -join ' / '
        [void]$sb.AppendLine("| $(Escape-MdCell $vr.Group) | $($vr.Source) | $hitDesc | $(Escape-MdCell $vr.Samples) |")
    }
    [void]$sb.AppendLine('')

    [void]$sb.AppendLine((Decode-U '### 2.2 Web UI vs Desktop UI \u753B\u9762\u30FB\u6A5F\u80FD\u5225 \u6587\u8A00\u5BFE\u6BD4\u8868'))
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine((Decode-U '| \u753B\u9762\u30FB\u6A5F\u80FD | \u5BFE\u8C61\u8981\u7D20 | Web UI | Desktop UI | \u5DEE\u7570\u30FB\u5099\u8003 |'))
    [void]$sb.AppendLine('| :--- | :--- | :--- | :--- | :--- |')
    foreach ($cr in $CompareRows) {
        [void]$sb.AppendLine("| $(Escape-MdCell $cr.Area) | $(Escape-MdCell $cr.Element) | $(Escape-MdCell $cr.Web) | $(Escape-MdCell $cr.Desktop) | $($cr.Note) |")
    }
    [void]$sb.AppendLine('')

    # Section 3
    [void]$sb.AppendLine('---')
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine((Decode-U '## \u30BB\u30AF\u30B7\u30E7\u30F3 3\uFF1A\u753B\u9762\uFF0F\u6A5F\u80FD\u30AB\u30C6\u30B4\u30EA\u5225 \u5168 UI \u6587\u8A00\u30AB\u30BF\u30ED\u30B0'))
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine((Decode-U '\u203B \u540C\u4E00\u30AB\u30C6\u30B4\u30EA\u30FB\u540C\u4E00\u30EC\u30A4\u30E4\u30FC\u30FB\u540C\u4E00\u7A2E\u5225\u5185\u3067\u5B8C\u5168\u4E00\u81F4\u3059\u308B\u6587\u8A00\u306F 1 \u884C\u306B\u96C6\u7D04\u3057\u3001\u51FA\u73FE\u7B87\u6240\u3092\u6700\u5927 4 \u4EF6\uFF08\u8D85\u904E\u5206\u306F\u300C\u4ED6 N \u4EF6\u300D\uFF09\u3068\u3057\u3066\u8868\u793A\u3057\u3066\u3044\u307E\u3059\u3002'))
    [void]$sb.AppendLine('')

    foreach ($catName in $CategoryOrder) {
        $catItems = @($Items | Where-Object { $_.Category -eq $catName })
        if ($catItems.Count -eq 0) { continue }
        [void]$sb.AppendLine("### $catName ($($catItems.Count))")
        [void]$sb.AppendLine('')
        [void]$sb.AppendLine((Decode-U '| \u30EC\u30A4\u30E4\u30FC | \u7A2E\u5225 | \u6587\u8A00 | \u51FA\u73FE\u7B87\u6240 |'))
        [void]$sb.AppendLine('| :--- | :--- | :--- | :--- |')

        $grouped = $catItems | Group-Object -Property @{ Expression = { "$($_.Layer)`t$($_.Kind)`t$($_.Text)" } }
        $sorted = $grouped | Sort-Object {
            $g0 = $_.Group[0]
            $lo = switch ($g0.Layer) { $U.LayerWeb { '1' } $U.LayerDesktop { '2' } default { '3' } }
            "$lo|$($g0.File)|$($g0.Line.ToString('D5'))"
        }
        foreach ($g in $sorted) {
            $first = $g.Group[0]
            $locs = @($g.Group | ForEach-Object { "$($_.File):$($_.Line)" } | Select-Object -Unique)
            $locText = if ($locs.Count -le 4) {
                ($locs | ForEach-Object { "``$_``" }) -join ', '
            } else {
                $head = ($locs[0..3] | ForEach-Object { "``$_``" }) -join ', '
                "$head " + (Decode-U "\u4ED6 $($locs.Count - 4) \u4EF6")
            }
            [void]$sb.AppendLine("| $($first.Layer) | $($first.Kind) | $(Escape-MdCell $first.Text) | $locText |")
        }
        [void]$sb.AppendLine('')
    }

    Write-Utf8Crlf -Path $reportFull -Content $sb.ToString()
}

Write-Output ("EXTRACTED: Total={0} (Unique={1}), Web={2} ({3}), Desktop={4} ({5}), Backend={6} ({7})" -f $Items.Count, $uniqAll, $webCount, $uniqWeb, $deskCount, $uniqDesk, $backCount, $uniqBack)
Write-Output ("ISSUES: ClosingParenPeriod={0}, SymbolMixing={1}, ToneMixing={2}, TrailingPeriod={3}, Misc={4}, VariantGroups={5}" -f $IssuesCp.Count, $IssuesSym.Count, $IssuesTone.Count, $IssuesPeriod.Count, $IssuesMisc.Count, $VariantRows.Count)
if (-not $NoReport) {
    Write-Output "REPORT: $OutputReportPath"
}
