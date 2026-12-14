namespace SpiderRobot.Core.Models;

/// <summary>
/// 对称模式：决定下相机测到的角度差要不要纠偏、按多大的周期取最短旋转。
/// </summary>
public enum SymmetryMode
{
    /// <summary>不纠偏（勾掉“启用纠偏”时也走这里）。</summary>
    None = 0,

    /// <summary>180° 对称：Δθ 归一化到 [-90°, +90°]。</summary>
    Rotational180 = 1,

    /// <summary>90° 对称：Δθ 归一化到 [-45°, +45°]。</summary>
    Rotational90 = 2,

    /// <summary>任意角度旋转对称（如圆铁片）：不需要纠偏。</summary>
    RotationalAny = 3,
}

/// <summary>R 轴的旋转方向：图像角度差到机器人 R 的符号。</summary>
public enum CorrectionDirection
{
    Positive = 1,
    Negative = -1,
}

/// <summary>纠偏量超过限幅时的处理方式。</summary>
public enum OutOfToleranceAction
{
    /// <summary>报警并停止本轮。</summary>
    Alarm = 0,

    /// <summary>判 NG，跳过该件（当前 Mock 仍会放到放料点并记警告）。</summary>
    Reject = 1,

    /// <summary>按限幅后的角度强制放料。</summary>
    ForcePlace = 2,
}

/// <summary>
/// 白板取料的“静止模式”。新工艺的机械方案还没定，先做成可配置：
/// 不检查 / 连续两帧确认 / PLC 停带确认 / 固定挡料 / 编码器跟随。
/// </summary>
public enum StationaryMode
{
    None = 0,
    RequireTwoFrames = 1,
    PlcBeltStopped = 2,
    FixedStop = 3,
    EncoderTracking = 4,
}

/// <summary>上相机（固定俯拍白板）的找料/抓取引导参数，按 VP 风格可编辑。</summary>
public sealed class UpperCameraSettings
{
    public double MinConfidence { get; set; } = 0.70;
    public double ScoreThreshold { get; set; } = 0.80;
    public double ContrastThreshold { get; set; } = 30;
    public double AngleMinDeg { get; set; } = -180;
    public double AngleMaxDeg { get; set; } = 180;
    public double AngleStepDeg { get; set; } = 2.0;
    public int MaxMatches { get; set; } = 20;
    public double OverlapThreshold { get; set; } = 0.30;
    public string Polarity { get; set; } = "自动";

    /// <summary>是否输出零件角度，供机器人取料前预旋转 R。</summary>
    public bool OutputAngle { get; set; } = true;

    /// <summary>取料前是否按上相机角度预旋转 R。</summary>
    public bool PreRotateAtPick { get; set; } = true;

    /// <summary>抓取点相对模板原点的偏移（mm）。</summary>
    public double PickOffsetX { get; set; }
    public double PickOffsetY { get; set; }

    /// <summary>
    /// 双帧稳定检测：第一帧后等 StabilityDelayMs 再拍一帧，
    /// 同一件位移 ≤ StabilityMaxShiftMm 才允许抓。用于白板停住但被后件推动的场合。
    /// </summary>
    public bool EnableStabilityCheck { get; set; } = true;

    /// <summary>两帧间隔（ms）。</summary>
    public int StabilityDelayMs { get; set; } = 120;

    /// <summary>允许的位移（mm）；超过则视为不稳定，本周期不抓。</summary>
    public double StabilityMaxShiftMm { get; set; } = 0.5;

    /// <summary>两帧之间同一件的匹配搜索半径（mm）。</summary>
    public double StabilityMatchRadiusMm { get; set; } = 20;

    public UpperCameraSettings Clone() => (UpperCameraSettings)MemberwiseClone();
}

/// <summary>下相机（固定朝上）的抓后纠偏参数，按 VP 风格可编辑。</summary>
public sealed class LowerCameraSettings
{
    /// <summary>是否启用下相机纠偏。用户按产品勾选。</summary>
    public bool EnableCorrection { get; set; } = true;

    /// <summary>对称模式；选 None/任意角度时相当于不纠偏。</summary>
    public SymmetryMode Symmetry { get; set; } = SymmetryMode.None;

    /// <summary>模板参考角度（度）。</summary>
    public double ReferenceAngleDeg { get; set; }

    public double MinConfidence { get; set; } = 0.70;
    public double ScoreThreshold { get; set; } = 0.80;
    public double ContrastThreshold { get; set; } = 30;
    public double AngleMinDeg { get; set; } = -180;
    public double AngleMaxDeg { get; set; } = 180;
    public double AngleStepDeg { get; set; } = 1.0;

    /// <summary>下相机模板匹配的缩放范围/步长（固定相机一般 0.95~1.05）。</summary>
    public double ScaleMin { get; set; } = 0.95;
    public double ScaleMax { get; set; } = 1.05;
    public double ScaleStep { get; set; } = 0.05;

    public int MaxMatches { get; set; } = 1;
    public double OverlapThreshold { get; set; } = 0.30;
    public string Polarity { get; set; } = "自动";

    /// <summary>允许的最大纠偏角度；超过按 OutOfTolerance 处理。</summary>
    public double MaxCorrectionDeg { get; set; } = 180;

    public CorrectionDirection Direction { get; set; } = CorrectionDirection.Positive;

    public OutOfToleranceAction OutOfTolerance { get; set; } = OutOfToleranceAction.ForcePlace;

    /// <summary>Mock 用：模拟“抓起来之后零件实际角度”相对上相机角度的误差。</summary>
    public double MockAngleErrorDeg { get; set; } = 12.0;

    public LowerCameraSettings Clone() => (LowerCameraSettings)MemberwiseClone();
}

/// <summary>
/// 新工艺（传送带 → 白色铁板 → 蜘蛛手 → 下相机纠偏 → 放料）的整机参数。
/// 保存到 data/process.json；PLC 名称和点位可在界面里改。
/// </summary>
public sealed class ProcessSettings
{
    public string RecipeName { get; set; } = "默认工艺";

    /// <summary>放料点数量 N（默认 7）。放完 N 个请求 PLC 下料。</summary>
    public int PlacePointCount { get; set; } = 7;

    /// <summary>机器人带料到下相机拍照的固定点位名。</summary>
    public string LowerCameraPoseName { get; set; } = "下相机拍照位";

    /// <summary>旧默认下相机位 (0,0) 是否已迁移到新默认 (250,220)。</summary>
    public bool LowerCameraPoseMigrated { get; set; }

    /// <summary>取料高度点位名（只用它的 Z/SafeZ，X/Y 由视觉给）。</summary>
    public string PickPointName { get; set; } = "取料位1";

    /// <summary>每抓一件前是否等待 PLC“允许取料”安全许可。</summary>
    public bool WaitForPickPermission { get; set; } = true;

    /// <summary>等待 PLC 输入的超时（毫秒）。</summary>
    public int PermissionTimeoutMs { get; set; } = 30000;

    /// <summary>白板零件静止模式，机械方案未定前先可配置。</summary>
    public StationaryMode StationaryMode { get; set; } = StationaryMode.None;

    /// <summary>静止确认的位置容差（mm）。</summary>
    public double StationaryToleranceMm { get; set; } = 0.5;

    /// <summary>静止确认需要的连续帧数。</summary>
    public int StationaryFrameCount { get; set; } = 2;

    public int VacuumDelayMs { get; set; } = 30;
    public int BlowDelayMs { get; set; } = 20;
    public int PhotoSettleMs { get; set; } = 200;
    public int InterCycleDelayMs { get; set; } = 50;

    /// <summary>单轮最多放多少件；0 表示不限制。</summary>
    public int MaxPartsPerRun { get; set; } = 12;

    /// <summary>没有目标时等待多久再重拍（毫秒）。</summary>
    public int NoPartWaitMs { get; set; } = 1000;

    /// <summary>没有目标时是否结束本轮（Mock/单批演示用）；真机通常设为 false 持续等料。</summary>
    public bool StopWhenNoParts { get; set; } = true;

    // PLC / IO 名称（先按默认，正式点位表确认后改）。
    public string PickPermissionInput { get; set; } = "允许取料";
    public string UnloadDoneInput { get; set; } = "下料完成";
    public string UnloadRequestOutput { get; set; } = "请求下料";
    public string PlaceCompleteOutput { get; set; } = "放料完成";
    public string VacuumCheckInput { get; set; } = "真空检测";
    public string VacuumOutput { get; set; } = "真空阀";
    public string BlowOutput { get; set; } = "吹气阀";

    public UpperCameraSettings UpperCamera { get; set; } = new();
    public LowerCameraSettings LowerCamera { get; set; } = new();

    public ProcessSettings Clone() => new()
    {
        RecipeName = RecipeName,
        PlacePointCount = PlacePointCount,
        LowerCameraPoseName = LowerCameraPoseName,
        LowerCameraPoseMigrated = LowerCameraPoseMigrated,
        PickPointName = PickPointName,
        WaitForPickPermission = WaitForPickPermission,
        PermissionTimeoutMs = PermissionTimeoutMs,
        StationaryMode = StationaryMode,
        StationaryToleranceMm = StationaryToleranceMm,
        StationaryFrameCount = StationaryFrameCount,
        VacuumDelayMs = VacuumDelayMs,
        BlowDelayMs = BlowDelayMs,
        PhotoSettleMs = PhotoSettleMs,
        InterCycleDelayMs = InterCycleDelayMs,
        MaxPartsPerRun = MaxPartsPerRun,
        NoPartWaitMs = NoPartWaitMs,
        StopWhenNoParts = StopWhenNoParts,
        PickPermissionInput = PickPermissionInput,
        UnloadDoneInput = UnloadDoneInput,
        UnloadRequestOutput = UnloadRequestOutput,
        PlaceCompleteOutput = PlaceCompleteOutput,
        VacuumCheckInput = VacuumCheckInput,
        VacuumOutput = VacuumOutput,
        BlowOutput = BlowOutput,
        UpperCamera = UpperCamera.Clone(),
        LowerCamera = LowerCamera.Clone(),
    };
}

/// <summary>下相机一次纠偏检测的结果。</summary>
public sealed class InspectionResult
{
    public double MeasuredAngleDeg { get; set; }
    public double RawDeltaDeg { get; set; }
    public double CorrectionDeg { get; set; }
    public double Confidence { get; set; }
    public double OffsetX { get; set; }
    public double OffsetY { get; set; }

    /// <summary>true = 按配置跳过纠偏（未勾选/任意角度）。</summary>
    public bool CorrectionSkipped { get; set; }

    /// <summary>true = 纠偏量超过限幅。</summary>
    public bool OutOfTolerance { get; set; }
}

/// <summary>工作界面俯视图用：白板上一个零件的机器人坐标 + 角度。</summary>
public readonly record struct PlatePart(
    double X,
    double Y,
    double AngleDeg,
    string PartType,
    double Confidence);

/// <summary>工作界面显示的流程快照。由 PickPlaceRunner 更新，UI 定时读取。</summary>
public sealed class PickPlaceSnapshot
{
    public int UpperTargetCount { get; set; }
    public string CurrentTargetUid { get; set; } = "";
    public double CurrentTargetX { get; set; }
    public double CurrentTargetY { get; set; }
    public double CurrentTargetAngle { get; set; }
    public double MeasuredAngle { get; set; }
    public double Correction { get; set; }
    public int PlaceIndex { get; set; }
    public int PlaceCount { get; set; }
    public int PlacedCount { get; set; }
    public string Phase { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;

    public PickPlaceSnapshot Clone() => (PickPlaceSnapshot)MemberwiseClone();
}
