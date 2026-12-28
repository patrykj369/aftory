#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Tests of scripts/release-source.sh on invented repositories in a temporary directory (PSCP-135). Part of scripts/check.sh.
set -euo pipefail

script="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/release-source.sh"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
export GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1
export GIT_AUTHOR_NAME=Test GIT_AUTHOR_EMAIL=test@example.com GIT_COMMITTER_NAME=Test GIT_COMMITTER_EMAIL=test@example.com
failed=0
count=0

commit() { echo "$1" > "$1"; git add "$1"; git commit -q -m "$1"; }
published() { local b; for b in $(git for-each-ref --format='%(refname:short)' refs/heads); do git update-ref "refs/remotes/origin/$b" "$b"; done; }
expect() { # expect <ok|no> <text in the output> <version> <branch>
  local output result=ok
  count=$((count + 1))
  published
  git checkout -q "$4"
  output="$("$script" "$3" "$4" 2>&1)" || result=no
  if [ "$result" != "$1" ] || ! grep -qF -- "$2" <<<"$output"; then
    echo "FAIL  $3 from $4: expected $1 with \"$2\", got $result:"; echo "$output"; failed=1
  fi
}

git init -q -b main "$work/repo"
cd "$work/repo"
commit start

# Before the first release.
expect ok "newest=true" 0.1.0 main
expect ok "newest=false" 0.1.0-rc.1 main
git tag v0.1.0-rc.1
expect no "already released" 0.1.0-rc.1 main
expect ok "may be released" 0.1.0-rc.10 main
git branch release/0.1
expect no "no released 0.1.x version" 0.1.0 release/0.1
git checkout -q main
git branch -D -q release/0.1
git update-ref -d refs/remotes/origin/release/0.1

# 0.1.0 is out, main goes on.
expect ok "may be released" 0.1.0 main
git tag v0.1.0
commit feature
expect no "not higher than 0.1.0" 0.1.0-rc.2 main
expect no "not higher than 0.1.0" 0.0.9 main
git branch feature-branch
expect no "main or release/x.y only" 0.1.1 feature-branch
git branch release/0.1.x v0.1.0
expect no "main or release/x.y only" 0.1.1 release/0.1.x

# A fix on its own branch.
git checkout -q -b release/0.1 v0.1.0
commit fix
expect ok "newest=true" 0.1.1 release/0.1
expect ok "newest=false" 0.1.1-rc.1 release/0.1
expect no "releases versions 0.1.x only" 0.2.0 release/0.1
expect no "already released" 0.1.0 release/0.1
expect no "now released from release/0.1" 0.1.1 main
git tag v0.1.1 release/0.1

# main has to take the fix over before its next version.
expect no "main does not contain 0.1.1" 0.2.0 main
git merge -q --no-edit release/0.1
expect ok "newest=true" 0.2.0 main
git tag v0.2.0

# The merge into main does not make the fix "work from main"; an older line is no longer the newest.
git checkout -q release/0.1
commit fix2
expect ok "newest=false" 0.1.2 release/0.1
expect no "already released" 0.1.1 release/0.1

# Also when the fix reaches main before its release.
git checkout -q main
git merge -q --no-edit release/0.1
expect ok "fix2" 0.1.2 release/0.1

# New features on the release branch: merged, or brought by a fix made from main.
git checkout -q main
commit feature2
git checkout -q -b fix-from-main
commit fix3
git checkout -q release/0.1
good="$(git rev-parse HEAD)"
git merge -q --no-edit fix-from-main
expect no "feature2" 0.1.2 release/0.1
git reset -q --hard "$good"
git cherry-pick fix-from-main >/dev/null
expect ok "may be released" 0.1.2 release/0.1

# A branch that lost a released fix, and a clone without history.
git checkout -q main
git branch -f release/0.1 v0.1.0
expect no "does not contain v0.1.1" 0.1.2 release/0.1
git clone -q --depth 1 "file://$work/repo" "$work/shallow"
cd "$work/shallow"
count=$((count + 1))
if output="$("$script" 0.3.0 main 2>&1)" || ! grep -q "no full history" <<<"$output"; then echo "FAIL  shallow clone: $output"; failed=1; fi

[ "$failed" -eq 0 ] && echo "$count cases of release-source.sh passed."
exit "$failed"
