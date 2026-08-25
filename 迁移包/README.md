# 换装系统迁移包

这是独立的 Unity 迁移入口。仓库原有的 `bl插件`、`废弃unity插件`、`Assets` 和 `Releases` 均原样保留，没有被覆盖。

## 文件

- `换装系统_迁移包_20260825.unitypackage`
- SHA-256：`11AB8F8BA6507846325ABFAA8B89A078C7028661FFF89AADBDD1C96533E77EF0`

## 导入与运行

1. 在目标 Unity 项目中导入 UnityPackage，资源会进入 `Assets/CCCCC`。
2. 打开 `Assets/CCCCC/Scenes/换装测试_CCCCC.unity`。
3. 直接进入 Play Mode；该场景不依赖 `Init.unity`。
4. `C` 打开或关闭换装界面，`F1/F2/F3` 切换部位，`Enter` 应用组合。

## FBX Exporter 依赖

运行场景和换装功能不要求安装 Unity FBX Exporter。迁移包中的 Scale=1 FBX 导出脚本已改为可选依赖：未安装 `com.unity.formats.fbx` 时项目仍可编译和运行；只有主动重新生成 Scale=1 源 FBX 时才会提示安装。

## 版本

- 制作与验证环境：Unity `2022.3.62f3c1`
- 渲染管线：URP `14.0.12`
