# DeskBox 版本执行计划（CURRENT_PLAN）

> 本文件由「架构与版本规划师」维护，供「项目调度 / 主开发 Agent」及代码审查子级执行与核对。
> 基线版本：`v0.9.3-beta.1`（已核对 `docs/workflow/EXECUTION_REPORT.md` 及当前全部源码，用户已批准视觉精修方案）

---

## 0. 调度执行原则（长期约定）

- **硬性必守（红线与结果）**：第 1 节「核心目标」、第 3 节「关键数据结构与边界约束」与第 4 节「可量化验收标准」为硬性约束，必须全部达标。
- **开放发挥（实现与细节）**：第 2 节「涉及修改/新增的源码文件清单」中的具体类/方法拆分与 UI 细节均为参考方案；「项目调度」与开发子级有权结合实战编码与自测情况自由优化（如采用更稳妥的 Win32 API、更优雅的结构或更顺手的交互），只需在 `docs/workflow/EXECUTION_REPORT.md` 的「架构偏差及原因」中如实记录即可。

---

## 1. 目标版本号与核心目标

- **目标版本号**：`v0.9.3-beta.2`（`AssemblyVersion` / `FileVersion` 推进至 `0.9.3.2`；**本轮仍为本地试用交付，覆盖桌面 `E:\Users\lll\Desktop\DeskBox.exe`，暂不打包 `.zip`、暂不 `git push`、暂不发布 GitHub Release**）
- **版本定位**：彻底消除 `v0.9.3-beta.1` 的图标间距过大、图标常驻灰方框廉价感、GDI `SetWindowRgn` 圆角锯齿及设置页/弹窗原生控件穿帮，打磨出真正通透、紧凑、高级的桌面组件与设置中心质感。
- **核心目标**：
  1. **图标去方框化 + 紧凑网格排版**：彻底移除图标背后常驻的 `44×44` 灰底方框与边框，图标直接悬浮呼吸于磨砂玻璃上（仅 Hover 浮现柔和圆角选中态 + 微上浮缩放）；单元尺寸收紧至 `68×82`（图标 `34×34`、`Margin="1,2"`），在窄框内稳排 3 列且保持两行中文标题完整不截断。
  2. **彻底消除圆角锯齿与“剪纸贴纸感”**：移除造成像素锯齿的 GDI `SetWindowRgn` 硬裁剪，改用真正的抗锯齿圆角与柔和投影方案（在 Win11 上优先采用系统原生抗锯齿圆角/合成或协调圆角半径，绝不出现锯齿、矩形模糊外溢或双层圆弧重影）。
  3. **全控件精细化与消除穿帮**：
     - 补全 `MacComboBoxStyle` 替换设置页原生灰白下拉框；
     - 替换 `SettingsWindow` 侧边栏与 `OnboardingWindow` 卡片中的系统 Emoji 为圆角彩色底块 + 纤细单色矢量 `Path`；
     - 优化 `SettingsWindow` 为“左标题+右控件+细分割线”的紧凑列表行（List Row），柔化过亮的白线边框，统一 `Display` / `ClearType` 现代字体渲染栈；
     - 精修 `BoxWindow` 标题栏（去掉厚胶囊边框、紧凑高度 `36~38px`、柔化外框线）。

---

## 2. 涉及修改/新增的源码文件清单（参考架构）

| 操作 | 文件路径 | 改动要点（鼓励结合实战自主优化） |
| --- | --- | --- |
| **修改** | `Services/GlassEffectHelper.cs` | 弃用导致像素锯齿的 `CreateRoundRectRgn` / `SetWindowRgn` 硬裁剪；在 Win11 上切换为无锯齿原生圆角合成方案（如协调 `DWMWCP_ROUND` 匹配的圆角半径 + 系统阴影/Backdrop，或在自定义高透底色下优雅退化为抗锯齿 WPF 拟态玻璃 + 柔和投影），确保零锯齿、零双圈重影、零矩形糊边、拖动不掉帧。 |
| **修改** | `Styles/MacTheme.xaml` | 1. 统一设置清晰无衬线字体栈（`Segoe UI Variable, Microsoft YaHei UI`）与 `TextOptions.TextFormattingMode="Display"`。<br>2. 柔化全局边框与卡片线框对比度（`MacCardBgBrush` `#0DFFFFFF`、`MacCardBorderBrush` `#14FFFFFF`，按钮/文本框边框柔化至 `#1CFFFFFF`）。<br>3. 新增 `MacComboBoxStyle`（圆角玻璃触发器、矢量箭头与深色圆角下拉弹窗 `Popup`）及行内细分割线 `MacRowDividerStyle`、侧边栏圆角彩色图标徽章样式。 |
| **修改** | `Views/BoxWindow.xaml` & `Views/BoxWindow.xaml.cs` | 1. **去方框与紧凑排版**：移除 `IconTile` 常驻灰底与 `1px` 边框；图标单元收紧至 `Width="68" Height="82"`、`Margin="1,2"`、`Padding="3,4"`，图标 `34×34`，两行文本 `MaxHeight="30"`、`LineHeight="14"`；悬停时整个单元出现柔和圆角高亮（`CornerRadius="10"`）与 `1.06x` + `-1.5px` 微上浮。<br>2. **顶栏与外框精修**：高度微收至 `36~38px`，去除 `CountBadgeBorder` 厚胶囊外框改用轻量计数，外框线与圆角半径与 `GlassEffectHelper` 抗锯齿方案严格对齐（含折叠态胶囊）。<br>3. 清理 `BoxWindow.xaml.cs` 中不再使用的 `IconTileBrush`/`IconTileBorderBrush` 资源切换逻辑。 |
| **修改** | `Views/SettingsWindow.xaml` & `Views/SettingsWindow.xaml.cs` | 1. 左侧导航栏 `⚙`/`🗂`/`🎨`/`⌨` 替换为 `20×20` 圆角彩色底块 + 白色单色矢量 `Path` 图标。<br>2. 「常规与忽略」「外观与排版」「快捷键」卡片内部改用「左标题+右控件+1px `#10FFFFFF` 细分割线」列表行结构。<br>3. `AppearanceCategoryCombo` 套用 `MacComboBoxStyle`，彻底消除原生灰白下拉框。<br>4. 外观默认/预设保持通透耐看（如微调边框与前景层级），不破坏实时预览、「应用（不关闭）」与取消回滚逻辑。 |
| **修改** | `Views/OnboardingWindow.xaml` | 将 `📁`/`↩️`/`⌨️` 系统 Emoji 替换为与设置中心一致的圆角彩色徽章 + 单色矢量 `Path` 图标，同步柔化边框与字体渲染；同时严格遵守 `GEMINI.md` 对外文案口径（不出现 `mac`/`苹果` 等字样）。 |
| **修改** | `Views/RenameDialog.xaml`、`RestoreConfirmDialog.xaml`、`UpdateWindow.xaml` | 同步继承 `MacTheme.xaml` 柔化线框、现代字体渲染与抗锯齿圆角窗口策略，确保全项目 6 窗口视觉一致性。 |
| **修改** | `DeskBox.csproj` & `App.xaml.cs` | `<Version>` 推进至 `0.9.3-beta.2`，`<AssemblyVersion>` / `<FileVersion>` 推进至 `0.9.3.2`（`AppVersion = "v0.9.3-beta.2"`）。 |

---

## 3. 关键数据结构与边界约束

### 3.1 数据结构
- **无持久化 Schema 变更**：完全沿用 `v0.9.3-beta.1` 的 `Models/AppConfig.cs` 与 `config.json`（不破坏用户现有颜色、透明度、快捷键与分类布局）。

### 3.2 关键边界约束（代码审查重点核对）
1. **抗锯齿圆角与防重影红线（严防复现 `v0.9.3-beta.1` 历史缺陷）**：
   - 严禁继续使用 GDI `SetWindowRgn` 对大圆角做无抗锯齿像素硬裁剪；
   - 若在 Win11 上使用 `DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND`（约 8~10px 系统圆角），WPF `RootBorder` 与 `HeaderBorder` 的 `CornerRadius` 必须与之严密贴合，**绝对禁止出现 18px 大圆角外层套着 8px 系统圆弧的双圈重影**；
   - 若使用 `AllowsTransparency="True"` 搭配系统模糊，绝不允许模糊区域溢出到透明外层或形成矩形模糊框；拖动/缩放仍须丝滑不掉帧。
2. **图标紧凑密度与文案不截断**：
   - 图标单元（推荐 `68×82`）必须确保 2 行常见中英文文件/游戏名完整显示不被下半截削平；同时常态下图标背后绝不能再出现常驻方框底色或边框。
3. **深浅背景与原生控件一致性**：
   - 在「深空灰磨砂」「冰晶浅白磨砂」「午夜蓝玻璃」3 套预设及任意自定义颜色/透明度下，图标文字、标题栏计数、Hover 高亮、滚动条均须清晰可读。
   - 6 个可见窗口及 `SettingsWindow` 下拉框、右键菜单中不得残留任何 Windows 默认灰白原生控件或系统彩色 Emoji。
4. **动效、内存与功能零回归**：
   - 保留 `Alt+Space` 显隐防竞态、双击折叠防篡改 `_category.Height`、拖拽自由穿越与跨双屏拖动、多屏自动重排、热键自由录制、外观实时预览+「应用」+「取消回滚」、一键还原桌面及 Steam `.url` 图标提取；常态工作集内存维持低位（~`40-45 MB` 量级），`0 Error / 0 Warning`，无 WinForms 或第三方 NuGet 依赖。
   - **对外文案口径（`GEMINI.md`）**：界面可见文本与后续对外文档严禁出现 `mac`/`macOS`/`苹果` 字样。

---

## 4. 可量化验收标准（供代码审查子级核对）

1. **图标间距与去方框验收**：
   - 收纳框内图标常态下背后无任何方框与描边，仅鼠标悬停时显示柔和圆角高亮与微缩放；默认 `240~280px` 宽度收纳框一排可排下 3 列图标，相邻图标间距自然紧凑，两行中文名称显示完整无截断。
2. **圆角边缘与阴影验收**：
   - 观察所有 6 个窗口（含 `BoxWindow` 展开态与折叠胶囊态）四个圆角，边缘平滑抗锯齿、无毛刺锯齿、无双层圆弧重影、无矩形糊边外溢。
3. **设置页与全窗口精修验收**：
   - `SettingsWindow` 侧边栏与 `OnboardingWindow` 均采用矢量图标（无系统 Emoji）；「外观与排版」中的分类下拉框展开为统一深色圆角磨砂样式（无系统灰白穿帮）；卡片内采用细分割线列表行排版，无粗硬白框堆叠感。
4. **回归与构建验收**：
   - 全部核心功能（显隐/折叠动画防竞态、跨屏拖动、实时预览/应用/取消回滚、热键录制、一键还原、`.url` 图标）经 Code Reviewer v2 审计通过（`0 P0 且 0 P1`）；
   - 常态工作集内存保持在低位（实测记录进报告）；
   - `dotnet build` 与 Release 单文件发布 `0 Error / 0 Warning`，直接同步覆盖桌面 `E:\Users\lll\Desktop\DeskBox.exe` 供本地试用（本轮暂不压缩 `.zip`、不推 Git、不发 GitHub Release）。
