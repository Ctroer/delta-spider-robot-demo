using SpiderRobot.Core;
using SpiderRobot.Core.Interfaces;
using SpiderRobot.Core.Models;

namespace SpiderRobot.Motion.Safety;

public sealed class MotionSafetyException : Exception
{
    public MotionSafetyException(string message) : base(message) { }
}

/// <summary>
/// Delta A 路线（控制器内置逆解）的安全守卫。
///
/// 正运动官方注意事项：
///   1. 逆解连接期间断使能后推动轴，mpos 变但虚拟轴 dpos 不变，
///      重新使能时可能飞车。
///   2. 进入正/逆解后中途修改 TABLE（臂长、脉冲数）会飞车。
///   3. 连接过程中修改虚拟轴坐标/DATUM 会导致关节轴快速运动。
///
/// 所以所有“断使能 / 改结构参数 / 切换模式”都必须走这里的顺序：
///   停止 → 退出逆解 → 断使能 → 再操作。
/// </summary>
public sealed class DeltaSafetyGuard
{
    private readonly IMotionController _controller;

    public DeltaSafetyGuard(IMotionController controller)
    {
        _controller = controller;
    }

    public OperationResult EnsureReadyForMotion()
    {
        if (!_controller.IsConnected) return OperationResult.Fail("控制器未连接。");
        if (!_controller.IsHomed) return OperationResult.Fail("未回零。");
        if (!_controller.IsServoEnabled) return OperationResult.Fail("伺服未使能。");
        if (!_controller.IsInverseKinematicsEnabled) return OperationResult.Fail("Delta 逆解未开启。");
        return OperationResult.Ok();
    }

    /// <summary>安全上使能：只负责使能伺服；逆解要在回零之后再建立。</summary>
    public OperationResult EnableServoSafely()
    {
        return _controller.SetServoEnabled(true);
    }

    /// <summary>回零完成后建立 Delta 逆解（CONNFRAME）。</summary>
    public OperationResult EnterDeltaInverseKinematicsSafely()
    {
        if (!_controller.IsConnected) return OperationResult.Fail("控制器未连接。");
        if (!_controller.IsHomed) return OperationResult.Fail("未回零，不能建立逆解。");
        if (!_controller.IsServoEnabled) return OperationResult.Fail("伺服未使能。");
        return _controller.EnterDeltaInverseKinematics();
    }

    /// <summary>安全断使能：停止 → 退出逆解 → 断使能。</summary>
    public OperationResult DisableServoSafely()
    {
        OperationResult stop = _controller.Stop();
        if (!stop.Success) return stop;

        if (_controller.IsInverseKinematicsEnabled)
        {
            OperationResult exit = _controller.ExitDeltaInverseKinematics();
            if (!exit.Success) return exit;
        }

        return _controller.SetServoEnabled(false);
    }

    /// <summary>
    /// 修改 Delta 结构参数/TABLE。必须在伺服断使能、逆解关闭时进行。
    /// 这里用委托把真正的写 TABLE 动作包起来，调用方无法绕过检查。
    /// </summary>
    public OperationResult ChangeDeltaParametersSafely(Action changeAction)
    {
        if (_controller.IsConnected && _controller.IsServoEnabled)
        {
            return OperationResult.Fail(
                "修改 Delta 结构参数前必须先 Stop → ExitDeltaInverseKinematics → 断使能。");
        }
        if (_controller.IsInverseKinematicsEnabled)
        {
            return OperationResult.Fail("逆解仍开启，禁止修改 Delta 结构参数。");
        }

        changeAction();
        return OperationResult.Ok();
    }

    /// <summary>移动前统一检查，避免绕过状态/工作空间。</summary>
    public OperationResult MoveTo(RobotPoint point)
    {
        OperationResult ready = EnsureReadyForMotion();
        if (!ready.Success) return ready;

        OperationResult<bool> reachable = _controller.IsReachable(point);
        if (!reachable.Success) return OperationResult.Fail(reachable.Error ?? "可达性检查失败");
        if (!reachable.Value)
        {
            return OperationResult.Fail($"点位 {point.Name} 超出工作空间。");
        }

        return _controller.MoveTo(point);
    }

    public OperationResult MoveSafeZ(RobotPoint point)
    {
        OperationResult ready = EnsureReadyForMotion();
        if (!ready.Success) return ready;
        return _controller.MoveSafeZ(point);
    }
}
