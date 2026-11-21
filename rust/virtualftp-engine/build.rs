use std::path::PathBuf;

fn main() -> Result<(), Box<dyn std::error::Error>> {
    if std::env::var_os("PROTOC").is_none() {
        if let Some(nuget_protoc) = find_nuget_protoc() {
            std::env::set_var("PROTOC", nuget_protoc);
        } else {
            let protoc_path = protoc_bin_vendored::protoc_bin_path()?;
            std::env::set_var("PROTOC", protoc_path);
        }
    }

    let proto_root = PathBuf::from("../../src/VirtualFTP.Contracts/Protos");
    let engine_ipc_proto = proto_root.join("virtualftp/ipc/v1/engine_ipc.proto");
    let common_proto = proto_root.join("virtualftp/ipc/v1/common.proto");
    let vendored_include = protoc_bin_vendored::include_path()?;

    println!("cargo:rerun-if-changed={}", engine_ipc_proto.display());
    println!("cargo:rerun-if-changed={}", common_proto.display());

    tonic_build::configure()
        .build_server(false)
        .build_client(true)
        .compile_protos(&[engine_ipc_proto], &[proto_root, vendored_include])?;

    Ok(())
}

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
