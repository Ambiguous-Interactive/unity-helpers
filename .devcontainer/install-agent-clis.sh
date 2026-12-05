#!/usr/bin/env bash
# shellcheck shell=bash
# Ensure the standalone agent CLIs and refresh the npm-managed tools.
# Lifecycle callers treat install failures as advisory.

set -euo pipefail

PACKAGES=(
    "@nanocollective/nanocoder|nanocoder"
    "@z_ai/mcp-server|zai-mcp-server"
    "mcp-remote|mcp-remote"
)
NPM_PREFIX="${NPM_CONFIG_PREFIX:-${HOME}/.local/npm}"
VIEW_TIMEOUT_SECONDS="${CODEX_NPM_VIEW_TIMEOUT_SECONDS:-20}"
INSTALL_TIMEOUT_SECONDS="${CODEX_NPM_INSTALL_TIMEOUT_SECONDS:-300}"
LOG_PREFIX="[install-agent-clis]"

log() {
    echo "${LOG_PREFIX} $*"
}

warn() {
    echo "${LOG_PREFIX} WARN: $*" >&2
}

usage() {
    cat <<'EOF'
Usage: install-agent-clis.sh [--force-latest-check]

Options:
  --force-latest-check   Also update already-installed native agent CLIs.
EOF
}

native_options=(--ensure)
while [ "$#" -gt 0 ]; do
    case "$1" in
        --force-latest-check)
            native_options=()
            ;;
        --help|-h)
            usage
            exit 0
            ;;
        *)
            warn "Unknown argument '$1'; ignoring."
            ;;
    esac
    shift
done

native_status=0
bash "$(dirname "${BASH_SOURCE[0]}")/install-native-agent-clis.sh" "${native_options[@]}" || native_status=$?

if ! command -v npm >/dev/null 2>&1; then
    warn "npm not found; skipping npm tools and MCP runtime installs."
    exit "$native_status"
fi

export NPM_CONFIG_PREFIX="${NPM_PREFIX}"
export PATH="${HOME}/.local/bin:${NPM_PREFIX}/bin:${PATH}"

if ! mkdir -p "${NPM_PREFIX}"; then
    warn "Unable to create npm prefix directory: ${NPM_PREFIX}."
    exit "$native_status"
fi

if [[ ! -w "${NPM_PREFIX}" ]]; then
    warn "npm prefix '${NPM_PREFIX}' is not writable; skipping install."
    warn "Run: sudo chown -R \"$(id -u):$(id -g)\" '${NPM_PREFIX}'"
    exit "$native_status"
fi

# Read the currently installed version from the user-global install location.
installed_version() {
    local pkg="$1"
    local pkg_json="${NPM_PREFIX}/lib/node_modules/${pkg}/package.json"
    if [[ -f "${pkg_json}" ]]; then
        if command -v jq >/dev/null 2>&1; then
            jq -r '.version // empty' "${pkg_json}" 2>/dev/null || true
        else
            grep -m1 '"version"' "${pkg_json}" | sed -E 's/.*"version"[[:space:]]*:[[:space:]]*"([^"]+)".*/\1/' || true
        fi
    fi
}

latest_version() {
    local pkg="$1"
    timeout "${VIEW_TIMEOUT_SECONDS}" npm view "${pkg}" version 2>/dev/null | tr -d '[:space:]' || true
}

# View keys are file names; npm scoped package names contain a slash.
view_key() {
    echo "${1//\//@}"
}

# Resolve every latest version concurrently: serial `npm view` calls with a 20s timeout
# each could stall a container start against a slow or unreachable registry. The
# installs stay serial because concurrent global installs into one prefix are not safe.
resolve_latest_versions() {
    VIEW_DIR="$(mktemp -d)"
    export VIEW_DIR
    for package in "${PACKAGES[@]}"; do
        pkg="${package%%|*}"
        latest_version "${pkg}" >"${VIEW_DIR}/$(view_key "${pkg}").txt" &
    done
    wait
}

ensure_package_launcher() {
    local pkg="$1" bin="$2" legacy_launcher="${HOME}/.local/bin/$2"
    local installed_launcher="${NPM_PREFIX}/bin/${bin}"
    [[ -x "$installed_launcher" ]] || return 1
    if [[ -L "$legacy_launcher" && ! "$legacy_launcher" -ef "$installed_launcher" &&
        "$(readlink -m -- "$legacy_launcher")" == "${HOME}/.local/lib/node_modules/${pkg}/"* ]]; then
        ln -sfnT -- "$installed_launcher" "$legacy_launcher"
    fi
}

install_package() {
    local pkg="$1" bin="$2" latest="$3"
    local attempt
    for attempt in 1 2 3; do
        if timeout "${INSTALL_TIMEOUT_SECONDS}" npm install -g "${pkg}@${latest}" --silent --no-fund --no-audit; then
            hash -r 2>/dev/null || true
            if ensure_package_launcher "${pkg}" "${bin}"; then
                log "${pkg} ready: $(${bin} --version 2>/dev/null | head -1 || echo "${latest}")"
                return 0
            fi
            warn "${bin} launcher unavailable after install attempt ${attempt}/3."
        else
            warn "npm install failed for ${pkg} (attempt ${attempt}/3)."
        fi
        sleep "$((2 ** (attempt - 1)))"
    done
    warn "Failed to install ${pkg} after 3 attempts; continuing without it."
    return 1
}

failures=0

resolve_latest_versions
trap 'rm -rf "${VIEW_DIR}"' EXIT

for package in "${PACKAGES[@]}"; do
    pkg="${package%%|*}"
    bin="${package##*|}"

    installed="$(installed_version "${pkg}")"
    latest="$(tr -d '[:space:]' <"${VIEW_DIR}/$(view_key "${pkg}").txt" 2>/dev/null || true)"

    if [[ -z "${latest}" ]]; then
        if [[ -n "${installed}" ]] && ensure_package_launcher "${pkg}" "${bin}"; then
            log "Registry unreachable; keeping installed ${pkg}@${installed}."
        else
            warn "Registry unreachable and ${bin} is not installed; will retry later."
            failures=$((failures + 1))
        fi
        continue
    fi

    if [[ "${installed}" == "${latest}" ]]; then
        if ensure_package_launcher "${pkg}" "${bin}"; then
            log "${pkg}@${installed} already up-to-date."
            continue
        fi
        warn "${pkg}@${installed} is registered but ${bin} is unavailable; reinstalling."
    fi

    log "Installing ${pkg}@${latest} (previously: ${installed:-not installed})"
    if ! install_package "${pkg}" "${bin}" "${latest}"; then
        failures=$((failures + 1))
    fi
done

if [ "${failures}" -gt 0 ]; then
    warn "${failures} package(s) could not be verified; continuing without them."
fi

exit "$native_status"
