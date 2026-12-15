from toolhub import argument, result

name = argument(default="ToolHub")
result("Hello", f"你好，{name}！", data={"name": name})
