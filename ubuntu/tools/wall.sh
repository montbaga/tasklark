#!/bin/bash
# The wall between Taski for Windows and Taski for Ubuntu. Usage: wall.sh [what to compare with, such as origin/main]
# 1. A change is for one of them, never for both. What people read (README.md, docs/) may go along with either.
# 2. Nothing that builds the Windows app knows of ubuntu/.
# 3. The downloads for Ubuntu in README.md and on the website are of the version that is here.
set -euo pipefail
cd "$(dirname "$0")/../.."
bad=0

base=${1:-origin/main}
changed=$(git diff --name-only "$(git merge-base "$base" HEAD)" HEAD)
ubuntu=$(grep -E '^(ubuntu/|\.github/workflows/ubuntu\.yml$)' <<< "$changed" || true)
windows=$(grep -vE '^(ubuntu/|\.github/workflows/ubuntu\.yml$|docs/|README\.md$|$)' <<< "$changed" || true)
if [ -n "$ubuntu" ] && [ -n "$windows" ]; then
    echo "This change touches Ubuntu and the Windows app together. Please make two of it. Outside of ubuntu/:"
    sed 's/^/  /' <<< "$windows"
    bad=1
fi

if git grep -nIE 'ubuntu[/\\]' -- '*.csproj' '*.slnx' '*.props' '*.targets' tools .github/workflows ':!ubuntu' ':!.github/workflows/ubuntu.yml'; then
    echo "The Windows app must not use anything from ubuntu/."
    bad=1
fi

version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' ubuntu/Directory.Build.props)
if grep -noE 'ubuntu-v[0-9.]+/tasklark_[0-9.]+_amd64|tasklark_[0-9.]+_amd64' README.md docs/index.html | grep -vE ":(ubuntu-v$version/)?tasklark_${version}_amd64$"; then
    echo "These downloads are not of version $version."
    bad=1
fi

[ $bad = 0 ] && echo "The wall stands: $(grep -c . <<< "$ubuntu" || true) files for Ubuntu, $(grep -c . <<< "$windows" || true) for Windows."
exit $bad
