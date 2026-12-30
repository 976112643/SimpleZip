# 简单压缩（SimpleZip）

面向 Windows 10/11 x64 的压缩软件，采用 WPF（.NET Framework 4.6.2）原生界面，内置 7-Zip 26.06 引擎，并提供原生资源管理器右键菜单与 Win11 现代菜单。界面为 Windows 11 Fluent 2 风格、冷青强调色，默认简体中文，支持浅色 / 深色 / 跟随系统主题与玻璃（亚克力 / Mica）窗口材质。

> 当前构建版本：`2026123006`（由 `release\version-state.json` 生成，格式为 `YYYYMMDDNN`：10 位数字、当日序号两位补零，如 `2026123006`；安装器与便携包文件名随版本变化）。

## 预览

| 玻璃材质（浅色） | 玻璃材质（深色） |
| --- | --- |
| ![玻璃材质浅色](docs/screenshots/07_glass_light.png) | ![玻璃材质深色](docs/screenshots/07_glass_dark.png) |

| 压缩排除规则（浅色） | 压缩排除规则（深色） |
| --- | --- |
| ![压缩排除规则浅色](docs/screenshots/06_compress_exclude_light.png) | ![压缩排除规则深色](docs/screenshots/06_compress_exclude_dark.png) |

更多原型与静态页面位于 `prototype/`。

## 仓库与 Release

| 平台 | 仓库 | Releases |
| --- | --- | --- |
| Gitee | [id0911/SimpleZip](https://gitee.com/id0911/SimpleZip) | [Releases](https://gitee.com/id0911/SimpleZip/releases) |
| GitHub | [976112643/SimpleZip](https://github.com/976112643/SimpleZip) | [Releases](https://github.com/976112643/SimpleZip/releases) |

每个 Release 包含：

- `SimpleZip-Setup-YYYYMMDDNN.exe`：安装器（Inno Setup），如 `SimpleZip-Setup-2026123006.exe`
- `SimpleZip-YYYYMMDDNN-win64.zip`：便携版压缩包（解压即用），如 `SimpleZip-2026123006-win64.zip`
- `SHA256SUMS.txt`：产物与安装目录文件的 SHA-256 校验值

版本号格式为 `YYYYMMDDNN`（10 位数字，当日序号两位补零，例如 `2026123006`）；Git tag 为 `v2026123006`。程序集 `FileVersion`/`AssemblyVersion`、安装器 `VersionInfoVersion` 与稀疏 MSIX `Identity Version` 等必须四段数字的位置由构建脚本自动派生为 `YYYY.MM.DD.N`（如 `2026.12.30.6`）。

## 系统要求

- Windows 10 / Windows 11（x64）
- .NET Framework 4.6.2 或更高版本（Windows 10/11 自带，无需额外安装）
- 写入文件关联与资源管理器右键菜单需要管理员权限
- Win11 现代右键菜单仅在 **OS build ≥ 22000** 时注册（稀疏 MSIX + 自签名证书信任，安装器自动处理）；Windows 10 仅使用经典右键菜单，升级时若检测到历史 `SimpleZip.ModernMenu` 稀疏包会自动移除并清理证书信任

## 安装与卸载

### 安装

运行 `SimpleZip-Setup-YYYYMMDDNN.exe`，确认 UAC 后自动安装到 `C:\Program Files\SimpleZip`，流程为极简的 UAC → 进度 → 完成：

- 写入 24 个压缩包扩展名关联与 `7-zip.dll` 原生 Shell 扩展（HKLM 64 位），并清理 `HKCU\Software\Classes` 下旧的同名覆盖注册；
- 仅在 Win11 注册现代右键菜单：导入 `SimpleZipSparse.cer` 自签名证书信任并注册 `SimpleZipSparse.msix`（`AllowExternalContent` 指向安装目录）；Win10 跳过注册并清理历史残留；
- 仅当 `7-zip.dll` 或 `SimpleZipModernMenu.dll` 内容变化时短暂停止并恢复资源管理器，不强制结束正在运行的 `SimpleZip.exe`（使用 `restartreplace` 兜底）；
- 现代菜单注册与 NGen 预编译在后台异步执行，不阻塞安装完成页；安装日志中的 `Timing:` 记录各步骤耗时；
- 写入默认主题（`HKCU\Software\SimpleZip\Theme = light`，已有设置不覆盖），创建开始菜单快捷方式（简单压缩、修复压缩包关联与右键菜单、卸载）。

也可以使用便携版 `SimpleZip-YYYYMMDDNN-win64.zip`：解压后运行 `SimpleZip.exe`；如需文件关联与右键菜单，以管理员身份执行一次：

```powershell
SimpleZip.exe --register-assoc
```

### 卸载

通过“设置 → 应用 → 已安装的应用 → 简单压缩”或开始菜单卸载快捷方式卸载。卸载会清理 Win11 稀疏包与证书信任、24 个扩展名关联、经典 Shell 扩展注册与程序文件，并询问是否保留用户偏好（`HKCU\Software\SimpleZip` 下的主题、压缩/解压默认项等）。

## 主要功能

### 界面与浏览

- WPF 原生 Fluent 2 界面：自绘标题栏、菜单栏、大图标工具栏、导航/地址栏、详细信息文件列表与状态栏；
- 支持文件夹与压缩包内部浏览、后退/前进/向上、地址栏跳转、双击压缩包进入、文件夹优先排序；
- 浅色 / 深色 / 跟随系统主题，玻璃（Windows 11 Mica / Acrylic、Windows 10 Acrylic）与纯色材质切换；不支持透明效果时自动降级；
- 所有提示框统一使用主题化 `MessageDialog`，不使用原生 `MessageBox`。

### 压缩与排除规则

- 支持格式：`7Z`、`ZIP`、`TAR`、`TAR.GZ`、`XZ`、`BZ2`；
- 压缩等级 0~9、更新方式（添加并替换 / 仅添加新文件）、线程数、7Z 字典与单词大小、AES-256 密码加密（7Z / ZIP）；
- 排除规则同时支持树形勾选与通配/目录输入（如 `*.tmp`、`*.log`、`cache\*`、`node_modules\`），支持单条启用/禁用、全局开关与移除/清空；
- 排除规则可导入/导出为 `.szex` JSON（带格式标识、版本号、总开关与规则状态），导入时校验并合并去重；
- 启用规则映射为 7-Zip `-x!` 参数，支持中文、空格、引号转义与去重。

### 解压与安全保护

- 解压到指定文件夹：显示压缩包摘要、选择目标目录、覆盖策略（询问 / 覆盖全部 / 跳过已存在 / 自动重命名）、保留路径或无路径、解压密码、完成后打开目标文件夹；
- “解压到当前文件夹”在顶层新增超过 5 个项目时弹出确认；压缩包炸弹拦截保留（解压后超过 20 GB，或超过 4 GB 且压缩比高于 100:1 时确认）；
- 支持中文、空格、长路径及以反斜杠结尾的目录路径。

### 进度与完成动作

- 读取 7-Zip `-bsp1` 真实进度，显示百分比、已处理/总量、速度、耗时、剩余时间与当前文件；支持暂停/继续与取消；
- 成功后自动关闭进度窗口，并在资源管理器中定位选中生成的压缩包、解压目录或首个新增条目；主窗口内操作完成后刷新列表并选中目标。

### 资源管理器集成

- **经典菜单**：`7-zip.dll` 原生 Shell 扩展，提供“简单压缩”子菜单、`添加到压缩包...`、`添加到 <名称>.7z / .zip`、解压/测试项、`CRC SHA` 子菜单（CRC-32/64、XXH64、MD5、SHA-1/256/384/512、SHA3-256、BLAKE2sp、生成 `.sha256`）与“指定格式打开”二级菜单；父项与子项均带彩书图标；
- **Win11 现代菜单**：独立 64 位 COM DLL `SimpleZipModernMenu.dll` + 稀疏 MSIX，仅 Win11（build ≥ 22000）注册；一级只显示“简单压缩”分组，按选中项提供 5 个带图标命令：用简单压缩打开 / 解压到当前文件夹 / 解压到… / 添加到压缩包… / 压缩为 ZIP；Win11“显示更多选项”仍可使用经典菜单；
- Win10 不注册现代菜单，右键只保留经典菜单；多选文件/文件夹可压成一个包；驱动器根目录不显示右键菜单；
- 关联的 24 个扩展名：`7z`、`zip`、`rar`、`tar`、`gz`、`tgz`、`bz2`、`tbz`、`tbz2`、`xz`、`txz`、`cab`、`iso`、`wim`、`lzh`、`arj`、`cpio`、`deb`、`rpm`、`vhd`、`vhdx`、`dmg`、`msi`、`001`。

### 设置与关于

设置窗口左侧导航包含：外观、压缩默认项、解压默认、文件关联与右键菜单、检查更新、关于。

- 文件关联与右键菜单：查看生效关联数量，一键修复/重新注册（自动请求管理员权限）或移除；
- 检查更新：见下文；
- 关于：显示版本、引擎、框架、开源协议与日志路径，提供“打开日志目录”和“检查更新”入口（与“帮助 → 关于”共用 `AboutPanel`）；
- 主菜单 `帮助 → 检查更新...` 直接打开设置窗口的“检查更新”页。

## 检查更新说明

程序**不会在启动时自动检查**；只有进入“设置 → 检查更新”或点击“帮助 → 检查更新...”时才会在后台请求，关闭设置窗口会取消请求并清理未完成下载的 `.part` 文件。

- **双更新源**：Gitee `id0911/SimpleZip` 与 GitHub `976112643/SimpleZip` 的 latest release API（HTTPS，TLS 1.2，带 `User-Agent: SimpleZip/<当前版本>`）；
- **版本规则**：`YYYYMMDDNN`（10 位数字，如 `2026123006`）解析为 `(year, month, day, seq)` 四元组比较，兼容带 `v` 前缀以及旧格式 `YYYY.MM.DD.N`、`YYYYMMDD-N`，忽略旧 `26.06`；仅当远端版本严格大于当前版本才提示更新；同版本优先选择带安装包直链的候选；
- **资产筛选**：仅识别 `SimpleZip-Setup-*.exe` 与 `SHA256SUMS.txt`，忽略便携 zip；下载地址必须为 https 且主机命中 GitHub/Gitee 资源白名单；
- **下载与校验**：保存到 `%TEMP%\SimpleZip-Update\`，先写入 `.part` 再重命名，取消或失败自动清理；若存在 `SHA256SUMS.txt` 则校验 Setup 的 SHA256，不匹配会删除安装包并报错；无校验文件时明确提示未校验，但仍可由用户确认后安装；有文件体积下限保护；
- **界面状态**：尚未检查、检查中/取消、已是最新、发现新版本（来源、发行说明摘要、从 GitHub / Gitee 下载、打开发行版页、重新检查）、下载进度/取消、下载完成（校验结果、安装更新、打开所在文件夹、打开发行版页）、暂无发行版、错误重试；
- **安装更新**：确认后启动已下载的安装程序并退出当前实例；关键步骤写入日志的 `[Update]` 标记；
- 两个源均返回 404 时显示“暂无发行版”，仍可打开发行版页。

## 命令行参数

| 参数 | 说明 |
| --- | --- |
| `SimpleZip.exe "<压缩包路径>"` / `"<文件夹路径>"` | 启动主窗口并打开目标 |
| `--register-assoc` | 注册/修复 24 个关联与经典 Shell 扩展（需管理员；追加 `--no-restart` 可由调用方恢复 Explorer） |
| `--register-shell` | 仅注册经典 Shell 扩展（需管理员） |
| `--unregister-assoc` | 移除关联与 Shell 扩展（需管理员） |
| `--assoc-status` | 查询已生效关联数量（退出码 0~24） |
| `--theme light\|dark\|system` | 设置默认主题 |
| `--update-self-test` | 无窗口运行更新模块纯逻辑自检（退出码 0 通过 / 1 失败） |
| `--update-live-test` | 只读请求 Gitee/GitHub latest release 并写入日志（失败不阻塞） |
| `--bench-settings` / `--self-test` | 开发/构建用离屏基准与组件自检 |

非管理员执行需要管理员权限的命令时，程序会自动请求 UAC 提权；取消或无法提权时会给出提示。

Shell 扩展还会向 `SimpleZip.exe` 传入兼容 7-Zip 的参数（`a` / `x` / `t` / `h` 及 `-i#` / `-ai#` 共享内存多选列表），用于多选压缩与批量解压/测试。

## 从源码构建

### 环境要求

- .NET SDK（目标框架 `net462`）与 `Microsoft.NETFramework.ReferenceAssemblies.net462`
- Inno Setup 6（`ISCC.exe`）
- MSVC（`vcvars64.bat`，用于编译 `SimpleZipModernMenu.dll`）与 Windows SDK（`MakeAppx` / `SignTool`，用于稀疏 MSIX）
- PowerShell 7（构建脚本），兼容 Windows PowerShell 5.1 的发布脚本

### 构建与打包

```powershell
pwsh -File scripts\build.ps1              # 构建 WPF 程序、现代菜单 DLL、稀疏 MSIX、便携 zip、安装器与 SHA256SUMS
pwsh -File scripts\build.ps1 -NoInstaller # 不编译安装器
pwsh -File scripts\build.ps1 -SkipBuild   # 使用已有 Release 输出重新打包
```

版本号由 `release\version-state.json` 按 `YYYYMMDDNN` 自动递增（`yyyyMMdd` + 当日序号两位补零；同日 +1，次日重置为 01；例如 `2026123006` 之后同日为 `2026123007`，次日为 `2026123101`），并同步写入：

- `src\SimpleZip\Version.props`：`SimpleZipVersion` 为用户可见 10 位版本（`Version` / `InformationalVersion`），`SimpleZipFileVersion` 为派生四段版本 `YYYY.MM.DD.N`（`FileVersion` / `AssemblyVersion`）
- `install\version.iss`：`MyAppVersion` 为 10 位版本（安装器 `AppVersion` / `ProductVersion` 与输出文件名），`MyAppFileVersion` 为四段版本（`VersionInfoVersion`）
- `install\sparse\AppxManifest.xml`：稀疏 MSIX `Identity Version` 使用派生四段版本 `YYYY.MM.DD.N`
- `docs\Release-README.txt`：由 `docs\Release-README.template.txt` 渲染，显示 10 位版本
- `release\SHA256SUMS.txt`

历史 `version-state` 记录与 `release\` 中历史版本产物会保留，不会被构建脚本删除；从旧格式 `YYYY.MM.DD.N` 迁移到 `YYYYMMDDNN` 时沿用同一当日序号，不会跳号。

### 发布 Release

```powershell
# 查看将执行的步骤（不创建 tag、不联网）
pwsh -File scripts\publish-release.ps1 -DryRun

# 创建/校验本地 tag vYYYYMMDDNN（如 v2026123006），并发布 Gitee / GitHub Release
pwsh -File scripts\publish-release.ps1
```

常用参数：`-SkipGitHub`、`-SkipGitee`、`-SkipTag`、`-SkipPushTag`、`-Version YYYYMMDDNN`。

凭据仅从环境读取，不落盘、不打印：

- **Gitee**：读取 `GITEE_TOKEN`（进程环境变量，或用户级环境变量；需要 `projects` 权限），调用 Gitee OpenAPI 创建 Release 并通过 `attach_files` 上传三个资产（附件上传的 `access_token` 放在 query string）。
- **GitHub**：优先使用已登录的 `gh` CLI；否则读取 `GITHUB_TOKEN` / `GH_TOKEN`；若没有环境 token，则通过 `git credential fill` 从 Git 凭据管理器读取 `github.com` 凭据，使用 GitHub REST API 创建/更新 Release 并上传 `Setup`、便携 zip、`SHA256SUMS.txt`。只读 `git credential fill` 返回值不会打印或写入磁盘。
- 缺少凭据时脚本只打印待执行命令，不报错、不阻塞构建。

远端配置与推送示例（首次推送空仓库）：

```powershell
git remote add gitee  git@gitee.com:id0911/SimpleZip.git
git remote add github https://github.com/976112643/SimpleZip.git
git push -u gitee master
git push gitee --tags
git push -u github master
git push github --tags
```

## 目录结构

```text
.
├─ LICENSE                    本项目 MIT 开源协议
├─ README.md                  本说明
├─ assets/                    图标、中文语言文件、7-Zip 许可文本（License.txt）
├─ 7zip/                      修改后的 7-Zip 26.06 源码（含 DOC/License.txt）
├─ engine/                    7z.dll / 7z.exe / 7-zip.dll 等引擎与 Shell 扩展二进制
├─ src/
│  ├─ SimpleZip/              WPF 主程序、设置窗口、AboutPanel、Services（含 UpdateService 等）
│  └─ SimpleZipModernMenu/    Win11 IExplorerCommand COM DLL（C++）
├─ install/                   Inno Setup 安装脚本、稀疏 MSIX 清单与打包脚本
├─ scripts/                   build.ps1、publish-release.ps1、modern-menu.ps1、build-sparse.ps1 等
├─ docs/                      Release-README 模板/渲染结果、截图
├─ prototype/                 界面原型（HTML/PNG/CSS）
└─ release/                   构建产物、便携展开目录、SHA256SUMS.txt、version-state.json
```

## 运行日志

日志统一写入 `%LOCALAPPDATA%\SimpleZip\logs\simplezip.log`，单文件上限 2 MB，保留当前与最近 2 份备份。记录启动环境、Shell 共享内存与事件交接、确认框选择、7-Zip 参数/退出码/进度、更新检查与下载（`[Update]`）、稀疏菜单处理（`[SparseMenu]`）以及异常完整堆栈；命令行密码参数自动脱敏。可在“设置 → 关于”中点击“打开日志目录”。

## 开源协议

本项目采用 **MIT License**（项目自有代码：WPF 界面、安装器、脚本、`SimpleZipModernMenu` 等），Copyright (c) 2026 976112643，完整文本见根目录 [`LICENSE`](LICENSE)；安装目录与便携包中同时附带 `LICENSE` 文件。

第三方组件保持各自原许可，**不适用 MIT**：

- **7-Zip 26.06**（`7z.dll`、`7z.exe`、`7-zip.dll` 及 `7zip/` 源码）：主要采用 **GNU LGPL v2.1+**；其中部分文件包含 **unRAR license restriction**、BSD 2-clause / BSD 3-clause 或 public domain（详见 [`assets/License.txt`](assets/License.txt) 与 [`7zip/DOC/License.txt`](7zip/DOC/License.txt)）。修改后的 7-Zip 源码位于本仓库 `7zip/` 目录；安装目录与便携包中附带 `License.txt`。7-Zip Copyright (C) 1999-2026 Igor Pavlov。
- “简单压缩 / SimpleZip”为本项目名称，与原 7-Zip 作者无关。
