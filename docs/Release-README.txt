简单压缩 26.06（SimpleZip，WPF 版）
====================================

基于 7-Zip 26.06 引擎与原生资源管理器 Shell 扩展的 Windows 压缩软件。
界面采用 WPF（.NET Framework 4.6.2）+ WPF-UI 4.3 实现，Win11 Fluent 2 风格、
冷青强调色、默认简体中文，支持浅色、深色与跟随系统主题，压缩包使用默认图标。

系统要求
--------
- Windows 10 / Windows 11（x64）
- .NET Framework 4.6.2 或更高版本（Windows 10/11 系统自带，无需额外安装）
- 安装文件关联与资源管理器右键菜单需要管理员权限

安装
----
推荐使用安装程序 SimpleZip-Setup-26.06.exe：

1. 双击运行安装程序，确认 UAC 提权后自动安装到 C:\Program Files\SimpleZip，
   无许可页、目录选择页、开始菜单组页、选项页、欢迎页、就绪页与完成页，
   进度条结束后即安装完成。
2. 安装器自动写入 24 个压缩包扩展名关联与 7-zip.dll 原生 Shell 扩展，
   清理 HKCU\Software\Classes 下旧的同名覆盖注册，并在注册成功后重启
   资源管理器，右键菜单、多选压缩与压缩包双击关联立即可用，无需手动运行命令。
3. 安装器自动创建开始菜单快捷方式（简单压缩、修复压缩包关联与右键菜单、卸载）。
4. 安装器会写入默认主题：HKCU\Software\SimpleZip\Theme = light（字符串）；
   已有用户设置不覆盖。
5. 若之后需要重新注册，可使用：
   - 主窗口“工具(T) -> 修复压缩包关联与右键菜单”
   - 开始菜单“修复压缩包关联与右键菜单”（会请求管理员权限）
   - 命令行（管理员）：SimpleZip.exe --register-assoc（完成后自动重启资源管理器）

也可直接解压便携版 SimpleZip-26.06-win64.zip 后运行 SimpleZip.exe；
便携版需要手动以管理员身份运行一次 SimpleZip.exe --register-assoc 以启用
资源管理器右键菜单和文件关联。

卸载
----
通过“设置 -> 应用 -> 已安装的应用 -> 简单压缩”或开始菜单卸载快捷方式卸载。
卸载会自动清理：
- 24 个压缩包扩展名的 7-Zip.<ext> ProgID 与默认关联
- 7-zip.dll 原生 Shell 扩展的 CLSID、Approved 与 ContextMenuHandlers 注册
- 安装目录中的程序文件
卸载时会询问是否保留用户偏好（HKCU\Software\SimpleZip 下的主题、压缩与解压默认项等），
选择“否”会一并删除。

文件说明
--------
SimpleZip.exe                         主程序（WPF 界面）
SimpleZip.exe.config                  .NET Framework 启动配置
Wpf.Ui.dll / Wpf.Ui.Abstractions.dll  WPF-UI 4.3 界面控件库
System.*.dll                          WPF-UI 的 .NET Framework 运行依赖
7z.dll                                7-Zip 26.06 编解码引擎
7z.exe                                7-Zip 命令行引擎（压缩/解压/测试任务）
7-zip.dll                             原生资源管理器 Shell 扩展
Lang\zh-cn.txt                        简体中文语言文件
icons\style1.ico                      默认压缩包图标
License.txt                           7-Zip LGPL 许可文本
WPF-UI-LICENSE.txt                    WPF-UI MIT 许可文本
WPF-UI-ThirdPartyNotices.txt          WPF-UI 第三方声明
README.txt                            本说明

主要功能
--------
- 主窗口：标题栏、菜单栏、大图标工具栏、导航/地址栏、详细信息文件列表、状态栏。
  支持后退/前进/向上、地址栏输入路径跳转、文件夹与压缩包内部浏览、
  双击压缩包由本软件打开、文件列表排序（文件夹优先）。
- 工具栏：添加、解压到、测试、复制、移动、删除、信息。
- 添加到压缩文件：格式 7Z / ZIP / TAR / TAR.GZ / XZ / BZ2，压缩等级 0~9，
  更新方式（添加并替换 / 仅添加新文件），排除通配符，线程数，7Z 字典/单词大小，
  AES-256 密码加密（7Z / ZIP）。
- 解压到指定文件夹：显示压缩包摘要，目标目录选择，覆盖策略（覆盖前询问 / 覆盖所有 /
  跳过已存在 / 自动重命名），路径模式（保留完整路径 / 无路径），解压密码，
  解压后打开目标文件夹。
- 一键解压前探测：包内文件数超过 5 个，或解压后超过 20 GB，或超过 4 GB 且压缩比高于
  100:1（疑似压缩炸弹）时弹出中文确认框；确认框会自动置前显示。
- 进度窗口：大号百分比、已处理/总大小、圆角进度条、速度、已用时间、剩余时间、
  当前文件；支持暂停/继续与取消；完成后可打开文件夹。
- 资源管理器集成：
  · 右键文件/文件夹（含多选混合选择）“简单压缩”子菜单
  · “添加到压缩包...”打开新的 WPF 压缩对话框，多个选中项会压成一个包
  · “添加到 <名称>.7z / .zip”一步生成一个包
  · 右键压缩包“用简单压缩打开”“解压到指定文件夹...”“解压到当前文件夹”等
  · 压缩包子菜单末尾提供“指定格式打开”二级菜单；不提供邮件压缩项
  · 压缩包图标固定使用默认样式，安装/修复关联时保持默认图标
  · 24 个扩展名：7z、zip、rar、tar、gz、tgz、bz2、tbz、tbz2、xz、txz、cab、
    iso、wim、lzh、arj、cpio、deb、rpm、vhd、vhdx、dmg、msi、001
- 设置窗口（工具 -> 设置...）：
  · 外观：浅色 / 深色 / 跟随系统
  · 压缩默认项：默认格式与默认压缩等级
  · 解压默认：默认覆盖策略与默认解压位置（压缩包同名子文件夹 / 压缩包所在文件夹）
  · 文件关联与右键菜单：查看生效数量，一键修复/重新注册（自动请求管理员权限）
  · 关于：版本、引擎与许可信息
- 主题：工具 -> 主题 -> 浅色 / 深色 / 跟随系统；默认浅色，偏好保存在
  HKCU\Software\SimpleZip\Theme（light / dark / system）。
- 主窗口、压缩/解压对话框、进度窗口、确认框与设置窗口均适配浅色与深色主题；
  Win11 上使用 DWM 圆角窗口，Win10 上退化为纯色 Fluent 背景。

命令行
------
SimpleZip.exe --register-assoc        注册/修复 24 个关联与 Shell 扩展（管理员）
SimpleZip.exe --unregister-assoc      移除关联与 Shell 扩展（管理员）
SimpleZip.exe --assoc-status          查询已生效关联数量（退出码 0~24）
SimpleZip.exe --theme light|dark|system 设置默认主题
SimpleZip.exe "<压缩包路径>"           启动主窗口并打开该压缩包
SimpleZip.exe "<文件夹路径>"           启动主窗口并打开该文件夹
非管理员执行需要管理员权限的命令时，程序会自动请求 UAC 提权；
如果取消 UAC 或无法提权，会给出明确提示。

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

授权
----
本程序基于 Igor Pavlov 的 7-Zip 26.06（GNU LGPL v2.1+，含 unRAR restriction）。
修改后的 7-Zip 对应源码位于本仓库 7zip 目录；二进制随包附带 License.txt。
WPF-UI 4.3 基于 MIT 许可（详见 WPF-UI-LICENSE.txt / ThirdPartyNotices）。
“简单压缩 / SimpleZip”为本项目名称，与原 7-Zip 作者无关。