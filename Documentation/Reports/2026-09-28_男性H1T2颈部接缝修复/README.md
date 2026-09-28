# 男性 H1/T2 颈部接缝修复报告

日期：2026-09-28（Asia/Shanghai）

## 适用组合

- 性别：男性
- 组合：`12111`
- 相邻部件：初始头部 `H1` + 久经沙场上衣 `T2`

## 问题确认

当前四个男性颈部部件均具有真实开放边界环：Role 1/2 都是24个连续 ID、24个边界点和24条边界边，不存在缺号、点数不一致或断环。

可见问题来自两项组合效应：

1. 旧规则只移动24个边界点，最大约64 mm的校正集中在第一圈三角面，形成过长、过陡的胸颈过渡面。
2. H1/T2 的肤色倍率约为 `(3.17136, 2.88914, 2.84659)`，旧规则向内传播3圈，共影响97个 Unity 拆分顶点，会沿久经沙场衣领/胸口邻接关系进入服装面。

## 正式修复

`SEAM_NECK_H1_T2`：

- 保留 `ForcedShift=3`、`ForcedReverse=true`。
- `TransitionMode`：`None` 改为 `SpatialRadius`。
- `TransitionRadius`：`0` 改为 `35 mm`。
- 保持拓扑平滑关闭。
- 保持平面化关闭。
- 保持边界蒙皮权重同步。

`COLOR_NECK_H1_T2`：

- `TransitionRings`：`3` 改为 `0`。
- 只修补接缝边界，不再向衣领和胸口传播。
- Unity 实际受影响拆分顶点由97个降至34个；逻辑接缝 ID 仍为24个。

## 验证结果

- 五组参数对比均能完成运行时构建。
- `35 mm` 空间过渡把 Role 2 接缝邻接三角形最大边长从约 `71.77 mm` 降至 `58.03 mm`。
- 男性全部32种组合：`32/32 PASS`。
- 每种组合保持7个 SubMesh、65根骨骼和65个 BindPose。
- 每种组合的颈部 Role 1/2 均为 `24/24` 连续接缝 ID。
- 用户在 `My projec` 前台实际运行确认修复结果正常。

## 修改文件

- `Assets/DDDDD/Compatibility/DDDDD_WardrobeAdjustmentTable.asset`
- `Assets/DDDDD/Compatibility/DDDDD_Male_SeamRules_v2_3.csv`
- `Assets/DDDDD/Compatibility/DDDDD_SeamColorRules_v2_5.csv`

未修改 FBX、Blender 文件、骨架、蒙皮、UV、材质贴图或 Unity 组装代码。
