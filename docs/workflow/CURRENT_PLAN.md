# DeskBox 版本执行计划（CURRENT_PLAN）

> 本文件由「架构与版本规划师」维护，供「项目调度 / 主开发 Agent」及代码审查子级执行与核对。
> 基线版本：`v0.9.2-beta.2`（已核对 `docs/workflow/EXECUTION_REPORT.md` 及当前工作区源码）

---

## 0. 调度执行原则（长期约定）

- **硬性必守（红线与结果）**：第 1 节「核心目标」、第 3 节「关键数据结构与边界约束」与第 4 节「可量化验收标准」为硬性约束，必须全部达标。
- **开放发挥（实现与细节）**：第 2 节「涉及修改/新增的源码文件清单」中的具体类/方法拆分与 UI 细节均为参考方案；「项目调度」与开发子级有权结合实战编码与自测情况自由优化（如采用更稳妥的 Win32 API、更优雅的结构或更顺手的交互），只需在 `docs/workflow/EXECUTION_REPORT.md` 的「架构偏差及原因」中如实记录即可。

---

## 1. 目标版本号与核心目标

- **目标版本号**：`v0.9.2-beta.3`（`AssemblyVersion` / `FileVersion` 推进至 `0.9.2.3`）
- **版本定位**：`v0.9.2` 缺陷更正与体验收口版本（不提前引入 `v0.9.3-beta` 的多屏热插拔自愈、热键录制与日志路径重构）。
- **核心目标**：
  1. **修复收纳及还原后应用/游戏图标消失（白纸）问题**：STA 图标提取 + `.url` `IconFile` 直读 + 跨盘 Shell 刷新通知 + 缓存可控与手动刷新。
  2. **补全「停用整理并一键全部还原到桌面」闭环**：追溯初始桌面位置并全量移回，先停监听防回吸，支持可选恢复系统图标、关闭自启与退出。
  3. **支持区块颜色与透明度自定义**：提供全局默认底色/透明度及单区块独立覆盖，支持预设色板与 `#RRGGBB` 自定义 Hex 输入，仅作用于背景 Alpha，保障图标文字清晰可读。
  4. **9.2 体验微调全量落地**：框体右键直接「重命名此板块」、开机自启路径自动校准、极细悬浮滚动条、托盘菜单去重瘦身、设置页「保存后立即整理一次桌面」可选开关。

---

## 2. 涉及修改/新增的源码文件清单

| 操作 | 文件路径 | 改动要点 |
| --- | --- | --- |
| **修改** | `Models/AppConfig.cs` | 1. `AppConfig` 新增全局外观默认值：`BoxBackgroundColor`（`string`，默认 `"#14151A"`）、`BoxOpacity`（`double`，默认 `0.78`）。<br>2. `CategoryConfig` 新增单区块可选覆盖：`BackgroundColor`（`string?`，默认 `null`）、`BackgroundOpacity`（`double?`，默认 `null`）。<br>*(反序列化缺失字段保持默认值，100% 向后兼容旧配置)* |
| **修改** | `Services/IconHelper.cs` | 1. 引入专用 `ApartmentState.STA` 单线程通道执行 Shell 图标提取，解决 `Task.Run` MTA 线程池下 `.url`/COM 图标处理器失败返回白纸问题。<br>2. 新增 `.url` INI 解析（读取 `IconFile=` / `IconIndex=`，支持 `Environment.ExpandEnvironmentVariables`），优先加载本地 `.ico` 或通过 `ExtractIconExW` 从 `.exe`/`.dll` 提取，避免盲目回退 `SHGFI_USEFILEATTRIBUTES` 白纸图标。<br>3. 禁止缓存 `null` 结果；为 `IconCache` 设置上限（如 512 条）并暴露 `ClearCache()` / `Invalidate(string path)`。 |
| **修改** | `Services/DesktopIconService.cs` | 新增 Shell 变更通知方法：`NotifyShellItemMoved(string? oldPath, string? newPath, bool isDirectory)`（`SHCNE_DELETE` / `SHCNE_CREATE` / `SHCNE_UPDATEDIR`）并公开 `RefreshDesktopShell()`（`SHCNE_ASSOCCHANGED` + DefView 刷新）。 |
| **修改** | `Services/OrganizerService.cs` | 1. `SafeMoveFile` 跨盘复制后保留 `CreationTimeUtc` 与 `LastWriteTimeUtc`；文件移动及批量完成后发送 Shell 通知；桌面监听触发整理前校验文件非空且未被写入锁定（防止 `.url` 未写完即被移动）。<br>2. 新增 `CountOrganizedItems()` 统计全部分类目录下当前已收纳可见条目总数。<br>3. 新增 `RestoreAllToDesktop(out int skippedCount)`：追溯 `history.json` 初始桌面位置 + 兜底扫描全部分类目录移回桌面（公共桌面无权限自动回退用户桌面），清理已还原历史并刷新桌面 Shell。 |
| **修改** | `Services/ConfigService.cs` | 新增颜色与透明度校验/规范化辅助方法：`NormalizeHexColor(string? input, string fallback)`（兼容 `#RGB`/`#RRGGBB`，无效返回兜底或 `null`）与 `ClampBoxOpacity(double opacity)`（限制 `0.25 ~ 0.98`）。 |
| **修改** | `Views/RenameDialog.xaml.cs` | 保留原有 `RenameDialog(DesktopItem item)` 构造，新增通用重载 `RenameDialog(string dialogTitle, string hint, string initialName)` 供板块重命名复用。 |
| **修改** | `Views/BoxWindow.xaml` & `Views/BoxWindow.xaml.cs` | 1. 接收/读取全局外观默认值，新增 `ApplyAppearance()`：按 `Category.BackgroundColor ?? config.BoxBackgroundColor` 与 `Category.BackgroundOpacity ?? config.BoxOpacity` 计算带 Alpha 的 `RootBorder.Background`、标题栏底色与边框色（**不修改 `Window.Opacity`**），并在高亮度浅色背景时自动切换深色前景色保证可读性。<br>2. `BoxContextMenu` 新增「重命名此板块」与「刷新图标」。<br>3. `ScrollViewer` 从 `Hidden` 改为定制极细半透明悬停滚动条（内容超出且鼠标移入框体时可见）。 |
| **修改** | `Views/SettingsWindow.xaml` & `Views/SettingsWindow.xaml.cs` | 1. 适当加宽/加高或加 `ScrollViewer`（如 `780×560`）避免控件拥挤。<br>2. Tab 1「常规与忽略名单」新增：「全局区块外观」卡片（预设底色 + `#RRGGBB` Hex 输入 + 透明度滑块与百分比显示）、底部「还原全部文件到桌面...」与「刷新图标缓存」按钮。<br>3. Tab 2「分类与规则」：强调色支持预设色板 + `#RRGGBB` Hex 输入；新增当前分类「区块底色与透明度」（支持「跟随全局」勾选或独立颜色/透明度滑块覆盖）。<br>4. 底部「保存并应用」左侧新增「保存后立即按新规则整理桌面」勾选框（默认不勾选），透传至 `SettingsSavePayload`。 |
| **修改** | `App.xaml.cs` | 1. `AppVersion` 更新为 `v0.9.2-beta.3`。<br>2. 启动时若 `IsStartupEnabled()` 为 true，检查注册表路径是否等于当前 `Environment.ProcessPath`，不一致则静默自愈更新。<br>3. 托盘菜单瘦身与新增：收起冗余的「编辑分类规则 (config.json)」（保留在设置页底部），新增「停用整理并还原桌面...」与「刷新图标缓存」；取消勾选「自动实时整理」且已收纳 > 0 时弹出引导气泡。<br>4. 新增 `HandleRestoreAllToDesktop()`：弹窗确认（可勾选同时恢复系统图标、关闭自启、还原后退出）→ **先停用 `AutoWatch` 并停止监听** → 调用 `RestoreAllToDesktop` → 按需恢复系统图标与自启 → 隐藏框体并提示结果。<br>5. 接入 `BoxWindow` 右键重命名板块回调与 `SettingsSavePayload.OrganizeAfterSave`（仅当用户显式勾选时执行一次 `OrganizeDesktopNow()`）。 |
| **修改** | `DeskBox.csproj` | `<Version>` 更新为 `0.9.2-beta.3`，`<AssemblyVersion>` 与 `<FileVersion>` 更新为 `0.9.2.3`。 |

---

## 3. 关键数据结构与边界约束

### 3.1 数据结构增量（`Models/AppConfig.cs`，向后兼容）
- **`AppConfig`**：
  - `BoxBackgroundColor` (`string`, 默认 `"#14151A"`): 全局区块背景 RGB Hex（不含 Alpha）。
  - `BoxOpacity` (`double`, 默认 `0.78`): 全局区块背景不透明度（合法范围 `0.25 ~ 0.98`）。
- **`CategoryConfig`**：
  - `BackgroundColor` (`string?`, 默认 `null`): 单区块独立背景 RGB Hex，为 `null`/空时继承 `AppConfig.BoxBackgroundColor`。
  - `BackgroundOpacity` (`double?`, 默认 `null`): 单区块独立背景不透明度，为 `null` 时继承 `AppConfig.BoxOpacity`。

### 3.2 关键边界约束（代码审查重点核对）
1. **颜色与透明度渲染边界（严防文字模糊/隐身）**：
   - **禁止设置 `BoxWindow.Opacity`**（会导致图标与文件名一并变淡），透明度只作用于 `RootBorder.Background`、标题栏和边框的 ARGB Alpha 通道。
   - 不透明度必须限制在 `0.25 ~ 0.98`（防止 `0.0` 导致窗口彻底透明无法点击选中）；Hex 输入非法时在保存前提示或回退默认值，不得因 `ColorConverter` 异常崩溃。
   - 当计算得到的底色相对亮度较高且不透明度较高时（如浅白/浅米色系），必须同步切换框内标题、文件名及空提示前景色为深色（如 `#18181B`），确保字迹清晰。
2. **图标提取线程与 `.url` 解析边界**：
   - Shell 图标提取（`.url`、`.lnk`、`.exe`）必须在 `ApartmentState.STA` 线程执行，禁止在 `Task.Run` MTA 线程池调用 `SHGetFileInfo`。
   - `.url` 的 `IconFile=` 解析须兼容环境变量、首尾引号、缺失路径及 `IconIndex`（`ExtractIconExW`）；提取失败平滑回退 `SHGetFileInfo`。
   - `IconHelper.IconCache` **严禁缓存 `null` 值**，并设容量上限（如 512 项）防长期内存膨胀。
3. **先停监听再还原（严防回吸）**：
   - 执行 `RestoreAllToDesktop` 前，**必须先置 `_config.AutoWatch = false` 并调用 `_organizer.StopWatching()`**，彻底停止桌面 `FileSystemWatcher` 后再移动文件回桌面。
4. **多跳追溯与公共桌面权限回退**：
   - 追溯 `history.json` 时，经历多次框间互拖的文件须沿链条追溯至**最早的初始桌面路径**；若原在公共桌面（`Public\Desktop`）写回权限不足失败，**必须自动回退还原到当前用户桌面（`_desktopPath`）**。
   - 超出 `history.json` 500 条上限的老文件或手动拖入文件也必须一并扫描移回 `_desktopPath`（使用 `GetUniqueEntryPath` 防重名覆盖）。
5. **被占用文件容错与跨盘 `.url` 保护**：
   - 被占用文件跳过并计数 `skippedCount`，完成后清晰提示用户，不中断其余文件还原；不删隐藏文件与空目录。
   - 跨盘复制后保留时间戳并发送 `SHChangeNotify`，批量操作结束调用一次 `RefreshDesktopShell()`；桌面监听做短时可读性探测，避免 `.url` 未写完即被移走。
6. **无未授权副作用与自启校准**：
   - `SettingsSavePayload.OrganizeAfterSave` 默认 `false`，仅在用户显式勾选时保存后触发一次 `OrganizeDesktopNow()`。
   - 开机自启校准仅在 `IsStartupEnabled()` 已为 `true` 且路径不同时静默更新为当前 `Environment.ProcessPath`，绝不擅自为未开启用户写入自启项。

---

## 4. 可量化验收标准（供代码审查子级核对）

1. **图标完整性与刷新**：
   - Steam `.url`、`.lnk`、`.exe` 跨盘收纳至 `我的文档\DeskBox\` 后，框内均显示真实图标无白纸；框体右键「刷新图标」及托盘/设置页「刷新图标缓存」重建生效；还原放回桌面后桌面图标完整显示。
2. **一键全部还原桌面闭环**：
   - 多批次整理、框间互拖、公共桌面混合场景下，点击「停用整理并还原桌面...」并确认后，所有未占用文件回到桌面，`AutoWatch` 关闭不回吸，可选的系统图标/自启/退出操作按预期执行，被占用文件准确提示跳过数；取消勾选「自动实时整理」且已收纳 > 0 时有引导气泡。
3. **区块颜色与透明度自定义**：
   - 设置页调整全局区块底色（含自定义 Hex）与透明度滑块并保存，所有未单独覆盖的框体立即生效且图标文字保持 100% 清晰不透明；切换到浅色底色时文字自动适配为深色可读。
   - 为单个分类设置独立底色与透明度保存后，仅该区块呈现独立外观，其余区块仍跟随全局；重新勾选「跟随全局」后恢复同步。
4. **9.2 体验微调项**：
   - 框体右键「重命名此板块」可弹出对话框直接改名并持久化；
   - 文件超出框体高度且鼠标悬停时可见极细滚动条，移出后恢复隐形；
   - 模拟将注册表 `Run\DeskBox` 改为旧路径并重启应用，启动后自动修正为当前 exe 路径（未开启自启时不新增项）；
   - 托盘菜单已移除冗余的 `config.json` 入口（设置页左下角仍保留）；
   - 设置页勾选「保存后立即按新规则整理桌面」并保存会立即整理一次，未勾选时不主动移动桌面文件。
5. **构建与纯度检查**：
   - `dotnet build` 零错误、无新增编译警告。
   - `dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true` 发布成功，未引入 `System.Windows.Forms` 或第三方 NuGet 依赖。
