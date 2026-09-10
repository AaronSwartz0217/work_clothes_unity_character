# DDDDD 搭配修正规则

当前版本包含两层数据：

- `DDDDD_服装搭配修正表_v1.xlsx`：人工查看和编辑的 Excel。
- `DDDDD_服装搭配修正表_v1.csv`：Unity Editor 导入源。

Unity 运行时通过 `DDDDDWardrobeAdjustmentTable` 按五位组合码解析规则。Editor 菜单 `Tools/DDDDD/导入服装搭配修正 CSV` 会把 CSV 转换为 `DDDDD_WardrobeAdjustmentTable.asset`。

规则中的 `FirstSlot` 是搭配参照部件，`SecondSlot` 是需要调整的部件；`FirstOutfit` 和 `SecondOutfit` 为 `0` 时表示通配任意套装。优先级更高的精确组合可以覆盖服装默认规则。

第一版已启用 `Top1 + Pants2`：初始上衣搭配久经沙场裤子时，裤腰径向内收 `10 mm`，影响 Waist72 邻近 `2` 圈，并补充处理接缝平面附近因 UV/法线分裂形成的碎片网格岛和腰带配饰。接缝环及其同位置重复点锁定不动。预览和正式应用调用同一算法。

规则只修改运行时生成的裤子网格副本，不修改 FBX。当前 `RadialInset` 只允许作用于 Pants；遇到尚未实现的动作会明确报错，不会静默忽略。

头部 Role 1 与上衣 Role 2 的 Neck24 属于基础组装协议，不由搭配表开关控制。最终合并时，两侧三角形索引会重定向到同一组 24 个顶点，实现网格索引层连接。
