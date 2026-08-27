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

## Blender 插件

当前正式版：

```text
bl插件/源码与安装包/modular_seam_tool_v0.8.3_发布版.zip
```

插件面向 Blender 3.6，支持十二种接缝角色、六组配对接缝、手动顶点组优先、自动候选回退，以及在已有面内按最长边细分到目标点数。v0.8.3 修复了新增接缝顶点的骨骼权重归一化问题。

旧版本 ZIP 全部保留；`bl插件/源码与安装包/modular_seam_tool/` 对应当前 v0.8.3 源码。

## 当前验证结果

- 已验证完整搭配与混搭：`11111`、`22222`、`12121`、`21212`。
- 已验证 Run Forward 与 Jumping 动画。
- 位置追踪压力测试中，约 2～3 cm 的独立手脚偏移被校正到约 `0.00000040 m` 的预焊接接缝误差。
- 正式测试报告位于：
  - `Assets/CCCCC_SevenSlot_Experiment/Validation/七物理部件Unity实验报告.md`
  - `Assets/CCCCC_SevenSlot_Experiment/Validation/七组件手脚位置追踪压力测试.md`

## 历史资料

- `Documentation/`：端到端流程与旧稳定版说明。
- `bl插件/`：Blender 插件源码、安装包、回归脚本和报告。
- `废弃unity插件/`：旧窗口型 Unity 插件及验证归档，不是当前运行时依赖。
- `迁移包/` 与 `Releases/`：旧版一次性迁移包和发布包。

当前主版本不依赖 FBX Exporter 才能运行或换装。历史导出工具已由 `WARDROBE_ENABLE_FBX_EXPORTER` 条件编译隔离；只有需要在 Unity 编辑器内重新导出 FBX 时，才安装官方 FBX Exporter 包并添加该 Scripting Define Symbol。
