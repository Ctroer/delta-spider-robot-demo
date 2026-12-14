using System.Net.Sockets;
using SpiderRobot.Core;
using SpiderRobot.Core.Interfaces;

namespace SpiderRobot.Communication.Protocols;

/// <summary>
/// 最小 Modbus TCP 客户端（功能码 01/03/06），不依赖第三方库。
/// 地址约定：Modbus 文档里的 40001 对应 PDU 地址 0；
/// 调用方如果要读写 40001，应传 address = 0。本项目统一用 0 基地址。
/// </summary>
public sealed class ModbusTcpClient : IPlcClient
{
    private readonly string _host;
    private readonly int _port;
    private readonly object _gate = new();
    private TcpClient? _client;
    private NetworkStream? _stream;
    private ushort _transactionId;

    public ModbusTcpClient(string host, int port = 502, TimeSpan? timeout = null)
    {
        _host = host;
        _port = port;
        Timeout = timeout ?? TimeSpan.FromSeconds(2);
    }

    public TimeSpan Timeout { get; }
    public bool IsConnected => _client?.Connected == true;

    public OperationResult Connect()
    {
        lock (_gate)
        {
            if (IsConnected)
            {
                return OperationResult.Ok();
            }

            try
            {
                Disconnect();
                var client = new TcpClient
                {
                    NoDelay = true,
                    ReceiveTimeout = (int)Timeout.TotalMilliseconds,
                    SendTimeout = (int)Timeout.TotalMilliseconds,
                };
                client.ConnectAsync(_host, _port).GetAwaiter().GetResult();
                _client = client;
                _stream = client.GetStream();
                return OperationResult.Ok();
            }
            catch (Exception ex)
            {
                Disconnect();
                return OperationResult.Fail($"Modbus TCP 连接 {_host}:{_port} 失败：{ex.Message}");
            }
        }
    }

    public OperationResult Disconnect()
    {
        lock (_gate)
        {
            try { _stream?.Dispose(); } catch { /* ignore */ }
            try { _client?.Dispose(); } catch { /* ignore */ }
            _stream = null;
            _client = null;
        }
        return OperationResult.Ok();
    }

    public OperationResult<ushort[]> ReadHoldingRegisters(
        byte unitId, ushort address, ushort count)
    {
        if (count == 0 || count > 125)
        {
            return OperationResult<ushort[]>.Fail("读取寄存器数量必须在 1~125 之间。");
        }

        byte[] pdu = new byte[5];
        pdu[0] = 0x03;
        WriteUInt16(pdu, 1, address);
        WriteUInt16(pdu, 3, count);

        OperationResult<byte[]> response = Transact(unitId, pdu);
        if (!response.Success)
        {
            return OperationResult<ushort[]>.Fail(response.Error ?? "Modbus 读取失败");
        }

        byte[] data = response.Value!;
        if (data.Length < 2 || data[0] != 0x03)
        {
            return OperationResult<ushort[]>.Fail("Modbus 响应功能码不正确。");
        }
        int byteCount = data[1];
        if (data.Length < 2 + byteCount || byteCount != count * 2)
        {
            return OperationResult<ushort[]>.Fail("Modbus 响应字节数不正确。");
        }

        var values = new ushort[count];
        for (int i = 0; i < count; ++i)
        {
            values[i] = (ushort)((data[2 + i * 2] << 8) | data[3 + i * 2]);
        }
        return OperationResult<ushort[]>.Ok(values);
    }

    public OperationResult WriteSingleRegister(byte unitId, ushort address, ushort value)
    {
        byte[] pdu = new byte[5];
        pdu[0] = 0x06;
        WriteUInt16(pdu, 1, address);
        WriteUInt16(pdu, 3, value);

        OperationResult<byte[]> response = Transact(unitId, pdu);
        if (!response.Success)
        {
            return OperationResult.Fail(response.Error ?? "Modbus 写入失败");
        }

        byte[] data = response.Value!;
        if (data.Length < 5 || data[0] != 0x06)
        {
            return OperationResult.Fail("Modbus 写单寄存器响应不正确。");
        }
        return OperationResult.Ok();
    }

    public OperationResult<bool[]> ReadCoils(byte unitId, ushort address, ushort count)
    {
        if (count == 0 || count > 2000)
        {
            return OperationResult<bool[]>.Fail("读取线圈数量必须在 1~2000 之间。");
        }

        byte[] pdu = new byte[5];
        pdu[0] = 0x01;
        WriteUInt16(pdu, 1, address);
        WriteUInt16(pdu, 3, count);

        OperationResult<byte[]> response = Transact(unitId, pdu);
        if (!response.Success)
        {
            return OperationResult<bool[]>.Fail(response.Error ?? "Modbus 读线圈失败");
        }

        byte[] data = response.Value!;
        if (data.Length < 2 || data[0] != 0x01)
        {
            return OperationResult<bool[]>.Fail("Modbus 读线圈响应功能码不正确。");
        }

        int byteCount = data[1];
        if (data.Length < 2 + byteCount)
        {
            return OperationResult<bool[]>.Fail("Modbus 读线圈响应字节数不正确。");
        }

        var values = new bool[count];
        for (int i = 0; i < count; ++i)
        {
            values[i] = (data[2 + i / 8] & (1 << (i % 8))) != 0;
        }
        return OperationResult<bool[]>.Ok(values);
    }

    private OperationResult<byte[]> Transact(byte unitId, byte[] pdu)
    {
        lock (_gate)
        {
            if (!IsConnected)
            {
                OperationResult connected = Connect();
                if (!connected.Success)
                {
                    return OperationResult<byte[]>.Fail(connected.Error ?? "未连接");
                }
            }

            try
            {
                NetworkStream stream = _stream!;
                ushort transaction = unchecked(++_transactionId);

                byte[] frame = new byte[7 + pdu.Length];
                WriteUInt16(frame, 0, transaction);
                WriteUInt16(frame, 2, 0); // protocol id
                WriteUInt16(frame, 4, (ushort)(1 + pdu.Length)); // unit + PDU
                frame[6] = unitId;
                Array.Copy(pdu, 0, frame, 7, pdu.Length);

                stream.Write(frame, 0, frame.Length);
                stream.Flush();

                byte[] header = ReadExact(stream, 7);
                ushort responseTransaction = (ushort)((header[0] << 8) | header[1]);
                ushort protocol = (ushort)((header[2] << 8) | header[3]);
                ushort length = (ushort)((header[4] << 8) | header[5]);
                if (protocol != 0 || length < 2 || length > 260)
                {
                    return OperationResult<byte[]>.Fail("Modbus 响应头不合法。");
                }
                if (responseTransaction != transaction)
                {
                    return OperationResult<byte[]>.Fail("Modbus 事务号不匹配。");
                }

                byte[] responsePdu = ReadExact(stream, length - 1);
                if ((responsePdu[0] & 0x80) != 0)
                {
                    byte exceptionCode = responsePdu.Length > 1 ? responsePdu[1] : (byte)0;
                    return OperationResult<byte[]>.Fail(
                        $"Modbus 异常响应，功能码 0x{responsePdu[0]:X2}，异常码 {exceptionCode}。");
                }
                return OperationResult<byte[]>.Ok(responsePdu);
            }
            catch (Exception ex)
            {
                Disconnect();
                return OperationResult<byte[]>.Fail($"Modbus 通讯失败：{ex.Message}");
            }
        }
    }

    private static byte[] ReadExact(NetworkStream stream, int count)
    {
        byte[] buffer = new byte[count];
        int offset = 0;
        while (offset < count)
        {
            int read = stream.Read(buffer, offset, count - offset);
            if (read <= 0)
            {
                throw new IOException("Modbus 连接被对方关闭。");
            }
            offset += read;
        }
        return buffer;
    }

    private static void WriteUInt16(byte[] buffer, int offset, ushort value)
    {
        buffer[offset] = (byte)(value >> 8);
        buffer[offset + 1] = (byte)value;
    }

    public void Dispose() => Disconnect();
}
