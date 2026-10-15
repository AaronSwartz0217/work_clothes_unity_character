# DDDDD 可运行换装系统

这是已经处理完成、可直接迁移到 Unity 工程使用的纯运行包，不包含 Blender 插件、Editor 生成工具、历史测试截图或临时模型。

## 使用方法

1. 将整个 `DDDDD` 文件夹复制到目标 Unity 工程的 `Assets` 下。
2. 目标工程建议使用 Unity `2022.3.62f3c1`，并安装 URP 14。
3. 打开 `DDDDD/Scenes/DDDDD_七组件五槽位换装测试.unity`。
4. 进入 Play Mode，按 `C` 打开换装面板。
5. 面板支持男/女性别与头、上衣、手套、裤子、鞋子五个逻辑槽位；手套和鞋子内部仍由左右七个物理部件装配。

## 包含内容

- 男性：初始、久经沙场两套已处理七部件。
- 女性：女初始、女运动两套已处理七部件。
- 男女 PBR 材质和最终使用贴图。
- 运行时换装、接缝、预览、角色移动和俯视角相机脚本。
- 男女搭配修正表运行资产。
- Idle、Run Forward、Jumping 与 Animator Controller。
- 唯一测试场景及必要雾体积组件。

## 不包含内容

- Blender 插件或 Blender 源文件。
- Unity Editor 导出、场景生成、批量测试工具。
- Validation 截图、历史报告、临时检查 Prefab。
- CCCCC 旧换装系统。
- `Library`、`Temp`、`Logs`。

## 兼容说明

迁移包内从旧 CCCCC 提取的动作和雾组件已经改用 DDDDD 专属 GUID；雾组件类名也改为 `DDDDDTfogVolume`，因此可以导入仍保留 CCCCC 的项目，不会产生重复 GUID 或同名类冲突。

当前男性初始上衣右肩/右袖仍沿用正式原模型权重；此前效果不明确的实验权重版本没有混入本包。
