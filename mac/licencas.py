"""As licenças do que vai dentro do app, lidas dos pacotes que foram usados."""
import json, re, sys
from pathlib import Path

HERE = Path(__file__).resolve().parent


def main(runtime, output):
    assets = json.loads((HERE / "obj/project.assets.json").read_text(encoding="utf-8"))
    cache = Path(next(iter(assets["packageFolders"])))
    mine = (HERE.parent / "LICENSE").read_text(encoding="utf-8")
    texts = {"Alvis Home": mine, "Inter": (HERE.parent / "app/Fonts/Inter-OFL.txt").read_text(encoding="utf-8")}
    places = {name: library["path"] for name, library in assets["libraries"].items() if library["type"] == "package"}
    dotnet = cache / f"microsoft.netcore.app.runtime.{runtime}"
    places[".NET"] = max(dotnet.iterdir(), key=lambda path: path.stat().st_mtime).relative_to(cache).as_posix()
    for name, place in places.items():
        if any(part in name.lower() for part in ("win32", "windows", "linux", "webassembly", "x11", "freedesktop", "dbus", "buildservices")):
            continue
        found = [file for file in sorted((cache / place).iterdir()) if re.match(r"(LICENSE|THIRD-PARTY)", file.name, re.I)]
        for file in found:
            texts[f"{name} · {file.name}"] = file.read_text(encoding="utf-8-sig", errors="replace")
        if not found:
            manifest = next((cache / place).glob("*.nuspec")).read_text(encoding="utf-8-sig")
            kind, owner = re.search(r'<license type="expression">(.+?)<', manifest), re.search(r"<copyright>(.+?)<", manifest)
            if not kind or kind[1] != "MIT":
                raise SystemExit(f"Confira a licença de {name}.")
            texts[name] = f"{owner[1] if owner else ''}\n\n" + mine[mine.index("Permission is hereby granted"):]
    joined = {}
    for name, text in texts.items():
        joined.setdefault(text.replace("\r\n", "\n").strip(), []).append(name)
    Path(output).write_text("\n\n---\n".join("\n".join(names) + "\n\n" + text for text, names in joined.items()), encoding="utf-8")


main(*sys.argv[1:])
