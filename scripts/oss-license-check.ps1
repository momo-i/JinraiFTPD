param(
    [ValidateSet("check", "generate")]
    [string]$Mode = "check"
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$NoticesPath = Join-Path $RepoRoot "THIRD-PARTY-NOTICES.md"
$CargoTomlPath = Join-Path $RepoRoot "rust/jinraiftpd-engine/Cargo.toml"
$Crlf = [string][char]13 + [string][char]10
$Lf = [string][char]10
$Cr = [string][char]13
$Utf8NoBom = New-Object System.Text.UTF8Encoding($false)

# Allowed SPDX identifiers (aligned with 08_oss_license_compliance.md)
$AllowedSpdxIds = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
foreach ($id in @(
    "MIT",
    "MIT-0",
    "Apache-2.0",
    "Apache-2.0 WITH LLVM-exception",
    "BSD-2-Clause",
    "BSD-3-Clause",
    "ISC",
    "PostgreSQL",
    "Unlicense",
    "CC0-1.0",
    "Unicode-3.0",
    "Zlib",
    "0BSD",
    "BSL-1.0",
    "CDLA-Permissive-2.0",
    "MS-PL"
)) {
    [void]$AllowedSpdxIds.Add($id)
}

function Convert-FromUnicodeEscape {
    param([string]$Text)
    return [System.Text.RegularExpressions.Regex]::Unescape($Text)
}

function Resolve-NuGetCacheRoot {
    if (-not [string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) {
        return $env:NUGET_PACKAGES
    }
    $homeDir = $env:USERPROFILE
    if ([string]::IsNullOrWhiteSpace($homeDir)) {
        $homeDir = $env:HOME
    }
    if ([string]::IsNullOrWhiteSpace($homeDir)) {
        throw "Could not determine NuGet packages cache directory (NUGET_PACKAGES, USERPROFILE, HOME are empty)."
    }
    return (Join-Path $homeDir ".nuget/packages")
}

function Normalize-MarkdownCell {
    param([string]$Value)
    if ([string]::IsNullOrWhiteSpace($Value)) {
        return "-"
    }
    $single = $Value.Replace($Crlf, " ").Replace($Lf, " ").Replace($Cr, " ").Trim()
    $single = [System.Text.RegularExpressions.Regex]::Replace($single, "\s+", " ")
    return $single.Replace("|", "\|")
}

function Tokenize-SpdxExpression {
    param([string]$Expr)
    $tokens = New-Object 'System.Collections.Generic.List[string]'
    $pattern = '\(|\)|[^\s()]+'
    foreach ($m in [System.Text.RegularExpressions.Regex]::Matches($Expr, $pattern)) {
        $tokens.Add($m.Value)
    }
    return ,$tokens
}

function Parse-SpdxOr {
    param([System.Collections.Generic.List[string]]$Tokens, [ref]$Pos)
    $left = Parse-SpdxAnd -Tokens $Tokens -Pos $Pos
    while ($Pos.Value -lt $Tokens.Count -and $Tokens[$Pos.Value] -eq "OR") {
        $Pos.Value++
        $right = Parse-SpdxAnd -Tokens $Tokens -Pos $Pos
        $left = ($left -or $right)
    }
    return $left
}

function Parse-SpdxAnd {
    param([System.Collections.Generic.List[string]]$Tokens, [ref]$Pos)
    $left = Parse-SpdxPrimary -Tokens $Tokens -Pos $Pos
    while ($Pos.Value -lt $Tokens.Count -and $Tokens[$Pos.Value] -eq "AND") {
        $Pos.Value++
        $right = Parse-SpdxPrimary -Tokens $Tokens -Pos $Pos
        $left = ($left -and $right)
    }
    return $left
}

function Parse-SpdxPrimary {
    param([System.Collections.Generic.List[string]]$Tokens, [ref]$Pos)
    if ($Pos.Value -ge $Tokens.Count) {
        return $false
    }
    $tok = $Tokens[$Pos.Value]
    if ($tok -eq "(") {
        $Pos.Value++
        $val = Parse-SpdxOr -Tokens $Tokens -Pos $Pos
        if ($Pos.Value -ge $Tokens.Count -or $Tokens[$Pos.Value] -ne ")") {
            return $false
        }
        $Pos.Value++
        return $val
    }
    if ($tok -eq ")" -or $tok -eq "AND" -or $tok -eq "OR" -or $tok -eq "WITH") {
        return $false
    }
    $Pos.Value++
    $ident = $tok
    if ($Pos.Value + 1 -lt $Tokens.Count -and $Tokens[$Pos.Value] -eq "WITH") {
        $Pos.Value++
        $exc = $Tokens[$Pos.Value]
        $Pos.Value++
        $ident = "$tok WITH $exc"
    }
    return $AllowedSpdxIds.Contains($ident)
}

function Test-SpdxLicenseExpression {
    param([string]$Expr)
    if ([string]::IsNullOrWhiteSpace($Expr)) {
        return $false
    }
    $trimmed = $Expr.Trim()
    # Reject explicit strong copyleft-only identifiers early if present without OR fallback
    $tokens = Tokenize-SpdxExpression -Expr $trimmed
    if ($tokens.Count -eq 0) {
        return $false
    }
    $pos = 0
    $ok = Parse-SpdxOr -Tokens $tokens -Pos ([ref]$pos)
    return ($ok -and $pos -eq $tokens.Count)
}

function Collect-NuGetPackagesFromProjects {
    param([System.IO.FileInfo[]]$Projects)
    $map = @{}
    foreach ($proj in $Projects) {
        $assetsPath = Join-Path $proj.DirectoryName "obj/project.assets.json"
        if (-not (Test-Path -LiteralPath $assetsPath)) {
            throw "Missing restore asset file '$assetsPath'. Run 'dotnet restore JinraiFTPD.slnx' first."
        }
        $jsonText = [System.IO.File]::ReadAllText($assetsPath, [System.Text.Encoding]::UTF8)
        $assets = $jsonText | ConvertFrom-Json
        if ($null -eq $assets.targets) {
            continue
        }
        foreach ($targetProp in $assets.targets.PSObject.Properties) {
            # Use RID-agnostic targets only (e.g. 'net10.0') for cross-platform determinism
            if ($targetProp.Name -like "*/*") {
                continue
            }
            if ($null -eq $targetProp.Value) {
                continue
            }
            foreach ($libKeyProp in $targetProp.Value.PSObject.Properties) {
                $libKey = $libKeyProp.Name
                $libObj = $assets.libraries.PSObject.Properties[$libKey]
                if ($null -eq $libObj -or $libObj.Value.type -ne "package") {
                    continue
                }
                $parts = $libKey -split "/"
                if ($parts.Length -lt 2) {
                    continue
                }
                $id = $parts[0]
                $ver = $parts[1]
                $normKey = "$($id.ToLowerInvariant())/$($ver.ToLowerInvariant())"
                if (-not $map.ContainsKey($normKey)) {
                    $map[$normKey] = [PSCustomObject]@{
                        Id      = $id
                        Version = $ver
                        Path    = $libObj.Value.path
                    }
                }
            }
        }
    }
    return $map
}

function Read-NuGetPackageLicenseInfo {
    param(
        [PSCustomObject]$Pkg,
        [string]$NuGetRoot,
        [bool]$IsDistributable,
        [ref]$AngleLicenseText
    )
    $relPath = $Pkg.Path.Replace("/", [System.IO.Path]::DirectorySeparatorChar).Replace("\", [System.IO.Path]::DirectorySeparatorChar)
    $pkgDir = Join-Path $NuGetRoot $relPath
    if (-not (Test-Path -LiteralPath $pkgDir)) {
        return [PSCustomObject]@{
            Id          = $Pkg.Id
            Version     = $Pkg.Version
            License     = "UNKNOWN"
            Authors     = ""
            ProjectUrl  = ""
            IsValid     = $false
            ErrorReason = "Package directory not found in local NuGet cache: $pkgDir"
        }
    }
    $nuspec = Get-ChildItem -LiteralPath $pkgDir -Filter "*.nuspec" -File | Sort-Object Name | Select-Object -First 1
    if ($null -eq $nuspec) {
        return [PSCustomObject]@{
            Id          = $Pkg.Id
            Version     = $Pkg.Version
            License     = "UNKNOWN"
            Authors     = ""
            ProjectUrl  = ""
            IsValid     = $false
            ErrorReason = "Missing .nuspec file in package cache directory."
        }
    }

    $rawXml = [System.IO.File]::ReadAllText($nuspec.FullName, [System.Text.Encoding]::UTF8)
    [xml]$xml = $rawXml
    $ns = New-Object System.Xml.XmlNamespaceManager($xml.NameTable)
    $ns.AddNamespace("n", $xml.DocumentElement.NamespaceURI)
    $meta = $xml.SelectSingleNode("//n:metadata", $ns)
    if ($null -eq $meta) {
        return [PSCustomObject]@{
            Id          = $Pkg.Id
            Version     = $Pkg.Version
            License     = "UNKNOWN"
            Authors     = ""
            ProjectUrl  = ""
            IsValid     = $false
            ErrorReason = "Missing <metadata> element in .nuspec."
        }
    }

    $licNode = $meta.SelectSingleNode("n:license", $ns)
    $licType = if ($licNode) { $licNode.GetAttribute("type") } else { "" }
    $licVal = if ($licNode) { $licNode.InnerText.Trim() } else { "" }
    $licUrlNode = $meta.SelectSingleNode("n:licenseUrl", $ns)
    $licUrl = if ($licUrlNode) { $licUrlNode.InnerText.Trim() } else { "" }
    $authorsNode = $meta.SelectSingleNode("n:authors", $ns)
    $authors = if ($authorsNode) { $authorsNode.InnerText.Trim() } else { "" }
    $projNode = $meta.SelectSingleNode("n:projectUrl", $ns)
    $projUrl = if ($projNode) { $projNode.InnerText.Trim() } else { "" }

    # Explicit verified exception 1: Avalonia.Angle.Windows.Natives (type="file" LICENSE -> ANGLE BSD-3-Clause)
    if ($Pkg.Id -eq "Avalonia.Angle.Windows.Natives") {
        if ($licType -ne "file" -or [string]::IsNullOrWhiteSpace($licVal)) {
            return [PSCustomObject]@{
                Id = $Pkg.Id; Version = $Pkg.Version; License = "FILE:$licVal"; Authors = $authors; ProjectUrl = $projUrl
                IsValid = $false; ErrorReason = "Expected <license type='file'> on Avalonia.Angle.Windows.Natives."
            }
        }
        $licFilePath = Join-Path $pkgDir ($licVal.Replace("/", [System.IO.Path]::DirectorySeparatorChar).Replace("\", [System.IO.Path]::DirectorySeparatorChar))
        if (-not (Test-Path -LiteralPath $licFilePath)) {
            return [PSCustomObject]@{
                Id = $Pkg.Id; Version = $Pkg.Version; License = "FILE:$licVal"; Authors = $authors; ProjectUrl = $projUrl
                IsValid = $false; ErrorReason = "Embedded LICENSE file not found: $licFilePath"
            }
        }
        $licFileText = [System.IO.File]::ReadAllText($licFilePath, [System.Text.Encoding]::UTF8)
        if ($licFileText -notmatch "The ANGLE Project Authors" -or $licFileText -notmatch "Redistribution and use in source and binary forms") {
            return [PSCustomObject]@{
                Id = $Pkg.Id; Version = $Pkg.Version; License = "FILE:$licVal"; Authors = $authors; ProjectUrl = $projUrl
                IsValid = $false; ErrorReason = "Avalonia.Angle.Windows.Natives LICENSE text did not match verified ANGLE BSD-3-Clause wording."
            }
        }
        $AngleLicenseText.Value = $licFileText.Replace($Crlf, $Lf).Replace($Cr, $Lf).Trim()
        return [PSCustomObject]@{
            Id = $Pkg.Id; Version = $Pkg.Version; License = "BSD-3-Clause (LICENSE file)"; Authors = $authors; ProjectUrl = $projUrl
            IsValid = $true; ErrorReason = ""
        }
    }

    # Explicit verified exception 2: xunit.abstractions (test-only legacy licenseUrl -> Apache-2.0)
    if ($Pkg.Id -eq "xunit.abstractions") {
        if ($IsDistributable) {
            return [PSCustomObject]@{
                Id = $Pkg.Id; Version = $Pkg.Version; License = "URL:$licUrl"; Authors = $authors; ProjectUrl = $projUrl
                IsValid = $false; ErrorReason = "xunit.abstractions is approved for test-only usage and must not be referenced from src/."
            }
        }
        if ($licUrl -eq "https://raw.githubusercontent.com/xunit/xunit/master/license.txt") {
            return [PSCustomObject]@{
                Id = $Pkg.Id; Version = $Pkg.Version; License = "Apache-2.0 (licenseUrl)"; Authors = $authors; ProjectUrl = $projUrl
                IsValid = $true; ErrorReason = ""
            }
        }
        return [PSCustomObject]@{
            Id = $Pkg.Id; Version = $Pkg.Version; License = "URL:$licUrl"; Authors = $authors; ProjectUrl = $projUrl
            IsValid = $false; ErrorReason = "Unexpected licenseUrl on xunit.abstractions: $licUrl"
        }
    }

    if ($licType -eq "expression" -and -not [string]::IsNullOrWhiteSpace($licVal)) {
        $valid = Test-SpdxLicenseExpression -Expr $licVal
        return [PSCustomObject]@{
            Id = $Pkg.Id; Version = $Pkg.Version; License = $licVal; Authors = $authors; ProjectUrl = $projUrl
            IsValid = $valid; ErrorReason = if ($valid) { "" } else { "Disallowed or unrecognized SPDX expression: $licVal" }
        }
    }

    if ($licType -eq "file") {
        return [PSCustomObject]@{
            Id = $Pkg.Id; Version = $Pkg.Version; License = "FILE:$licVal"; Authors = $authors; ProjectUrl = $projUrl
            IsValid = $false; ErrorReason = "Package uses custom <license type='file'> ($licVal) without approved exception."
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($licUrl)) {
        return [PSCustomObject]@{
            Id = $Pkg.Id; Version = $Pkg.Version; License = "URL:$licUrl"; Authors = $authors; ProjectUrl = $projUrl
            IsValid = $false; ErrorReason = "Package uses legacy <licenseUrl> only ($licUrl) without approved exception."
        }
    }

    return [PSCustomObject]@{
        Id = $Pkg.Id; Version = $Pkg.Version; License = "UNKNOWN"; Authors = $authors; ProjectUrl = $projUrl
        IsValid = $false; ErrorReason = "Package has no license metadata in .nuspec."
    }
}

function Compare-PackageRecords {
    param($A, $B)
    $cmp = [System.StringComparer]::Ordinal.Compare([string]$A.SortKey1, [string]$B.SortKey1)
    if ($cmp -ne 0) {
        return $cmp
    }
    return [System.StringComparer]::Ordinal.Compare([string]$A.SortKey2, [string]$B.SortKey2)
}

function Sort-RecordsOrdinal {
    param([array]$Items, [string]$Key1, [string]$Key2)
    $list = New-Object 'System.Collections.Generic.List[object]'
    foreach ($item in $Items) {
        $list.Add([PSCustomObject]@{
            SortKey1 = [string]$item.$Key1
            SortKey2 = [string]$item.$Key2
            Item     = $item
        })
    }
    $list.Sort([System.Comparison[object]]{
        param($x, $y)
        $c = [System.StringComparer]::Ordinal.Compare($x.SortKey1, $y.SortKey1)
        if ($c -ne 0) { return $c }
        return [System.StringComparer]::Ordinal.Compare($x.SortKey2, $y.SortKey2)
    })
    $result = @()
    foreach ($entry in $list) {
        $result += $entry.Item
    }
    return ,$result
}

function Build-ThirdPartyNoticesMarkdown {
    param(
        [array]$NuGetDistItems,
        [array]$CargoItems,
        [string]$AngleLicenseText
    )
    $sb = New-Object System.Text.StringBuilder
    $nl = $Crlf
    function Add-Line([string]$s = "") {
        [void]$sb.Append($s)
        [void]$sb.Append($nl)
    }

    # Localized Japanese headings via Unicode escapes so this script stays ASCII-safe on PowerShell 5.1 & pwsh 7
    $hTitle = "Third-Party Software Notices (THIRD-PARTY-NOTICES)"
    $hOverview = Convert-FromUnicodeEscape "## 1. \u6982\u8981"
    $pOverview1 = Convert-FromUnicodeEscape "JinraiFTPD \u672c\u4f53\u306f [MIT License](LICENSE.txt) \u306e\u3082\u3068\u3067\u516c\u958b\u3055\u308c\u3066\u3044\u307e\u3059\u3002"
    $pOverview2 = Convert-FromUnicodeEscape "\u672c\u30d5\u30a1\u30a4\u30eb\u306f\u914d\u5e03\u30d0\u30a4\u30ca\u30ea\u306b\u542b\u307e\u308c\u308b\u7b2c\u4e09\u8005 OSS \u4f9d\u5b58\u30e9\u30a4\u30d6\u30e9\u30ea\uff08.NET / NuGet \u304a\u3088\u3073 Rust / Cargo\uff09\u306e\u30e9\u30a4\u30bb\u30f3\u30b9\u4e00\u89a7\u3068\u4e3b\u8981\u306a\u8457\u4f5c\u6a29\u8868\u793a\u30fb\u6761\u6587\u3092\u3001\u4ee5\u4e0b\u306e\u30b3\u30de\u30f3\u30c9\u3067\u6c7a\u5b9a\u8ad6\u7684\u306b\u81ea\u52d5\u751f\u6210\u3057\u305f\u3082\u306e\u3067\u3059\uff08\u624b\u52d5\u7de8\u96c6\u7981\u6b62\uff09\u3002"
    $hNuGet = Convert-FromUnicodeEscape "## 2. \u914d\u5e03\u5bfe\u8c61 .NET (NuGet) \u4f9d\u5b58\u30e9\u30a4\u30d6\u30e9\u30ea\u4e00\u89a7 ($($NuGetDistItems.Count) \u4ef6)"
    $tNuGetHdr = Convert-FromUnicodeEscape "| \u30d1\u30c3\u30b1\u30fc\u30b8 ID | \u30d0\u30fc\u30b8\u30e7\u30f3 | \u30e9\u30a4\u30bb\u30f3\u30b9 | \u8457\u4f5c\u8005 / \u914d\u5e03\u5143 URL |"
    $hCargo = Convert-FromUnicodeEscape "## 3. \u914d\u5e03\u30fb\u30d3\u30eb\u30c9\u5bfe\u8c61 Rust (Cargo) \u4f9d\u5b58\u30af\u30ec\u30fc\u30c8\u4e00\u89a7 ($($CargoItems.Count) \u4ef6)"
    $tCargoHdr = Convert-FromUnicodeEscape "| \u30af\u30ec\u30fc\u30c8\u540d | \u30d0\u30fc\u30b8\u30e7\u30f3 | \u30e9\u30a4\u30bb\u30f3\u30b9 | \u30ea\u30dd\u30b8\u30c8\u30ea URL |"
    $hTexts = Convert-FromUnicodeEscape "## 4. \u4e3b\u8981\u306a\u30e9\u30a4\u30bb\u30f3\u30b9\u901a\u77e5\u30fb\u8457\u4f5c\u6a29\u8868\u793a"

    Add-Line "# $hTitle"
    Add-Line ""
    Add-Line $hOverview
    Add-Line ""
    Add-Line $pOverview1
    Add-Line $pOverview2
    Add-Line ""
    Add-Line '```powershell'
    Add-Line "powershell -NoProfile -ExecutionPolicy Bypass -File scripts/oss-license-check.ps1 -Mode generate"
    Add-Line '```'
    Add-Line ""
    Add-Line $hNuGet
    Add-Line ""
    Add-Line $tNuGetHdr
    Add-Line "| :--- | :--- | :--- | :--- |"
    foreach ($p in $NuGetDistItems) {
        $idCell = Normalize-MarkdownCell $p.Id
        $verCell = Normalize-MarkdownCell $p.Version
        $licCell = Normalize-MarkdownCell $p.License
        $refRaw = if (-not [string]::IsNullOrWhiteSpace($p.ProjectUrl)) {
            if (-not [string]::IsNullOrWhiteSpace($p.Authors)) { "$($p.Authors) ($($p.ProjectUrl))" } else { $p.ProjectUrl }
        } else {
            $p.Authors
        }
        $refCell = Normalize-MarkdownCell $refRaw
        Add-Line "| ``$idCell`` | ``$verCell`` | ``$licCell`` | $refCell |"
    }
    Add-Line ""
    Add-Line $hCargo
    Add-Line ""
    Add-Line $tCargoHdr
    Add-Line "| :--- | :--- | :--- | :--- |"
    foreach ($c in $CargoItems) {
        $nameCell = Normalize-MarkdownCell $c.Name
        $verCell = Normalize-MarkdownCell $c.Version
        $licCell = Normalize-MarkdownCell $c.License
        $repoCell = Normalize-MarkdownCell $c.Repository
        Add-Line "| ``$nameCell`` | ``$verCell`` | ``$licCell`` | $repoCell |"
    }
    Add-Line ""
    Add-Line $hTexts
    Add-Line ""

    if (-not [string]::IsNullOrWhiteSpace($AngleLicenseText)) {
        Add-Line "### 4.1 Avalonia.Angle.Windows.Natives (ANGLE Project / BSD-3-Clause)"
        Add-Line ""
        Add-Line '```text'
        foreach ($line in ($AngleLicenseText -split "`n")) {
            Add-Line $line
        }
        Add-Line '```'
        Add-Line ""
    }

    Add-Line "### 4.2 MIT License"
    Add-Line ""
    Add-Line '```text'
    Add-Line "Permission is hereby granted, free of charge, to any person obtaining a copy"
    Add-Line 'of this software and associated documentation files (the "Software"), to deal'
    Add-Line "in the Software without restriction, including without limitation the rights"
    Add-Line "to use, copy, modify, merge, publish, distribute, sublicense, and/or sell"
    Add-Line "copies of the Software, and to permit persons to whom the Software is"
    Add-Line "furnished to do so, subject to the following conditions:"
    Add-Line ""
    Add-Line "The above copyright notice and this permission notice shall be included in all"
    Add-Line "copies or substantial portions of the Software."
    Add-Line ""
    Add-Line 'THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR'
    Add-Line "IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,"
    Add-Line "FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE"
    Add-Line "AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER"
    Add-Line "LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,"
    Add-Line "OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE"
    Add-Line "SOFTWARE."
    Add-Line '```'
    Add-Line ""

    Add-Line "### 4.3 Apache License, Version 2.0"
    Add-Line ""
    Add-Line '```text'
    Add-Line "Apache License, Version 2.0 (January 2004)"
    Add-Line "https://www.apache.org/licenses/LICENSE-2.0"
    Add-Line ""
    Add-Line "Licensed under the Apache License, Version 2.0 (the ""License"");"
    Add-Line "you may not use this file except in compliance with the License."
    Add-Line "You may obtain a copy of the License at"
    Add-Line ""
    Add-Line "    https://www.apache.org/licenses/LICENSE-2.0"
    Add-Line ""
    Add-Line "Unless required by applicable law or agreed to in writing, software"
    Add-Line 'distributed under the License is distributed on an "AS IS" BASIS,'
    Add-Line "WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied."
    Add-Line "See the License for the specific language governing permissions and"
    Add-Line "limitations under the License."
    Add-Line '```'
    Add-Line ""

    Add-Line "### 4.4 BSD 3-Clause / BSD 2-Clause Licenses"
    Add-Line ""
    Add-Line '```text'
    Add-Line "BSD-3-Clause (https://opensource.org/license/bsd-3-clause):"
    Add-Line "Redistribution and use in source and binary forms, with or without modification,"
    Add-Line "are permitted provided that the following conditions are met:"
    Add-Line "1. Redistributions of source code must retain the above copyright notice, this"
    Add-Line "   list of conditions and the following disclaimer."
    Add-Line "2. Redistributions in binary form must reproduce the above copyright notice,"
    Add-Line "   this list of conditions and the following disclaimer in the documentation"
    Add-Line "   and/or other materials provided with the distribution."
    Add-Line "3. Neither the name of the copyright holder nor the names of its contributors"
    Add-Line "   may be used to endorse or promote products derived from this software"
    Add-Line "   without specific prior written permission."
    Add-Line ""
    Add-Line "BSD-2-Clause (https://opensource.org/license/bsd-2-clause):"
    Add-Line "Same as conditions 1 and 2 above, with standard AS-IS warranty disclaimer."
    Add-Line '```'
    Add-Line ""

    Add-Line "### 4.5 ISC License"
    Add-Line ""
    Add-Line '```text'
    Add-Line "Permission to use, copy, modify, and/or distribute this software for any"
    Add-Line "purpose with or without fee is hereby granted, provided that the above"
    Add-Line "copyright notice and this permission notice appear in all copies."
    Add-Line ""
    Add-Line 'THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES'
    Add-Line "WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF"
    Add-Line "MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR"
    Add-Line "ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES"
    Add-Line "WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN"
    Add-Line "ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF"
    Add-Line "OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE."
    Add-Line '```'
    Add-Line ""

    Add-Line "### 4.6 PostgreSQL License (Npgsql / Npgsql.EntityFrameworkCore.PostgreSQL)"
    Add-Line ""
    Add-Line '```text'
    Add-Line "Permission to use, copy, modify, and distribute this software and its"
    Add-Line "documentation for any purpose, without fee, and without a written agreement"
    Add-Line "is hereby granted, provided that the above copyright notice and this"
    Add-Line "paragraph and the following two paragraphs appear in all copies."
    Add-Line ""
    Add-Line "IN NO EVENT SHALL THE AUTHOR BE LIABLE TO ANY PARTY FOR DIRECT, INDIRECT,"
    Add-Line "SPECIAL, INCIDENTAL, OR CONSEQUENTIAL DAMAGES, INCLUDING LOST PROFITS,"
    Add-Line "ARISING OUT OF THE USE OF THIS SOFTWARE AND ITS DOCUMENTATION, EVEN IF"
    Add-Line "THE AUTHOR HAS BEEN ADVISED OF THE POSSIBILITY OF SUCH DAMAGE."
    Add-Line ""
    Add-Line "THE AUTHOR SPECIFICALLY DISCLAIMS ANY WARRANTIES, INCLUDING, BUT NOT"
    Add-Line "LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A"
    Add-Line "PARTICULAR PURPOSE. THE SOFTWARE PROVIDED HEREUNDER IS ON AN ""AS IS"" BASIS,"
    Add-Line "AND THE AUTHOR HAS NO OBLIGATIONS TO PROVIDE MAINTENANCE, SUPPORT, UPDATES,"
    Add-Line "ENHANCEMENTS, OR MODIFICATIONS."
    Add-Line '```'
    Add-Line ""

    Add-Line "### 4.7 Unicode License v3 / Unlicense / CC0-1.0"
    Add-Line ""
    Add-Line "- Unicode-3.0: https://www.unicode.org/license.txt"
    Add-Line "- Unlicense: https://unlicense.org/"
    Add-Line "- CC0-1.0: https://creativecommons.org/publicdomain/zero/1.0/legalcode"

    return $sb.ToString()
}

$nuGetRoot = Resolve-NuGetCacheRoot
$srcProjects = @(Get-ChildItem -Path (Join-Path $RepoRoot "src") -Recurse -Filter "*.csproj" -File)
$testProjects = @(Get-ChildItem -Path (Join-Path $RepoRoot "tests") -Recurse -Filter "*.csproj" -File)

$distPkgMap = Collect-NuGetPackagesFromProjects -Projects $srcProjects
$testPkgMap = Collect-NuGetPackagesFromProjects -Projects $testProjects
$testOnlyPkgMap = @{}
foreach ($k in $testPkgMap.Keys) {
    if (-not $distPkgMap.ContainsKey($k)) {
        $testOnlyPkgMap[$k] = $testPkgMap[$k]
    }
}

$violations = New-Object 'System.Collections.Generic.List[string]'
$angleLicenseText = ""

$nuGetDistRecords = @()
foreach ($pkg in $distPkgMap.Values) {
    $info = Read-NuGetPackageLicenseInfo -Pkg $pkg -NuGetRoot $nuGetRoot -IsDistributable $true -AngleLicenseText ([ref]$angleLicenseText)
    $nuGetDistRecords += $info
    if (-not $info.IsValid) {
        $violations.Add("[NuGet:dist] $($info.Id) $($info.Version) -> $($info.ErrorReason)")
    }
}

$nuGetTestOnlyRecords = @()
foreach ($pkg in $testOnlyPkgMap.Values) {
    $info = Read-NuGetPackageLicenseInfo -Pkg $pkg -NuGetRoot $nuGetRoot -IsDistributable $false -AngleLicenseText ([ref]$angleLicenseText)
    $nuGetTestOnlyRecords += $info
    if (-not $info.IsValid) {
        $violations.Add("[NuGet:test] $($info.Id) $($info.Version) -> $($info.ErrorReason)")
    }
}

$cargoRaw = & cargo metadata --manifest-path $CargoTomlPath --format-version 1 --locked
if ($LASTEXITCODE -ne 0) {
    Write-Error "cargo metadata failed with exit code $LASTEXITCODE."
    exit 1
}
$cargoMeta = ($cargoRaw -join "`n") | ConvertFrom-Json
$rootId = $cargoMeta.resolve.root

$cargoRecords = @()
foreach ($p in $cargoMeta.packages) {
    if ($p.id -eq $rootId) {
        continue
    }
    $rawLic = if ($null -ne $p.license) { ([string]$p.license).Trim() } else { "" }
    $normalizedLic = $rawLic
    if ($rawLic -eq "Apache-2.0 / MIT") {
        $normalizedLic = "Apache-2.0 OR MIT"
    } elseif ($rawLic -eq "MIT/Apache-2.0" -or $rawLic -eq "MIT / Apache-2.0") {
        $normalizedLic = "MIT OR Apache-2.0"
    }
    $isValid = Test-SpdxLicenseExpression -Expr $normalizedLic
    $reason = ""
    if ([string]::IsNullOrWhiteSpace($rawLic)) {
        $reason = "Missing license metadata in Cargo package."
        $isValid = $false
    } elseif (-not $isValid) {
        $reason = "Disallowed or unrecognized SPDX expression: $rawLic"
    }
    $repoUrl = if ($null -ne $p.repository) { [string]$p.repository } else { "" }
    $displayLic = if ($rawLic -ne $normalizedLic) { "$rawLic (SPDX: $normalizedLic)" } else { $rawLic }
    $rec = [PSCustomObject]@{
        Name       = [string]$p.name
        Version    = [string]$p.version
        License    = $displayLic
        Repository = $repoUrl
        IsValid    = $isValid
        ErrorReason = $reason
    }
    $cargoRecords += $rec
    if (-not $isValid) {
        $violations.Add("[Cargo] $($rec.Name) $($rec.Version) -> $($rec.ErrorReason)")
    }
}

if ($violations.Count -gt 0) {
    Write-Host "OSS license check FAILED ($($violations.Count) violation(s)):" -ForegroundColor Red
    foreach ($v in $violations) {
        Write-Host "  - $v" -ForegroundColor Red
    }
    exit 1
}

$sortedNuGetDist = Sort-RecordsOrdinal -Items $nuGetDistRecords -Key1 "Id" -Key2 "Version"
$sortedNuGetTest = Sort-RecordsOrdinal -Items $nuGetTestOnlyRecords -Key1 "Id" -Key2 "Version"
$sortedCargo = Sort-RecordsOrdinal -Items $cargoRecords -Key1 "Name" -Key2 "Version"

$generated = Build-ThirdPartyNoticesMarkdown -NuGetDistItems $sortedNuGetDist -CargoItems $sortedCargo -AngleLicenseText $angleLicenseText

if ($Mode -eq "generate") {
    [System.IO.File]::WriteAllText($NoticesPath, $generated, $Utf8NoBom)
    Write-Host "Generated THIRD-PARTY-NOTICES.md (NuGet dist=$($sortedNuGetDist.Count), NuGet test-only=$($sortedNuGetTest.Count), Cargo=$($sortedCargo.Count))." -ForegroundColor Green
    exit 0
}

if (-not (Test-Path -LiteralPath $NoticesPath)) {
    Write-Host "THIRD-PARTY-NOTICES.md not found. Run: powershell -NoProfile -ExecutionPolicy Bypass -File scripts/oss-license-check.ps1 -Mode generate" -ForegroundColor Red
    exit 1
}

$expectedBytes = $Utf8NoBom.GetBytes($generated)
$actualBytes = [System.IO.File]::ReadAllBytes($NoticesPath)
$matches = ($expectedBytes.Length -eq $actualBytes.Length)
if ($matches) {
    for ($i = 0; $i -lt $expectedBytes.Length; $i++) {
        if ($expectedBytes[$i] -ne $actualBytes[$i]) {
            $matches = $false
            break
        }
    }
}

if (-not $matches) {
    Write-Host "THIRD-PARTY-NOTICES.md is out of date with current NuGet/Cargo dependencies (expected $($expectedBytes.Length) bytes, actual $($actualBytes.Length) bytes)." -ForegroundColor Red
    Write-Host "Please regenerate by running: powershell -NoProfile -ExecutionPolicy Bypass -File scripts/oss-license-check.ps1 -Mode generate" -ForegroundColor Yellow
    Write-Host "(Linux/pwsh: pwsh -NoProfile -File scripts/oss-license-check.ps1 -Mode generate)" -ForegroundColor Yellow
    exit 1
}

Write-Host "OSS license check PASSED (NuGet dist=$($sortedNuGetDist.Count), NuGet test-only=$($sortedNuGetTest.Count), Cargo=$($sortedCargo.Count), THIRD-PARTY-NOTICES.md up to date)." -ForegroundColor Green
exit 0
