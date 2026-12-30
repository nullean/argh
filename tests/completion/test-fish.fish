#!/usr/bin/env fish
# Tests the app's fish completion. It installs the script the way the docs say, as <app>.fish in a
# completions directory that fish autoloads, then asks fish's own engine with complete --do-complete,
# which is what Tab uses.
# Usage: fish --no-config test-fish.fish [app]
set -l app Basic
if set -q argv[1]
    set app $argv[1]
end
set -l dir (status dirname)
set -l failures 0

echo "fish $version"

set -l completions (mktemp -d)
if not $app __completion fish >$completions/$app.fish
    echo "FAIL: '$app __completion fish' exited with an error"
    exit 1
end
if not fish --no-execute $completions/$app.fish
    echo "FAIL: fish can't parse the completion script"
    exit 1
end
echo "ok   script parses"

set -p fish_complete_path $completions

for entry in (string match -rv '^(#|$)' <$dir/cases.txt)
    set -l parts (string split '|' -- $entry)
    set -l name $parts[1]
    set -l line $parts[2]
    set -l expected (string split -n ' ' -- $parts[3])

    # Each result is "candidate", or "candidate<TAB>description".
    set -l got (complete --do-complete "$line" | string replace -r '[[:space:]].*' '')
    set -l missing
    for word in $expected
        contains -- $word $got; or set -a missing $word
    end

    set -l shown (string join ' ' -- (string escape -- $got))
    if test (count $missing) -eq 0
        echo "ok   $name: [$line] -> $shown"
    else
        echo "FAIL $name: [$line] -> $shown (missing: $missing)"
        set failures (math $failures + 1)
    end
end

test $failures -eq 0
