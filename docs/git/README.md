# Git 协作与提交流程

本目录用于规范 **ToolHub Desktop** 仓库的 Git 提交、分支管理与协作约定。

## 目录内容

- [`COMMIT_CONVENTION.md`](./COMMIT_CONVENTION.md)：**Git 提交规范（强制中文提交）**

## 基本协作约定

1. **强制中文提交**：所有 `git commit` 的描述信息必须使用中文撰写，遵循 `<type>(<scope>): <中文简述>` 格式。
2. **原子化提交**：单次提交只做一件事（例如将功能实现、文档更新或重构拆分为独立提交），避免将无关改动混入同一提交。
3. **提交前门禁检查**：提交代码前建议先确认前后端测试与 Lint 通过：
   - 后端：`dotnet test .\ToolHub.App.Tests\ToolHub.App.Tests.csproj`
   - 前端：`cd frontend && npm test && npm run lint && npm run format:check`
4. **禁止提交敏感与本机私有文件**：`tools.db`、`tools.json`、`startup-error.log` 等本机运行时数据不应纳入版本控制。
