# 通用资源处理 API

`GenericWardrobeBatchProcessor` 是纯静态 Unity Editor 服务，不提供窗口，不进入游戏构建。

## 输入

- Unity Assets 内的 FBX 输入目录。
- Unity Assets 内的生成输出目录。
- 是否自动统一 ModelImporter。
- 是否严格要求 Humanoid Avatar。
- 统一导入缩放，默认值为 `1.85`。

FBX可以是一个文件包含上中下三个 SkinnedMeshRenderer，也可以是 `_上.fbx`、`_中.fbx`、`_下.fbx` 三个文件。

识别约定：Renderer 或文件名必须以 `上`、`中`、`下`（也支持 `_上`、`_中`、`_下`）结尾；前面的名称自动作为套装 ID。不同套装不要求使用“人”或“久经沙场”等固定名称。

## 调用

```csharp
using Wasteland.Wardrobe.Editor;

string report = GenericWardrobeBatchProcessor.Process(
    new GenericWardrobeBatchProcessor.Request
    {
        inputFolderPath = "Assets/WardrobeInput",
        outputFolderPath = "Assets/WardrobeGenerated",
        configureImporters = true,
        strictHumanoid = true,
        importScale = 1.85f,
    });
```

## 输出

每套服装生成独立的 `Meshes` 和 `Prefabs` 目录，同时在输出根目录生成 Markdown 报告。相同输入重复执行会覆盖更新同名资源，不会生成带编号的副本。失败素材只进入报告，不会被运行时目录引用。

处理器会验证同一套装的上、中、下骨架签名一致，并验证不同套装是否属于同一换装骨架标准。

## 与运行时的边界

Editor服务只生成标准资产。`RuntimeWardrobeAssembler` 只读取标准资产，且不引用 Editor 程序集。生成完成后删除 Editor 代码，已有换装仍然可以运行。

## 1.85 缩放规则

- 主体骨架 FBX 与所有服装 FBX 必须统一以 `Scale Factor = 1.85` 导入。
- 生成 Prefab 的根节点保持 `(1,1,1)`。
- 运行时只进行骨骼映射、接缝焊接和网格合并，不再额外乘以 1.85。
- 修改旧素材的导入缩放后，必须重新运行批处理，不能继续使用 Scale 1 阶段生成的 RuntimeMesh 和 Prefab。
