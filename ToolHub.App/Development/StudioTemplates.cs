namespace ToolHub.App;

// Keep the wizard usable in a standalone installation. Tests compare with examples/sdk.
internal static class StudioTemplates
{
    internal record Example(string Id, string Name, string English, string Sample, string Source);

    internal static readonly Example[] Examples =
    [
        new("hello", "问候语", "Greeting", "ToolHub", Hello),
        new("stats", "文本统计", "Text statistics", "Hello ToolHub", Stats),
        new("export", "导出文本文件", "Export text file", "Hello ToolHub", Export)
    ];

    internal const string Toolhub = """"
    """ToolHub Python SDK. Uses only the standard library."""
    import json
    import os
    from pathlib import Path
    import sys


    def argument(index=0, default=""):
        """Read a zero-based positional argument from argsSpec.argv."""
        return sys.argv[index + 1] if 0 <= index < len(sys.argv) - 1 else default


    def output_dir():
        path = Path(os.environ.get("TOOLHUB_OUTPUT_DIR") or Path.cwd() / "output")
        path.mkdir(parents=True, exist_ok=True)
        return path.resolve()


    def result(title, summary="", *, files=(), data=None):
        """Emit one line, even for multiline strings or non-UTF-8 consoles."""
        if data is None:
            data = {}
        if not isinstance(title, str) or not isinstance(summary, str) or not isinstance(data, dict):
            raise TypeError("Expected string title and summary, and dict data")
        if isinstance(files, (str, bytes, os.PathLike)):
            raise TypeError("Pass a sequence of paths as files")
        payload = dict(title=title, summary=summary, files=[str(Path(p)) for p in files], data=data)
        print("TOOLHUB_RESULT:" + json.dumps(payload, allow_nan=False, separators=(",", ":")), flush=True)
    """";

    internal const string Hello = """"
    from toolhub import argument, result

    name = argument(default="ToolHub")
    result("Hello", f"你好，{name}！", data={"name": name})
    """";

    internal const string Stats = """"
    from toolhub import argument, result

    text = argument(default="Hello ToolHub")
    result("文本统计", f"共 {len(text)} 个字符", data={
        "characters": len(text), "words": len(text.split()), "lines": len(text.splitlines())
    })
    """";

    internal const string Export = """"
    from tempfile import NamedTemporaryFile
    from toolhub import argument, output_dir, result

    text = argument(default="Hello ToolHub")
    with NamedTemporaryFile(mode="wb", suffix=".txt", dir=output_dir(), delete=False) as f:
        f.write(text.encode())
    result("文本导出", "已写入 UTF-8 文件", files=[f.name], data={"bytes": len(text.encode())})
    """";
}
