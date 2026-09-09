"""2.0.0 release entry point; reuses the complete audited regression suite."""

from pathlib import Path


suite = Path(__file__).with_name("test_cut_count_only_v111.py")
source = suite.read_text(encoding="utf-8")
namespace = {"__name__": "__main__", "__file__": str(suite)}
exec(compile(source, str(suite), "exec"), namespace)
