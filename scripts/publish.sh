#!/usr/bin/env bash
set -euo pipefail

VERSION=""
RUNTIME="linux-x64"
SKIP_TESTS=0

while [[ $# -gt 0 ]]; do
  case "$1" in
    --version)
      VERSION="$2"
      shift 2
      ;;
    --runtime)
      RUNTIME="$2"
      shift 2
      ;;
    --skip-tests)
      SKIP_TESTS=1
      shift
      ;;
    *)
      echo "Unknown option: $1" >&2
      exit 1
      ;;
  esac
done

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
VERSION_FILE="$REPO_ROOT/VERSION"
if [[ -z "$VERSION" ]]; then
  if [[ ! -f "$VERSION_FILE" ]]; then
    echo "VERSION file not found: $VERSION_FILE" >&2
    exit 1
  fi
  VERSION="$(tr -d '[:space:]' < "$VERSION_FILE")"
fi
VERSION="${VERSION#v}"
VERSION="${VERSION#V}"
if [[ -z "$VERSION" || ! "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+([+-][0-9A-Za-z.-]+)?$ ]]; then
  echo "Invalid version: '$VERSION'" >&2
  exit 1
fi
ARTIFACTS_DIR="$REPO_ROOT/artifacts"
RUST_DIR="$REPO_ROOT/rust/jinraiftpd-engine"
HOST_PROJ="$REPO_ROOT/src/JinraiFTPD.Host/JinraiFTPD.Host.csproj"
DESKTOP_PROJ="$REPO_ROOT/src/JinraiFTPD.Desktop/JinraiFTPD.Desktop.csproj"
PROD_SETTINGS="$REPO_ROOT/deploy/appsettings.Production.json.example"
LICENSE_FILE="$REPO_ROOT/LICENSE.txt"
THIRD_PARTY_NOTICES_FILE="$REPO_ROOT/THIRD-PARTY-NOTICES.md"

if [[ "$SKIP_TESTS" -eq 0 ]]; then
  echo "==> Building Rust engine (release)"
  cargo build --release --manifest-path "$RUST_DIR/Cargo.toml"
  echo "==> Running Rust Release tests"
  cargo test --release --manifest-path "$RUST_DIR/Cargo.toml"
  echo "==> Running C# Release tests"
  dotnet test "$REPO_ROOT/JinraiFTPD.slnx" -c Release -- xUnit.ParallelizeTestCollections=false
fi

mkdir -p "$ARTIFACTS_DIR"
STAGING_BASE="$ARTIFACTS_DIR/_staging"
rm -rf "$STAGING_BASE"

if [[ "$RUNTIME" == "all" ]]; then
  TARGET_RIDS=("linux-x64" "linux-arm64")
else
  TARGET_RIDS=("$RUNTIME")
fi

for rid in "${TARGET_RIDS[@]}"; do
  case "$rid" in
    linux-x64)   RUST_TRIPLE="x86_64-unknown-linux-gnu" ;;
    linux-arm64) RUST_TRIPLE="aarch64-unknown-linux-gnu" ;;
    *)
      echo "Unsupported Linux runtime: $rid" >&2
      exit 1
      ;;
  esac

  SERVER_STAGE="$STAGING_BASE/server-$rid"
  DESKTOP_STAGE="$STAGING_BASE/desktop-$rid"
  mkdir -p "$SERVER_STAGE" "$DESKTOP_STAGE"

  echo "==> Building Rust engine ($RUST_TRIPLE)"
  cargo build --release --manifest-path "$RUST_DIR/Cargo.toml" --target "$RUST_TRIPLE"

  echo "==> Publishing JinraiFTPD.Host ($rid)"
  dotnet publish "$HOST_PROJ" -c Release -r "$rid" --self-contained true -p:PublishSingleFile=false -o "$SERVER_STAGE"

  cp "$RUST_DIR/target/$RUST_TRIPLE/release/jinraiftpd-engine" "$SERVER_STAGE/jinraiftpd-engine"
  chmod 0755 "$SERVER_STAGE/JinraiFTPD.Host" "$SERVER_STAGE/jinraiftpd-engine"

  # wwwroot is embedded inside JinraiFTPD.Host; reject unexpected external wwwroot output
  if [[ -d "$SERVER_STAGE/wwwroot" ]]; then
    echo "Unexpected external wwwroot directory found in server staging output: $SERVER_STAGE/wwwroot" >&2
    exit 1
  fi
  cp "$PROD_SETTINGS" "$SERVER_STAGE/appsettings.Production.json.example"
  cp "$LICENSE_FILE" "$SERVER_STAGE/LICENSE.txt"
  cp "$THIRD_PARTY_NOTICES_FILE" "$SERVER_STAGE/THIRD-PARTY-NOTICES.md"

  echo "==> Publishing JinraiFTPD.Desktop ($rid)"
  dotnet publish "$DESKTOP_PROJ" -c Release -r "$rid" --self-contained true -p:PublishSingleFile=false -o "$DESKTOP_STAGE"
  chmod 0755 "$DESKTOP_STAGE/JinraiFTPD.Desktop"
  cp "$LICENSE_FILE" "$DESKTOP_STAGE/LICENSE.txt"
  cp "$THIRD_PARTY_NOTICES_FILE" "$DESKTOP_STAGE/THIRD-PARTY-NOTICES.md"

  tar -czf "$ARTIFACTS_DIR/jinraiftpd-server-$rid-v$VERSION.tar.gz" -C "$SERVER_STAGE" .
  tar -czf "$ARTIFACTS_DIR/jinraiftpd-desktop-$rid-v$VERSION.tar.gz" -C "$DESKTOP_STAGE" .
done

rm -rf "$STAGING_BASE"

(
  cd "$ARTIFACTS_DIR"
  sha256sum *.tar.gz > SHA256SUMS.txt
)

echo "==> Packaging complete. Checksums:"
cat "$ARTIFACTS_DIR/SHA256SUMS.txt"

