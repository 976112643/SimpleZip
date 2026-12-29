# 简单压缩（SimpleZip）

面向 Windows 10/11 x64 的压缩软件，WPF（.NET Framework 4.6.2）原生界面，
内置 7-Zip 26.06 引擎与原生资源管理器 Shell 扩展（`7-zip.dll`）。
界面采用 Win11 Fluent 2 风格与冷青强调色，默认简体中文，支持浅色、深色与跟随系统主题，压缩包使用默认图标。

## 交付产物

`release/` 目录：

| 文件 | 说明 |
| --- | --- |
| `SimpleZip-Setup-26.06.exe` | 安装器（Inno Setup，安装即用） |
| `SimpleZip-26.06-win64.zip` | 便携版压缩包（解压即用） |
| `SimpleZip/` | 便携版展开目录（安装器暂存内容） |
| `SHA256SUMS.txt` | 以上产物与各发布文件的 SHA-256 校验值 |

安装器使用极简流程：双击 → UAC → 进度 → 完成（无许可页、目录选择页、开始菜单组页、
选项页、欢迎页、就绪页与完成页），固定安装到 `C:\Program Files\SimpleZip`。安装时自动：
- 写入 24 个压缩包扩展名关联与 `7-zip.dll` 原生 Shell 扩展（HKLM 64 位）；
- 清理 `HKCU\Software\Classes` 下旧的同名用户级覆盖注册（避免遮蔽 HKLM）；
- 注册后校验 Shell 扩展注册，并以原用户身份重启资源管理器使右键菜单立即生效；
- 调用 .NET NGen 预编译 `SimpleZip.exe` 本机映像，减少首次启动 JIT 耗时；
- 写入默认偏好（`HKCU\Software\SimpleZip\Theme = light`，已有不覆盖）；
- 创建开始菜单快捷方式（简单压缩、修复压缩包关联与右键菜单、卸载）；
- 注册失败时给出明确中文提示与修复命令。
- 卸载时清理 24 个扩展名关联、`7-zip.dll` Shell 扩展注册与程序文件；
  并询问是否保留用户偏好（静默卸载默认保留）。

## 功能

- 主窗口：自绘 Fluent 标题栏、菜单栏、大图标工具栏（自绘矢量图标）、前进/后退/向上导航与可编辑地址栏、
  详细信息文件列表（名称/大小/压缩后大小/类型/修改日期，文件夹优先排序）、状态栏；
  窗口先显示再异步加载目录列表，主题只应用一次，启动不依赖第三方 UI 库。
- 普通文件夹与压缩包内部浏览：双击压缩包直接进入；压缩包内文件双击用 7z 解到临时目录打开。
- 添加到压缩文件：7Z / ZIP / TAR / TAR.GZ / XZ / BZ2；压缩等级 0~9；更新方式（添加并替换 /
  仅添加新文件）；排除通配符；线程数；7Z 字典与单词大小；AES-256 密码加密（7Z / ZIP）。
- 解压到指定文件夹：压缩包摘要、目标目录、覆盖策略（询问/覆盖全部/跳过已存在/自动重命名）、
  保留路径/无路径、密码、解压后打开目标文件夹。
- 一键解压前探测：仅“解压到当前文件夹”时，若当前目录顶层将新增超过 5 个项目
  （只统计压缩包根部将新增的文件/文件夹，已存在同名顶层项不计入，单个根文件夹算 1 项）
  弹出中文确认框；解压到指定文件夹或“包名”专用文件夹不触发条目确认。
  压缩包炸弹拦截保留：解压后超过 20 GB，或超过 4 GB 且压缩比高于 100:1 时弹出确认；
  确认框与主窗口/对话框均自动置前显示。
- 进度窗口：百分比、已处理/总量、速度、耗时、剩余时间、当前文件；暂停/继续与取消；
  成功完成后自动关闭并返回主窗口；失败或取消时保留窗口显示原因。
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
- 设置窗口：外观（浅色/深色/跟随系统）、压缩默认格式与等级、解压默认覆盖策略与默认解压位置、
  文件关联与右键菜单状态/修复、关于；工具菜单与主题子菜单同步提供入口。
- 24 个扩展名：`7z zip rar tar gz tgz bz2 tbz tbz2 xz txz cab iso wim lzh arj cpio deb rpm vhd vhdx dmg msi 001`。

## 系统要求

- Windows 10 / Windows 11（x64）
- .NET Framework 4.6.2 或更高版本（Windows 10/11 自带）

## 从源码构建

依赖：.NET SDK（Build 使用 `net462` 引用程序集包）、Inno Setup 6（`ISCC.exe`）。
NuGet 全局缓存目录由 `NuGet.config` 指向 `E:\nuget-cache`。

```powershell
pwsh -File scripts\build.ps1
```

脚本执行：还原与编译 WPF 工程 → 整理 `release\SimpleZip`（程序、`7z.exe`、
`7z.dll`、`7-zip.dll`、`Lang`、`icons`、许可与 README）→ 生成便携 zip → 编译安装器 →
生成 `release\SHA256SUMS.txt`。可选参数：`-NoInstaller`、`-SkipBuild`。

菜单位图与 Shell 图标由 `python tools\make_icons.py` 从 `src\SimpleZip\Assets\app.ico`
生成 `7zip\CPP\7zip\UI\Explorer\SimpleZip.ico` 与 16x16 32bpp `MenuLogo.bmp`；
重新编译 `7-zip.dll` 后同步到 `engine\7-zip.dll`，再运行上述打包脚本。

便携版安装脚本（可选）：管理员 PowerShell 运行 `pwsh -File scripts\install.ps1`，
默认复制到 `C:\Program Files\SimpleZip` 并调用 `SimpleZip.exe --register-assoc`。

## 目录结构

```
src\SimpleZip\         WPF 工程（界面、对话框、服务、资源）
  Services\            7z 引擎调用、任务进度、Shell 扩展参数解析、关联与图标、设置
engine\                7z.exe / 7z.dll / 7-zip.dll
install\SimpleZip.iss  Inno Setup 安装脚本
scripts\               build.ps1 / install.ps1
tools\                 make_icons.py（由 app.ico 生成菜单位图与 Shell 图标资源）
assets\                应用图标、语言文件、许可文本
docs\Release-README.txt 随安装包发布的最终用户说明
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