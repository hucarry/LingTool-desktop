# V1.7 插件仓库

打开「插件管理 → 插件仓库」，输入本地绝对目录或 HTTPS 索引地址，点击「加载仓库」。可按插件 ID、名称、作者、分类、描述搜索，并组合分类、收藏和可升级筛选。在详情中核对来源、版本、ToolHub 兼容范围和 SHA-256，再确认安装或升级。插件能在本机执行代码，请只使用可信仓库。

「检查更新」重新读取当前仓库。只有已安装、兼容且版本更高的条目会标为可升级。检查本身不会安装或启用插件。升级、启用状态和回滚沿用 `PluginService` 的规则。

## 本地目录

仓库根目录的直接子目录可以是含 `plugin.json` 或 `manifest.json` 的插件目录。根目录也可以放置 `.toolhub` 或 `.zip` 插件包。损坏的包会显示在跳过列表。一个插件可放置多个版本。Windows 下使用本地盘符路径。

加载时在临时目录中按 `PluginPackage` 规则展开和验证。详情中的本地摘要覆盖展开后的文件树。按文件路径的 ordinal 顺序，依次拼接 UTF-8 相对路径（分隔符 `/`）、一个零字节和该文件的 32 字节 SHA-256，再对整体计算 SHA-256。确认时重新取样并校验，内容变化后需刷新并重新确认。

## HTTPS 索引

索引是 UTF-8 JSON，示例中的 `sha256` 需替换成实际压缩包字节的 SHA-256，可用 `Get-FileHash -Algorithm SHA256 .\demo.toolhub` 获取。

```json
{
  "plugins": [
    {
      "id": "demo",
      "name": "Demo",
      "version": "2.0.0",
      "url": "packages/demo.toolhub",
      "sha256": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
      "category": "数据",
      "author": "Example",
      "description": "示例插件",
      "minHubVersion": "1.7",
      "maxHubVersion": "1.9.0"
    }
  ]
}
```

- 每个 ID 仅发布一个版本，ID 去重忽略大小写。`id`、`name`、`version`、`url`、`sha256` 必填。下载地址支持相对于索引的路径或绝对 HTTPS 地址。索引和下载均拒绝 URL 用户信息、片段和重定向。
- 索引最大 2 MiB，仓库最多 500 个条目，远程压缩包最大 260 MiB。每次 HTTP 请求含正文读取的超时为 90 秒。命名客户端 `PluginRepository` 关闭自动重定向。
- `minHubVersion` 和 `maxHubVersion` 均可省略。`HubCompatibility` 按四段补零，包含两端。格式错误、上下界颠倒或索引校验失败会中止本次刷新，保留上次成功结果。
- 确认后才下载远程包。先核对原始压缩包的 SHA-256，再展开并核对清单 ID、名称、版本。安装时 `PluginService` 还会检查清单的实际兼容范围。摘要能证明内容与索引一致，无法证明发布者身份。

## 桥接 API 和 Vue 事件

单例 `PluginRepositoryService(string root, PluginService plugins, IHttpClientFactory clients)` 通过 `Task<object> HandleAsync(string action, JsonElement input, CancellationToken token)` 处理 `platform('repository', action, input)`。

| action | input | 返回 |
| --- | --- | --- |
| `list` | `{}` | 当前目录快照和最新安装状态，不访问网络 |
| `refresh` | `{ source: string }` | 加载指定源并返回快照 |
| `checkUpdates` | `{}` | 重新读取当前源并返回快照 |
| `favorite` | `{ id: string, favorite: boolean }` | 保存收藏并返回快照 |
| `install` | `{ id, version, url, sha256, confirm: true }` | 当前快照匹配且校验通过后返回 `PluginService.install` 结果 |

快照包含 `source`、`hubVersion`、`items`、`warnings`。每个条目包含索引字段以及 `favorite`、`compatible`、`installedVersion`、`updateAvailable`。本地条目的 `url` 为绝对路径。安装请求原样回传条目中的四个字符串。详情和搜索直接使用快照。

当前源与条目仅保留在进程内。收藏按插件 ID 跨源共享，保存在 `root/repository-favorites.json`。`PluginRepository.vue` 无必需 props，成功安装或升级后发出一次 `installed(id: string)`，父视图可用 `<PluginRepository @installed="installed" />` 刷新插件和工具列表。取消、失败、收藏和检查更新均不触发此事件。
