# DeskBox v0.10.0 执行计划（CURRENT_PLAN）

> 本文件是 **Gemini（规划与代码审查）** 与 **反重力（代码编写与构建执行）** 的共享任务交接板。
> 当前版本：`v0.10.0`（极简瘦身与 Win11 系统级体验重构版）
> **执行原则**：本轮为阶段 5（4 套自适应双屏布局模板 + 27寸 4K 168% 非整数 DPI 锐利度适配），完成后覆盖更新桌面 `DeskBox.exe` 供实测；**仍暂不 `git commit` / `git push` / 打包 `.zip` / 发 GitHub Release**。

## 总体路线图

- [x] **阶段 1**：彻底修复盒子盖顶 + 双桌面自动整理与跨盘回滚
- [x] **阶段 2**：`Win+D` 系统级桌面宿主绑定 + 全屏游戏自动休眠 + 内存/网络栈/图标瘦身 + 防切分辨率重置布局 + 自动整理防重 + `RefreshItems` 防崩
- [x] **阶段 3**：死代码与旧迁移清理 + 托盘 15 项收拢为 7 主项 +「更多工具」子菜单
- [x] **阶段 4**：`BoxWindow` 初版极简改造 + 图标视觉树瘦身 + 统一升至 `v0.10.0`
- [x] **阶段 4.5**：全应用 6 窗口 Win11 原生 Fluent 极简视觉与微动效精修
- [x] **阶段 5**：内置 4 套双屏自适应布局模板（按文件数加权配高 + 一键切换实时预览）+ 27寸 4K 168% 非整数 DPI 像素锐利度适配（全部完成，进入 v0.10.0 发版收尾）

## 【当前阶段】阶段 5：4 套双屏自适应布局模板 + 4K 非整数 DPI 适配

### 1. 涉及文件（仅阅读和修改以下范围，严禁全仓扫描）

- `Services/LayoutTemplateService.cs`（新建：集中实现 4 套双屏/单屏自适应布局模板算法）
- `Services/SnapHelper.cs`（仅读取或复用多屏 `WorkArea` 逻辑，按需补充获取主屏/副屏逻辑工作区辅助方法）
- `Views/BoxWindow.xaml` & `Views/SettingsWindow.xaml` & `Views/SettingsWindow.xaml.cs`（启用 `UseLayoutRounding`/`SnapsToDevicePixels` 适配 4K 168% 缩放；在设置页「外观与排版」顶部接入 4 个极简模板切换按钮并支持实时预览与取消回滚）
- `App.xaml.cs`（接入模板切换回调，并在托盘「更多工具」子菜单中增加「切换布局模板」入口）

### 2. 具体改动要求

1. **新建 `Services/LayoutTemplateService.cs`，实现 4 套自适应布局模板**
   - **通用几何规则**：
     - 严格基于各显示器 WPF 逻辑 `WorkArea`（扣掉任务栏）按比例计算，适配用户主屏 **27寸 4K（3840×2160 @ 168% 缩放，逻辑空间约 `2286×1240`）+ 副屏** 以及任意常见 16:9 / 21:9 分辨率；
     - 统一 `20px` 外边距、`12px` 盒间间隙，所有坐标/宽高做 `Math.Round` 整数取整；
     - **全部展开（`IsCollapsed = false`）且按各分类当前文件数加权分配同列高度**（调用 `Func<CategoryConfig, int> countProvider`，单框最小高度兜底 `150px`），确保同一列严格等宽、顶齐、底齐；
     - **单屏兜底**：若当前仅检测到 1 块屏幕，双屏模板自动平滑回落到主屏排布，绝不将盒子放到屏幕外。
   - **4 套模板定义**：
     1. **`dual_split`（双屏动静分离｜主推）**：主屏左侧 2 列放高频 3 区（第 1 列：软件与快捷方式 + 文件夹；第 2 列：游戏与娱乐，或按实际分类动态映射），列宽按 `72px` 图标单元整倍优化（3～4 列不留半截空白），**主屏右侧留出 ≥55% 完整展示壁纸主体**；副屏左侧 2 列放其余资料区（图片大框 + 文档/压缩包/其他按文件数加权配高）。
     2. **`frame_center`（主屏左右画框）**：主屏左侧放软件+文件夹，主屏右侧放游戏+图片，**主屏正中留出约 40% 黄金视觉中心**；副屏一侧纵向齐排文档/压缩包/其他 3 区。
     3. **`left_wing`（主屏左翼三列）**：全部 7 区按 3 列齐整收在主屏左半边（每列严格顶底齐平、按量配高），主屏右侧留白、**副屏完全留空**给浏览器/文档窗口。
     4. **`dual_panorama`（双屏大屏全景）**：主屏加宽列宽（适配 4～5 列图标减少滚动）铺开高频 3 区；副屏按 2×2 均衡大网格展开其余 4 区。

2. **4K 168% 非整数 DPI 锐利度适配**
   - 在 `Views/BoxWindow.xaml` 与 `Views/SettingsWindow.xaml` 根窗口显式启用 `UseLayoutRounding="True"` 与 `SnapsToDevicePixels="True"`，确保 168% 非整数缩放下 `1px` 微光边框与图标边缘清晰锐利、不发虚。

3. **一键切换入口（实时预览 + 取消回滚）**
   - 在 `Views/SettingsWindow.xaml`「外观与排版」顶部新增一组与当前 Win11 Fluent 极简风一致的 **4 个布局模板按钮**（含简短副标题说明）。
   - 点击任意模板立即实时预览桌面效果；点「应用」持久化保存，点「取消」能无损回滚到打开设置页前的原布局（复用现有 `SettingsBaselineSnapshot` 机制）。
   - 在 `App.xaml.cs` 托盘「更多工具」子菜单增加「切换布局模板 ▸」二级子菜单，点击后直接应用并保存配置。

### 3. 底线与止损

- 保持纯 `.NET 6 WPF + Win32` 零多余依赖；不破坏 `config.json` 兼容性、`Win+D` 桌面层绑定与全屏游戏休眠。
- 同一报错连续尝试 **2 轮**未解决立刻停止并回传报错与 `git diff`。
- **本阶段完成后仍暂不 `git commit` / `git push` / 打包 `.zip` / 发 GitHub Release**。

### 4. 验收标准

- `dotnet build -c Release` 与单文件 `dotnet publish` 均 `0 Error / 0 Warning`；
- 覆盖更新 `E:\Users\lll\Desktop\DeskBox.exe` 并重启运行；
- 将极简改动结果写入下方「阶段 5 回执」。

## 执行回执区（反重力完成后填写，保持极简）

### 阶段 4.5 回执（已审查通过）
- **状态**：已完成
- **结果**：全应用 6 窗口统一 Win11 Fluent 原生极简风、主盒子事件驱动滚动细线与 130–160ms 防竞态微动效、`GuideOverlayWindow` 柔化、版本 `v0.10.0`，`0 Error / 0 Warning`。

### 阶段 5 回执
- **状态**：已完成（待实测与审查）
- **修改/新增文件**：`Services/LayoutTemplateService.cs`（新增）、`Services/SnapHelper.cs`、`Views/BoxWindow.xaml`、`Views/SettingsWindow.xaml`、`Views/SettingsWindow.xaml.cs`、`App.xaml.cs`
- **关键改动（3～5 条以内）**：
  1. 在 `SnapHelper` 新增 `GetPrimaryAndSecondaryWorkAreasDip`，结合 `MONITORINFOF_PRIMARY` 与 `SystemParameters.WorkArea` 精确换算主/副屏 WPF 逻辑工作区（兼容 4K 168% 非整数缩放与负坐标副屏）。
  2. 新建 `LayoutTemplateService`，实现 `dual_split`、`frame_center`、`left_wing`、`dual_panorama` 4 套自适应模板：统一 `20px` 外边距、`12px` 间隙、整数坐标、`IsCollapsed = false`、按 `72px` 图标单元整倍优化列宽、按分类文件数加权配高（底线 `150px`、同列严格等宽顶底齐平）及单屏兜底。
  3. 在 `BoxWindow.xaml` 与 `SettingsWindow.xaml` 根窗口显式开启 `UseLayoutRounding="True"` 与 `SnapsToDevicePixels="True"`，提升 4K 168% 非整数 DPI 下的边框与图标锐利度。
  4. 在设置页「外观与排版」顶部加入 4 个 Fluent 布局模板实时预览按钮（含选中高亮、复用 `SettingsBaselineSnapshot` 支持取消无损回滚与应用后基线更新），并在托盘「更多工具」新增「切换布局模板」二级子菜单直切保存。
- **编译与桌面 exe 更新结果**：`dotnet build -c Release` 与单文件 `dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true` 均 `0 Error / 0 Warning`；已覆盖更新 `E:\Users\lll\Desktop\DeskBox.exe` 并重启运行（常驻内存约 `8.6 MB`）。
- **偏差或待审查点（如有）**：为确保设置页 `560px` 高度内完整展示不拥挤，将原左侧「屏幕排版」独立卡片中的重排按钮整合为顶部「一键布局模板」卡片右上角的「默认重排」按钮，功能与实时预览回滚行为完全保留；暂未执行 Git 提交或发版。
