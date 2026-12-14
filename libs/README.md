# libs

本目录用于放置海康 MVS 的 .NET 封装：

```text
MvCameraControl.Net.dll
```

## 为什么仓库里没有这个 DLL

它属于海康机器人 MVS SDK，再分发条款尚未确认，因此 **不提交到 Git 仓库，也不放进 Release**。

没有它时：

- `SpiderRobot.Vision.Mvs` 项目无法编译；
- 其他项目（Core / Communication / Motion / Safety / Ui / Host）不受影响；
- 已发布的 exe 仍可在 Mock 模式下启动，但连接真实海康相机不可用。

## 怎么恢复

1. 安装海康 MVS SDK（提供原生 `MvCameraControl.dll`，Win64_x64）；
2. 从 MVS SDK 的 .NET 开发目录（或你已有的旧工程）复制 `MvCameraControl.Net.dll` 到本目录；
3. 重新编译：

```cmd
dotnet build SpiderRobotSkeleton.slnx
```

## 运行要求

- 程序以 x64 运行；
- 原生 `MvCameraControl.dll` 由 MVS SDK 安装，不复制到本目录；
- 相机枚举可用：

```cmd
dotnet run --project src/SpiderRobot.MvsProbe/SpiderRobot.MvsProbe.csproj -- --list
```
