# V1.6 插件开发工作台

## 从示例生成插件

1. 打开「插件管理 → 开发工作台」。首次进入会显示示例库。已有项目时点击「新建项目」。
2. 选择问候语、文本统计或导出文本文件。填写插件 ID、名称和版本，可选填作者和描述。ID 例如 `demo.hello`，版本例如 `1.0.0`。已有项目不会被覆盖。
3. 在工作台显示的项目路径中，用编辑器打开 `main.py`。`plugin.json` 定义 Python 入口和一个名为 `text` 的参数字段。若修改参数表单，请同步调整 `argsSpec.argv` 与脚本读取参数的顺序。清单 ID 应与目录名一致。刷新项目时会跳过清单损坏或缺少入口的目录，修正后再次刷新即可。
4. 在调试参数框逐行输入参数。每行作为单独的参数传入，空格无需引号。留空时不传参数。检查项目代码，勾选信任后点击「调试运行」。查看退出码、结果、文件路径、数据及日志。
5. 点击「打包 .toolhub」，复制生成路径，在「已安装」页通过「导入插件」安装。打包不会自动安装。重复打包同一 ID 和版本会替换原包。

## SDK 与示例库

`examples/sdk/toolhub.py` 只用 Python 标准库。向导将同一份 SDK 和选中的示例写到项目根目录，示例重命名为 `main.py`。也可以在仓库根目录直接运行示例。

```powershell
python -B examples/sdk/hello.py "小明"
python -B examples/sdk/stats.py "Hello ToolHub"
python -B examples/sdk/export.py "要导出的文字"
```

`argument(index=0, default="")` 从零开始按位置读取参数。`output_dir()` 创建并返回 `TOOLHUB_OUTPUT_DIR` 指定的目录。未设置时使用当前工作目录下的 `output`。`result()` 接受字符串标题与摘要、路径序列及可序列化的字典。

```python
from toolhub import argument, output_dir, result

text = argument(default="Hello")
path = output_dir() / "message.txt"
path.write_bytes(text.encode("utf-8"))
result("Saved", text, files=[path], data={"characters": len(text)})
```

结果在 stdout 独占一行。以 `TOOLHUB_RESULT:` 开头，紧跟一个 JSON 对象。四个字段均需提供。SDK 会转义换行和非 ASCII 字符，并为未指定的 `summary`、`files`、`data` 填入空字符串、空数组、空对象。

```text
TOOLHUB_RESULT:{"title":"Saved","summary":"Hello","files":["message.txt"],"data":{"characters":5}}
```

建议每次运行只输出一条结果。调试器展示最后一条有效结果。普通日志和格式不符的行保留在 stdout，stderr 单独显示。非零退出码会保留。

## 工作目录和运行边界

- `<root>/studio/projects/<id>/` 保存源码。打包使用 `PluginPackage.Stage` 复制项目并通过 `PluginPackage.Read` 验证快照，清单位于包根目录。项目中的所有文件都会进入包，请将本地虚拟环境、缓存、私有配置及无关文件放在项目外。
- `<root>/studio/output/` 是调试时 SDK 使用的输出目录。`<root>/studio/dist/` 保存 `<id>-<version>.toolhub`。
- 调试在项目目录中启动本机 Python 3，Windows 使用 `python`，其他平台使用 `python3`。使用 UTF-8，禁用字节码缓存，关闭标准输入。不会自动安装依赖，也不提供沙箱。只调试信任的代码。
- 调试限时 60 秒。取消或超时会尝试终止进程树。stdout 与 stderr 分别保留前 262144 个字符。大结果请写入文件，仅在 `files` 中返回路径。

## 桥接约定

`PluginStudioService(string root)` 通过 `HandleAsync(string action, JsonElement input, CancellationToken token)` 处理 `studio` 域请求。

| action | 输入 | 返回 |
| --- | --- | --- |
| `list` | `{}` | `projects` 项目数组和 `examples` 示例数组 |
| `create` | `id`、`name`、`version`、`template`（`hello`、`stats` 或 `export`），可选 `author`、`description`、`category` | 项目 `id`、`name`、`version`、`path`、`sample` |
| `debug` | `id`、`confirm: true` 和字符串数组 `args` | `exitCode`、`stdout`、`stderr` 和可空的 `result` |
| `pack` | `id` | 包路径 `path` 和字节数 `size` |

## 专属测试

在仓库根目录运行 `dotnet test ToolHub.App.Tests --filter FullyQualifiedName~PluginStudioTests`。测试会调用本机 Python，校验示例与内置模板一致，并回读打包结果。前端在 `frontend` 目录运行 `npx vitest run src/components/__tests__/PluginStudio.test.ts`。
