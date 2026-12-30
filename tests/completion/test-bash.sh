#!/usr/bin/env bash
# Tests the app's bash completion in the bash that runs this script (CI runs /bin/bash, which is 3.2 on macOS).
# It loads the script the way the docs say, eval "$(app __completion bash)", then calls the function that
# `complete` registered with COMP_WORDS, COMP_CWORD, COMP_LINE and COMP_POINT set, as bash does on Tab.
# Usage: bash test-bash.sh [app]
# Keep this file bash 3.2 compatible: no mapfile, no associative arrays.
set -u
app=${1:-Basic}
dir=$(cd "$(dirname "$0")" && pwd)
failures=0

echo "bash ${BASH_VERSION}"

script=$("$app" __completion bash) || { echo "FAIL: '$app __completion bash' exited with an error"; exit 1; }
if ! printf '%s\n' "$script" | "$BASH" -n; then
	echo "FAIL: bash can't parse the completion script"
	exit 1
fi
echo "ok   script parses"

eval "$script"
spec=$(complete -p "$app" 2>/dev/null) || { echo "FAIL: the script registered no completion for '$app'"; exit 1; }
fn=${spec##*-F }
fn=${fn%% *}

while IFS='|' read -r name line expected; do
	case $name in '' | '#'*) continue ;; esac

	read -r -a COMP_WORDS <<<"$line"
	if [[ $line == *' ' ]]; then COMP_WORDS+=(""); fi
	COMP_CWORD=$((${#COMP_WORDS[@]} - 1))
	COMP_LINE=$line
	COMP_POINT=${#line}
	COMPREPLY=()
	"$fn" "$app" "${COMP_WORDS[COMP_CWORD]}" "${COMP_WORDS[COMP_CWORD - 1]}" </dev/null

	missing=""
	for word in $expected; do
		found=0
		for candidate in ${COMPREPLY[@]+"${COMPREPLY[@]}"}; do
			if [[ $candidate == "$word" ]]; then found=1; fi
		done
		if [[ $found == 0 ]]; then missing="$missing $word"; fi
	done

	got=$(printf '%q ' ${COMPREPLY[@]+"${COMPREPLY[@]}"})
	if [[ -z $missing ]]; then
		echo "ok   $name: [$line] -> $got"
	else
		echo "FAIL $name: [$line] -> $got (missing:$missing)"
		failures=$((failures + 1))
	fi
done <"$dir/cases.txt"

# Checks one case with a fake app: the words the script sends, and what it offers for the candidates it gets back.
# COMP_WORDS holds what bash passes: 4+ splits --level=w into three words, 3.2 doesn't. Both replace only the part after '='.
check() {
	local name=$1 expected_words=$2 expected_reply=$3
	shift 3
	COMP_WORDS=("$app" "$@")
	COMP_CWORD=$#
	COMPREPLY=()
	"$fn" "$command" "${COMP_WORDS[COMP_CWORD]}" "${COMP_WORDS[COMP_CWORD - 1]}" </dev/null
	local words reply
	words=$(cat "$sent")
	reply=${COMPREPLY[*]-}
	if [[ $words == "$expected_words" && $reply == "$expected_reply" ]]; then
		echo "ok   $name"
	else
		echo "FAIL $name: sent [$words], expected [$expected_words]; offers [$reply], expected [$expected_reply]"
		failures=$((failures + 1))
	fi
}

temp=$(mktemp -d)
trap 'rm -rf "$temp"' EXIT
sent=$temp/sent
command=$temp/fake-app # by its path, and not on PATH
printf '#!/bin/sh\nshift 3\nprintf "<%%s>" "$@" >"%s"\ncat "%s"\n' "$sent" "$temp/candidates" >"$command"
chmod +x "$command"
printf '%s\n' --level=warning >"$temp/candidates"
check "--flag=value, split (bash 4+)" "<hello><--level=w>" "warning" hello --level = w
check "--flag=, split (bash 4+)" "<hello><--level=>" "warning" hello --level =
check "--flag=value, whole (bash 3.2)" "<hello><--level=w>" "warning" hello --level=w
COMP_WORDBREAKS=${COMP_WORDBREAKS//=/}
check "--flag=value without = in COMP_WORDBREAKS" "<hello><--level=w>" "--level=warning" hello --level=w
printf '%s\n' "two words" >"$temp/candidates"
check "a candidate with a space, for an empty word" "<>" "two words" ""

# Git Bash completes the name of the app to its file name
if complete -p "$app.exe" >/dev/null 2>&1; then
	echo "ok   $app.exe completes too"
else
	echo "FAIL: the script registered no completion for '$app.exe'"
	failures=$((failures + 1))
fi

exit $((failures > 0))
