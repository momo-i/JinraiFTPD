param(
    [string]$Version = "",
    [ValidateSet("win-x64", "linux-x64", "linux-arm64", "all")]
    [string]$Runtime = "win-x64",
    [switch]$SkipTests,
    [switch]$SingleFile
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$VersionFile = Join-Path $RepoRoot "VERSION"
if ([string]::IsNullOrWhiteSpace($Version)) {
    if (-not (Test-Path -LiteralPath $VersionFile)) {
        throw "VERSION file not found at '$VersionFile'."
    }
    $Version = Get-Content -LiteralPath $VersionFile -Raw
}

$Version = $Version.Trim() -replace '^[vV]+', ''
if ([string]::IsNullOrWhiteSpace($Version) -or ($Version -notmatch '^\d+\.\d+\.\d+([\-+][0-9A-Za-z\.\-]+)?$')) {
    throw "Invalid -Version '$Version'. Expected semantic version such as '1.0.0' or 'v1.0.0'."
}

$ArtifactsDir = Join-Path $RepoRoot "artifacts"
$RustDir = Join-Path $RepoRoot "rust\jinraiftpd-engine"
$HostProj = Join-Path $RepoRoot "src\JinraiFTPD.Host\JinraiFTPD.Host.csproj"
$DesktopProj = Join-Path $RepoRoot "src\JinraiFTPD.Desktop\JinraiFTPD.Desktop.csproj"
$ProdSettingsExample = Join-Path $RepoRoot "deploy\appsettings.Production.json.example"
$LicenseFile = Join-Path $RepoRoot "LICENSE.txt"
$ThirdPartyNoticesFile = Join-Path $RepoRoot "THIRD-PARTY-NOTICES.md"

function Invoke-Checked {
    param([string]$Message, [scriptblock]$Action)
    Write-Host "==> $Message" -ForegroundColor Cyan
    & $Action
    if ($LASTEXITCODE -ne 0) {
        throw "Command failed with exit code ${LASTEXITCODE}: $Message"
    }
}

if (-not $SkipTests) {
    Invoke-Checked "Building Rust engine (release)" {
        cargo build --release --manifest-path (Join-Path $RustDir "Cargo.toml")
    }
    Invoke-Checked "Running Rust Release tests" {
        cargo test --release --manifest-path (Join-Path $RustDir "Cargo.toml")
    }
    Invoke-Checked "Running C# Release tests" {
        dotnet test (Join-Path $RepoRoot "JinraiFTPD.slnx") -c Release -- xUnit.ParallelizeTestCollections=false
    }
}

New-Item -ItemType Directory -Force -Path $ArtifactsDir | Out-Null

$TargetRids = if ($Runtime -eq "all") {
    @("win-x64", "linux-x64", "linux-arm64")
} else {
    @($Runtime)
}

$StagingBase = Join-Path $ArtifactsDir "_staging"
New-Item -ItemType Directory -Force -Path $StagingBase | Out-Null

foreach ($rid in $TargetRids) {
    $rustTriple = switch ($rid) {
        "win-x64"     { "x86_64-pc-windows-msvc" }
        "linux-x64"   { "x86_64-unknown-linux-gnu" }
        "linux-arm64" { "aarch64-unknown-linux-gnu" }
    }
    $isWin = $rid.StartsWith("win-")
    $exeExt = if ($isWin) { ".exe" } else { "" }

    if ($SingleFile) {
        $ridStageRoot = Join-Path $StagingBase "singlefile-$rid"
        $serverStage = Join-Path $ridStageRoot "server"
        $desktopStage = Join-Path $ridStageRoot "desktop"
    } else {
        $ridStageRoot = $null
        $serverStage = Join-Path $StagingBase "server-$rid"
        $desktopStage = Join-Path $StagingBase "desktop-$rid"
    }

    if (Test-Path $serverStage) { Remove-Item -Recurse -Force $serverStage }
    if (Test-Path $desktopStage) { Remove-Item -Recurse -Force $desktopStage }
    New-Item -ItemType Directory -Force -Path $serverStage | Out-Null
    New-Item -ItemType Directory -Force -Path $desktopStage | Out-Null

    Invoke-Checked "Building Rust engine ($rustTriple)" {
        cargo build --release --manifest-path (Join-Path $RustDir "Cargo.toml") --target $rustTriple
    }

    $publishModeLabel = if ($SingleFile) { "SingleFile" } else { "Framework-Included" }
    Invoke-Checked "Publishing JinraiFTPD.Host ($rid, $publishModeLabel, v$Version)" {
        if ($SingleFile) {
            dotnet publish $HostProj -c Release -r $rid --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -p:Version=$Version -o $serverStage
        } else {
            dotnet publish $HostProj -c Release -r $rid --self-contained true -p:PublishSingleFile=false -p:Version=$Version -o $serverStage
        }
    }

    # Bundle Rust engine binary alongside JinraiFTPD.Host
    $rustBin = Join-Path $RustDir "target\$rustTriple\release\jinraiftpd-engine$exeExt"
    if (-not (Test-Path $rustBin)) {
        throw "Expected Rust binary not found at $rustBin"
    }
    Copy-Item -Force $rustBin (Join-Path $serverStage "jinraiftpd-engine$exeExt")

    # wwwroot is embedded inside JinraiFTPD.Host; reject unexpected external wwwroot output
    $unexpectedWwwRoot = Join-Path $serverStage "wwwroot"
    if (Test-Path -LiteralPath $unexpectedWwwRoot) {
        throw "Unexpected external wwwroot directory found in server staging output: $unexpectedWwwRoot"
    }
    Copy-Item -Force $ProdSettingsExample (Join-Path $serverStage "appsettings.Production.json.example")
    Copy-Item -Force $LicenseFile (Join-Path $serverStage "LICENSE.txt")
    Copy-Item -Force $ThirdPartyNoticesFile (Join-Path $serverStage "THIRD-PARTY-NOTICES.md")

    Invoke-Checked "Publishing JinraiFTPD.Desktop ($rid, $publishModeLabel, v$Version)" {
        if ($SingleFile) {
            dotnet publish $DesktopProj -c Release -r $rid --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -p:Version=$Version -o $desktopStage
        } else {
            dotnet publish $DesktopProj -c Release -r $rid --self-contained true -p:PublishSingleFile=false -p:Version=$Version -o $desktopStage
        }
    }
    Copy-Item -Force $LicenseFile (Join-Path $desktopStage "LICENSE.txt")
    Copy-Item -Force $ThirdPartyNoticesFile (Join-Path $desktopStage "THIRD-PARTY-NOTICES.md")

    $singleFileSuffix = if ($SingleFile) { "-singlefile" } else { "" }
    if ($isWin) {
        $serverArchive = Join-Path $ArtifactsDir "jinraiftpd-server-$rid$singleFileSuffix-v$Version.zip"
        $desktopArchive = Join-Path $ArtifactsDir "jinraiftpd-desktop-$rid$singleFileSuffix-v$Version.zip"
        if (Test-Path $serverArchive) { Remove-Item -Force $serverArchive }
        if (Test-Path $desktopArchive) { Remove-Item -Force $desktopArchive }

        Compress-Archive -Path (Join-Path $serverStage "*") -DestinationPath $serverArchive -CompressionLevel Optimal
        Compress-Archive -Path (Join-Path $desktopStage "*") -DestinationPath $desktopArchive -CompressionLevel Optimal
    } else {
        $serverArchive = Join-Path $ArtifactsDir "jinraiftpd-server-$rid$singleFileSuffix-v$Version.tar.gz"
        $desktopArchive = Join-Path $ArtifactsDir "jinraiftpd-desktop-$rid$singleFileSuffix-v$Version.tar.gz"
        if (Test-Path $serverArchive) { Remove-Item -Force $serverArchive }
        if (Test-Path $desktopArchive) { Remove-Item -Force $desktopArchive }

        Invoke-Checked "Creating $serverArchive" {
            tar -czf $serverArchive -C $serverStage .
        }
        Invoke-Checked "Creating $desktopArchive" {
            tar -czf $desktopArchive -C $desktopStage .
        }
    }

    if (-not $SingleFile) {
        Remove-Item -Recurse -Force $serverStage
        Remove-Item -Recurse -Force $desktopStage
    }
}

$checksumFile = Join-Path $ArtifactsDir "SHA256SUMS.txt"
$archives = Get-ChildItem -Path $ArtifactsDir -File | Where-Object { $_.Name -like "*.zip" -or $_.Name -like "*.tar.gz" -or $_.Name -like "*.exe" } | Sort-Object Name
$lines = foreach ($file in $archives) {
    $hash = (Get-FileHash -Path $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $($file.Name)"
}
Set-Content -Path $checksumFile -Value $lines -Encoding UTF8

Write-Host "==> Packaging complete (v$Version). Checksums written to $checksumFile" -ForegroundColor Green
Get-Content $checksumFile

