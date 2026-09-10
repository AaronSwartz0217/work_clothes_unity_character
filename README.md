# Work Clothes Unity Character

面向 Unity 2022.3 LTS 的模块化角色换装系统。当前主线采用五个逻辑槽位、七个物理组件以及一套主体 Mixamo/Humanoid 骨架。

## 项目简介与完整教程

当前 DDDDD 主线的系统边界、输入规范、六组接缝协议、Blender 制作、FBX 导出、Unity 接入、C 键换装测试、32 组合验证、故障排查与新服装验收步骤，统一记录在：

- [DDDDD Mixamo 七组件换装系统：项目介绍与完整流程](Documentation/DDDDD_Mixamo七组件换装系统_项目介绍与完整流程.md)

新成员或需要接入新服装时，请先完整阅读该文档。历史“三段换装”“Scale Factor 1.85”“Wrist40”和固定公共模板说明仅用于回溯，不再作为当前 DDDDD 制作标准。

最近更新时间：`2026-09-10（Asia/Shanghai）`

## 当前正式版本

| 模块 | 版本 | 状态 |
|---|---:|---|
| Blender 切割与点数插件 | 2.0.1 | 已通过 Blender 3.6.23、14 部件结构验证 |
| Unity 接缝适配算法 | DDDDD BindPose 统一版 | Unity 真导入 14/14、Play Mode 32/32 通过 |
| 物理换装结构 | 七组件 | 当前主线 |

最近功能提交：

- `a6861bc`：DDDDD 完整绑骨模型索引迁移并导出七组件
- `2457568`：Unity 接缝循环偏移与反向匹配
- `48f12c8`：修复真实服装网格的接缝补点
- `f09fe4f`：新增只负责切割与点数的 Blender 插件

## 换装结构

界面使用五个逻辑槽位：

```text
头部 + 上衣 + 手套 + 裤子 + 鞋子
```

运行时使用七个物理组件：

```text
H  头部
T  上衣
GL 左手套
GR 右手套
P  裤子
SL 左鞋
SR 右鞋
```

接缝标准：

- 颈部：`Neck24`
- 腰部：`Waist72`
- 左右手腕：各 `Wrist64`
- 左右脚踝：各 `Ankle64`
- 接缝身份写入 UV2：X 为 Role，Y 为循环 ID
- FBX 导入缩放为 1，运行时根节点保持 `Vector3.one`

## Blender 与 Unity 的职责

Blender 插件只处理：

- 创建不影响源文件的工作副本
- 人工闭合环标记
- 沿接缝切割与组件分离
- 按最长边中点增加点数
- 保留原 UV、蒙皮和旧顶点位置
- 写入 `MODSEAM_ID` 并导出接缝 JSON

Unity 负责：

- 校验 Role/ID
- 修正接缝循环起点与正反绕向
- 骨骼及接缝坐标架定位
- 过渡带渐进变形和局部平滑
- 边界吸附以及法线、切线、权重同步
- 合并到主体 Mixamo 骨架
- 预览、正式应用和组合缓存

当前 Unity 端不会动态生成新的桥接三角面。它让两侧边界重合后合并为一个 `SkinnedMeshRenderer`，但两个组件仍保留各自的拓扑顶点。

## 关键目录

```text
Assets/CCCCC_FiveSlot/
    历史五槽位运行时与测试脚本，保留回溯

Assets/CCCCC_SevenSlot_Experiment/
    上一代七组件实验，保留回溯

Assets/DDDDD/
    当前两套真实服装、七组件运行时、C 键界面与测试场景

bl插件/源码与安装包/seam_cut_count_only/
    Blender 插件 2.0.1 源码与 DDDDD 自动验证工具

BlenderSamples/DDDDD_七组件五槽位_2026-09-10/
    本轮最终 Blender 处理文件

Documentation/
    算法、工作流及迁移文档

废弃unity插件/
    历史编辑器插件，仅供回溯
```

测试场景：

```text
Assets/DDDDD/Scenes/DDDDD_七组件五槽位换装测试.unity
```

进入 Play Mode 后按 `C` 打开换装面板。当前 DDDDD 场景使用和旧 CCCCC 物理实验相同的解耦交互：面板选择会调用正式算法构建右侧 T-Pose 预览，只有点击“应用到当前场景角色”才替换 `PlayerRoot/CharacterVisual`。测试地面对象不得删除，否则角色会掉落，影响换装验证。

## 当前 Unity 处理链

```text
七个组件输入
→ 映射到主体 Mixamo 骨架
→ 通过来源 BindPose 转换到主体目标 BindPose
→ 读取 UV2 Role/ID
→ 循环偏移与正反向匹配
→ 骨骼/接缝坐标架刚体定位
→ 接缝距离保护
→ 移动侧过渡带渐进处理
→ 两圈局部 Taubin 平滑
→ 边界位置、法线、切线和权重同步
→ 合并 SkinnedMeshRenderer
→ 验证 Animator、Avatar、骨骼和 BindPose
```

详细说明：

- [Unity 接缝循环匹配与适配 v1.1](Documentation/Unity接缝循环匹配与适配_v1.1.md)
- [Blender 与 Unity 职责边界](bl插件/文档/切割点数插件与Unity职责边界_v1.md)
- [更新日志](bl插件/更新日志.md)

## 验证状态

- Blender 3.6.23：14/14 七组件对象检查通过。
- 六组边界环均闭合；颈 24、腰 72、四肢接口各 64 点。
- Blender 源数据中的 UV2 Role/ID 连续且唯一，未蒙皮顶点与异常权重点均为 0。
- Unity 因 UV/法线/切线拆点而产生的同 ID 副本允许保留，但其局部位置必须在 `0.0001 m` 内重合；14 个真实导入 FBX 的最大拆点离散均为 `0.0 m`。
- 补点过程中旧顶点最大位移：`0.0`。
- Unity 实际运行：`11111`、`22222`、`12121`、`22212` 通过全身截图检查。
- 第二套模型已使用完整来源 BindPose → 目标 BindPose 转换，未再出现四肢拉长或坍塌。
- 统一骨架后的 24 种接缝配对均低于 0.12 m 保护阈值；离线检查与 Unity Play Mode 真构建均为 `32/32 PASS`。
- 搭配表规则 `WAIST_T1_P2` 已启用：初始上衣搭配久经沙场裤子时，运行时对 Pants 侧 Waist72 邻近两圈及接缝几何带执行最大 `10 mm` 径向内收；几何带会覆盖 UV/法线分裂形成的碎片网格岛和独立腰带配饰，接缝环保持锁定。
- 按 `C` 打开的换装界面会显示当前五位组合解析到的尺寸规则；除 `Top1 + Pants2` 外，当前所有组合均明确保持默认尺寸。
- 离线验证器已复现 Unity 的循环对应评分；24 种配对中 13 种满足“至少改善 15%”条件并重映射，其余保留人工 UV2 ID。
- Unity Editor 的 14 个输入 FBX 骨骼、BindPose、权重和 UV2 Role/ID 完整预检实测为 `14/14 PASS`。
- Unity2 未参与本轮修改。

真实 32 组合报告位于 `Assets/DDDDD/Validation/2026-09-10_DDDDD_32组合测试.tsv`。构建耗时为 `290–457 ms`，平均 `348.56 ms`；全部结果均为一个合并蒙皮、7 个 SubMesh、65 根骨骼和 65 个 BindPose。

## 更新与提交管理规则

每次功能更新必须同时修改更新说明，代码与报告在同一次提交中完成。更新报告至少包含：

1. 日期和具体时间，统一格式：`YYYY-MM-DD HH:mm（Asia/Shanghai）`。
2. 模块名称和版本号。
3. Git 提交编号；提交前可暂记为“本次提交”，推送后补充到下一次索引更新。
4. 新增、修改、删除内容。
5. 问题原因和修复策略。
6. 测试对象、测试方式和结果。
7. 已知限制及下一步工作。
8. 影响范围，明确 Blender、`My projec`、Unity2 和原始模型是否被修改。
9. 安装包、关键代码和测试报告路径。

提交前检查：

```text
确认工作区范围
→ 编译或运行对应回归测试
→ 检查旧资源没有被意外覆盖
→ 更新 README/更新日志
→ git diff --check
→ 提交
→ 使用指定 SSH 身份推送
→ 确认远端提交编号
```

禁止把 `Library`、`Temp`、`Logs`、自动生成缓存、无关插件或原始大型工程文件提交到仓库。

## 历史兼容

旧 Blender 插件、三段换装系统、迁移包和废弃 Unity 插件继续保留用于回溯，但不再作为当前主线。当前运行时换装不依赖 Unity FBX Exporter；只有需要在 Unity 编辑器内重新导出 FBX 时才需要安装该包。
