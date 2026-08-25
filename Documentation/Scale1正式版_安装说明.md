# 换装系统 Scale=1 正式版

## 技术基线

- Unity：2022.3.62f3c1
- Unity FBX Exporter：`com.unity.formats.fbx` 4.2.1
- 最终 FBX Import Settings：Scale Factor = 1
- 骨架：单套 Mixamo Humanoid，65 根蒙皮骨骼
- 接缝：UV2 Neck24 + Waist72
- Blender 插件：不需要，也未包含

## 包内资源

- `Assets/h换装系统/WardrobeSystem`：运行时换装、预览界面、编辑器导出/预处理/验证脚本。
- `Assets/h换装系统/UnityScale1导出`：两份通过 Unity FBX Exporter 烘焙的完整 Scale=1 FBX 与验证报告。
- `Assets/h换装系统/Scale1生成资源`：两套服装、每套上/中/下三个部件，共六个 Prefab 及可读 Mesh。
- `Assets/h换装系统/Scale1组合测试`：211、112、121 的运行时合并与 21 帧动画验证报告。
- `Assets/h换装系统/脚本流程/场景/换装测试场景.unity`：C 键换装测试场景。
- `Assets/BONE`：当前测试场景使用的 Human、Avatar 与相关骨骼素材。
- `Assets/h换装系统/Generated/Run Forward.fbx`：自动动画稳定性测试使用的动作。

## 安装

1. 备份目标 Unity 项目。
2. 在 Package Manager 安装 FBX Exporter 4.2.1，或在 `Packages/manifest.json` 的 `dependencies` 中加入：

   ```json
   "com.unity.formats.fbx": "4.2.1"
   ```

3. 将压缩包内的 `Assets` 合并到目标项目的 `Assets`，保留目录结构和 `.meta` 文件。
4. 打开 `Assets/h换装系统/脚本流程/场景/换装测试场景.unity`。
5. 运行场景：按 `C` 打开界面，`F1/F2/F3` 切换上/中/下，按 `Enter` 或界面按钮应用。

## 正式处理流程

1. 使用 Unity FBX Exporter 将正确显示尺寸烘焙为新 FBX。
2. 新 FBX 以 Scale Factor = 1、Humanoid、Readable 方式导入。
3. 从完整 FBX 生成上/中/下六个部件资源。
4. 选择阶段只做 T-Pose 预览；点击应用后才分帧执行骨骼重定向、Neck24/Waist72 焊接和单蒙皮网格合并。
5. 运行时不再按视觉高度缩放顶点，避免 BindPose 与骨骼尺寸失配造成四肢拉长或人物坍塌。

## 当前验证结果

- 两份完整 FBX：Scale Factor 1、65 骨、Humanoid Avatar、UV2 接缝均通过。
- 六个部件：每个部件只有一个启用的 SkinnedMeshRenderer，65 骨与 65 BindPose 完整。
- 组合 211、112、121：全部通过。
- 每个组合：1 个最终 Renderer、65 骨、无空骨骼、无外部骨骼引用、21 帧 Run Forward 动画无异常帧。

旧的 1.85 导入资源仅用于历史回退，不属于本正式包的数据源。
