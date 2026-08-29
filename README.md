# Work Clothes Unity Character

当前 `main` 是 Unity 2022.3 LTS 的七物理部件换装主版本，同时保留旧三段系统、迁移包、Blender 历史插件和废弃 Unity 插件，方便回溯。

## 当前主版本

角色在运行时由七个独立蒙皮部件组成：

```text
H  头部
T  上衣
GL 左手套
GR 右手套
P  裤子
SL 左鞋
SR 右鞋
```

界面仍按五个逻辑槽位选择 `头部—上衣—手套—裤子—鞋子`；手套和鞋子在底层分别拆成左右部件，以便独立追踪位置、匹配接缝和排查错位。

当前接缝标准：

- 颈部：`Neck24`
- 腰部：`Waist72`
- 左右手腕：各 `Wrist40`
- 左右脚踝：各 `Ankle64`
- 所有部件使用同一套 Mixamo/Humanoid 骨架命名。
- 模型尺寸在 FBX 导出阶段烘焙；Unity 导入 `Scale Factor = 1`，运行时根节点保持 `Vector3.one`。
- 场景与材质使用 Universal Render Pipeline，建议 Unity 2022.3 对应的 URP 14.x。

## Unity 目录

```text
Assets/CCCCC_FiveSlot/             # 五逻辑槽位的运行时核心与兼容测试
Assets/CCCCC_SevenSlot_Experiment/ # 七物理部件资源、场景、构建管线与验证报告
Assets/h换装系统/                   # 原三段稳定版与历史资源
```

七部件测试场景：

```text
Assets/CCCCC_SevenSlot_Experiment/Scenes/七物理部件换装实验.unity
```

打开场景并进入 Play Mode 后，按 `C` 打开换装面板。场景中的 `WardrobeTestGround_禁止删除` 是测试地面，自动重建流程会保留它和其他已有场景对象。

运行时应用流程：

```text
七个部件输入
→ 统一映射到主体 Mixamo 骨架
→ 左右手套/鞋子分别进行接缝坐标追踪
→ 六组接缝焊接与局部过渡平滑
→ 合并为单个 SkinnedMeshRenderer
→ 验证骨骼、BindPose、材质与动画
```

## 当前实装算法

当前 Unity 端的“接缝焊接”准确含义是：对齐两侧边界的坐标、法线、切线和蒙皮权重，再合并为一个 `SkinnedMeshRenderer`。它**不是**共享顶点索引的真正拓扑焊接，也不会在运行时执行 Bridge Edge Loops。

完整技术说明见：[`Documentation/当前Unity运行时换装算法完整说明.md`](Documentation/当前Unity运行时换装算法完整说明.md)。

当前实际调用链：

```text
选择五位组合编码
→ 映射为七个物理部件
→ 重定向到同一套 Mixamo 骨架
→ 可选的标准静止姿势加权修正
→ 读取 UV2 接缝角色和编号
→ 环中心平移与方向追踪
→ 手腕骨架轴 + PCA 主方向对齐
→ Horn 四元数稳健最佳拟合
→ 接缝附近几何与蒙皮权重渐进混合
→ 两圈 Taubin 局部平滑
→ 边界位置/法线/切线/权重同步
→ 合并为一个 SkinnedMeshRenderer
→ 验证 Animator、Avatar、骨骼和 BindPose
→ 写入最多 8 项的 LRU 组合缓存
```

关键参数：

| 参数 | 当前值 |
|---|---:|
| 最大接缝初始误差 | `0.12 m` |
| 最大肢体追踪校正 | `0.25 m` |
| 最大追踪旋转 | `25°` |
| 稳健拟合保留内点 | 80% |
| 手腕过渡宽度 | `0.045 m` |
| 脚踝过渡宽度 | `0.060 m` |
| Taubin 影响范围 | 2 圈 |
| Taubin 参数 | `λ=0.32, μ=-0.34` |
| 单点最大平滑位移 | 局部平均边长的 25% |

当前已经实现：

- 手腕使用 `Forearm → Hand` 骨骼轴辅助粗定位。
- 接缝环几何中心、法线和 PCA 主方向对齐。
- Horn 四元数特征分解求最佳旋转；数学目标接近 Kabsch/SVD。
- 按误差保留 80% 点重新拟合的确定性抗离群处理。
- 接缝过渡带的位置与蒙皮权重渐进混合。
- Taubin 防收缩局部平滑。
- 边界点位置、法线、切线和骨骼权重同步。
- 七部件合并为单个蒙皮渲染器、分帧处理和 LRU 缓存。

当前尚未实现：

- 脚踝 `LowerLeg → Foot` 骨骼轴引导。
- 10～20 轮最近邻更新的完整法线约束 ICP。
- 随机采样迭代的完整 RANSAC。
- 显式 SVD；当前使用 Horn 四元数等价替代。
- 共享顶点索引、桥接面和运行时重拓扑。

因此当前算法可以让重复边界顶点在动画中保持重合并降低裂缝，但不能仅凭这一点保证没有裤脚—鞋筒穿插、材质硬边或轮廓突变。点数统一和真正拓扑处理仍由 Blender 端负责。

## Blender 插件

当前正式版：

```text
bl插件/源码与安装包/modular_seam_tool_v0.8.3_发布版.zip
```

插件面向 Blender 3.6，支持十二种接缝角色、六组配对接缝、手动顶点组优先、自动候选回退，以及在已有面内按最长边细分到目标点数。v0.8.3 修复了新增接缝顶点的骨骼权重归一化问题。

旧版本 ZIP 全部保留；`bl插件/源码与安装包/modular_seam_tool/` 对应当前 v0.8.3 源码。

## 当前验证结果

- 已真实应用并验证全部 `2^5 = 32` 种逻辑组合；32 个最终网格/材质指纹全部唯一。
- 重点人工近景组合：`11111`、`22222`、`12121`、`21212`。
- 已验证 Run Forward 与 Jumping 动画。
- 位置追踪压力测试中，约 2～3 cm 的独立手脚偏移被校正到约 `0.00000040 m` 的预焊接接缝误差。
- 组合缓存使用最多 8 项的 LRU 策略；首次构建仍建议在加载界面预热。
- 正式测试报告位于：
  - `Assets/CCCCC_SevenSlot_Experiment/Validation/七物理部件Unity实验报告.md`
  - `Assets/CCCCC_SevenSlot_Experiment/Validation/七组件手脚位置追踪压力测试.md`

## 历史资料

- `Documentation/`：端到端流程与旧稳定版说明。
- `bl插件/`：Blender 插件源码、安装包、回归脚本和报告。
- `废弃unity插件/`：旧窗口型 Unity 插件及验证归档，不是当前运行时依赖。
- `迁移包/` 与 `Releases/`：旧版一次性迁移包和发布包。

当前主版本不依赖 FBX Exporter 才能运行或换装。历史导出工具已由 `WARDROBE_ENABLE_FBX_EXPORTER` 条件编译隔离；只有需要在 Unity 编辑器内重新导出 FBX 时，才安装官方 FBX Exporter 包并添加该 Scripting Define Symbol。
