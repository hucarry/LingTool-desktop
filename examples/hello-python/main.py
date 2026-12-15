"""ToolHub Python plugin example."""

import os
import sys

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
if SCRIPT_DIR not in sys.path:
    sys.path.insert(0, SCRIPT_DIR)


def main() -> None:
    name = sys.argv[1] if len(sys.argv) > 1 else "ToolHub"
    print(f"你好，{name}！")


if __name__ == "__main__":
    main()
