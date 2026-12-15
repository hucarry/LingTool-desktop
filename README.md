# ToolHub Desktop 1.8.0

本项目是一个面向 Windows 的本地工具管理平台，用于统一管理和运行 Python、Node、命令行、可执行文件与 URL 工具。桌面宿主基于 `Photino.NET`，前端基于 `Vue 3 + Vite + Pinia`，工具注册表持久化到根目录 `tools.db`。

长期维护约束与模块边界见 [`docs/architecture/ARCHITECTURE.md`](./docs/architecture/ARCHITECTURE.md)，Python 插件开发规范见 [`docs/features/PYTHON_PLUGIN_BEST_PRACTICES.md`](./docs/features/PYTHON_PLUGIN_BEST_PRACTICES.md)，更多工程文档与 Git 中文提交规范见 [`docs/README.md`](./docs/README.md) 与 [`docs/git/COMMIT_CONVENTION.md`](./docs/git/COMMIT_CONVENTION.md)。

## 项目定位

- 统一管理本地开发工具、脚本和常用命令入口
- 提供桌面化运行入口，而不是依赖单独的本地 Web 服务
- 支持直接运行与终端运行两种模式
- 支持 Python 包管理与内置终端工作区

## 技术栈

- `.NET 10 LTS`
- `Photino.NET`
- `Vue 3`
- `TypeScript`
- `Pinia`
- `Vite`
- `xterm.js`

## 功能概览

- 支持工具类型：`python`、`node`、`command`、`executable`、`url`
- 支持 SQLite 工具注册表与运行历史，并自动迁移旧 `tools.json`
- 支持 `argsTemplate` 动态参数模板
- 支持未设置 `cwd` 时自动解算工具脚本所在目录为默认工作目录，并自动配置 Python `PYTHONPATH`
- 支持直接运行工具并查看输出日志
- 支持在内置终端中运行工具并保留交互
- 支持多终端、分屏终端与终端状态管理
- 支持选择默认 Python 路径与默认 Node 路径
- 支持查看、安装、卸载 Python 包

## 从插件到工作流

1. 在「插件管理 → 开发工作台」选择文本统计模板，以 `demo.stats` 为 ID 创建项目。检查源码，确认信任后调试，再打包。参见[工作台和 Python SDK](docs/features/PLUGIN_STUDIO.md)。
2. 切到「插件仓库」，输入打包输出目录的绝对路径，加载仓库，核对版本后确认安装。也可以加载 [HTTPS 索引](docs/features/REPOSITORY.md)。
3. 在工具页运行，参数预设按工具 ID 保存在本机。终端和工作流日志会显示 SDK 输出的结果摘要。插件可以在清单里[声明环境策略和兼容范围](docs/features/PLUGINS.md)。
4. 在[工作流](docs/features/WORKFLOWS.md)里添加已安装的工具，设置依赖、条件和并行度。定时任务只在应用打开时执行。退出前未完成的任务可从历史记录手动恢复。

## 环境要求

- Windows 10 或 Windows 11
- `.NET SDK 10.x (net10.0)`
- `Node.js 20.19+ (20.x) / >=22.12`
- `npm 9+`

## 快速开始

### 1. 安装前端依赖并构建

```powershell
cd frontend
npm install
npm run build
```

### 2. 初始化本地工具配置

仓库中提交的是示例配置 [`tools.example.json`](./tools.example.json)。首次使用时复制为本地配置：

```powershell
Copy-Item .\tools.example.json .\tools.json
```

首次启动会把 `tools.json` 导入 `tools.db` 并保留备份。两者均适合保存本机路径和私有工具配置，不应提交到仓库。

### 3. 启动桌面应用

```powershell
dotnet run --project .\ToolHub.App\ToolHub.App.csproj
```

## 一键构建

根目录提供了 [`build.ps1`](./build.ps1)，默认会执行以下流程：

1. 前端安装依赖并构建
2. 后端编译
3. 宿主回归检查
4. 启动桌面应用

直接执行：

```powershell
.\build.ps1
```

仅构建，不启动应用：

```powershell
.\build.ps1 -NoRun
```

跳过前端安装：

```powershell
.\build.ps1 -NoFrontendInstall
```

跳过宿主回归：

```powershell
.\build.ps1 -NoHostRegression
```

## 宿主回归测试

项目现在包含两套宿主测试入口：

- 标准测试工程：[`ToolHub.App.Tests/ToolHub.App.Tests.csproj`](./ToolHub.App.Tests/ToolHub.App.Tests.csproj)
- 离线回归入口：[`ToolHub.App.Tests/run-tests.ps1`](./ToolHub.App.Tests/run-tests.ps1)

其中离线脚本会编译当前 `ToolHub.App` 源码并执行回归检查，当前已覆盖：

- 协议常量稳定性
- 运行时覆盖解析
- `ToolRegistry` 配置投影
- `RunnableTool` 投影边界
- 工具运行时解析
- `MessageRouter` 错误边界
- `ProcessManager.BuildStartInfo` 命令拼装
- `TerminalManager.BuildRunCommand` Shell 拼装

手动执行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\ToolHub.App.Tests\run-tests.ps1
```

标准 `dotnet test`：
```powershell
dotnet test .\ToolHub.App.Tests\ToolHub.App.Tests.csproj
```

## 前端开发与验证

启动前端开发环境：

```powershell
cd frontend
npm install
npm run dev
```

运行前端测试：

```powershell
cd frontend
npm test
npm run install:e2e
npm run test:e2e
```

执行前端代码规范检查（ESLint）：

```powershell
cd frontend
npm run lint
```

执行前端代码格式化（Prettier）：

```powershell
cd frontend
npm run format
```

执行前端生产构建：

```powershell
cd frontend
npm run build
```

前端构建产物会输出到 [`ToolHub.App/wwwroot`](./ToolHub.App/wwwroot)。

## 桥接协议常量生成

前端桥接协议常量不再手工维护两份，当前以宿主侧 [`ToolHub.App/Models/Messages.cs`](./ToolHub.App/Models/Messages.cs) 为单一来源，由生成脚本自动产出前端常量文件。

生成入口：

```powershell
cd frontend
npm run generate:bridge-types
```

生成文件：

- [`frontend/src/types/bridgeMessageTypes.generated.ts`](./frontend/src/types/bridgeMessageTypes.generated.ts)

说明：

- `npm run dev`
- `npm test`
- `npm run build`

以上命令都会先自动执行一次协议常量生成。

维护约束：

- 如需新增或修改宿主桥接消息，请优先修改 [`ToolHub.App/Models/Messages.cs`](./ToolHub.App/Models/Messages.cs)
- 不要直接手改 [`frontend/src/types/bridgeMessageTypes.generated.ts`](./frontend/src/types/bridgeMessageTypes.generated.ts)
- [`frontend/src/types/bridgeMessageTypes.ts`](./frontend/src/types/bridgeMessageTypes.ts) 仅保留前端本地常量与生成结果的统一导出

## 发布

根目录提供了 [`publish.ps1`](./publish.ps1)，默认流程如下：

1. 前端安装与构建
2. 后端 `Debug` 编译
3. 宿主回归检查
4. `dotnet publish`
5. 可选下载并打包 python.org 官方 embeddable Python 与 pip

直接发布：

```powershell
.\publish.ps1
```

常用参数：

```powershell
.\publish.ps1 -Runtime win-x64 -Configuration Release
.\publish.ps1 -NoFrontendInstall
.\publish.ps1 -NoFrontendBuild
.\publish.ps1 -NoHostRegression
.\publish.ps1 -OpenOutput
.\publish.ps1 -NoBundlePortablePython
.\publish.ps1 -NoBundlePortablePip
.\publish.ps1 -PortablePythonVersion 3.12.10
.\publish.ps1 -PortablePythonZipPath C:\runtime\python-3.12.10-embed-amd64.zip
.\publish.ps1 -MaxPortablePythonSizeMB 350
```

推荐发布命令：

```powershell
.\publish.ps1 -Runtime win-x64 -Configuration Release
.\publish.ps1 -Runtime win-x64 -Configuration Release -PortablePipIndexUrl https://pypi.tuna.tsinghua.edu.cn/simple
.\publish.ps1 -Runtime win-x64 -Configuration Release -NoBundlePortablePython
```

## 发布规范

当前发布规范以 [`publish.ps1`](./publish.ps1) 为准，核心约束如下：

- 仅支持 Windows 运行时，发布 RID 可使用 `win-x64`、`win-x86` 或 `win-arm64`
- 发布时必须分发整个输出目录，不能只拷贝单个 `.exe`
- `tools.db` 应放在发布目录内，与应用一起分发；首次部署也可放置 `tools.json` 作为导入源
- 工具的 `path`、`cwd`、`runtimePath` 优先使用相对路径，基准目录为注册表所在目录
- 若启用便携 Python 打包，推荐 Python 工具写法为 `runtimePath: "python\\python.exe"`
- 默认 Python 来源是 python.org 官方 embeddable ZIP，不复制本机 Conda、venv 或完整 Python 安装；可用 `-PortablePythonZipPath` 指向预先校验的离线 ZIP
- 便携运行时只包含标准库、pip 和后续安装到 `python` 目录的包，发布前应检查 `release-manifest.txt` 和目录体积
- 发布默认设置 350 MB 的 Python 体积门禁，超过时失败；可用 `-MaxPortablePythonSizeMB` 显式调整
- 若未打包 Python，则 Python 工具必须依赖目标机器已有解释器，或显式指定其他有效 `runtimePath`
- 若启用便携 Python 且启用 pip，pip 仅保证安装到发布目录下的 `.\\python`
- `publish.ps1` 不会自动打包 Node.js；Node 工具仍依赖目标机器的 `node.exe` 或显式 `runtimePath`

工具执行的信任边界、路径检查、配置导入风险和权限建议见 [`docs/architecture/SECURITY_MODEL.md`](./docs/architecture/SECURITY_MODEL.md)。

发布完成后，输出目录内会生成 `release-manifest.txt`，用于记录本次发布使用的运行时和分发约束。

## 工具注册表配置

应用运行时以根目录 `tools.db` 作为工具注册表。旧版 `tools.json` 会在首次运行时自动导入；后续 JSON 文件仅作为兼容镜像，不再是事实源。

最小示例：

```json
{
  "schemaVersion": 1,
  "tools": [
    {
      "id": "demo_py",
      "name": "Python 示例",
      "type": "python",
      "path": "Tools/testdemo.py",
      "cwd": "Tools",
      "argsTemplate": "--date {date}",
      "tags": ["demo", "python"]
    }
  ]
}
```

字段说明：

- `id`：工具唯一标识
- `name`：显示名称
- `type`：工具类型，支持 `python`、`node`、`command`、`executable`、`url`
- `path`：脚本路径、命令名、可执行文件路径或 URL
- `runtimePath`：`python` / `node` 工具的可选运行时路径
- `cwd`：工作目录
- `argsTemplate`：参数模板，支持 `{placeholder}` 占位符
- `tags`：标签列表
- `description`：可选说明

说明：

- 相对路径会按项目根目录或配置基目录解析
- `url` 类型仅支持 `http://` 和 `https://`
- `argsTemplate` 中的占位符会在前端自动生成输入项
- 本地开发建议参考 [`tools.example.json`](./tools.example.json)
- 发布产物建议参考 [`tools.publish.example.json`](./tools.publish.example.json)

## 目录结构

```text
.
├─ ToolHub.sln
├─ build.ps1
├─ publish.ps1
├─ tools.example.json
├─ frontend/
│  ├─ package.json
│  ├─ vite.config.ts
│  └─ src/
├─ ToolHub.App/
│  ├─ Program.cs
│  ├─ MessageRouter.cs
│  ├─ MessageRouting/
│  ├─ Catalog/           # 工具注册与快照
│  ├─ Execution/         # 进程与运行记录
│  ├─ Terminals/         # 交互终端
│  ├─ Packages/          # Python 包管理
│  ├─ Plugins/           # 插件生命周期与版本兼容
│  ├─ Environments/      # 隔离环境
│  ├─ Development/       # 开发工作台与内置模板
│  ├─ Repositories/      # 本地和远程仓库
│  ├─ Workflows/         # 计划、队列、执行和恢复
│  ├─ Models/
│  ├─ Utils/
│  └─ wwwroot/
└─ ToolHub.App.Tests/
   ├─ HostRegressionTests.cs
   ├─ HostRegressionSuiteTests.cs
   ├─ ToolHub.App.Tests.csproj
   ├─ ToolHub.GlobalUsings.cs
   └─ run-tests.ps1
```

## 架构说明

### 1. 通信架构图

本项目采用基于 `Photino` 桥接协议的双向事件驱动架构，前端与宿主（.NET 后端）通过 JSON 消息进行异步通信，详细的数据交互流程如下：

```mermaid
sequenceDiagram
    participant FE as Vue 3 前端 (Pinia Store)
    participant Bridge as window.external
    participant Router as MessageRouter
    participant Handler as Message Routing Handler
    participant Service as 后端核心服务

    FE->>Bridge: sendMessage(JSON字符串)
    Bridge->>Router: Dispatch(MessageContext, rawMessage)
    Router->>Handler: 调用绑定的委托方法
    Handler->>Service: 执行具体业务逻辑 (如启动进程)
    Service-->>Handler: 返回执行结果/触发事件
    Handler-->>Bridge: SendMessage(OutgoingMessage)
    Bridge-->>FE: 触发前端回调处理 (更新 Store 状态)
```

### 2. 消息分发机制 (Message Routing)
- 前端发出的请求均带有一个 `type` 标识（如 `runTool`, `getTools`）。
- 宿主通过注册了 `IMessageRouteRegistrar` 的各个 Handler 对这些 `type` 进行绑定，通过 `MessageRouter` 进行派发，消除了业务耦合。
- 后端 `Messages.cs` 中定义的桥接类型常量会自动通过脚本同步生成前端的 TypeScript 声明，保证类型安全。

### 3. 后端服务分层
- **IToolRegistry**：负责 SQLite 工具定义的事务持久化、迁移和完整性校验。
- **IProcessManager**：负责直接拉起子进程进行静默运行，并实时截获 StdOut/StdErr 重定向回前端。
- **ITerminalManager**：通过 `Pty.Net` 构建底层伪终端，支持运行交互式脚本并实现多端分屏及 Resize。
- **IPythonPackageService**：负责自适应 Python 解释器查找和 pip 依赖库版本查询、安装及卸载。

### 4. 宿主模型边界
- **ToolDefinition**：工具持久化模型；复杂参数以 JSON 列保存在 SQLite 中。
- **ToolItem**：前端视图模型（含路径存在状态及有效性校验回显）。
- **RunnableTool**：运行时最小模型（剥离冗余校验，直接提供可执行进程所需的精简配置）。

## 常见问题

### 启动时提示找不到 `wwwroot/index.html`

先执行前端构建：

```powershell
cd frontend
npm install
npm run build
```

### 为什么仓库里没有提交 `tools.json` / `tools.db`

因为这些文件通常包含本机路径、解释器路径和私有工具配置，不适合直接提交到仓库。

### 工具显示路径异常或不可用

优先检查：

- `path` 是否存在
- `cwd` 是否存在
- `runtimePath` 是否存在且可用
- 是否使用了错误的相对路径基准

## 当前工程化状态

目前项目已具备以下基础门禁：

- 前端测试
- 前端生产构建
- 宿主离线回归
- 构建脚本门禁
- 发布脚本门禁
- GitHub Actions 最小 CI
- 标准 `dotnet test` 工程
- 离线回归兜底入口

下一阶段更适合继续补的是测试分层和更细粒度的宿主单元测试。
