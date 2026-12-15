# ToolHub 架构与维护约束

本文档描述当前有效的架构边界。新增功能应优先遵循这里的约束，而不是直接扩展入口类或桥接单例。

## 运行时结构

```text
Vue View / Component
        |
Pinia Store / Composable
        |
frontend/src/services/bridge.ts
        |
Photino WebMessage
        |
MessageRouter -> feature MessageHandlers
        |
Registry / Process / Terminal / Python / AI / Diagnostics services
        |
tools.db / AppData / child processes / PTY / HTTP
```

项目采用模块化单体。当前规模下不拆分后端程序集；功能代码按 Catalog、Execution、Terminal、Python、AI、Diagnostics 归属，只有出现独立发布、跨应用复用或团队所有权边界时才拆程序集。

## 依赖方向

- Vue 组件只能通过 Store 或 Composable 发起业务操作。
- Store 通过 `bridge.ts` 与宿主通信，不直接访问 `window.external`。
- `MessageRouter` 只负责解析、关联和分派，不承载业务逻辑。
- MessageHandler 负责协议适配，业务规则放在服务或纯函数中。
- 进程和终端执行必须共用 `RunCommandBuilder` 的解析结果。
- 文件、网络、PTY 和进程 API 属于基础设施边界，应通过服务隔离。

## 插件与 Python 运行时

- 工具命令拼装由 `RunCommandBuilder` 统一负责，若卡片未指定 `cwd`，系统会自动将 `tool.Path` 所在文件夹解析为默认工作目录。
- 针对 Python 工具，启动时自动注入 `PYTHONPATH` 环境变量。发布版便携 Python 通过 `Lib/site-packages/toolhub.pth` 自动将脚本目录、当前工作目录及 `PYTHONPATH` 补入 `sys.path`，突破嵌入式 Python 的隔离模式限制。
- 插件编写规范与代码模板详见 [`docs/features/PYTHON_PLUGIN_BEST_PRACTICES.md`](../features/PYTHON_PLUGIN_BEST_PRACTICES.md)。

## 桥接协议

前端为每个请求自动生成 `requestId`，宿主通过 `MessageContext` 自动把它附加到该请求产生的响应。

错误响应结构：

```json
{
  "type": "error",
  "requestId": "...",
  "code": "operationFailed",
  "operation": "toolCatalog",
  "message": "...",
  "details": "..."
}
```

前端只能根据稳定的 `code` 和 `operation` 改变业务状态，禁止根据英文错误文案进行分支。新增消息类型时：

1. 在 `ToolHub.App/Models/Messages.cs` 增加常量。
2. 在 Incoming/Outgoing 模型中增加载荷。
3. 在对应功能的 MessageHandler 注册路由。
4. 运行 `npm run generate:bridge-types`。
5. 更新前端 `FrontMessage` 或 `BackMessage` 联合类型及契约测试。

## 后台任务与关闭

MessageHandler 禁止直接使用未跟踪的 `Task.Run`。AI、Python、终端、诊断和进程停止操作必须通过 `BackgroundTaskSupervisor` 启动，并把收到的 `CancellationToken` 传播到底层 I/O。

关闭顺序固定为：

1. 停止接收新的后台任务。
2. 取消并限时等待已登记任务。
3. 关闭 PTY 和子进程。
4. 释放依赖容器并刷新日志。

不得通过 `Environment.Exit` 绕过正常释放流程。

## 本地持久化

`tools.db` 是工具注册表和运行历史的唯一事实源，使用 SQLite WAL 和事务写入；`metadata.schemaVersion` 与 `runHistorySchemaVersion` 控制显式、幂等的数据库迁移，遇到未来版本必须拒绝加载。首次启动会导入同目录的旧 `tools.json` 并保留 `tools.json.bak`。异常退出时残留的 `running` 记录在下次启动标记为失败，已完成历史按配置数量裁剪。

`tools.json` 仅作为向后兼容和诊断用镜像。镜像损坏时必须从 SQLite 重建，禁止用旧 JSON 或备份反向覆盖已有数据库。诊断包通过 SQLite Backup API 导出一致性快照，不能直接复制可能仍有 WAL 数据的数据库文件。

工具路径允许合法的父目录相对路径。ToolHub 是本地命令启动器，路径是否可执行由运行时投影验证；不要把 `..` 字符串检查当作安全边界。

## 测试约束

- C# 与 TypeScript 的 `ArgsSpec` 行为由 `contracts/args-spec-cases.json` 的同一组用例约束。
- 协议常量、操作域和错误码必须保持 C#/TypeScript 一致。
- 后台功能必须覆盖取消、关闭和异常被观察的行为。
- 持久化必须覆盖迁移、空字段、未来版本拒绝和备份恢复。
- 发布前必须通过后端测试、前端测试、Lint、格式检查、生产构建和依赖漏洞审计。

## 质量命令

```powershell
dotnet test .\ToolHub.App.Tests\ToolHub.App.Tests.csproj

Set-Location frontend
npm test
npm run test:e2e
npm run lint
npm run format:check
npm run build
npm run audit
```
