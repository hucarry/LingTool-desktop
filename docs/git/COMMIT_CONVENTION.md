# Git 提交规范（中文强制）

> **核心原则：本项目所有 Git 提交信息（Commit Message）必须使用中文撰写。**
> `type` 与 `scope` 使用英文小写标识符，冒号后的提交标题、正文说明与破坏性变更说明**一律使用规范中文**，禁止提交纯英文或无意义的提交信息（如 `fix bug`、`update`、`wip`）。

---

## 1. 提交格式

采用 **Conventional Commits（约定式提交）** 的中文规范变体：

```text
<type>(<scope>): <中文简述>

[可选：中文详细说明，解释本次修改的动机、背景与影响范围]

[可选：关联信息或破坏性变更，例如：BREAKING CHANGE: ...]
```

### 格式约束

- `<type>`：**必填**，全小写英文，见下方类型表。
- `(<scope>)`：**可选**，全小写英文或短横线分隔，用于标识受影响的功能模块。
- `: `：英文冒号后跟一个半角空格。
- `<中文简述>`：**必填**，必须包含中文，建议不超过 **50 个汉字**，使用动词开头（如“新增”、“修复”、“优化”、“重构”），末尾**不加句号**。

---

## 2. Type 类型说明

| Type | 含义 | 适用场景 |
| :--- | :--- | :--- |
| `feat` | 新功能 | 新增业务功能、页面、接口或平台能力 |
| `fix` | 问题修复 | 修复 Bug、异常崩溃、边界条件或 UI 错位 |
| `docs` | 文档变更 | 新增、修改或归档 `docs/`、`README.md` 等文档 |
| `refactor` | 代码重构 | 既非新增功能也非修 Bug 的内部结构调整 |
| `perf` | 性能优化 | 提升启动速度、降低内存占用或优化渲染性能 |
| `test` | 测试相关 | 新增或修改单元测试、契约测试、E2E 测试 |
| `build` | 构建与打包 | 修改 `build.ps1`、`publish.ps1`、依赖版本或打包脚本 |
| `ci` | 持续集成 | 修改 `.github/workflows/` 等 CI/CD 配置 |
| `style` | 代码格式 | 仅涉及空格、缩进、Prettier/ESLint 格式调整 |
| `chore` | 日常杂务 | 修改 `.gitignore`、工具配置等非业务代码维护 |
| `revert` | 回滚提交 | 回滚先前的某次提交（如 `revert: 回滚“feat(plugins): ...”`） |

---

## 3. Scope 作用域建议（结合 ToolHub 模块）

| Scope | 对应模块 |
| :--- | :--- |
| `app` | `ToolHub.App` 宿主启动、生命周期、窗口与 DI 注册 |
| `bridge` | 前后端桥接协议、`Messages.cs`、`MessageRouter` 及类型生成 |
| `registry` | `ToolRegistry`、SQLite 持久化与 `tools.json` 镜像 |
| `process` | `ProcessManager` 直接运行与 `RunHistoryStore` 运行历史 |
| `terminal` | `TerminalManager`、PTY 伪终端与前端分屏终端 |
| `plugins` | `.toolhub` 插件安装、升级、回滚与导出 |
| `runtimes` | `PluginEnvironmentService` 隔离环境与便携 Python 运行时 |
| `workflows` | `WorkflowService` 工作流编排、队列与批量执行 |
| `ai` | AI 设置、聊天助手与 `ToolAssistantService` |
| `frontend` | `frontend/` 通用视图、Store、样式与国际化 |
| `docs` | 文档结构、规范与使用说明 |
| `build` | `build.ps1`、`publish.ps1`、CI 与依赖管理 |

---

## 4. 正反示例

### 推荐示例

```text
feat(plugins): 支持 .toolhub 插件包一键回滚到上一版本
```

```text
fix(terminal): 修复分屏终端切换焦点时输入目标未同步的问题
```

```text
refactor(bridge): 统一平台请求错误码并同步生成前端类型常量
```

```text
docs(git): 新增中文 Git 提交规范并重组 docs 目录结构

- 按架构、功能、Git 规范与历史归档重新划分 docs 目录
- 强制约定 Git 提交标题与正文必须使用中文撰写
```

### 禁止示例

```text
# 错误：使用纯英文提交
feat(plugins): add plugin rollback support

# 错误：缺少 type，描述过于模糊
update code / fix bug / 修改了一些文件

# 错误：标题末尾带句号或过长
fix(app): 修复了程序关闭的时候可能会因为后台任务没有取消而导致崩溃的问题。
```

---

## 5. 本地自动校验（可选）

团队成员可在本地 `.git/hooks/commit-msg` 中启用以下校验逻辑，在提交时自动拦截非中文或格式不合规的提交信息：

```powershell
#!/usr/bin/env pwsh
$msgFile = $args[0]
$firstLine = (Get-Content -Path $msgFile -Encoding UTF8 | Where-Object { $_ -and -not $_.StartsWith('#') } | Select-Object -First 1)

if (-not $firstLine) {
    Write-Error "提交失败：提交信息不能为空。"
    exit 1
}

$pattern = '^(feat|fix|docs|style|refactor|perf|test|build|ci|chore|revert)(\([a-z0-9-]+\))?: .+$'
if ($firstLine -notmatch $pattern) {
    Write-Error "提交失败：格式不符合 '<type>(<scope>): <中文简述>'。当前内容：$firstLine"
    exit 1
}

$subject = ($firstLine -split ': ', 2)[1]
if ($subject -notmatch '[\u4e00-\u9fa5]') {
    Write-Error "提交失败：提交描述必须包含中文。当前内容：$firstLine"
    exit 1
}
```
