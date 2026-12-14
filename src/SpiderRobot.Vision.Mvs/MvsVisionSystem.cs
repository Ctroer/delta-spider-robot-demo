using System.Runtime.InteropServices;
using MvCamCtrl.NET;
using SpiderRobot.Core;
using SpiderRobot.Core.Interfaces;
using SpiderRobot.Core.Models;

namespace SpiderRobot.Vision.Mvs;

/// <summary>
/// 海康 MVS 相机适配器（基于你旧工程 热转印\Zmc_laser 的 MvCameraControl.Net.dll）。
///
/// 能力：
///   - 枚举 GigE/USB3 相机；
///   - 打开指定序号的相机；
///   - 软触发/连续采集；
///   - 设置曝光、增益；
///   - 取一帧并转灰度；
///   - 简单斑点检测（背光/高对比度工件）。
///
/// 运行前提：
///   - 安装海康 MVS SDK（原生 MvCameraControl.dll，Win64_x64）；
///   - 程序以 x64 运行（AnyCPU 在 64 位 Windows 默认就是 x64）。
///
/// 复杂工件请把 BlobDetector 换成 OpenCvSharp 模板匹配/YOLO；
/// 相机采集/标定接口不需要改。
/// </summary>
public sealed class MvsVisionSystem : IVisionSystem, IDisposable
{
    private readonly MvsCameraOptions _options;
    private readonly object _grabGate = new();
    private volatile Func<byte[], int, int, IReadOnlyList<DetectedPart>>? _customDetector;
    private MyCamera? _camera;
    private bool _connected;
    private MvsDeviceInfo? _device;

    public MvsVisionSystem(MvsCameraOptions? options = null)
    {
        _options = options ?? new MvsCameraOptions();
    }

    public string Name => _device == null ? "MVS Camera" : "MVS " + _device.Name;
    public bool IsConnected => _connected;

    /// <summary>枚举当前可用的海康相机。</summary>
    public static OperationResult<List<MvsDeviceInfo>> EnumerateDevices()
    {
        try
        {
            var list = new MyCamera.MV_CC_DEVICE_INFO_LIST();
            int ret = MyCamera.MV_CC_EnumDevices_NET(
                MyCamera.MV_GIGE_DEVICE | MyCamera.MV_USB_DEVICE, ref list);
            if (ret != MyCamera.MV_OK)
            {
                return OperationResult<List<MvsDeviceInfo>>.Fail(
                    $"枚举相机失败，MVS 错误码 0x{ret:X8}。");
            }

            var devices = new List<MvsDeviceInfo>();
            for (int i = 0; i < list.nDeviceNum; ++i)
            {
                MyCamera.MV_CC_DEVICE_INFO device =
                    Marshal.PtrToStructure<MyCamera.MV_CC_DEVICE_INFO>(
                        list.pDeviceInfo[i]);
                devices.Add(Describe(device, i));
            }
            return OperationResult<List<MvsDeviceInfo>>.Ok(devices);
        }
        catch (DllNotFoundException)
        {
            return OperationResult<List<MvsDeviceInfo>>.Fail(
                "找不到 MVS 原生运行库 MvCameraControl.dll。请安装海康 MVS SDK，" +
                "并确认程序以 x64 运行。");
        }
        catch (BadImageFormatException)
        {
            return OperationResult<List<MvsDeviceInfo>>.Fail(
                "MVS 运行库位数不匹配：64 位程序需要 Win64_x64 的 MvCameraControl.dll。");
        }
        catch (Exception ex)
        {
            return OperationResult<List<MvsDeviceInfo>>.Fail(
                $"枚举相机异常：{ex.Message}");
        }
    }

    public OperationResult Connect()
    {
        if (_connected)
        {
            return OperationResult.Ok();
        }

        // 上次连接失败或没走 Disconnect：先清掉旧句柄。
        // 相机是独占资源，旧句柄没释放时再次 OpenDevice 会直接失败。
        if (_camera != null)
        {
            Cleanup();
        }

        try
        {
            var list = new MyCamera.MV_CC_DEVICE_INFO_LIST();
            int ret = MyCamera.MV_CC_EnumDevices_NET(
                MyCamera.MV_GIGE_DEVICE | MyCamera.MV_USB_DEVICE, ref list);
            if (ret != MyCamera.MV_OK)
            {
                return OperationResult.Fail($"枚举相机失败，MVS 错误码 0x{ret:X8}。");
            }
            if (list.nDeviceNum == 0)
            {
                return OperationResult.Fail(
                    "未找到海康相机。检查网线/电源/相机 IP 与 MVS 客户端是否能看见相机。");
            }

            int index = SelectDeviceIndex(list);
            MyCamera.MV_CC_DEVICE_INFO device =
                Marshal.PtrToStructure<MyCamera.MV_CC_DEVICE_INFO>(
                    list.pDeviceInfo[index]);
            _device = Describe(device, index);

            _camera = new MyCamera();
            ret = _camera.MV_CC_CreateDevice_NET(ref device);
            if (ret != MyCamera.MV_OK)
            {
                Cleanup();
                return OperationResult.Fail($"创建相机句柄失败，错误码 0x{ret:X8}。");
            }

            ret = _camera.MV_CC_OpenDevice_NET();
            if (ret != MyCamera.MV_OK)
            {
                Cleanup();
                return OperationResult.Fail(
                    $"打开相机失败，错误码 0x{ret:X8}。" +
                    "相机可能已被 MVS 客户端、相机设置页或标定向导占用，" +
                    "请先断开其他连接。");
            }

            if (device.nTLayerType == MyCamera.MV_GIGE_DEVICE)
            {
                int packetSize = _camera.MV_CC_GetOptimalPacketSize_NET();
                if (packetSize > 0)
                {
                    _camera.MV_CC_SetIntValue_NET("GevSCPSPacketSize", (uint)packetSize);
                }
            }

            ConfigureTrigger();

            if (_options.RequestMono8)
            {
                // 彩色相机可能不支持 Mono8；失败也不致命，取图时会按 Bayer8 转灰度。
                _camera.MV_CC_SetEnumValue_NET(
                    "PixelFormat",
                    (uint)MyCamera.MvGvspPixelType.PixelType_Gvsp_Mono8);
            }

            // 先关自动曝光/自动增益，否则手动 ExposureTime/Gain 可能被相机忽略。
            _camera.MV_CC_SetEnumValue_NET("ExposureAuto", 0);
            _camera.MV_CC_SetEnumValue_NET("GainAuto", 0);

            if (_options.ExposureTimeUs > 0)
            {
                _camera.MV_CC_SetFloatValue_NET("ExposureTime", _options.ExposureTimeUs);
            }
            if (_options.Gain > 0)
            {
                _camera.MV_CC_SetFloatValue_NET("Gain", _options.Gain);
            }

            ret = _camera.MV_CC_StartGrabbing_NET();
            if (ret != MyCamera.MV_OK)
            {
                Cleanup();
                return OperationResult.Fail($"启动采集失败，错误码 0x{ret:X8}。");
            }

            _connected = true;
            return OperationResult.Ok();
        }
        catch (DllNotFoundException)
        {
            Cleanup();
            return OperationResult.Fail(
                "找不到 MVS 原生运行库 MvCameraControl.dll。请安装海康 MVS SDK，" +
                "并确认程序以 x64 运行。");
        }
        catch (BadImageFormatException)
        {
            Cleanup();
            return OperationResult.Fail(
                "MVS 运行库位数不匹配：64 位程序需要 Win64_x64 的 MvCameraControl.dll。");
        }
        catch (Exception ex)
        {
            Cleanup();
            return OperationResult.Fail($"打开相机异常：{ex.Message}");
        }
    }

    /// <summary>运行中修改曝光（微秒）。失败时返回 MVS 错误码，提示用户断开重连。</summary>
    public OperationResult SetExposureTimeUs(float exposureUs)
    {
        lock (_grabGate)
        {
            if (!_connected || _camera == null)
            {
                return OperationResult.Fail("MVS 相机未连接。");
            }

            _camera.MV_CC_SetEnumValue_NET("ExposureAuto", 0);
            int ret = _camera.MV_CC_SetFloatValue_NET("ExposureTime", exposureUs);
            if (ret != MyCamera.MV_OK)
            {
                return OperationResult.Fail($"设置曝光失败，MVS 错误码 0x{ret:X8}。");
            }

            _options.ExposureTimeUs = exposureUs;
            return OperationResult.Ok();
        }
    }

    /// <summary>运行中修改增益（dB）。</summary>
    public OperationResult SetGain(float gain)
    {
        lock (_grabGate)
        {
            if (!_connected || _camera == null)
            {
                return OperationResult.Fail("MVS 相机未连接。");
            }

            _camera.MV_CC_SetEnumValue_NET("GainAuto", 0);
            int ret = _camera.MV_CC_SetFloatValue_NET("Gain", gain);
            if (ret != MyCamera.MV_OK)
            {
                return OperationResult.Fail($"设置增益失败，MVS 错误码 0x{ret:X8}。");
            }

            _options.Gain = gain;
            return OperationResult.Ok();
        }
    }

    /// <summary>
    /// 调整 Blob 检测参数（不影响取图）。invert=true 表示检测暗物体/亮背景。
    /// 可在连接前后调用。
    /// </summary>
    public void SetBlobOptions(
        byte threshold, bool invert, int minBlobArea, int maxBlobArea)
    {
        lock (_grabGate)
        {
            _options.Threshold = threshold;
            _options.Invert = invert;
            _options.MinBlobArea = Math.Max(1, minBlobArea);
            _options.MaxBlobArea = Math.Max(_options.MinBlobArea, maxBlobArea);
        }
    }

    /// <summary>
    /// 注入自定义检测器（例如模板匹配）。传 null 恢复内置 Blob。
    /// 只在 TriggerAndDetect 时调用；实时预览 TriggerAndGrab 不跑检测。
    /// 检测器在取图线程上执行，不要在里面访问 WinForms 控件。
    /// </summary>
    public void SetCustomDetector(
        Func<byte[], int, int, IReadOnlyList<DetectedPart>>? detector)
    {
        _customDetector = detector;
    }

    public OperationResult Disconnect()
    {
        Cleanup();
        return OperationResult.Ok();
    }

    public OperationResult<VisionFrame> TriggerAndDetect(long frameId, TimeSpan timeout)
        => Capture(frameId, timeout, detectParts: true, CancellationToken.None);

    public Task<OperationResult<VisionFrame>> TriggerAndDetectAsync(
        long frameId, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        return Task.Run(
            () => Capture(frameId, timeout, detectParts: true, cancellationToken),
            cancellationToken);
    }

    /// <summary>
    /// 只取一帧灰度图，不做斑点检测（实时预览用）。
    /// 12MP 全图 Blob 检测太慢，预览不能每帧都跑。
    /// </summary>
    public OperationResult<VisionFrame> TriggerAndGrab(long frameId, TimeSpan timeout)
        => Capture(frameId, timeout, detectParts: false, CancellationToken.None);

    public Task<OperationResult<VisionFrame>> TriggerAndGrabAsync(
        long frameId, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        return Task.Run(
            () => Capture(frameId, timeout, detectParts: false, cancellationToken),
            cancellationToken);
    }

    private OperationResult<VisionFrame> Capture(
        long frameId, TimeSpan timeout, bool detectParts,
        CancellationToken cancellationToken)
    {
        // 预览和流程可能同时触发；同一台相机的 Trigger/GetImageBuffer 必须串行。
        lock (_grabGate)
        {
            return CaptureCore(frameId, timeout, detectParts, cancellationToken);
        }
    }

    private OperationResult<VisionFrame> CaptureCore(
        long frameId, TimeSpan timeout, bool detectParts,
        CancellationToken cancellationToken)
    {
        if (!_connected || _camera == null)
        {
            return OperationResult<VisionFrame>.Fail("MVS 相机未连接。");
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            if (_options.SoftwareTrigger)
            {
                int triggerRet = _camera.MV_CC_SetCommandValue_NET("TriggerSoftware");
                if (triggerRet != MyCamera.MV_OK)
                {
                    return OperationResult<VisionFrame>.Fail(
                        $"软触发失败，错误码 0x{triggerRet:X8}。");
                }
            }

            int timeoutMs = Math.Clamp((int)timeout.TotalMilliseconds, 1, 60000);
            var frame = new MyCamera.MV_FRAME_OUT();
            int ret = _camera.MV_CC_GetImageBuffer_NET(ref frame, timeoutMs);
            if (ret != MyCamera.MV_OK)
            {
                return OperationResult<VisionFrame>.Fail(
                    $"取图失败/超时，错误码 0x{ret:X8}。");
            }

            try
            {
                MyCamera.MV_FRAME_OUT_INFO_EX info = frame.stFrameInfo;
                int width = info.nWidth;
                int height = info.nHeight;
                int length = (int)info.nFrameLen;
                if (width <= 0 || height <= 0 || length <= 0)
                {
                    return OperationResult<VisionFrame>.Fail("相机返回的帧尺寸无效。");
                }

                var raw = new byte[length];
                Marshal.Copy(frame.pBufAddr, raw, 0, length);

                if (!TryConvertToGray(raw, width, height, info.enPixelType,
                        out byte[] gray, out string? convertError))
                {
                    return OperationResult<VisionFrame>.Fail(convertError ?? "像素格式不支持。");
                }

                List<DetectedPart> parts;
                if (!detectParts)
                {
                    parts = new List<DetectedPart>();
                }
                else
                {
                    Func<byte[], int, int, IReadOnlyList<DetectedPart>>? detector =
                        _customDetector;
                    parts = detector != null
                        ? detector(gray, width, height).ToList()
                        : BlobDetector.Detect(gray, width, height, _options);
                }
                var visionFrame = new VisionFrame
                {
                    FrameId = frameId,
                    Timestamp = DateTimeOffset.UtcNow,
                    Parts = parts,
                    GrayImage = gray,
                    ImageWidth = width,
                    ImageHeight = height,
                };
                return OperationResult<VisionFrame>.Ok(visionFrame);
            }
            finally
            {
                _camera.MV_CC_FreeImageBuffer_NET(ref frame);
            }
        }
        catch (DllNotFoundException)
        {
            return OperationResult<VisionFrame>.Fail(
                "MVS 原生运行库缺失（MvCameraControl.dll）。");
        }
        catch (Exception ex)
        {
            return OperationResult<VisionFrame>.Fail($"取图异常：{ex.Message}");
        }
    }

    private void ConfigureTrigger()
    {
        if (_camera == null)
        {
            return;
        }

        if (_options.SoftwareTrigger)
        {
            _camera.MV_CC_SetEnumValue_NET(
                "TriggerMode",
                (uint)MyCamera.MV_CAM_TRIGGER_MODE.MV_TRIGGER_MODE_ON);
            _camera.MV_CC_SetEnumValue_NET(
                "TriggerSource",
                (uint)MyCamera.MV_CAM_TRIGGER_SOURCE.MV_TRIGGER_SOURCE_SOFTWARE);
        }
        else
        {
            _camera.MV_CC_SetEnumValue_NET(
                "TriggerMode",
                (uint)MyCamera.MV_CAM_TRIGGER_MODE.MV_TRIGGER_MODE_OFF);
        }
    }

    private int SelectDeviceIndex(MyCamera.MV_CC_DEVICE_INFO_LIST list)
    {
        if (string.IsNullOrWhiteSpace(_options.SerialNumber))
        {
            return Math.Clamp(_options.DeviceIndex, 0, (int)list.nDeviceNum - 1);
        }

        for (int i = 0; i < list.nDeviceNum; ++i)
        {
            MyCamera.MV_CC_DEVICE_INFO device =
                Marshal.PtrToStructure<MyCamera.MV_CC_DEVICE_INFO>(
                    list.pDeviceInfo[i]);
            MvsDeviceInfo described = Describe(device, i);
            if (string.Equals(described.Serial, _options.SerialNumber,
                    StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return Math.Clamp(_options.DeviceIndex, 0, (int)list.nDeviceNum - 1);
    }

    private static MvsDeviceInfo Describe(
        MyCamera.MV_CC_DEVICE_INFO device, int index)
    {
        if (device.nTLayerType == MyCamera.MV_GIGE_DEVICE)
        {
            MyCamera.MV_GIGE_DEVICE_INFO gige =
                (MyCamera.MV_GIGE_DEVICE_INFO)MyCamera.ByteToStruct(
                    device.SpecialInfo.stGigEInfo,
                    typeof(MyCamera.MV_GIGE_DEVICE_INFO));
            return new MvsDeviceInfo
            {
                Index = index,
                LayerType = device.nTLayerType,
                Kind = "GigE",
                Name = string.IsNullOrWhiteSpace(gige.chUserDefinedName)
                    ? $"{gige.chManufacturerName} {gige.chModelName}"
                    : gige.chUserDefinedName,
                Model = gige.chModelName ?? "",
                Serial = gige.chSerialNumber ?? "",
            };
        }

        if (device.nTLayerType == MyCamera.MV_USB_DEVICE)
        {
            MyCamera.MV_USB3_DEVICE_INFO usb =
                (MyCamera.MV_USB3_DEVICE_INFO)MyCamera.ByteToStruct(
                    device.SpecialInfo.stUsb3VInfo,
                    typeof(MyCamera.MV_USB3_DEVICE_INFO));
            return new MvsDeviceInfo
            {
                Index = index,
                LayerType = device.nTLayerType,
                Kind = "USB3",
                Name = string.IsNullOrWhiteSpace(usb.chUserDefinedName)
                    ? $"{usb.chVendorName} {usb.chModelName}"
                    : usb.chUserDefinedName,
                Model = usb.chModelName ?? "",
                Serial = usb.chSerialNumber ?? "",
            };
        }

        return new MvsDeviceInfo
        {
            Index = index,
            LayerType = device.nTLayerType,
            Kind = "Other",
            Name = "Unknown camera",
        };
    }

    private static bool TryConvertToGray(
        byte[] raw, int width, int height,
        MyCamera.MvGvspPixelType pixelType,
        out byte[] gray, out string? error)
    {
        gray = Array.Empty<byte>();
        error = null;
        int pixelCount = width * height;

        if (pixelType == MyCamera.MvGvspPixelType.PixelType_Gvsp_Mono8)
        {
            if (raw.Length < pixelCount)
            {
                error = "Mono8 帧长度不足。";
                return false;
            }
            gray = new byte[pixelCount];
            Array.Copy(raw, gray, pixelCount);
            return true;
        }

        if (IsBayer8(pixelType))
        {
            if (raw.Length < pixelCount)
            {
                error = "Bayer8 帧长度不足。";
                return false;
            }
            gray = Bayer8ToGray(raw, width, height);
            return true;
        }

        error = $"当前像素格式 0x{(int)pixelType:X8} 不支持；请在 MVS 里把 PixelFormat 设为 Mono8。";
        return false;
    }

    private static bool IsBayer8(MyCamera.MvGvspPixelType type)
    {
        return type is MyCamera.MvGvspPixelType.PixelType_Gvsp_BayerGR8
            or MyCamera.MvGvspPixelType.PixelType_Gvsp_BayerRG8
            or MyCamera.MvGvspPixelType.PixelType_Gvsp_BayerGB8
            or MyCamera.MvGvspPixelType.PixelType_Gvsp_BayerBG8;
    }

    /// <summary>Bayer8 → 灰度：2×2 块平均，忽略具体 Bayer 排布（用于斑点检测足够）。</summary>
    private static byte[] Bayer8ToGray(byte[] raw, int width, int height)
    {
        var gray = new byte[width * height];
        for (int y = 0; y < height; y += 2)
        {
            for (int x = 0; x < width; x += 2)
            {
                int i = y * width + x;
                int p00 = raw[i];
                int p01 = x + 1 < width ? raw[i + 1] : p00;
                int p10 = y + 1 < height ? raw[i + width] : p00;
                int p11 = x + 1 < width && y + 1 < height
                    ? raw[i + width + 1] : p00;
                byte value = (byte)((p00 + p01 + p10 + p11) / 4);

                gray[i] = value;
                if (x + 1 < width) gray[i + 1] = value;
                if (y + 1 < height) gray[i + width] = value;
                if (x + 1 < width && y + 1 < height) gray[i + width + 1] = value;
            }
        }
        return gray;
    }

    private void Cleanup()
    {
        lock (_grabGate)
        {
            CleanupCore();
        }
    }

    private void CleanupCore()
    {
        _connected = false;
        if (_camera == null)
        {
            return;
        }

        try
        {
            _camera.MV_CC_StopGrabbing_NET();
        }
        catch
        {
            // 忽略关闭阶段的异常
        }
        try
        {
            _camera.MV_CC_CloseDevice_NET();
        }
        catch
        {
            // 忽略
        }
        try
        {
            _camera.MV_CC_DestroyDevice_NET();
        }
        catch
        {
            // 忽略
        }
        _camera = null;
    }

    public void Dispose()
    {
        Cleanup();
    }
}
