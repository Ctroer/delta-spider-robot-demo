using System.Runtime.InteropServices;

namespace SpiderRobot.Motion.Controllers;

/// <summary>
/// 正运动 zauxdll.dll 的最小 P/Invoke 声明。
/// 签名取自正运动 C# 例程/ZMotionSDK 封装。真机部署时必须把 zauxdll.dll
/// 放到程序目录或系统 PATH；离线测试不会调用到这里。
/// </summary>
internal static class ZauxNative
{
    private const string Dll = "zauxdll.dll";

    [DllImport(Dll, EntryPoint = "ZAux_OpenEth", CharSet = CharSet.Ansi,
        CallingConvention = CallingConvention.StdCall)]
    public static extern int ZAux_OpenEth(string ipAddress, out IntPtr handle);

    [DllImport(Dll, EntryPoint = "ZAux_Close", CharSet = CharSet.Ansi,
        CallingConvention = CallingConvention.StdCall)]
    public static extern int ZAux_Close(IntPtr handle);

    [DllImport(Dll, EntryPoint = "ZAux_Direct_GetDpos", CharSet = CharSet.Ansi,
        CallingConvention = CallingConvention.StdCall)]
    public static extern int ZAux_Direct_GetDpos(IntPtr handle, int axis, ref float value);

    [DllImport(Dll, EntryPoint = "ZAux_Direct_MoveAbs", CharSet = CharSet.Ansi,
        CallingConvention = CallingConvention.StdCall)]
    public static extern int ZAux_Direct_MoveAbs(
        IntPtr handle, int axisCount, int[] axes, float[] positions);

    [DllImport(Dll, EntryPoint = "ZAux_Direct_MoveSync", CharSet = CharSet.Ansi,
        CallingConvention = CallingConvention.StdCall)]
    public static extern int ZAux_Direct_MoveSync(
        IntPtr handle, float mode, int syncTime, float syncPosition, int syncAxis,
        int axisCount, int[] axes, float[] positions);

    [DllImport(Dll, EntryPoint = "ZAux_Direct_Connframe", CharSet = CharSet.Ansi,
        CallingConvention = CallingConvention.StdCall)]
    public static extern int ZAux_Direct_Connframe(
        IntPtr handle, int jogAxisCount, int[] jogAxes, int frame, int tableNumber,
        int virtualAxisCount, int[] virtualAxes);

    [DllImport(Dll, EntryPoint = "ZAux_Direct_Connreframe", CharSet = CharSet.Ansi,
        CallingConvention = CallingConvention.StdCall)]
    public static extern int ZAux_Direct_Connreframe(
        IntPtr handle, int virtualAxisCount, int[] virtualAxes, int frame, int tableNumber,
        int jogAxisCount, int[] jogAxes);

    [DllImport(Dll, EntryPoint = "ZAux_Direct_SetAxisEnable", CharSet = CharSet.Ansi,
        CallingConvention = CallingConvention.StdCall)]
    public static extern int ZAux_Direct_SetAxisEnable(IntPtr handle, int axis, int value);

    [DllImport(Dll, EntryPoint = "ZAux_Direct_SetTable", CharSet = CharSet.Ansi,
        CallingConvention = CallingConvention.StdCall)]
    public static extern int ZAux_Direct_SetTable(
        IntPtr handle, int startNumber, int count, float[] values);

    [DllImport(Dll, EntryPoint = "ZAux_Direct_GetAxisStatus", CharSet = CharSet.Ansi,
        CallingConvention = CallingConvention.StdCall)]
    public static extern int ZAux_Direct_GetAxisStatus(IntPtr handle, int axis, ref int status);

    [DllImport(Dll, EntryPoint = "ZAux_Direct_Single_Datum", CharSet = CharSet.Ansi,
        CallingConvention = CallingConvention.StdCall)]
    public static extern int ZAux_Direct_Single_Datum(IntPtr handle, int axis, int mode);

    [DllImport(Dll, EntryPoint = "ZAux_Direct_CancelAxisList", CharSet = CharSet.Ansi,
        CallingConvention = CallingConvention.StdCall)]
    public static extern int ZAux_Direct_CancelAxisList(
        IntPtr handle, int axisCount, int[] axes, int mode);
}
