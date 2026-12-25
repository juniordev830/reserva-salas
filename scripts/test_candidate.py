"""Verify independent source build and use of package."""
import hashlib
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
import zipfile
from candidate import build, FILES, ROOT

class CandidateTest(unittest.TestCase):
    def test_all_tracked_source_files_are_present(self):
        # Source candidate must reflect the complete tracked tree, not just the old library.
        # This check is also useful in a clean clone after future files are added.
        if (ROOT / ".git").exists():
            tracked = subprocess.check_output(["git", "ls-files"], cwd=ROOT, text=True).splitlines()
            self.assertEqual(set(tracked), set(FILES))

    def test_candidate(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            a, b = root / "a.zip", root / "b.zip"
            digest = build(a)
            self.assertEqual(digest, build(b))
            self.assertEqual(a.read_bytes(), b.read_bytes())
            with self.assertRaises(FileExistsError):
                build(a)
            clean = root / "clean"
            with zipfile.ZipFile(a) as archive:
                self.assertIsNone(archive.testzip())
                self.assertEqual(set(archive.namelist()), set(FILES) | {"SHA256SUMS"})
                archive.extractall(clean)
            for line in (clean / "SHA256SUMS").read_text().splitlines():
                expected, name = line.split("  ", 1)
                self.assertEqual(expected, hashlib.sha256((clean / name).read_bytes()).hexdigest())
            rebuilt = root / "rebuilt.zip"
            subprocess.run([sys.executable, "scripts/candidate.py", str(rebuilt)], cwd=clean, check=True)
            self.assertEqual(rebuilt.read_bytes(), a.read_bytes())
            config = clean / "NuGet.Config"
            config.write_text("<configuration><packageSources><clear /></packageSources></configuration>")
            project = "examples/Consumer/Consumer.csproj"
            subprocess.run(["dotnet", "restore", project, "--configfile", str(config)], cwd=clean, check=True)
            subprocess.run(["dotnet", "run", "--project", project, "-c", "Release", "--no-restore"], cwd=clean, check=True)
            print(f"Candidato interno 2x: {a.stat().st_size} bytes SHA256 {digest}")

if __name__ == "__main__":
    unittest.main()
