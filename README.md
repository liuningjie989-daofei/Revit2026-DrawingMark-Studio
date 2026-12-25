# 出图标记助手 · DrawingMarkStudio (Revit 2026)

一款面向 **Autodesk Revit 2026** 的原生 C# (`.NET 8` + `WPF`) 出图标记自动化插件，集成管件坐标点批量放置、轴网区间自动编号、Survey Point 共享坐标回写与 45°/90° 无碰撞引线排布三大核心能力，采用极简留白的 OpenAI 风格中文界面。

## 核心功能

1. **点位与编号（管件坐标点放置 & 轴网区间排布）**
   - 自动识别当前视图或链接模型中的管道弯头（Elbow）、三通（Tee / LateralTee），支持预选、现场框选或链接拾取。
   - 使用 Revit `ExtensibleStorage` 记录点位与管件的关联来源，防重复放置，并支持 1mm 同平面坐标合并开关。
   - 支持 **只读检查 / 仅放置不编号 / 编号预览 / 写入编号** 四种模式，按字母轴 × 数字轴区间顺序（如 A–B 交 1–2 → A–B 交 2–3）自动写入 `P01, P02, P03...`。
2. **共享坐标回写（Survey Point E / N）**
   - 通过 `ActiveProjectLocation.GetTotalTransform().Inverse` 精准转换共享坐标（自动计入正北旋转角），无超大坐标精度警告。
   - 按 `POINT MARK` 自然排序，并自动适配目标参数存储类型（文字、长度、数值），一键写入 `POINT E` 与 `POINT N`。
3. **标记引线避让（45° / 90° 规范折线排布）**
   - 精准避让其他标记、文字注释、坡度箭头（`SpotDimension`）、尺寸数字、管件、管道中心线及可选链接柱墙。
   - 密集点位自动有界聚类、竖排齐平无交叉；紧距自动切换 90° L 型折线，杜绝锐角与微斜引线；极端拥挤点位输出复核清单。
4. **通用化设计**
   - 下拉列表自动加载当前项目所有按点放置的详图项目与常规注释族/类型，并支持 **「视图点选拾取」** 一键锁定目标族类型。
   - 所有参数名（`POINT MARK` / `POINT E` / `POINT N`）、单位与避让距离均可在界面中自由修改。

## 快速安装（Revit 2026）

1. 在本仓库右侧 **Actions**（或 **Releases**）中下载最新构建产物 `DrawingMarkStudio-Revit2026.zip` 并解压。
2. 双击运行 `Install_Revit2026.bat`（自动将 `DrawingMarkStudio.dll` 与 `DrawingMarkStudio.addin` 复制到 `%AppData%\Autodesk\Revit\Addins\2026\`）。
3. 重启 Revit 2026，在顶部功能区即可看到 **「出图标记」** 选项卡。

## 本地编译（开发者）

- 环境要求：Windows + `.NET 8 SDK`（无需本机安装 Revit 即可通过 NuGet 包 `Nice3point.Revit.Api.RevitAPI` 编译）。
```bash
dotnet build src/DrawingMarkStudio/DrawingMarkStudio.csproj -c Release
```
