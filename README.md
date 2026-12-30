<h1 align="center">SimpleZip · 简单压缩</h1>

<p align="center">
  <b>Windows 桌面压缩软件</b><br/>
  WPF .NET 原生实现 · 7-Zip 26.06 引擎 · 经典 + Win11 现代右键菜单 · 支持检查更新
</p>

<p align="center">
  <img alt="version" src="https://img.shields.io/badge/version-2026123006-4C9EFF?style=flat-square">
  <img alt=".NET / WPF" src="https://img.shields.io/badge/.NET%20%2F%20WPF-4.6.2-512BD4?style=flat-square&logo=dotnet&logoColor=white">
  <img alt="platform" src="https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0078D6?style=flat-square">
  <img alt="shell extension" src="https://img.shields.io/badge/shell%20extension-classic%20%2B%20Win11-0F766E?style=flat-square">
  <img alt="license" src="https://img.shields.io/badge/license-MIT-green?style=flat-square">
</p>

---

## 界面预览

<p align="center">
  <a href="docs/screenshots/07_glass_light.png"><img src="docs/screenshots/07_glass_light.png" height="300" alt="玻璃材质浅色界面"></a>
  &nbsp;&nbsp;
  <a href="docs/screenshots/07_glass_dark.png"><img src="docs/screenshots/07_glass_dark.png" height="300" alt="玻璃材质深色界面"></a>
</p>
<p align="center">
  <a href="docs/screenshots/06_compress_exclude_light.png"><img src="docs/screenshots/06_compress_exclude_light.png" height="230" alt="压缩排除规则浅色"></a>
  &nbsp;&nbsp;
  <a href="docs/screenshots/06_compress_exclude_dark.png"><img src="docs/screenshots/06_compress_exclude_dark.png" height="230" alt="压缩排除规则深色"></a>
</p>

---

## 功能特性

### 压缩与排除规则
- **多种格式**：支持 `7Z`、`ZIP`、`TAR`、`TAR.GZ`、`XZ`、`BZ2`
- **压缩选项**：压缩等级 0~9、更新方式（添加并替换 / 仅添加新文件）、线程数、7Z 字典与单词大小、AES-256 密码加密（7Z / ZIP）
- **排除规则**：同时支持树形勾选与通配 / 目录输入（如 `*.tmp`、`*.log`、`cache\*`、`node_modules\`），支持单条启用 / 禁用、全局开关、移除与清空
- **规则导入导出**：排除规则可导入 / 导出为 `.szex` JSON（带格式标识、版本号、总开关与规则状态），导入时校验并合并去重
- **7-Zip 参数映射**：启用规则映射为 7-Zip `-x!` 参数，支持中文、空格、引号转义与去重

### 解压与安全保护
- **解压到指定文件夹**：显示压缩包摘要，支持目标目录选择、覆盖策略（询问 / 覆盖全部 / 跳过已存在 / 自动重命名）、保留路径或无路径、解压密码、完成后打开目标文件夹
- **解压到当前文件夹确认**：顶层新增超过 5 个项目时弹出确认
- **压缩包炸弹保护**：解压后超过 20 GB，或超过 4 GB 且压缩比高于 100:1 时要求确认
- **路径兼容**：支持中文、空格、长路径及以反斜杠结尾的目录路径

### 进度与完成动作
- **真实进度**：读取 7-Zip `-bsp1` 输出，显示百分比、已处理 / 总量、速度、耗时、剩余时间与当前文件
- **任务控制**：支持暂停 / 继续与取消
- **完成后定位**：成功后自动关闭进度窗口，并在资源管理器中定位选中生成的压缩包、解压目录或首个新增条目；主窗口内操作完成后刷新列表并选中目标

### 资源管理器集成
- **经典菜单**：`7-zip.dll` 原生 Shell 扩展，提供“简单压缩”子菜单、`添加到压缩包...`、`添加到 <名称>.7z / .zip`、解压 / 测试项、`CRC SHA` 子菜单（CRC-32/64、XXH64、MD5、SHA-1/256/384/512、SHA3-256、BLAKE2sp、生成 `.sha256`）与“指定格式打开”二级菜单，父项与子项均带彩书图标
- **Win11 现代菜单**：独立 64 位 COM DLL `SimpleZipModernMenu.dll` + 稀疏 MSIX，**仅在 Win11（OS build ≥ 22000）注册**；一级只显示“简单压缩”分组，按选中项提供 5 个带图标命令：用简单压缩打开 / 解压到当前文件夹 / 解压到… / 添加到压缩包… / 压缩为 ZIP；Win11“显示更多选项”仍可使用经典菜单
- **Win10 兼容**：不注册现代菜单，右键只保留经典菜单；升级时若检测到历史 `SimpleZip.ModernMenu` 稀疏包会自动移除并清理证书信任
- **多选与关联**：多选文件 / 文件夹可压成一个包；驱动器根目录不显示右键菜单；关联 24 个扩展名：`7z`、`zip`、`rar`、`tar`、`gz`、`tgz`、`bz2`、`tbz`、`tbz2`、`xz`、`txz`、`cab`、`iso`、`wim`、`lzh`、`arj`、`cpio`、`deb`、`rpm`、`vhd`、`vhdx`、`dmg`、`msi`、`001`

### 界面与系统集成
- **WPF Fluent 2 界面**：自绘标题栏、菜单栏、大图标工具栏、导航 / 地址栏、详细信息文件列表与状态栏
- **浏览与导航**：支持文件夹与压缩包内部浏览、后退 / 前进 / 向上、地址栏跳转、双击压缩包进入、文件夹优先排序
- **主题与玻璃材质**：浅色 / 深色 / 跟随系统主题，玻璃（Windows 11 Mica / Acrylic、Windows 10 Acrylic）与纯色材质切换；不支持透明效果时自动降级
- **统一对话框**：所有提示框统一使用主题化 `MessageDialog`，不使用原生 `MessageBox`
- **文件关联管理**：设置中可查看生效关联数量，一键修复 / 重新注册或移除
- **运行日志**：统一写入 `%LOCALAPPDATA%\SimpleZip\logs\simplezip.log`，单文件上限 2 MB，保留当前与最近 2 份备份；日志覆盖启动、Shell 交接、7-Zip 参数与进度、更新、稀疏菜单与异常堆栈，命令行密码自动脱敏

### 设置与更新
- **设置导航**：外观、压缩默认项、解压默认、文件关联与右键菜单、检查更新、关于
- **帮助入口**：主菜单 `帮助 → 检查更新...` 直接打开设置窗口的“检查更新”页；`帮助 → 关于` 与设置页共用 `AboutPanel`
- **检查更新**：双源（Gitee / GitHub）、版本比较、安装包筛选、SHA-256 校验、下载进度与取消、安装并退出，详见下方说明

---

## 快速开始

系统要求：**Windows 10 / 11 x64**，需要 .NET Framework 4.6.2 或更高版本（Windows 10/11 系统自带）；写入文件关联与右键菜单需要管理员权限。

1. 运行安装包 `SimpleZip-Setup-2026123006.exe`，在 UAC 提示中确认后自动安装到 `C:\Program Files\SimpleZip`，流程为极简的 **UAC → 进度 → 完成**。
2. 安装器自动写入 24 个压缩包扩展名关联与 `7-zip.dll` 经典 Shell 扩展；在 Win11（build ≥ 22000）上额外导入自签名证书并注册稀疏 MSIX 现代菜单；Win10 跳过现代菜单并清理历史残留。
3. 安装器仅在 `7-zip.dll` 或 `SimpleZipModernMenu.dll` 内容变化时短暂停止并恢复资源管理器，不强制结束正在运行的 `SimpleZip.exe`；现代菜单注册与 NGen 预编译在后台异步执行。
4. 首次安装会写入默认主题 `HKCU\Software\SimpleZip\Theme = light`（已有设置不覆盖），并创建开始菜单快捷方式：简单压缩、修复压缩包关联与右键菜单、卸载。

也可以使用便携版 `SimpleZip-2026123006-win64.zip`：解压后运行 `SimpleZip.exe`；如需启用文件关联与右键菜单，以管理员身份执行一次：

```powershell
SimpleZip.exe --register-assoc
```

卸载可通过“设置 → 应用 → 已安装的应用 → 简单压缩”或开始菜单卸载快捷方式完成；卸载会清理 Win11 稀疏包与证书信任、24 个扩展名关联、经典 Shell 扩展与程序文件，并询问是否保留用户偏好。

---

## 检查更新

程序**不会在启动时自动检查**；只有进入“设置 → 检查更新”或点击“帮助 → 检查更新...”时才会后台请求，关闭设置窗口会取消请求并清理未完成的 `.part` 临时文件。

- **双更新源**：Gitee `id0911/SimpleZip` 与 GitHub `976112643/SimpleZip` 的 latest release API（HTTPS，TLS 1.2）
- **版本规则**：用户可见版本为 `YYYYMMDDNN`（10 位数字、当日序号两位补零，如 `2026123006`），解析为 `(year, month, day, seq)` 比较；兼容带 `v` 前缀以及旧格式 `YYYY.MM.DD.N`、`YYYYMMDD-N`，忽略旧 `26.06`；仅当远端版本严格大于当前版本才提示更新
- **资产筛选**：仅识别 `SimpleZip-Setup-*.exe` 与 `SHA256SUMS.txt`（忽略便携 zip）；下载地址必须为 https 且主机命中 GitHub / Gitee 资源白名单
- **下载与校验**：保存到 `%TEMP%\SimpleZip-Update\`，先写入 `.part` 再重命名，取消或失败自动清理；发行版提供 `SHA256SUMS.txt` 时校验安装包 SHA-256，不匹配会删除安装包并报错；无校验文件时明确提示未校验，仍可由用户确认后安装
- **界面状态**：尚未检查、检查中 / 取消、已是最新、发现新版本（来源、发行说明摘要、从 GitHub / Gitee 下载、打开发行版页、重新检查）、下载进度 / 取消、下载完成（校验结果、安装更新、打开所在文件夹、打开发行版页）、暂无发行版、错误重试
- **安装更新**：确认后启动已下载的安装程序并退出当前实例；关键步骤写入日志的 `[Update]` 标记
- **无 Release 时**：两个源均返回 404 时显示“暂无发行版”，仍可打开发行版页

---

## 命令行参数

| 参数 | 说明 |
| --- | --- |
| `SimpleZip.exe "<压缩包路径>"` / `"<文件夹路径>"` | 启动主窗口并打开目标 |
| `--register-assoc` | 注册 / 修复 24 个关联与经典 Shell 扩展（需管理员；追加 `--no-restart` 可由调用方恢复 Explorer） |
| `--register-shell` | 仅注册经典 Shell 扩展（需管理员） |
| `--unregister-assoc` | 移除关联与 Shell 扩展（需管理员） |
| `--assoc-status` | 查询已生效关联数量（退出码 0~24） |
| `--theme light\|dark\|system` | 设置默认主题 |
| `--update-self-test` | 无窗口运行更新模块纯逻辑自检（退出码 0 通过 / 1 失败） |
| `--update-live-test` | 只读请求 Gitee / GitHub latest release 并写入日志（失败不阻塞） |
| `--bench-settings` / `--self-test` | 开发 / 构建用离屏基准与组件自检 |

非管理员执行需要管理员权限的命令时，程序会自动请求 UAC 提权；取消或无法提权时会给出提示。

Shell 扩展还会向 `SimpleZip.exe` 传入兼容 7-Zip 的参数（`a` / `x` / `t` / `h` 及 `-i#` / `-ai#` 共享内存多选列表），用于多选压缩与批量解压 / 测试。

---

## 开发与构建

### 环境要求
- .NET SDK（目标框架 `net462`）与 `Microsoft.NETFramework.ReferenceAssemblies.net462`
- Inno Setup 6（`ISCC.exe`）
- MSVC（`vcvars64.bat`，用于编译 `SimpleZipModernMenu.dll`）与 Windows SDK（`MakeAppx` / `SignTool`，用于稀疏 MSIX）
- PowerShell 7（构建脚本）；发布脚本兼容 Windows PowerShell 5.1

### 构建与打包

```powershell
pwsh -File scripts\build.ps1              # 构建 WPF 程序、现代菜单 DLL、稀疏 MSIX、便携 zip、安装器与 SHA256SUMS
pwsh -File scripts\build.ps1 -NoInstaller # 不编译安装器
pwsh -File scripts\build.ps1 -SkipBuild   # 使用已有 Release 输出重新打包
```

产物位于 `release\`：

- `SimpleZip-Setup-YYYYMMDDNN.exe`：安装器（如 `SimpleZip-Setup-2026123006.exe`）
- `SimpleZip-YYYYMMDDNN-win64.zip`：便携版压缩包（如 `SimpleZip-2026123006-win64.zip`）
- `SHA256SUMS.txt`：安装目录文件与发布产物的 SHA-256 校验值

### 版本号规则

版本号采用 **`YYYYMMDDNN`**（10 位数字，当日序号两位补零，例如 `2026123006`），由 `release\version-state.json` 维护：同日再次打包递增（`2026123007`），次日重置为 `01`（`2026123101`）。

- 用户可见版本、`InformationalVersion`、关于页、安装器 `AppVersion` / 文本 `ProductVersion`、文件名、Git tag 与 README 统一使用 `2026123006` 这类 10 位格式
- 程序集 `FileVersion` / `AssemblyVersion`、安装器 `VersionInfoVersion`、稀疏 MSIX `Identity Version` 等必须四段数字的位置，由构建脚本自动派生为 `YYYY.MM.DD.N`（如 `2026.12.30.6`）
- 构建脚本同步写入 `src\SimpleZip\Version.props`、`install\version.iss`、`install\sparse\AppxManifest.xml`、`docs\Release-README.txt` 与 `release\SHA256SUMS.txt`
- `release\` 中历史版本产物会保留；从旧格式 `YYYY.MM.DD.N` 迁移到 `YYYYMMDDNN` 时沿用同一当日序号，不跳号

### 发布 Release

```powershell
# 查看将执行的步骤（不创建 tag、不联网）
pwsh -File scripts\publish-release.ps1 -DryRun

# 创建 / 校验本地 tag vYYYYMMDDNN（如 v2026123006），并发布 Gitee / GitHub Release
pwsh -File scripts\publish-release.ps1
```

常用参数：`-SkipGitHub`、`-SkipGitee`、`-SkipTag`、`-SkipPushTag`、`-Version YYYYMMDDNN`。

凭据仅从环境或 Git 凭据管理器读取，不落盘、不打印：

- **Gitee**：读取进程或用户级环境变量 `GITEE_TOKEN`（需要 `projects` 权限），调用 Gitee OpenAPI 创建 Release 并通过 `attach_files` 上传三个资产（附件上传的 `access_token` 放在 query string）
- **GitHub**：优先使用已登录的 `gh` CLI；否则读取 `GITHUB_TOKEN` / `GH_TOKEN`；若没有环境 token，则通过 `git credential fill` 从 Git 凭据管理器读取 `github.com` 凭据，使用 GitHub REST API 创建 / 更新 Release 并上传 `Setup`、便携 zip、`SHA256SUMS.txt`
- 缺少凭据时脚本只打印待执行命令，不报错、不阻塞构建

远端配置与推送示例（GitHub 推荐 SSH，也可使用 HTTPS `https://github.com/976112643/SimpleZip.git`）：

```powershell
git remote add gitee  git@gitee.com:id0911/SimpleZip.git
git remote add github git@github.com:976112643/SimpleZip.git
git push -u gitee master
git push gitee --tags
git push -u github master
git push github --tags
```

### 验证

```powershell
release\SimpleZip\SimpleZip.exe --update-self-test   # 更新模块纯逻辑自检
release\SimpleZip\SimpleZip.exe --bench-settings     # 设置页离屏基准自检
release\SimpleZip\SimpleZip.exe --self-test          # 无窗口组件自检
release\SimpleZip\SimpleZip.exe --update-live-test   # 只读检查两源 latest release（结果写入日志）
```

---

## 目录结构

```text
simplezip/
├── LICENSE                     # 本项目 MIT 开源协议
├── README.md                   # 本说明
├── assets/                     # 图标、中文语言文件、7-Zip 许可文本（License.txt）
├── 7zip/                       # 修改后的 7-Zip 26.06 源码（含 DOC/License.txt）
├── engine/                     # 7z.dll / 7z.exe / 7-zip.dll 等引擎与 Shell 扩展二进制
├── src/
│   ├── SimpleZip/              # WPF 主程序、设置窗口、AboutPanel、Services（含 UpdateService 等）
│   └── SimpleZipModernMenu/    # Win11 IExplorerCommand COM DLL（C++）
├── install/                    # Inno Setup 安装脚本、稀疏 MSIX 清单与打包脚本
├── scripts/                    # build.ps1、publish-release.ps1、modern-menu.ps1、build-sparse.ps1 等
├── docs/                       # Release-README 模板 / 渲染结果、截图
├── prototype/                  # 界面原型（HTML / PNG / CSS）
└── release/                    # 构建产物、便携展开目录、SHA256SUMS.txt、version-state.json
```

---

## 技术栈与实现

- **语言与界面**：C# / WPF（.NET Framework 4.6.2），Fluent 2 风格自绘界面与主题化对话框
- **压缩引擎**：7-Zip 26.06（`7z.dll` / `7z.exe`），通过 `-bsp1` 读取真实进度并映射排除规则为 `-x!`
- **右键菜单**：经典 `7-zip.dll` 原生 Shell 扩展；Win11 现代菜单为独立 64 位 C++ COM DLL `SimpleZipModernMenu.dll` + 稀疏 MSIX（`IExplorerCommand`）
- **系统集成**：文件关联与 Shell 扩展注册、自签名证书信任与稀疏包注册、资源管理器重载、主题与玻璃材质（DWM Mica / Acrylic 与 Win10 模糊降级）
- **更新模块**：`UpdateService` 使用 .NET 自带 `HttpClient`（TLS 1.2）与 `DataContractJsonSerializer`，无第三方依赖
- **构建与发布**：PowerShell 构建 / 发布脚本、Inno Setup 安装器、MakeAppx / SignTool 打包签名稀疏 MSIX

---

## 仓库与下载

- Gitee：[gitee.com/id0911/SimpleZip](https://gitee.com/id0911/SimpleZip) · [Releases](https://gitee.com/id0911/SimpleZip/releases)
- GitHub：[github.com/976112643/SimpleZip](https://github.com/976112643/SimpleZip) · [Releases](https://github.com/976112643/SimpleZip/releases)
- 当前版本：`2026123006`（tag `v2026123006`），可在 Releases 页面下载：
  - `SimpleZip-Setup-2026123006.exe`
  - `SimpleZip-2026123006-win64.zip`
  - `SHA256SUMS.txt`

程序内“设置 → 检查更新”或“帮助 → 检查更新...”也会从两个仓库查询新版本。

---

## 开源协议

本项目自有代码采用 [MIT License](LICENSE) 开源，Copyright (c) 2026 976112643；安装目录与便携包中同时附带 `LICENSE` 文件。

第三方组件保持各自原许可，**不适用 MIT**。其中 7-Zip 26.06 主要采用 GNU LGPL v2.1+，部分文件包含 unRAR license restriction、BSD 2-clause / BSD 3-clause 或 public domain，详见 [`assets/License.txt`](assets/License.txt) 与 [`7zip/DOC/License.txt`](7zip/DOC/License.txt)；修改后的 7-Zip 源码位于 `7zip/`，安装目录与便携包附带 `License.txt`。“简单压缩 / SimpleZip”为本项目名称，与原 7-Zip 作者无关。

---

## 第三方组件

- [7-Zip](https://www.7-zip.org/) 26.06 — 压缩 / 解压引擎与经典 Shell 扩展（GNU LGPL v2.1+，含 unRAR license restriction 等，详见 `License.txt`；修改后的源码在 `7zip/`）
- [.NET Framework 4.6.2](https://dotnet.microsoft.com/download/dotnet-framework) / WPF — Windows 桌面界面与运行时
- [Inno Setup](https://jrsoftware.org/isinfo.php) — Windows 安装包制作
- Microsoft Visual C++ 工具链与 Windows SDK（`MakeAppx` / `SignTool`） — 现代菜单 DLL 与稀疏 MSIX 的构建工具
