# Delta 蜘蛛手上位机（演示版）

面向 **3+1 轴 Delta（蜘蛛手）+ 视觉 + 托盘/柔性上料** 的 C# 上位机演示工程。

本仓库采用 **“HMI 骨架源码开放 + 核心工艺/标定/视觉算法闭源二进制”** 的方式发布：
你可以查看、修改和二次开发界面、通讯、运控、安全等外围代码，也可以直接运行打包好的 exe；
但 `Application / Calibration / Vision` 三个核心模块只提供经过混淆的 DLL，不提供源码。

> 这不是 OSI 定义的开源项目，而是 **source-available（源码可见）** 的演示版。
> 公开部分使用 Apache-2.0；`libs/proprietary` 下的二进制使用单独的闭源许可。

---

## 直接运行（推荐）

1. 打开 [Releases](https://github.com/Ctroer/delta-spider-robot-demo/releases/latest)；
2. 下载 `SpiderRobot-demo-win-x64.zip`；
3. 解压后双击 `SpiderRobot.Ui.exe`。

压缩包是 **self-contained win-x64**，不需要安装 .NET 运行时。

- 没有控制器、相机、PLC 时，默认走 **离线 Mock**，可以跑完整抓放流程、标定向导和界面演示；
- 使用海康相机时，需要安装 **海康 MVS SDK**，并把 `MvCameraControl.Net.dll` 放到 exe 同目录（该 DLL 不随本项目分发）；
- 真机运控需要正运动 ZMC4 R 控制器及官方 Delta 例程参数，详见 `docs/04_Delta运控A方案.md`。

---

## 源码 / 闭源边界

| 模块 | 发布方式 | 说明 |
|---|---|---|
| `SpiderRobot.Core` | 源码 | 模型、接口、状态机、点位仓库、托盘三点法 |
| `SpiderRobot.Communication` | 源码 | TCP 行协议、Modbus TCP、Mock PLC |
| `SpiderRobot.Motion` | 源码 | Mock 控制器、正运动 ZAux 适配器、Delta 防飞车守卫 |
| `SpiderRobot.Safety` | 源码 | 软件安全联锁、ISO 10218-2 自检清单 |
| `SpiderRobot.Vision.Mvs` | 源码 | 海康 MVS 相机枚举/取图/曝光适配 |
| `SpiderRobot.Ui` | 源码 | WinForms 单窗口 HMI（工作看板/模板/标定/IO/运动/档案/登录） |
| `SpiderRobot.MvsProbe` | 源码 | 相机枚举与抓图命令行探针 |
| `SpiderRobot.Host` | 源码 | 离线演示控制台入口 |
| `SpiderRobot.Application` | **闭源 DLL** | 运控服务、PickPlaceRunner 工艺流程、下相机纠偏、标定向导、参数持久化 |
| `SpiderRobot.Calibration` | **闭源 DLL** | 9 点单应性标定、旋转中心拟合、提圆心 |
| `SpiderRobot.Vision` | **闭源 DLL** | 模板匹配（角度+缩放）、圆件几何检测、双帧稳定检测、像素→机器人 |

闭源 DLL 位于 `libs/proprietary/`，已做符号重命名、字符串隐藏和 IL 优化。
源码保存在私有仓库，本仓库不包含、也不通过历史记录泄露。

> 说明：.NET DLL 无法做到“绝对不可反编译”。混淆只是提高逆向成本，不能替代法律许可和技术服务。
> 不要把密钥、许可证私钥或真正需要长期保密的参数直接放进客户端。

---

## 从源码构建

要求：

- .NET 8 SDK（`dotnet --version` 可查）；
- x64 Windows；
- 可选：海康 MVS SDK + `MvCameraControl.Net.dll`（仅 `SpiderRobot.Vision.Mvs` 需要）。

```cmd
cd delta-spider-robot-demo

:: 编译公开部分（闭源模块直接引用 libs/proprietary 下的 DLL）
dotnet build SpiderRobotSkeleton.slnx

:: 跑离线演示（控制台）
dotnet run --project src/SpiderRobot.Host/SpiderRobot.Host.csproj

:: 打开界面
dotnet run --project src/SpiderRobot.Ui/SpiderRobot.Ui.csproj
```

也可以双击 `启动界面.bat` / `运行离线演示.bat`。

### 海康相机 DLL 怎么放

`MvCameraControl.Net.dll` 属于海康 MVS SDK，再分发条款未确认，因此 **不在本仓库、也不在 Release 压缩包里**。

```text
libs/
├── MvCameraControl.Net.dll   ← 自行从 MVS SDK / 旧工程复制到这里
├── README.md
└── proprietary/              ← 闭源模块 DLL
```

没有这个 DLL 时：

- `SpiderRobot.Vision.Mvs` 无法编译；
- 已发布 exe 仍可在 Mock 模式下运行，但连接真实海康相机需要在 exe 同目录补上该 DLL。

---

## 功能概览

- **工作界面**：上相机找料 → 蜘蛛手取料 → 下相机纠偏 → N 点放料；看板显示模板缩略图、目标数、测量/纠偏、放料序号、报警日志；
- **模板参数设置**：相机设置（Mock / 海康 MVS / 图片文件）、ROI、模板学习与保存、工艺参数、机器人参数、供料设置；
- **相机-机械标定**：手动 9 点 + 旋转中心（3/4 点圆拟合）+ 自动标定向导 + 残差验证；
- **IO 参数设置**：急停/安全门/气压/心跳/伺服故障模拟，IO 点位表；
- **运动监控及调试**：坐标、点动、角度旋转、真空/吹气/光源等输出、拍照定位、取料；
- **打开档案 / 用户登录 / 关闭软件**：操作员与管理员权限、点位/标定文件加载；
- **离线 Mock**：无硬件也能跑通 26 项自测对应的完整流程（自测源码在私有仓库）。

![界面截图](docs/ui-current.png)

更多界面和流程说明见 [`docs/12_界面说明.md`](docs/12_界面说明.md)。

---

## 工程结构

```text
delta-spider-robot-demo/
├── SpiderRobotSkeleton.slnx     公开解决方案（8 个项目）
├── 界面.sln / 界面.slnx          只含 UI 的快捷解决方案
├── 启动界面.bat
├── 运行离线演示.bat
├── data/                        示例点位数据
├── docs/                        方案、决策、避坑、界面文档
├── libs/
│   ├── MvCameraControl.Net.dll  不入库（自行放置）
│   └── proprietary/             闭源模块混淆 DLL（入库）
└── src/
    ├── SpiderRobot.Core/
    ├── SpiderRobot.Communication/
    ├── SpiderRobot.Motion/
    ├── SpiderRobot.Safety/
    ├── SpiderRobot.Vision.Mvs/
    ├── SpiderRobot.Ui/
    ├── SpiderRobot.MvsProbe/
    └── SpiderRobot.Host/
```

---

## 重要边界

- **这不是安全认证产品**。急停、安全门、STO、限位必须在控制器/PLC/安全回路里硬线实现；
- `MockMotionController` 会故意模拟“违规断使能 → 飞车”，仅用于训练和测试；
- 正运动适配器里的轴号、TABLE 参数、帧号、退出逆解指令、MoveSync 参数 **必须找 FAE 用官方 Delta 例程核对**，不能直接上真机；
- 标定拟合是独立实现；提圆心使用 OpenCvSharp 4.13（版本已锁定，避免 CS1705）；
- 原 Delta-X-Software 是 Apache-2.0；本工程为独立实现，未复制其 Qt 代码。

---

## 许可证

| 范围 | 许可证 |
|---|---|
| 公开源码（Core/Communication/Motion/Safety/Vision.Mvs/Ui/MvsProbe/Host） | [Apache-2.0](LICENSE) |
| `libs/proprietary/` 下的三个 DLL | [闭源二进制许可](LICENSE-PROPRIETARY.txt) |
| 海康 MVS SDK | 不随本项目分发，遵循海康许可 |

第三方组件与参考说明见 [NOTICE](NOTICE)。

---

## 开发与发布流程（维护者）

1. 在私有仓库开发完整源码；
2. Release 构建三个闭源项目，用 Obfuscar 做符号重命名/字符串隐藏；
3. 把混淆后的 DLL 复制到公开仓库 `libs/proprietary/`；
4. 编译公开解决方案，`dotnet publish` UI 为 self-contained win-x64；
5. 打包 Release 压缩包（不含 `MvCameraControl.Net.dll`）并上传 GitHub Releases；
6. 公开仓库只推送公开源码、文档和混淆 DLL，不推送私有 Git 历史。
