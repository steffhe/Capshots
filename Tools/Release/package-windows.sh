#!/usr/bin/env bash
# Called only inside the serialized stable Windows packaging job (Git Bash on a Windows
# runner: the Inno Setup wizard compiler is Windows-only). Keep the existing portable ZIP
# and WebGL/Android artifacts independent of the managed package.
# Produces update-assets/: the Velopack update feed and packages, and Capshots-<version>-Setup.exe,
# an Inno Setup wizard (Tools/Release/Capshots.iss) that lets the player choose the install folder
# and runs Velopack's own Setup.exe with --installto.
set -euo pipefail
: "${VERSION:?}" "${GITHUB_REF_NAME:?}" "${GITHUB_REPOSITORY:?}" "${BUILD_NAME:?}"
case "$(uname -s)" in MINGW*|MSYS*|CYGWIN*) ;; *) echo "package-windows.sh must run on Windows (Git Bash)" >&2; exit 1 ;; esac
PY=$(command -v python3 || command -v python)
INNO_VERSION=6.7.1
tag="$GITHUB_REF_NAME"
package_version="$VERSION"
if [[ "$package_version" =~ ^[0-9]+\.[0-9]+$ ]]; then package_version="$package_version.0"; fi
[[ "$package_version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]
mkdir -p update-assets

# A retry after publication must use the original bytes, not silently replace
# a package with the same version. Feed publication is the commit point.
if assets=$(gh release view "$tag" --json assets --jq '.assets[].name' 2>/dev/null) &&
   grep -Fxq releases.win.json <<< "$assets"; then
  gh release download "$tag" --pattern releases.win.json --pattern '*-Setup.exe' --dir update-assets
  while IFS= read -r name; do
    [[ "$name" =~ ^[A-Za-z0-9._-]+\.nupkg$ ]]
    gh release download "$tag" --pattern "$name" --dir update-assets
  done < <(jq -er '.Assets[].FileName' update-assets/releases.win.json | tr -d '\r')
  echo "Reusing published managed assets for $tag"
else
  work=$(mktemp -d)
  trap 'rm -rf "$work"' EXIT
  mkdir -p "$work/staging/Game" "$work/packages"
  dotnet publish Launcher/Capshots.Launcher.csproj -c Release -r win-x64 \
    --self-contained true -o "$work/staging" -p:Version="$package_version"
  "$PY" -m zipfile -e "release-assets/$BUILD_NAME-$VERSION-Windows.zip" "$work/staging/Game"
  test -s "$work/staging/Game/Capshots.exe"
  test -d "$work/staging/Game/Capshots_Data"
  test -s "$work/staging/Capshots.Launcher.exe"
  dotnet tool install --tool-path "$work/tools" vpk --version 1.2.161

  # Select the highest completed stable managed release strictly older than
  # this tag. Exclude UI-created drafts, prereleases and the current retry.
  prior=$(gh api --paginate "repos/$GITHUB_REPOSITORY/releases?per_page=100" | jq -s -r --arg current "$package_version" '
    def ver: ltrimstr("v") | split(".") | map(tonumber) | if length == 2 then . + [0] else . end;
    ($current | ver) as $limit |
    [ .[][] | select(.draft == false and .prerelease == false)
      | select(.tag_name | test("^v[0-9]+\\.[0-9]+(\\.[0-9]+)?$"))
      | select((.tag_name | ver) < $limit)
      | select(any(.assets[]; .name == "releases.win.json"))
      | {tag: .tag_name, version: (.tag_name | ver), full: [.assets[].name | select(endswith("-full.nupkg"))]}
    ] | sort_by(.version) | last // empty | select(.full | length == 1) | [.tag, .full[0]] | @tsv' | tr -d '\r')
  base_name=""
  if [[ -n "$prior" ]]; then
    IFS=$'\t' read -r prior_tag base_name <<< "$prior"
    gh release download "$prior_tag" --pattern "$base_name" --dir "$work/packages"
  fi

  # The icon goes on Setup.exe, Update.exe and the install's stub; the launcher exe carries it itself.
  "$work/tools/vpk" '[win]' pack --packId HelgelandGames.Capshots \
    --packTitle Capshots --packAuthors HelgelandGames --packVersion "$package_version" \
    --packDir "$work/staging" --mainExe Capshots.Launcher.exe \
    --icon Launcher/Capshots.ico --splashImage Launcher/Capshots.png \
    --runtime win-x64 --channel win --noPortable --outputDir "$work/packages"

  shopt -s nullglob
  setup=("$work/packages/"*-Setup.exe)
  [[ ${#setup[@]} == 1 ]]
  # Publish the folder-choosing wizard instead of Velopack's one-click Setup.exe, which it embeds.
  curl -fsSL -o "$work/inno.nupkg" "https://api.nuget.org/v3-flatcontainer/tools.innosetup/$INNO_VERSION/tools.innosetup.$INNO_VERSION.nupkg"
  "$PY" -m zipfile -e "$work/inno.nupkg" "$work/inno"
  # ISCC's switches start with '/', which Git Bash would otherwise rewrite as paths.
  MSYS_NO_PATHCONV=1 "$work/inno/tools/ISCC.exe" /Qp "/DAppVersion=$package_version" \
    "/DPayload=$(cygpath -w "${setup[0]}")" "/O$(cygpath -w "$PWD/update-assets")" \
    "/F$BUILD_NAME-$VERSION-Setup" "$(cygpath -w "$PWD/Tools/Release/Capshots.iss")"
  test -s "update-assets/$BUILD_NAME-$VERSION-Setup.exe"
  for file in "$work/packages/"*.nupkg; do
    [[ "$(basename "$file")" == "$base_name" ]] || cp "$file" update-assets/
  done
  # Prior full was used only as a delta base. GitHubSource reads each release's
  # feed from that release, so advertise only assets present in this release.
  jq --arg base "$base_name" '.Assets |= map(select(.FileName != $base))' \
    "$work/packages/releases.win.json" > update-assets/releases.win.json
fi

# Validate the exact public feed against the files we will publish.
"$PY" - <<'PY'
import hashlib, json, pathlib, os
root = pathlib.Path("update-assets")
feed = json.loads((root / "releases.win.json").read_text(encoding="utf-8-sig"))
assets = feed["Assets"]
version = os.environ["VERSION"]
if version.count(".") == 1:
    version += ".0"
assert len([a for a in assets if a["FileName"].endswith("-full.nupkg")]) == 1
assert len(list(root.glob("*-Setup.exe"))) == 1
assert {a["FileName"] for a in assets} == {p.name for p in root.glob("*.nupkg")}
for asset in assets:
    name = asset["FileName"]
    assert pathlib.Path(name).name == name and asset["Version"] == version
    data = (root / name).read_bytes()
    assert len(data) == asset["Size"], name
    for key, algorithm in (("SHA256", hashlib.sha256), ("SHA1", hashlib.sha1)):
        if asset.get(key):
            assert algorithm(data).hexdigest().lower() == asset[key].lower(), name
print("Validated managed Windows release assets")
PY
