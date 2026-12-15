from toolhub import argument, result

text = argument(default="Hello ToolHub")
result("文本统计", f"共 {len(text)} 个字符", data={
    "characters": len(text), "words": len(text.split()), "lines": len(text.splitlines())
})
