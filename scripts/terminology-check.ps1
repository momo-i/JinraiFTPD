<#
.SYNOPSIS
  Validate, auto-fix safe mechanical issues, and generate docs/glossary.md
  from the single-source-of-truth terminology file docs/terminology/glossary.json.
.DESCRIPTION
  File       : terminology-check.ps1
  Overview   : Terminology / punctuation / tone checker, safe fixer, and glossary generator for JinraiFTPD.
  Author     : momo-i
  Created    : 2026-12-26
  Updated    : 2026-12-26

  Note: Kept 100% pure ASCII (UTF-8 without BOM, CRLF) with \uXXXX escapes decoded
  at runtime so Windows PowerShell 5.1 (CP932) parses it identically everywhere.
#>
[CmdletBinding()]
param(
    [ValidateSet('check', 'fix', 'generate-docs')]
    [string]$Mode = 'check',
    [string]$RepoRoot = '',
    [string]$GlossaryPath = 'docs/terminology/glossary.json',
    [string]$GlossaryMdPath = 'docs/glossary.md',
    [switch]$GenerateGlossaryMd
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# ============================================================================
# Helpers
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

function Mask-Interpolations {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return '' }
    $t = [System.Text.RegularExpressions.Regex]::Replace($Text, '\$\{[^{}]*(?:\{[^{}]*\}[^{}]*)*\}', '__EXPR__')
    $t = [System.Text.RegularExpressions.Regex]::Replace($t, '\{\{[^}]+\}\}', '__EXPR__')
    $t = [System.Text.RegularExpressions.Regex]::Replace($t, '\{[A-Za-z_][A-Za-z0-9_.\[\]\(\),?:\s"-]*\}', '__EXPR__')
    $t = [System.Text.RegularExpressions.Regex]::Replace($t, '\{\d+(?::[^}]+)?\}', '__EXPR__')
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
    $t = [System.Text.RegularExpressions.Regex]::Replace($t, '\[::\]|::1', '__IP__')
    $t = [System.Text.RegularExpressions.Regex]::Replace($t, 'v?\d+\.\d+\.\d+\.\.\.v?\d+\.\d+\.\d+', '__RANGE__')
    return $t
}

function Has-Japanese {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return $false }
    return [System.Text.RegularExpressions.Regex]::IsMatch($Text, '[\u3040-\u309F\u30A0-\u30FF\u4E00-\u9FFF]')
}

function Escape-MdCell {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return '' }
    return ($Text -replace '\r\n|\r|\n', ' ').Replace('|', '\|')
}

# ============================================================================
# Unicode Constants (100% ASCII script safe on PS 5.1 CP932)
# ============================================================================

$U = @{
    UserNg        = Decode-U '\u30E6\u30FC\u30B6(?!\u30FC)'
    UserOk        = Decode-U '\u30E6\u30FC\u30B6\u30FC'
    ServerNg      = Decode-U '\u30B5\u30FC\u30D0(?!\u30FC)'
    ServerOk      = Decode-U '\u30B5\u30FC\u30D0\u30FC'
    FolderNg      = Decode-U '\u30D5\u30A9\u30EB\u30C0\u30FC'
    FolderOk      = Decode-U '\u30D5\u30A9\u30EB\u30C0'
    FilterNg      = Decode-U '\u30D5\u30A3\u30EB\u30BF(?!\u30FC)'
    FilterOk      = Decode-U '\u30D5\u30A3\u30EB\u30BF\u30FC'
    PhNg          = Decode-U '\u30D7\u30EC\u30FC\u30B9\u30DB\u30EB\u30C0(?!\u30FC)'
    PhOk          = Decode-U '\u30D7\u30EC\u30FC\u30B9\u30DB\u30EB\u30C0\u30FC'
    ReloadNg      = Decode-U '\u518D\u8AAD\u8FBC(?!\u307F)'
    ReloadOk      = Decode-U '\u518D\u8AAD\u307F\u8FBC\u307F'
    DefaultNg     = Decode-U '\u30C7\u30D5\u30A9\u30EB\u30C8'
    DefaultOk     = Decode-U '\u65E2\u5B9A'
    TypoNg        = Decode-U '\u898F\u5B9A(?!\u56DE\u6570)'
    TypoOk        = Decode-U '\u65E2\u5B9A'
    DiskQuotaOk   = Decode-U '\u30C7\u30A3\u30B9\u30AF\u30AF\u30A9\u30FC\u30BF'
    RestoreJp     = Decode-U '\u5FA9\u5143'
    RestoreOk     = Decode-U '\u30EA\u30B9\u30C8\u30A2'
    BackupCtx     = Decode-U '\u30D0\u30C3\u30AF\u30A2\u30C3\u30D7|\u30EA\u30B9\u30C8\u30A2|jfbak|\u30A2\u30FC\u30AB\u30A4\u30D6\u30D5\u30A1\u30A4\u30EB|\u8A2D\u5B9A\u5FA9\u5143|\u6697\u53F7\u5316'
    TechRestCtx   = Decode-U 'JSON|PendingOrder|\u30C9\u30E9\u30D5\u30C8|\u9806\u5E8F|\u30D1\u30FC\u30B9|\u72B6\u614B|\u30BB\u30C3\u30B7\u30E7\u30F3|\u63A5\u7D9A\u72B6\u614B|\u30A6\u30A3\u30F3\u30C9\u30A6|\u30C7\u30B7\u30EA\u30A2\u30E9\u30A4\u30BA|\u30E1\u30BF\u30C7\u30FC\u30BF'
    FwLp          = Decode-U '\uFF08'
    FwRp          = Decode-U '\uFF09'
    FwCol         = Decode-U '\uFF1A'
    FwAmp         = Decode-U '\uFF06'
    FwEll         = Decode-U '\u2026'
    FwTil         = Decode-U '\uFF5E'
    Period        = Decode-U '\u3002'
    Comma         = Decode-U '\u3001'
    DesuMasu      = Decode-U '(?:\u3067\u3059|\u307E\u3059|\u307E\u3057\u305F|\u307E\u305B\u3093|\u3067\u3057\u305F|\u304F\u3060\u3055\u3044|\u3067\u304D\u307E\u3059|\u306A\u308A\u307E\u3059|\u3042\u308A\u307E\u3059|\u3044\u307E\u3059|\u3057\u307E\u3059|\u3055\u308C\u307E\u3059|\u884C\u3044\u307E\u3059|\u304A\u304D\u307E\u3059|\u3067\u304D\u307E\u305B\u3093|\u3057\u3066\u304F\u3060\u3055\u3044)'
    KindMsg       = Decode-U '\u30E1\u30C3\u30BB\u30FC\u30B8'
    KindTip       = Decode-U '\u30C4\u30FC\u30EB\u30C1\u30C3\u30D7'
    KindTxt       = Decode-U '\u30C6\u30AD\u30B9\u30C8'
    KindDlg       = Decode-U '\u30C0\u30A4\u30A2\u30ED\u30B0'
    KindHead      = Decode-U '\u898B\u51FA\u3057'
    KindBtn       = Decode-U '\u30DC\u30BF\u30F3'
    KindNav       = Decode-U '\u30CA\u30D3'
    KindTab       = Decode-U '\u30BF\u30D6'
    KindLbl       = Decode-U '\u30E9\u30D9\u30EB'
    KindPh        = Decode-U '\u30D7\u30EC\u30FC\u30B9\u30DB\u30EB\u30C0\u30FC'
    Scr050Old     = Decode-U '\u30D0\u30FC\u30B8\u30E7\u30F3 & \u30B7\u30B9\u30C6\u30E0\u60C5\u5831'
    Sec4SubOld    = Decode-U '4. \u30ED\u30B0\u51FA\u529B\u30FB\u30ED\u30FC\u30C6\u30FC\u30B7\u30E7\u30F3'
    Scr045Cat     = Decode-U '\u30E2\u30B8\u30E5\u30FC\u30EB\u7BA1\u7406'
    HelpCat       = Decode-U '\u30D8\u30EB\u30D7\uFF06\u30D0\u30FC\u30B8\u30E7\u30F3\u60C5\u5831'
    MsgZero       = Decode-U 'OK: UI \u7528\u8A9E\u30FB\u53E5\u8AAD\u70B9\u30FB\u6587\u4F53\u30C1\u30A7\u30C3\u30AF\u3067\u9055\u53CD\u306F\u691C\u51FA\u3055\u308C\u307E\u305B\u3093\u3067\u3057\u305F (0 \u4EF6)\u3002'
    MsgFail       = Decode-U 'NG: \u9055\u53CD\u304C\u691C\u51FA\u3055\u308C\u307E\u3057\u305F'
    MsgFixed      = Decode-U '\u81EA\u52D5\u4FEE\u6B63\u5B8C\u4E86'
    MsgGen        = Decode-U '\u7528\u8A9E\u96C6\u30C9\u30AD\u30E5\u30E1\u30F3\u30C8\u3092\u751F\u6210\u3057\u307E\u3057\u305F'
}

if ([string]::IsNullOrWhiteSpace($RepoRoot)) {
    $RepoRoot = Split-Path -Parent $PSScriptRoot
}
$RepoRoot = (Resolve-Path $RepoRoot).Path
$glossaryFull = if ([System.IO.Path]::IsPathRooted($GlossaryPath)) { $GlossaryPath } else { Join-Path $RepoRoot $GlossaryPath }
$glossaryMdFull = if ([System.IO.Path]::IsPathRooted($GlossaryMdPath)) { $GlossaryMdPath } else { Join-Path $RepoRoot $GlossaryMdPath }

if (-not (Test-Path $glossaryFull)) {
    throw "Glossary file not found: $glossaryFull"
}
$Glossary = (Read-Utf8Text $glossaryFull) | ConvertFrom-Json

if ($GenerateGlossaryMd) {
    $Mode = 'generate-docs'
}

# ============================================================================
# Mode: generate-docs
# ============================================================================

if ($Mode -eq 'generate-docs') {
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine("# $(Decode-U 'JinraiFTPD UI \u7528\u8A9E\u96C6\u30FB\u30E9\u30A4\u30C6\u30A3\u30F3\u30B0\u898F\u7D04')")
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine((Decode-U '\u672C\u30C9\u30AD\u30E5\u30E1\u30F3\u30C8\u306F `docs/terminology/glossary.json` \u3092\u6B63\u672C\uFF08Single Source of Truth\uFF09\u3068\u3057\u3066 `scripts/terminology-check.ps1 -Mode generate-docs` \u306B\u3088\u308A\u81EA\u52D5\u751F\u6210\u3055\u308C\u3066\u3044\u307E\u3059\u3002'))
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine("- **Schema Version**: ``$($Glossary.schemaVersion)``")
    [void]$sb.AppendLine("- **Updated**: ``$($Glossary.updatedAt)``")
    [void]$sb.AppendLine('')

    # 1. Punctuation & style rules
    [void]$sb.AppendLine((Decode-U '## 1. \u53E5\u8AAD\u70B9\u30FB\u8A18\u53F7\u30FB\u6587\u4F53\u30EB\u30FC\u30EB'))
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine((Decode-U '| \u30EB\u30FC\u30EB\u7A2E\u5225 | \u5185\u5BB9 |'))
    [void]$sb.AppendLine('| :--- | :--- |')
    foreach ($fp in $Glossary.punctuationAndStyleRules.forbiddenPatterns) {
        $pats = ($fp.patterns | ForEach-Object { "``$_``" }) -join ' / '
        [void]$sb.AppendLine("| ``$($fp.id)`` ($pats) | $(Escape-MdCell $fp.description) |")
    }
    $halfList = ($Glossary.punctuationAndStyleRules.halfWidthUnified | ForEach-Object { "``$_``" }) -join ', '
    $fullList = ($Glossary.punctuationAndStyleRules.fullWidthMaintained | ForEach-Object { "``$_``" }) -join ', '
    [void]$sb.AppendLine("| $(Decode-U '\u534A\u89D2\u7D71\u4E00\u8A18\u53F7') | $halfList |")
    [void]$sb.AppendLine("| $(Decode-U '\u5168\u89D2\u7DAD\u6301\u8A18\u53F7') | $fullList |")
    [void]$sb.AppendLine("| $(Decode-U '\u8AAC\u660E\u6587\u30FB\u901A\u77E5\u30FB\u30A8\u30E9\u30FC\u30FB\u7A7A\u72B6\u614B') | $(Escape-MdCell $Glossary.punctuationAndStyleRules.toneRules.sentences) |")
    [void]$sb.AppendLine("| $(Decode-U '\u898B\u51FA\u3057\u30FB\u30E9\u30D9\u30EB\u30FB\u30C1\u30A7\u30C3\u30AF\u30DC\u30C3\u30AF\u30B9\u30FB\u30DC\u30BF\u30F3') | $(Escape-MdCell $Glossary.punctuationAndStyleRules.toneRules.labels) |")
    [void]$sb.AppendLine("| $(Decode-U '\u6587\u4F53\u6DF7\u5728') | $(Escape-MdCell $Glossary.punctuationAndStyleRules.toneRules.noMixing) |")
    [void]$sb.AppendLine('')

    # 2. Screen headings
    [void]$sb.AppendLine((Decode-U '## 2. \u753B\u9762\u898B\u51FA\u3057\u30FB\u30CA\u30D3\u30B2\u30FC\u30B7\u30E7\u30F3\u7D71\u4E00\u57FA\u6E96'))
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine((Decode-U '| \u753B\u9762 / \u8981\u7D20 | \u7D71\u4E00\u8868\u8A18 | \u5099\u8003 |'))
    [void]$sb.AppendLine('| :--- | :--- | :--- |')
    foreach ($sh in $Glossary.screenHeadingStandards) {
        [void]$sb.AppendLine("| ``$($sh.screenId)`` ($(Escape-MdCell $sh.element)) | **$(Escape-MdCell $sh.canonical)** | $(Escape-MdCell $sh.note) |")
    }
    [void]$sb.AppendLine('')

    # 3. Categorized glossary tables
    [void]$sb.AppendLine((Decode-U '## 3. \u7528\u8A9E\u7D71\u4E00\u30FB\u4F7F\u3044\u5206\u3051\u4E00\u89A7'))
    [void]$sb.AppendLine('')
    $categories = @($Glossary.terms | Select-Object -ExpandProperty category -Unique)
    foreach ($cat in $categories) {
        [void]$sb.AppendLine("### $cat")
        [void]$sb.AppendLine('')
        [void]$sb.AppendLine((Decode-U '| \u63A8\u5968\u7528\u8A9E | \u975E\u63A8\u5968\u30FBNG \u8868\u8A18 | \u610F\u5473 | \u4F7F\u3044\u5206\u3051\u30FB\u904B\u7528\u30E1\u30E2 |'))
        [void]$sb.AppendLine('| :--- | :--- | :--- | :--- |')
        foreach ($t in ($Glossary.terms | Where-Object { $_.category -eq $cat })) {
            $ngText = if ($t.ngTerms -and $t.ngTerms.Count -gt 0) {
                ($t.ngTerms | ForEach-Object { "``$_``" }) -join ', '
            } else {
                Decode-U '\u306A\u3057'
            }
            if ($t.exceptions -and $t.exceptions.Count -gt 0) {
                $excList = ($t.exceptions | ForEach-Object { "``$_``" }) -join ', '
                $ngText = "$ngText<br />$(Decode-U '\u4F8B\u5916: ')$excList"
            }
            [void]$sb.AppendLine("| **$(Escape-MdCell $t.term)** | $ngText | $(Escape-MdCell $t.meaning) | $(Escape-MdCell $t.usageNote) |")
        }
        [void]$sb.AppendLine('')
    }

    # 4. CLI section
    [void]$sb.AppendLine((Decode-U '## 4. \u81EA\u52D5\u30C1\u30A7\u30C3\u30AF\u30FB\u518D\u751F\u6210\u30B3\u30DE\u30F3\u30C9'))
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine((Decode-U 'UI \u6587\u8A00\u3092\u5909\u66F4\u3057\u305F\u969B\u306F\u3001\u5FC5\u305A\u4EE5\u4E0B\u306E\u30C1\u30A7\u30C3\u30AF\u304C\u9055\u53CD 0 \u4EF6\uFF08\u7D42\u4E86\u30B3\u30FC\u30C9 0\uFF09\u3067\u901A\u308B\u3053\u3068\u3092\u78BA\u8A8D\u3057\u3066\u304F\u3060\u3055\u3044\u3002'))
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('```powershell')
    [void]$sb.AppendLine('powershell -NoProfile -ExecutionPolicy Bypass -File scripts/terminology-check.ps1 -Mode check')
    [void]$sb.AppendLine('powershell -NoProfile -ExecutionPolicy Bypass -File scripts/terminology-check.ps1 -Mode fix')
    [void]$sb.AppendLine('powershell -NoProfile -ExecutionPolicy Bypass -File scripts/terminology-check.ps1 -Mode generate-docs')
    [void]$sb.AppendLine('```')

    Write-Utf8Crlf -Path $glossaryMdFull -Content $sb.ToString()
    Write-Output "$($U.MsgGen): $GlossaryMdPath"
    exit 0
}

# ============================================================================
# Mode: fix (Deterministic mechanical replacements inside UI text/literals ONLY)
# ============================================================================

if ($Mode -eq 'fix') {
    function Apply-SafeStringFixes {
        param(
            [string]$Text,
            [bool]$IsMarkupAmp
        )
        if (-not (Has-Japanese $Text)) { return $Text }
        $t = $Text
        $t = $t.Replace($U.FwLp, '(').Replace($U.FwRp, ')').Replace($U.FwCol, ':').Replace($U.FwEll, '...').Replace($U.FwTil, (Decode-U '\u301C'))
        if ($IsMarkupAmp) {
            $t = $t.Replace($U.FwAmp, '&amp;')
        } else {
            $t = $t.Replace($U.FwAmp, '&')
        }
        $t = [regex]::Replace($t, $U.UserNg, $U.UserOk)
        $t = [regex]::Replace($t, $U.ServerNg, $U.ServerOk)
        $t = $t.Replace($U.FolderNg, $U.FolderOk)
        $t = [regex]::Replace($t, $U.FilterNg, $U.FilterOk)
        $t = [regex]::Replace($t, $U.PhNg, $U.PhOk)
        $t = [regex]::Replace($t, $U.ReloadNg, $U.ReloadOk)
        $t = $t.Replace($U.DefaultNg, $U.DefaultOk)
        $t = [regex]::Replace($t, $U.TypoNg, $U.TypoOk)
        $t = $t.Replace('DISK QUOTA', $U.DiskQuotaOk)
        return $t
    }

    $changedFiles = 0
    $changedTokens = 0

    # 1) HTML: index.html (attributes + text nodes outside comments/script/style)
    $indexPath = Join-Path $RepoRoot 'src/JinraiFTPD.Management.Api/wwwroot/index.html'
    if (Test-Path $indexPath) {
        $orig = Read-Utf8Text $indexPath
        $lines = $orig -split "`r?`n"
        $inIgnored = $false
        $inComment = $false
        $fileChanged = $false
        $htmlAttrRx = [regex]'((?:placeholder|title|aria-label|data-label|data-tooltip|data-help|alt)\s*=\s*")([^"]*)(")'
        $htmlTextRx = [regex]'(>)([^<>]+)(<)'

        for ($i = 0; $i -lt $lines.Count; $i++) {
            $line = $lines[$i]
            if ($inIgnored) {
                if ($line -match '</(script|style)>') { $inIgnored = $false }
                continue
            }
            if ($line -match '<(script|style)\b' -and $line -notmatch '</(script|style)>') {
                $inIgnored = $true
                continue
            }
            if ($inComment) {
                if ($line -match '-->') { $inComment = $false }
                continue
            }
            if ($line -match '<!--') {
                if ($line -notmatch '-->') { $inComment = $true }
                # Skip lines containing HTML comments to avoid mutating comment text
                continue
            }

            $updated = $htmlAttrRx.Replace($line, {
                param($m)
                $nv = Apply-SafeStringFixes -Text $m.Groups[2].Value -IsMarkupAmp $true
                if ($nv -ne $m.Groups[2].Value) { $script:changedTokens++; $script:fileChanged = $true }
                return $m.Groups[1].Value + $nv + $m.Groups[3].Value
            })
            $updated = $htmlTextRx.Replace($updated, {
                param($m)
                $nv = Apply-SafeStringFixes -Text $m.Groups[2].Value -IsMarkupAmp $true
                if ($nv -ne $m.Groups[2].Value) { $script:changedTokens++; $script:fileChanged = $true }
                return $m.Groups[1].Value + $nv + $m.Groups[3].Value
            })
            if ($updated -ne $line) {
                $lines[$i] = $updated
                $fileChanged = $true
            }
        }
        if ($fileChanged) {
            Write-Utf8Crlf -Path $indexPath -Content ($lines -join "`r`n")
            $changedFiles++
        }
    }

    # 2) AXAML: src/JinraiFTPD.Desktop/**/*.axaml (user-facing attributes + inner text outside comments)
    $axFiles = Get-ChildItem -Path (Join-Path $RepoRoot 'src/JinraiFTPD.Desktop') -Recurse -Filter '*.axaml' -File |
        Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }
    $axAttrRx = [regex]'((?:Text|Content|Header|Title|Watermark|PlaceholderText|ToolTip\.Tip|AutomationProperties\.Name|OffContent|OnContent)\s*=\s*")([^"]*)(")'
    $axInnerRx = [regex]'(<(?:TextBlock|Run|Button|ComboBoxItem|Label|CheckBox|RadioButton|MenuItem|ToolTip)\b[^>]*>)([^<]+)(</)'

    foreach ($f in $axFiles) {
        $orig = Read-Utf8Text $f.FullName
        $lines = $orig -split "`r?`n"
        $inComment = $false
        $fileChanged = $false
        for ($i = 0; $i -lt $lines.Count; $i++) {
            $line = $lines[$i]
            if ($inComment) {
                if ($line -match '-->') { $inComment = $false }
                continue
            }
            if ($line -match '<!--') {
                if ($line -notmatch '-->') { $inComment = $true }
                continue
            }
            $updated = $axAttrRx.Replace($line, {
                param($m)
                $rawVal = $m.Groups[2].Value
                if ($rawVal -match '^\{.*\}$') {
                    if ($rawVal -match "StringFormat='([^']+)'") {
                        $oldFmt = $Matches[1]
                        $newFmt = Apply-SafeStringFixes -Text $oldFmt -IsMarkupAmp $true
                        if ($newFmt -ne $oldFmt) {
                            $script:changedTokens++
                            return $m.Groups[1].Value + $rawVal.Replace("StringFormat='$oldFmt'", "StringFormat='$newFmt'") + $m.Groups[3].Value
                        }
                    }
                    return $m.Value
                }
                $nv = Apply-SafeStringFixes -Text $rawVal -IsMarkupAmp $true
                if ($nv -ne $rawVal) { $script:changedTokens++ }
                return $m.Groups[1].Value + $nv + $m.Groups[3].Value
            })
            $updated = $axInnerRx.Replace($updated, {
                param($m)
                $rawVal = $m.Groups[2].Value
                if ($rawVal -match '^\{.*\}$') { return $m.Value }
                $nv = Apply-SafeStringFixes -Text $rawVal -IsMarkupAmp $true
                if ($nv -ne $rawVal) { $script:changedTokens++ }
                return $m.Groups[1].Value + $nv + $m.Groups[3].Value
            })
            if ($updated -ne $line) {
                $lines[$i] = $updated
                $fileChanged = $true
            }
        }
        if ($fileChanged) {
            Write-Utf8Crlf -Path $f.FullName -Content ($lines -join "`r`n")
            $changedFiles++
        }
    }

    # 3) JS: wwwroot/js/*.js (string literals containing Japanese, outside comments/console)
    $jsTokenRx = [regex]::new(
        '(?<comment>//[^\n]*|/\*[\s\S]*?\*/)|(?<tmpl>`(?:\\.|[^`\\])*`)|(?<dstr>"(?:\\.|[^"\\\r\n])*")|(?<sstr>''(?:\\.|[^''\\\r\n])*'')',
        [System.Text.RegularExpressions.RegexOptions]::Compiled
    )
    $jsFiles = Get-ChildItem -Path (Join-Path $RepoRoot 'src/JinraiFTPD.Management.Api/wwwroot/js') -Filter '*.js' -File
    foreach ($f in $jsFiles) {
        $orig = Read-Utf8Text $f.FullName
        $fileChanged = $false
        $updated = $jsTokenRx.Replace($orig, {
            param($m)
            if ($m.Groups['comment'].Success) { return $m.Value }
            $val = $m.Value
            if (-not (Has-Japanese $val)) { return $val }
            # Don't corrupt HTML markup attributes inside template strings containing '&amp;'
            $nv = Apply-SafeStringFixes -Text $val -IsMarkupAmp $false
            if ($nv -ne $val) { $script:changedTokens++; $script:fileChanged = $true }
            return $nv
        })
        if ($fileChanged -or $updated -ne $orig) {
            Write-Utf8Crlf -Path $f.FullName -Content $updated
            $changedFiles++
        }
    }

    # 4) C#: Desktop + Backend (string literals containing Japanese, outside comments/logger)
    $csTokenRx = [regex]::new(
        '(?<comment>//[^\n]*|/\*[\s\S]*?\*/)|(?<raw>\$?"""[\s\S]*?""")|(?<iverb>\$@"(?:""|\{[^{}]*\}|[^"])*"|@\$"(?:""|\{[^{}]*\}|[^"])*")|(?<verb>@"(?:""|[^"])*")|(?<interp>\$"(?:\\.|(?:\{[^{}\r\n]*\})|[^"\\\r\n])*")|(?<str>"(?:\\.|[^"\\\r\n])*")|(?<char>''(?:\\.|[^''\\])*'')',
        [System.Text.RegularExpressions.RegexOptions]::Compiled
    )
    $csRoots = @(
        (Join-Path $RepoRoot 'src/JinraiFTPD.Desktop'),
        (Join-Path $RepoRoot 'src/Modules'),
        (Join-Path $RepoRoot 'src/JinraiFTPD.Management.Api'),
        (Join-Path $RepoRoot 'src/JinraiFTPD.Application'),
        (Join-Path $RepoRoot 'src/JinraiFTPD.Core'),
        (Join-Path $RepoRoot 'src/JinraiFTPD.Contracts'),
        (Join-Path $RepoRoot 'src/JinraiFTPD.Host/Auth'),
        (Join-Path $RepoRoot 'src/JinraiFTPD.Host/Modules')
    )
    $csFiles = foreach ($r in $csRoots) {
        if (Test-Path $r) {
            Get-ChildItem -Path $r -Recurse -Filter '*.cs' -File | Where-Object { $_.FullName -notmatch '[\\/](bin|obj|wwwroot)[\\/]' }
        }
    }
    $csFiles = $csFiles | Sort-Object FullName -Unique
    foreach ($f in $csFiles) {
        $orig = Read-Utf8Text $f.FullName
        if (-not (Has-Japanese $orig)) { continue }
        $fileChanged = $false
        $updated = $csTokenRx.Replace($orig, {
            param($m)
            if ($m.Groups['comment'].Success -or $m.Groups['char'].Success) { return $m.Value }
            $val = $m.Value
            if (-not (Has-Japanese $val)) { return $val }
            # Skip logger call lines
            $lineStart = $orig.LastIndexOf([char]10, [Math]::Max(0, $m.Index - 1)) + 1
            $lineEnd = $orig.IndexOf([char]10, $m.Index)
            if ($lineEnd -lt 0) { $lineEnd = $orig.Length }
            $lineText = $orig.Substring($lineStart, $lineEnd - $lineStart)
            if ($lineText -match '\b(LogInformation|LogWarning|LogError|LogDebug|LogTrace|LogCritical|_logger\.Log|logger\.Log|Debug\.WriteLine|Trace\.WriteLine)\b') {
                return $val
            }
            $nv = Apply-SafeStringFixes -Text $val -IsMarkupAmp $false
            if ($nv -ne $val) { $script:changedTokens++; $script:fileChanged = $true }
            return $nv
        })
        if ($fileChanged -or $updated -ne $orig) {
            Write-Utf8Crlf -Path $f.FullName -Content $updated
            $changedFiles++
        }
    }

    Write-Output "$($U.MsgFixed): files=$changedFiles, replacements=$changedTokens"
    exit 0
}

# ============================================================================
# Mode: check
# ============================================================================

$tmpJson = [System.IO.Path]::Combine([System.IO.Path]::GetTempPath(), "jinraiftpd-ui-texts-$([Guid]::NewGuid().ToString('N')).json")
$Violations = New-Object System.Collections.Generic.List[object]

try {
    $extractScript = Join-Path $PSScriptRoot 'extract-ui-texts.ps1'
    & $extractScript -RepoRoot $RepoRoot -OutputJsonPath $tmpJson -NoReport | Out-Null
    $data = (Read-Utf8Text $tmpJson) | ConvertFrom-Json

    # Precompile NG term matchers from glossary.json
    $termRules = New-Object System.Collections.Generic.List[object]
    foreach ($t in $Glossary.terms) {
        if (-not $t.ngTerms -or $t.ngTerms.Count -eq 0) { continue }
        foreach ($ng in $t.ngTerms) {
            $pat = if ($ng -match '^[A-Za-z0-9\s]+$') {
                '\b' + [regex]::Escape($ng) + '\b'
            } elseif ($ng -eq (Decode-U '\u30E6\u30FC\u30B6')) {
                $U.UserNg
            } elseif ($ng -eq (Decode-U '\u30AA\u30FC\u30CA\u30FC\u30E6\u30FC\u30B6')) {
                [regex]::Escape($ng) + (Decode-U '(?!\u30FC)')
            } elseif ($ng -eq (Decode-U '\u30B5\u30FC\u30D0')) {
                $U.ServerNg
            } elseif ($ng -eq (Decode-U '\u30D5\u30A3\u30EB\u30BF')) {
                $U.FilterNg
            } elseif ($ng -eq (Decode-U '\u30D7\u30EC\u30FC\u30B9\u30DB\u30EB\u30C0')) {
                $U.PhNg
            } elseif ($ng -eq (Decode-U '\u518D\u8AAD\u8FBC')) {
                $U.ReloadNg
            } elseif ($ng -eq (Decode-U '\u898F\u5B9A')) {
                $U.TypoNg
            } else {
                [regex]::Escape($ng)
            }
            $termRules.Add([pscustomobject]@{
                Preferred  = $t.term
                NgTerm     = $ng
                Regex      = [regex]::new($pat, [System.Text.RegularExpressions.RegexOptions]::Compiled)
                Exceptions = @($t.exceptions)
            })
        }
    }

    $seen = New-Object System.Collections.Generic.HashSet[string]
    function Add-Violation {
        param([string]$Rule, [string]$File, [int]$Line, [string]$Layer, [string]$Kind, [string]$Text, [string]$Detail)
        $k = "$Rule|$File|$Line|$Text"
        if ($seen.Add($k)) {
            $Violations.Add([pscustomobject]@{
                Rule   = $Rule
                File   = $File
                Line   = $Line
                Layer  = $Layer
                Kind   = $Kind
                Text   = $Text
                Detail = $Detail
            })
        }
    }

    foreach ($it in $data.Items) {
        $txt = [string]$it.Text
        if (-not (Has-Japanese $txt)) { continue }
        $masked = Strip-UrlsForPunctCheck (Mask-Interpolations $txt)

        # 1) Closing parenthesis followed by period
        if ($masked -match "(\)|$($U.FwRp))$($U.Period)" -or $masked -match "(\)|$($U.FwRp))\.(?!\.)") {
            Add-Violation -Rule 'ClosingParenPeriod' -File $it.File -Line $it.Line -Layer $it.Layer -Kind $it.Kind -Text $txt -Detail 'Avoid ). / closing-paren + period'
        }

        # 2) Prohibited full-width symbols
        if ($masked -match "[$($U.FwLp)$($U.FwRp)$($U.FwCol)$($U.FwAmp)$($U.FwEll)$($U.FwTil)]") {
            Add-Violation -Rule 'FullWidthSymbol' -File $it.File -Line $it.Line -Layer $it.Layer -Kind $it.Kind -Text $txt -Detail 'Use half-width (), :, &, ..., and U+301C'
        }

        # 3) Duplicate punctuation
        if ($masked -match "($($U.Period)$($U.Period)|$($U.Comma)$($U.Comma)|$($U.Period)$($U.Comma)|$($U.Comma)$($U.Period))") {
            Add-Violation -Rule 'DuplicatePunctuation' -File $it.File -Line $it.Line -Layer $it.Layer -Kind $it.Kind -Text $txt -Detail 'Remove duplicate punctuation'
        }

        # 4) Mixed tone within multi-sentence strings
        $sents = @($masked -split $U.Period | ForEach-Object { $_.Trim() } | Where-Object { $_.Length -ge 4 -and (Has-Japanese $_) })
        if ($sents.Count -ge 2) {
            $hasPolite = $false
            $hasPlain = $false
            foreach ($s in $sents) {
                $sClean = [regex]::Replace($s, '\([^)]*\)$', '').Trim()
                if ([string]::IsNullOrEmpty($sClean)) { continue }
                if ($sClean -match "$($U.DesuMasu)$") {
                    $hasPolite = $true
                } elseif ($sClean -match '[\u4E00-\u9FFF\u30A0-\u30FF]$') {
                    $hasPlain = $true
                }
            }
            if ($hasPolite -and $hasPlain) {
                Add-Violation -Rule 'MixedTone' -File $it.File -Line $it.Line -Layer $it.Layer -Kind $it.Kind -Text $txt -Detail 'Do not mix polite and noun-ending sentences'
            }
        }

        # 5) Trailing period rules
        $trimMasked = $masked.Trim()
        $endsPeriod = $trimMasked.EndsWith($U.Period)
        if (-not $endsPeriod -and $it.Kind -in @($U.KindMsg, $U.KindTip, $U.KindTxt, $U.KindDlg)) {
            if ($trimMasked.Length -ge 10 -and $trimMasked -match "$($U.DesuMasu)$" -and $trimMasked -notmatch '[\?\uFF1F!\uFF01:\uFF1A]$') {
                Add-Violation -Rule 'MissingTrailingPeriod' -File $it.File -Line $it.Line -Layer $it.Layer -Kind $it.Kind -Text $txt -Detail 'Add trailing Japanese period'
            }
        } elseif ($endsPeriod -and $it.Kind -in @($U.KindHead, $U.KindBtn, $U.KindNav, $U.KindTab, $U.KindLbl, $U.KindPh)) {
            if ($trimMasked.Length -le 24) {
                Add-Violation -Rule 'UnexpectedTrailingPeriod' -File $it.File -Line $it.Line -Layer $it.Layer -Kind $it.Kind -Text $txt -Detail 'Remove trailing Japanese period from short label/heading/button'
            }
        }

        # 6) Glossary NG terms
        foreach ($tr in $termRules) {
            if ($tr.Regex.IsMatch($txt)) {
                Add-Violation -Rule 'NgTerm' -File $it.File -Line $it.Line -Layer $it.Layer -Kind $it.Kind -Text $txt -Detail "Use '$($tr.Preferred)' instead of '$($tr.NgTerm)'"
            }
        }

        # 7) Contextual backup restore term ('restore' -> 'Restore')
        if ($txt.Contains($U.RestoreJp) -and $txt -match $U.BackupCtx -and $txt -notmatch $U.TechRestCtx) {
            Add-Violation -Rule 'BackupRestoreTerm' -File $it.File -Line $it.Line -Layer $it.Layer -Kind $it.Kind -Text $txt -Detail "Use '$($U.RestoreOk)' for backup restoration"
        }
    }

    # 8) Screen heading & submenu standards from Comparisons
    foreach ($sh in $Glossary.screenHeadingStandards) {
        if ($sh.screenId -eq 'SCR-050') {
            foreach ($cr in $data.Comparisons) {
                if ($cr.Area -like 'SCR-050*' -and $cr.Element -eq (Decode-U '\u753B\u9762\u898B\u51FA\u3057')) {
                    if ($cr.Desktop -ne $sh.canonical -and $cr.Desktop -ne '(-)') {
                        Add-Violation -Rule 'ScreenHeading' -File 'src/JinraiFTPD.Desktop/Views/MainWindow.axaml' -Line 5254 -Layer 'Desktop UI' -Kind $U.KindHead -Text $cr.Desktop -Detail "Expected '$($sh.canonical)'"
                    }
                }
            }
        }
        if ($sh.screenId -eq 'SCR-040-4-submenu') {
            $hit = @($data.Items | Where-Object { $_.File -eq 'src/JinraiFTPD.Management.Api/wwwroot/index.html' -and $_.Text -eq $U.Sec4SubOld })
            foreach ($h in $hit) {
                Add-Violation -Rule 'ScreenHeading' -File $h.File -Line $h.Line -Layer $h.Layer -Kind $h.Kind -Text $h.Text -Detail "Expected '$($sh.canonical)'"
            }
        }
    }

    if ($Violations.Count -eq 0) {
        Write-Output $U.MsgZero
        exit 0
    }

    Write-Output "$($U.MsgFail): $($Violations.Count)"
    $byRule = $Violations | Group-Object Rule | Sort-Object Count -Descending
    foreach ($g in $byRule) {
        Write-Output ("  - {0}: {1}" -f $g.Name, $g.Count)
    }
    Write-Output ''
    foreach ($v in $Violations) {
        Write-Output ("[{0}] {1}:{2} ({3}/{4}): {5}  --> {6}" -f $v.Rule, $v.File, $v.Line, $v.Layer, $v.Kind, $v.Text, $v.Detail)
    }
    exit 1
}
finally {
    if (Test-Path $tmpJson) {
        Remove-Item $tmpJson -Force -ErrorAction SilentlyContinue
    }
}

