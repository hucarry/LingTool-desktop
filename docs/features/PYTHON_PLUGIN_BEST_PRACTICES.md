# ToolHub Python 插件开发规范与模块导入指南

本指南用于规范 ToolHub 平台上所有多文件/单文件 Python 工具（插件）的编写模式，确保工具在任意 Windows 环境（标准 Python、Conda 环境、ToolHub 嵌入式便携版 Python）下均能 100% 免配置、零报错运行。

---

## 🚀 快速模板（Python 插件入口文件模板）

在编写 Python 插件的入口文件（如 `main.py`）时，请在**文件顶部（所有同级模块导入之前）**直接复制并使用以下头部代码：

```python
from __future__ import annotations

import os
import sys
from pathlib import Path

# ==============================================================================
# 插件环境兼容头部（ToolHub 插件推荐规范）
# 作用：自动将当前脚本所在的文件夹加入到 Python 模块搜索路径 (sys.path) 首位
# 优势：解决嵌入式 Python、隔离模式及跨盘符/跨目录调用时找不到同级模块的问题
# ==============================================================================
SCRIPT_DIR = Path(__file__).resolve().parent
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))
# ==============================================================================

# 接下来正常导入您的同级/子级模块：
try:
    from .local_index import LocalIndexError, LocalIndexManager
except ImportError:
    from local_index import LocalIndexError, LocalIndexManager
```

---

## 🔍 技术原理解析

### 1. 为什么会触发 `ModuleNotFoundError`？
- **直接运行顶层脚本时 (`python main.py`)**：脚本的 `__name__` 为 `'__main__'`。如果代码中使用相对导入 `from .xxx import yyy`，Python 会抛出 `ImportError: attempted relative import with no known parent package`。
- **便携版/嵌入式 Python 隔离模式**：ToolHub 发布版打包使用的是 Python 官方嵌入式 ZIP (`python-3.12.x-embed-amd64.zip`)。该环境默认处于隔离模式（Isolated Mode），会**忽略全局 `PYTHONPATH` 环境变量**，且不会自动把脚本所在目录追加到搜索路径中。

### 2. 本模板的作用
- 通过 `Path(__file__).resolve().parent` 动态计算当前脚本所在的**绝对路径**。
- `sys.path.insert(0, ...)` 确保该目录在 Python 导入任何同级模块前就排在检索优先级第一位。
- 结合 `try...except ImportError` 双重防护，无论脚本是被作为子模块 `import` 调用，还是作为独立主程序直接双击运行，都能正常识别。

---

## 🛡️ ToolHub 平台的三级保障机制

为了保障插件的稳定运行，ToolHub 平台构筑了三层防护网：

| 保障层级 | 实现方式 | 作用说明 |
| :--- | :--- | :--- |
| **第一层：代码自适应头** | 脚本顶部写入 `sys.path.insert` 模板 | **最强防护**。使得 Python 脚本脱离平台也能在终端或第三方工具中无错运行。 |
| **第二层：C# 自动工作目录识别** | `RunCommandBuilder.cs` 自动提取 `tool.Path` 上级目录 | 当工具卡片中未填写 `Cwd`（工作目录）时，ToolHub 自动将其脚本文件夹作为工作目录执行。 |
| **第三层：便携 Python 运行时挂钩** | 发布版打包在 `site-packages/toolhub.pth` 中注入挂钩 | 强行打破嵌入式 Python 隔离模式限制，自动将 `sys.argv[0]`（脚本目录）与 `PYTHONPATH` 注入 `sys.path`。 |

---

## ⚠️ 常见坑点与编写建议

1. **切勿硬编码绝对路径**
   - **错误示范**：`sys.path.append(r"E:\Tools\my_plugin")`
   - **正确示范**：`Path(__file__).resolve().parent`
   - **原因**：用户可能将 ToolHub 安装在 C 盘、D 盘或移动硬盘，绝对路径会导致换机或分发后失效。

2. **跨目录/深层子包导入规范**
   如果插件内部有深层文件夹（如 `src/utils/helper.py`），且需要在根目录调用：
   ```python
   # 如果需要导入 src 目录下的模块
   SRC_DIR = SCRIPT_DIR / "src"
   if SRC_DIR.exists() and str(SRC_DIR) not in sys.path:
       sys.path.insert(0, str(SRC_DIR))
   ```

3. **Tkinter GUI 插件路径注意事项**
   GUI 插件若包含图标、图片或配置文件，访问时请使用 `SCRIPT_DIR` 进行相对拼接：
   ```python
   icon_path = SCRIPT_DIR / "assets" / "icon.png"
   ```
