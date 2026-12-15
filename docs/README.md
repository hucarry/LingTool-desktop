# ToolHub Desktop 文档中心

欢迎查阅 **ToolHub Desktop** 的工程文档。文档按**架构设计**、**核心功能规范**、**Git 协作规范**与**历史归档**四个维度组织，方便快速定位与长期维护。

---

## 目录导航

### 1. 架构与安全（`architecture/`）
- [`architecture/ARCHITECTURE.md`](./architecture/ARCHITECTURE.md) — 系统架构、前后端桥接协议、并发与生命周期约束、持久化与质量门禁
- [`architecture/SECURITY_MODEL.md`](./architecture/SECURITY_MODEL.md) — 工具执行安全边界、信任规则与后续加固方向

### 2. 核心功能与开发规范（`features/`）
- [`features/PLUGINS.md`](./features/PLUGINS.md) — V1.8 `.toolhub` 插件包清单规范、后端接口与安全边界
- [插件开发工作台](./features/PLUGIN_STUDIO.md) — 模板、Python SDK、调试、打包和结果展示
- [插件仓库](./features/REPOSITORY.md) — 本地目录、HTTPS 索引、校验与更新
- [`features/WORKFLOWS.md`](./features/WORKFLOWS.md) — V1.8 工作流编排、变量引用、队列规则与平台 API
- [`features/PYTHON_PLUGIN_BEST_PRACTICES.md`](./features/PYTHON_PLUGIN_BEST_PRACTICES.md) — Python 插件开发规范、嵌入式 Python 隔离模式突破与模块导入模板

### 3. Git 协作与提交规范（`git/`）
- [`git/README.md`](./git/README.md) — Git 协作流程与提交前检查清单
- [`git/COMMIT_CONVENTION.md`](./git/COMMIT_CONVENTION.md) — **Git 提交规范（强制中文提交）**

### 4. 历史归档（`archive/`）
> 归档文档仅作为历史变更记录保留，不再代表当前最新架构约束。
- [`archive/OPTIMIZATION_REPORT.md`](./archive/OPTIMIZATION_REPORT.md) — 2026-06-22 项目优化与修复完成报告
- [`archive/migration-to-nuget-packages.md`](./archive/migration-to-nuget-packages.md) — Photino 源码依赖迁移至 NuGet 包记录

---

## 文档维护约定

- 新增或调整系统级边界时，优先更新 `architecture/ARCHITECTURE.md`。
- 新增独立子系统或平台能力时，在 `features/` 下补充对应规范，并在本索引登记链接。
- 过时的阶段性报告或一次性迁移记录统一移入 `archive/`，避免干扰日常开发检索。
