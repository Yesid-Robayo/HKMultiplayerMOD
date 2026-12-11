"""Archivos para el botón «Actualizar» del juego (src/HKMultiplayer/Game/Updater.cs), a partir de la carpeta Managed ya
armada de un paquete.

- Cada archivo del mod (Mods/HKMultiplayer/*.dll|pdb|xml) se publica suelto, con el sistema en el nombre
  (HKMultiplayer-windows.dll): es lo que cambia en casi todas las versiones.
- Los de la Modding API (los .dll|pdb|xml sueltos de Managed) van seguidos en uno solo, HKMultiplayer-api-<sistema>.bin,
  que solo se baja si alguno cambió; el manifiesto dice dónde empieza y cuánto mide cada uno.
- HKMultiplayer-update-<sistema>.json: el manifiesto, sin firmar (se firma aparte, con la clave que no está en este
  repositorio). Lleva la versión del juego para la que es la Modding API (la del instalador) y su revisión.

Uso: python -I tools/make-update.py <carpeta Managed> <carpeta de salida> <windows|macos|linux> <versión del mod>
"""
import hashlib
import json
import os
import re
import subprocess
import sys

MOD = "HKMultiplayer"
EXTENSIONS = {".dll", ".pdb", ".xml"}
# Ensamblados del juego o de Unity que nunca van en una actualización (salvo los dos que parchea la Modding API)
GAME_PREFIXES = ("unityengine", "unity.", "mscorlib", "netstandard", "system.", "mono.security", "playmaker",
                 "assembly-csharp-firstpass", "teamcherry.")
API_EXCEPTIONS = {"System.ValueTuple.dll", "TeamCherry.Localization.dll", "TeamCherry.Localization.xml"}
MAX_API_FILES = 40
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def fail(message):
    print(f"make-update: {message}", file=sys.stderr)
    sys.exit(1)


def game_version():
    """La versión de Hollow Knight de la Modding API: la que comprueba el instalador."""
    with open(os.path.join(ROOT, "tools", "installer", "launcher", "Common.cs"), encoding="utf-8") as f:
        match = re.search(r'GameVersion\s*=\s*"([^"]+)"', f.read())
    if not match:
        fail("no encontré GameVersion en tools/installer/launcher/Common.cs")
    return match.group(1)


def api_revision():
    """El último commit que cambió la Modding API."""
    revision = subprocess.run(["git", "-C", ROOT, "log", "-1", "--format=%H", "--", "modding-api"],
                              capture_output=True, text=True, check=True).stdout.strip()
    if not revision:
        fail("no se pudo saber la revisión de la Modding API (git log -- modding-api)")
    return revision


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def files_in(folder):
    if not os.path.isdir(folder):
        fail(f"no existe {folder}")
    return sorted(name for name in os.listdir(folder)
                  if os.path.isfile(os.path.join(folder, name)) and os.path.splitext(name)[1].lower() in EXTENSIONS)


def main():
    if len(sys.argv) != 5 or sys.argv[3] not in ("windows", "macos", "linux"):
        fail("uso: make-update.py <carpeta Managed> <carpeta de salida> <windows|macos|linux> <versión del mod>")
    managed, out, platform, version = sys.argv[1:]
    os.makedirs(out, exist_ok=True)
    assets, files = [], []

    # El mod: un archivo publicado por archivo
    mod_folder = os.path.join(managed, "Mods", MOD)
    mod_files = files_in(mod_folder)
    if f"{MOD}.dll" not in mod_files:
        fail(f"falta {MOD}.dll en {mod_folder}")
    for name in mod_files:
        with open(os.path.join(mod_folder, name), "rb") as f:
            data = f.read()
        stem, ext = os.path.splitext(name)
        asset = f"{stem}-{platform}{ext}"
        with open(os.path.join(out, asset), "wb") as f:
            f.write(data)
        assets.append({"name": asset, "size": len(data), "sha256": sha256(data)})
        files.append({"path": f"Mods/{MOD}/{name}", "asset": asset, "offset": 0, "size": len(data), "sha256": sha256(data)})

    # La Modding API: todos seguidos en uno
    api_files = files_in(managed)
    if "Assembly-CSharp.dll" not in api_files:
        fail(f"falta Assembly-CSharp.dll en {managed}")
    # Solo la Modding API (vendor/modding-api/OutputFinal), nunca la Managed completa de un juego: sus ensamblados no se
    # publican
    game_files = [name for name in api_files
                  if name.lower().startswith(GAME_PREFIXES) and name not in API_EXCEPTIONS]
    if game_files or len(api_files) > MAX_API_FILES:
        fail(f"{managed} no parece solo la Modding API ({', '.join(game_files[:5]) or f'{len(api_files)} archivos'})")
    blob_name = f"{MOD}-api-{platform}.bin"
    blob = bytearray()
    for name in api_files:
        with open(os.path.join(managed, name), "rb") as f:
            data = f.read()
        files.append({"path": name, "asset": blob_name, "offset": len(blob), "size": len(data), "sha256": sha256(data)})
        blob += data
    with open(os.path.join(out, blob_name), "wb") as f:
        f.write(blob)
    assets.append({"name": blob_name, "size": len(blob), "sha256": sha256(bytes(blob))})

    manifest = {
        "mod": MOD,
        "version": version,
        "platform": platform,
        "game": game_version(),
        "apiRevision": api_revision(),
        "assets": assets,
        "files": files,
    }
    path = os.path.join(out, f"{MOD}-update-{platform}.json")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(json.JSONEncoder(indent=2).encode(manifest))
        f.write("\n")
    print(f"{os.path.basename(path)}: {len(mod_files)} archivos del mod y {len(api_files)} de la Modding API "
          f"({len(blob) // 1024} KB juntos); falta firmarlo")


if __name__ == "__main__":
    main()
