# Blender 接缝插件

## 当前正式版

四肢内部环切与分件使用：

```text
源码与安装包/seam_cut_count_only_v1.1.0.zip
```

当前源码目录：

```text
源码与安装包/seam_cut_count_only/
```

`seam_cut_count_only v1.1.0` 负责：

- 从活动网格上读取用户选中的真实闭合边，不依赖固定空间模板或辅助圆名称。
- 支持在完整网格内部先重拓扑再沿环分件。
- 在最长环边中点插点，并分别切开环两侧原邻面，不挤出、不随机加点。
- 保持旧顶点位置和 UV 主体不变。
- 手腕与脚踝默认 64 点，避免对当前 64 点轮廓进行破坏性降采样。

回归资料位于：

```text
文档/七组件/切割点数插件_v110_内部闭环回归测试.json
文档/七组件/test_cut_count_only_v110.py
```

`modular_seam_tool`、`seam_cut_count_only v1.0.x` 和 `seam_group_exchange` 全部保留用于历史回溯，不覆盖或删除。

权威七组件 `.blend` 文件体积较大，保留在本地测试目录，没有直接提交进 Git 仓库；仓库包含可安装插件、源码、Unity FBX 部件和完整验证报告。
