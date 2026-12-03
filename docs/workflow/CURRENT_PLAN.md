# DeskBox 版本执行计划（CURRENT_PLAN）

> 本文件由「架构与版本规划师」维护，供「项目调度 / 主开发 Agent」及代码审查子级执行与核对。
> 基线版本：`v0.9.1-beta`（未发现 `docs/workflow/EXECUTION_REPORT.md`，以当前工作区源码为准）

---

## 1. 目标版本号与核心目标

- **目标版本号**：`v0.9.2-beta`（`AssemblyVersion` / `FileVersion` 推进至 `0.9.2.0`）
- **核心目标**：
  1. 新增极简图形化设置窗口（`SettingsWindow`），沿用深色无边框毛玻璃风格，不引入第三方 UI 依赖。
  2. 支持自定义分类（新建、重命名显示名、改强调色、调整匹配优先级顺序、删除自定义分类）以及后缀（`Extensions`）与关键词（`Keywords`）配置。
  3. 支持忽略名单（`IgnoredNames`）可视化查看、增删与恢复默认。
  4. 支持常规开关（`AutoWatch`、`MoveFolders`、`LockLayout`、`开机自启`）在设置页集中管理并热生效。

---

## 2. 涉及修改/新增的源码文件清单

| 操作 | 文件路径 | 改动要点 |
| --- | --- | --- |
| **新增** | `Views/SettingsWindow.xaml` | 无边框深色毛玻璃设置窗口（`740x520`），包含双 Tab（「常规与忽略名单」「分类与规则」）、标题栏拖动与关闭按钮、底部「打开 config.json」「取消」「保存并应用」。 |
| **新增** | `Views/SettingsWindow.xaml.cs` | 独立编辑态 ViewModel（隔离内存 `_config` 布局状态）、字段校验与保存回调、色板选择、分类增删/上下移、输入规范化调用、`Esc` 关闭。 |
| **修改** | `Services/ConfigService.cs` | 1. 修正 `Load()` 中 `games` 分类无条件补回逻辑（仅在 `LayoutVersion < 3` 时迁移），防止用户删除后复活；保留至少一个 `IsFallback` 保底校验。<br>2. 新增 `ParseExtensions`、`ParseKeywords`、`ParseIgnoredNames` 输入规范化静态方法。<br>3. 新增 `GenerateUniqueFolderName` 与 `AssignNewCategoryPosition`（新建分类坐标错开偏移，避免重叠在 `(60, 60)`）。 |
| **修改** | `App.xaml.cs` | 1. `AppVersion` 更新为 `v0.9.2-beta`。<br>2. 托盘菜单新增「设置与分类规则...」入口。<br>3. 维护 `_settingsWindow` 单例引用，防止重复多开。<br>4. 实现保存回调：按 `Id` 回写常规开关、`IgnoredNames` 与 `Categories`（保留原有 `BoxWindow` 的坐标/折叠/排序状态），同步注册表开机自启，并调用 `ReloadConfiguration()` 热重载。 |
| **修改** | `Views/BoxWindow.xaml` & `Views/BoxWindow.xaml.cs` | （可选轻量增强）在 `BoxContextMenu` 底部新增「分类与设置...」菜单项，通过回调打开 `SettingsWindow`。 |
| **修改** | `DeskBox.csproj` | 将 `<Version>` 更新为 `0.9.2-beta`，`<AssemblyVersion>` 与 `<FileVersion>` 更新为 `0.9.2.0`。 |

> **克制范围声明**：本版本**不修改** `Models/AppConfig.cs` 持久化 Schema（保持 100% 向后兼容）；**不开放**在 UI 中修改 `RootFolder`（仅只读展示 +「打开目录」按钮）。

---

## 3. 关键数据结构与边界约束

### 3.1 数据结构（沿用 `Models/AppConfig.cs`）
- **`AppConfig`**：
  - 常规开关：`AutoWatch` (`bool`)、`MoveFolders` (`bool`)、`LockLayout` (`bool`)
  - 忽略名单：`IgnoredNames` (`List<string>`)
  - 分类集合：`Categories` (`List<CategoryConfig>`)
- **`CategoryConfig`**：
  - 规则字段：`Id` (`string`)、`Name` (`string`)、`FolderName` (`string`)、`Extensions` (`List<string>`)、`Keywords` (`List<string>`)、`IsFallback` (`bool`)、`IsFolderCategory` (`bool`)、`AccentColor` (`string`)
  - 布局字段（设置页只读保留，禁止覆盖）：`Left`、`Top`、`Width`、`Height`、`IsCollapsed`、`SortMode`

### 3.2 关键边界约束（代码审查重点核对）
1. **已有分类严禁修改 `FolderName`**：
   - 编辑已有分类名称时，仅更新 `Name`（UI 标题），不得重命名磁盘子目录或修改 `FolderName`，避免破坏 `history.json` 撤回路径或触发文件占用异常。
   - 新建分类时通过 `ConfigService.GenerateUniqueFolderName` 生成合法、不冲突的 `FolderName`。
2. **删除分类严禁删除磁盘文件**：
   - 系统特殊分类（`IsFallback == true` 或 `IsFolderCategory == true`）在 UI 上禁止删除。
   - 自定义分类删除时，仅从 `_config.Categories` 移除并关闭对应 `BoxWindow`，磁盘上的实体文件夹及内部文件必须完整保留。
3. **布局状态隔离与回写**：
   - `SettingsWindow` 不得直接引用并修改运行中的 `AppConfig` 实例，也不得在保存时整包替换 `_config`（防止覆盖打开设置页期间用户拖动/折叠 `BoxWindow` 产生的坐标与状态）。
   - 保存时必须按 `CategoryConfig.Id` 匹配回写，保留原有的 `Left/Top/Width/Height/IsCollapsed/SortMode/FolderName/IsFallback/IsFolderCategory`。
4. **窗口生命周期与层级**：
   - `SettingsWindow` 不得设置 `BoxWindow` 为 `Owner`（`ReloadConfiguration()` 会关闭所有 `BoxWindow`，会导致设置窗口被连带关闭），应使用 `WindowStartupLocation.CenterScreen`。
   - `SettingsWindow` 不得设置 `HWND_BOTTOM` 或 `WS_EX_TOOLWINDOW`，确保可正常置前与键盘输入。
5. **输入规范化**：
   - 扩展名输入（如 `pdf`、`*.PDF`、` .Pdf `）必须经 `ParseExtensions` 统一规范化为小写且带前导点（`.pdf`），并去重、过滤空项；否则 `OrganizerService.MatchCategory` 无法匹配。
   - 分类名称 `Name` 为空或纯空白时，保存前必须阻断并提示，禁止出现空标题收纳框。
   - `DeskBox.lnk`、`DeskBox.exe` 保留硬编码保护，即使用户清空 `IgnoredNames` 也不得被自动整理。
6. **无强制整理副作用**：
   - 保存设置后执行 `ReloadConfiguration()` 更新窗口与 `FileSystemWatcher`，**不得**在保存时自动强行调用 `OrganizeDesktopNow()`。

---

## 4. 可量化验收标准（供代码审查子级核对）

1. **入口与窗口交互**：
   - 托盘右键菜单存在「设置与分类规则...」，点击可打开 `SettingsWindow`。
   - 重复点击托盘菜单不会打开第二个 `SettingsWindow` 实例，而是激活已有窗口。
   - 按 `Esc` 或点击「取消」关闭窗口后，所有修改均不落盘、不改变当前 `BoxWindow` 状态，且主程序继续驻留托盘。
2. **常规设置与忽略名单**：
   - 在设置页切换 `AutoWatch`、`MoveFolders`、`LockLayout`、`开机自启` 并保存后，托盘菜单勾选状态、框体防拖拽行为及 `HKCU\...\Run\DeskBox` 注册表项与设置一致。
   - 向忽略名单添加某桌面文件名并保存，执行「立即整理桌面」后该文件留在桌面；从忽略名单移除曾经「移回桌面」的文件并保存，再次整理可正常归类。
3. **自定义分类与规则**：
   - **新建**：新建分类并输入无前导点后缀（如 `sln, csproj`）与关键词（如 `DeskBox`），保存后桌面立即出现对应标题与强调色的新 `BoxWindow`，`RootFolder` 下自动创建对应目录，且新框体不与现有框体完全重叠。
   - **编辑与排序**：修改分类 `Name`、强调色、后缀/关键词及列表顺序并保存，框体标题/色点立即更新，已有框体的位置、尺寸、折叠状态、排序方式保持不变；重启或重载后已删除的自定义分类（含 `games`）不会自动复活。
   - **删除**：选中 `IsFallback` 或 `IsFolderCategory` 分类时删除按钮处于禁用状态；删除自定义分类并保存后，对应 `BoxWindow` 关闭，磁盘对应文件夹及内部文件 100% 保留。
4. **构建与纯度检查**：
   - `dotnet build` 零错误、无新增编译警告。
   - `dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true` 发布成功，未引入 `System.Windows.Forms` 或第三方 NuGet 依赖。
