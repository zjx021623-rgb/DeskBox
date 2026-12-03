# DeskBox 版本执行报告（EXECUTION_REPORT）

> 本文件由「项目总管（总调度官）」在每轮版本打包验收完成后维护，供「架构与版本规划师」作为下一版规划输入。

---

## 1. 实际完成版本与产物信息

- **完成版本**：`v0.9.2-beta.2`（含 `v0.9.2-beta` 全量交付、`v0.9.2-beta.1` 区块防碰撞热修复及 `v0.9.2-beta.2` GitHub Releases 在线自更新；`AssemblyVersion` / `FileVersion`：`0.9.2.2`）
- **发布日期**：`2026-12-03`
- **构建与依赖纯度**：`Release` 单文件自包含发布 `0 Error / 0 Warning`，未引入 `System.Windows.Forms` 或任何第三方 NuGet 依赖。
- **交付产物明细**：
  - `release\DeskBox-v0.9.2-beta.2-win-x64\DeskBox.exe`：`65,208,699` 字节（`62.19 MB`）
  - `release\DeskBox-v0.9.2-beta.2-win-x64\使用说明.txt`：`2,917` 字节
  - `release\DeskBox-v0.9.2-beta.2-win-x64.zip`：`59,714,513` 字节（`56.95 MB`）
  - 桌面同步覆盖：`E:\Users\lll\Desktop\DeskBox.exe`（`65,208,699` 字节）
  - （前序 `v0.9.2-beta` 与 `v0.9.2-beta.1` 产物仍保留在 `release\`）

---

## 2. 已完成项与未完成 / 延期项

### 已完成项（对照 `docs/workflow/CURRENT_PLAN.md` 100% 达成）
1. **极简图形化设置窗口（`Views/SettingsWindow.xaml` / `.cs`）**：
   - `740×520` 无边框深色毛玻璃双 Tab 设置窗（「常规与忽略名单」「分类与规则」），使用 `WindowStartupLocation.CenterScreen`，不设置 `BoxWindow` 为 `Owner`，不设置 `HWND_BOTTOM` / `WS_EX_TOOLWINDOW`，支持标题栏拖拽与 `Esc` 无副作用取消。
   - 维护 `_settingsWindow` 单例引用，托盘菜单与 `BoxWindow` 右键菜单均已接入入口。
2. **自定义分类与规则可视化编辑**：
   - 支持新建分类、编辑显示名称（非空/非空白校验）、10 色板强调色选择、后缀与关键词配置（`ParseExtensions` / `ParseKeywords` 规范化与去重）、上下调整匹配优先级、删除自定义分类。
   - 严格保护 `IsFallback` / `IsFolderCategory` 不可删除，已有分类 `FolderName` 只读不可改，删除自定义分类仅移除配置与窗口，磁盘文件 100% 保留。
   - 新建分类通过 `GenerateUniqueFolderName` 与 `AssignNewCategoryPosition` 错开排布避免重叠。
3. **忽略名单与常规开关管理**：
   - 可视化增删 `IgnoredNames` 并支持恢复默认（`DeskBox.lnk`、`DeskBox.exe` 始终受硬编码保护）。
   - 集中管理 `AutoWatch`、`MoveFolders`、`LockLayout`、`开机自启`，只读展示 `RootFolder` 并提供「打开目录」与「打开 config.json」快捷入口。
4. **热重载与状态隔离**：
   - 使用独立编辑态隔离内存 `_config`，保存时按 `CategoryConfig.Id` 匹配回写并保留 `Left`/`Top`/`Width`/`Height`/`IsCollapsed`/`SortMode`/`FolderName`/`IsFallback`/`IsFolderCategory`，同步自启注册表后调用 `ReloadConfiguration()`（不自动触发 `OrganizeDesktopNow()`）。
   - 修正 `ConfigService.Load()` 中 `games` 分类仅在 `LayoutVersion < 3` 时迁移补回，防止用户删除后复活，并保留 `EnsureFallbackCategory` 保底校验。

### 未完成 / 延期项
- **无**（本轮 `CURRENT_PLAN.md` 全部目标与验收项均已通过审查并交付）。

---

## 3. 与原规划的架构偏差及原因

- **无架构偏差**：严格遵循 `CURRENT_PLAN.md` 的克制范围声明——未修改 `Models/AppConfig.cs` 持久化 Schema（保持 100% 向后兼容），未开放 `RootFolder` 修改，未修改 `docs/workflow/CURRENT_PLAN.md`。

---

## 4. 遗留技术债与下一版（`v0.9.3-beta`）建议

1. **后台内存占用偏高优化（实测观察）**：
   - `v0.9.1-beta` 实测后台驻留内存约 `605 MB`（`WorkingSet`），主要受 7 个 `AllowsTransparency="True"` WPF 分层窗口与图标缓存影响；建议在 `v0.9.3-beta` 纳入内存剖析与优化（如限制图标解码尺寸、列表虚拟化、隐藏时释放渲染缓存等）。
2. **全局热键与全屏游戏（如 PUBG）冲突规避**：
   - 当前硬编码全局热键 `Alt+Space` 与部分游戏操作（如 PUBG 自由视角 `Alt` + 跳跃 `Space`）存在冲突风险，建议在后续版本增加「热键可配置 / 托盘暂停热键」或配合 `v0.9.4-beta` 游戏模式自动注销热键。
3. **数据目录路径收敛（为 `v1.0.0` 便携版铺路）**：
   - 当前 `Services/LogService.cs` 仍独立拼接 `%AppData%\DeskBox`，而其余服务读取 `ConfigService.AppDataDir`；建议后续统一收敛至公共路径解析，便于 `v1.0.0` 便携版切换至同级 `Data\` 目录。
