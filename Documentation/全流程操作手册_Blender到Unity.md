# 三段换装全流程操作手册

> 历史文档：本文记录旧三段换装与 Scale Factor 1.85 流程，仅用于回溯，不再是 DDDDD 当前标准。现行流程请阅读 [`DDDDD Mixamo 七组件换装系统：项目介绍与完整流程`](DDDDD_Mixamo七组件换装系统_项目介绍与完整流程.md)。

## 1. 最终目标

输入使用同一套 65 骨 Mixamo/Humanoid 骨架与 T Pose 的角色服装，按“上、中、下”三个槽位处理；玩家确认换装后，Unity 输出一个使用主体唯一骨架、单个 `SkinnedMeshRenderer`、完整材质槽和可播放原动画的新角色。

## 2. 固定数据契约

- Blender：3.6 或兼容版本。
- Unity：2022.3 LTS。
- Unity 中主体和所有服装 FBX 的 `Scale Factor` 统一为 `1.85`。
- 1.85 只设置在 FBX Import Settings；Prefab 根节点必须保持 `(1,1,1)`。
- 上中接口为 `Neck24_v1`，连续 24 点。
- 中下接口为 `Waist72_v1`，连续 72 点。
- UV2：X 保存角色编号，Y 保存从 1 开始的接缝点编号。
  - Role 1：`上中_上`，锚点。
  - Role 2：`上中_中`，移动到 Role 1。
  - Role 3：`中下_中`，锚点。
  - Role 4：`中下_下`，移动到 Role 3。
- 文件或 Renderer 名称以 `套装名_上`、`套装名_中`、`套装名_下` 结尾。

## 3. Blender 插件安装

仓库 `bl插件/源码与安装包` 中包含：

- `modular_seam_tool_v0.8.1.zip`：接缝分析、手动/自动循环边、目标点数过渡和验证。
- `seam_group_exchange_v1.0.0.zip`：将命名顶点组写入 UV2，并导出 `.seamgroups` 清单。

在 Blender 打开“编辑 > 偏好设置 > 插件 > 安装”，逐个安装 ZIP 并启用。不要直接安装历史 v0.7.x/v0.8.0；它们只用于回溯。

## 4. Blender 制作步骤

1. 复制源 `.blend`，只在工作副本修改。
2. 确认所有服装使用相同骨架、骨名、T Pose、单位、轴向和已应用的对象缩放。
3. 保留上、中、下三个蒙皮网格；手臂和手套属于中段（上衣主体），不单独换装。
4. 在特殊腰带、口袋附近优先手动选择干净闭环，不横切附件；必要时先将腰带拆为独立附件。
5. 建立四个正式顶点组：`上中_上`、`上中_中`、`中下_中`、`中下_下`。
6. 通过 Modular Seam Tool 将颈部统一到 24 点、腰部统一到 72 点。新增点应插入最长边，并只生成局部过渡面；不得随机撒点或传播修改到远处拓扑。
7. 检查循环边闭合、无分叉、顺序一致；移动侧接缝权重继承锚定侧趋势。
8. 使用 Seam Group Exchange 执行 `Bake UV2 + Export Manifest`，生成 UV2 和同名 `.seamgroups`。
9. 导出 FBX：保留 Armature、Mesh、蒙皮与材质；关闭 Add Leaf Bones；不要在导出后改变骨架 Rest Pose。

## 5. Unity 资源准备

1. 导入主体与服装 FBX。
2. 执行 `GenericWardrobeBatchProcessor.Process(...)`。默认会统一：
   - `Scale Factor = 1.85`；
   - Read/Write Enabled；
   - Humanoid；
   - 上、中、下命名与骨架签名；
   - BoneWeight、BindPose、UV2、Neck24、Waist72。
3. 同一套装生成独立 `Meshes` 与 `Prefabs`；不合格素材只写入报告。
4. 旧 Scale 1 生成物不能复用。修改导入缩放后必须重新生成 RuntimeMesh 和 Prefab。

## 6. 运行时换装

1. 选择阶段只预览 T Pose，不执行网格合并。
2. 玩家点击“应用”后，将主体骨架 Prefab 与上、中、下三个标准部件传给 `服装处理`。
3. `RuntimeWardrobeAssembler` 先以 Hips 为原点，根据头、双手、双脚等骨骼跨度计算来源骨架到主体骨架的统一比例，再执行骨骼映射、“中连上、下连中”和单一蒙皮网格合并。
4. 跨套装焊接前最大捕获距离为 `0.30m`；超过即拒绝。捕获成功后移动侧必须精确吸附到锚点侧，不能把 0.30m 当作最终裂缝容差。
5. 输出继续使用主体 Avatar 和 Animator Controller；移动、碰撞等项目脚本保留在稳定 PlayerRoot。
6. 如果任一 Prefab 根节点不是 `(1,1,1)`，系统停止并提示二次缩放风险。

## 7. 验收清单

- Unity Console 无 C# 错误与绑定异常。
- 最终 Renderer 数量为 1。
- Mesh 骨骼数与 BindPose 数一致，骨骼引用无空值。
- Avatar 有效并能播放站立、行走、跑步、跳跃、抬臂、扭腰和大幅度动作。
- Neck24、Waist72 ID 完整连续。
- 静态和动作状态下没有明显裂缝、拉丝、四肢拉长或整体缩团。
- 材质槽、UV、法线、切线与顶点色未丢失。

## 8. 目录职责

- `Assets/h换装系统/WardrobeSystem/Runtime`：正式运行时模块。
- `Assets/h换装系统/WardrobeSystem/Editor/GenericWardrobeBatchProcessor.cs`：正式通用资源处理入口。
- `bl插件`：Blender 正式插件、历史版本和 Blender 文档。
- `废弃unity插件`：旧窗口插件和测试工程归档，不应复制回 Unity `Assets`。
