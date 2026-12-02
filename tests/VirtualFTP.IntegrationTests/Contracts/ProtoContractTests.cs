// ============================================================================
// ファイル名 : ProtoContractTests.cs
// 機能概要   : Protobuf IPC 契約（ErrorCode マッピングおよびメッセージ定義）の統合テスト
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

using VirtualFTP.Contracts.Ipc.V1;
using CoreErrorCode = VirtualFTP.Core.ErrorCode;
using ProtoErrorCode = VirtualFTP.Contracts.Ipc.V1.ErrorCode;

namespace VirtualFTP.IntegrationTests.Contracts;

/// <summary>
/// Protobuf 契約型および列挙値の整合性を検証する統合テストクラスです。
/// </summary>
public sealed class ProtoContractTests
{
    /// <summary>
    /// [ProtoErrorCode_ValuesMatchCoreErrorCode] Core の ErrorCode 値がすべて Protobuf の ErrorCode に定義されていることを検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public void ProtoErrorCode_ValuesMatchCoreErrorCode()
    {
        foreach (var coreValue in Enum.GetValues<CoreErrorCode>())
        {
            var protoValue = (ProtoErrorCode)(int)coreValue;
            Assert.True(Enum.IsDefined(protoValue), $"Missing proto ErrorCode for {coreValue}");
        }
    }

    /// <summary>
    /// [RegisterEngineRequest_ContainsEngineIdField] RegisterEngineRequest の EngineId および ProtocolMajorVersion フィールド設定を検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public void RegisterEngineRequest_ContainsEngineIdField()
    {
        var request = new RegisterEngineRequest
        {
            EngineId = "engine-01",
            ProtocolMajorVersion = 1,
            EngineVersion = "0.1.0",
            Pid = 1234,
        };

        Assert.Equal("engine-01", request.EngineId);
        Assert.Equal(1u, request.ProtocolMajorVersion);
    }
}

