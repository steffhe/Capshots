#!/usr/bin/env bash
# Called only inside the serialized stable release job. Keep the existing
# portable ZIP and WebGL/Android artifacts independent of the managed package.
set -euo pipefail
: "${VERSION:?}" "${GITHUB_REF_NAME:?}" "${GITHUB_REPOSITORY:?}" "${BUILD_NAME:?}"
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
  done < <(jq -er '.Assets[].FileName' update-assets/releases.win.json)
  echo "Reusing published managed assets for $tag"
else
  work=$(mktemp -d)
  trap 'rm -rf "$work"' EXIT
  mkdir -p "$work/staging/Game" "$work/packages"
  dotnet publish Launcher/Capshots.Launcher.csproj -c Release -r win-x64 \
    --self-contained true -o "$work/staging" -p:Version="$package_version"
  unzip -q "release-assets/$BUILD_NAME-$VERSION-Windows.zip" -d "$work/staging/Game"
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
    ] | sort_by(.version) | last // empty | select(.full | length == 1) | [.tag, .full[0]] | @tsv')
  base_name=""
  if [[ -n "$prior" ]]; then
    IFS=$'\t' read -r prior_tag base_name <<< "$prior"
    gh release download "$prior_tag" --pattern "$base_name" --dir "$work/packages"
  fi

  # Velopack supports cross-compiling Windows packages on Linux.
  "$work/tools/vpk" '[win]' pack --packId HelgelandGames.Capshots \
    --packTitle Capshots --packAuthors HelgelandGames --packVersion "$package_version" \
    --packDir "$work/staging" --mainExe Capshots.Launcher.exe \
    --runtime win-x64 --channel win --noPortable --outputDir "$work/packages"

  shopt -s nullglob
  setup=("$work/packages/"*-Setup.exe)
  [[ ${#setup[@]} == 1 ]]
  cp "${setup[0]}" update-assets/
  for file in "$work/packages/"*.nupkg; do
    [[ "$(basename "$file")" == "$base_name" ]] || cp "$file" update-assets/
  done
  # Prior full was used only as a delta base. GitHubSource reads each release's
  # feed from that release, so advertise only assets present in this release.
  jq --arg base "$base_name" '.Assets |= map(select(.FileName != $base))' \
    "$work/packages/releases.win.json" > update-assets/releases.win.json
fi

# Validate the exact public feed against the files we will publish.
python3 - <<'PY'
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
