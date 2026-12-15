from tempfile import NamedTemporaryFile
from toolhub import argument, output_dir, result

text = argument(default="Hello ToolHub")
with NamedTemporaryFile(mode="wb", suffix=".txt", dir=output_dir(), delete=False) as f:
    f.write(text.encode())
result("文本导出", "已写入 UTF-8 文件", files=[f.name], data={"bytes": len(text.encode())})
