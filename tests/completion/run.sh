#!/usr/bin/env bash
# Runs the completion tests for one shell. The app (examples/Basic, published as "Basic") must be on PATH.
# Usage: bash tests/completion/run.sh bash|zsh|fish
# bash runs /bin/bash, the system bash: 3.2 on macOS, as most macOS users have, and Git Bash on Windows.
set -euo pipefail
dir=$(cd "$(dirname "$0")" && pwd)

case ${1:-} in
	bash)
		/bin/bash "$dir/test-bash.sh"
		# Git Bash has no expect
		if [[ $OSTYPE != msys && $OSTYPE != cygwin ]]; then expect "$dir/test-bash-tab.exp" /bin/bash; fi
		;;
	zsh) zsh -f "$dir/test-zsh.zsh" ;;
	fish) fish --no-config "$dir/test-fish.fish" ;;
	*) echo "usage: run.sh bash|zsh|fish" >&2; exit 2 ;;
esac
