#!/usr/bin/env bash
# BadStar backup protocol. Run from Git Bash in the project folder:
#   ./backup.sh "what changed"
#
#   1. git     - scripts only (see .gitignore). Commit script work yourself first; this pushes every branch
#                to the backup drive (F:\badStar\git\BadStar.git) and the current branch to GitHub.
#   2. Plastic - models, scenes, prefabs, materials, ProjectSettings, Packages (see ignore.conf).
#                Checks in every pending change, including new files, to BadStar@AnyColourYouLike@cloud.
#   3. F:      - plain mirrors on the backup drive: the Unity project (minus Library/Temp/Logs) and the Blender sources
#                in D:\BadStar. Plastic history itself stays in the cloud; F: holds the current files.
set -u
MSG="${1:-Backup $(date '+%Y-%m-%d %H:%M')}"
PROJ="D:/MobileProjects/BadStar"
BLEND="D:/BadStar"
DEST="F:/badStar"
CM="D:/client/cm.exe"
fail=0

cd "$PROJ" || exit 1
if [ ! -d "F:/" ]; then echo "F: is not connected - plug the backup drive in and run again."; exit 1; fi
mkdir -p "$DEST"

echo "== 1. git (scripts)"
n=$(git status --porcelain | wc -l)
[ "$n" -gt 0 ] && echo "   note: $n uncommitted script change(s) are NOT in git yet (they still go to Plastic and F:)"
[ -d "$DEST/git/BadStar.git" ] || git init --bare -q "$DEST/git/BadStar.git"
# The F: drive's file system doesn't record owners, so git needs it listed as safe once
git config --global --get-all safe.directory | grep -qx "$DEST/git/BadStar.git" || git config --global --add safe.directory "$DEST/git/BadStar.git"
git remote get-url randy >/dev/null 2>&1 || git remote add randy "$DEST/git/BadStar.git"
git push -q randy --all && git push -q randy --tags && echo "   pushed all branches to F:" || { echo "   git push to F: FAILED"; fail=1; }
# The local trunk is master; on GitHub it lives as main. Other branches go up under their own name.
branch=$(git branch --show-current)
if [ "$branch" = "master" ]; then target="master:main"; else target="HEAD"; fi
git -c http.sslBackend=schannel push -q BadStar "$target" && echo "   pushed $branch to GitHub${target:+ ($target)}" || { echo "   git push to GitHub FAILED"; fail=1; }

echo "== 2. Plastic (models, scenes, settings)"
pending=$("$CM" status --short | wc -l)
if [ "$pending" -gt 0 ]; then
  echo "   checking in $pending change(s)..."
  "$CM" checkin --all --private --dependencies -c="$MSG" && echo "   Plastic check-in done" || { echo "   Plastic check-in FAILED"; fail=1; }
else
  echo "   nothing to check in"
fi

# Plastic's change detection silently skips some files: imported files that keep old dates are never added,
# and edits that leave a file the same size go unnoticed. Two checks catch both, then fix and re-verify:
#   a) every file changed since the last backup must match what Plastic holds, byte for byte
#   b) every file on disk must exist in Plastic (names compared ignoring case: Plastic keeps some old casing)
echo "   verifying Plastic..."
V=$(mktemp -d)
AREAS="Assets ProjectSettings Packages"
IGN='^(assets/assetstoretools/|assets/plugins/plasticscm)|\.private(\.[0-9]+)?(\.meta)?$'
plastic_list() { # $1 = d for folders, f for files; lower-case project-relative paths
  "$CM" ls $AREAS -R --format="{type}|{path}" | tr '\\\\' '/' \
    | awk -F'|' -v want="$1" '($1=="dir")==(want=="d") {p=$2; sub(/^[dD]:\/MobileProjects\/BadStar\//,"",p); print tolower(p)}' | sort -u
}
verify_plastic() {
  : > "$V/changed"; : > "$V/missing"
  # a) content of recently changed files
  if [ -f "$DEST/last_backup.txt" ]; then
    find $AREAS -type f -newer "$DEST/last_backup.txt" | grep -viE "$IGN" | while IFS= read -r f; do
      if "$CM" cat "$f" --file="$V/rev" >/dev/null 2>&1; then
        cmp -s "$f" "$V/rev" || echo "$f" >> "$V/changed"
      fi  # not in Plastic at all: check b) lists it
    done
  fi
  # b) files on disk that Plastic doesn't have
  plastic_list f > "$V/pfiles"; plastic_list d > "$V/pdirs"
  find $AREAS -type f | grep -viE "$IGN" | sort > "$V/disk"
  awk 'NR==FNR {have[$0]=1; next} !(tolower($0) in have)' "$V/pfiles" "$V/disk" > "$V/missing"
}
verify_plastic
nc=$(wc -l < "$V/changed"); nm=$(wc -l < "$V/missing")
if [ "$nc" -gt 0 ] || [ "$nm" -gt 0 ]; then
  echo "   Plastic missed $nc changed and $nm new file(s) - checking them in"
  head -20 "$V/changed" "$V/missing" | grep -v '^==>' | grep . | sed 's/^/     /'
  # changed files: check out so Plastic takes the new content
  [ "$nc" -gt 0 ] && tr '\n' '\0' < "$V/changed" | xargs -0 -n 40 "$CM" co --silent >/dev/null
  # new files: add the topmost folder Plastic doesn't have (recursively), or the file itself
  awk 'NR==FNR {have[$0]=1; next} {
         n=split($0, part, "/"); p=""; top=""
         for (i=1; i<n; i++) { p = (i==1 ? part[1] : p "/" part[i]); if (!(tolower(p) in have)) { top=p; break } }
         print (top=="" ? $0 : top)
       }' "$V/pdirs" "$V/missing" | sort -uf > "$V/toadd"
  [ "$nm" -gt 0 ] && tr '\n' '\0' < "$V/toadd" | xargs -0 -n 40 "$CM" add -R --silent --ignorefailed >/dev/null
  "$CM" checkin -c="$MSG (files Plastic's scan missed)" >/dev/null \
    && echo "   missed files checked in" || { echo "   check-in of missed files FAILED"; fail=1; }
  verify_plastic
  nc=$(wc -l < "$V/changed"); nm=$(wc -l < "$V/missing")
  if [ "$nc" -gt 0 ] || [ "$nm" -gt 0 ]; then
    echo "   STILL not in Plastic after the fix: $nc changed, $nm new:"; cat "$V/changed" "$V/missing" | sed 's/^/     /'; fail=1
  else
    echo "   Plastic verified: every file matches"
  fi
else
  echo "   Plastic verified: every file matches"
fi
rm -rf "$V"

echo "== 3. F: mirrors"
mirror() { # robocopy exit codes 0-7 are success
  MSYS_NO_PATHCONV=1 robocopy "$1" "$2" /MIR /R:1 /W:1 /NFL /NDL /NP /NJH "${@:3}" >/dev/null
  local rc=$?; if [ $rc -lt 8 ]; then echo "   $1 -> $2 ok"; else echo "   $1 -> $2 FAILED (robocopy $rc)"; fail=1; fi
}
mirror "D:\\MobileProjects\\BadStar" "F:\\badStar\\unity" /XD Library Temp Logs obj Build Builds UserSettings .vs .git .plastic
mirror "D:\\BadStar" "F:\\badStar\\blender"
mirror "D:\\Keys" "F:\\badStar\\keys"   # Android signing key: never in git or Plastic, so F: holds the offline copy
date '+%Y-%m-%d %H:%M' > "$DEST/last_backup.txt"

[ $fail -eq 0 ] && echo "== backup complete" || echo "== backup finished WITH ERRORS (see above)"
exit $fail
