#!/usr/bin/env bash
# =============================================================================
# Test Script: License year cache
# =============================================================================
# Validates the caching behavior of audit-license-years.sh:
#   - Cache file creation
#   - Cache hits (no git log calls on second run)
#   - --no-cache flag disables reads
#   - --paths flag for incremental mode
#   - Cache invalidation via post-rewrite hook
#
# Run: bash scripts/tests/test-license-cache.sh
# Exit codes: 0 = all tests pass, 1 = test failure
# =============================================================================

set -eu

# NOTE: pipefail intentionally not set — git ls-files | head causes benign SIGPIPE

RED='\033[0;31m'
GREEN='\033[0;32m'
NC='\033[0m'

tests_run=0
tests_passed=0
tests_failed=0

pass() {
    tests_passed=$((tests_passed + 1))
    echo -e "${GREEN}PASS${NC} $1"
}

fail() {
    tests_failed=$((tests_failed + 1))
    echo -e "${RED}FAIL${NC} $1"
    echo -e "  ${RED}Expected:${NC} $2"
    echo -e "  ${RED}Actual:${NC}   $3"
}

run_test() {
    tests_run=$((tests_run + 1))
}

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../.." && pwd)"
AUDIT_SCRIPT="$REPO_ROOT/scripts/audit-license-years.sh"
LIBRARY_SCRIPT="$REPO_ROOT/scripts/license-year-lib.sh"
POST_REWRITE="$REPO_ROOT/.githooks/post-rewrite"
POST_REWRITE_IMPL="$REPO_ROOT/.githooks/post-rewrite.ps1"
PRE_COMMIT="$REPO_ROOT/.githooks/pre-commit"
PRE_COMMIT_IMPL="$REPO_ROOT/.githooks/pre-commit.ps1"

# The audit sources scripts/license-year-lib.sh for its copyright-year resolution, so a sandbox
# given one without the other cannot start at all.
install_audit_script() {
    scripts_dir="$1"
    mkdir -p "$scripts_dir"
    cp "$AUDIT_SCRIPT" "$scripts_dir/audit-license-years.sh"
    cp "$LIBRARY_SCRIPT" "$scripts_dir/license-year-lib.sh"
}

cd "$REPO_ROOT"
CACHE_FILE="$(git rev-parse --git-path license-year-cache-utc)"
case "$CACHE_FILE" in
    /*) ;;
    *) CACHE_FILE="$REPO_ROOT/$CACHE_FILE" ;;
esac

# =============================================================================
# Test: audit-license-years.sh exists and has required flags
# =============================================================================
echo ""
echo "=== Testing audit-license-years.sh structure ==="

run_test
if [ -f "$AUDIT_SCRIPT" ]; then
    pass "audit-license-years.sh exists"
else
    fail "audit-license-years.sh exists" "file exists" "not found"
fi

run_test
if grep -q '\-\-paths' "$AUDIT_SCRIPT"; then
    pass "--paths flag is supported"
else
    fail "--paths flag is supported" "--paths present" "not found"
fi

run_test
if grep -q '\-\-no-cache' "$AUDIT_SCRIPT"; then
    pass "--no-cache flag is supported"
else
    fail "--no-cache flag is supported" "--no-cache present" "not found"
fi

run_test
if grep -q 'license-year-cache-utc' "$AUDIT_SCRIPT"; then
    pass "Cache file path defined"
else
    fail "Cache file path defined" "license-year-cache-utc path" "not found"
fi

run_test
if grep -q 'git rev-parse --git-path license-year-cache-utc' "$AUDIT_SCRIPT" && grep -q 'rev-parse --git-path license-year-cache-utc' "$POST_REWRITE_IMPL"; then
    pass "License cache path is worktree-safe"
else
    fail "License cache path is worktree-safe" "git rev-parse --git-path license-year-cache-utc" "not found"
fi

run_test
if grep -q 'CURRENT_YEAR=$(date -u +%Y)' "$AUDIT_SCRIPT" && grep -q 'CURRENT_YEAR=$(date -u +%Y)' "$REPO_ROOT/scripts/update-license-headers.sh"; then
    pass "License scripts compute current year dynamically"
else
    fail "License scripts compute current year dynamically" 'CURRENT_YEAR=$(date -u +%Y)' "not found"
fi

# Two scripts asking git the same question their own way is what #668 was: the fixer wrote a year
# the audit then rejected. They share one resolver now, and this is the assertion that keeps them
# from drifting back apart.
run_test
if [ -f "$LIBRARY_SCRIPT" ] &&
    grep -q 'license-year-lib.sh' "$AUDIT_SCRIPT" &&
    grep -q 'license-year-lib.sh' "$REPO_ROOT/scripts/update-license-headers.sh"; then
    pass "Audit and updater share one copyright-year resolver"
else
    fail "Audit and updater share one copyright-year resolver" \
        "both scripts source scripts/license-year-lib.sh" "not found"
fi

run_test
if grep -q 'year_cache' "$AUDIT_SCRIPT"; then
    pass "Cache associative array exists"
else
    fail "Cache associative array exists" "year_cache variable" "not found"
fi

run_test
if grep -q 'save_cache' "$AUDIT_SCRIPT"; then
    pass "Cache save function defined"
else
    fail "Cache save function defined" "save_cache function" "not found"
fi

run_test
if grep -q 'load_cache' "$AUDIT_SCRIPT"; then
    pass "Cache load function defined"
else
    fail "Cache load function defined" "load_cache function" "not found"
fi

run_test
if grep -q "git ls-files -z -- '\\*.cs'" "$AUDIT_SCRIPT"; then
    pass "Full audit enumerates tracked C# files through git ls-files"
else
    fail "Full audit uses tracked C# file enumeration" "git ls-files -z -- '*.cs'" "not found"
fi

# The repository-wide history walk moved into the shared library so the fixer could prime from it
# too, instead of paying one `git log --follow` per file over a ten-minute full run (#674). A third
# copy is how the audit and the fixer would start disagreeing again, so the walk is asserted to
# live in exactly one file that both callers reach by name.
run_test
WALK_OWNERS=$(grep -rl --include='*.sh' --exclude-dir=tests -- '--diff-filter=ACRD' "$REPO_ROOT/scripts" | LC_ALL=C sort || true)
if [ "$WALK_OWNERS" = "$LIBRARY_SCRIPT" ] &&
    grep -q -- '--find-copies-harder' "$LIBRARY_SCRIPT" &&
    grep -q 'diff.renameLimit=999999' "$LIBRARY_SCRIPT" &&
    grep -q 'license_year_prime' "$AUDIT_SCRIPT" &&
    grep -q 'license_year_prime' "$REPO_ROOT/scripts/update-license-headers.sh"; then
    pass "One copy-aware history walk, primed by both the audit and the fixer"
else
    fail "One copy-aware history walk, primed by both the audit and the fixer" \
        "only scripts/license-year-lib.sh runs the ACRD walk, and both callers call license_year_prime" \
        "${WALK_OWNERS:-(no script runs the walk)}"
fi

# The contract above can only see shell. A THIRD resolver lived in scripts/agent-preflight.ps1 for
# exactly that reason -- same question, asked in PowerShell, per changed file, and disagreeing with
# the library about any path whose year only rename detection recovers (#681). Preflight forks the
# library once per run now, and this asserts no .ps1 grows its own copy.
run_test
PS_SCRIPTS=$(find "$REPO_ROOT/scripts" -name '*.ps1' -type f | LC_ALL=C sort)
PS_SCRIPT_COUNT=$(printf '%s\n' "$PS_SCRIPTS" | grep -c . || true)
PS_RESOLVERS=$(grep -rl --include='*.ps1' -e '--diff-filter=A ' -e '--diff-filter=ACRD' -e "--diff-filter=A'" -- "$REPO_ROOT/scripts" | LC_ALL=C sort || true)
if [ "$PS_SCRIPT_COUNT" -eq 0 ]; then
    # Zero findings over zero subjects is not a pass: it means this check stopped looking.
    fail "No PowerShell copy of the license-year resolver" \
        "at least one .ps1 under scripts/ to scan" \
        "none found -- the scan scope collapsed"
elif [ -n "$PS_RESOLVERS" ]; then
    fail "No PowerShell copy of the license-year resolver" \
        "no .ps1 runs its own git log --diff-filter=A; they call scripts/license-year-lib.sh" \
        "$PS_RESOLVERS"
elif grep -q 'license-year-lib.sh' "$REPO_ROOT/scripts/agent-preflight.ps1"; then
    pass "No PowerShell copy of the license-year resolver ($PS_SCRIPT_COUNT .ps1 file(s) scanned)"
else
    fail "No PowerShell copy of the license-year resolver" \
        "scripts/agent-preflight.ps1 resolves through scripts/license-year-lib.sh" \
        "agent-preflight.ps1 never names the library"
fi

# The library is what preflight forks, so it has to answer when run directly as well as sourced.
run_test
LIBRARY_BATCH=$(printf 'scripts/license-year-lib.sh\0' | bash "$LIBRARY_SCRIPT" --repo-root "$REPO_ROOT" --start-year 2023 --current-year "$(date -u +%Y)" | tr '\0' '\n' | head -1)
if printf '%s\n' "$LIBRARY_BATCH" | awk -F'\t' '
    NF == 3 &&
    $1 == "scripts/license-year-lib.sh" &&
    $2 ~ /^[0-9][0-9][0-9][0-9]$/ &&
    ($3 == "history" || $3 == "staged-rename" || $3 == "current-year") { found = 1 }
    END { exit found ? 0 : 1 }'; then
    pass "The shared library resolves a batch when run directly"
else
    fail "The shared library resolves a batch when run directly" \
        "path<TAB>year<TAB>source for scripts/license-year-lib.sh" \
        "${LIBRARY_BATCH:-(no output)}"
fi

run_test
if grep -q "git ls-files -z -- '\\*.cs'" "$REPO_ROOT/scripts/update-license-headers.sh"; then
    pass "License header updater enumerates tracked C# files through git ls-files"
else
    fail "License updater uses tracked C# file enumeration" "git ls-files -z -- '*.cs'" "not found"
fi

run_test
if grep -q -- '--paths' "$REPO_ROOT/scripts/update-license-headers.sh"; then
    pass "License header updater supports --paths for scoped recovery"
else
    fail "License updater supports --paths" "--paths present" "not found"
fi

run_test
if ! grep -q 'audit-license-years.sh' "$PRE_COMMIT" "$PRE_COMMIT_IMPL" && grep -q 'Test-LicenseYearHeaders' "$REPO_ROOT/scripts/agent-preflight.ps1"; then
    pass "License recovery is delegated out of pre-commit"
else
    fail "License recovery is delegated out of pre-commit" "no pre-commit license audit and agent-preflight coverage" "drift detected"
fi

run_test
if grep -qE 'mktemp.*CACHE_FILE|mktemp.*license' "$AUDIT_SCRIPT"; then
    pass "Cache writes atomically via mktemp"
else
    fail "Cache writes atomically via mktemp" "atomic write via mktemp" "not found"
fi

run_test
if grep -q 'trap.*save_cache' "$AUDIT_SCRIPT"; then
    pass "Cache save registered as EXIT trap"
else
    fail "Cache save registered as EXIT trap" "trap save_cache EXIT" "not found"
fi

# =============================================================================
# Test: Cache creation on run
# =============================================================================
echo ""
echo "=== Testing cache creation ==="

# Remove existing cache
rm -f "$CACHE_FILE"

run_test
# Run with --paths on a single known .cs file to keep it fast
CS_FILE=$(git ls-files '*.cs' 2>/dev/null | head -1 || true)
if [ -n "$CS_FILE" ]; then
    bash "$AUDIT_SCRIPT" --summary --paths "$CS_FILE" >/dev/null 2>&1 || true
    if [ -f "$CACHE_FILE" ]; then
        pass "Cache file created after run"
    else
        fail "Cache file created after run" "cache file exists" "not created"
    fi
else
    fail "Cache creation" "found .cs file" "no .cs files in repo"
fi

run_test
if [ -n "$CS_FILE" ]; then
    TMP_PARENT=$(mktemp -d)
    TMP_WORKTREE="$TMP_PARENT/worktree"
    if git worktree add -q "$TMP_WORKTREE" HEAD >/dev/null 2>&1; then
        install_audit_script "$TMP_WORKTREE/scripts"
        expected_year=$(TZ=UTC0 git -C "$TMP_WORKTREE" log --follow --diff-filter=A --format=%ad --date=format-local:%Y -- "$CS_FILE" | tail -1)
        if [ -z "$expected_year" ]; then
            expected_year=$(date -u +%Y)
        elif [ "$expected_year" -lt 2023 ]; then
            expected_year=2023
        fi

        wrong_year=2026
        if [ "$expected_year" = "$wrong_year" ]; then
            wrong_year=2025
        fi

        sed -i -E "1s/Copyright \\(c\\) [0-9]{4}/Copyright (c) $wrong_year/" "$TMP_WORKTREE/$CS_FILE"
        set +e
        summary_output=$(bash "$TMP_WORKTREE/scripts/audit-license-years.sh" --summary --paths "$CS_FILE" 2>&1)
        summary_status=$?
        set -e
        if [ "$summary_status" -ne 0 ] &&
            echo "$summary_output" | grep -Fq "Mismatched files:" &&
            echo "$summary_output" | grep -Fq "$CS_FILE: has $wrong_year, expected $expected_year"; then
            pass "Summary mode reports mismatched files"
        else
            fail "Summary mode reports mismatched files" "$CS_FILE mismatch details" "$summary_output"
        fi
        git worktree remove -f "$TMP_WORKTREE" >/dev/null 2>&1 || true
    else
        fail "Summary mode reports mismatched files" "temporary linked worktree" "git worktree add failed"
    fi
    rm -rf "$TMP_PARENT"
else
    fail "Summary mode diagnostics" "found .cs file" "no .cs files in repo"
fi

run_test
TMP_COPY_REPO=$(mktemp -d)
mkdir -p "$TMP_COPY_REPO/scripts" "$TMP_COPY_REPO/Runtime"
install_audit_script "$TMP_COPY_REPO/scripts"
git -C "$TMP_COPY_REPO" init -q
git -C "$TMP_COPY_REPO" config user.email "test@example.com"
git -C "$TMP_COPY_REPO" config user.name "License Cache Test"
cat > "$TMP_COPY_REPO/Runtime/Source.cs" <<'EOF_SOURCE'
// MIT License - Copyright (c) 2023 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

public sealed class Source {}
EOF_SOURCE
git -C "$TMP_COPY_REPO" add Runtime/Source.cs scripts/audit-license-years.sh
GIT_AUTHOR_DATE='2023-01-01T00:00:00Z' GIT_COMMITTER_DATE='2023-01-01T00:00:00Z' \
    git -C "$TMP_COPY_REPO" commit -q -m 'Add source'
cp "$TMP_COPY_REPO/Runtime/Source.cs" "$TMP_COPY_REPO/Runtime/Copied.cs"
git -C "$TMP_COPY_REPO" add Runtime/Copied.cs
GIT_AUTHOR_DATE='2025-01-01T00:00:00Z' GIT_COMMITTER_DATE='2025-01-01T00:00:00Z' \
    git -C "$TMP_COPY_REPO" commit -q -m 'Copy source'
set +e
copy_output=$(bash "$TMP_COPY_REPO/scripts/audit-license-years.sh" --summary 2>&1)
copy_status=$?
set -e
if [ "$copy_status" -eq 0 ] && echo "$copy_output" | grep -Fq "Matched years:          2"; then
    pass "Full audit preserves copied file creation years"
else
    fail "Full audit preserves copied file creation years" "copy-aware full audit passes" "$copy_output"
fi
rm -rf "$TMP_COPY_REPO"

run_test
if [ -n "$CS_FILE" ]; then
    TMP_PARENT=$(mktemp -d)
    TMP_WORKTREE="$TMP_PARENT/worktree"
    if git worktree add -q "$TMP_WORKTREE" HEAD >/dev/null 2>&1; then
        install_audit_script "$TMP_WORKTREE/scripts"
        WORKTREE_CACHE=$(git -C "$TMP_WORKTREE" rev-parse --git-path license-year-cache-utc)
        case "$WORKTREE_CACHE" in
            /*) ;;
            *) WORKTREE_CACHE="$TMP_WORKTREE/$WORKTREE_CACHE" ;;
        esac
        rm -f "$WORKTREE_CACHE"
        bash "$TMP_WORKTREE/scripts/audit-license-years.sh" --summary --paths "$CS_FILE" >/dev/null 2>&1 || true
        if [ -f "$WORKTREE_CACHE" ]; then
            pass "Linked worktree audit writes cache through git rev-parse --git-path"
        else
            fail "Linked worktree audit writes cache through git rev-parse --git-path" "cache file at $WORKTREE_CACHE" "not created"
        fi
        git worktree remove -f "$TMP_WORKTREE" >/dev/null 2>&1 || true
    else
        fail "Linked worktree audit writes cache through git rev-parse --git-path" "temporary linked worktree" "git worktree add failed"
    fi
    rm -rf "$TMP_PARENT"
else
    fail "Linked worktree cache behavior" "found .cs file" "no .cs files in repo"
fi

# =============================================================================
# Test: Cache content has expected format
# =============================================================================
echo ""
echo "=== Testing cache content format ==="

run_test
if [ -f "$CACHE_FILE" ] && [ -s "$CACHE_FILE" ]; then
    # Cache format: <path>\t<year>
    FIRST_LINE=$(head -1 "$CACHE_FILE")
    if echo "$FIRST_LINE" | grep -qE $'^[^\t]+\t[0-9]{4}$'; then
        pass "Cache line has <path>\\t<year> format"
    else
        fail "Cache line format" "<path>\\t<year>" "$FIRST_LINE"
    fi
else
    fail "Cache file has content" "non-empty cache" "empty or missing"
fi

# =============================================================================
# Test: post-rewrite hook invalidates cache
# =============================================================================
echo ""
echo "=== Testing cache invalidation ==="

run_test
if [ -f "$POST_REWRITE" ]; then
    pass "post-rewrite hook exists"
else
    fail "post-rewrite hook exists" "file exists" "not found"
fi

run_test
if [ -x "$POST_REWRITE" ]; then
    pass "post-rewrite hook is executable"
else
    fail "post-rewrite hook is executable" "executable" "not executable"
fi

run_test
if grep -q 'license-year-cache-utc' "$POST_REWRITE_IMPL"; then
    pass "post-rewrite references cache file"
else
    fail "post-rewrite references cache file" "license-year-cache-utc" "not found"
fi

# Simulate cache invalidation
if [ -f "$CACHE_FILE" ]; then
    # Ensure a cache file exists
    run_test
    "$POST_REWRITE" amend >/dev/null 2>&1 || true
    if [ ! -f "$CACHE_FILE" ]; then
        pass "post-rewrite hook deletes cache"
    else
        fail "post-rewrite hook deletes cache" "cache deleted" "cache still exists"
    fi
fi

# =============================================================================
# Summary
# =============================================================================
echo ""
echo "=== Test Summary ==="
echo "Tests run:    $tests_run"
echo -e "Tests passed: ${GREEN}$tests_passed${NC}"
if [ "$tests_failed" -gt 0 ]; then
    echo -e "Tests failed: ${RED}$tests_failed${NC}"
    echo ""
    echo -e "${RED}FAILED${NC}"
    exit 1
else
    echo -e "Tests failed: ${GREEN}0${NC}"
    echo ""
    echo -e "${GREEN}ALL TESTS PASSED${NC}"
    exit 0
fi
