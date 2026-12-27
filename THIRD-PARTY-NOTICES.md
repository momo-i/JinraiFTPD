# Third-Party Software Notices (THIRD-PARTY-NOTICES)

## 1. 概要

JinraiFTPD 本体は [MIT License](LICENSE.txt) のもとで公開されています。
本ファイルは配布バイナリに含まれる第三者 OSS 依存ライブラリ（.NET / NuGet および Rust / Cargo）のライセンス一覧と主要な著作権表示・条文を、以下のコマンドで決定論的に自動生成したものです（手動編集禁止）。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/oss-license-check.ps1 -Mode generate
```

## 2. 配布対象 .NET (NuGet) 依存ライブラリ一覧 (74 件)

| パッケージ ID | バージョン | ライセンス | 著作者 / 配布元 URL |
| :--- | :--- | :--- | :--- |
| `Avalonia` | `11.3.12` | `MIT` | Avalonia Team (https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link) |
| `Avalonia.Angle.Windows.Natives` | `2.1.25547.20250602` | `BSD-3-Clause (LICENSE file)` | Avalonia Team (https://avaloniaui.net/) |
| `Avalonia.BuildServices` | `11.3.2` | `MIT` | Avalonia Team (https://avaloniaui.net/) |
| `Avalonia.Desktop` | `11.3.12` | `MIT` | Avalonia Team (https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link) |
| `Avalonia.FreeDesktop` | `11.3.12` | `MIT` | Avalonia Team (https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link) |
| `Avalonia.Native` | `11.3.12` | `MIT` | Avalonia Team (https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link) |
| `Avalonia.Remote.Protocol` | `11.3.12` | `MIT` | Avalonia Team (https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link) |
| `Avalonia.Skia` | `11.3.12` | `MIT` | Avalonia Team (https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link) |
| `Avalonia.Themes.Fluent` | `11.3.12` | `MIT` | Avalonia Team (https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link) |
| `Avalonia.Win32` | `11.3.12` | `MIT` | Avalonia Team (https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link) |
| `Avalonia.X11` | `11.3.12` | `MIT` | Avalonia Team (https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link) |
| `BouncyCastle.Cryptography` | `2.7.0` | `MIT` | Legion of the Bouncy Castle Inc. (https://www.bouncycastle.org/stable/nuget/csharp/website) |
| `CommunityToolkit.Mvvm` | `8.4.0` | `MIT` | Microsoft (https://github.com/CommunityToolkit/dotnet) |
| `Fido2` | `4.3.3` | `MIT` | Fido2 (https://github.com/passwordless-lib/fido2-net-lib) |
| `Fido2.Models` | `4.3.3` | `MIT` | Fido2.Models (https://github.com/passwordless-lib/fido2-net-lib) |
| `FluentValidation` | `12.2.0` | `Apache-2.0` | Jeremy Skinner (https://fluentvalidation.net/) |
| `Google.Protobuf` | `3.29.3` | `BSD-3-Clause` | Google Inc. (https://github.com/protocolbuffers/protobuf) |
| `Grpc.AspNetCore.Server` | `2.67.0` | `Apache-2.0` | The gRPC Authors (https://github.com/grpc/grpc-dotnet) |
| `Grpc.Core.Api` | `2.67.0` | `Apache-2.0` | The gRPC Authors (https://github.com/grpc/grpc-dotnet) |
| `Grpc.Net.Client` | `2.67.0` | `Apache-2.0` | The gRPC Authors (https://github.com/grpc/grpc-dotnet) |
| `Grpc.Net.Common` | `2.67.0` | `Apache-2.0` | The gRPC Authors (https://github.com/grpc/grpc-dotnet) |
| `Grpc.Tools` | `2.69.0` | `Apache-2.0` | The gRPC Authors (https://github.com/grpc/grpc) |
| `HarfBuzzSharp` | `8.3.1.1` | `MIT` | Microsoft (https://go.microsoft.com/fwlink/?linkid=868515) |
| `HarfBuzzSharp.NativeAssets.Linux` | `8.3.1.1` | `MIT` | Microsoft (https://go.microsoft.com/fwlink/?linkid=868515) |
| `HarfBuzzSharp.NativeAssets.WebAssembly` | `8.3.1.1` | `MIT` | Microsoft (https://go.microsoft.com/fwlink/?linkid=868515) |
| `HarfBuzzSharp.NativeAssets.Win32` | `8.3.1.1` | `MIT` | Microsoft (https://go.microsoft.com/fwlink/?linkid=868515) |
| `HarfBuzzSharp.NativeAssets.macOS` | `8.3.1.1` | `MIT` | Microsoft (https://go.microsoft.com/fwlink/?linkid=868515) |
| `MicroCom.Runtime` | `0.11.0` | `MIT` | MicroCom.Runtime |
| `Microsoft.Bcl.Memory` | `9.0.14` | `MIT` | Microsoft (https://dot.net/) |
| `Microsoft.Bcl.TimeProvider` | `8.0.1` | `MIT` | Microsoft (https://dot.net/) |
| `Microsoft.Data.Sqlite.Core` | `10.0.15` | `MIT` | Microsoft (https://docs.microsoft.com/dotnet/standard/data/sqlite/) |
| `Microsoft.EntityFrameworkCore` | `10.0.15` | `MIT` | Microsoft (https://docs.microsoft.com/ef/core/) |
| `Microsoft.EntityFrameworkCore.Abstractions` | `10.0.15` | `MIT` | Microsoft (https://docs.microsoft.com/ef/core/) |
| `Microsoft.EntityFrameworkCore.Analyzers` | `10.0.15` | `MIT` | Microsoft (https://docs.microsoft.com/ef/core/) |
| `Microsoft.EntityFrameworkCore.Relational` | `10.0.15` | `MIT` | Microsoft (https://docs.microsoft.com/ef/core/) |
| `Microsoft.EntityFrameworkCore.Sqlite` | `10.0.15` | `MIT` | Microsoft (https://docs.microsoft.com/ef/core/) |
| `Microsoft.EntityFrameworkCore.Sqlite.Core` | `10.0.15` | `MIT` | Microsoft (https://docs.microsoft.com/ef/core/) |
| `Microsoft.Extensions.Caching.Abstractions` | `10.0.15` | `MIT` | Microsoft (https://dot.net/) |
| `Microsoft.Extensions.Caching.Memory` | `10.0.15` | `MIT` | Microsoft (https://dot.net/) |
| `Microsoft.Extensions.Configuration.Abstractions` | `10.0.15` | `MIT` | Microsoft (https://dot.net/) |
| `Microsoft.Extensions.DependencyInjection` | `10.0.15` | `MIT` | Microsoft (https://dot.net/) |
| `Microsoft.Extensions.DependencyInjection.Abstractions` | `10.0.15` | `MIT` | Microsoft (https://dot.net/) |
| `Microsoft.Extensions.DependencyModel` | `10.0.15` | `MIT` | Microsoft (https://dot.net/) |
| `Microsoft.Extensions.Diagnostics.Abstractions` | `10.0.0` | `MIT` | Microsoft (https://dot.net/) |
| `Microsoft.Extensions.FileProviders.Abstractions` | `10.0.0` | `MIT` | Microsoft (https://dot.net/) |
| `Microsoft.Extensions.Hosting.Abstractions` | `10.0.0` | `MIT` | Microsoft (https://dot.net/) |
| `Microsoft.Extensions.Hosting.Systemd` | `10.0.3` | `MIT` | Microsoft (https://dot.net/) |
| `Microsoft.Extensions.Hosting.WindowsServices` | `10.0.3` | `MIT` | Microsoft (https://dot.net/) |
| `Microsoft.Extensions.Logging` | `10.0.15` | `MIT` | Microsoft (https://dot.net/) |
| `Microsoft.Extensions.Logging.Abstractions` | `10.0.15` | `MIT` | Microsoft (https://dot.net/) |
| `Microsoft.Extensions.Options` | `10.0.15` | `MIT` | Microsoft (https://dot.net/) |
| `Microsoft.Extensions.Primitives` | `10.0.15` | `MIT` | Microsoft (https://dot.net/) |
| `Microsoft.IdentityModel.Abstractions` | `8.2.0` | `MIT` | Microsoft (https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `Microsoft.IdentityModel.JsonWebTokens` | `8.2.0` | `MIT` | Microsoft (https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `Microsoft.IdentityModel.Logging` | `8.2.0` | `MIT` | Microsoft (https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `Microsoft.IdentityModel.Tokens` | `8.2.0` | `MIT` | Microsoft (https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `Microsoft.Win32.SystemEvents` | `6.0.0` | `MIT` | Microsoft (https://dot.net/) |
| `NSec.Cryptography` | `25.4.0` | `MIT` | Klaus Hartke (https://nsec.rocks/) |
| `Npgsql` | `10.0.3` | `PostgreSQL` | Shay Rojansky,Nikita Kazmin,Brar Piening,Nino Floris,Yoh Deadfall,Austin Drenski,Emil Lenngren,Francisco Figueiredo Jr.,Kenji Uno (https://github.com/npgsql/npgsql) |
| `Npgsql.EntityFrameworkCore.PostgreSQL` | `10.0.3` | `PostgreSQL` | Shay Rojansky,Austin Drenski,Yoh Deadfall (https://github.com/npgsql/efcore.pg) |
| `QRCoder` | `1.9.0` | `MIT` | Raffael Herrmann, Shane Krueger |
| `SQLitePCLRaw.bundle_e_sqlite3` | `2.1.13` | `Apache-2.0` | Eric Sink |
| `SQLitePCLRaw.core` | `2.1.13` | `Apache-2.0` | Eric Sink |
| `SQLitePCLRaw.lib.e_sqlite3` | `2.1.13` | `Apache-2.0` | Eric Sink |
| `SQLitePCLRaw.provider.e_sqlite3` | `2.1.13` | `Apache-2.0` | Eric Sink |
| `SkiaSharp` | `2.88.9` | `MIT` | Microsoft (https://go.microsoft.com/fwlink/?linkid=868515) |
| `SkiaSharp.NativeAssets.Linux` | `2.88.9` | `MIT` | Microsoft (https://go.microsoft.com/fwlink/?linkid=868515) |
| `SkiaSharp.NativeAssets.WebAssembly` | `2.88.9` | `MIT` | Microsoft (https://go.microsoft.com/fwlink/?linkid=868515) |
| `SkiaSharp.NativeAssets.Win32` | `2.88.9` | `MIT` | Microsoft (https://go.microsoft.com/fwlink/?linkid=868515) |
| `SkiaSharp.NativeAssets.macOS` | `2.88.9` | `MIT` | Microsoft (https://go.microsoft.com/fwlink/?linkid=868515) |
| `System.Drawing.Common` | `6.0.0` | `MIT` | Microsoft (https://dot.net/) |
| `System.ServiceProcess.ServiceController` | `10.0.3` | `MIT` | Microsoft (https://dot.net/) |
| `Tmds.DBus.Protocol` | `0.21.3` | `MIT` | Tom Deseyn |
| `libsodium` | `1.0.20.1` | `ISC` | Frank Denis (https://libsodium.org/) |

## 3. 配布・ビルド対象 Rust (Cargo) 依存クレート一覧 (296 件)

| クレート名 | バージョン | ライセンス | リポジトリ URL |
| :--- | :--- | :--- | :--- |
| `adler2` | `2.0.1` | `0BSD OR MIT OR Apache-2.0` | https://github.com/oyvindln/adler2 |
| `aead` | `0.6.1` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/traits |
| `aes` | `0.9.4` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/block-ciphers |
| `aes-gcm` | `0.11.1` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/AEADs |
| `aho-corasick` | `1.1.5` | `Unlicense OR MIT` | https://github.com/BurntSushi/aho-corasick |
| `anyhow` | `1.0.104` | `MIT OR Apache-2.0` | https://github.com/dtolnay/anyhow |
| `argon2` | `0.6.0` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/password-hashes |
| `async-stream` | `0.3.6` | `MIT` | https://github.com/tokio-rs/async-stream |
| `async-stream-impl` | `0.3.6` | `MIT` | https://github.com/tokio-rs/async-stream |
| `async-trait` | `0.1.92` | `MIT OR Apache-2.0` | https://github.com/dtolnay/async-trait |
| `atomic-waker` | `1.1.2` | `Apache-2.0 OR MIT` | https://github.com/smol-rs/atomic-waker |
| `autocfg` | `1.5.1` | `Apache-2.0 OR MIT` | https://github.com/cuviper/autocfg |
| `aws-lc-rs` | `1.19.0` | `ISC AND (Apache-2.0 OR ISC)` | https://github.com/aws/aws-lc-rs |
| `aws-lc-sys` | `0.47.0` | `ISC AND (Apache-2.0 OR ISC) AND Apache-2.0 AND MIT AND BSD-3-Clause AND (Apache-2.0 OR ISC OR MIT) AND (Apache-2.0 OR ISC OR MIT-0)` | https://github.com/aws/aws-lc-rs |
| `axum` | `0.7.9` | `MIT` | https://github.com/tokio-rs/axum |
| `axum-core` | `0.4.5` | `MIT` | https://github.com/tokio-rs/axum |
| `base16ct` | `1.0.0` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/formats |
| `base64` | `0.22.1` | `MIT OR Apache-2.0` | https://github.com/marshallpierce/rust-base64 |
| `base64ct` | `1.8.3` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/formats |
| `bcrypt-pbkdf` | `0.11.0` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/password-hashes |
| `bitflags` | `2.13.2` | `MIT OR Apache-2.0` | https://github.com/bitflags/bitflags |
| `blake2` | `0.11.0` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/hashes |
| `block-buffer` | `0.12.3` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/utils |
| `block-padding` | `0.4.2` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/utils |
| `blowfish` | `0.10.0` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/block-ciphers |
| `bumpalo` | `3.20.4` | `MIT OR Apache-2.0` | https://github.com/fitzgen/bumpalo |
| `byteorder` | `1.5.1` | `Unlicense OR MIT` | https://github.com/BurntSushi/byteorder |
| `bytes` | `1.12.2` | `MIT` | https://github.com/tokio-rs/bytes |
| `cbc` | `0.2.1` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/block-modes |
| `cc` | `1.11.2` | `MIT OR Apache-2.0` | https://github.com/rust-lang/cc-rs |
| `cfg-if` | `1.0.5` | `MIT OR Apache-2.0` | https://github.com/rust-lang/cfg-if |
| `cfg_aliases` | `0.2.2` | `MIT` | https://github.com/katharostech/cfg_aliases |
| `chacha20` | `0.10.2` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/stream-ciphers |
| `cipher` | `0.5.3` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/traits |
| `cmake` | `0.1.58` | `MIT OR Apache-2.0` | https://github.com/rust-lang/cmake-rs |
| `cmov` | `0.5.4` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/utils |
| `const-oid` | `0.10.3` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/formats |
| `cpubits` | `0.1.1` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/utils |
| `cpufeatures` | `0.3.2` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/utils |
| `crc32fast` | `1.5.6` | `MIT OR Apache-2.0` | https://github.com/srijs/rust-crc32fast |
| `crossbeam-utils` | `0.8.23` | `MIT OR Apache-2.0` | https://github.com/crossbeam-rs/crossbeam |
| `crypto-bigint` | `0.7.12` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/crypto-bigint |
| `crypto-common` | `0.2.2` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/traits |
| `crypto-primes` | `0.7.2` | `Apache-2.0 OR MIT` | https://github.com/entropyxyz/crypto-primes |
| `ctr` | `0.10.1` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/block-modes |
| `ctutils` | `0.4.9` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/utils |
| `curve25519-dalek` | `5.1.1` | `BSD-3-Clause` | https://github.com/dalek-cryptography/curve25519-dalek/tree/main/curve25519-dalek |
| `curve25519-dalek-derive` | `0.1.1` | `MIT/Apache-2.0 (SPDX: MIT OR Apache-2.0)` | https://github.com/dalek-cryptography/curve25519-dalek |
| `dashmap` | `6.2.1` | `MIT` | https://github.com/xacrimon/dashmap |
| `data-encoding` | `2.11.1` | `MIT` | https://github.com/ia0/data-encoding |
| `delegate` | `0.13.5` | `MIT OR Apache-2.0` | https://github.com/kobzol/rust-delegate |
| `der` | `0.8.3` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/formats |
| `des` | `0.9.0` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/block-ciphers |
| `digest` | `0.11.3` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/traits |
| `dunce` | `1.0.5` | `CC0-1.0 OR MIT-0 OR Apache-2.0` | https://gitlab.com/kornelski/dunce |
| `ecdsa` | `0.17.1` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/signatures |
| `ed25519` | `3.0.0` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/signatures |
| `ed25519-dalek` | `3.0.0` | `BSD-3-Clause` | https://github.com/dalek-cryptography/curve25519-dalek/tree/main/ed25519-dalek |
| `either` | `1.19.0` | `MIT OR Apache-2.0` | https://github.com/rayon-rs/either |
| `elliptic-curve` | `0.14.3` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/traits |
| `enum_dispatch` | `0.3.13` | `MIT OR Apache-2.0` | https://gitlab.com/antonok/enum_dispatch |
| `equivalent` | `1.0.3` | `Apache-2.0 OR MIT` | https://github.com/indexmap-rs/equivalent |
| `errno` | `0.3.15` | `MIT OR Apache-2.0` | https://github.com/lambda-fairy/rust-errno |
| `fastrand` | `2.5.0` | `Apache-2.0 OR MIT` | https://github.com/smol-rs/fastrand |
| `ff` | `0.14.0` | `MIT/Apache-2.0 (SPDX: MIT OR Apache-2.0)` | https://github.com/zkcrypto/ff |
| `fiat-crypto` | `0.3.0` | `MIT OR Apache-2.0 OR BSD-1-Clause` | https://github.com/mit-plv/fiat-crypto |
| `find-msvc-tools` | `0.1.15` | `MIT OR Apache-2.0` | https://github.com/rust-lang/cc-rs |
| `fixedbitset` | `0.5.9` | `MIT OR Apache-2.0` | https://github.com/petgraph/fixedbitset |
| `flate2` | `1.1.11` | `MIT OR Apache-2.0` | https://github.com/rust-lang/flate2-rs |
| `fnv` | `1.0.7` | `Apache-2.0 / MIT (SPDX: Apache-2.0 OR MIT)` | https://github.com/servo/rust-fnv |
| `fs_extra` | `1.3.0` | `MIT` | https://github.com/webdesus/fs_extra |
| `futures` | `0.3.34` | `MIT OR Apache-2.0` | https://github.com/rust-lang/futures-rs |
| `futures-channel` | `0.3.34` | `MIT OR Apache-2.0` | https://github.com/rust-lang/futures-rs |
| `futures-core` | `0.3.34` | `MIT OR Apache-2.0` | https://github.com/rust-lang/futures-rs |
| `futures-executor` | `0.3.34` | `MIT OR Apache-2.0` | https://github.com/rust-lang/futures-rs |
| `futures-io` | `0.3.34` | `MIT OR Apache-2.0` | https://github.com/rust-lang/futures-rs |
| `futures-macro` | `0.3.34` | `MIT OR Apache-2.0` | https://github.com/rust-lang/futures-rs |
| `futures-sink` | `0.3.34` | `MIT OR Apache-2.0` | https://github.com/rust-lang/futures-rs |
| `futures-task` | `0.3.34` | `MIT OR Apache-2.0` | https://github.com/rust-lang/futures-rs |
| `futures-util` | `0.3.34` | `MIT OR Apache-2.0` | https://github.com/rust-lang/futures-rs |
| `getrandom` | `0.2.17` | `MIT OR Apache-2.0` | https://github.com/rust-random/getrandom |
| `getrandom` | `0.4.3` | `MIT OR Apache-2.0` | https://github.com/rust-random/getrandom |
| `ghash` | `0.6.0` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/universal-hashes |
| `gloo-timers` | `0.4.1` | `MIT OR Apache-2.0` | https://github.com/rustwasm/gloo/tree/master/crates/timers |
| `group` | `0.14.0` | `MIT/Apache-2.0 (SPDX: MIT OR Apache-2.0)` | https://github.com/zkcrypto/group |
| `h2` | `0.4.20` | `MIT` | https://github.com/hyperium/h2 |
| `hashbrown` | `0.12.3` | `MIT OR Apache-2.0` | https://github.com/rust-lang/hashbrown |
| `hashbrown` | `0.14.5` | `MIT OR Apache-2.0` | https://github.com/rust-lang/hashbrown |
| `hashbrown` | `0.17.1` | `MIT OR Apache-2.0` | https://github.com/rust-lang/hashbrown |
| `heck` | `0.5.0` | `MIT OR Apache-2.0` | https://github.com/withoutboats/heck |
| `hex` | `0.4.3` | `MIT OR Apache-2.0` | https://github.com/KokaKiwi/rust-hex |
| `hex-literal` | `1.1.0` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/utils |
| `hkdf` | `0.13.0` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/KDFs/ |
| `hmac` | `0.13.0` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/MACs |
| `http` | `1.5.0` | `MIT OR Apache-2.0` | https://github.com/hyperium/http |
| `http-body` | `1.1.0` | `MIT` | https://github.com/hyperium/http-body |
| `http-body-util` | `0.1.5` | `MIT` | https://github.com/hyperium/http-body |
| `httparse` | `1.10.1` | `MIT OR Apache-2.0` | https://github.com/seanmonstar/httparse |
| `httpdate` | `1.0.3` | `MIT OR Apache-2.0` | https://github.com/pyfisch/httpdate |
| `hybrid-array` | `0.4.16` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/hybrid-array |
| `hyper` | `1.12.0` | `MIT` | https://github.com/hyperium/hyper |
| `hyper-timeout` | `0.5.2` | `MIT OR Apache-2.0` | https://github.com/hjr3/hyper-timeout |
| `hyper-util` | `0.1.21` | `MIT` | https://github.com/hyperium/hyper-util |
| `indexmap` | `1.9.3` | `Apache-2.0 OR MIT` | https://github.com/bluss/indexmap |
| `indexmap` | `2.14.2` | `Apache-2.0 OR MIT` | https://github.com/indexmap-rs/indexmap |
| `inout` | `0.2.6` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/utils |
| `itertools` | `0.14.0` | `MIT OR Apache-2.0` | https://github.com/rust-itertools/itertools |
| `itoa` | `1.0.19` | `MIT OR Apache-2.0` | https://github.com/dtolnay/itoa |
| `jiff` | `1.1.1` | `Unlicense OR MIT` | https://github.com/BurntSushi/jiff |
| `jiff-core` | `1.1.1` | `Unlicense OR MIT` | https://github.com/BurntSushi/jiff |
| `jiff-static` | `1.1.1` | `Unlicense OR MIT` | https://github.com/BurntSushi/jiff |
| `jobserver` | `0.1.35` | `MIT OR Apache-2.0` | https://github.com/rust-lang/jobserver-rs |
| `js-sys` | `0.3.108` | `MIT OR Apache-2.0` | https://github.com/wasm-bindgen/wasm-bindgen/tree/master/crates/js-sys |
| `keccak` | `0.2.4` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/sponges |
| `kem` | `0.3.0` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/traits |
| `lazy_static` | `1.5.1` | `MIT OR Apache-2.0` | https://github.com/rust-lang-nursery/lazy-static.rs |
| `libc` | `0.2.191` | `MIT OR Apache-2.0` | https://github.com/rust-lang/libc |
| `linux-raw-sys` | `0.12.1` | `Apache-2.0 WITH LLVM-exception OR Apache-2.0 OR MIT` | https://github.com/sunfishcode/linux-raw-sys |
| `lock_api` | `0.4.14` | `MIT OR Apache-2.0` | https://github.com/Amanieu/parking_lot |
| `log` | `0.4.35` | `MIT OR Apache-2.0` | https://github.com/rust-lang/log |
| `matchers` | `0.2.0` | `MIT` | https://github.com/hawkw/matchers |
| `matchit` | `0.7.3` | `MIT AND BSD-3-Clause` | https://github.com/ibraheemdev/matchit |
| `md5` | `0.8.1` | `Apache-2.0 OR MIT` | https://github.com/stainless-steel/md5 |
| `memchr` | `2.8.3` | `Unlicense OR MIT` | https://github.com/BurntSushi/memchr |
| `mime` | `0.3.18` | `MIT OR Apache-2.0` | https://github.com/hyperium/mime |
| `miniz_oxide` | `0.9.1` | `MIT OR Zlib OR Apache-2.0` | https://github.com/Frommi/miniz_oxide/tree/master/miniz_oxide |
| `mio` | `1.2.5` | `MIT` | https://github.com/tokio-rs/mio |
| `ml-dsa` | `0.1.3` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/signatures |
| `ml-kem` | `0.3.8` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/KEMs |
| `module-lattice` | `0.2.7` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/KEMs |
| `multimap` | `0.10.1` | `MIT OR Apache-2.0` | https://github.com/havarnov/multimap |
| `nix` | `0.31.4` | `MIT` | https://github.com/nix-rust/nix |
| `nu-ansi-term` | `0.50.3` | `MIT` | https://github.com/nushell/nu-ansi-term |
| `num-bigint` | `0.5.1` | `MIT OR Apache-2.0` | https://github.com/rust-num/num-bigint |
| `num-integer` | `0.1.47` | `MIT OR Apache-2.0` | https://github.com/rust-num/num-integer |
| `num-traits` | `0.2.19` | `MIT OR Apache-2.0` | https://github.com/rust-num/num-traits |
| `once_cell` | `1.21.4` | `MIT OR Apache-2.0` | https://github.com/matklad/once_cell |
| `p256` | `0.14.0` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/elliptic-curves |
| `p384` | `0.14.0` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/elliptic-curves |
| `p521` | `0.14.1` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/elliptic-curves |
| `pageant` | `0.2.5` | `Apache-2.0` | https://github.com/warp-tech/russh |
| `parking_lot` | `0.12.5` | `MIT OR Apache-2.0` | https://github.com/Amanieu/parking_lot |
| `parking_lot_core` | `0.9.12` | `MIT OR Apache-2.0` | https://github.com/Amanieu/parking_lot |
| `password-hash` | `0.6.1` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/traits |
| `pbkdf2` | `0.13.0` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/password-hashes |
| `pem-rfc7468` | `1.0.0` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/formats |
| `percent-encoding` | `2.3.2` | `MIT OR Apache-2.0` | https://github.com/servo/rust-url/ |
| `petgraph` | `0.7.1` | `MIT OR Apache-2.0` | https://github.com/petgraph/petgraph |
| `phc` | `0.6.1` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/formats |
| `pin-project` | `1.2.0` | `Apache-2.0 OR MIT` | https://github.com/taiki-e/pin-project |
| `pin-project-internal` | `1.2.0` | `Apache-2.0 OR MIT` | https://github.com/taiki-e/pin-project |
| `pin-project-lite` | `0.2.19` | `Apache-2.0 OR MIT` | https://github.com/taiki-e/pin-project-lite |
| `pkcs1` | `0.8.0` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/formats |
| `pkcs5` | `0.8.1` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/formats |
| `pkcs8` | `0.11.0` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/formats |
| `pkg-config` | `0.3.34` | `MIT OR Apache-2.0` | https://github.com/rust-lang/pkg-config-rs |
| `poly1305` | `0.9.1` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/universal-hashes |
| `polyval` | `0.7.3` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/universal-hashes |
| `portable-atomic` | `1.15.0` | `Apache-2.0 OR MIT` | https://github.com/taiki-e/portable-atomic |
| `portable-atomic-util` | `0.2.8` | `Apache-2.0 OR MIT` | https://github.com/taiki-e/portable-atomic-util |
| `ppv-lite86` | `0.2.21` | `MIT OR Apache-2.0` | https://github.com/cryptocorrosion/cryptocorrosion |
| `prettyplease` | `0.2.37` | `MIT OR Apache-2.0` | https://github.com/dtolnay/prettyplease |
| `primefield` | `0.14.0` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/elliptic-curves |
| `primeorder` | `0.14.0` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/elliptic-curves |
| `proc-macro2` | `1.0.107` | `MIT OR Apache-2.0` | https://github.com/dtolnay/proc-macro2 |
| `prost` | `0.13.5` | `Apache-2.0` | https://github.com/tokio-rs/prost |
| `prost-build` | `0.13.5` | `Apache-2.0` | https://github.com/tokio-rs/prost |
| `prost-derive` | `0.13.5` | `Apache-2.0` | https://github.com/tokio-rs/prost |
| `prost-types` | `0.13.5` | `Apache-2.0` | https://github.com/tokio-rs/prost |
| `protoc-bin-vendored` | `3.3.0` | `MIT` | https://github.com/stepancheg/rust-protoc-bin-vendored/ |
| `protoc-bin-vendored-linux-aarch_64` | `3.3.0` | `MIT` | https://github.com/stepancheg/rust-protoc-bin-vendored/ |
| `protoc-bin-vendored-linux-ppcle_64` | `3.3.0` | `MIT` | https://github.com/stepancheg/rust-protoc-bin-vendored/ |
| `protoc-bin-vendored-linux-s390_64` | `3.3.0` | `MIT` | https://github.com/stepancheg/rust-protoc-bin-vendored/ |
| `protoc-bin-vendored-linux-x86_32` | `3.3.0` | `MIT` | https://github.com/stepancheg/rust-protoc-bin-vendored/ |
| `protoc-bin-vendored-linux-x86_64` | `3.3.0` | `MIT` | https://github.com/stepancheg/rust-protoc-bin-vendored/ |
| `protoc-bin-vendored-macos-aarch_64` | `3.3.0` | `MIT` | https://github.com/stepancheg/rust-protoc-bin-vendored/ |
| `protoc-bin-vendored-macos-x86_64` | `3.3.0` | `MIT` | https://github.com/stepancheg/rust-protoc-bin-vendored/ |
| `protoc-bin-vendored-win32` | `3.3.0` | `MIT` | https://github.com/stepancheg/rust-protoc-bin-vendored/ |
| `quote` | `1.0.47` | `MIT OR Apache-2.0` | https://github.com/dtolnay/quote |
| `r-efi` | `6.0.0` | `MIT OR Apache-2.0 OR LGPL-2.1-or-later` | https://github.com/r-efi/r-efi |
| `rand` | `0.10.5` | `MIT OR Apache-2.0` | https://github.com/rust-random/rand |
| `rand` | `0.8.8` | `MIT OR Apache-2.0` | https://github.com/rust-random/rand |
| `rand_chacha` | `0.3.1` | `MIT OR Apache-2.0` | https://github.com/rust-random/rand |
| `rand_core` | `0.10.1` | `MIT OR Apache-2.0` | https://github.com/rust-random/rand_core |
| `rand_core` | `0.6.4` | `MIT OR Apache-2.0` | https://github.com/rust-random/rand |
| `redox_syscall` | `0.5.18` | `MIT` | https://gitlab.redox-os.org/redox-os/syscall |
| `regex` | `1.13.2` | `MIT OR Apache-2.0` | https://github.com/rust-lang/regex |
| `regex-automata` | `0.4.19` | `MIT OR Apache-2.0` | https://github.com/rust-lang/regex |
| `regex-syntax` | `0.8.12` | `MIT OR Apache-2.0` | https://github.com/rust-lang/regex |
| `rfc6979` | `0.6.0` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/signatures |
| `ring` | `0.17.14` | `Apache-2.0 AND ISC` | https://github.com/briansmith/ring |
| `rsa` | `0.10.0` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/RSA |
| `russh` | `0.66.2` | `Apache-2.0` | https://github.com/warp-tech/russh |
| `russh-cryptovec` | `0.66.2` | `Apache-2.0` | https://github.com/warp-tech/russh |
| `russh-sftp` | `4.0.0` | `Apache-2.0` | https://github.com/AspectUnk/russh-sftp |
| `russh-util` | `0.66.0` | `Apache-2.0` | https://github.com/warp-tech/russh |
| `rustc_version` | `0.4.1` | `MIT OR Apache-2.0` | https://github.com/djc/rustc-version-rs |
| `rustix` | `1.1.6` | `Apache-2.0 WITH LLVM-exception OR Apache-2.0 OR MIT` | https://github.com/bytecodealliance/rustix |
| `rustls` | `0.23.46` | `Apache-2.0 OR ISC OR MIT` | https://github.com/rustls/rustls |
| `rustls-pki-types` | `1.16.0` | `MIT OR Apache-2.0` | https://github.com/rustls/pki-types |
| `rustls-webpki` | `0.103.17` | `ISC` | https://github.com/rustls/webpki |
| `rustversion` | `1.0.23` | `MIT OR Apache-2.0` | https://github.com/dtolnay/rustversion |
| `salsa20` | `0.11.0` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/stream-ciphers |
| `scopeguard` | `1.2.0` | `MIT OR Apache-2.0` | https://github.com/bluss/scopeguard |
| `scrypt` | `0.12.0` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/password-hashes |
| `sec1` | `0.8.1` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/formats |
| `semver` | `1.0.28` | `MIT OR Apache-2.0` | https://github.com/dtolnay/semver |
| `serde` | `1.0.230` | `MIT OR Apache-2.0` | https://github.com/serde-rs/serde |
| `serde_bytes` | `0.11.19` | `MIT OR Apache-2.0` | https://github.com/serde-rs/bytes |
| `serde_core` | `1.0.230` | `MIT OR Apache-2.0` | https://github.com/serde-rs/serde |
| `serde_derive` | `1.0.230` | `MIT OR Apache-2.0` | https://github.com/serde-rs/serde |
| `serdect` | `0.4.3` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/formats |
| `sha1` | `0.11.0` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/hashes |
| `sha2` | `0.11.3` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/hashes |
| `sha3` | `0.12.0` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/hashes |
| `shake` | `0.1.0` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/XOFs |
| `sharded-slab` | `0.1.7` | `MIT` | https://github.com/hawkw/sharded-slab |
| `shlex` | `2.0.1` | `MIT OR Apache-2.0` | https://github.com/comex/rust-shlex |
| `signal-hook-registry` | `1.4.8` | `MIT OR Apache-2.0` | https://github.com/vorner/signal-hook |
| `signature` | `3.0.0` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/traits |
| `simd-adler32` | `0.3.10` | `MIT` | https://github.com/mcountryman/simd-adler32 |
| `slab` | `0.4.12` | `MIT` | https://github.com/tokio-rs/slab |
| `smallvec` | `1.16.6` | `MIT OR Apache-2.0` | https://github.com/smallvec/smallvec |
| `socket2` | `0.5.10` | `MIT OR Apache-2.0` | https://github.com/rust-lang/socket2 |
| `socket2` | `0.6.5` | `MIT OR Apache-2.0` | https://github.com/rust-lang/socket2 |
| `spki` | `0.8.1` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/formats |
| `sponge-cursor` | `0.1.0` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/utils |
| `ssh-cipher` | `0.4.0` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/SSH |
| `ssh-derive` | `0.4.2` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/SSH |
| `ssh-encoding` | `0.4.3` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/SSH |
| `ssh-key` | `0.7.1` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/SSH |
| `subtle` | `2.6.1` | `BSD-3-Clause` | https://github.com/dalek-cryptography/subtle |
| `syn` | `2.0.119` | `MIT OR Apache-2.0` | https://github.com/dtolnay/syn |
| `syn` | `3.0.10` | `MIT OR Apache-2.0` | https://github.com/dtolnay/syn |
| `sync_wrapper` | `1.0.2` | `Apache-2.0` | https://github.com/Actyx/sync_wrapper |
| `tempfile` | `3.27.0` | `MIT OR Apache-2.0` | https://github.com/Stebalien/tempfile |
| `thiserror` | `2.0.21` | `MIT OR Apache-2.0` | https://github.com/dtolnay/thiserror |
| `thiserror-impl` | `2.0.21` | `MIT OR Apache-2.0` | https://github.com/dtolnay/thiserror |
| `thread_local` | `1.1.10` | `MIT OR Apache-2.0` | https://github.com/Amanieu/thread_local-rs |
| `tokio` | `1.54.1` | `MIT` | https://github.com/tokio-rs/tokio |
| `tokio-macros` | `2.7.2` | `MIT` | https://github.com/tokio-rs/tokio |
| `tokio-rustls` | `0.26.6` | `MIT OR Apache-2.0` | https://github.com/rustls/tokio-rustls |
| `tokio-stream` | `0.1.19` | `MIT` | https://github.com/tokio-rs/tokio |
| `tokio-util` | `0.7.20` | `MIT` | https://github.com/tokio-rs/tokio |
| `tonic` | `0.12.3` | `MIT` | https://github.com/hyperium/tonic |
| `tonic-build` | `0.12.3` | `MIT` | https://github.com/hyperium/tonic |
| `tower` | `0.4.13` | `MIT` | https://github.com/tower-rs/tower |
| `tower` | `0.5.3` | `MIT` | https://github.com/tower-rs/tower |
| `tower-layer` | `0.3.3` | `MIT` | https://github.com/tower-rs/tower |
| `tower-service` | `0.3.3` | `MIT` | https://github.com/tower-rs/tower |
| `tracing` | `0.1.44` | `MIT` | https://github.com/tokio-rs/tracing |
| `tracing-attributes` | `0.1.31` | `MIT` | https://github.com/tokio-rs/tracing |
| `tracing-core` | `0.1.36` | `MIT` | https://github.com/tokio-rs/tracing |
| `tracing-log` | `0.2.0` | `MIT` | https://github.com/tokio-rs/tracing |
| `tracing-subscriber` | `0.3.23` | `MIT` | https://github.com/tokio-rs/tracing |
| `try-lock` | `0.2.5` | `MIT` | https://github.com/seanmonstar/try-lock |
| `typenum` | `1.20.1` | `MIT OR Apache-2.0` | https://github.com/paholg/typenum |
| `unicode-ident` | `1.0.27` | `(MIT OR Apache-2.0) AND Unicode-3.0` | https://github.com/dtolnay/unicode-ident |
| `universal-hash` | `0.6.1` | `MIT OR Apache-2.0` | https://github.com/RustCrypto/traits |
| `untrusted` | `0.9.0` | `ISC` | https://github.com/briansmith/untrusted |
| `valuable` | `0.1.1` | `MIT` | https://github.com/tokio-rs/valuable |
| `want` | `0.3.2` | `MIT` | https://github.com/seanmonstar/want |
| `wasi` | `0.11.1+wasi-snapshot-preview1` | `Apache-2.0 WITH LLVM-exception OR Apache-2.0 OR MIT` | https://github.com/bytecodealliance/wasi |
| `wasm-bindgen` | `0.2.131` | `MIT OR Apache-2.0` | https://github.com/wasm-bindgen/wasm-bindgen |
| `wasm-bindgen-futures` | `0.4.81` | `MIT OR Apache-2.0` | https://github.com/wasm-bindgen/wasm-bindgen/tree/master/crates/futures |
| `wasm-bindgen-macro` | `0.2.131` | `MIT OR Apache-2.0` | https://github.com/wasm-bindgen/wasm-bindgen/tree/master/crates/macro |
| `wasm-bindgen-macro-support` | `0.2.131` | `MIT OR Apache-2.0` | https://github.com/wasm-bindgen/wasm-bindgen/tree/main/crates/macro-support |
| `wasm-bindgen-shared` | `0.2.131` | `MIT OR Apache-2.0` | https://github.com/wasm-bindgen/wasm-bindgen/tree/master/crates/shared |
| `web-time` | `1.1.0` | `MIT OR Apache-2.0` | https://github.com/daxpedda/web-time |
| `windows` | `0.62.2` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows-collections` | `0.3.2` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows-core` | `0.62.2` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows-future` | `0.3.2` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows-implement` | `0.60.2` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows-interface` | `0.59.3` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows-link` | `0.2.1` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows-numerics` | `0.3.1` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows-result` | `0.4.1` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows-strings` | `0.5.1` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows-sys` | `0.52.0` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows-sys` | `0.61.2` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows-targets` | `0.52.6` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows-threading` | `0.2.1` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows_aarch64_gnullvm` | `0.52.6` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows_aarch64_msvc` | `0.52.6` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows_i686_gnu` | `0.52.6` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows_i686_gnullvm` | `0.52.6` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows_i686_msvc` | `0.52.6` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows_x86_64_gnu` | `0.52.6` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows_x86_64_gnullvm` | `0.52.6` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `windows_x86_64_msvc` | `0.52.6` | `MIT OR Apache-2.0` | https://github.com/microsoft/windows-rs |
| `wnaf` | `0.14.1` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/elliptic-curves |
| `zerocopy` | `0.8.63` | `BSD-2-Clause OR Apache-2.0 OR MIT` | https://github.com/google/zerocopy |
| `zerocopy-derive` | `0.8.63` | `BSD-2-Clause OR Apache-2.0 OR MIT` | https://github.com/google/zerocopy |
| `zeroize` | `1.9.2` | `Apache-2.0 OR MIT` | https://github.com/RustCrypto/utils |
| `zlib-rs` | `0.6.10` | `Zlib` | https://github.com/trifectatechfoundation/zlib-rs |

## 4. 主要なライセンス通知・著作権表示

### 4.1 Avalonia.Angle.Windows.Natives (ANGLE Project / BSD-3-Clause)

```text
// Copyright 2018 The ANGLE Project Authors.
// All rights reserved.
//
// Redistribution and use in source and binary forms, with or without
// modification, are permitted provided that the following conditions
// are met:
//
//     Redistributions of source code must retain the above copyright
//     notice, this list of conditions and the following disclaimer.
//
//     Redistributions in binary form must reproduce the above
//     copyright notice, this list of conditions and the following
//     disclaimer in the documentation and/or other materials provided
//     with the distribution.
//
//     Neither the name of TransGaming Inc., Google Inc., 3DLabs Inc.
//     Ltd., nor the names of their contributors may be used to endorse
//     or promote products derived from this software without specific
//     prior written permission.
//
// THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
// "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
// LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS
// FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE
// COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT,
// INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING,
// BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
// LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
// CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT
// LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN
// ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
// POSSIBILITY OF SUCH DAMAGE.
```

### 4.2 MIT License

```text
Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### 4.3 Apache License, Version 2.0

```text
Apache License, Version 2.0 (January 2004)
https://www.apache.org/licenses/LICENSE-2.0

Licensed under the Apache License, Version 2.0 (the "License");
you may not use this file except in compliance with the License.
You may obtain a copy of the License at

    https://www.apache.org/licenses/LICENSE-2.0

Unless required by applicable law or agreed to in writing, software
distributed under the License is distributed on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
See the License for the specific language governing permissions and
limitations under the License.
```

### 4.4 BSD 3-Clause / BSD 2-Clause Licenses

```text
BSD-3-Clause (https://opensource.org/license/bsd-3-clause):
Redistribution and use in source and binary forms, with or without modification,
are permitted provided that the following conditions are met:
1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.
2. Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.
3. Neither the name of the copyright holder nor the names of its contributors
   may be used to endorse or promote products derived from this software
   without specific prior written permission.

BSD-2-Clause (https://opensource.org/license/bsd-2-clause):
Same as conditions 1 and 2 above, with standard AS-IS warranty disclaimer.
```

### 4.5 ISC License

```text
Permission to use, copy, modify, and/or distribute this software for any
purpose with or without fee is hereby granted, provided that the above
copyright notice and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.
```

### 4.6 PostgreSQL License (Npgsql / Npgsql.EntityFrameworkCore.PostgreSQL)

```text
Permission to use, copy, modify, and distribute this software and its
documentation for any purpose, without fee, and without a written agreement
is hereby granted, provided that the above copyright notice and this
paragraph and the following two paragraphs appear in all copies.

IN NO EVENT SHALL THE AUTHOR BE LIABLE TO ANY PARTY FOR DIRECT, INDIRECT,
SPECIAL, INCIDENTAL, OR CONSEQUENTIAL DAMAGES, INCLUDING LOST PROFITS,
ARISING OUT OF THE USE OF THIS SOFTWARE AND ITS DOCUMENTATION, EVEN IF
THE AUTHOR HAS BEEN ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

THE AUTHOR SPECIFICALLY DISCLAIMS ANY WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A
PARTICULAR PURPOSE. THE SOFTWARE PROVIDED HEREUNDER IS ON AN "AS IS" BASIS,
AND THE AUTHOR HAS NO OBLIGATIONS TO PROVIDE MAINTENANCE, SUPPORT, UPDATES,
ENHANCEMENTS, OR MODIFICATIONS.
```

### 4.7 Unicode License v3 / Unlicense / CC0-1.0

- Unicode-3.0: https://www.unicode.org/license.txt
- Unlicense: https://unlicense.org/
- CC0-1.0: https://creativecommons.org/publicdomain/zero/1.0/legalcode
