#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Says whether a version may be released from a branch (PSCP-135, ADR-037, docs/49 §7a). The workflow
# .github/workflows/release.yml asks before it builds anything; it reads only git and changes nothing.
#
#   scripts/release-source.sh <version> <branch>      e.g. 0.2.0 main, or 0.1.1 release/0.1
#
# main           a new version: higher than every released one, and with every released fix in it.
# release/x.y    only fixes to x.y: made from the tag of a released x.y version, without the commits main got since then.
#
# Looks at HEAD, the tags v* and the branches of origin, so the clone needs the whole history (fetch-depth: 0).
# On success the last line is "newest=true" or "newest=false": whether this will be the highest final version.
set -euo pipefail

[ $# -eq 2 ] || { echo "Usage: scripts/release-source.sh <version> <branch>" >&2; exit 2; }
version="$1"
branch="$2"
refuse() { echo "$1" >&2; exit 1; }

[[ "$version" =~ ^([0-9]+\.[0-9]+)\.[0-9]+(-[0-9A-Za-z.]+)?$ ]] || refuse "Version like 0.1.0 or 0.1.0-rc.1, not $version."
line="${BASH_REMATCH[1]}"
[ "$(git rev-parse --is-shallow-repository)" = false ] || refuse "This clone has no full history; fetch it first."
git rev-parse --verify -q origin/main >/dev/null || refuse "This clone does not know origin/main; fetch it first."

# "~" sorts before the end of the text, so 0.1.0-rc.1 comes before 0.1.0.
highest() { sed 's/-/~/' | sort -V | tail -1 | sed 's/~/-/'; }
versions="$(git tag --list 'v[0-9]*' | sed 's/^v//')"
finals="$(grep -v -- - <<<"$versions" || true)"
of_line="$(awk -v start="$line." 'index($0, start) == 1' <<<"$versions")"

higher_than() { # higher_than <versions>
  local last
  last="$(highest <<<"$1")"
  [ -z "$last" ] || { [ "$last" != "$version" ] && [ "$(printf '%s\n' "$last" "$version" | highest)" = "$version" ]; } ||
    refuse "$version is not higher than $last, which is already released. Take the next number."
}
if grep -qxF "$version" <<<"$versions"; then
  refuse "Version $version is already released. Released versions never change; take the next number."
fi

if [ "$branch" = main ]; then
  if git rev-parse --verify -q "origin/release/$line" >/dev/null; then
    refuse "Versions $line.x are now released from release/$line, with fixes only. A release from main needs a new second number."
  fi
  higher_than "$versions"
  for final in $finals; do
    git merge-base --is-ancestor "v$final" HEAD ||
      refuse "main does not contain $final, so its fixes would be lost. Merge release/${final%.*} into main first (a merge commit, not squash)."
  done
elif [[ "$branch" =~ ^release/[0-9]+\.[0-9]+$ ]]; then
  [ "$branch" = "release/$line" ] || refuse "$branch releases versions ${branch#release/}.x only, not $version."
  base="$(grep -v -- - <<<"$of_line" | highest || true)"
  [ -n "$base" ] || refuse "There is no released $line.x version to fix; the first one is released from main."
  git merge-base --is-ancestor "v$base" HEAD || refuse "$branch does not contain v$base. Make the branch from that tag."
  higher_than "$of_line"
  # Commits that main got after the tag must not be here, whether merged or brought by a fix branch made from main.
  # Read into variables: grep -q would close the pipe early.
  own="$(git rev-list "v$base..HEAD")"
  main="$(git rev-list --first-parent origin/main)"
  foreign="$(grep -xFf <(printf '%s\n' "$main") <<<"$own" || true)"
  if [ -n "$foreign" ]; then
    echo "$branch contains work from main, so $version would not be only a fix:" >&2
    git log --no-walk --format='  %h %s' $(head -10 <<<"$foreign") >&2
    refuse "Make the branch again from v$base and cherry-pick the fix."
  fi
  echo "Changes since $base:"
  git log --no-merges --format='  %h %s' "v$base..HEAD"
else
  refuse "A release is built from main or release/x.y only, not from $branch."
fi

echo "$version may be released from $branch."
newest=false
if [[ "$version" != *-* ]] && [ "$(printf '%s\n' "$finals" "$version" | highest)" = "$version" ]; then newest=true; fi
echo "newest=$newest"
