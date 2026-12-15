# EP1Kit 1.8.0 · 你的本地开发工具箱

在 Windows 上管理开发工具、本地服务和 Docker 容器。可以为旧项目保留一套 MySQL，在同一台电脑上安装另一套版本，并从多个终端标签分别进入容器。

**die in ep1** · [使用说明](使用说明.md) · [迭代计划](ROADMAP.md) · [第三方软件声明](EP1Kit/ThirdPartyNotices.txt)

## 现在可以做什么

| 入口 | 适用范围 | 主要操作 |
| --- | --- | --- |
| 快速搭建 | 本机 Docker Desktop 的 Linux 容器 | 并发安装 MySQL、Redis、RabbitMQ 和 Nginx，查看和切换服务版本 |
| 专用管理页 | 由 EP1Kit 安装并验证身份的本地实例 | 管理 MySQL 数据、测试和回滚 Nginx 配置、查看 RabbitMQ 队列 |
| Docker 管理 | 本机全部容器，默认折叠 EP1Kit 服务 | 拉取镜像、创建容器、启停、查看日志、打开多标签交互终端 |
| 开发环境 | Windows 原生 JDK、Node.js、Go、PHP、npm、Composer 等 13 种工具 | 检查更新、校验下载、并存安装、选择终端版本 |
| Windows 服务 | 本机已接入的服务 | 查看状态、启动、停止、重启 |

切换 MySQL 版本会使用独立的数据目录，跨版本带数据需要另外迁移。开发工具的版本选择默认只作用于 EP1Kit 新开的终端，写入 Windows 用户环境变量前会预览、确认并备份。

## 开发与构建

使用 Windows x64 和 .NET 8 SDK。项目基于 WPF、MySqlConnector 2.6.2 和 Microsoft.Web.WebView2 1.0.3650.58。开发工具管理无需安装 Docker。要使用容器功能，请启动本机 Docker Desktop 的 Linux 容器引擎。

在仓库根目录打开 PowerShell。第一次还原需要能访问 NuGet 官方源或已缓存的依赖。

```powershell
dotnet build .\EP1Kit\EP1Kit.csproj -c Release
dotnet run --project .\EP1Kit\EP1Kit.csproj -c Release --no-build
# 退出程序后，按需生成包含 .NET 桌面运行时的单文件程序
.\build.ps1
```

发布程序位于 `publish\EP1Kit.exe`。开发工具徽标取自 [Devicon](https://devicon.dev/)，由 `@iconify-json/devicon` 1.2.91 提供。`EP1Kit\ToolIcons` 内的 13 个 PNG 会随 WPF 资源一起编译，运行时无需连接图标服务。第三方许可随程序嵌入，原文位于 `EP1Kit\ThirdPartyNotices.txt`。

内嵌容器终端需要本机安装 [Microsoft Edge WebView2 运行时](https://developer.microsoft.com/zh-cn/microsoft-edge/webview2/)。构建时会把 `EP1Kit\TerminalAssets` 中的 HTML、CSS、终端脚本、[xterm.js](https://xtermjs.org/docs/api/terminal/classes/terminal/) 6.0.0 和 `@xterm/addon-fit` 0.11.0 编入程序集。源码包已带这些资源，不需要额外运行 npm 或启动网页服务。

## 模块

| 文件 | 功能 |
| --- | --- |
| Domain.cs、Workspace.cs | 服务目录、安装记录、工作目录切换、日志、端口、归档复制和校验 |
| Runner.cs | 本机 Docker、镜像准备、身份核验、就绪检查、实例生命周期 |
| InstallBatch.cs、InstallView.cs | 最多同时安装四项，隔离各项的下载取消、阶段更新和完成结果 |
| VersionSwitch.cs、VersionDialog.cs | 按实例维护独立版本，切换端口对应的容器，校验启动状态并处理回退 |
| ClosePrompt.cs、SystemTray.cs、App.xaml.cs | 关闭确认、系统托盘、资源管理器重启后恢复图标、再次启动唤回窗口、退出保护 |
| Native.cs | Windows 服务枚举与启停，仅用于首页 |
| Nginx.cs、SiteAdmin.cs | 本地站点目录、配置预检、备份和回滚 |
| LocalAdmin.cs | 本机实例验证、MySQL 数据管理、RabbitMQ HTTP API |
| MainWindow.xaml.cs、Dialogs.cs、Shop.cs、SystemPages.cs | 首页、安装、详情、运行环境和设置 |
| ToolsPage.cs、DataPanels.cs | 专用面板、实例选择和数据表格 |
| DockerPage.cs、DockerManager.cs、DockerDialogs.cs | 本机容器、镜像、操作对话框及终端入口 |
| TerminalPage.cs | 容器选择、标签切换、Shell 选择、快捷键与粘贴确认 |
| ContainerTerminal.cs | 本机 Docker Engine 的交互式 exec 会话、双向终端数据流、行列调整与独立终端 |
| TerminalSessions.cs、TerminalAssets | WebView2 与 xterm.js 的消息收发、各标签的输入输出、连接状态和会话清理 |
| DevTools.cs、DevPage.cs、DevDialogs.cs | Windows 开发工具检测、路径选择、独立终端和用户变量预览 |
| ToolDownloads.cs | 版本列表、已安装版本比较、依赖预览、安装进度和终端切换入口 |
| ToolCatalog.cs | Windows x64 发行信息、HTTPS 发布源与重定向检查、校验值读取 |
| ToolInstaller.cs | 依赖匹配、SHA-256 或 SHA-512 校验、临时目录解压、入口检查与安装标记 |
| UserEnvironment.cs | 用户环境变更计划、冲突检测、加密备份、回滚和恢复 |
| Preferences.cs、SettingsPage.cs、SettingsTools.cs | 独立的用户偏好数据、保存、备份与恢复 |
| App.xaml、MainWindow.xaml、Ui.cs | 主窗口、样式与图标 |

## 多标签容器终端

每个标签独立创建一个带伪终端的 Docker exec 会话。连接前通过 `DockerManager.Current` 复核容器 ID、名称和镜像 ID，只允许连接本机运行中的 Linux 容器。内嵌会话经 `docker_engine` 命名管道调用 Docker Engine API，启用 `Tty` 和双向字节流，Shell 限定为 `/bin/sh`、`/bin/bash`。调整窗口尺寸时，前端计算新行列数，后端调用该会话的 resize 接口。独立终端由 Docker CLI 另开 [docker exec -it](https://docs.docker.com/reference/cli/docker/container/exec/) 会话。

WPF 使用一个 WebView2 控件承载多个 xterm.js 实例。控件从嵌入资源读取页面，宿主按来源、标签 ID 和连接代次匹配消息。容器输出通过终端字节流显示，每个标签收到 xterm.js 完成写入的确认后才继续读取下一块数据。切换页面和收起到托盘会保留会话。重新连接会创建新的 Shell，退出程序后不恢复旧会话。

## 工具安装机制

打开「下载与更新」时，程序最多并发查询 4 种工具。每种工具的可用版本列表在内存中缓存 10 分钟，可手动刷新。JDK、Node.js 等工具还能并行获取多个版本分支。普通本机扫描不查询发布源。

下载首先写入 `downloads\tools\<工具>\` 下的临时文件，通过发布源提供的摘要校验后才改为正式文件名。安装程序再次校验同一文件流，从 ZIP、NuGet、tgz 或 PHAR 文件提取内容，检查相对路径、文件大小和命令入口，在临时目录生成必要的启动脚本与 `.ep1kit-tool.json`，最后把该目录移动到 `tools\<工具>\<版本>\`。安装 npm 等工具时不会调用 npm 生命周期脚本。

版本扫描读取安装标记、路径与版本信息，不执行扫描到的工具。切换工作目录时通过 `Options.ToolRoots` 保留之前的工具位置。此列表独立于偏好备份。选择「用于终端」只更新工作区的版本选择，修改 Windows 用户变量仍需单独预览、备份和确认。

## 兼容旧版

旧版的工作区指针、单实例互斥量、sp- 实例名前缀、磁盘标记、Redis 密码变量和 io.stackport.* 容器身份标签保留兼容。升级不会重命名容器或重建数据卷。旧版保存的 `CloseMode = "minimize"` 会沿用为收起到系统托盘。更新程序时先完全退出旧进程。单文件发布会完整解压依赖，避免运行中按原 EXE 路径延迟读取组件。

## 测试

首次验证可先运行下方第一条 ToolCheck 命令。其余测试按需要单独执行。涉及容器的集成测试会操作本机 Docker 引擎，使用随机实例名和本机测试端口，可能下载缺失镜像。测试完成后按标签校验并清理临时容器。测试目录和预览图片保留在运行命令的目录下，请在可丢弃的开发目录运行，避免分享包含本机信息的图片和日志。

### 开发工具

```powershell
dotnet run --project .\ToolCheck -c Release
dotnet run --project .\ToolCheck -c Release -- --online
dotnet run --project .\ToolCheck -c Release -- node npm php composer
dotnet run --project .\Preview -c Release -- --downloads
```

- `ToolCheck` 默认在当前目录下创建独立的 `toolcheck-*` 工作区，使用测试包检查路径越界、摘要不符、重复安装、版本约束与临时文件清理。项目还原完成后，这组测试无需联网。
- `--online` 会读取全部 13 种工具的版本信息。指定工具名时，会实际下载并安装这些工具，再扫描并核对版本。可选名称为 `jdk node go php npm composer python dotnet pnpm yarn maven gradle git`。可用 `--cache=先前的测试工作区路径` 复用下载包，仍会联网获取版本与摘要。测试目录保留包和解压内容，运行前请检查剩余空间。
- `Preview --downloads` 在隐藏的 WPF 窗口检查版本列表、取消检查、依赖计划和 PHP 运行库提示。测试会在隔离工作区下载并安装 Composer，验证保留当前选择、显式切换和更换工作目录后重新发现工具。完整流程需要可访问的发布源和本机已有的独立 Composer。

### 窗口、设置与服务

```powershell
dotnet run --project .\Check -c Release -- .\check-run
dotnet run --project .\Preview -c Release -- e2e
dotnet run --project .\Preview -c Release -- --close
dotnet run --project .\Preview -c Release -- --dev
dotnet run --project .\Preview -c Release -- --prefs
dotnet run --project .\Preview -c Release -- --docker
dotnet run --project .\Preview -c Release -- --terminal
dotnet run --project .\PanelCheck -c Release -- --docker
dotnet run --project .\PanelCheck -c Release
dotnet run --project .\PanelCheck -c Release -- --mixed
dotnet run --project .\PanelCheck -c Release -- --versions
dotnet run --project .\PanelCheck -c Release -- --other-versions
```

Check 可在目录参数后附加 mysql、redis、rabbitmq、nginx 来指定服务。Preview 验证工作目录、Nginx 安装和归档复制。`--close` 需要可用的 Windows 桌面和系统托盘，验证关闭确认、普通最小化、托盘图标注册与移除、恢复、取消、草稿保留和操作期间的退出保护。PanelCheck 在隐藏的 WPF 窗口同时安装四个临时实例，核对各容器启动时间、就绪状态和落盘记录，再验证三个管理面板。测试会添加一条仅存在于界面内存中的 Windows 服务记录，确保它没有管理入口。它不会创建或操作系统服务。

`--mixed` 单独验证批内重名与端口冲突、单个端口被占用时的结果展示，以及取消一项时其他服务的安装和配置写入。

`--versions` 测试 MySQL 8.4、8.0、5.7 的同端口切换、原表保留、独立数据目录、自启动策略、停止状态、管理页跳转和失败回退。故障测试只对临时实例使用错误的测试凭据。 `--other-versions` 测试 Nginx、Redis、RabbitMQ 切换后再返回原容器。

`Preview --dev` 验证检测、版本选择和终端构造。环境变量测试使用内存对象与隔离目录中的 DPAPI 备份，不写当前用户注册表。测试机需有 JDK 或 Node.js，有多套 Node.js 时还会测试 npm 配对。 `Preview --prefs` 验证四个偏好页、设置持久化、备份恢复、服务接入和窗口行为。测试只修改临时工作区的接入列表。

`Preview --docker` 读取本机容器和镜像并检查布局，需要可用的本机 Linux 容器引擎。`PanelCheck --docker` 拉取 `nginx:alpine`，在随机命名的测试容器中验证创建、回环端口、两个独立伪终端、方向键、Ctrl+C、窗口缩放、日志、启停和重启。测试结束时核对容器标识并清理该容器。

`Preview --terminal` 需要 Windows 桌面、WebView2 运行时、可用的本机 Docker Linux 引擎和已下载的 `nginx:alpine` 镜像。缺镜像时先在「Docker 管理 → 镜像」中拉取。请单独运行此测试，不要附加 `real` 参数。

该测试在独立工作区启动两个临时容器，使用三个标签验证交互式输入、Ctrl+C、同一容器的独立 Shell、跨容器切换、切出页面后保留工作目录与变量、行列数变化、退出和重连。测试输出 `preview-terminal.png` 和 `preview-terminal-small.png`，完成后复核容器身份并清理测试容器。
