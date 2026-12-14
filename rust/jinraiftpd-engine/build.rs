//! ============================================================================
//! ファイル名 : build.rs
//! 機能概要   : gRPC IPC 契約（.proto）のコンパイルと protoc パス解決を行うビルドスクリプト
//! 作成者     : momo-i
//! 作成日     : 2026-11-21
//! 更新日     : 2026-12-14
//! ============================================================================

use std::path::PathBuf;

/// [main] protoc の解決および tonic-build による gRPC クライアントコード生成を実行します。
///
/// # 戻り値
/// ビルド処理に成功した場合は `Ok(())`、protoc 検出やコンパイルに失敗した場合は `Err` を返します。
///
/// # 注意点
/// `PROTOC` 環境変数が未設定の場合、NuGet キャッシュまたは同梱バイナリを参照します。
fn main() -> Result<(), Box<dyn std::error::Error>> {
    if std::env::var_os("PROTOC").is_none() {
        if let Some(nuget_protoc) = find_nuget_protoc() {
            std::env::set_var("PROTOC", nuget_protoc);
        } else {
            let protoc_path = protoc_bin_vendored::protoc_bin_path()?;
            std::env::set_var("PROTOC", protoc_path);
        }
    }

    let proto_root = PathBuf::from("../../src/JinraiFTPD.Contracts/Protos");
    let engine_ipc_proto = proto_root.join("jinraiftpd/ipc/v1/engine_ipc.proto");
    let common_proto = proto_root.join("jinraiftpd/ipc/v1/common.proto");
    let vendored_include = protoc_bin_vendored::include_path()?;

    println!("cargo:rerun-if-changed={}", engine_ipc_proto.display());
    println!("cargo:rerun-if-changed={}", common_proto.display());

    tonic_build::configure()
        .build_server(false)
        .build_client(true)
        .compile_protos(&[engine_ipc_proto], &[proto_root, vendored_include])?;

    Ok(())
}

/// [find_nuget_protoc] ユーザーの NuGet パッケージキャッシュから `Grpc.Tools` の `protoc.exe` を検索します。
///
/// # 戻り値
/// 検出できた場合はそのパスを `Some(PathBuf)`、見つからない場合は `None` を返します。
///
/// # 注意点
/// Windows x64 用のツールパス（`tools/windows_x64/protoc.exe`）のみを対象とします。
fn find_nuget_protoc() -> Option<PathBuf> {
    let home = std::env::var_os("USERPROFILE").or_else(|| std::env::var_os("HOME"))?;
    let grpc_tools_dir = PathBuf::from(home).join(".nuget/packages/grpc.tools");
    let entries = std::fs::read_dir(grpc_tools_dir).ok()?;
    for entry in entries.flatten() {
        let candidate = entry.path().join("tools/windows_x64/protoc.exe");
        if candidate.is_file() {
            return Some(candidate);
        }
    }
    None
}
