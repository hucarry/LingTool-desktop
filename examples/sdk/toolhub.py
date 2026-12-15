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
