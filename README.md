# Work Clothes Unity Character

Scale Factor 1.85 统一版 Unity 三段换装系统。

## 仓库内容

```text
Assets/h换装系统/
├─ WardrobeSystem/
│  ├─ Editor/       # 资源准备、接缝检查、Prefab生成和测试工具
│  └─ Runtime/      # 游戏运行时换装、预览、UI与动作自检
├─ gp用来测试了/
│  └─ 02_导出/人工四接口v08完整角色/  # 两份统一Scale 1.85源FBX
└─ 脚本流程/
   └─ 六个模型/     # 六个可直接用于运行时的Prefab和RuntimeMesh
```

仓库根目录还包含：

- `bl插件/`：Blender 3.6 接缝插件源码、正式安装包和历史版本。
- `废弃unity插件/`：旧 Unity 窗口插件与测试归档，不参与 Unity 编译。
- `Documentation/全流程操作手册_Blender到Unity.md`：当前权威端到端操作流程。

`Editor` 与 `Runtime` 完全分开。生成好部件后，游戏运行时不会引用 Editor 程序集；Unity构建也不会包含 `Editor` 文件夹中的代码。

## 当前稳定标准

- Unity 2022.3 LTS。
- 所有主体和服装 FBX 的 Scale Factor = 1.85。
- 同一套 Mixamo/Humanoid 骨架命名。
- 三段结构：上、 中、 下。
- Neck24 与 Waist72 接缝。
- UV2 保存接缝角色和点ID。
- 跨套装焊接前最大捕获距离 0.30 米；焊接后的对应接缝点必须重合。

## 直接使用生成资源

六个部件位于：

```text
Assets/h换装系统/脚本流程/六个模型/
```

其中包含：

- 人上、人中、人下
- 久经沙场上、久经沙场中、久经沙场下
- 对应的六个 `RuntimeMesh.asset`

## 重新生成资源

核心批处理入口：

```text
Assets/h换装系统/WardrobeSystem/Editor/WardrobeBatchScript.cs
```

该脚本读取仓库内两份固定源FBX，生成六个标准部件。旧稳定版保持原路径结构，因此无需修改硬编码资源路径。

## 通用目录批处理（新分支）

通用处理服务位于：

```text
Assets/h换装系统/WardrobeSystem/Editor/GenericWardrobeBatchProcessor.cs
```

它是纯静态 Editor 服务，没有窗口，也不依赖固定人物名称。文件或 Renderer 只需采用 `套装名_上/中/下` 后缀；重复执行会更新同名生成资源。调用示例：

```csharp
var request = new Wasteland.Wardrobe.Editor.GenericWardrobeBatchProcessor.Request
{
    inputFolderPath = "Assets/WardrobeInput",
    outputFolderPath = "Assets/WardrobeGenerated",
    configureImporters = true,
    strictHumanoid = true,
    importScale = 1.85f,
};

string report = Wasteland.Wardrobe.Editor.GenericWardrobeBatchProcessor.Process(request);
```

CI可以设置 `WARDROBE_INPUT` 和 `WARDROBE_OUTPUT` 环境变量，然后调用：

```text
-executeMethod Wasteland.Wardrobe.Editor.GenericWardrobeBatchProcessor.RunFromEnvironment
```

## 运行时核心

```text
Assets/h换装系统/WardrobeSystem/Runtime/RuntimeWardrobeAssembler.cs
Assets/h换装系统/WardrobeSystem/Runtime/服装处理.cs
```

运行时接收主体骨架和上、中、下三个部件，在玩家应用换装时执行骨骼映射、UV2接缝焊接、单网格合并和最终验证。

详细说明见 [`Documentation`](Documentation)。

## 版本说明

本分支统一使用 Scale Factor 1.85。缩放只在 FBX 导入阶段处理；运行时角色根节点和生成部件保持 `Vector3.one`，不进行二次 1.85 补偿。
