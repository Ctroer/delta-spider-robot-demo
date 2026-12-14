using SpiderRobot.Core;
using SpiderRobot.Core.Interfaces;
using SpiderRobot.Core.Models;

namespace SpiderRobot.Motion.Controllers;

/// <summary>
/// 离线测试用控制器。它模拟 Delta 的 4 个笛卡尔轴（X/Y/Z/R），
/// 并故意在“逆解状态断使能”时拒绝操作并记录 RunawaySimulated，
/// 让你的自测能验证防飞车守卫真的生效。
/// </summary>
public sealed class MockMotionController : IMotionController
{
    private readonly double[] _position = new double[4];
    private bool _moving;

    public string Name => "MockDeltaController";
    public bool IsConnected { get; private set; }
    public bool IsHomed { get; private set; }
    public bool IsServoEnabled { get; private set; }
    public bool IsInverseKinematicsEnabled { get; private set; }
    public bool IsMoving => _moving;
    public double[] CurrentPosition => (double[])_position.Clone();

    public double MaxRadius { get; set; } = 350;
    public double MinZ { get; set; } = -150;
    public double MaxZ { get; set; } = 100;

    /// <summary>是否模拟“违规断使能 → 飞车”。默认开启，用于训练/测试。</summary>
    public bool SimulateRunawayOnUnsafeDisable { get; set; } = true;
    public bool RunawaySimulated { get; private set; }
    public List<string> CommandLog { get; } = new();
    public int MoveCount { get; private set; }

    public OperationResult Connect()
    {
        if (IsConnected)
        {
            return OperationResult.Ok();
        }
        IsConnected = true;
        CommandLog.Add("Connect");
        return OperationResult.Ok();
    }

    public OperationResult Disconnect()
    {
        if (IsServoEnabled)
        {
            return OperationResult.Fail("伺服仍使能，不能断开；请先走安全停使能流程。");
        }
        IsConnected = false;
        IsHomed = false;
        IsInverseKinematicsEnabled = false;
        CommandLog.Add("Disconnect");
        return OperationResult.Ok();
    }

    public OperationResult Home()
    {
        OperationResult ready = RequireConnected();
        if (!ready.Success) return ready;
        if (IsServoEnabled == false)
        {
            return OperationResult.Fail("回零前需要使能伺服。");
        }

        Array.Clear(_position);
        IsHomed = true;
        _moving = false;
        CommandLog.Add("Home");
        return OperationResult.Ok();
    }

    public OperationResult Jog(int axis, double delta, double speed)
    {
        OperationResult ready = RequireConnected();
        if (!ready.Success) return ready;
        if (!IsHomed) return OperationResult.Fail("未回零，禁止点动。");
        if (!IsServoEnabled) return OperationResult.Fail("伺服未使能。");
        if (!IsInverseKinematicsEnabled) return OperationResult.Fail("Delta 逆解未开启。");
        if (axis < 0 || axis > 3) return OperationResult.Fail("轴号必须是 0~3（X/Y/Z/R）。");

        double[] next = (double[])_position.Clone();
        next[axis] += delta;
        OperationResult reachable = CheckEnvelope(next);
        if (!reachable.Success) return reachable;

        Array.Copy(next, _position, 4);
        CommandLog.Add($"Jog axis={axis} delta={delta:F3} speed={speed:F1}");
        return OperationResult.Ok();
    }

    public OperationResult MoveTo(RobotPoint point)
    {
        OperationResult ready = RequireConnected();
        if (!ready.Success) return ready;
        if (!IsHomed) return OperationResult.Fail("未回零，禁止运动。");
        if (!IsServoEnabled) return OperationResult.Fail("伺服未使能。");
        if (!IsInverseKinematicsEnabled) return OperationResult.Fail("Delta 逆解未开启。");

        OperationResult<bool> reachable = IsReachable(point);
        if (!reachable.Success || reachable.Value == false)
        {
            return OperationResult.Fail($"点位 {point.Name} 超出工作空间。");
        }

        _position[0] = point.X;
        _position[1] = point.Y;
        _position[2] = point.Z;
        _position[3] = point.R;
        _moving = false;
        ++MoveCount;
        CommandLog.Add($"MoveTo {point.Name} ({point.X:F2},{point.Y:F2},{point.Z:F2},R{point.R:F2})");
        return OperationResult.Ok();
    }

    public OperationResult MoveSafeZ(RobotPoint point)
    {
        RobotPoint safe = point.Clone();
        safe.Name = point.Name + "_SafeZ";
        safe.Z = point.SafeZ;
        return MoveTo(safe);
    }

    public OperationResult MoveSync(double encoderPosition, RobotPoint point)
    {
        CommandLog.Add($"MoveSync encoder={encoderPosition:F2}");
        return MoveTo(point);
    }

    public OperationResult Stop()
    {
        _moving = false;
        CommandLog.Add("Stop");
        return OperationResult.Ok();
    }

    public OperationResult SetServoEnabled(bool enabled)
    {
        if (!IsConnected)
        {
            return OperationResult.Fail("未连接控制器。");
        }

        if (enabled)
        {
            IsServoEnabled = true;
            CommandLog.Add("ServoOn");
            return OperationResult.Ok();
        }

        // 关键防飞车规则：逆解连接期间断使能，mpos 与虚拟轴 dpos 会不一致。
        if (IsInverseKinematicsEnabled && SimulateRunawayOnUnsafeDisable)
        {
            RunawaySimulated = true;
            CommandLog.Add("UNSAFE_SERVO_OFF_BLOCKED");
            return OperationResult.Fail(
                "安全阻止：Delta 逆解连接期间不能断使能（会飞车）。" +
                "请先 Stop → ExitDeltaInverseKinematics → 再断使能。");
        }
        if (_moving)
        {
            return OperationResult.Fail("轴仍在运动，不能断使能。");
        }

        IsServoEnabled = false;
        CommandLog.Add("ServoOff");
        return OperationResult.Ok();
    }

    public OperationResult EnterDeltaInverseKinematics()
    {
        if (!IsConnected) return OperationResult.Fail("未连接控制器。");
        if (!IsHomed) return OperationResult.Fail("未回零，不能建立逆解。");
        if (!IsServoEnabled) return OperationResult.Fail("伺服未使能。");
        if (_moving) return OperationResult.Fail("轴在运动，不能切换逆解。");

        IsInverseKinematicsEnabled = true;
        CommandLog.Add("EnterDeltaIK");
        return OperationResult.Ok();
    }

    public OperationResult ExitDeltaInverseKinematics()
    {
        if (_moving)
        {
            return OperationResult.Fail("轴在运动，先停止再退出逆解。");
        }
        IsInverseKinematicsEnabled = false;
        CommandLog.Add("ExitDeltaIK");
        return OperationResult.Ok();
    }

    public OperationResult<bool> IsReachable(RobotPoint point)
    {
        bool reachable = MotionEnvelope.IsReachable(point, MaxRadius, MinZ, MaxZ);
        return OperationResult<bool>.Ok(reachable);
    }

    public OperationResult<double[]> ReadPosition()
        => OperationResult<double[]>.Ok((double[])_position.Clone());

    public OperationResult<double> ReadAxisPosition(int axis)
    {
        if (axis < 0 || axis > 3)
        {
            return OperationResult<double>.Fail("轴号必须是 0~3。");
        }
        return OperationResult<double>.Ok(_position[axis]);
    }

    private OperationResult RequireConnected()
        => IsConnected ? OperationResult.Ok() : OperationResult.Fail("控制器未连接。");

    private OperationResult CheckEnvelope(double[] position)
    {
        var point = new RobotPoint
        {
            X = position[0],
            Y = position[1],
            Z = position[2],
            R = position[3],
        };
        return MotionEnvelope.IsReachable(point, MaxRadius, MinZ, MaxZ)
            ? OperationResult.Ok()
            : OperationResult.Fail("目标超出工作空间。");
    }
}
