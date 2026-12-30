"""Archivos para el botón «Actualizar» del juego (src/HKMultiplayer/Game/Updater.cs), a partir de la carpeta Managed ya
armada de un paquete.

- Los archivos publicados se juntan en dos por sistema, para que la release no lleve una lista larga de archivos sueltos.
  El botón baja un archivo publicado entero solo si cambió alguno de los que lleva dentro; el manifiesto dice dónde
  empieza y cuánto mide cada uno:
  - HKMultiplayer-<sistema>.bin: el mod (Mods/HKMultiplayer/HKMultiplayer.dll|pdb|xml), lo que cambia en casi todas las
    versiones.
  - HKMultiplayer-libs-<sistema>.bin: lo que casi nunca cambia: las dependencias del mod (BouncyCastle, en
    Mods/HKMultiplayer) y la Modding API (los .dll|pdb|xml sueltos de Managed).
- HKMultiplayer-update-<sistema>.json: el manifiesto, sin firmar (se firma aparte, con la clave que no está en este
  repositorio). Lleva la versión del juego para la que es la Modding API (la del instalador) y su revisión.

Con windows-1.5.78, la compilación para esa versión de Hollow Knight: solo la carpeta del mod, sin la Modding API, que ahí es
de todos los mods del jugador (el instalador también deja la que haya).

Uso: python -I tools/make-update.py <carpeta Managed> <carpeta de salida> <windows|macos|linux|windows-1.5.78> <versión del mod>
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
PLATFORMS = ("windows", "macos", "linux", "windows-1.5.78")
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def fail(message):
    print(f"make-update: {message}", file=sys.stderr)
    sys.exit(1)


def modded_game_version(edition):
    """La versión completa de Hollow Knight de esa edición, la que comprueba el instalador (1.5.78 → 1.5.78.11833)."""
    with open(os.path.join(ROOT, "tools", "installer", "launcher", "GameEdition.cs"), encoding="utf-8") as f:
        match = re.search(r'Version\s*=\s*"(' + re.escape(edition) + r'\.\d+)"', f.read())
    if not match:
        fail(f"no encontré la versión {edition} en tools/installer/launcher/GameEdition.cs")
    return match.group(1)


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
    if len(sys.argv) != 5 or sys.argv[3] not in PLATFORMS:
        fail(f"uso: make-update.py <carpeta Managed> <carpeta de salida> <{'|'.join(PLATFORMS)}> <versión del mod>")
    managed, out, platform, version = sys.argv[1:]
    os.makedirs(out, exist_ok=True)
    edition = platform.partition("-")[2]
    assets, files = [], []

    def pack(blob_name, entries):
        """Escribe los archivos seguidos en uno publicado y los apunta en el manifiesto con su posición."""
        blob = bytearray()
        for path, data in entries:
            files.append({"path": path, "asset": blob_name, "offset": len(blob), "size": len(data), "sha256": sha256(data)})
            blob += data
        with open(os.path.join(out, blob_name), "wb") as f:
            f.write(blob)
        assets.append({"name": blob_name, "size": len(blob), "sha256": sha256(bytes(blob))})
        return len(blob)

    def read(folder, name):
        with open(os.path.join(folder, name), "rb") as f:
            return f.read()

    # El mod y sus dependencias
    mod_folder = os.path.join(managed, "Mods", MOD)
    mod_files = files_in(mod_folder)
    if f"{MOD}.dll" not in mod_files:
        fail(f"falta {MOD}.dll en {mod_folder}")
    own = [name for name in mod_files if os.path.splitext(name)[0] == MOD]
    deps = [name for name in mod_files if name not in own]
    mod_size = pack(f"{MOD}-{platform}.bin", [(f"Mods/{MOD}/{name}", read(mod_folder, name)) for name in own])

    # La Modding API, con las dependencias del mod
    api_files = [] if edition else files_in(managed)
    if not edition and "Assembly-CSharp.dll" not in api_files:
        fail(f"falta Assembly-CSharp.dll en {managed}")
    # Solo la Modding API (vendor/modding-api/OutputFinal), nunca la Managed completa de un juego: sus ensamblados no se
    # publican
    game_files = [name for name in api_files
                  if name.lower().startswith(GAME_PREFIXES) and name not in API_EXCEPTIONS]
    if game_files or len(api_files) > MAX_API_FILES:
        fail(f"{managed} no parece solo la Modding API ({', '.join(game_files[:5]) or f'{len(api_files)} archivos'})")
    libs_size = pack(f"{MOD}-libs-{platform}.bin",
                     [(f"Mods/{MOD}/{name}", read(mod_folder, name)) for name in deps] +
                     [(name, read(managed, name)) for name in api_files])

    manifest = {
        "mod": MOD,
        "version": version,
        "platform": platform,
        "game": modded_game_version(edition) if edition else game_version(),
        # Con edición no se cambia la Modding API: solo se dice para cuál es
        "apiRevision": edition or api_revision(),
        "assets": assets,
        "files": files,
    }
    path = os.path.join(out, f"{MOD}-update-{platform}.json")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(json.JSONEncoder(indent=2).encode(manifest))
        f.write("\n")
    print(f"{os.path.basename(path)}: el mod ({', '.join(own)}, {mod_size // 1024} KB) y {len(deps)} dependencias con "
          f"{len(api_files)} archivos de la Modding API ({libs_size // 1024} KB); falta firmarlo")


if __name__ == "__main__":
    main()
