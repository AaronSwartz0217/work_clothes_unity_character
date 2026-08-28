# 七槽位换装验证报告（2026-08-28）

本目录集中保存本轮七槽位换装系统的人工说明与自动验证结果，便于在不打开 Unity 的情况下审阅。Unity 工程内的原始报告仍保留在 `Assets/CCCCC_SevenSlot_Experiment/Validation`，两处内容同步提交。

## 文档说明

- `真实运行时换装回环报告.md`：本轮完整验证结论，包含 32 种组合、缓存、分帧处理、动画和可见接缝检查。
- `七物理部件Unity实验报告.md`：重点搭配的骨骼、网格、材质及动态接缝数值报告。
- `七组件手脚位置追踪压力测试.md`：左右手、左右鞋独立位置追踪与混搭压力测试结果。
- `真实运行时换装循环报告.txt`：最新一次自动运行生成的简要机器可读结果。

## 对应实现

- 七槽位实验代码与场景：`Assets/CCCCC_SevenSlot_Experiment`
- 底层运行时装配器：`Assets/CCCCC_FiveSlot/Scripts/Runtime/FiveSlotRuntimeAssembler.cs`
- 组合缓存与应用入口：`Assets/CCCCC_FiveSlot/Scripts/Runtime/FiveSlotWardrobeProcessor.cs`

验证截图保存在 Unity 资源目录的 `Assets/CCCCC_SevenSlot_Experiment/Validation` 中，并随本次版本一起提交。
