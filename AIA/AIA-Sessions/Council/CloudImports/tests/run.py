# SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Run the generated-fixture suite from a checkout or standalone source bundle."""
import argparse
from pathlib import Path
import sys
import unittest

sys.dont_write_bytecode = True
tests = Path(__file__).resolve().parent
sys.path[:0] = [str(tests), str(tests.parent)]
import import_wave

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--tools", type=Path, default=import_wave.DEFAULT_TOOLS)
args = parser.parse_args()
import_wave.DEFAULT_TOOLS = args.tools.resolve()
if not (import_wave.DEFAULT_TOOLS / "whm2glb.py").is_file():
    parser.error("pass --tools pointing to the project's DoW4-UA-Port/tools folder")
sys.path.insert(2, str(import_wave.DEFAULT_TOOLS))
suite = unittest.defaultTestLoader.discover(str(tests), pattern="test_*.py")
result = unittest.TextTestRunner(verbosity=2).run(suite)
sys.exit(not result.wasSuccessful())
