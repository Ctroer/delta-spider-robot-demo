using SpiderRobot.Core;
using SpiderRobot.Core.Interfaces;
using SpiderRobot.Core.Models;

namespace SpiderRobot.Safety;

/// <summary>
/// 软件安全监控。它只做“是否允许发运动命令”的软件联锁，
/// 不能替代急停、安全门、STO、限位等硬线安全回路。
/// </summary>
public sealed class SafetyMonitor : ISafetyMonitor
{
    private SafetyStatus _lastStatus = new();

    public SafetyInputs Inputs { get; private set; } = new();

    /// <summary>从“正常/警告”变为“故障”时触发一次；恢复后再次故障会重新触发。</summary>
    public event Action<SafetyStatus>? FaultRaised;

    public void SetInputs(SafetyInputs inputs)
    {
        Inputs = inputs;

        SafetyStatus status = Evaluate();
        bool wasFault = _lastStatus.Level == SafetyLevel.Fault;
        _lastStatus = status;

        if (status.Level == SafetyLevel.Fault && !wasFault)
        {
            // 这里只负责通知；停止轴的动作由 MotionService 执行。
            // 硬线急停/STO 仍然是独立的安全回路，软件事件不能替代它。
            FaultRaised?.Invoke(status);
        }
    }

    public SafetyStatus Evaluate()
    {
        var status = new SafetyStatus();

        void Fault(string reason)
        {
            status.Level = SafetyLevel.Fault;
            status.CanMotion = false;
            status.Reasons.Add(reason);
        }

        if (Inputs.EmergencyStopPressed)
        {
            Fault("急停按下");
        }
        if (Inputs.SafetyDoorOpen)
        {
            Fault("安全门打开");
        }
        if (Inputs.ServoFault)
        {
            Fault("伺服故障");
        }
        if (!Inputs.AirPressureOk)
        {
            Fault("气压不足/真空异常");
        }
        if (!Inputs.ControllerHeartbeatOk)
        {
            Fault("控制器心跳丢失");
        }
        if (!Inputs.VisionHeartbeatOk)
        {
            // 视觉丢失不一定要禁止所有运动（还可以放料），但要阻止视觉抓取。
            status.Level = status.Level == SafetyLevel.Fault
                ? SafetyLevel.Fault
                : SafetyLevel.Warning;
            status.Reasons.Add("视觉心跳丢失（禁止视觉抓取）");
        }

        if (status.Level == SafetyLevel.Normal)
        {
            status.CanMotion = true;
        }
        return status;
    }

    public OperationResult EnsureMotionAllowed()
    {
        SafetyStatus status = Evaluate();
        return status.CanMotion
            ? OperationResult.Ok()
            : OperationResult.Fail("安全联锁禁止运动：" + string.Join("；", status.Reasons));
    }

    /// <summary>视觉抓取前额外检查视觉心跳。</summary>
    public OperationResult EnsureVisionAllowed()
    {
        SafetyStatus status = Evaluate();
        if (!Inputs.VisionHeartbeatOk)
        {
            return OperationResult.Fail("视觉心跳丢失，禁止视觉抓取。");
        }
        return status.CanMotion
            ? OperationResult.Ok()
            : OperationResult.Fail("安全联锁禁止运动：" + string.Join("；", status.Reasons));
    }
}
