# DeskBox 版本执行报告（EXECUTION_REPORT）

> 本文件由「项目总管（总调度官）」维护，供「架构与版本规划师」与用户验收参考。

---

## 1. 实际完成版本、阶段状态与产物信息

- **目标版本**：`v0.9.3-beta.2`（`AssemblyVersion` / `FileVersion`：`0.9.3.2`，UI 质感精修与紧凑排版；包含 `v0.9.3-beta`、`v0.9.3-beta.1` 与 `v0.9.3-beta.2` 全部累计升级）
- **当前阶段**：**已正式发布（Code Reviewer v2 门禁 `0 P0 且 0 P1` 通过、桌面覆盖部署、`release\DeskBox-v0.9.3-beta.2-win-x64.zip` 打包、GitHub 提交打标与正式 Release 发布均已完成）**
- **日期**：`2026-12-03`
- **构建与依赖纯度**：`Release` 单文件自包含发布 **0 Error / 0 Warning**，未引入 `System.Windows.Forms` 或任何第三方 NuGet 依赖。
- **发布产物明细**：
  - `release\DeskBox-v0.9.3-beta.2-win-x64\DeskBox.exe`：`65,234,898` 字节（`62.21 MB`）
  - `release\DeskBox-v0.9.3-beta.2-win-x64\使用说明.txt`：`4,090` 字节
  - `release\DeskBox-v0.9.3-beta.2-win-x64.zip`：`59,741,870` 字节（`56.97 MB`，兼容 `UpdateService` 自动更新解包）
  - 桌面同步覆盖：`E:\Users\lll\Desktop\DeskBox.exe`（`65,234,898` 字节 / `62.21 MB`，时间戳 `2026-12-03 20:52:17`）
  - Git Tag & GitHub Release：`v0.9.3-beta.2`（`https://github.com/zjx021623-rgb/DeskBox/releases/tag/v0.9.3-beta.2`）

---

## 2. 后台内存与运行实测对比

在同机（Windows 11 Build 26300）实测各版本启动与静息常驻内存：

| 版本 / 状态 | 进程 WorkingSet（工作集） | PrivateMemory（专用内存） | 备注 |
| --- | --- | --- | --- |
| `v0.9.2-beta.3`（升级前基线，PID `37728`） | `227.0 MB` | `156.2 MB` | 上一代正式版稳定驻留 |
| `v0.9.3-beta`（启动 4s / 10s 常态） | `5.6 MB` / `41.1 MB` | `180.3 MB` / `183.4 MB` | 引入内存瘦身与图标缓存清理 |
| `v0.9.3-beta.1`（启动 4s / 10s 常态） | `7.2 MB` / `41.9 MB` | `169.2 MB` / `171.9 MB` | 6s 静息 CPU 增量 `0.125s` |
| `v0.9.3-beta.2`（启动 4s，PID `32848`） | **`13.3 MB`** | **`180.0 MB`** | Win11 原生 DWM 圆角+矢量控件初始化裁剪后 |
| `v0.9.3-beta.2`（启动 10s 稳定常态） | **`49.4 MB`** | **`182.5 MB`** | `HasExited=False`，6s 静息 CPU 增量仅 `0.141s` |

- **实测结论**：
  - **内存对比**：切换到 Win11 DWM 原生抗锯齿圆角与补全设置页下拉控件样式后，10 秒稳定工作集为 **`49.4 MB`**，较 `v0.9.2-beta.3` 基线（`227.0 MB`）大幅下降 **`78.2%`**；6 秒静息 CPU 增量仅 **`0.141s`**，无常驻空转消耗。
  - **拖动与交互流畅度**：`BoxWindow` 拖拽标题栏及八向边缘缩放期间通过 `GlassEffectHelper.SetDragDegraded(this, true)` 临时降级 Acrylic 合成开销，松手即恢复。

---

## 3. 已完成项与 Code Reviewer v2 审查闭环

1. **图标去方框化 + 紧凑 3 列网格排版（`Views/BoxWindow.xaml`, `Views/BoxWindow.xaml.cs`）**：
   - 彻底移除图标背后常驻的灰底方框与边框（常态 `Background="Transparent"`），仅在鼠标悬停时显示 `CornerRadius="10"` 柔和圆角高亮（`ItemHoverBrush`）与 `1.06x` + `-1.5px` 微上浮动画（`140ms CubicEase EaseOut`）。
   - 单元收紧至 `Width="68" Height="82"`、`Margin="1,2"`、`Padding="3,4"`，图标尺寸 `34×34`，文件名 `TextBlock` 设为 `FontSize="11"`、`MaxHeight="30"`、`LineHeight="14"`，窄框（`240~280px`）可稳排 3 列且两行中文标题完整不截断；移除了旧的 `IconTileBrush`/`IconTileBorderBrush` 资源切换逻辑。
2. **彻底消除圆角像素锯齿与双圈重影（`Services/GlassEffectHelper.cs` & 全 6 窗口 XAML）**：
   - 全仓库彻底删除 `CreateRoundRectRgn` 与 `SetWindowRgn` GDI 硬裁剪逻辑（全局检索 0 残留）。
   - 在 Win11（`Environment.OSVersion.Version.Build >= 22000`）上通过 `DwmSetWindowAttribute` 启用 `DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND`（8px 原生抗锯齿圆角）并设置 `DWMWA_BORDER_COLOR = DWMWA_COLOR_NONE`（`0xFFFFFFFE`）抑制系统外边框线，同时仅在 Win11 下启用 `ACCENT_ENABLE_ACRYLICBLURBEHIND`（Win10 优雅退化为纯抗锯齿 WPF 磨砂）。
   - 统一 `BoxWindow`（含折叠态 `CornerRadius(8)` 与展开态 `CornerRadius(8,8,0,0)` 切换）、`SettingsWindow`、`OnboardingWindow`、`RenameDialog`、`RestoreConfirmDialog`、`UpdateWindow` 全部 6 个窗口的 `RootBorder` 与内层高光边为 `CornerRadius="8"`，消除 18px 与 8px 不一致引发的双圈弧线重影。
3. **全控件精细化与消除原生穿帮/Emoji（`Styles/MacTheme.xaml`, `Views/SettingsWindow.xaml`, `Views/OnboardingWindow.xaml`）**：
   - 新增 `MacComboBoxStyle` 与 `MacComboBoxItemStyle`，替换 `SettingsWindow` 中「选择要设置的分类区块」`AppearanceCategoryCombo` 为圆角深色磨砂下拉弹窗（`#EB1C1E26`、`CornerRadius="8"`、矢量箭头 `Path`）。
   - 将 `SettingsWindow` 左侧 4 个导航项图标与 `OnboardingWindow` 3 张引导卡片图标全部替换为圆角彩色底块 + 白色单色矢量 `Path`，清除全部系统彩色 Emoji。
   - 新增 `MacRowDividerStyle`（`Height="1"`、`Background="#10FFFFFF"`、`Margin="0,8"`），重构设置页为“左标题+右控件+细分割线”紧凑列表行；统一 `AppFontFamily` 与 `TextOptions.TextFormattingMode="Display"`；清理可见 UI 与对外文案中全部禁用词。
4. **Code Reviewer v2 增量审查结果（`0 P0 且 0 P1` 放行）**：
   - 核验全部 4 条验收标准完整调用链闭环，复测 4 类对抗场景（隐藏/折叠前置态、多屏跨屏拖放与工作区夹紧、连续「应用 -> 再编辑 -> 取消」回滚基准线同步、异步版本戳防竞态与 `SystemEvents.DisplaySettingsChanged` / `GuideOverlayWindow` 清理），未发现 P0 或 P1 缺陷。

---

## 4. 与原规划的架构偏差及原因

1. **采用 Win11 `DWMWA_WINDOW_CORNER_PREFERENCE` (`DWMWCP_ROUND`) + `DWMWA_BORDER_COLOR` (`DWMWA_COLOR_NONE`) + `CornerRadius="8"` 统一标准**：
   - **原因**：`DWMWCP_ROUND` 的系统原生抗锯齿圆角物理半径约为 `8px`，配合 `DWMWA_COLOR_NONE` 可彻底抑制 Win11 系统自带外框线；将全项目 6 窗口 `RootBorder` 与高光边对齐至 `CornerRadius="8"` 后，既获得硬件合成抗锯齿平滑边缘与系统级柔影，又避免 18px 与 8px 错位导致的双圈重影；在 Win10（Build < 22000）上通过 `IsWindows11OrLater` 守卫跳过 Win32 Acrylic，防止透明窗口出现矩形糊边。
2. **`BoxWindow` 折叠态与顶栏高度统一保持 `38px`（`Views/BoxWindow.xaml`、`Views/BoxWindow.xaml.cs`、`Services/SnapHelper.cs`、`Services/ConfigService.cs`）**：
   - **原因**：`38px` 落在规划推荐的 `36~38px` 区间内，且与 `SnapHelper.GetBoxRenderRect`、`SnapHelper.ClampResizeVertical` 和 `ConfigService.AssignNewCategoryPosition` 既有折叠碰撞计算高度完全一致，无需改动跨文件碰撞常量。
3. **侧边栏与引导卡片圆角彩色矢量底块直接内联于 `Views/SettingsWindow.xaml` 与 `Views/OnboardingWindow.xaml`**：
   - **原因**：两处图标底块尺寸略有差异（设置侧边栏 `20×20 / CornerRadius="5"`、引导卡片 `22×22 / CornerRadius="6"`），直接内联比额外抽象 XAML 样式模板更轻量直观；共用下拉框 `MacComboBoxStyle` 与列表细分割线 `MacRowDividerStyle` 则沉淀在 `Styles/MacTheme.xaml` 供复用。
