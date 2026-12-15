# 工作流 / Workflows · V1.8

在 `/workflows` 新建工作流，填写名称、默认变量，添加注册工具。点击“校验”查看执行顺序，再保存或运行。在队列中选择任务，展开步骤即可查看输出、错误、退出码、尝试次数和耗时。界面跟随应用的语言与主题设置。

Open `/workflows`, name a workflow, set default variables and add registered tools. Validate the execution order, then save or run. Select a job and expand a step to inspect its output, errors, exit code, attempts and elapsed time. The view follows the application language and theme.

## 三步示例 / Three-step example

假设已注册工具 `echo`，它接收 `text` 并原样输出。可将以下定义粘贴到“导入与导出”，选择“导入为副本”。如果实际工具的 ID 或参数名不同，请先替换。导入会校验并保存副本，运行需单独触发。

This example assumes a registered tool called `echo` that prints its `text` argument. Substitute your tool ID and field name as needed. Paste the definition into **Import & export** and choose **Import as copy**. Import validates and saves a new copy. Execution requires a separate action.

```json
{
  "name": "Three steps",
  "variables": { "key": "default" },
  "steps": [
    { "id": "a", "toolId": "echo", "args": { "text": "${vars.key}" } },
    { "id": "b", "toolId": "echo", "dependsOn": ["a"], "args": { "text": "${steps.a.stdout}-${steps.a.exitCode}" } },
    { "id": "c", "toolId": "echo", "dependsOn": ["b"], "args": { "text": "${steps.b.stdout}-end" } }
  ]
}
```

在“批量运行”中每行输入一个 JSON 对象，值均为字符串。先暂停队列，再入队、取消第二项并恢复。第一项与第三项的最后一步分别输出 `one-0-end` 和 `three-0-end`。

Enter one JSON object per line in **Batch run**, using string values. Pause the queue, enqueue these rows, cancel the second job and resume. The final outputs are `one-0-end` and `three-0-end`.

```jsonl
{"key":"one"}
{"key":"two"}
{"key":"three"}
```

## 执行规则 / Execution rules

- 工作流包含 1–64 步，至少启用一步。ID 与变量名区分大小写，可用 1–80 个英文字母、数字、下划线或连字符。依赖优先，同等条件按页面顺序执行。参数和条件引用会自动增加依赖，允许引用后面的步骤，循环依赖和缺失依赖会被拒绝。
- A workflow has 1–64 steps with at least one enabled. IDs and variable names are case-sensitive and accept 1–80 ASCII letters, digits, `_` or `-`. Dependencies run first, with editor order breaking ties. References create implicit edges. Cycles and missing dependencies are rejected.
- 步骤参数支持 `${vars.key}`、`${key}`、`${steps.a.stdout}`、`${steps.a.stderr}` 和 `${steps.a.exitCode}`。可省略 `steps.`。只展开一次，去除输出末尾的换行。禁用步骤的输出为空。
- Arguments support the references above. Expansion is single-pass. Trailing line breaks are removed from referenced output. Disabled steps produce empty values.
- 单队列串行执行，最多容纳 100 项。批量先整批校验，每项独立保存变量。队列暂停会阻止后续步骤、重试和任务启动。暂停单个等待项时，后面的任务可以先运行。暂停执行中的任务会占用队列，直到恢复或取消。暂停不会冻结当前子进程。取消会尝试终止进程树，后续步骤跳过。
- One serial queue holds up to 100 jobs. Validation covers the whole batch before admission. Each job gets its own inputs. Global pause blocks new jobs, steps and retries. Individually paused waiting jobs can be bypassed. An active job holds the worker at its next step boundary until resumed or cancelled. The current process may finish during a pause. Cancellation attempts to terminate the process tree and skips remaining steps.
- 每步超时 1–86400 秒，默认 300 秒。自动重试 0–5 次，默认 0。失败默认停止，允许继续时仍将整项标为失败。手动重试使用当前已保存定义和原任务变量，从第一步开始并创建新记录。写文件等操作可能重复执行。
- Step timeouts range from 1 to 86400 seconds, default 300. Each step allows 0–5 extra attempts, default 0. Failure stops the run by default. Continuing after an error still marks the job failed. Manual retry creates a new run from the beginning using the latest saved definition and the previous inputs. Side effects can repeat.
- 仅运行注册表中有效的 `python`、`node`、`command`、`executable` 工具。执行前复核工具配置。通过工具 ID 查询 Python 隔离环境，用 `RunCommandBuilder` 和 `ProcessStartInfoFactory` 构建进程。请只使用信任的工具和参数。
- Only valid registered tools of the four types above are supported. The engine checks their configuration again before launch, resolves isolated Python by tool ID, and uses the shared command and process builders. Use trusted tools and arguments.

## 并行、条件与定时

`maxParallel` 设为 1–64，默认 1。队列一次执行一个工作流，工作流内没有依赖关系的步骤可并行。对同一文件有写入操作时，请显式设置 `dependsOn`。每个步骤的 `when` 支持空字符串、`true`、`false`，或使用 `==`、`!=` 区分大小写比较字符串。条件不满足时步骤标记为 `skipped`。处理失败分支时请为上游设置 `continueOnError`。

```json
{
  "name": "并行文本统计",
  "maxParallel": 2,
  "intervalMinutes": 0,
  "steps": [
    {"id":"first","toolId":"demo.stats","args":{"text":"第一段"}},
    {"id":"second","toolId":"demo.stats","args":{"text":"第二段"}},
    {"id":"done","toolId":"demo.stats","dependsOn":["first","second"],"when":"${steps.second.status} == 'succeeded'","args":{"text":"汇总"}}
  ]
}
```

`intervalMinutes` 为 0 时关闭调度。正整数表示每隔多少分钟提交一次，首次从保存或应用启动时计算。应用关闭期间不会运行或补跑，同一工作流尚未完成时跳过本次触发。

## 保存与限制 / Storage and limits

`.toolhub/workflows/definitions.json` 保存定义，`history.json` 保存最近完成的 50 项。文件通过同目录临时文件替换。`queue.json` 保存检查点。重启时未完成任务标记为 `interrupted`，额外保留最多 100 条。手动恢复会核对步骤、插件版本和已记录的配置指纹，在新任务中复用成功步骤的输出。尚未写入检查点的副作用可能重复，请先核对。损坏文件隔离为 `.corrupt-*.bak`。每步仅保留最后一次尝试的输出，标准输出和错误分别保留前 16,384 个 UTF-16 代码单元，跨步骤引用也受此限制。**变量、参数及输出可能以明文保存在本机，避免填入密钥。** 清空历史不删除定义或正在排队的任务。

Definitions and the last 50 completed jobs are written under `<root>/workflows/` using same-directory temporary files. Queue checkpoints are persisted. Interrupted runs require manual recovery. Only the final attempt's output is retained per step. Each stream is capped at 16,384 UTF-16 code units, including for downstream references. **Inputs and logs may be stored in plaintext. Avoid secrets.** Clearing history preserves definitions and unfinished jobs.

## 平台接口 / Platform API

`platform<T>('workflows', action, input)` · `WorkflowService.HandleAsync(action, input, token)`

| Action | Input | Result / 返回值 |
| --- | --- | --- |
| `list`, `tools` | `{}` | Definitions or runnable tool descriptors / 定义或可用工具 |
| `save`, `import`, `validate` | `{workflow}` or definition | Saved definition, new copy or `{valid,order}` / 保存、副本或校验顺序 |
| `get`, `export`, `delete` | `{id}` | Definition or `{deleted}` / 定义或删除结果 |
| `run` | `{workflowId,variables?}` | Run snapshot / 运行快照，重复提交同一工作流请用批量接口 |
| `batch`, `enqueue` | `{workflowId,items:[{variables,workflowId?}]}` | Run snapshots in input order / 按输入顺序返回快照 |
| `queue` | `{}` | `{paused,items}` / 等待及运行中的任务 |
| `pause`, `resume`, `cancel` | `{runId}` or `{}` | Updated queue. Omit `runId` to target the whole queue / 省略 ID 操作整个队列 |
| `recover` | `{runId}` | Resume an interrupted, cancelled or failed run / 复用成功步骤并创建新任务 |
| `status`, `getRun`, `retry` | `{runId}` | Run detail or new retry snapshot / 详情或重试的新任务 |
| `history`, `clearHistory` | `{workflowId?}` | Summaries including active jobs, or `{cleared}` / 含进行中的摘要，或清理结果 |

`startedAt` 为提交时间，`finishedAt` 在完成前为 `null`。`startedAt` records submission time. `finishedAt` stays `null` until completion.

## 隔离验证 / Isolated verification

在仓库根目录运行以下 PowerShell 命令。后端测试使用临时目录和独立注册表，实际启动子进程。Windows 测试依赖系统的 `cscript.exe`。前端测试使用内存路由与模拟平台接口。

Run these commands from the repository root in PowerShell. Backend tests launch real processes with a temporary directory and isolated registry. Windows fixtures use `cscript.exe`. Component tests use an in-memory router and mock platform transport.

```powershell
dotnet test ToolHub.App.Tests --filter FullyQualifiedName~WorkflowServiceTests
Set-Location frontend
node_modules/.bin/vitest.cmd run src/components/workflows
node_modules/.bin/vue-tsc.cmd --noEmit -p tsconfig.app.json
node_modules/.bin/eslint.cmd src/views/WorkflowsView.vue src/components/workflows --max-warnings=0
```
