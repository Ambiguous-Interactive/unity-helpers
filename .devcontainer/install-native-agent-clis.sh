#!/usr/bin/env bash
set -euo pipefail

usage() {
    printf '%s\n' 'Usage: install-native-agent-clis.sh [--ensure] [claude|codex|opencode]'
}

ensure_only=false
if [[ "${1:-}" == --ensure ]]; then
    ensure_only=true
    shift
fi
agents=(claude codex opencode)
case "${1:-}" in
    '') ;;
    --help|-h) usage; exit 0 ;;
    claude|codex|opencode) agents=("$1"); shift ;;
    *) usage >&2; exit 2 ;;
esac
if (( $# != 0 )); then
    usage >&2
    exit 2
fi

bin_dir="$HOME/.local/bin"
claude_versions="$(readlink -m -- "${XDG_DATA_HOME:-$HOME/.local/share}/claude/versions")"
codex_root="$(readlink -m -- "${CODEX_HOME:-$HOME/.codex}/packages/standalone")"
opencode_bin="$(readlink -m -- "$HOME/.opencode/bin")/opencode"
version_timeout="${CODEX_VERSION_TIMEOUT_SECONDS:-10}"
install_timeout="${AGENT_CLI_INSTALL_TIMEOUT_SECONDS:-360}"
export PATH="$bin_dir:$PATH"

mkdir -p "$bin_dir"
exec 9>"$bin_dir/.agent-cli-install.lock"
if ! flock -w "$install_timeout" 9; then
    printf '%s\n' '[native-agents] Could not acquire the CLI install lock.' >&2
    exit 1
fi

native_target() {
    local target="$1" agent="$2"
    case "$agent:$target" in
        claude:"$claude_versions/"* | opencode:"$opencode_bin" | \
        codex:"$codex_root/releases/"* | codex:"$codex_root/current/bin/codex" | \
        codex:"$codex_root/current/codex") return 0 ;;
        *) return 1 ;;
    esac
}

native_version() {
    local launcher="$1" agent="$2" target
    target="$(readlink -f -- "$launcher")" && native_target "$target" "$agent" &&
        timeout "$version_timeout" "$launcher" --version
}

legacy_launcher() {
    local target="$1" agent="$2"
    case "$agent:$target" in
        claude:*/lib/node_modules/@anthropic-ai/claude-code/* | \
        codex:*/lib/node_modules/@openai/codex/* | \
        opencode:*/lib/node_modules/opencode-ai/* | \
        opencode:*/lib/node_modules/@opencode/cli/*) return 0 ;;
        *) return 1 ;;
    esac
}

link_native() {
    local target="$1" launcher="$2" agent="$3"
    native_version "$target" "$agent" && ln -sfnT -- "$target" "$launcher"
}

repair_claude_launcher() {
    local launcher="$1" versions version
    [[ -d "$claude_versions" ]] || return 1
    versions="$(find "$claude_versions" -maxdepth 1 -regextype posix-extended -type f -executable \
        -regex '.*/[0-9]+\.[0-9]+\.[0-9]+(-[[:alnum:].-]+)?' -printf '%f\n' | sort -Vr)" || return 1
    [[ -n "$versions" ]] || return 1
    while IFS= read -r version; do
        link_native "$claude_versions/$version" "$launcher" claude && return 0
    done <<< "$versions"
    return 1
}

install_agent() (
    local agent="$1" launcher="$bin_dir/$1" target url scratch_parent scratch='' previous_claude_link=''
    target="$(readlink -m -- "$launcher")" || return 1
    if [[ -e "$launcher" || -L "$launcher" ]] &&
        ! native_target "$target" "$agent" &&
        ! { [[ -L "$launcher" ]] && legacy_launcher "$target" "$agent"; }; then
        printf '[native-agents] Move your custom launcher at %s before installing %s.\n' "$launcher" "$agent" >&2
        return 1
    fi

    if [[ "$ensure_only" == true ]]; then
        if native_version "$launcher" "$agent"; then
            return 0
        fi
        case "$agent" in
            claude) repair_claude_launcher "$launcher" && return 0 ;;
            codex)
                link_native "$codex_root/current/bin/codex" "$launcher" codex && return 0
                link_native "$codex_root/current/codex" "$launcher" codex && return 0
                ;;
            opencode) link_native "$opencode_bin" "$launcher" opencode && return 0 ;;
        esac
    fi

    # Vendor archives can fill the devcontainer's /tmp filesystem during extraction.
    scratch_parent="${XDG_CACHE_HOME:-$HOME/.cache}"
    case "$agent" in
        claude) url=https://claude.ai/install.sh ;;
        codex) url=https://chatgpt.com/codex/install.sh ;;
        opencode)
            url=https://opencode.ai/v2/install
            # OpenCode publishes with mv, which needs one filesystem for atomic replacement.
            scratch_parent="${opencode_bin%/*}"
            ;;
    esac
    mkdir -p "$scratch_parent" || return 1
    scratch="$(mktemp -d "$scratch_parent/agent-cli-install.XXXXXX")" || return 1
    # shellcheck disable=SC2317 # Invoked by the EXIT trap.
    cleanup() {
        local result=$?
        if (( result != 0 )) && [[ -n "$previous_claude_link" ]]; then
            if [[ ! -e "$launcher" && ! -L "$launcher" ]] ||
                native_target "$(readlink -m -- "$launcher")" claude; then
                ln -sfnT -- "$previous_claude_link" "$launcher"
            fi
        fi
        rm -rf -- "$scratch"
    }
    trap cleanup EXIT
    trap 'exit 130' INT
    trap 'exit 143' TERM
    export TMPDIR="$scratch"
    curl --fail --silent --show-error --location --proto '=https' --proto-redir '=https' \
        --connect-timeout 10 --max-time 60 "$url" > "$scratch/$agent.sh" || return 1

    case "$agent" in
        claude)
            # The native installer refuses to replace a launcher it does not own.
            if [[ -L "$launcher" ]]; then
                previous_claude_link="$(readlink -- "$launcher")" || return 1
                if legacy_launcher "$target" "$agent"; then
                    unlink -- "$launcher" || return 1
                fi
            fi
            timeout "$install_timeout" bash "$scratch/claude.sh" latest </dev/null || return 1
            # npm cleanup can remove the launcher after Claude reports a successful install.
            if [[ ! -e "$launcher" && ! -L "$launcher" ]]; then
                repair_claude_launcher "$launcher" || return 1
            fi
            ;;
        codex)
            CODEX_INSTALL_DIR="$bin_dir" CODEX_NON_INTERACTIVE=true \
                timeout "$install_timeout" sh "$scratch/codex.sh" --release latest </dev/null || return 1
            ;;
        opencode)
            env -u VERSION timeout "$install_timeout" bash "$scratch/opencode.sh" --no-modify-path </dev/null || return 1
            link_native "$opencode_bin" "$launcher" opencode || return 1
            ;;
    esac
    native_version "$launcher" "$agent"
)

status=0
# A global npm update can reclaim a command link while an old package still owns its name.
if command -v npm >/dev/null 2>&1 &&
    [[ "$(timeout "$version_timeout" npm config get prefix 2>/dev/null)" == "$HOME/.local" ]]; then
    if timeout "$version_timeout" npm config set prefix "$HOME/.local/npm" --location=user &&
        [[ "$(timeout "$version_timeout" npm config get prefix 2>/dev/null)" == "$HOME/.local/npm" ]]; then
        printf '%s\n' '[native-agents] Moved future global npm installs to ~/.local/npm.'
    else
        printf '%s\n' '[native-agents] The npm prefix move did not take effect.' \
            "Unset NPM_CONFIG_PREFIX or set it to $HOME/.local/npm, then rerun this script." >&2
        status=1
    fi
fi

for agent in "${agents[@]}"; do
    if version="$(install_agent "$agent")"; then
        printf '[native-agents] %s ready (%s)\n' "$agent" "${version##*$'\n'}"
    else
        printf '[native-agents] %s install/update failed. Re-run: bash .devcontainer/install-native-agent-clis.sh %s\n' "$agent" "$agent" >&2
        if [[ -n "$version" ]]; then printf '%s\n' "$version" >&2; fi
        status=1
    fi
done
exit "$status"
