# proprietary（闭源模块）

本目录只提供经过混淆的二进制，**不包含源码**。

| 文件 | 内容 |
|---|---|
| `SpiderRobot.Application.dll` | 运控服务、PickPlaceRunner 工艺流程、下相机纠偏、标定向导、参数持久化 |
| `SpiderRobot.Calibration.dll` | 9 点单应性标定、旋转中心拟合、提圆心 |
| `SpiderRobot.Vision.dll` | 模板匹配（角度+缩放）、圆件几何检测、双帧稳定检测、像素→机器人 |

这些 DLL 使用 [Obfuscar](https://www.obfuscar.com/) 做过符号重命名、字符串隐藏和 IL 优化。
它们不属于 Apache-2.0 许可，使用前请阅读仓库根目录的
[`LICENSE-PROPRIETARY.txt`](../../LICENSE-PROPRIETARY.txt)。

## 兼容性

- 目标框架：.NET 8；
- 与公开源码 `SpiderRobot.Core / Communication / Motion / Safety` 的程序集版本保持一致；
- 如果替换 DLL，请保持三个闭源模块来自同一次构建，避免内部符号版本不匹配。

## 注意

.NET 程序集无法做到绝对不可反编译。混淆只能提高逆向成本，
请不要把密钥、许可证私钥或需要长期保密的参数放进客户端 DLL。
