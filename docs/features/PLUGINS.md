# ToolHub V1.8 插件

## 从示例开始

复制 [hello-python](../../examples/hello-python/) 并修改 `plugin.json` 的 `id` 和 `name`。示例只用 Python 标准库，运行 `python examples/hello-python/main.py "Ada Lovelace"` 会输出 `你好，Ada Lovelace！`。更多入口约定见 [Python 插件开发规范](PYTHON_PLUGIN_BEST_PRACTICES.md)。

`.toolhub` 使用 ZIP 格式。直接压缩示例目录的内容，使 `plugin.json` 位于压缩包根目录。以下 PowerShell 命令在仓库根目录执行，输出到系统临时目录。

```powershell
$src = (Resolve-Path 'examples/hello-python').Path
$out = Join-Path ([IO.Path]::GetTempPath()) ("hello-" + [guid]::NewGuid() + ".toolhub")
[IO.Compression.ZipFile]::CreateFromDirectory($src, $out)
$out
```

在插件页选择生成的文件，预览后确认安装。在工具表单中填写姓名并运行。测试升级时，将示例版本改为 `1.1.0`，修改问候语，重新打包并安装，再回滚验证原来的问候语。

## 清单

完整配置见 [plugin.json](../../examples/hello-python/plugin.json)。请使用 UTF-8 无 BOM 和示例中的字段大小写，方便环境服务直接读取。导入也接受单独的 `manifest.json`，安装时将其改名为 `plugin.json`。

| 字段 | 约定 |
| --- | --- |
| `id` | 必填，工具 ID 与插件 ID 一致。1–100 个 ASCII 字母、数字、点、短横线或下划线，字母或数字开头，不能以点结尾或使用 Windows 保留设备名。升级保持大小写一致。 |
| `name`、`version` | 必填。名称最多 200 字符。版本按 .NET `System.Version` 比较，使用 2–4 段数字，建议统一写作 `1.0.0`。 |
| `author`、`category`、`description` | 可选字符串。分类同时写入工具标签。工具描述最多 1000 字符。 |
| `icon` | 可选包内图片路径，支持 PNG、JPEG、WebP、GIF、ICO，最大 512 KiB。返回值为 data URI，未指定时为空字符串。 |
| `minHubVersion`、`maxHubVersion` | 可选，宿主版本的闭区间，缺少的版本段补零。`1.8` 等于 `1.8.0`。不兼容的包可预览，无法安装、启用或回滚到该版本。 |
| `runtime.environment` | 仅 Python。`auto` 优先使用已有独立环境，首次可使用指定或共享解释器。`isolated` 强制使用独立环境。`shared` 跳过独立环境。`custom` 使用指定解释器。 |
| `runtime.pythonPath` | 本机解释器绝对路径，`custom` 必填。随包分发时优先采用 `isolated`，以免依赖本机目录结构。 |
| `runtime.type` | 必填，可选 `python`、`node`、`executable`、`command`。 |
| `runtime.entry` | 必填，包内入口文件相对路径。工具工作目录为安装根目录。 |
| `runtime.dependencies` | 可选，指向包内的依赖文件，例如 `requirements.txt`。由环境服务处理，插件安装过程不会调用包管理器。 |
| `argsSpec` | 可选，复用 `ToolHub.App.Models.ArgsSpecV1`。`fields` 定义表单，`argv` 按顺序构造参数。示例把姓名作为一个独立参数传入，支持空格。 |

## 后端调用

在 `ToolHub.App` 中创建 `new PluginService(root, registry, options)`。`root` 是应用数据根目录，传入共享的 `IToolRegistry` 和 `JsonSerializerOptions`。同一根目录复用一个实例。调用 `object Handle(string action, JsonElement input)`，输入为 JSON 对象，按动作提供字段。失败时抛出异常，调用层可显示错误消息。

| action | input | 返回值或效果 |
| --- | --- | --- |
| `list` | `{}` | 已安装插件数组，包含禁用项。跳过无法读取的安装目录。 |
| `inspect` | `{"path":"my.toolhub"}` | 返回一个扁平元数据对象。只在临时目录解包检查，不注册、不运行。 |
| `install` | `{"path":"my.toolhub","confirm":true}` | 首次安装默认启用，升级保留启用状态。返回安装后的元数据。 |
| `export` | `{"id":"example.hello-python","path":"copy.toolhub"}` | 导出当前目录全部文件，返回 `{id,path}`。目标文件须不存在，也可指定已有目录。 |
| `enable`、`disable` | `{"id":"example.hello-python"}` | 注册或移除对应工具，返回更新后的元数据。重复调用保持状态。 |
| `uninstall` | `{"id":"example.hello-python","confirm":true}` | 移除插件工具、当前版本和回滚副本，返回 `{id,removed}`。环境目录独立管理。 |
| `rollback` | `{"id":"example.hello-python","confirm":true}` | 交换当前和上一版本，保留启用状态，返回切换后的元数据。 |

`inspect` 和 `install` 也接受源码目录。可额外传 `id` 核对清单。`list` 每项与 `inspect` 返回对象都直接包含 `id`、`name`、`version`、`author`、`category`、`description`、`icon`、`enabled`、`root`、`runtime`、`argsSpec`、`canRollback`。`runtime` 包含 `type`、`entry` 和 `dependencies`。预览的 `root` 是预计安装的绝对路径，`enabled` 和 `canRollback` 反映本机现状。

`string? GetRoot(string id)` 返回 `<root>/plugins/<id>/current` 的绝对路径。禁用后仍可读取，未安装或安装损坏时返回 `null`。环境服务可直接传入 `service.GetRoot`。

## 升级和安全边界

- 安装只接受更高版本。每次成功升级保留一份 `previous`。目录切换或注册表写入抛出异常时，服务按逆序撤销目录移动。此机制不保证进程崩溃或断电后的自动恢复。
- 工具 ID 按大小写不敏感检查冲突。服务仅管理 ID、`toolhub:plugin` 标签和入口路径都匹配的工具。同 ID 用户工具会阻止安装、启用或回滚，禁用和卸载会保留用户工具。
- 解包限制为 4096 个条目、256 MiB 解压内容，清单最大 256 KiB。路径最多 32 层、512 字符。拒绝绝对路径、父目录跳转、设备名、数据流、链接、重解析点和重复 ZIP 路径。清单引用文件必须在包内存在。
- 插件可以以当前用户权限执行代码。仅安装可信来源的包。不要把凭据、个人数据或虚拟环境放入安装目录，导出会包含运行时新增的文件，升级和卸载也会影响这些文件。

## 环境修复

`auto` 已创建的独立环境和 `isolated` 环境损坏或依赖哈希变化时会阻止运行。在插件环境页选择修复，平台会新建环境、安装依赖、运行 `pip check`，再切换活动环境。如果包内依赖文件缺失，请先修复插件文件。`custom` 路径不可用时请修改清单。

## 隔离测试

从仓库根目录运行以下命令。测试在临时目录创建注册表和插件副本，构建输出也写到临时目录。

```powershell
$build = Join-Path ([IO.Path]::GetTempPath()) ("toolhub-tests-" + [guid]::NewGuid())
dotnet test ToolHub.App.Tests --artifacts-path $build --filter FullyQualifiedName~PluginServiceTests
```
