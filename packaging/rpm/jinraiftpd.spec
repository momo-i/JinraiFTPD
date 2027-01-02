%global app_version %{?app_version}%{!?app_version:1.10.1}
%global rust_target x86_64-unknown-linux-musl
%global debug_package %{nil}

Name:           jinraiftpd
Version:        %{app_version}
Release:        1%{?dist}
Summary:        JinraiFTPD hybrid C# .NET 10 + Rust FTP/FTPS/SFTP server
License:        MIT
URL:            https://github.com/momo-i/JinraiFTPD
Source0:        %{name}-%{version}.tar.gz
# Offline/Mock builds additionally require vendored Rust crates and a local NuGet feed:
# Source1:      %{name}-%{version}-cargo-vendor.tar.gz
# Source2:      %{name}-%{version}-nuget-packages.tar.gz

BuildRequires:  dotnet-sdk-10.0
BuildRequires:  cargo
BuildRequires:  rust
BuildRequires:  musl-gcc
BuildRequires:  systemd-rpm-macros

Requires:       systemd
ExclusiveArch:  x86_64

%description
JinraiFTPD is a native Windows / Linux hybrid C# (.NET 10) + Rust FTP,
FTPS, and SFTP v3 server with built-in Web and Desktop management consoles.

This spec file is a template for generating source RPMs (.src.rpm) and
rebuilding from source. Official CI binary RPM packages are built via nFPM
(see packaging/nfpm.yaml and packaging/rpm/README.md).

%prep
%autosetup -n %{name}-%{version}
# When building offline with vendored dependencies, unpack Source1/Source2 here
# and configure .cargo/config.toml and nuget.config to point to local caches.

%build
dotnet publish src/JinraiFTPD.Host/JinraiFTPD.Host.csproj \
  -c Release \
  -r linux-x64 \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true \
  -p:DebugType=None \
  -p:DebugSymbols=false \
  -p:Version=%{version} \
  -o %{_builddir}/linux-stage

if [ -d %{_builddir}/linux-stage/wwwroot ]; then
  echo "Unexpected external wwwroot directory found in %{_builddir}/linux-stage/wwwroot" >&2
  exit 1
fi

CC_x86_64_unknown_linux_musl=musl-gcc \
  cargo build --release \
  --manifest-path rust/jinraiftpd-engine/Cargo.toml \
  --target %{rust_target}

install -m 0755 \
  rust/jinraiftpd-engine/target/%{rust_target}/release/jinraiftpd-engine \
  %{_builddir}/linux-stage/jinraiftpd-engine

%install
install -d -m 0755 %{buildroot}/opt/jinraiftpd
install -d -m 0750 %{buildroot}/etc/jinraiftpd
install -d -m 0755 %{buildroot}%{_unitdir}
install -d -m 0755 %{buildroot}%{_docdir}/%{name}

install -m 0755 %{_builddir}/linux-stage/JinraiFTPD.Host %{buildroot}/opt/jinraiftpd/JinraiFTPD.Host
install -m 0755 %{_builddir}/linux-stage/jinraiftpd-engine %{buildroot}/opt/jinraiftpd/jinraiftpd-engine
install -m 0640 deploy/appsettings.Production.json.example %{buildroot}/etc/jinraiftpd/appsettings.Production.json.example
install -m 0644 packaging/jinraiftpd.service %{buildroot}%{_unitdir}/jinraiftpd.service
install -m 0644 LICENSE.txt %{buildroot}%{_docdir}/%{name}/LICENSE.txt
install -m 0644 THIRD-PARTY-NOTICES.md %{buildroot}%{_docdir}/%{name}/THIRD-PARTY-NOTICES.md

%post
%systemd_post jinraiftpd.service
if [ -f %{_datadir}/%{name}/postinstall.sh ]; then
  /bin/sh %{_datadir}/%{name}/postinstall.sh "$@" || :
fi

%preun
%systemd_preun jinraiftpd.service

%postun
%systemd_postun_with_restart jinraiftpd.service

%files
%license LICENSE.txt
%doc THIRD-PARTY-NOTICES.md
/opt/jinraiftpd/JinraiFTPD.Host
/opt/jinraiftpd/jinraiftpd-engine
%config(noreplace) %attr(0640, root, root) /etc/jinraiftpd/appsettings.Production.json.example
%{_unitdir}/jinraiftpd.service

%changelog
* Thu Dec 31 2026 JinraiFTPD Contributors <webmaster@momo-i.org> - 1.9.5-1
- Add template RPM spec file for source RPM (.src.rpm) packaging

