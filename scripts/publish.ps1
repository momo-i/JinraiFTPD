param(
    [string]$Version = "0.1.0",
    [ValidateSet("win-x64", "linux-x64", "linux-arm64", "all")]
    [string]$Runtime = "win-x64",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$ArtifactsDir = Join-Path $RepoRoot "artifacts"
$RustDir = Join-Path $RepoRoot "rust\jinraiftpd-engine"
$HostProj = Join-Path $RepoRoot "src\JinraiFTPD.Host\JinraiFTPD.Host.csproj"
$DesktopProj = Join-Path $RepoRoot "src\JinraiFTPD.Desktop\JinraiFTPD.Desktop.csproj"
$WwwRootSrc = Join-Path $RepoRoot "src\JinraiFTPD.Management.Api\wwwroot"
$ProdSettingsExample = Join-Path $RepoRoot "deploy\appsettings.Production.json.example"

function Invoke-Checked {
    param([string]$Message, [scriptblock]$Action)
    Write-Host "==> $Message" -ForegroundColor Cyan
    & $Action
    if ($LASTEXITCODE -ne 0) {
        throw "Command failed with exit code ${LASTEXITCODE}: $Message"
    }
}

if (-not $SkipTests) {
    Invoke-Checked "Running C# Release tests" {
        dotnet test (Join-Path $RepoRoot "JinraiFTPD.slnx") -c Release
    }
    Invoke-Checked "Running Rust Release tests" {
        cargo test --release --manifest-path (Join-Path $RustDir "Cargo.toml")
    }
}

New-Item -ItemType Directory -Force -Path $ArtifactsDir | Out-Null

$TargetRids = if ($Runtime -eq "all") {
    @("win-x64", "linux-x64", "linux-arm64")
} else {
    @($Runtime)
}

$StagingBase = Join-Path $ArtifactsDir "_staging"
if (Test-Path $StagingBase) {
    Remove-Item -Recurse -Force $StagingBase
}

foreach ($rid in $TargetRids) {
    $rustTriple = switch ($rid) {
        "win-x64"     { "x86_64-pc-windows-msvc" }
        "linux-x64"   { "x86_64-unknown-linux-gnu" }
        "linux-arm64" { "aarch64-unknown-linux-gnu" }
    }
    $isWin = $rid.StartsWith("win-")
    $exeExt = if ($isWin) { ".exe" } else { "" }

    $serverStage = Join-Path $StagingBase "server-$rid"
    $desktopStage = Join-Path $StagingBase "desktop-$rid"
    New-Item -ItemType Directory -Force -Path $serverStage | Out-Null
    New-Item -ItemType Directory -Force -Path $desktopStage | Out-Null

    Invoke-Checked "Building Rust engine ($rustTriple)" {
        cargo build --release --manifest-path (Join-Path $RustDir "Cargo.toml") --target $rustTriple
    }

    Invoke-Checked "Publishing JinraiFTPD.Host ($rid)" {
        dotnet publish $HostProj -c Release -r $rid --self-contained true -p:PublishSingleFile=false -o $serverStage
    }

    # Bundle Rust engine binary alongside JinraiFTPD.Host
    $rustBin = Join-Path $RustDir "target\$rustTriple\release\jinraiftpd-engine$exeExt"
    if (-not (Test-Path $rustBin)) {
        throw "Expected Rust binary not found at $rustBin"
    }
    Copy-Item -Force $rustBin (Join-Path $serverStage "jinraiftpd-engine$exeExt")

    # Ensure wwwroot and production config template are included
    if (Test-Path $WwwRootSrc) {
        $wwwDest = Join-Path $serverStage "wwwroot"
        New-Item -ItemType Directory -Force -Path $wwwDest | Out-Null
        Copy-Item -Recurse -Force (Join-Path $WwwRootSrc "*") $wwwDest
    }
    Copy-Item -Force $ProdSettingsExample (Join-Path $serverStage "appsettings.Production.json.example")

    Invoke-Checked "Publishing JinraiFTPD.Desktop ($rid)" {
        dotnet publish $DesktopProj -c Release -r $rid --self-contained true -p:PublishSingleFile=false -o $desktopStage
    }

    if ($isWin) {
        $serverArchive = Join-Path $ArtifactsDir "jinraiftpd-server-$rid-v$Version.zip"
        $desktopArchive = Join-Path $ArtifactsDir "jinraiftpd-desktop-$rid-v$Version.zip"
        if (Test-Path $serverArchive) { Remove-Item -Force $serverArchive }
        if (Test-Path $desktopArchive) { Remove-Item -Force $desktopArchive }

        Compress-Archive -Path (Join-Path $serverStage "*") -DestinationPath $serverArchive -CompressionLevel Optimal
        Compress-Archive -Path (Join-Path $desktopStage "*") -DestinationPath $desktopArchive -CompressionLevel Optimal
    } else {
        $serverArchive = Join-Path $ArtifactsDir "jinraiftpd-server-$rid-v$Version.tar.gz"
        $desktopArchive = Join-Path $ArtifactsDir "jinraiftpd-desktop-$rid-v$Version.tar.gz"
        if (Test-Path $serverArchive) { Remove-Item -Force $serverArchive }
        if (Test-Path $desktopArchive) { Remove-Item -Force $desktopArchive }

        Invoke-Checked "Creating $serverArchive" {
            tar -czf $serverArchive -C $serverStage .
        }
        Invoke-Checked "Creating $desktopArchive" {
            tar -czf $desktopArchive -C $desktopStage .
        }
    }
}

Remove-Item -Recurse -Force $StagingBase

$checksumFile = Join-Path $ArtifactsDir "SHA256SUMS.txt"
$archives = Get-ChildItem -Path $ArtifactsDir -File | Where-Object { $_.Name -like "*.zip" -or $_.Name -like "*.tar.gz" } | Sort-Object Name
$lines = foreach ($file in $archives) {
    $hash = (Get-FileHash -Path $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $($file.Name)"
}
Set-Content -Path $checksumFile -Value $lines -Encoding UTF8

Write-Host "==> Packaging complete. Checksums written to $checksumFile" -ForegroundColor Green
Get-Content $checksumFile

