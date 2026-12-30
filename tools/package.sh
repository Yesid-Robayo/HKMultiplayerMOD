#!/usr/bin/env bash
# Arma el paquete para jugadores: out/package/HKMultiplayer-<versión>.zip, con una carpeta HKMultiplayer-<versión>:
#   HKMultiplayer Setup.exe                    el instalador (ventana para instalar, actualizar o desinstalar;
#                                              tools/installer/launcher). Es el mismo archivo en todas las versiones
#                                              mientras no cambie su código: lee la versión del mod de su .dll
#   LEEME.txt, README.txt                      instrucciones en español y en inglés (con la instalación a mano)
#   LICENSE.txt, THIRD_PARTY_NOTICES.txt       licencia del mod y avisos de los componentes de terceros
#   files/hollow_knight_Data/Managed/          la Modding API compilada (vendor/modding-api/OutputFinal) y
#                                              Mods/HKMultiplayer (el mod y su cifrado, BouncyCastle, y
#                                              HKMultiplayer.api: la revisión de la Modding API)
#   files-1.5.78/hollow_knight_Data/Managed/   lo mismo para Hollow Knight 1.5.78 (experimental), solo si se da
#                                              EXPERIMENTAL_DIR. El instalador elige según la versión del juego
#   SHA256SUMS.txt                             hashes de los archivos: el instalador comprueba el paquete y lo copiado
# Y al lado, out/package/HKMultiplayer-<versión>-update/: lo del botón «Actualizar» del juego (tools/make-update.py; el
# manifiesto se firma antes de publicarlo).
# Nada más del juego de Team Cherry: solo los dos ensamblados que parchea la Modding API (Assembly-CSharp.dll y
# TeamCherry.Localization.dll), que forman parte de ella.
# Uso: bash tools/package.sh   (compila el mod en Release antes de empaquetar)
#   EXPERIMENTAL_DIR=<carpeta>   carpeta con hollow_knight_Data/Managed: la Modding API 77 y Mods/HKMultiplayer compilado para
#                                la 1.5.78, de la misma versión que este
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
MOD_NAME="HKMultiplayer"
API_DIR="$ROOT/vendor/modding-api/OutputFinal"
BUILD_DIR="$ROOT/out/$MOD_NAME"
MOD_FILES=("$MOD_NAME.dll" "$MOD_NAME.pdb" "BouncyCastle.Cryptography.dll")

fail() { echo "package.sh: $*" >&2; exit 1; }

VERSION="$(grep -oE 'const string Version = "[^"]+"' "$ROOT/src/$MOD_NAME/${MOD_NAME}Mod.cs" | cut -d'"' -f2)"
[ -n "$VERSION" ] || fail "no se encontró la versión en src/$MOD_NAME/${MOD_NAME}Mod.cs"
# El instalador lee la versión instalada del archivo (AssemblyVersion): si no coincide, diría otra versión
ASSEMBLY_VERSION="$(grep -oE '<AssemblyVersion>[^<]+' "$ROOT/src/$MOD_NAME/$MOD_NAME.csproj" | cut -d'>' -f2)"
[ "$ASSEMBLY_VERSION" = "$VERSION.0" ] || [ "$ASSEMBLY_VERSION" = "$VERSION" ] ||
  fail "la versión del código ($VERSION) y la del .csproj ($ASSEMBLY_VERSION) no coinciden"
NAME="$MOD_NAME-$VERSION"
PACKAGE_DIR="$ROOT/out/package"
STAGE="$PACKAGE_DIR/$NAME"
ZIP="$PACKAGE_DIR/$NAME.zip"
MANAGED="$STAGE/files/hollow_knight_Data/Managed"

# Sin la clave pública de las actualizaciones, el botón «Actualizar» de esta versión no aceptaría ninguna
UPDATE_KEY="$(grep -oE 'const string PublicKey = "[^"]*"' "$ROOT/src/$MOD_NAME/Game/Updater.cs" | cut -d'"' -f2)"
[ ${#UPDATE_KEY} -eq 44 ] || fail "falta la clave pública de las actualizaciones en src/$MOD_NAME/Game/Updater.cs"

[ -f "$API_DIR/Assembly-CSharp.dll" ] || fail "falta la Modding API compilada en vendor/modding-api/OutputFinal (solo en local)"

echo "compilando $MOD_NAME $VERSION..."
build_log="$(dotnet build "$ROOT/src/$MOD_NAME/$MOD_NAME.csproj" -c Release -nologo -v:q 2>&1)" || {
  echo "$build_log" | grep -E " error " | sed -E 's/ \[.*//' >&2
  fail "no compila"
}
for file in "${MOD_FILES[@]}"; do
  [ -f "$BUILD_DIR/$file" ] || fail "falta out/$MOD_NAME/$file tras compilar"
done

echo "compilando el instalador..."
# Sin la versión del mod (-p:Version): con ella el .exe cambiaba en cada versión y SmartScreen le quitaba la reputación
SETUP_OUT="$ROOT/out/setup"
setup_log="$(dotnet build "$ROOT/tools/installer/launcher/SetupLauncher.csproj" -c Release -nologo -v:q \
  -o "$SETUP_OUT" 2>&1)" || {
  echo "$setup_log" | grep -E " error " | sed -E 's/ \[.*//' >&2
  fail "el instalador no compila"
}
[ -f "$SETUP_OUT/HKMultiplayer Setup.exe" ] || fail "falta out/setup/HKMultiplayer Setup.exe tras compilar"

rm -rf "$STAGE" "$ZIP"
mkdir -p "$MANAGED/Mods/$MOD_NAME"

# Modding API: todo OutputFinal salvo su README (en inglés, con otras instrucciones de instalación)
find "$API_DIR" -maxdepth 1 -type f ! -name "README.md" -exec cp {} "$MANAGED/" \;
for file in "${MOD_FILES[@]}"; do
  cp "$BUILD_DIR/$file" "$MANAGED/Mods/$MOD_NAME/"
done

# La versión experimental, para otra versión del juego (ver tools/installer/launcher/GameEdition.cs)
if [ -n "${EXPERIMENTAL_DIR:-}" ]; then
  EXPERIMENTAL="$EXPERIMENTAL_DIR/hollow_knight_Data/Managed"
  for file in "Assembly-CSharp.dll" "Mods/$MOD_NAME/$MOD_NAME.dll"; do
    [ -f "$EXPERIMENTAL/$file" ] || fail "falta $file en EXPERIMENTAL_DIR"
  done
  mkdir -p "$STAGE/files-1.5.78/hollow_knight_Data"
  cp -r "$EXPERIMENTAL" "$STAGE/files-1.5.78/hollow_knight_Data/"
  # Las dos tienen que ser la misma versión del mod: el paquete y el instalador solo dicen una
  versions="$(powershell.exe -NoProfile -Command "Get-ChildItem -LiteralPath '$(cygpath -w "$STAGE")' -Recurse -Filter '$MOD_NAME.dll' | ForEach-Object { \$_.VersionInfo.FileVersion } | Sort-Object -Unique" | tr -d '\r')"
  [ "$(printf '%s\n' "$versions" | grep -c .)" = "1" ] || fail "la versión experimental del mod no es la misma: $(echo $versions)"
fi

# Instalador e instrucciones (en español y en inglés)
cp "$SETUP_OUT/HKMultiplayer Setup.exe" "$STAGE/HKMultiplayer Setup.exe"
for readme in LEEME.txt README.txt; do
  sed "s/@VERSION@/$VERSION/g" "$ROOT/tools/installer/$readme" > "$STAGE/$readme"
done
# Licencia del mod y avisos de los componentes de terceros que van en el paquete (sus licencias MIT lo piden)
sed 's/$/\r/' "$ROOT/LICENSE" > "$STAGE/LICENSE.txt"
sed 's/$/\r/' "$ROOT/THIRD_PARTY_NOTICES.txt" > "$STAGE/THIRD_PARTY_NOTICES.txt"

# Sin rutas de este PC dentro de las DLL (el compilador guarda la del .pdb, con el usuario de Windows, y la Modding API
# compilada aquí la llevaba)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$(cygpath -w "$ROOT/tools/strip-pdb-paths.ps1")" "$(cygpath -w "$STAGE")"

# Revisión de la Modding API (el último commit que la cambió), junto al mod: dice qué API se instaló
API_REVISION="$(git -C "$ROOT" log -1 --format=%H -- modding-api)"
[ -n "$API_REVISION" ] || fail "no se pudo saber la revisión de la Modding API (git log -- modding-api)"
printf '%s\n' "$API_REVISION" > "$MANAGED/Mods/$MOD_NAME/HKMultiplayer.api"

# Inventario con hashes
(cd "$STAGE" && find ./files* -type f -print0 | sort -z | xargs -0 sha256sum > SHA256SUMS.txt)

# Archivos para actualizar desde el juego (el mod suelto y la Modding API en uno) y su manifiesto, sin firmar: se firma
# aparte, con la clave que no está en este repositorio. Son los mismos bytes que los del paquete completo
UPDATE_DIR="$PACKAGE_DIR/$NAME-update"
rm -rf "$UPDATE_DIR"
python -I "$ROOT/tools/make-update.py" "$MANAGED" "$UPDATE_DIR" windows "$VERSION" || fail "no se armó la actualización"
UPDATES="$MOD_NAME-update-windows.json"
if [ -n "${EXPERIMENTAL_DIR:-}" ]; then
  python -I "$ROOT/tools/make-update.py" "$STAGE/files-1.5.78/hollow_knight_Data/Managed" "$UPDATE_DIR" windows-1.5.78 "$VERSION" ||
    fail "no se armó la actualización de la versión experimental"
  UPDATES="$UPDATES y $MOD_NAME-update-windows-1.5.78.json"
fi

# Zip con la carpeta del paquete dentro (tar.exe de Windows: rutas con "/", las lee cualquier descompresor)
WIN_TAR="/c/Windows/System32/tar.exe"
if [ -x "$WIN_TAR" ]; then
  (cd "$PACKAGE_DIR" && "$WIN_TAR" -a -cf "$NAME.zip" "$NAME")
else
  powershell.exe -NoProfile -Command "Compress-Archive -Path '$(cygpath -w "$STAGE")' -DestinationPath '$(cygpath -w "$ZIP")' -Force"
fi
rm -rf "$STAGE"
[ -f "$ZIP" ] || fail "no se creó el zip"
echo "out/package/$NAME.zip ($(( $(stat -c %s "$ZIP") / 1024 )) KB)"
echo "out/package/$NAME-update/ (para actualizar desde el juego; falta firmar $UPDATES)"
