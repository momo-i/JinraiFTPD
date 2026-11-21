using VirtualFTP.Contracts.Ipc.V1;
using CoreErrorCode = VirtualFTP.Core.ErrorCode;
using ProtoErrorCode = VirtualFTP.Contracts.Ipc.V1.ErrorCode;

namespace VirtualFTP.IntegrationTests.Contracts;

public sealed class ProtoContractTests
{
    [Fact]
    public void ProtoErrorCode_ValuesMatchCoreErrorCode()
    {
        foreach (var coreValue in Enum.GetValues<CoreErrorCode>())
        {
            var protoValue = (ProtoErrorCode)(int)coreValue;
            Assert.True(Enum.IsDefined(protoValue), $"Missing proto ErrorCode for {coreValue}");
        }
    }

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

