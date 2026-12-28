"""Build audited source and optional offline Windows x64 trial archives.

Only the named project files and two hash-pinned Node distribution files
may enter the archive. No download, account, profile or system install needed.
"""
import argparse
import hashlib
import json
from pathlib import Path
import re
import zipfile

ROOT = Path(__file__).resolve().parents[1]
NODE = "node-v26.13.0-win-x64"
ZIP_HASH = "dcc60d59a0746999f99064a01c020445d54d84228c691cdbf25b49ac3b59150a"
BIN_HASH = "14319838b3f355e0398c13569a90270bce4fc68f25189f58c59b03dadae0e6d5"
LIC_HASH = "cbc91dba25c546898544155e1c0fce897f00e3f1df0afc795b8da891d38f92d9"
GROUPS = {
    "": "00-先读我.txt Start.cmd CC-Switch.cmd Install.cmd Uninstall.cmd README.md LICENSE "
        ".gitattributes .gitignore .agents/plugins/marketplace.json tools/package.py",
    "docs/": "details.png menu-private.png menu.png strip.png switch.gif title-preview.png",
    "plugins/ciallo/": ".codex-plugin/plugin.json hooks/hooks.json scripts/build.cmd "
                       "scripts/launch.cmd skills/ciallo/SKILL.md",
    "plugins/ciallo/src/": "App.cs Names.cs Route.cs Sessions.cs Usage.cs View.cs Windows.cs",
    "tests/": "hook.cmd RenderTests.cs SwitchTests.cs test.cmd TitleTests.cs UsageTests.cs",
    "extras/cc-switch-usage/": "Apply.cmd Check.cmd Install.cmd Stop.cmd Undo.cmd LICENSE "
                              "README.md site.mjs lib.mjs usage.mjs verify.mjs providers/lacanien.js "
                              "test/usage.test.mjs test/launcher.test.mjs",
}
SENSITIVE = re.compile(
    rb"(?i)sk-[\w-]{12,}|gh[pousr]_[a-z0-9_]{20,}|github_pat_[a-z0-9_]{20,}|"
    rb"-----BEGIN [A-Z ]*PRIVATE KEY|[a-z]:[/\\]+users[/\\]+|ccswitch://\S+\?.{20,}"
)


def sha(data):
    return hashlib.sha256(data).hexdigest()


def sources():
    bundle = {}
    for prefix, names in GROUPS.items():
        for name in names.split():
            relative = prefix + name
            file = ROOT / relative
            if file.resolve() != file or not file.is_file() or relative in bundle:
                raise ValueError("Missing, linked or duplicated file: " + relative)
            data = file.read_bytes()
            if file.suffix not in (".png", ".gif"):
                data.decode("utf-8")
                if SENSITIVE.search(data):
                    raise ValueError("Inspect possible sensitive data in " + relative)
                data = data.replace(b"\r\n", b"\n")
                if file.suffix in (".cmd", ".txt"):
                    data = data.replace(b"\n", b"\r\n")
            bundle[relative] = data
    return bundle


def runtime(archive):
    if sha(archive.read_bytes()) != ZIP_HASH:
        raise ValueError("Wrong official Node archive SHA-256")
    files = {}
    with zipfile.ZipFile(archive) as package:
        for name, digest in (("node.exe", BIN_HASH), ("LICENSE", LIC_HASH)):
            data = package.read(NODE + "/" + name)
            if sha(data) != digest:
                raise ValueError("Wrong Node file SHA-256: " + name)
            files["runtime/" + name] = data
    return files


def manifest(files):
    return "".join(sha(files[key]) + "  " + key + "\n" for key in sorted(files)).encode("utf-8")


def write(out, base, suffix, files):
    path = out / (base + "-" + suffix + ".zip")
    # Keep earlier releases intact. Use a new output directory for a rebuild.
    with zipfile.ZipFile(path, "x") as archive:
        for name, data in files.items():
            info = zipfile.ZipInfo(base + "/" + name, date_time=(2026, 12, 28, 0, 0, 0))
            info.create_system = 3
            info.external_attr = 0o100644 << 16
            archive.writestr(info, data, compress_type=zipfile.ZIP_DEFLATED, compresslevel=6)
    with zipfile.ZipFile(path) as archive:
        if archive.namelist() != [base + "/" + name for name in files]:
            raise ValueError("Archive member mismatch")
        for name, data in files.items():
            if archive.read(base + "/" + name) != data:
                raise ValueError("Archive verification failed: " + name)
    checksum = sha(path.read_bytes()) + "  " + path.name
    with (out / (path.name + ".sha256")).open("x", encoding="utf-8", newline="\n") as f:
        f.write(checksum + "\n")
    print(len(files), "files verified,", path.stat().st_size, "bytes,", checksum)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--node-zip", type=Path, help=NODE + ".zip from nodejs.org")
    args = parser.parse_args()
    files = sources()
    version = json.loads(files["plugins/ciallo/.codex-plugin/plugin.json"])["version"]
    if not re.fullmatch(r"\d+\.\d+\.\d+", version):
        raise ValueError("Unexpected plugin version")
    base = "Ciallo-" + version
    if base.encode() not in files["plugins/ciallo/scripts/launch.cmd"] or BIN_HASH.encode() not in files["CC-Switch.cmd"]:
        raise ValueError("Check launcher versions and runtime hash")
    extra = runtime(args.node_zip) if args.node_zip else {}
    args.output.mkdir(parents=True, exist_ok=True)
    write(args.output, base, "源码包", files)
    if extra:
        files.update(extra)
        files["SHA256SUMS.txt"] = manifest(files)
        write(args.output, base, "Windows-x64", files)


if __name__ == "__main__":
    main()
