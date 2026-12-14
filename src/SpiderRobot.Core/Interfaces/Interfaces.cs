using SpiderRobot.Core.Models;

namespace SpiderRobot.Core.Interfaces;

/// <summary>
/// 运动控制器抽象。离线测试用 MockMotionController，
/// 真机用 ZMotionController（正运动 ZMC4 R 型，Delta 逆解在控制器内）。
/// </summary>
public interface IMotionController
{
    string Name { get; }
    bool IsConnected { get; }
    bool IsHomed { get; }
    bool IsServoEnabled { get; }
    bool IsInverseKinematicsEnabled { get; }
    bool IsMoving { get; }
    double[] CurrentPosition { get; }

    OperationResult Connect();
    OperationResult Disconnect();
    OperationResult Home();
    OperationResult Jog(int axis, double delta, double speed);
    OperationResult MoveTo(RobotPoint point);
    OperationResult MoveSafeZ(RobotPoint point);
    OperationResult MoveSync(double encoderPosition, RobotPoint point);
    OperationResult Stop();

    OperationResult SetServoEnabled(bool enabled);
    OperationResult EnterDeltaInverseKinematics();
    OperationResult ExitDeltaInverseKinematics();

    OperationResult<bool> IsReachable(RobotPoint point);
    OperationResult<double[]> ReadPosition();
    OperationResult<double> ReadAxisPosition(int axis);
}

/// <summary>视觉系统抽象。离线测试用 MockVisionSystem。</summary>
public interface IVisionSystem
{
    string Name { get; }
    bool IsConnected { get; }
    OperationResult Connect();
    OperationResult Disconnect();
    OperationResult<VisionFrame> TriggerAndDetect(long frameId, TimeSpan timeout);
    Task<OperationResult<VisionFrame>> TriggerAndDetectAsync(
        long frameId, TimeSpan timeout, CancellationToken cancellationToken = default);
}

/// <summary>像素 ↔ 机器人坐标标定。9 点标定是最常见的工业做法。</summary>
public interface ICalibrationService
{
    bool IsCalibrated { get; }
    CalibrationInfo? Info { get; }

    OperationResult<CalibrationInfo> Calibrate(IReadOnlyList<CalibrationPointPair> pairs);
    OperationResult<double> Validate(IReadOnlyList<CalibrationPointPair> validationPairs);
    OperationResult<(double X, double Y)> PixelToRobot(double pixelX, double pixelY);
    OperationResult<(double X, double Y)> RobotToPixel(double robotX, double robotY);

    OperationResult Save(string path);
    OperationResult Load(string path);
}

/// <summary>PLC / Modbus 客户端抽象。</summary>
public interface IPlcClient : IDisposable
{
    bool IsConnected { get; }
    OperationResult Connect();
    OperationResult Disconnect();

    OperationResult<ushort[]> ReadHoldingRegisters(byte unitId, ushort address, ushort count);
    OperationResult WriteSingleRegister(byte unitId, ushort address, ushort value);
    OperationResult<bool[]> ReadCoils(byte unitId, ushort address, ushort count);
}

/// <summary>软件安全监控。注意：它不能替代硬线急停/安全回路。</summary>
public interface ISafetyMonitor
{
    SafetyInputs Inputs { get; }
    SafetyStatus Evaluate();
    OperationResult EnsureMotionAllowed();
    void SetInputs(SafetyInputs inputs);

    /// <summary>
    /// 安全状态从“正常”变为“故障”时触发（急停/安全门/伺服故障/气压/心跳）。
    /// 订阅方应立即停止所有轴；软件联锁不能替代硬线 STO。
    /// </summary>
    event Action<SafetyStatus>? FaultRaised;
}
