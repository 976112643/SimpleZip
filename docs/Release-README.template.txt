简单压缩 {{APP_VERSION}}（SimpleZip，WPF 版）
====================================

基于 7-Zip 26.06 引擎与原生资源管理器 Shell 扩展的 Windows 压缩软件。
界面采用 WPF（.NET Framework 4.6.2）原生实现，Win11 Fluent 2 风格、
冷青强调色、默认简体中文，支持浅色、深色与跟随系统主题，压缩包使用默认图标。

系统要求
--------
- Windows 10 / Windows 11（x64）
- .NET Framework 4.6.2 或更高版本（Windows 10/11 系统自带，无需额外安装）
- 安装文件关联与资源管理器右键菜单需要管理员权限
- Windows 11 现代右键菜单仅在 OS build >= 22000 注册，依赖稀疏 MSIX 包及自签名证书信任（安装器自动注册，详见下文）；
  Windows 10 只使用经典右键菜单；安装/升级若检测到历史 SimpleZip.ModernMenu 稀疏包会自动移除并清理证书信任

安装
----
推荐使用安装程序 SimpleZip-Setup-{{APP_VERSION}}.exe：

1. 双击运行安装程序，确认 UAC 提权后自动安装到 C:\Program Files\SimpleZip，
   无许可页、目录选择页、开始菜单组页、选项页、欢迎页、就绪页、占用提示页与完成页，
   进度条结束后即安装完成。安装程序会在复制文件前自动结束资源管理器以释放 7-zip.dll，
   完成后自动重启资源管理器，不会出现“以下应用程序正在使用将被更新的文件”提示页。
2. 安装器自动写入 24 个压缩包扩展名关联与 7-zip.dll 原生 Shell 扩展，
   清理 HKCU\Software\Classes 下旧的同名覆盖注册；复制前静默结束资源管理器释放
   7-zip.dll，注册成功后自动重启资源管理器，右键菜单、多选压缩与压缩包双击关联
   立即可用，无需手动运行命令，也不会弹出应用程序占用提示页。
   安装器不会强制结束正在运行的 SimpleZip.exe，占用时由 restartreplace / 重启兜底。
   安装完成后会调用 .NET NGen 预编译本机映像，减少首次启动的 JIT 延迟。
   在 Windows 10/11 资源管理器中，“简单压缩”父项及子菜单项均显示彩书图标。
2.1 Windows 11 现代右键菜单（仅 OS build >= 22000 注册）：安装器将自签名代码签名证书
   SimpleZipSparse.cer（CN=SimpleZip）导入本机“受信任的根证书颁发机构”和“受信任人”，
   并注册稀疏 MSIX 包 SimpleZipSparse.msix（清单声明 comServer/CLSID 与
   windows.fileExplorerContextMenus，外部安装目录 C:\Program Files\SimpleZip，
   uap10:AllowExternalContent=true），证书信任与包注册合并在一次 PowerShell 调用中，
   并在恢复经典菜单与 Explorer 之后后台异步执行，不阻塞安装完成页
   （Win10 跳过注册并异步清理历史残留包与证书信任）。
   Win11 资源管理器一级只显示“简单压缩”一个应用分组，内部按选中项动态显示：
   用简单压缩打开 / 解压到当前文件夹 / 解压到… / 添加到压缩包… / 压缩为 ZIP，
   各命令带彩书图标（GetIcon 返回安装目录中 SimpleZipModernMenu.dll 绝对路径 + 资源 ID 101，
   图标含 16/20/24/32/48/256 等多尺寸）。
   经典 7-zip.dll 扩展保持不变，Win11“显示更多选项”与 Win10 继续使用经典菜单。
   Windows 10 不注册稀疏包（modern-menu.ps1 的 Register/Status 在 Win10 直接返回 Skipped）；
   升级若检测到历史 SimpleZip.ModernMenu 包会自动 Unregister 并移除证书信任，仅保留经典菜单。
   安装器仅在 7-zip.dll / SimpleZipModernMenu.dll 内容变化时短暂停止并恢复 Explorer；
   NGen 预编译改为后台异步启动；Inno 安装日志中以 Timing: 记录各步骤耗时。
3. 安装器自动创建开始菜单快捷方式（简单压缩、修复压缩包关联与右键菜单、卸载）。
4. 安装器会写入默认主题：HKCU\Software\SimpleZip\Theme = light（字符串）；
   已有用户设置不覆盖。
5. 若之后需要重新注册，可使用：
   - 主窗口“选项 -> 设置 -> 文件关联与右键菜单”
   - 开始菜单“修复压缩包关联与右键菜单”（会请求管理员权限）
   - 命令行（管理员）：SimpleZip.exe --register-assoc（完成后自动重启资源管理器）

也可直接解压便携版 SimpleZip-{{APP_VERSION}}-win64.zip 后运行 SimpleZip.exe；
便携版需要手动以管理员身份运行一次 SimpleZip.exe --register-assoc 以启用
资源管理器右键菜单和文件关联。

卸载
----
通过“设置 -> 应用 -> 已安装的应用 -> 简单压缩”或开始菜单卸载快捷方式卸载。
卸载会自动清理：
- Win11 现代右键菜单稀疏包 SimpleZip.ModernMenu 与 SimpleZipSparse.cer 的证书信任条目
- 24 个压缩包扩展名的 7-Zip.<ext> ProgID 与默认关联
- 7-zip.dll 原生 Shell 扩展的 CLSID、Approved 与 ContextMenuHandlers 注册
- 安装目录中的程序文件
卸载时会询问是否保留用户偏好（HKCU\Software\SimpleZip 下的主题、压缩与解压默认项等），
选择“否”会一并删除。

文件说明
--------
SimpleZip.exe                         主程序（WPF 界面）
SimpleZip.exe.config                  .NET Framework 启动配置
7z.dll                                7-Zip 26.06 编解码引擎
7z.exe                                7-Zip 命令行引擎（压缩/解压/测试任务）
7-zip.dll                             原生资源管理器 Shell 扩展（经典右键菜单 / “显示更多选项”）
SimpleZipModernMenu.dll               64 位原生 IExplorerCommand COM 服务器（Win11 现代右键菜单）
SimpleZipSparse.msix                  稀疏 MSIX 包清单（引用外部安装目录）
SimpleZipSparse.cer                   自签名代码签名公开证书（CN=SimpleZip）
modern-menu.ps1                       稀疏包注册/移除/诊断脚本（安装器调用）
Lang\zh-cn.txt                        简体中文语言文件
icons\style1.ico                      默认压缩包图标
LICENSE                               本项目自有代码的 MIT 开源协议
License.txt                           7-Zip 引擎许可文本（GNU LGPL v2.1+、unRAR restriction 等）
README.txt                            本说明

主要功能
--------
- 主窗口：标题栏、菜单栏、大图标工具栏、导航/地址栏、详细信息文件列表、状态栏。
  支持后退/前进/向上、地址栏输入路径跳转、文件夹与压缩包内部浏览、
  双击压缩包由本软件打开、文件列表排序（文件夹优先）。
- 工具栏：添加、解压到、测试、复制、移动、删除、信息。
- 添加到压缩文件：格式 7Z / ZIP / TAR / TAR.GZ / XZ / BZ2，压缩等级 0~9，
  更新方式（添加并替换 / 仅添加新文件），线程数，7Z 字典/单词大小，AES-256 密码加密（7Z / ZIP）。
  “排除”页同时支持【添加排除项】树形选择与手动输入匹配规则：点击“添加排除项”展开以本次待压缩源为根的文件/目录树，
  勾选父级可排除整个文件夹，展开后可勾选下级文件或子文件夹，父级勾选与半选状态联动；手动输入支持 `*.tmp`、`*.log`、
  `cache\*`、`node_modules\` 等通配或目录规则。规则列表统一展示树形排除项与通配规则，支持移除、清空、单独启用/禁用与全局排除开关；
  排除列表标题行计数后提供与“清空”同款的蓝色文字链接【导入】【导出】，以 `.szex`（JSON，带格式标识、版本号、总开关与每条规则启用状态）保存/读取规则，
  导入时校验格式与版本并合并去重，提示新增/重复/无效数量；启用规则映射为 7-Zip `-x!` 参数（文件按相对路径、
  文件夹按 `folder\*`），支持中文、空格、引号转义与重复项去重，禁用规则不生效；主窗口压缩与右键“添加到压缩文件”共用。
  压缩/解压对话框底部精简为仅保留“取消 / 确定”，不再显示“帮助”“选项...”按钮。
- 解压到指定文件夹：显示压缩包摘要，目标目录选择，覆盖策略（覆盖前询问 / 覆盖所有 /
  跳过已存在 / 自动重命名），路径模式（保留完整路径 / 无路径），解压密码，
  解压后打开目标文件夹。
- 一键解压前探测：仅“解压到当前文件夹”时，若当前目录顶层将新增超过 5 个项目
  （只统计压缩包根部将新增的文件/文件夹，已存在同名顶层项不计入，单个根文件夹算 1 项）
  弹出中文确认框；解压到指定文件夹或“包名”专用文件夹不触发条目确认。
  压缩包炸弹拦截保留：解压后超过 20 GB，或超过 4 GB 且压缩比高于 100:1 时弹出确认；
  确认框会自动置前显示。
- 进度窗口：读取 7-Zip `-bsp1` 真实进度，百分比进度条与百分比数字同步更新（压缩 / 解压 / 测试），
  并显示已处理/总大小、速度、已用时间、剩余时间、当前文件；支持暂停/继续与取消；
  成功时进度到达 100% 后自动关闭并返回主窗口；失败或取消时保留窗口显示原因，
  不残留后台进程、不锁定输出文件。
- 完成后定位选中：右键或命令行压缩/解压成功后，自动在资源管理器中定位并选中生成的压缩包、
  解压出的目标文件夹或根条目（“解压到当前文件夹”仅一个根条目时选中该条目，多个条目时选中
  首个新增项）；主窗口内压缩/解压完成后在文件列表中刷新并选中目标。
- 资源管理器集成：
  · 右键文件/文件夹（含多选混合选择）“简单压缩”子菜单，父项与子项均显示彩书图标
  · “添加到压缩包...”打开新的 WPF 压缩对话框，多个选中项会压成一个包
  · “添加到 <名称>.7z / .zip”一步生成一个包
  · 仅在选中单个压缩包时显示“用简单压缩打开”“解压到指定文件夹...”
    “解压到当前文件夹”“解压到 <包名>”“测试压缩包”；多选文件/文件夹、
    混合选择或选中普通文件/文件夹时只显示压缩与 CRC SHA 菜单项
  · “CRC SHA”子菜单提供 CRC-32/CRC-64、XXH64、MD5、SHA-1/SHA-256/SHA-384/SHA-512、
    SHA3-256、BLAKE2sp 及生成 .sha256 校验文件
  · 驱动器根目录不显示右键菜单；压缩包子菜单末尾提供“指定格式打开”二级菜单；
    不提供邮件压缩项
  · Shell 扩展通过共享内存与命名事件交接选中项，读取后立即通知；确认框与进度窗口
    不阻塞桌面与资源管理器
  · 解压参数支持中文、空格、长路径及以反斜杠结尾的目标目录
  · 压缩包图标固定使用默认样式，安装/修复关联时保持默认图标
  · 24 个扩展名：7z、zip、rar、tar、gz、tgz、bz2、tbz、tbz2、xz、txz、cab、
    iso、wim、lzh、arj、cpio、deb、rpm、vhd、vhdx、dmg、msi、001
- 设置窗口（选项 -> 设置）：
  · 外观：卡片式布局；主题分段切换（浅色 / 深色 / 跟随系统）；窗口材质双预览卡片（玻璃（亚克力） / 纯色）与系统兼容说明
  · 压缩默认项：默认格式与默认压缩等级
  · 解压默认：默认覆盖策略与默认解压位置（压缩包同名子文件夹 / 压缩包所在文件夹）
  · 文件关联与右键菜单：查看生效数量，一键修复/重新注册或移除关联与右键菜单（自动请求管理员权限）
  · 检查更新：显示当前版本，从 Gitee 与 GitHub 的 latest release 查询新版本（版本号 YYYYMMDDNN 10 位比较，兼容 v 前缀与旧格式），
    支持查看发行说明摘要、打开发行版页、从 GitHub/Gitee 下载安装包（进度条与取消），
    下载到 %TEMP%\SimpleZip-Update 并用同名 SHA256SUMS.txt 校验 SHA256；校验通过后可一键启动安装程序并退出当前实例
  · 关于：版本、引擎、框架、许可信息、运行日志路径、“打开日志目录”与“检查更新”入口（与“帮助 -> 关于”共用同一内容）
  · 性能：主窗口空闲时离屏预热设置窗口（不抢焦点），关联状态后台查询回填，打开设置时记录分段耗时日志
- 提示框与菜单：全部提示使用应用统一主题对话框（信息/警告/错误/确认矢量图标、自定义按钮、默认/ESC 行为、
  主题与玻璃/纯色跟随、系统阴影、支持无 owner 场景），不再弹出原生 MessageBox；
  菜单栏、文件列表右键菜单、标题栏菜单及子菜单统一圆角、冷青悬停、选中高亮、快捷键与箭头对齐。
- 运行日志：保存在 `%LOCALAPPDATA%\SimpleZip\logs\simplezip.log`，单文件上限 2 MB，
  保留当前与最近 2 份备份；记录启动信息、Shell 交接、确认与操作结果、7-Zip 参数、
  退出码与进度、异常完整堆栈；密码参数自动脱敏。可在“选项 -> 设置 -> 关于”中打开日志目录。
- 玻璃材质：主窗口、压缩/解压对话框、进度窗口、设置窗口与确认框统一使用非分层窗口 +
  WindowStyle=SingleBorderWindow + WindowChrome（参考 FluentWPF）；Windows 10 使用 GlassFrameThickness=1
  保留 DWM 原生柔和阴影与边框，Windows 11 22H2+ 使用 GlassFrameThickness=-1 配合系统 Mica（主窗口）/ Acrylic（对话框）
  并启用系统圆角；不裁剪外框圆角、不使用自绘阴影。
  Windows 10 1809+ 使用 SetWindowCompositionAttribute + ACCENT_ENABLE_ACRYLICBLURBEHIND；
  拖动或缩放期间按 FluentWPF 方案仅在进入/退出时切换为更轻量的 BLURBEHIND（保持同一 tint 与透明度），
  结束后恢复 Acrylic，避免 Win10 Acrylic 拖动重算模糊导致窗口不跟手，也不会切成不透明纯色。
  浅色/深色采用云母白与烟熏石墨色调，保证文字与控件清晰可读。系统不支持透明效果或开启“减少透明效果”时
  自动降级为实色主题；也可在“设置 -> 外观 -> 窗口材质”中选择纯色。所有窗口均保留系统原生窗口阴影。
  所有模态子窗口（设置、关于、消息框、压缩/解压、进度、确认框）在 SourceInitialized 先用主题底色兜底，
  Loaded 应用玻璃材质后显式调用 InvalidateRect/RedrawWindow 强制提交首帧，并在 ContentRendered/空闲时复绘；
  消息框、确认框、关于框另在 Render 与 70/140ms 后异步执行 Activate + SetWindowPos(SWP_SHOWWINDOW)、
  强制重绘并调用 DwmFlush，嵌套模态（压缩/解压框上弹提示）也能立即显示，不依赖拖动或焦点激活触发重绘。
- 主题：选项 -> 主题 -> 浅色 / 深色 / 跟随系统（也可在设置 -> 外观切换）；默认浅色，偏好保存在
  HKCU\Software\SimpleZip\Theme（light / dark / system）。

命令行
------
SimpleZip.exe --register-assoc        注册/修复 24 个关联与 Shell 扩展（管理员）
SimpleZip.exe --unregister-assoc      移除关联与 Shell 扩展（管理员）
SimpleZip.exe --assoc-status          查询已生效关联数量（退出码 0~24）
SimpleZip.exe --theme light|dark|system 设置默认主题
SimpleZip.exe --update-self-test      无窗口运行更新模块纯逻辑自检（退出码 0 通过 / 1 失败）
SimpleZip.exe --update-live-test      只读请求 Gitee/GitHub latest release 并将结果写入日志（失败不阻塞）
SimpleZip.exe "<压缩包路径>"           启动主窗口并打开该压缩包
SimpleZip.exe "<文件夹路径>"           启动主窗口并打开该文件夹
非管理员执行需要管理员权限的命令时，程序会自动请求 UAC 提权；
如果取消 UAC 或无法提权，会给出明确提示。

更新与发布
----------
检查更新入口：
  · 主窗口菜单“帮助 -> 检查更新...”直接打开设置窗口的“检查更新”页
  · “设置 -> 检查更新”或“关于”页的“检查更新”按钮
  · 程序不会在启动时自动检查，仅进入“检查更新”页时后台请求，离开/关闭窗口会取消请求并清理 .part 临时文件

更新源与规则：
  · 查询 Gitee（id0911/SimpleZip）与 GitHub（976112643/SimpleZip）的 latest release API
  · 版本号格式 YYYYMMDDNN（10 位数字、当日序号两位补零，如 2026123006；兼容 v 前缀与旧 YYYY.MM.DD.N、YYYYMMDD-N；忽略旧 26.06）；
    只有严格大于当前版本才算更新；程序集 FileVersion/AssemblyVersion、安装器 VersionInfoVersion、稀疏 MSIX Identity Version
    等必须四段数字的位置由构建脚本派生为 YYYY.MM.DD.N，用户可见版本/InformationalVersion/ProductVersion/文件名/tag 统一为 YYYYMMDDNN
  · 仅选择 SimpleZip-Setup-*.exe 安装包资产（忽略便携 zip）；下载地址必须为 https 且命中 GitHub/Gitee 白名单
  · 下载保存到 %TEMP%\SimpleZip-Update\，先写入 .part 再重命名；取消/失败自动清理 .part
  · 若发行版包含 SHA256SUMS.txt 资产则下载并校验 Setup 的 SHA256，不匹配会删除安装包并报错；
    无校验文件时明确提示未校验，但仍可由用户确认后安装
  · 校验通过后点击“安装更新”会启动已下载的安装程序（普通安装界面）并退出当前简单压缩实例；
    安装包路径与每一步结果记录在日志的 [Update] 标记中
  · 两个源均返回 404 时显示“暂无发行版”，仍可打开发行版页

发布步骤（首次发布前需要先创建正式 Release，否则客户端两源 404 会显示“暂无发行版”）：
  1. 构建并打包（自动递增当日版数并生成 release\SHA256SUMS.txt）：
       pwsh -File scripts\build.ps1
  2. 运行发布脚本（创建/校验本地 tag vYYYYMMDDNN；缺少 gh/token 时只打印待执行步骤，不阻塞）：
       pwsh -File scripts\publish-release.ps1
       可选参数：-DryRun（仅打印步骤）、-SkipGitHub、-SkipGitee、-SkipTag、-SkipPushTag、-Version YYYYMMDDNN
  3. GitHub 发布：优先使用已登录的 gh CLI；否则读取 GITHUB_TOKEN / GH_TOKEN，或在未设置环境 token 时
     通过 `git credential fill` 从 Git 凭据管理器只读获取 github.com 凭据（不落盘、不打印），
     通过 GitHub REST API 创建/更新 Release 并上传 Setup、portable zip、SHA256SUMS.txt。
     也可手动执行：
       gh release create vYYYYMMDDNN --repo 976112643/SimpleZip --title "SimpleZip YYYYMMDDNN" --notes-file docs\Release-README.txt release\SimpleZip-Setup-YYYYMMDDNN.exe release\SimpleZip-YYYYMMDDNN-win64.zip release\SHA256SUMS.txt
  4. Gitee 发布：设置 GITEE_TOKEN（进程或用户级环境变量，需要 projects 权限，不落盘、不打印）后运行脚本，
     自动调用 Gitee OpenAPI 创建 Release 并 attach_files 上传三个资产；未设置 token 时打印 Gitee 手动创建 Release
     与上传资产步骤（仓库 https://gitee.com/id0911/SimpleZip/releases）。
  5. 发布后用“帮助 -> 检查更新...”验证新版本可被两个源查询到；发行说明取自 docs\Release-README.txt。
  · 发布脚本不会修改或删除历史 release 文件；token 只从环境变量 / Git 凭据管理器读取，不会写入仓库或日志。

Win11 现代菜单诊断（PowerShell，仅 Windows 11 build >= 22000 启用；Win10 返回 Skipped）：
  powershell -ExecutionPolicy Bypass -File modern-menu.ps1 -Action Status
    查询稀疏包注册状态（Win11 Status=Ok 表示已注册；Win10 返回 Status=Skipped）
  powershell -ExecutionPolicy Bypass -File modern-menu.ps1 -Action Register -Package "C:\Program Files\SimpleZip\SimpleZipSparse.msix" -ExternalLocation "C:\Program Files\SimpleZip"
    手动重新注册现代菜单（仅 Win11 执行，需先导入 SimpleZipSparse.cer 信任；Win10 返回 Skipped）
  powershell -ExecutionPolicy Bypass -File modern-menu.ps1 -Action Install -Package "C:\Program Files\SimpleZip\SimpleZipSparse.msix" -ExternalLocation "C:\Program Files\SimpleZip" -Cert "C:\Program Files\SimpleZip\SimpleZipSparse.cer"
    单次执行现代菜单安装逻辑（Win11 导入信任并注册；Win10 跳过注册并清理历史稀疏包与证书信任）
  日志写入 %LOCALAPPDATA%\SimpleZip\logs\simplezip.log（[SparseMenu] 标记与各步 TIMING 耗时）。

Shell 扩展兼容参数
------------------
7-zip.dll 已改为调用同目录 SimpleZip.exe（不再调用 7zG.exe / 7zFM.exe）。
SimpleZip.exe 支持按扩展传入的参数运行：
  a [-ad] [-t<格式>] [-saa|-sae] [-i#<共享映射>] [-- <压缩包>]
  x [-ad] [-o<目标>] [-p<密码>] [-an] [-ai#<共享映射>] [--]
  t [-an] [-ai#<共享映射>] [--]
  h [-scrc<算法>] [-ai#<共享映射>] [--]
其中 -i# / -ai# 指定的命名共享内存包含多选文件列表（UTF-16 多字符串），
实现多选压成一个包以及多压缩包批量解压/测试。
参数按 Windows 引号规则解析；目标路径与参数值支持中文、空格、长路径及结尾反斜杠，
-o 指定的目标目录不存在时自动创建。

开源协议
--------
本项目自有代码（WPF 界面、安装器、脚本、SimpleZipModernMenu 等）采用 MIT License，
Copyright (c) 2026 976112643，详见仓库根目录 LICENSE 与安装目录/便携包中的 LICENSE 文件。

第三方组件：
- 7-Zip 26.06：GNU LGPL v2.1+（部分文件含 unRAR license restriction、BSD 2/3-clause 或 public domain，
  详见 License.txt 与仓库 7zip/DOC/License.txt）。修改后的 7-Zip 对应源码位于本仓库 7zip 目录。
- 7-Zip Copyright (C) 1999-2026 Igor Pavlov。
“简单压缩 / SimpleZip”为本项目名称，与原 7-Zip 作者无关。