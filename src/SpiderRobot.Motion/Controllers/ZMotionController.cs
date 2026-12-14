using SpiderRobot.Core;
using SpiderRobot.Core.Interfaces;
using SpiderRobot.Core.Models;

namespace SpiderRobot.Motion.Controllers;

/// <summary>
/// 正运动 ZMC4 R 型适配器（A 路线：逆解在控制器内）。
///
/// 重要：以下内容必须找正运动 FAE 用“04PC函数”里的 Delta C# 例程核对：
///   - Delta 模型号（如 102-2）
///   - TABLE 结构参数顺序和数值
///   - 关节轴/虚拟轴的轴号映射
///   - CONNFRAME/Connreframe 的参数顺序
///   - MoveSync 的同步模式和同步轴
/// 本类默认只做骨架，Host 离线运行使用 MockMotionController。
/// </summary>
public sealed class ZMotionController : IMotionController
{
    private readonly ZMotionOptions _options;
    private IntPtr _handle = IntPtr.Zero;
    private bool _moving;

    public ZMotionController(ZMotionOptions options)
    {
        _options = options;
    }

    public string Name => "ZMotion ZMC4 R (Delta IK)";
    public bool IsConnected => _handle != IntPtr.Zero;
    public bool IsHomed { get; private set; }
    public bool IsServoEnabled { get; private set; }
    public bool IsInverseKinematicsEnabled { get; private set; }
    public bool IsMoving => _moving;

    public double[] CurrentPosition
    {
        get
        {
            OperationResult<double[]> result = ReadPosition();
            return result.Success ? result.Value! : new double[4];
        }
    }

    public OperationResult Connect()
    {
        if (IsConnected)
        {
            return OperationResult.Ok();
        }

        try
        {
            int ret = ZauxNative.ZAux_OpenEth(_options.IpAddress, out IntPtr handle);
            if (ret != 0)
            {
                return OperationResult.Fail($"连接正运动控制器失败，错误码 {ret}。");
            }
            _handle = handle;
            return OperationResult.Ok();
        }
        catch (DllNotFoundException)
        {
            return OperationResult.Fail("找不到 zauxdll.dll，请放到程序目录或系统 PATH。");
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"连接异常：{ex.Message}");
        }
    }

    public OperationResult Disconnect()
    {
        if (IsServoEnabled)
        {
            return OperationResult.Fail("伺服仍使能，禁止断开；请先走安全断使能流程。");
        }
        if (IsInverseKinematicsEnabled)
        {
            return OperationResult.Fail("逆解仍连接，禁止断开；请先退出逆解。");
        }

        if (IsConnected)
        {
            ZauxNative.ZAux_Close(_handle);
            _handle = IntPtr.Zero;
        }
        IsHomed = false;
        return OperationResult.Ok();
    }

    public OperationResult Home()
    {
        OperationResult ready = RequireConnected();
        if (!ready.Success) return ready;
        if (!IsServoEnabled) return OperationResult.Fail("回零前需要使能伺服。");

        try
        {
            foreach (int axis in _options.JointAxes)
            {
                int ret = ZauxNative.ZAux_Direct_Single_Datum(_handle, axis, _options.HomeMode);
                if (ret != 0)
                {
                    return OperationResult.Fail(
                        $"关节轴 {axis} 回零失败，错误码 {ret}。回零顺序需按机械结构确认。");
                }
            }
            IsHomed = true;
            _moving = false;
            return OperationResult.Ok();
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"回零异常：{ex.Message}");
        }
    }

    public OperationResult Jog(int axis, double delta, double speed)
    {
        OperationResult ready = RequireMotionReady();
        if (!ready.Success) return ready;
        if (axis < 0 || axis > 3) return OperationResult.Fail("轴号必须是 0~3（X/Y/Z/R）。");

        OperationResult<double[]> current = ReadPosition();
        if (!current.Success) return OperationResult.Fail(current.Error ?? "读位置失败");

        double[] target = (double[])current.Value!.Clone();
        target[axis] += delta;
        return MoveCartesian(target);
    }

    public OperationResult MoveTo(RobotPoint point)
    {
        OperationResult ready = RequireMotionReady();
        if (!ready.Success) return ready;

        OperationResult<bool> reachable = IsReachable(point);
        if (!reachable.Success) return OperationResult.Fail(reachable.Error ?? "可达性检查失败");
        if (!reachable.Value)
        {
            return OperationResult.Fail($"点位 {point.Name} 超出工作空间。");
        }

        return MoveCartesian(new[] { point.X, point.Y, point.Z, point.R });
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
        OperationResult ready = RequireMotionReady();
        if (!ready.Success) return ready;

        try
        {
            // 同步模式/同步时间/同步轴必须按正运动 MoveSync 例程配置。
            // 这里假定 syncAxis 是编码器轴、mode=1、syncTime=0。
            int ret = ZauxNative.ZAux_Direct_MoveSync(
                _handle,
                1.0f,
                0,
                (float)encoderPosition,
                _options.VirtualAxes[0],
                4,
                _options.VirtualAxes,
                new[]
                {
                    (float)point.X, (float)point.Y, (float)point.Z, (float)point.R,
                });

            if (ret != 0)
            {
                return OperationResult.Fail($"MoveSync 失败，错误码 {ret}。");
            }
            _moving = true;
            return OperationResult.Ok();
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"MoveSync 异常：{ex.Message}");
        }
    }

    public OperationResult Stop()
    {
        if (!IsConnected)
        {
            return OperationResult.Ok();
        }

        try
        {
            int retVirtual = ZauxNative.ZAux_Direct_CancelAxisList(
                _handle, _options.VirtualAxes.Length, _options.VirtualAxes, 0);
            int retJoint = ZauxNative.ZAux_Direct_CancelAxisList(
                _handle, _options.JointAxes.Length, _options.JointAxes, 0);
            _moving = false;

            return retVirtual == 0 && retJoint == 0
                ? OperationResult.Ok()
                : OperationResult.Fail(
                    $"停止指令返回错误：虚拟轴 {retVirtual}，关节轴 {retJoint}。");
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"停止异常：{ex.Message}");
        }
    }

    public OperationResult SetServoEnabled(bool enabled)
    {
        if (!IsConnected)
        {
            return OperationResult.Fail("未连接控制器。");
        }

        if (!enabled && IsInverseKinematicsEnabled)
        {
            // 防飞车第一道闸：逆解期间拒绝断使能。
            return OperationResult.Fail(
                "安全阻止：Delta 逆解连接期间不能断使能（会飞车）。" +
                "请先 Stop → ExitDeltaInverseKinematics → 再断使能。");
        }
        if (!enabled && _moving)
        {
            return OperationResult.Fail("轴仍在运动，不能断使能。");
        }

        try
        {
            foreach (int axis in _options.JointAxes)
            {
                int ret = ZauxNative.ZAux_Direct_SetAxisEnable(_handle, axis, enabled ? 1 : 0);
                if (ret != 0)
                {
                    return OperationResult.Fail(
                        $"轴 {axis} {(enabled ? "使能" : "断使能")} 失败，错误码 {ret}。");
                }
            }
            IsServoEnabled = enabled;
            return OperationResult.Ok();
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"伺服操作异常：{ex.Message}");
        }
    }

    /// <summary>写 Delta 结构参数。必须在伺服断使能、逆解关闭时调用。</summary>
    public OperationResult ConfigureDeltaTable()
    {
        if (!IsConnected) return OperationResult.Fail("未连接控制器。");
        if (IsServoEnabled || IsInverseKinematicsEnabled)
        {
            return OperationResult.Fail("写 TABLE 前必须断使能并退出逆解。");
        }
        if (_options.DeltaTable.Length == 0)
        {
            return OperationResult.Fail("DeltaTable 未配置；请按 FAE 提供的参数填写。");
        }

        try
        {
            int ret = ZauxNative.ZAux_Direct_SetTable(
                _handle, _options.TableNumber, _options.DeltaTable.Length, _options.DeltaTable);
            return ret == 0
                ? OperationResult.Ok()
                : OperationResult.Fail($"写 Delta TABLE 失败，错误码 {ret}。");
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"写 TABLE 异常：{ex.Message}");
        }
    }

    public OperationResult EnterDeltaInverseKinematics()
    {
        OperationResult ready = RequireMotionReady();
        if (!ready.Success) return ready;
        if (IsInverseKinematicsEnabled) return OperationResult.Ok();
        if (_moving) return OperationResult.Fail("轴在运动，不能切换逆解。");

        try
        {
            int ret = ZauxNative.ZAux_Direct_Connframe(
                _handle,
                _options.JointAxes.Length,
                _options.JointAxes,
                _options.DeltaFrame,
                _options.TableNumber,
                _options.VirtualAxes.Length,
                _options.VirtualAxes);

            if (ret != 0)
            {
                return OperationResult.Fail($"CONNFRAME 失败，错误码 {ret}。");
            }

            IsInverseKinematicsEnabled = true;
            return OperationResult.Ok();
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"CONNFRAME 异常：{ex.Message}");
        }
    }

    public OperationResult ExitDeltaInverseKinematics()
    {
        if (_moving)
        {
            return OperationResult.Fail("轴在运动，先停止再退出逆解。");
        }

        try
        {
            // 说明：正运动不同固件断开机械手连接的方式可能是 CANCEL/RAPIDSTOP 或
            // 重新配置帧。这里先用 CancelAxisList 确保虚拟轴/关节轴停止，
            // 真机必须按 FAE 的 Delta 例程替换为官方断开指令。
            ZauxNative.ZAux_Direct_CancelAxisList(
                _handle, _options.VirtualAxes.Length, _options.VirtualAxes, 0);
            ZauxNative.ZAux_Direct_CancelAxisList(
                _handle, _options.JointAxes.Length, _options.JointAxes, 0);

            IsInverseKinematicsEnabled = false;
            return OperationResult.Ok();
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"退出逆解异常：{ex.Message}");
        }
    }

    public OperationResult<bool> IsReachable(RobotPoint point)
        => OperationResult<bool>.Ok(MotionEnvelope.IsReachable(
            point, _options.MaxRadius, _options.MinZ, _options.MaxZ));

    public OperationResult<double[]> ReadPosition()
    {
        if (!IsConnected) return OperationResult<double[]>.Fail("未连接控制器。");

        try
        {
            var values = new double[4];
            for (int i = 0; i < 4; ++i)
            {
                float value = 0;
                int ret = ZauxNative.ZAux_Direct_GetDpos(
                    _handle, _options.VirtualAxes[i], ref value);
                if (ret != 0)
                {
                    return OperationResult<double[]>.Fail(
                        $"读取虚拟轴 {_options.VirtualAxes[i]} 位置失败，错误码 {ret}。");
                }
                values[i] = value;
            }
            return OperationResult<double[]>.Ok(values);
        }
        catch (Exception ex)
        {
            return OperationResult<double[]>.Fail($"读位置异常：{ex.Message}");
        }
    }

    public OperationResult<double> ReadAxisPosition(int axis)
    {
        if (axis < 0 || axis > 3) return OperationResult<double>.Fail("轴号必须是 0~3。");
        OperationResult<double[]> all = ReadPosition();
        return all.Success
            ? OperationResult<double>.Ok(all.Value![axis])
            : OperationResult<double>.Fail(all.Error ?? "读位置失败");
    }

    private OperationResult MoveCartesian(double[] target)
    {
        try
        {
            var positions = new[]
            {
                (float)target[0], (float)target[1], (float)target[2], (float)target[3],
            };
            int ret = ZauxNative.ZAux_Direct_MoveAbs(
                _handle, _options.VirtualAxes.Length, _options.VirtualAxes, positions);
            if (ret != 0)
            {
                return OperationResult.Fail($"MoveAbs 失败，错误码 {ret}。");
            }
            _moving = true;
            return OperationResult.Ok();
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"MoveAbs 异常：{ex.Message}");
        }
    }

    private OperationResult RequireConnected()
        => IsConnected ? OperationResult.Ok() : OperationResult.Fail("控制器未连接。");

    private OperationResult RequireMotionReady()
    {
        if (!IsConnected) return OperationResult.Fail("控制器未连接。");
        if (!IsHomed) return OperationResult.Fail("未回零。");
        if (!IsServoEnabled) return OperationResult.Fail("伺服未使能。");
        if (!IsInverseKinematicsEnabled) return OperationResult.Fail("Delta 逆解未开启。");
        return OperationResult.Ok();
    }
}
