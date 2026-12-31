# JinraiFTPD ソース RPM (`.src.rpm`) ひな形と設計メモ

本ディレクトリには、ソース RPM (`.src.rpm`) 作成向けの RPM spec ひな形 ([`jinraiftpd.spec`](jinraiftpd.spec)) を格納しています。

## 現行 CI 配布パッケージとの関係

- 現在の公式リリース (`.github/workflows/release.yml`) では、Linux バイナリパッケージ (`.deb` / `.rpm`) を **nFPM** ([`packaging/nfpm.yaml`](../nfpm.yaml)) で生成しています。
- バイナリ配置先および設定ファイル・`systemd` ユニット配置は、`jinraiftpd.spec` と `packaging/nfpm.yaml` で一致させています。
  - `/opt/jinraiftpd/JinraiFTPD.Host`
  - `/opt/jinraiftpd/jinraiftpd-engine`
  - `/etc/jinraiftpd/appsettings.Production.json.example`
  - `/etc/systemd/system/jinraiftpd.service`
  - `/usr/share/doc/jinraiftpd/LICENSE.txt`
  - `/usr/share/doc/jinraiftpd/THIRD-PARTY-NOTICES.md`

## `.src.rpm` を `release.yml` へ未自動組み込みとしている理由

Mock / Koji 等のネットワーク遮断環境で `.src.rpm` から再現ビルド (`rpmbuild --rebuild`) を成立させるには、以下の事前設計と依存アーカイブ化が必要です。

1. **Rust 依存のベンダー化**: 297 クレート規模の依存を `cargo vendor` で `Source1` アーカイブへ同梱し、`.cargo/config.toml` でオフライン参照する必要がある。
2. **.NET 10 NuGet 依存のローカルフィード化**: `JinraiFTPD.slnx` の NuGet パッケージおよび `linux-x64` ランタイムパックを `Source2` へ同梱し、`nuget.config` でオフライン復元する必要がある。
3. **ディストリビューション別 `BuildRequires`**: RHEL / Fedora / AlmaLinux の各バージョンで `dotnet-sdk-10.0` および `musl-gcc` のパッケージ提供状況・リポジトリ構成が異なる。

このため、現行の安定した `release.yml` パイプラインは変更せず、`.spec` ひな形と手順のみ先行整備しています。

## ローカルでの `.src.rpm` 生成手順 (ひな形)

```bash
VER="$(tr -d '[:space:]' < VERSION)"
mkdir -p ~/rpmbuild/{SOURCES,SPECS}
git archive --format=tar.gz --prefix="jinraiftpd-${VER}/" -o ~/rpmbuild/SOURCES/jinraiftpd-${VER}.tar.gz "v${VER}"
cp packaging/rpm/jinraiftpd.spec ~/rpmbuild/SPECS/jinraiftpd.spec
rpmbuild -bs --define "app_version ${VER}" ~/rpmbuild/SPECS/jinraiftpd.spec
```

完全オフライン再現ビルドに対応する場合は、`cargo vendor` および NuGet ローカルキャッシュの生成・検証ステップを `release.yml` へ段階的に導入してください。

