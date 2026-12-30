# 简单压缩（SimpleZip）

面向 Windows 10/11 x64 的压缩软件，WPF（.NET Framework 4.6.2）原生界面，
内置 7-Zip 26.06 引擎与原生资源管理器 Shell 扩展（`7-zip.dll`），并通过独立 64 位 `SimpleZipModernMenu.dll` + 稀疏 MSIX 提供 Win11 现代右键菜单。
界面采用 Win11 Fluent 2 风格与冷青强调色，默认简体中文，支持浅色、深色与跟随系统主题，压缩包使用默认图标。

## 交付产物

`release/` 目录：

| 文件 | 说明 |
| --- | --- |
| `SimpleZip-Setup-2026.12.30.4.exe` | 安装器（Inno Setup，安装即用） |
| `SimpleZip-2026.12.30.4-win64.zip` | 便携版压缩包（解压即用） |
| `SimpleZip/` | 便携版展开目录（安装器暂存内容） |
| `SHA256SUMS.txt` | 以上产物与各发布文件的 SHA-256 校验值 |

版本号采用 `YYYY.MM.DD.N`（例如今天第一版 `2026.12.30.1`，同日再次打包递增为 `.2`，次日重置为 `.1`）。
`scripts\build.ps1` 读取 `release\version-state.json` 计算版本并回写历史，同步写入 WPF 程序集/关于页、
Inno Setup、稀疏 MSIX `Identity Version`、安装包/便携包文件名与本说明；历史 release 产物不会被删除。

安装器使用极简流程：双击 → UAC → 进度 → 完成（无许可页、目录选择页、开始菜单组页、
选项页、欢迎页、就绪页、占用提示页与完成页），固定安装到 `C:\Program Files\SimpleZip`。安装时自动：
- 写入 24 个压缩包扩展名关联与 `7-zip.dll` 原生 Shell 扩展（HKLM 64 位，经典菜单保持不变）；
- 仅在 Windows 11（OS build ≥ 22000）注册现代右键菜单：导入 `SimpleZipSparse.cer` 自签名代码签名证书（CN=SimpleZip）到本机
  “受信任的根证书颁发机构 / 受信任人”，并以原用户身份注册稀疏 MSIX（`SimpleZipSparse.msix`，
  `AllowExternalContent` 指向 `C:\Program Files\SimpleZip`）；Win11 一级只显示一个“简单压缩”应用分组，
  动态提供“用简单压缩打开 / 解压到当前文件夹 / 解压到… / 添加到压缩包… / 压缩为 ZIP”，
  各命令带彩书图标（`GetIcon` 返回安装目录中 `SimpleZipModernMenu.dll` 绝对路径 + 资源 ID 101，图标含 16/20/24/32/48/256 等多尺寸）；
  Win10 不注册稀疏包，升级若检测到历史 `SimpleZip.ModernMenu` 包会自动移除并清理对应证书信任，右键恢复为仅经典菜单；
  Win11 “显示更多选项”继续可用经典菜单；
- 清理 `HKCU\Software\Classes` 下旧的同名用户级覆盖注册（避免遮蔽 HKLM）；
- 注册后校验 Shell 扩展注册；仅当 `7-zip.dll` / `SimpleZipModernMenu.dll` 内容变化时静默结束资源管理器并在经典注册完成后立即恢复，
  不强制结束正在运行的 `SimpleZip.exe`，相关文件使用 `restartreplace` 兜底占用情况；
- 现代菜单证书信任与稀疏包合并为单次 PowerShell 调用（Win11 异步注册，Win10 异步清理旧残留）；NGen 改为后台异步执行，
  安装尾段在 Inno 日志中以 `Timing:` 记录各步骤耗时，不阻塞完成页；
- 调用 .NET NGen 预编译 `SimpleZip.exe` 本机映像，减少首次启动 JIT 耗时；
- 写入默认偏好（`HKCU\Software\SimpleZip\Theme = light`，已有不覆盖）；
- 创建开始菜单快捷方式（简单压缩、修复压缩包关联与右键菜单、卸载）；
- 注册失败时给出明确中文提示与修复命令。
- 卸载时清理 Win11 稀疏包与证书信任、24 个扩展名关联、`7-zip.dll` Shell 扩展注册与程序文件；
  并询问是否保留用户偏好（静默卸载默认保留）。

## 功能

- 主窗口：自绘 Fluent 标题栏、菜单栏、大图标工具栏（自绘矢量图标）、前进/后退/向上导航与可编辑地址栏、
  详细信息文件列表（名称/大小/压缩后大小/类型/修改日期，文件夹优先排序）、状态栏；
  窗口先显示再异步加载目录列表，主题只应用一次，启动不依赖第三方 UI 库。
- 普通文件夹与压缩包内部浏览：双击压缩包直接进入；压缩包内文件双击用 7z 解到临时目录打开。
- 添加到压缩文件：7Z / ZIP / TAR / TAR.GZ / XZ / BZ2；压缩等级 0~9；更新方式（添加并替换 /
  仅添加新文件）；线程数；7Z 字典与单词大小；AES-256 密码加密（7Z / ZIP）。
  “排除”页同时支持【添加排除项】树形选择与手动输入匹配规则：树形选择以本次待压缩源为根，支持父级整项勾选、
  展开勾选下级子项与父级半选联动；手动输入支持 `*.tmp`、`*.log`、`cache\*`、`node_modules\` 等通配/目录规则；
  规则列表统一展示树形排除项与通配规则，均可移除、清空、单独启用/禁用，另提供全局排除开关；
  排除列表标题行计数后提供与“清空”同款的蓝色文字链接【导入】【导出】（`.szex` JSON 文件，带版本号、总开关与每条规则启用状态，导入时校验并合并去重、提示新增/重复/无效数量）；
  规则映射为 7-Zip `-x!` 参数（文件按相对路径、文件夹为 `folder\*`），支持中文、空格、引号转义与重复项去重，
  禁用规则不传给 7-Zip；主窗口与右键入口共用。压缩/解压对话框底部不再提供“帮助”“选项...”按钮。
- 解压到指定文件夹：压缩包摘要、目标目录、覆盖策略（询问/覆盖全部/跳过已存在/自动重命名）、
  保留路径/无路径、密码、解压后打开目标文件夹。
- 一键解压前探测：仅“解压到当前文件夹”时，若当前目录顶层将新增超过 5 个项目
  （只统计压缩包根部将新增的文件/文件夹，已存在同名顶层项不计入，单个根文件夹算 1 项）
  弹出中文确认框；解压到指定文件夹或“包名”专用文件夹不触发条目确认。
  压缩包炸弹拦截保留：解压后超过 20 GB，或超过 4 GB 且压缩比高于 100:1 时弹出确认；
  确认框与主窗口/对话框均自动置前显示。
- 进度窗口：读取 7-Zip `-bsp1` 真实百分比并同步到进度条与百分比文字（压缩/解压/测试），
  同时显示已处理/总量、速度、耗时、剩余时间、当前文件；暂停/继续与取消；
  成功时进度到达 100% 后自动关闭并返回主窗口；失败或取消时保留窗口显示原因。
- 完成后自动定位并选中目标：右键/命令行压缩或解压成功后，用资源管理器定位并选中生成的压缩包、
  解压出的目标文件夹或根条目（“解压到当前文件夹”仅一个根条目时选中该条目，多条目时选中首个新增项）；
  主窗口内操作完成后在文件列表中刷新并选中目标；完成后主界面窗口自动关闭。
- 资源管理器集成：右键 `简单压缩` 子菜单（末尾为 `指定格式打开` 二级菜单，不含邮件压缩项）；
  父项与子项均使用彩书菜单图标（`MenuLogo.bmp` 取自 `app.ico`）；
  解压与测试相关菜单仅在选中单个压缩包时显示（解压到指定文件夹/当前文件夹/`包名`文件夹、测试压缩包），
  多选文件/文件夹、混合选择、单个普通文件或文件夹不显示解压/测试项；
  “添加到压缩包...”“添加到 <名称>.7z / .zip”与 CRC SHA 适用于文件、文件夹及多选；
  驱动器根目录不显示右键菜单。
- Shell 扩展与命令行兼容中文、空格、长路径及以反斜杠结尾的目标目录；
  命令行按 Windows 引号规则解析，并向 7z 传递 `-i#`、`-ai#`、`-o`、`-ad`、`-an`、`-saa/-sae`、`-thash` 等参数。
- Shell 扩展交接：通过 `-i#` / `-ai#` 共享内存传递选中项，启动时立即读取并按 7-Zip 上游协议
  对命名事件 SetEvent；后续确认探测在后台线程执行，确认框或进度窗口显示期间不阻塞资源管理器与桌面，
  Shell 侧等待事件带超时保护。
- 压缩包图标固定使用默认样式，关联 ProgID 的 DefaultIcon 在安装、修复时均指向默认图标。
- 主菜单“选项”仅保留“设置”和“主题（浅色/深色/跟随系统）”；文件关联状态、修复/重新注册、移除关联与右键菜单全部整合到
  “设置 → 文件关联与右键菜单”页。帮助 → 关于与设置 → 关于共用 `AboutPanel`，版本、引擎、框架、许可与日志路径完全一致。
- 设置窗口：对齐原型采用窄侧栏 + 卡片式外观页（分段主题切换：浅色/深色/跟随系统；窗口材质双预览卡片：玻璃（亚克力）/纯色；
  系统兼容说明），保留压缩默认格式与等级、解压默认覆盖策略与默认解压位置、文件关联与右键菜单状态/修复/移除；
  新增“检查更新”页（位于“关于”前），关于页提供“检查更新”入口；主菜单新增“帮助 → 检查更新...”直接定位到该页；
  关于页显示版本、引擎、框架、许可、运行日志路径并提供“打开日志目录”。设置打开耗时记录分段日志；主窗口空闲时离屏预热
  设置窗口（不激活、不抢焦点），关联状态在后台线程查询后回填，避免首帧阻塞；不随应用启动自动检查更新。
- 检查更新与发布：`Services\UpdateService.cs` 使用 .NET 自带 `HttpClient`（TLS 1.2）+ 自带 JSON 解析，不引第三方包；
  查询 Gitee `id0911/simple-zip` 与 GitHub `976112643/SimpleZip` 的 latest release，按 `YYYY.MM.DD.N` 四段版本比较
  （兼容 `v` 前缀与旧 `YYYYMMDD-N`、忽略旧 `26.06`），仅接受白名单 https 的 `SimpleZip-Setup-*.exe` 资产；
  下载到 `%TEMP%\SimpleZip-Update\`，先写 `.part` 再重命名、取消/失败清理临时文件、进度节流；
  若发行版带 `SHA256SUMS.txt` 则校验 Setup 的 SHA256，不匹配删除并报错，无校验文件时提示未校验但仍可确认安装；
  校验通过后可启动安装程序并退出当前实例；关键步骤以 `[Update]` 写入日志；设置页支持检查中/已是最新/发现新版本
  （发行说明摘要、来源、GitHub/Gitee 下载按钮）/下载进度与取消/下载完成（校验结果、安装、打开所在文件夹）/错误重试，
  离开设置窗口取消请求；新增 `--update-self-test` 无窗口纯逻辑自检与 `--update-live-test` 只读联网自检。
- 发布流程：`scripts\publish-release.ps1` 读取当前版本创建/校验 tag `vYYYY.MM.DD.N`，GitHub 优先用 `gh`，否则用环境变量
  `GITHUB_TOKEN` 通过 REST API 创建/更新 Release 并上传 Setup、portable zip、`SHA256SUMS.txt`；Gitee 使用环境变量
  `GITEE_TOKEN` 调用 OpenAPI 创建 Release 并上传三个资产，未设置 token 时仅打印待执行步骤而不报错阻塞；
  token 只从环境变量读取、不落盘不打印（详见 `README` / `docs\Release-README.txt` 的“更新与发布”章节）。
- 运行日志：统一写入 `%LOCALAPPDATA%\SimpleZip\logs\simplezip.log`，单文件上限 2 MB、
  保留当前与最近 2 份备份；记录启动环境、Shell 共享内存与事件交接、确认框触发原因与选择、
  7-Zip 参数/退出码/进度、异常完整堆栈与全局未处理异常；密码参数自动脱敏；多进程并发安全写入。
- 提示框与菜单：所有提示统一使用主题化 `MessageDialog`（信息/警告/错误/确认四类矢量图标、自定义按钮、默认/ESC 语义、
  浅色/深色/玻璃/纯色跟随、系统原生阴影、支持无 owner 的 Shell 启动场景），不再使用原生 `MessageBox`；
  主菜单、文件列表右键菜单、标题栏菜单与子菜单统一圆角/留白/冷青悬停/选中高亮/快捷键与箭头对齐。
- 玻璃材质：主窗口、压缩/解压对话框、进度窗口、设置窗口与确认框统一采用非分层窗口（关闭 `AllowsTransparency`）+
  `WindowStyle=SingleBorderWindow` + `WindowChrome`（参考 FluentWPF）：Windows 10 使用 `GlassFrameThickness=1`
  保留 DWM 原生柔和阴影与边框，Windows 11 22H2+ 使用 `GlassFrameThickness=-1` 配合系统 `DWMWA_SYSTEMBACKDROP_TYPE`
  （主窗口 Mica、对话框 Acrylic）与 `DWMWA_WINDOW_CORNER_PREFERENCE` 系统圆角；不裁剪外框圆角、不使用自绘阴影。
  Windows 10 1809+ 使用 `SetWindowCompositionAttribute` + `ACCENT_ENABLE_ACRYLICBLURBEHIND`；拖动/缩放期间仅按 FluentWPF
  方案在进入/退出时各一次地切换为更轻量的 `ACCENT_ENABLE_BLURBEHIND`（保持同一 `GradientColor` 与透明度），结束后恢复
  Acrylic，避免 Win10 Acrylic 每帧重算模糊导致的拖动不跟手，也不切换到不透明纯色。浅色/深色分别采用云母白与烟熏石墨色调；
  系统不支持透明效果或用户在设置中选择“纯色”时自动降级为实色主题，所有窗口仍保留系统原生阴影。
  模态子窗口首帧：`SourceInitialized` 先铺设主题底色，`Loaded` 应用玻璃材质后调用 `UpdateLayout` + `InvalidateRect` +
  `RedrawWindow(RDW_INVALIDATE|RDW_UPDATENOW|RDW_ALLCHILDREN|RDW_FRAME)`，并在 `ContentRendered`/空闲时再复绘；
  消息框、确认框、关于框等提示窗口还会在加载后的 `Render` 与 70/140ms 异步阶段重新执行
  `Activate + SetWindowPos(SWP_SHOWWINDOW)`、强制重绘并调用 `DwmFlush`，保证嵌套模态（压缩/解压框上再弹提示）
  首帧立即合成，且不阻塞窗口打开。
- 24 个扩展名：`7z zip rar tar gz tgz bz2 tbz tbz2 xz txz cab iso wim lzh arj cpio deb rpm vhd vhdx dmg msi 001`。

## 更新与发布

更新入口：主窗口“帮助 → 检查更新...”、设置 → “检查更新”页、关于页的“检查更新”按钮。程序启动时不自动检查，只有进入“检查更新”页时后台请求。

- 更新源：Gitee `https://gitee.com/api/v5/repos/id0911/simple-zip/releases/latest` 与 GitHub `https://api.github.com/repos/976112643/SimpleZip/releases/latest`（带 `User-Agent: SimpleZip/<版本>`）；解析 `tag_name/name/html_url/body/assets`，筛选 `SimpleZip-Setup-*.exe` 与 `SHA256SUMS.txt`，忽略 portable zip；下载 URL 必须为 https 且主机在 GitHub/Gitee 资源白名单内。
- 版本规则：沿用 `YYYY.MM.DD.N`（兼容 `v` 前缀与旧 `YYYYMMDD-N`，忽略旧 `26.06`）；只有严格大于当前版本才算更新；同版本优先选择带安装包直链的候选；任一源可用且无更新即视为已是最新；两源均 404 显示“暂无发行版”。
- 下载与安装：保存到 `%TEMP%\SimpleZip-Update\`，先写 `.part` 后重命名，取消/失败自动清理 `.part`；若有 `SHA256SUMS.txt` 则校验 Setup 的 SHA256，不匹配会删除并报错，无校验文件时提示未校验但允许用户确认后安装；下载完成可“安装更新”（启动安装程序并退出当前实例）或“打开所在文件夹”；日志以 `[Update]` 标记记录来源、选中版本、下载、校验与错误。
- 发布脚本：`scripts\publish-release.ps1`（不修改/删除历史 release 文件，token 只从环境变量读取，不落盘、不打印）：

```powershell
# 先构建打包（自动递增当日版数并生成 release\SHA256SUMS.txt）
pwsh -File scripts\build.ps1

# 查看将执行步骤（不建 tag、不联网）
pwsh -File scripts\publish-release.ps1 -DryRun

# 发布：创建/校验 tag vYYYY.MM.DD.N；有 gh 或 GITHUB_TOKEN 时发布 GitHub，有 GITEE_TOKEN 时发布 Gitee
$env:GITHUB_TOKEN = '...'    # GitHub PAT（也可先 gh auth login）
$env:GITEE_TOKEN  = '...'    # Gitee 私人令牌（projects 权限）
pwsh -File scripts\publish-release.ps1
```

缺少 `gh`/token 时脚本会打印待执行命令（`gh release create ...` 或 Gitee 手动创建 Release/上传资产步骤）并以 0 退出，不阻塞构建；可用 `-SkipGitHub`、`-SkipGitee`、`-SkipTag`、`-SkipPushTag`、`-Version` 控制。Release 资产为 `SimpleZip-Setup-YYYY.MM.DD.N.exe`、`SimpleZip-YYYY.MM.DD.N-win64.zip`、`SHA256SUMS.txt`，Release 说明取 `docs\Release-README.txt`。首次启用检查更新前需先为当前版本创建正式 Release，否则两个源 404 会显示“暂无发行版”。

无窗口验证命令：

```powershell
SimpleZip.exe --update-self-test    # 纯逻辑自检（版本比较、JSON、资产筛选、SHA256SUMS、白名单、.part 清理等）
SimpleZip.exe --update-live-test    # 只读请求 Gitee/GitHub latest release 并写入日志（网络失败不阻塞）
```

## 界面配图

已确认的原型与视觉稿保存在 `prototype/`，并同步到 `docs/screenshots/`：
`06_compress_exclude_light.png`、`06_compress_exclude_dark.png`（压缩对话框排除规则，浅色/深色）、
`07_glass_light.png`、`07_glass_dark.png`（全窗口玻璃材质视觉稿，浅色/深色）。

## 系统要求

- Windows 10 / Windows 11（x64）
- .NET Framework 4.6.2 或更高版本（Windows 10/11 自带）

## 从源码构建

依赖：.NET SDK（Build 使用 `net462` 引用程序集包）、Visual Studio C++ x64 工具链（编译
`SimpleZipModernMenu.dll`）、Windows SDK（`makeappx.exe` / `signtool.exe`）、Inno Setup 6（`ISCC.exe`）。
NuGet 全局缓存目录由 `NuGet.config` 指向 `E:\nuget-cache`。

```powershell
pwsh -File scripts\build.ps1
```

脚本先读取 `release\version-state.json` 生成 `YYYY.MM.DD.N` 版本号并写入 `src\SimpleZip\Version.props`、
`install\version.iss`、稀疏清单 Identity Version 和 `docs\Release-README.txt`（模板为
`docs\Release-README.template.txt`），再执行：还原与编译 WPF 工程 → 编译 `SimpleZipModernMenu.dll` →
整理 `release\SimpleZip`（程序、`7z.exe`、`7z.dll`、`7-zip.dll`、`SimpleZipModernMenu.dll`、
`modern-menu.ps1`、`Lang`、`icons`、许可与 README）→ 用 `install\sparse\AppxManifest.xml` 打包并签名
稀疏 MSIX（`SimpleZipSparse.msix` / `.cer`）→ 生成 `SimpleZip-<版本>-win64.zip` → 编译
`SimpleZip-Setup-<版本>.exe` → 生成 `release\SHA256SUMS.txt` → 打包成功后回写版本状态与历史记录。
可选参数：`-NoInstaller`、`-SkipBuild`。
自签名代码签名证书保存在 `install\SimpleZipSparse.pfx`（密码 `SimpleZipSparse!2026`，仅本地自签用途），
公开证书 `install\SimpleZipSparse.cer` 随安装包分发并由安装器导入信任。

### 回归测试

交付前在仓库根目录运行真实端到端回归（自动通过 Windows PowerShell 5.1 + UIAutomation 执行）：

```powershell
pwsh -NoProfile -File scripts\regression.ps1
```

脚本会编译 `scripts\tools\ShellExtTest.cpp`，通过真实 Shell 扩展 `IContextMenu::InvokeCommand`
覆盖菜单规则、解压到当前文件夹/包名文件夹/指定文件夹、确认框取消/继续、测试、CRC SHA、
压缩、同名冲突与错误 owner 路径、日志与密码脱敏、真实进度条递增、资源管理器定位选中、
主窗口内压缩/解压后的刷新与选中；结束时自动清理临时目录与测试打开的资源管理器窗口。
可用 `-AppDir <目录>` 指定被测发布目录（默认 `release\SimpleZip`），`-KeepTemp` 保留现场，
`-SkipProgress` 跳过耗时的大文件进度用例。

菜单位图与 Shell 图标由 `python tools\make_icons.py` 从 `src\SimpleZip\Assets\app.ico`
生成 `7zip\CPP\7zip\UI\Explorer\SimpleZip.ico` 与 16x16 32bpp `MenuLogo.bmp`；
重新编译 `7-zip.dll` 后同步到 `engine\7-zip.dll`，再运行上述打包脚本。

便携版安装脚本（可选）：管理员 PowerShell 运行 `pwsh -File scripts\install.ps1`，
默认复制到 `C:\Program Files\SimpleZip` 并调用 `SimpleZip.exe --register-assoc`。

## 目录结构

```
src\SimpleZip\         WPF 工程（界面、对话框、服务、资源）
  Services\            7z 引擎调用、任务进度、Shell 扩展参数解析、关联与图标、设置
src\SimpleZipModernMenu\ 独立 64 位 IExplorerCommand COM DLL（Win11 现代右键菜单，不修改经典 7-zip.dll）
engine\                7z.exe / 7z.dll / 7-zip.dll
install\SimpleZip.iss  Inno Setup 安装脚本
install\sparse\        稀疏 MSIX 清单与 logo 资源（comServer + windows.fileExplorerContextMenus）
install\SimpleZipSparse.pfx / .cer  自签名代码签名证书（CN=SimpleZip）
scripts\               build.ps1 / install.ps1 / build-modern-menu.ps1 / build-sparse.ps1 / modern-menu.ps1 / regression.ps1
scripts\tools\         ShellExtTest.cpp（真实 Shell 扩展上下文菜单调用工具）
tools\                 make_icons.py（由 app.ico 生成菜单位图与 Shell 图标资源）
assets\                应用图标、语言文件、许可文本
docs\Release-README.txt 随安装包发布的最终用户说明
docs\screenshots\      软件介绍配图（排除规则与玻璃材质浅色/深色）
prototype\             已确认的界面原型（HTML/PNG）
7zip\                  7-Zip 26.06 源码（已修改 SimpleZip 调用名并重编 Shell 扩展）
release\               安装包、便携包、发布目录与 SHA256SUMS.txt
```

## 命令行

```
SimpleZip.exe --register-assoc        注册/修复 24 个关联与 Shell 扩展（管理员）
SimpleZip.exe --unregister-assoc      移除关联与 Shell 扩展（管理员，仅清理指向当前目录的注册）
SimpleZip.exe --assoc-status          查询已生效关联数量（退出码 0~24）
SimpleZip.exe --theme light|dark|system 设置默认主题
SimpleZip.exe "<压缩包或文件夹>"        启动主窗口并打开目标
```

非管理员执行需要管理员的命令会自动请求 UAC；取消或提权失败会弹出中文提示并以退出码 2 结束。
`--self-test` 为隐藏自测（隐藏创建主窗口与对话框后退出）。

## 授权

- 7-Zip 26.06：GNU LGPL v2.1+（含 unRAR restriction），修改后的源码位于 `7zip/`，
  许可全文见 `assets/License.txt` 与 `7zip/DOC/License.txt`。