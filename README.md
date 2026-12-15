# EP1Kit 1.10.0 · 你的本地开发工具箱

在 Windows 上管理本地服务、开发工具和 Docker 容器。为每个项目保存工具版本、服务和终端布局，开工时按配置启动。CMD、PowerShell 和容器 Shell 可以在同一窗口中使用。

**die in ep1** · [使用说明](使用说明.md) · [迭代计划](ROADMAP.md) · [第三方软件声明](EP1Kit/ThirdPartyNotices.txt)

## 现在可以做什么

点「文件 → 新建项目」选择已有的本机目录，或点「文件 → 新建终端」临时打开一个标签。用「视图 → 收起侧栏」为终端和表格腾出空间。底部状态栏左侧可进入 Docker 管理，右侧可打开当前工作目录。

| 入口 | 适用范围 | 主要操作 |
| --- | --- | --- |
| 项目管理 | 本机项目与已安装的 EP1Kit 实例 | 固定工具版本，绑定服务和 Nginx 站点，编排 1 到 6 个本机标签，检查并启动或停止项目 |
| 服务管理 | EP1Kit 实例与已接入的 Windows 服务 | 按运行状态筛选，点击端口复制地址，右键操作单个服务，批量启停，查看最近 5 条操作 |
| 快速搭建 | 本机 Docker Desktop 的 Linux 容器 | 并发安装 MySQL、Redis、RabbitMQ 和 Nginx，查看和切换服务版本 |
| 专用管理页 | 由 EP1Kit 安装并验证身份的本地实例 | 管理 MySQL 数据、测试和回滚 Nginx 配置、查看 RabbitMQ 队列 |
| Docker 管理 | 本机全部容器，默认折叠 EP1Kit 服务 | 拉取镜像、创建容器、启停、查看日志、打开多标签交互终端 |
| 开发环境 | Windows 原生 JDK、Node.js、Go、PHP、npm、Composer 等 13 种工具 | 检查更新、校验下载、并存安装、选择终端版本 |
| 终端 | CMD、Windows PowerShell、PowerShell 7、本机 Docker | 选择当前标签的工具版本，复制启动设置，切换 Shell，后台保留会话 |
| 操作日志 | 最近 300 条操作 | 按级别和关键词筛选，复制单条记录，打开日志目录 |

接入的 Windows 服务仅支持查看状态、启动、停止和重启。切换 MySQL 版本会使用独立的数据目录，跨版本带数据需要另外迁移。开发工具的版本选择默认只作用于 EP1Kit 新开的终端，写入 Windows 用户环境变量前会预览、确认并备份。

## 开发与构建

使用 Windows x64 和 .NET 8 SDK。项目基于 WPF、MySqlConnector 2.6.2 和 Microsoft.Web.WebView2 1.0.3650.58。开发工具管理无需安装 Docker。要使用容器功能，请启动本机 Docker Desktop 的 Linux 容器引擎。

在仓库根目录打开 PowerShell。第一次还原需要能访问 NuGet 官方源或已缓存的依赖。

```powershell
dotnet build .\EP1Kit\EP1Kit.csproj -c Release
dotnet run --project .\EP1Kit\EP1Kit.csproj -c Release --no-build
# 退出程序后，按需生成包含 .NET 桌面运行时的单文件程序
.\build.ps1
```

发布程序位于 `publish\EP1Kit.exe`。服务和开发工具徽标取自 [Devicon](https://devicon.dev/)，由 `@iconify-json/devicon` 1.2.91 提供。`EP1Kit\ToolIcons` 内的 PNG 会随 WPF 资源一起编译，运行时无需连接图标服务。第三方许可随程序嵌入，原文位于 `EP1Kit\ThirdPartyNotices.txt`。

内嵌本机终端使用 Windows 10 1809 及以上版本的 ConPTY。所有内嵌终端需要安装 [Microsoft Edge WebView2 运行时](https://developer.microsoft.com/zh-cn/microsoft-edge/webview2/)。构建时会把 `EP1Kit\TerminalAssets` 中的 HTML、CSS、终端脚本、[xterm.js](https://xtermjs.org/docs/api/terminal/classes/terminal/) 6.0.0 和 `@xterm/addon-fit` 0.11.0 编入程序集。源码包已带这些资源，不需要额外运行 npm 或启动网页服务。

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
| MainWindow.xaml.cs、DesktopShell.cs、HomePage.cs | 窗口与导航、顶部菜单、状态栏、服务列表与最近操作 |
| ProjectProfile.cs、ProjectsPage.cs、ProjectEditor.cs | 项目配置存取、目录和相对路径校验、工具与服务绑定、终端标签排序 |
| ProjectLaunch.cs、ProjectServices.cs | 启动前检查、服务就绪等待、共享实例与失败回退、终端启动和恢复 |
| Dialogs.cs、Shop.cs、SystemPages.cs | 服务详情与批量操作、服务商店、日志筛选、运行环境与工作目录 |
| ToolsPage.cs、DataPanels.cs | 专用面板、实例选择和数据表格 |
| DockerPage.cs、DockerManager.cs、DockerDialogs.cs | 本机容器、镜像、操作对话框及终端入口 |
| TerminalPage.cs、TerminalProfiles.cs | 统一终端页、版本栏与本机环境选择、字号、快捷键与粘贴确认 |
| LocalTerminal.cs、LocalProfiles.cs | ConPTY 与本机进程通信、独立的环境变量和 npm 入口 |
| ContainerProfiles.cs、ContainerTools.cs | 扫描容器内工具目录，选择并复核当前标签的版本 |
| ContainerTerminal.cs | 本机 Docker Engine 的交互式 exec 会话、双向终端数据流、行列调整与独立终端 |
| TerminalSessions.cs、TerminalAssets | WebView2 与 xterm.js 的消息收发、各标签的输入输出、连接状态和会话清理 |
| DevTools.cs、DevPage.cs、DevDialogs.cs | Windows 开发工具检测、路径选择、本机终端入口和用户变量预览 |
| ToolDownloads.cs | 版本列表、已安装版本比较、依赖预览、安装进度和终端切换入口 |
| ToolCatalog.cs | Windows x64 发行信息、HTTPS 发布源与重定向检查、校验值读取 |
| ToolInstaller.cs | 依赖匹配、SHA-256 或 SHA-512 校验、临时目录解压、入口检查与安装标记 |
| UserEnvironment.cs | 用户环境变更计划、冲突检测、加密备份、回滚和恢复 |
| Preferences.cs、SettingsPage.cs、SettingsTools.cs | 独立的用户偏好数据、保存、备份与恢复 |
| App.xaml、MainWindow.xaml、Ui.cs | 主窗口、样式与图标 |

## 项目管理

例如，前台项目用 Node.js 22，后台项目用 Node.js 24，两者共用 Redis。分别保存两个项目的目录和版本，勾选同一个 Redis 实例，再逐个点「启动项目」。确认后，EP1Kit 等待服务就绪，按顺序打开各自的终端。停止前台项目时，后台项目的 Redis 和终端会继续运行。

- 工具绑定记录安装路径和版本。若版本已变化或路径失效，启动检查会给出下载或重新选择的入口。工具版本只作用于项目终端，不会自动改写 Windows 环境变量或执行项目脚本。
- 项目可只开本机终端，无需 Docker。绑定服务时仅接受已验证的 EP1Kit 本机实例。选中 Nginx 配置会在启动时检查文件并运行 `nginx -t`，不改写站点。
- 已启动的服务可在项目间复用。停止项目时，只有项目启动且最后一个项目已释放的实例才会进入停止流程。停止前再次核对容器身份和启动时间，保留原本已运行或后来由外部重启的实例。
- 项目配置保存在工作目录的 `config\projects.json`，运行记录保存在 `config\project-runs.json`，后者由当前 Windows 用户的 DPAPI 保护。退出程序会结束内嵌终端，服务继续运行。再次启动可恢复项目标签或停止项目。恢复会新建 Shell，不重放命令。

## 多标签终端

从左侧「终端」新建标签，或通过「开发环境」和「Docker 管理」进入同一页面。切换「环境版本」后，可保留原会话并新建标签，或确认后仅重启当前标签。应用退出时终端随之关闭，标签配置不会写回全局偏好。

标签下方的版本栏按可用宽度显示最多 3 项工具，点击版本可直接定位到该工具，点击「+N」可查看完整清单。终端默认字号为 13 px。点击底部「Aa」可在 11 至 20 px 之间调整，按 Ctrl+0 恢复默认。字号对所有内嵌标签生效，并随工作区偏好保存。

本机标签通过 Windows ConPTY 启动 CMD、Windows PowerShell 或 PowerShell 7。每个标签保留独立的工具清单和启动目录，创建进程时单独构造 PATH、JAVA_HOME 等变量。对包含 npm CLI 的 Node.js 安装，工作区缓存中的 npm 和 npx 启动脚本按进程环境选用对应的 CLI，以避免加载另一套全局 npm。

在 Windows 11 23H2 测试机上，原生 ConPTY 在关闭标签后仍会保留已退出控制台进程的句柄，宿主退出时才会释放。关页时后台继续读取输出管道，以避免高输出程序阻塞控制台关闭。

每个容器标签独立创建一个带伪终端的 Docker exec 会话。连接前通过 `DockerManager.Current` 复核容器 ID、名称和镜像 ID，只允许连接本机运行中的 Linux 容器。内嵌会话经 `docker_engine` 命名管道调用 Docker Engine API，启用 `Tty` 和双向字节流，Shell 限定为 `/bin/sh`、`/bin/bash`。调整窗口尺寸时，前端计算新行列数，后端调用该会话的 resize 接口。独立终端由 Docker CLI 另开 [docker exec -it](https://docs.docker.com/reference/cli/docker/container/exec/) 会话。

容器标签的版本列表仅从当前容器读取，不执行扫描到的工具。连接前再次核对已选工具目录及版本。只对该次 exec 传入 Linux 环境变量，不会把 Windows 目录挂载进容器。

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

### 项目管理测试

```powershell
dotnet run --project .\Preview -c Release -- --project-editor
```

`--project-editor` 使用独立工作目录、工具元数据样例、内存中的服务记录和临时站点配置，检查版本配对、站点选择、标签顺序、取消与保存。另检查无服务项目的运行记录和工作目录切换保护。此测试不会启动 Shell 或创建容器。

集成测试需要 Windows 桌面、WebView2 和本机 Docker Linux 引擎。请提前拉取 `nginx:alpine`、`nginx:stable-alpine`、`redis:7.4-alpine`、`mysql:8.4` 镜像。先运行 `--unified` 联网下载并校验 Node.js 22 和 24，再把示例中的 `preview-1234abcd` 替换为这次测试生成的工作目录。`--projects` 会实际运行该目录下的 Node.js 和 npm，请使用自己生成的测试目录，勿使用编辑器测试的占位文件。

```powershell
dotnet run --project .\Preview -c Release -- --unified
dotnet run --project .\Preview -c Release -- --projects "--cache=.\preview-1234abcd"
```

`--projects` 使用临时 Redis、MySQL 和 Nginx 实例，检查两个项目的工具版本、起始目录、共享服务、端口冲突、缺失工具、失败回退和外部重启保护。另用站点配置验证缺失文件拦截、启动后恢复标签和保留原配置。两种项目测试都不能附加 `real` 参数。

### 窗口、设置与服务

```powershell
dotnet run --project .\Check -c Release -- .\check-run
dotnet run --project .\Preview -c Release -- e2e
dotnet run --project .\Preview -c Release -- --close
dotnet run --project .\Preview -c Release -- --maximize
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

`Preview --maximize` 在独立工作区打开内嵌 CMD，用当前显示器的工作区坐标检查最大化后的窗口四边、终端工具栏和状态栏。测试覆盖标题栏按钮、还原、系统最大化命令和托盘恢复。需要 Windows 桌面和 WebView2，无需创建容器。

`Preview --terminal` 需要 Windows 桌面、WebView2 运行时、可用的本机 Docker Linux 引擎和已下载的 `nginx:alpine` 镜像。缺镜像时先在「Docker 管理 → 镜像」中拉取。请单独运行此测试，不要附加 `real` 参数。

该测试在独立工作区启动两个临时容器，使用三个标签验证交互式输入、Ctrl+C、同一容器的独立 Shell、跨容器切换、切出页面后保留工作目录与变量、行列数变化、退出和重连。测试输出 `preview-terminal.png` 和 `preview-terminal-small.png`，完成后复核容器身份并清理测试容器。

`Preview --unified` 还需要网络以及 Node.js 官方发布源可用。此测试在独立工作区下载并校验 Node.js 22 与 24 的 Windows x64 发行包，运行真实的 Node.js 和 npm 版本命令。它会在临时容器的内存目录中构造两个模拟工具目录，检查两个 Docker 标签的路径隔离。完成后保留测试工作区及预览图，容器随测试清理。
