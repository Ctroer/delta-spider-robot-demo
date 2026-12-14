using SpiderRobot.Core;
using SpiderRobot.Core.Interfaces;

namespace SpiderRobot.Communication.Protocols;

/// <summary>离线测试用 PLC：内存寄存器/线圈，不连网。</summary>
public sealed class MockPlcClient : IPlcClient
{
    private readonly Dictionary<ushort, ushort> _registers = new();
    private readonly Dictionary<ushort, bool> _coils = new();

    public bool IsConnected { get; private set; }

    public OperationResult Connect()
    {
        IsConnected = true;
        return OperationResult.Ok();
    }

    public OperationResult Disconnect()
    {
        IsConnected = false;
        return OperationResult.Ok();
    }

    public OperationResult<ushort[]> ReadHoldingRegisters(
        byte unitId, ushort address, ushort count)
    {
        if (!IsConnected)
        {
            return OperationResult<ushort[]>.Fail("Mock PLC 未连接。");
        }

        var values = new ushort[count];
        for (int i = 0; i < count; ++i)
        {
            values[i] = _registers.TryGetValue((ushort)(address + i), out ushort value)
                ? value
                : (ushort)0;
        }
        return OperationResult<ushort[]>.Ok(values);
    }

    public OperationResult WriteSingleRegister(byte unitId, ushort address, ushort value)
    {
        if (!IsConnected)
        {
            return OperationResult.Fail("Mock PLC 未连接。");
        }
        _registers[address] = value;
        return OperationResult.Ok();
    }

    public OperationResult<bool[]> ReadCoils(byte unitId, ushort address, ushort count)
    {
        if (!IsConnected)
        {
            return OperationResult<bool[]>.Fail("Mock PLC 未连接。");
        }

        var values = new bool[count];
        for (int i = 0; i < count; ++i)
        {
            values[i] = _coils.TryGetValue((ushort)(address + i), out bool value) && value;
        }
        return OperationResult<bool[]>.Ok(values);
    }

    public void SetCoil(ushort address, bool value) => _coils[address] = value;

    public void SetRegister(ushort address, ushort value) => _registers[address] = value;

    public void Dispose() => Disconnect();
}
