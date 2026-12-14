# 04 Delta 运控 A 方案（控制器内置逆解）

> 你的选择：**A 路线** —— 逆解在控制器里，上位机只发笛卡尔 X/Y/Z/R。
> 你最担心的坑：**飞车**。本方案把防飞车写成代码守卫和调试清单。

## 1. A 路线是什么

```text
上位机发 X/Y/Z/R（虚拟轴）
        ↓
控制器 CONNFRAME 做 Delta 逆解
        ↓
三个关节轴（+R 轴）转动
        ↓
伺服/电机
```

控制器需要先有 Delta 结构参数：

- 上平台半径 R、下平台半径 r；
- 主动臂 L1、从动臂 L2；
- 各轴一圈脉冲数；
- 可能的 Lx/Ly 偏置。

正运动资料里常见：

- `CONNFRAME`：建立逆解连接（关节轴 ↔ 虚拟轴）；
- `CONNREFRAME`：建立正解连接；
- 成功后关节轴 `MTYPE=33`、虚拟轴 `MTYPE=34`；
- TABLE 写 Delta 结构参数；
- `WAIT LOADED` 后再运动；
- 具体模型号（如 102-2）、参数顺序、轴号必须以 FAE 例程为准。

参考：

- 正运动《机械手指令说明书 V3.0.11》
- 正运动《运动学参数说明书 V4.0.16》
- 正运动官网 CONNFRAME 说明：<https://zmotion.com.cn/support_info_8.html>
- 正运动 FAQ：<https://zmotion.com.cn/faq_info_30.html>

## 2. 飞车原因（官方明确列出）

1. **逆解状态下断使能后推动/移动轴**：
   - mpos 变了，但虚拟轴 dpos 没变；
   - 重新使能时 dpos/mpos 不一致，可能飞车。
2. **进入正/逆解后中途修改 TABLE**（臂长、脉冲数）：
   - 运动学模型突变，可能飞车。
3. **连接过程中修改虚拟轴坐标或调用 DATUM**：
   - 关节轴会快速运动到新位置。
4. **虚拟轴高速运动时 CANCEL**：
   - 高速急停/节点抖动。

## 3. 安全顺序（写进代码）

### 3.1 上电/启动

```text
连接控制器
  → 使能伺服（SetAxisEnable）
  → 回零（Single_Datum，顺序按机械）
  → 写 TABLE（此时必须断使能/未建逆解）
  → 建立逆解（CONNFRAME）
  → 等待 LOADED
  → 开始运动
```

> 注意：TABLE 是否能在上使能后写，以 FAE 例程为准；本工程的安全守卫要求
> “写 TABLE 前断使能 + 未建逆解”，宁可保守。

### 3.2 停止/下电

```text
停止运动（Cancel/RapidStop）
  → 确认轴停止
  → 退出逆解
  → 断使能
  → 断开连接
```

**绝对不能**：逆解还连着就直接 `SetAxisEnable(false)`。

### 3.3 修改结构参数

```text
停止 → 退出逆解 → 断使能 → 写 TABLE → 重新使能 → 重新回零 → 重新建立逆解
```

## 4. 代码防线

### 4.1 `DeltaSafetyGuard`

文件：`src/SpiderRobot.Motion/Safety/DeltaSafetyGuard.cs`

- `EnableServoSafely()`：只使能伺服；
- `EnterDeltaInverseKinematicsSafely()`：回零后才允许建立逆解；
- `DisableServoSafely()`：Stop → Exit IK → Servo Off；
- `ChangeDeltaParametersSafely(Action)`：伺服使能或逆解开启时直接拒绝；
- `MoveTo()`：先检查连接/回零/使能/逆解，再检查工作空间。

### 4.2 `MockMotionController` 的飞车模拟

文件：`src/SpiderRobot.Motion/Controllers/MockMotionController.cs`

- 逆解开启时直接 `SetServoEnabled(false)` → 返回失败，并置 `RunawaySimulated=true`；
- 自测 `防飞车守卫` 验证：
  1. 违规断使能被阻止；
  2. 走 `DisableServoSafely()` 成功；
  3. 最终伺服和逆解都关闭。

### 4.3 `ZMotionController` 的同类拒绝

文件：`src/SpiderRobot.Motion/Controllers/ZMotionController.cs`

- `SetServoEnabled(false)` 在 `IsInverseKinematicsEnabled` 时直接返回失败；
- `Disconnect()` 在伺服使能或逆解开启时拒绝；
- `ConfigureDeltaTable()` 在使能/逆解时拒绝；
- `ExitDeltaInverseKinematics()` 在运动时拒绝。

> 说明：正运动不同固件“断开机械手连接”的官方命令可能是 CANCEL/RAPIDSTOP 或重新配置帧。
> 骨架里先用 `CancelAxisList` 保证停止，**真机必须替换为 FAE 例程的官方断开指令**。

## 5. 工作空间与软限位

三层防护：

1. **控制器层**：软限位、关节限位、机械止挡；
2. **上位机层**：`MotionEnvelope.IsReachable` + `DeltaSafetyGuard.MoveTo`；
3. **工艺层**：配方/点位校验、SafeZ、碰撞区检查。

注意：

- Delta 的工作空间是“碗形”，不是简单立方体；
- 中心/边界附近可能有奇异点；
- 不能只用 `|X| < 300 && |Y| < 300` 判断，最终以控制器逆解和厂家工作空间图为准；
- 本工程的正方形/圆柱形包络只是第一道粗筛。

## 6. 调试清单（真机前）

- [ ] 控制器型号带 R（内置机械手模型）；
- [ ] Delta 模型号/帧号确认；
- [ ] 上平台 R、下平台 r、L1、L2、脉冲数确认；
- [ ] 关节轴方向/零点确认（Delta 三关节轴向下旋转为正，以手册为准）；
- [ ] 虚拟轴 UNITS=1000/mm，旋转轴脉冲当量一致；
- [ ] TABLE 写入成功，读回校验；
- [ ] `WAIT LOADED` 后 `IDLE=0`；
- [ ] 回零顺序确认；
- [ ] 软限位/硬限位/急停测试；
- [ ] 低速单轴点动；
- [ ] 低速 X/Y/Z 单方向运动；
- [ ] 全工作空间边界抽检；
- [ ] 断使能/重新使能流程演练；
- [ ] 断电/急停恢复演练；
- [ ] 记录控制器的错误码和日志。

## 7. 待确认项

| 项 | 找谁 | 说明 |
|---|---|---|
| Delta 帧号/模型号 | 正运动 FAE | 例如 102-2，不能猜 |
| TABLE 参数顺序 | 正运动 FAE | 臂长、半径、脉冲数 |
| 关节轴/虚拟轴轴号 | 正运动 FAE | 与电气接线一致 |
| 退出逆解命令 | 正运动 FAE | CANCEL/RAPIDSTOP/其他 |
| MoveSync 参数 | 正运动 FAE | 模式、同步轴、同步时间 |
| R 轴范围/零点 | 机械/电气 | 3+1 轴 |
| 软限位数值 | 机械/工艺 | 按工作空间图 |

## 8. 结论

- A 路线是对的：控制器的实时性和内置模型比上位机自己算更稳；
- 防飞车的关键不是“记住别按”，而是**把顺序写进代码，让错误操作根本走不通**；
- 本工程已经用 `DeltaSafetyGuard` + Mock 飞车模拟 + 自测把这条底线固化下来。
