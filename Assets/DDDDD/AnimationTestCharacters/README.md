# DDDDD 男女带骨架动作测试角色

此目录包含两份固定装束角色，仅用于动作、状态机和 Humanoid 重定向测试，不包含换装界面或运行时换装处理器。

## 资源

- `Male/DDDDD_Male_11111_Rigged.prefab`：男性 `11111` 完整搭配。
- `Female/DDDDD_Female_11111_Rigged.prefab`：女性 `11111` 完整搭配。
- 同目录的 `*_Mesh.asset`：Prefab 使用的持久化合并蒙皮网格，请勿单独删除。

## 使用方法

1. 将对应 Prefab 直接拖入测试场景。
2. Prefab 已包含有效 Humanoid Avatar、Animator、完整 65 骨骼和一个合并后的 SkinnedMeshRenderer。
3. 测试其他动作时，可在 Animator 的 Controller 字段替换为目标 Animator Controller。
4. 动画资源的 Rig 建议设为 `Humanoid`；Avatar Definition 使用其自身 Avatar，播放时由 Unity Humanoid 系统重定向。
5. 不要删除 Prefab 内骨架，也不要把男、女 Prefab 的骨骼或 Avatar 交叉替换。

## 固定导出约束

- 不含换装处理器、换装 UI、预览逻辑或碰撞器。
- 每个角色只有一套完整骨架、一个合并蒙皮网格和原搭配材质。
- 根节点位置为 `(0, 0, 0)`，旋转为 `(0, 0, 0)`，缩放为 `(1, 1, 1)`。
- 重新生成入口：`Tools > DDDDD > Export Male And Female Rigged Test Characters`。
