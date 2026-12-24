"""Check a freshly generated local acceptance ZIP against this checkout. Does not extract or run apps."""
from hashlib import sha256
from io import BytesIO
import json
import re
import subprocess
from pathlib import Path, PurePosixPath
import sys
import xml.etree.ElementTree as ET
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
MODS = ("Audio", "Dock", "Hub", "ControlCenter", "Clipboard", "Look", "Workspace")
DIGEST = lambda data: sha256(data).hexdigest().upper()


def check(ok, label):
    if not ok:
        raise ValueError(label)


def contract(name):
    """Resolve archive layout and guide contract for this explicit candidate name."""
    preview15 = name.startswith("GlassKit-0.9.15-preview")
    hotfix = preview15 or name.startswith("GlassKit-0.9.14-ux-hotfix")
    edge_line = hotfix or name.startswith("GlassKit-0.9.13-edge-line")
    features = edge_line or name.startswith("GlassKit-0.9.12-features")
    mac_shell = features or name.startswith("GlassKit-0.9.11-mac-shell")
    drop = mac_shell or name.startswith("GlassKit-0.9.10-drop")
    modules = (*MODS, "Drop") if drop else MODS
    polish = drop or name.startswith("GlassKit-0.9.9-polish")
    interaction = polish or name.startswith("GlassKit-0.9.8-dock-interaction")
    ux = interaction or name.startswith("GlassKit-0.9.7-ux")
    optics = ux or name.startswith("GlassKit-0.9.6-pearl-twilight")
    start = ("PREVIEW15_START.md" if preview15 else "UX_HOTFIX_START.md" if hotfix else "UX_PATCH_START.md" if edge_line else "FEATURES_START.md" if features else
             "MAC_SHELL_START.md" if mac_shell else "DROP_START.md" if drop else
             "POLISH_START.md" if polish else "DOCK_INTERACTION_START.md" if interaction else
             "UX_START.md" if ux else "OPTICS_START.md" if optics else "WORKSPACE_START.md")
    guides = [("START.md", start), ("LOOK_START.md", "LOOK_START.md"),
              ("SHELF_START.md", "SHELF_START.md")]
    if preview15:
        guides.append(("UX_HOTFIX_START.md", "UX_HOTFIX_START.md"))
    if hotfix:
        guides.append(("UX_PATCH_START.md", "UX_PATCH_START.md"))
    if edge_line:
        guides.append(("FEATURES_START.md", "FEATURES_START.md"))
    if features:
        guides.append(("MAC_SHELL_START.md", "MAC_SHELL_START.md"))
    if mac_shell:
        guides.append(("DROP_START.md", "DROP_START.md"))
    if drop:
        guides.append(("POLISH_START.md", "POLISH_START.md"))
    if polish:
        guides.append(("DOCK_INTERACTION_START.md", "DOCK_INTERACTION_START.md"))
    if interaction:
        guides.append(("UX_START.md", "UX_START.md"))
    if ux:
        guides.append(("OPTICS_START.md", "OPTICS_START.md"))
    if optics:
        guides.append(("WORKSPACE_START.md", "WORKSPACE_START.md"))
    if name == 'GlassKit-0.9.15-preview-win-x64-public.zip':
        guides = [('START.md', 'PREVIEW15_START.md')]
    return modules, guides


def verify(path):
    where = path.resolve()
    check(where.is_relative_to(ROOT / "artifacts"), "Expected local artifacts package")
    modules, guides = contract(where.name)
    public = where.name == 'GlassKit-0.9.15-preview-win-x64-public.zip'
    expected_entries = set()
    def no_vc_bundle(names):
        for name in names:
            leaf = PurePosixPath(name.replace('\\', '/')).name.lower()
            check(not re.match(r'^(vc_redist|vcredist|msvcp|vcruntime|ucrtbase|api-ms-win-crt|concrt)|.*\.(lib|msm)$', leaf), 'Standalone CRT/SDK library not permitted: ' + leaf)
    count = 0
    with ZipFile(where) as archive:
        check(archive.testzip() is None, "Damaged outer ZIP")
        entries = {}
        for record in archive.infolist():
            key = record.filename.replace("\\", "/")
            p = PurePosixPath(key)
            check(not p.is_absolute() and ".." not in p.parts and ":" not in key, "Unexpected ZIP entry")
            if not record.is_dir():
                check(key not in entries, "Duplicate entry")
                entries[key] = record
        def content(key):
            return archive.read(entries[key])
        for module in modules:
            name = "GlassKit." + module
            project = ROOT / "src" / name
            framework = ET.parse(project / (name + ".csproj")).findtext("PropertyGroup/TargetFramework")
            source = project / "bin" / "Release" / framework
            expected = [file for file in source.iterdir()
                        if file.is_file() and file.suffix in (".exe", ".dll", ".json")]
            required = [name + ext for ext in (".exe", ".dll", ".deps.json", ".runtimeconfig.json")]
            check(set(required) <= {file.name for file in expected}, "Incomplete Release folder: " + module)
            for runtime in (source / "runtimes").glob("**/*"):
                if runtime.is_file() and module in ("ControlCenter", "Clipboard", "Look", "Workspace", "Drop"):
                    expected.append(runtime)
            for file in expected:
                key = module + "/" + file.relative_to(source).as_posix()
                check(content(key) == file.read_bytes(), "Mismatch " + key)
                count += 1
                expected_entries.add(key)
        trusted = set(content("Hub/trusted.txt").decode("utf-8-sig").split())
        nested = [key for key in entries if key.startswith("Packages/") and key.endswith(".zip")]
        check(len(nested) == len(trusted) == 2, "Audio/Dock trust list mismatch")
        found = set()
        expected_entries.update(['Hub/trusted.txt', *nested])
        if public: no_vc_bundle(entries)
        for key in nested:
            with ZipFile(BytesIO(content(key))) as package:
                check(package.testzip() is None, "Damaged nested package")
                manifest = package.read("manifest.json")
                check(DIGEST(manifest) in trusted, "Unlisted package manifest")
                meta = json.loads(manifest)
                if public:
                    names = package.namelist()
                    check(len(names) == len(set(names)) and set(names) == {'manifest.json', *meta['Files']}, 'Unexpected nested payload')
                    no_vc_bundle(names)
                module = meta["Id"]
                found.add(module)
                check(meta["Entry"] == "GlassKit." + module + ".exe", "Unexpected executable")
                for filename, digest in meta["Files"].items():
                    data = package.read(filename)
                    check(DIGEST(data) == digest and data == content(module + "/" + filename), "Nested payload mismatch")
        check(found == {"Dock", "Audio"}, "Required nested modules missing")
        for doc, original in guides:
            expected_entries.add(doc)
            check(content(doc) == (ROOT / "docs" / "stages" / original).read_bytes(), "Guide out of date")
        for notice in ("System.Management-LICENSE.txt", "THIRD-PARTY-NOTICES.TXT"):
            check(len(content(notice)) > 0, "Missing attribution")
            expected_entries.add(notice)
        if where.name.startswith("GlassKit-0.9.15-preview"):
            for doc in ("LICENSE", "THIRD_PARTY_NOTICES.md", "README.md", "docs/USER_GUIDE_EN.md", "docs/USER_GUIDE_RU.md", "docs/WINDOWS_SDK_REDISTRIBUTION.md"):
                check(content(doc) == (ROOT / doc).read_bytes(), "Preview document out of date: " + doc)
                expected_entries.add(doc)
            # Exact redistributed SDK files must remain unchanged from the restored targeting pack.
            assets = json.loads((ROOT / "src/GlassKit.Dock/obj/project.assets.json").read_text(encoding="utf-8-sig"))
            sdk_dirs = [Path(folder) / "microsoft.windows.sdk.net.ref/10.0.22621.57/lib/net8.0" for folder in assets["packageFolders"]]
            sdk = next((folder for folder in sdk_dirs if (folder / "Microsoft.Windows.SDK.NET.dll").is_file() and (folder / "WinRT.Runtime.dll").is_file()), None)
            check(sdk is not None, "Missing restored exact Windows SDK reference pack")
            for filename in ("Microsoft.Windows.SDK.NET.dll", "WinRT.Runtime.dll"):
                sdk_bytes = (sdk / filename).read_bytes()
                for key in (k for k in entries if k.endswith("/" + filename)):
                    check(content(key) == sdk_bytes, "SDK REDIST payload changed: " + key)
        if public:
            build_info = json.loads(content("BUILD_INFO.json"))
            expected_entries.add("BUILD_INFO.json")
            check(set(build_info) == {"Version", "Architecture", "SourceCommit", "DotnetSdk", "MsvcToolset", "MinimumVcRuntime", "VcRedistributableBundled"}, "Build identity fields")
            check(build_info["Version"] == "0.9.15-preview" and build_info["Architecture"] == "x64" and
                  build_info["VcRedistributableBundled"] is False, "Unexpected public release identity")
            source_commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
            check(re.fullmatch(r"[a-f0-9]{40}", build_info["SourceCommit"]) and
                  build_info["SourceCommit"] == source_commit, "Source revision mismatch")
            check(re.fullmatch(r"10\.0\.\d+", build_info["DotnetSdk"]) and
                  re.fullmatch(r"14\.\d+\.\d+\.\d+", build_info["MsvcToolset"]) and
                  build_info["MinimumVcRuntime"] == build_info["MsvcToolset"], "Build tool/runtime versions")
            check(set(entries) == expected_entries, "Unexpected public ZIP entry or missing required entry")
            check(content("System.Management-LICENSE.txt") == (ROOT / "docs/stages/cc/runtime-license.txt").read_bytes(), "System.Management license differs")
            management = next((Path(folder) / "system.management/10.0.6/THIRD-PARTY-NOTICES.TXT"
                               for folder in assets["packageFolders"]
                               if (Path(folder) / "system.management/10.0.6/THIRD-PARTY-NOTICES.TXT").is_file()), None)
            check(management is not None and content("THIRD-PARTY-NOTICES.TXT") == management.read_bytes(), "System.Management notice differs")
            check(sum(k.endswith("/Microsoft.Windows.SDK.NET.dll") for k in entries) == 6 and
                  sum(k.endswith("/WinRT.Runtime.dll") for k in entries) == 6, "Unexpected SDK REDIST payload count")
            print("PASS strict public archive allowlist, no bundled VC runtime, exact SDK/System.Management notices")
        print(f"PASS CRC, {len(modules)} modules, {count} binary/runtime files, 2 pinned nested packages, guides and licenses")
        print(f"{len(entries)} entries; {where.stat().st_size} bytes; SHA256 {DIGEST(where.read_bytes())}")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("Usage: python tools/VerifyPortable.py artifacts/workspace-acceptance/GlassKit-0.9.5-workspace-win-x64.zip")
    verify(Path(sys.argv[1]))
