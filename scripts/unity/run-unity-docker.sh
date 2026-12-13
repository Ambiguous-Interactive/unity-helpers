#!/usr/bin/env bash
set -euo pipefail

###############################################################################
# run-unity-docker.sh
#
# Core wrapper that runs any Unity command inside the GameCI Docker container.
# Handles license activation, workspace mounting, and exit code passthrough.
#
# Environment variables:
#   UNITY_VERSION        - Unity Editor version (default: 2021.3.45f1)
#   UNITY_IMAGE_VERSION  - GameCI image version (default: 3)
#   UNITY_LICENSE        - Contents of a machine-matched .ulf license file
#   UNITY_SERIAL         - Pro/manual license serial key
#   UNITY_EMAIL          - Unity account email (required for Pro; recommended for Personal)
#   UNITY_PASSWORD       - Unity account password (required for Pro; recommended for Personal)
#   UNITY_TEST_PROJECT_DIR - Path to test project (default: /home/vscode/.unity-test-project)
#   UNITY_USE_XVFB       - Set to 1 to install xvfb and use xvfb-run (for PlayMode tests)
#   UNITY_TIMEOUT        - Main Unity command timeout in seconds (default: 1800)
#   UNITY_TIMEOUT_EXECUTABLE - Optional host GNU timeout command or path
#   UNITY_LICENSE_ACTIVATION_TIMEOUT - Per-attempt activation timeout (default: 300)
#   UNITY_LICENSE_RETURN_TIMEOUT - Serial return timeout in seconds (default: 300)
#   UNITY_TERMINATION_GRACE_SECONDS - TERM-to-KILL grace period (default: 30)
#   UNITY_CONTAINER_WRAPPER_SECONDS - Container orchestration reserve (default: 60)
#   UNITY_DOCKER_CLIENT_TIMEOUT - Per-client API overhead bound (default: 30)
#   UNITY_DOCKER_CLIENT_KILL_GRACE - Docker CLI TERM-to-KILL grace (default: 10)
#
# Usage:
#   ./run-unity-docker.sh -batchmode -nographics -quit -projectPath /project -logFile -
###############################################################################

select_gnu_timeout() {
    local candidates=(timeout gnutimeout gtimeout)
    if [[ -n "${1:-}" ]]; then
        candidates=("$1")
    fi
    local candidate resolved version directory
    for candidate in "${candidates[@]}"; do
        resolved="$(command -v -- "${candidate}" || true)"
        if [[ -z "${resolved}" || ! -f "${resolved}" || ! -x "${resolved}" ]]; then
            continue
        fi
        version="$("${resolved}" --version 2>/dev/null)" || continue
        case "${version%%$'\n'*}" in
            *'(GNU coreutils)'*)
                directory="$(cd -- "$(dirname -- "${resolved}")" && pwd -P)" || continue
                printf '%s/%s\n' "${directory}" "$(basename -- "${resolved}")"
                return 0
                ;;
        esac
    done
    echo "ERROR: GNU coreutils timeout is required before Unity credential loading or license activation." >&2
    echo "Install GNU coreutils (Ubuntu 26.04: gnu-coreutils) and set UNITY_TIMEOUT_EXECUTABLE=gnutimeout, or put GNU timeout on PATH." >&2
    return 2
}

GNU_TIMEOUT_BIN="$(select_gnu_timeout "${UNITY_TIMEOUT_EXECUTABLE:-}")"

UNITY_VERSION="${UNITY_VERSION:-2021.3.45f1}"
UNITY_IMAGE_VERSION="${UNITY_IMAGE_VERSION:-3}"
UNITY_TEST_PROJECT_DIR="${UNITY_TEST_PROJECT_DIR:-/home/vscode/.unity-test-project}"
UNITY_USE_XVFB="${UNITY_USE_XVFB:-0}"
UNITY_TIMEOUT="${UNITY_TIMEOUT:-1800}"
UNITY_LICENSE_ACTIVATION_TIMEOUT="${UNITY_LICENSE_ACTIVATION_TIMEOUT:-300}"
UNITY_LICENSE_RETURN_TIMEOUT="${UNITY_LICENSE_RETURN_TIMEOUT:-300}"
UNITY_TERMINATION_GRACE_SECONDS="${UNITY_TERMINATION_GRACE_SECONDS:-30}"
UNITY_CONTAINER_WRAPPER_SECONDS="${UNITY_CONTAINER_WRAPPER_SECONDS:-60}"
UNITY_DOCKER_CLIENT_TIMEOUT="${UNITY_DOCKER_CLIENT_TIMEOUT:-30}"
UNITY_DOCKER_CLIENT_KILL_GRACE="${UNITY_DOCKER_CLIENT_KILL_GRACE:-10}"

for timeout_variable in \
    UNITY_TIMEOUT \
    UNITY_LICENSE_ACTIVATION_TIMEOUT \
    UNITY_LICENSE_RETURN_TIMEOUT \
    UNITY_TERMINATION_GRACE_SECONDS \
    UNITY_CONTAINER_WRAPPER_SECONDS \
    UNITY_DOCKER_CLIENT_TIMEOUT \
    UNITY_DOCKER_CLIENT_KILL_GRACE
do
    timeout_value="${!timeout_variable}"
    if [[ ! "${timeout_value}" =~ ^[1-9][0-9]*$ ]]; then
        echo "ERROR: ${timeout_variable} must be a positive integer number of seconds." >&2
        exit 2
    fi
done

# Cover two activation attempts (online plus file fallback), the main command,
# serial return, and their four in-container TERM-to-KILL grace periods. The
# host timeout adds its own Docker CLI kill grace outside this duration.
UNITY_CONTAINER_TIMEOUT=$((
    (2 * UNITY_LICENSE_ACTIVATION_TIMEOUT) +
    UNITY_TIMEOUT +
    UNITY_LICENSE_RETURN_TIMEOUT +
    (4 * UNITY_TERMINATION_GRACE_SECONDS) +
    UNITY_CONTAINER_WRAPPER_SECONDS
))
UNITY_CONTAINER_STOP_SECONDS=$((
    (2 * UNITY_TERMINATION_GRACE_SECONDS) +
    UNITY_LICENSE_RETURN_TIMEOUT +
    UNITY_CONTAINER_WRAPPER_SECONDS
))
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
WORKSPACE_DIR="$(cd "${SCRIPT_DIR}/../.." && pwd)"

# shellcheck source=scripts/unity/lib/license-cache-dir.sh
source "${SCRIPT_DIR}/lib/license-cache-dir.sh"

# Store cache in the persistent test-project volume by default to avoid
# workspace ownership/commit risks -- unless that volume is itself inside the
# uploaded .artifacts tree, in which case it moves to RUNNER_TEMP. Can be
# overridden via UNITY_LICENSE_CACHE_DIR; see lib/license-cache-dir.sh.
UNITY_LICENSE_CACHE_DIR="$(resolve_unity_license_cache_dir \
    "${UNITY_TEST_PROJECT_DIR}" "${WORKSPACE_DIR}" "${UNITY_LICENSE_CACHE_DIR:-}")"
UNITY_LICENSE_CACHE_LOCAL_DIR="${UNITY_LICENSE_CACHE_DIR}/local-share-unity3d"
UNITY_LICENSE_CACHE_CONFIG_DIR="${UNITY_LICENSE_CACHE_DIR}/config-unity3d"

# ── Auto-load credentials from .unity-secrets/ ──────────────────────────────
# File-based secrets take lower priority than environment variables.
# Generated by: pwsh -NoProfile -File scripts/unity/setup-license.ps1
SECRETS_DIR="${WORKSPACE_DIR}/.unity-secrets"

if [[ -z "${UNITY_LICENSE:-}" && -f "${SECRETS_DIR}/license.ulf" ]]; then
    UNITY_LICENSE="$(cat "${SECRETS_DIR}/license.ulf")"
    export UNITY_LICENSE
    echo "==> [run-unity-docker] Loaded license from .unity-secrets/license.ulf"
fi

if [[ -f "${SECRETS_DIR}/credentials.env" ]]; then
    _CREDS_LOADED=0
    # Parse KEY=VALUE pairs safely (no shell execution, skip comments/blanks)
    while IFS='=' read -r key value || [[ -n "${key}" ]]; do
        # Skip comments and empty lines
        [[ -z "${key}" || "${key}" =~ ^[[:space:]]*# ]] && continue
        # Trim whitespace (use printf to avoid echo interpreting -n/-e/backslashes)
        key="$(printf '%s' "${key}" | tr -d '[:space:]')"
        value="$(printf '%s' "${value}" | sed 's/^[[:space:]]*//;s/[[:space:]]*$//')"
        # Only set if not already in environment.
        # Note: UNITY_LICENSE_TYPE is intentionally not consumed here — license type
        # is inferred from which env vars are set (UNITY_LICENSE vs UNITY_SERIAL).
        case "${key}" in
            UNITY_SERIAL)
                if [[ -z "${UNITY_SERIAL:-}" ]]; then
                    UNITY_SERIAL="${value}"
                    export UNITY_SERIAL
                    _CREDS_LOADED=1
                fi
                ;;
            UNITY_EMAIL)
                if [[ -z "${UNITY_EMAIL:-}" ]]; then
                    UNITY_EMAIL="${value}"
                    export UNITY_EMAIL
                    _CREDS_LOADED=1
                fi
                ;;
            UNITY_PASSWORD)
                if [[ -z "${UNITY_PASSWORD:-}" ]]; then
                    UNITY_PASSWORD="${value}"
                    export UNITY_PASSWORD
                    _CREDS_LOADED=1
                fi
                ;;
        esac
    done < "${SECRETS_DIR}/credentials.env"
    if [[ "${_CREDS_LOADED}" -eq 1 ]]; then
        echo "==> [run-unity-docker] Loaded credentials from .unity-secrets/credentials.env"
    fi
    unset _CREDS_LOADED
fi

UNITY_IMAGE="unityci/editor:ubuntu-${UNITY_VERSION}-base-${UNITY_IMAGE_VERSION}"

echo "==> [run-unity-docker] Unity image: ${UNITY_IMAGE}"
echo "==> [run-unity-docker] Workspace: ${WORKSPACE_DIR}"
echo "==> [run-unity-docker] Test project: ${UNITY_TEST_PROJECT_DIR}"
echo "==> [run-unity-docker] Unity cache: ${UNITY_LICENSE_CACHE_DIR}"
echo "==> [run-unity-docker] Arguments: $*"
echo "==> [run-unity-docker] Unity command timeout: ${UNITY_TIMEOUT}s"
echo "==> [run-unity-docker] Container timeout: ${UNITY_CONTAINER_TIMEOUT}s"

# Safely escape arguments for passing through bash -c
# Using printf '%q' preserves argument boundaries and escapes shell metacharacters
if [[ $# -gt 0 ]]; then
    ESCAPED_ARGS=$(printf '%q ' "$@")
else
    ESCAPED_ARGS=""
fi

# Build the inner script that runs inside the Docker container.
# All credential env vars (UNITY_LICENSE, UNITY_SERIAL, UNITY_EMAIL, UNITY_PASSWORD)
# are passed via Docker -e flags and expanded inside the container only.
# Single-quoted heredoc sections ensure no host-side expansion of credentials.
INNER_SCRIPT='#!/usr/bin/env bash
set -euo pipefail

GNU_TIMEOUT_BIN="$(select_gnu_timeout)"
export GNU_TIMEOUT_BIN

if ! command -v pgrep; then
    echo "ERROR: pgrep is required to supervise the complete Unity process tree." >&2
    exit 2
fi

# Ensure cache directories exist and are writable inside container
mkdir -p /root/.local/share/unity3d /root/.config/unity3d 2>/dev/null || true

check_license_artifact() {
    local candidate
    for candidate in \
        "/root/.local/share/unity3d/Unity/Unity_lic.ulf" \
        "/root/.config/unity3d/Unity/Unity_lic.ulf" \
        "/root/.local/share/unity3d/Unity/UnityEntitlementLicense.xml" \
        "/root/.config/unity3d/Unity/UnityEntitlementLicense.xml"
    do
        if [[ -s "${candidate}" ]]; then
            echo "==> Using cached license artifact: ${candidate} (cache hit - skipping re-authentication)"
            return 0
        fi
    done
    return 1
}

require_license_artifact() {
    if ! check_license_artifact; then
        echo "ERROR: Unity license activation did not produce a usable local license artifact."
        echo "ERROR: Possible causes:"
        echo "  1. Incorrect email/password credentials"
        echo "  2. License file bound to a different machine (ULF files are machine-specific)"
        echo "  3. Unity licensing service rejected this activation for the current account/machine"
        echo "ERROR: See Tests/InternalDocs/unity-devcontainer-licensing.md"
        exit 1
    fi
}

redact_unity_license_output() {
    sed -E \
        -e '"'"'s/((successfully[ \t]+updated[ \t]+the[ \t]+access[ \t]+token[ \t]+|access[ \t]+token[ \t]*[:=][ \t]*)["\x27]?)[A-Za-z0-9._~+\/=-]+/\1<redacted:unity-access-token>/gI'"'"' \
        -e '"'"'s/[A-Z]{2}-[A-Z0-9X]{4}(-[A-Z0-9X]{4}){4}/[REDACTED-UNITY-SERIAL]/g'"'"' \
        -e '"'"'s/[[:alnum:]_.%+-]+@[[:alnum:].-]+\.[[:alpha:]]{2,}/[REDACTED-UNITY-EMAIL]/g'"'"'
}

run_with_watchdog() {
    local label="$1"
    local timeout_seconds="$2"
    shift 2

    local command_exit=0
    "${GNU_TIMEOUT_BIN}" \
        --signal=TERM \
        --kill-after="${UNITY_TERMINATION_GRACE_SECONDS}" \
        "${timeout_seconds}" \
        "$@" || command_exit=$?
    if [[ "${command_exit}" -eq 124 ]]; then
        echo "ERROR: ${label} exceeded ${timeout_seconds}s under the TERM-to-KILL watchdog." >&2
    elif [[ "${command_exit}" -eq 137 ]]; then
        echo "ERROR: ${label} exited 137 under the TERM-to-KILL watchdog; this status can also originate in the command itself." >&2
    fi
    return "${command_exit}"
}

MAIN_PROCESS_GROUP_PID=""
WATCHDOG_CAPTURE_FILE=""
PENDING_CONTAINER_SIGNAL_EXIT=0
CONTAINER_SIGNAL_HANDLING_DISABLED=0
defer_container_signal() {
    PENDING_CONTAINER_SIGNAL_EXIT="$1"
}

start_supervised_process() {
    local defer_signals=1
    if [[ "${CONTAINER_SIGNAL_HANDLING_DISABLED}" -eq 1 ]]; then
        defer_signals=0
    else
        PENDING_CONTAINER_SIGNAL_EXIT=0
        trap "defer_container_signal 130" INT
        trap "defer_container_signal 143" TERM
    fi

    set -m
    "$@" &
    MAIN_PROCESS_GROUP_PID=$!
    set +m
    if [[ "${defer_signals}" -eq 1 ]]; then
        trap "handle_container_signal 130" INT
        trap "handle_container_signal 143" TERM
        if [[ "${PENDING_CONTAINER_SIGNAL_EXIT}" -ne 0 ]]; then
            handle_container_signal "${PENDING_CONTAINER_SIGNAL_EXIT}"
        fi
    fi
}

terminate_main_process_group() {
    if [[ -z "${MAIN_PROCESS_GROUP_PID}" ]] || ! kill -0 -- "-${MAIN_PROCESS_GROUP_PID}" 2>/dev/null; then
        return 0
    fi

    echo "==> Stopping supervised Unity process group ${MAIN_PROCESS_GROUP_PID}..."
    local -a supervised_pids=("${MAIN_PROCESS_GROUP_PID}")
    local process_index=0
    local child_pid=""
    while [[ "${process_index}" -lt "${#supervised_pids[@]}" ]]; do
        while IFS= read -r child_pid; do
            [[ -n "${child_pid}" ]] && supervised_pids+=("${child_pid}")
        done < <(pgrep -P "${supervised_pids[process_index]}" 2>/dev/null || true)
        process_index=$((process_index + 1))
    done
    for child_pid in "${supervised_pids[@]}"; do
        kill -TERM "${child_pid}" 2>/dev/null || true
    done
    kill -TERM -- "-${MAIN_PROCESS_GROUP_PID}" 2>/dev/null || true
    local deadline=$((SECONDS + UNITY_TERMINATION_GRACE_SECONDS))
    local process_alive=1
    while [[ "${process_alive}" -eq 1 && "${SECONDS}" -lt "${deadline}" ]]; do
        process_alive=0
        for child_pid in "${supervised_pids[@]}"; do
            if kill -0 "${child_pid}" 2>/dev/null; then
                process_alive=1
                break
            fi
        done
        if [[ "${process_alive}" -eq 0 ]] && kill -0 -- "-${MAIN_PROCESS_GROUP_PID}" 2>/dev/null; then
            process_alive=1
        fi
        [[ "${process_alive}" -eq 1 ]] && sleep 1
    done
    local needs_kill=0
    for child_pid in "${supervised_pids[@]}"; do
        if kill -0 "${child_pid}" 2>/dev/null; then
            needs_kill=1
            break
        fi
    done
    if kill -0 -- "-${MAIN_PROCESS_GROUP_PID}" 2>/dev/null; then
        needs_kill=1
    fi
    if [[ "${needs_kill}" -eq 1 ]]; then
        echo "==> Unity process group ignored TERM; sending KILL."
        for child_pid in "${supervised_pids[@]}"; do
            kill -KILL "${child_pid}" 2>/dev/null || true
        done
        kill -KILL -- "-${MAIN_PROCESS_GROUP_PID}" 2>/dev/null || true
    fi
    wait "${MAIN_PROCESS_GROUP_PID}" 2>/dev/null || true
    MAIN_PROCESS_GROUP_PID=""
}

run_with_watchdog_capture() {
    local output_variable="$1"
    local label="$2"
    local timeout_seconds="$3"
    shift 3

    local command_exit=0
    WATCHDOG_CAPTURE_FILE="$(mktemp /tmp/unity-watchdog.XXXXXX)"
    start_supervised_process "${GNU_TIMEOUT_BIN}" \
        --signal=TERM \
        --kill-after="${UNITY_TERMINATION_GRACE_SECONDS}" \
        "${timeout_seconds}" \
        "$@" > "${WATCHDOG_CAPTURE_FILE}" 2>&1
    wait "${MAIN_PROCESS_GROUP_PID}" || command_exit=$?
    MAIN_PROCESS_GROUP_PID=""
    printf -v "${output_variable}" "%s" "$(cat "${WATCHDOG_CAPTURE_FILE}")"
    rm -f "${WATCHDOG_CAPTURE_FILE}"
    WATCHDOG_CAPTURE_FILE=""
    if [[ "${command_exit}" -eq 124 ]]; then
        echo "ERROR: ${label} exceeded ${timeout_seconds}s under the TERM-to-KILL watchdog." >&2
    elif [[ "${command_exit}" -eq 137 ]]; then
        echo "ERROR: ${label} exited 137 under the TERM-to-KILL watchdog; this status can also originate in the command itself." >&2
    fi
    return "${command_exit}"
}

SERIAL_ACTIVATION_ATTEMPTED=0
SERIAL_RETURN_ATTEMPTED=0
RETURN_EXIT_CODE=0
return_serial_license() {
    if [[ -z "${UNITY_SERIAL:-}" ]] || [[ "${SERIAL_RETURN_ATTEMPTED}" -eq 1 ]]; then
        return "${RETURN_EXIT_CODE}"
    fi
    echo "==> Returning Pro serial license..."
    RETURN_OUTPUT=""
    run_with_watchdog_capture RETURN_OUTPUT "Unity serial license return" "${UNITY_LICENSE_RETURN_TIMEOUT}" unity-editor -batchmode -nographics -quit \
        -returnlicense \
        -username "${UNITY_EMAIL}" \
        -password "${UNITY_PASSWORD}" \
        -logFile /dev/stdout || RETURN_EXIT_CODE=$?
    # A signal received while the supervised return is still running kills that
    # process group and re-enters this function from handle_container_signal.
    # Publish completion only after the command settles so that path retries the
    # interrupted return instead of mistaking a started attempt for a finished one.
    SERIAL_RETURN_ATTEMPTED=1
    printf "%s\n" "${RETURN_OUTPUT}" | redact_unity_license_output
    if grep -Eq \
        "^[[:space:]]*(Serial number unavailable for ULF return|\[Licensing::Module\] Error: Serial number unavailable for ULF return; skipping operation)[[:space:]]*$" \
        <<<"${RETURN_OUTPUT}"; then
        echo "ERROR: Unity skipped ULF return; exact cleanup evidence was not confirmed (exit code ${RETURN_EXIT_CODE})." >&2
        if [[ "${RETURN_EXIT_CODE}" -eq 0 ]]; then
            RETURN_EXIT_CODE=1
        fi
    elif [[ "${RETURN_EXIT_CODE}" -ne 0 ]]; then
        echo "ERROR: Unity license return failed with exit code ${RETURN_EXIT_CODE}." >&2
    else
        echo "==> License returned."
    fi
    echo "exit_return_rc=${RETURN_EXIT_CODE}"
    return "${RETURN_EXIT_CODE}"
}

handle_container_exit() {
    local command_exit="$1"
    trap - EXIT
    if [[ "${SERIAL_ACTIVATION_ATTEMPTED}" -eq 1 ]]; then
        return_serial_license || true
        if [[ "${command_exit}" -eq 0 && "${RETURN_EXIT_CODE}" -ne 0 ]]; then
            command_exit="${RETURN_EXIT_CODE}"
        fi
    fi
    exit "${command_exit}"
}

handle_container_signal() {
    local signal_exit="$1"
    trap - INT TERM
    CONTAINER_SIGNAL_HANDLING_DISABLED=1
    terminate_main_process_group
    rm -f "${WATCHDOG_CAPTURE_FILE}"
    WATCHDOG_CAPTURE_FILE=""
    return_serial_license || true
    exit "${signal_exit}"
}
trap '"'"'handle_container_signal 130'"'"' INT
trap '"'"'handle_container_signal 143'"'"' TERM
trap '"'"'handle_container_exit $?'"'"' EXIT

# ── xvfb setup (if requested) ───────────────────────────────────────────────
'

if [[ "${UNITY_USE_XVFB}" == "1" ]]; then
    echo "==> [run-unity-docker] xvfb mode enabled"
    INNER_SCRIPT+='
echo "==> Installing xvfb..."
apt-get update -qq && apt-get install -y -qq xvfb > /dev/null 2>&1
echo "==> xvfb installed."
USE_XVFB=1
'
else
    INNER_SCRIPT+='
USE_XVFB=0
'
fi

# ── License activation ──────────────────────────────────────────────────────
if [[ -n "${UNITY_EMAIL:-}" && -n "${UNITY_PASSWORD:-}" && -z "${UNITY_SERIAL:-}" ]]; then
    echo "==> [run-unity-docker] Using Personal license (online activation with email+password)"
    # Unity Personal must activate online. Unity no longer supports manual
    # activation for Personal, so .alf upload is not a valid fallback path.
    INNER_SCRIPT+='
echo "==> Attempting online activation with email+password..."
ONLINE_CONFIRMED=0
HARD_FAILURE=0
SOFT_FAILURE=0
MACHINE_NOT_REGISTERED=0
ONLINE_LOG_FILE="/root/.config/unity3d/.activation-$(date +%s%N).log"
ONLINE_OUTPUT=""
run_with_watchdog_capture ONLINE_OUTPUT "Unity license activation" "${UNITY_LICENSE_ACTIVATION_TIMEOUT}" unity-editor -batchmode -nographics -quit \
    -username "${UNITY_EMAIL}" \
    -password "${UNITY_PASSWORD}" \
    -logFile /dev/stdout || true
printf "%s\n" "${ONLINE_OUTPUT}" > "${ONLINE_LOG_FILE}"
printf "%s\n" "${ONLINE_OUTPUT}" | redact_unity_license_output
echo "==> Activation log saved: ${ONLINE_LOG_FILE}"

if grep -Eqi "No license activation found for this computer|No ULF license found" <<<"${ONLINE_OUTPUT}"; then
    MACHINE_NOT_REGISTERED=1
elif grep -Eqi "Found 0 entitlement groups|com\.unity\.editor\.headless was not found|No valid Unity Editor license found|Token not found in cache|No (valid )?(Unity Editor )?license (found|available)" <<<"${ONLINE_OUTPUT}"; then
    HARD_FAILURE=1
elif grep -Eqi "invalid (user )?credentials|invalid username|bad credentials|authentication failed" <<<"${ONLINE_OUTPUT}"; then
    HARD_FAILURE=1
elif grep -Eqi "timeout|network|connection|temporar|DNS|refused|unreachable" <<<"${ONLINE_OUTPUT}"; then
    SOFT_FAILURE=1
elif grep -qiE "license activated|License updated successfully|Entitlement-based licensing initiated" <<<"${ONLINE_OUTPUT}"; then
    ONLINE_CONFIRMED=1
fi

if [[ "${ONLINE_CONFIRMED}" -ne 1 ]]; then
    ACTIVATION_DONE=0

    if [[ "${MACHINE_NOT_REGISTERED}" -eq 1 ]]; then
        echo "==> Online activation failed: this machine has no Unity license registration."
        ULF_SUCCEEDED=0
        if [[ -n "${UNITY_LICENSE:-}" ]]; then
            echo "==> Trying .ulf file (in case it was generated for this machine)..."
            printf "%s\n" "${UNITY_LICENSE}" > /tmp/unity.ulf
            ULF_OUTPUT=""
            run_with_watchdog_capture ULF_OUTPUT "Unity license file activation" "${UNITY_LICENSE_ACTIVATION_TIMEOUT}" unity-editor -batchmode -nographics -quit -manualLicenseFile /tmp/unity.ulf -logFile /dev/stdout || true
            printf "%s\n" "${ULF_OUTPUT}" | redact_unity_license_output
            rm -f /tmp/unity.ulf
            if check_license_artifact; then
                echo "==> .ulf activation succeeded."
                ULF_SUCCEEDED=1
            fi
        fi
        if [[ "${ULF_SUCCEEDED}" -eq 1 ]]; then
            ACTIVATION_DONE=1
        else
            echo ""
            echo "ERROR: Unity reported that this machine is not registered for the current account."
            echo "ERROR: Unity Personal does not support manual activation via .alf/.ulf upload."
            echo "ERROR: Use Unity Hub on a supported interactive machine to activate Personal,"
            echo "ERROR: or use a serial-based paid license if you need manual activation."
            echo "ERROR: If you already have a machine-matched .ulf file, place it at"
            echo "ERROR: .unity-secrets/license.ulf and rerun the command."
            echo "ERROR: See Tests/InternalDocs/unity-devcontainer-licensing.md for supported paths."
            exit 1
        fi
    fi

    if [[ "${ACTIVATION_DONE}" -eq 0 ]]; then
        if [[ "${HARD_FAILURE}" -eq 1 ]]; then
            echo "ERROR: Online activation failed with a hard licensing rejection."
            echo "ERROR: Skipping .ulf fallback because this failure is not recoverable via local file activation."
            echo "ERROR: If logs contain Found 0 entitlement groups or com.unity.editor.headless was not found,"
            echo "ERROR: open a Unity support ticket and attach the activation log path shown above."
            echo "ERROR: See Tests/InternalDocs/unity-devcontainer-licensing.md for troubleshooting steps."
            exit 1
        fi

        if [[ "${SOFT_FAILURE}" -eq 1 && -n "${UNITY_LICENSE:-}" ]]; then
            echo "==> Online activation had a transient failure. Falling back to .ulf file..."
            printf "%s\n" "${UNITY_LICENSE}" > /tmp/unity.ulf
            ULF_OUTPUT=""
            run_with_watchdog_capture ULF_OUTPUT "Unity license file activation" "${UNITY_LICENSE_ACTIVATION_TIMEOUT}" unity-editor -batchmode -nographics -quit -manualLicenseFile /tmp/unity.ulf -logFile /dev/stdout || true
            printf "%s\n" "${ULF_OUTPUT}" | redact_unity_license_output
            rm -f /tmp/unity.ulf
            require_license_artifact
        elif [[ -n "${UNITY_LICENSE:-}" ]]; then
            echo "==> Online activation was not confirmed. Falling back to .ulf file..."
            printf "%s\n" "${UNITY_LICENSE}" > /tmp/unity.ulf
            ULF_OUTPUT=""
            run_with_watchdog_capture ULF_OUTPUT "Unity license file activation" "${UNITY_LICENSE_ACTIVATION_TIMEOUT}" unity-editor -batchmode -nographics -quit -manualLicenseFile /tmp/unity.ulf -logFile /dev/stdout || true
            printf "%s\n" "${ULF_OUTPUT}" | redact_unity_license_output
            rm -f /tmp/unity.ulf
            require_license_artifact
        else
            echo "ERROR: Online activation failed and no .ulf fallback available."
            echo "ERROR: Common reasons for activation failure:"
            echo "  - Invalid email/password credentials"
            echo "  - Network connectivity issues"
            echo "  - Unity returned no valid license for this machine/account"
            echo "ERROR: See Tests/InternalDocs/unity-devcontainer-licensing.md for troubleshooting steps."
            exit 1
        fi
    fi
else
    require_license_artifact
fi
echo "==> License activation complete."
'
elif [[ -n "${UNITY_LICENSE:-}" ]]; then
    echo "==> [run-unity-docker] Using manual .ulf license file"
    # Manual .ulf path for machine-matched licenses. This is not a supported
    # Unity Personal activation flow, but remains valid for serial/manual licenses.
    INNER_SCRIPT+='
echo "==> Activating Unity with manual .ulf license..."
printf "%s\n" "${UNITY_LICENSE}" > /tmp/unity.ulf
ULF_OUTPUT=""
run_with_watchdog_capture ULF_OUTPUT "Unity license file activation" "${UNITY_LICENSE_ACTIVATION_TIMEOUT}" unity-editor -batchmode -nographics -quit -manualLicenseFile /tmp/unity.ulf -logFile /dev/stdout || true
printf "%s\n" "${ULF_OUTPUT}" | redact_unity_license_output
rm -f /tmp/unity.ulf
require_license_artifact
echo "==> License activation complete."
'
elif [[ -n "${UNITY_SERIAL:-}" ]]; then
    if [[ -z "${UNITY_EMAIL:-}" || -z "${UNITY_PASSWORD:-}" ]]; then
        echo "ERROR: UNITY_SERIAL requires UNITY_EMAIL and UNITY_PASSWORD to be set."
        exit 1
    fi
    echo "==> [run-unity-docker] Using Pro license (serial)"
    # Serial, email, and password are available inside the container via Docker -e flags.
    INNER_SCRIPT+='
echo "==> Activating Unity with Pro serial license..."
SERIAL_OUTPUT=""
SERIAL_ACTIVATION_ATTEMPTED=1
run_with_watchdog_capture SERIAL_OUTPUT "Unity serial license activation" "${UNITY_LICENSE_ACTIVATION_TIMEOUT}" unity-editor -batchmode -nographics -quit \
    -serial "${UNITY_SERIAL}" \
    -username "${UNITY_EMAIL}" \
    -password "${UNITY_PASSWORD}" \
    -logFile /dev/stdout || true
printf "%s\n" "${SERIAL_OUTPUT}" | redact_unity_license_output
require_license_artifact
echo "==> License activation complete."
'
else
    echo "==> No activation credentials provided. Checking for cached Unity license artifacts..."
    INNER_SCRIPT+=$'\nrequire_license_artifact\n'
fi

# ── Supervised main Unity process group ─────────────────────────────────────
INNER_SCRIPT+='
export -f run_with_watchdog redact_unity_license_output
'

# The escaped arguments are safe to interpolate because printf %q preserved
# their boundaries. Monitor mode gives the asynchronous child its own process
# group so PID 1 can terminate every descendant before returning the serial seat.
INNER_SCRIPT+="
echo '==> Running Unity command...'
MAIN_COMMAND_SCRIPT=\$(cat <<'UNITY_MAIN_EOF'
set +e
if [[ \"\${USE_XVFB:-0}\" == \"1\" ]]; then
    run_with_watchdog 'Unity command' \"\${UNITY_TIMEOUT}\" \\
        xvfb-run --auto-servernum --server-args='-screen 0 640x480x24' \\
        unity-editor ${ESCAPED_ARGS} 2>&1 | redact_unity_license_output
else
    run_with_watchdog 'Unity command' \"\${UNITY_TIMEOUT}\" \\
        unity-editor ${ESCAPED_ARGS} 2>&1 | redact_unity_license_output
fi
UNITY_COMMAND_PIPE_STATUS=(\"\${PIPESTATUS[@]}\")
exit \"\${UNITY_COMMAND_PIPE_STATUS[0]}\"
UNITY_MAIN_EOF
)
start_supervised_process bash -c \"\${MAIN_COMMAND_SCRIPT}\"
EXIT_CODE=0
wait \"\${MAIN_PROCESS_GROUP_PID}\" || EXIT_CODE=\$?
MAIN_PROCESS_GROUP_PID=''
"

# ── Normal completion: return once, then preserve the main result ───────────
INNER_SCRIPT+='
echo "==> Unity command finished with exit code: ${EXIT_CODE}"
return_serial_license || true
if [[ "${EXIT_CODE}" -eq 0 && "${RETURN_EXIT_CODE}" -ne 0 ]]; then
    exit "${RETURN_EXIT_CODE}"
fi
exit "${EXIT_CODE}"
'

INNER_SCRIPT="$(declare -f select_gnu_timeout)"$'\n'"${INNER_SCRIPT}"

# Ensure test project directory exists
mkdir -p "${UNITY_TEST_PROJECT_DIR}"
mkdir -p "${UNITY_LICENSE_CACHE_LOCAL_DIR}" "${UNITY_LICENSE_CACHE_CONFIG_DIR}"
rm -f "${UNITY_LICENSE_CACHE_CONFIG_DIR}/.alf-generated-this-run"

echo "==> [run-unity-docker] Starting Docker container..."

# Name the container so interruption can always kill and remove it even if the
# Docker client itself ignores TERM. Normal completion uses the same cleanup.
UNITY_CONTAINER_NAME="unity-helpers-$$-$(date +%s%N)"
run_docker_client_with_watchdog() {
    local label="$1"
    local timeout_seconds="$2"
    shift 2

    local client_exit=0
    "${GNU_TIMEOUT_BIN}" \
        --signal=TERM \
        --kill-after="${UNITY_DOCKER_CLIENT_KILL_GRACE}" \
        "${timeout_seconds}" \
        "$@" || client_exit=$?
    if [[ "${client_exit}" -eq 124 ]]; then
        echo "ERROR: ${label} exceeded ${timeout_seconds}s." >&2
    elif [[ "${client_exit}" -eq 137 ]]; then
        echo "ERROR: ${label} exited 137 under its TERM-to-KILL watchdog; this status can also originate in the client." >&2
    fi
    return "${client_exit}"
}
cleanup_unity_container() {
    # Settle the initiating client before querying the daemon. A canceled
    # docker run may register its name while the client is handling TERM; an
    # inspect performed first could miss that late registration permanently.
    local client_was_in_flight=0
    if [[ -n "${DOCKER_RUN_PID}" ]]; then
        client_was_in_flight=1
    fi
    terminate_docker_run_client
    local inspect_output=""
    local inspect_exit=0
    local inspect_timeout="${UNITY_DOCKER_CLIENT_TIMEOUT}"
    local registration_deadline=$((SECONDS + UNITY_DOCKER_CLIENT_TIMEOUT))
    while true; do
        if [[ "${client_was_in_flight}" -eq 1 ]]; then
            local registration_remaining=$((registration_deadline - SECONDS))
            if [[ "${registration_remaining}" -le 0 ]]; then
                break
            fi
            inspect_timeout="${UNITY_DOCKER_CLIENT_TIMEOUT}"
            if [[ "${registration_remaining}" -lt "${inspect_timeout}" ]]; then
                inspect_timeout="${registration_remaining}"
            fi
        fi

        inspect_exit=0
        inspect_output="$(run_docker_client_with_watchdog \
            'docker inspect' \
            "${inspect_timeout}" \
            docker inspect --format '{{.State.Running}}' "${UNITY_CONTAINER_NAME}" 2>&1)" || inspect_exit=$?
        if [[ "${inspect_exit}" -eq 0 ]] || [[ "${client_was_in_flight}" -eq 0 ]]; then
            break
        fi
        sleep 1
    done
    if [[ "${inspect_exit}" -ne 0 ]]; then
        echo "==> [run-unity-docker] Container state remained unknown after bounded registration settlement; attempting graceful stop before forced removal. ${inspect_output}" >&2
    fi
    if [[ "${client_was_in_flight}" -eq 1 ]] || [[ "${inspect_output}" != "false" ]]; then
        echo "==> [run-unity-docker] Gracefully stopping container ${UNITY_CONTAINER_NAME} for in-container license return..."
        run_docker_client_with_watchdog \
            'docker stop' \
            "$((UNITY_CONTAINER_STOP_SECONDS + UNITY_DOCKER_CLIENT_TIMEOUT))" \
            docker stop --timeout "${UNITY_CONTAINER_STOP_SECONDS}" "${UNITY_CONTAINER_NAME}" || true
    fi
    run_docker_client_with_watchdog \
        'docker rm -f' \
        "${UNITY_DOCKER_CLIENT_TIMEOUT}" \
        docker rm -f "${UNITY_CONTAINER_NAME}" >/dev/null || true
}
DOCKER_RUN_PID=""
terminate_docker_run_client() {
    if [[ -z "${DOCKER_RUN_PID}" ]]; then
        return 0
    fi
    if ! kill -0 "${DOCKER_RUN_PID}" 2>/dev/null; then
        wait "${DOCKER_RUN_PID}" 2>/dev/null || true
        DOCKER_RUN_PID=""
        return 0
    fi

    kill -TERM "${DOCKER_RUN_PID}" 2>/dev/null || true
    local deadline=$((SECONDS + UNITY_TERMINATION_GRACE_SECONDS))
    while kill -0 "${DOCKER_RUN_PID}" 2>/dev/null && [[ "${SECONDS}" -lt "${deadline}" ]]; do
        sleep 1
    done
    if kill -0 "${DOCKER_RUN_PID}" 2>/dev/null; then
        kill -KILL "${DOCKER_RUN_PID}" 2>/dev/null || true
    fi
    wait "${DOCKER_RUN_PID}" 2>/dev/null || true
    DOCKER_RUN_PID=""
}
handle_interrupt() {
    trap - INT TERM
    exit "$1"
}
PENDING_INTERRUPT_EXIT=0
defer_interrupt() {
    PENDING_INTERRUPT_EXIT="$1"
}
start_docker_run_client() {
    PENDING_INTERRUPT_EXIT=0
    trap "defer_interrupt 130" INT
    trap "defer_interrupt 143" TERM
    "$@" &
    DOCKER_RUN_PID=$!
    trap "handle_interrupt 130" INT
    trap "handle_interrupt 143" TERM
    if [[ "${PENDING_INTERRUPT_EXIT}" -ne 0 ]]; then
        handle_interrupt "${PENDING_INTERRUPT_EXIT}"
    fi
}
trap cleanup_unity_container EXIT
trap 'handle_interrupt 130' INT
trap 'handle_interrupt 143' TERM

# The workspace is mounted read-only (/workspace:ro) for safety.
# The test project directory is mounted read-write (/project) for compilation artifacts.
DOCKER_EXIT=0
start_docker_run_client "${GNU_TIMEOUT_BIN}" \
    --signal=TERM \
    --kill-after="${UNITY_TERMINATION_GRACE_SECONDS}" \
    "${UNITY_CONTAINER_TIMEOUT}" \
    docker run \
    --name "${UNITY_CONTAINER_NAME}" \
    --stop-timeout "${UNITY_CONTAINER_STOP_SECONDS}" \
    -v "${WORKSPACE_DIR}:/workspace:ro" \
    -v "${UNITY_TEST_PROJECT_DIR}:/project" \
    -v "${UNITY_LICENSE_CACHE_LOCAL_DIR}:/root/.local/share/unity3d" \
    -v "${UNITY_LICENSE_CACHE_CONFIG_DIR}:/root/.config/unity3d" \
    -e UNITY_LICENSE \
    -e UNITY_SERIAL \
    -e UNITY_EMAIL \
    -e UNITY_PASSWORD \
    -e "UNITY_TIMEOUT=${UNITY_TIMEOUT}" \
    -e "UNITY_LICENSE_ACTIVATION_TIMEOUT=${UNITY_LICENSE_ACTIVATION_TIMEOUT}" \
    -e "UNITY_LICENSE_RETURN_TIMEOUT=${UNITY_LICENSE_RETURN_TIMEOUT}" \
    -e "UNITY_TERMINATION_GRACE_SECONDS=${UNITY_TERMINATION_GRACE_SECONDS}" \
    -w /project \
    "${UNITY_IMAGE}" \
    bash -c "${INNER_SCRIPT}"
wait "${DOCKER_RUN_PID}" || DOCKER_EXIT=$?
DOCKER_RUN_PID=""

# ── Post-run: copy .alf to .unity-secrets/ if machine registration needed ──
if [[ -f "${UNITY_LICENSE_CACHE_CONFIG_DIR}/manual-activation.alf" && -f "${UNITY_LICENSE_CACHE_CONFIG_DIR}/.alf-generated-this-run" ]]; then
    mkdir -p "${SECRETS_DIR}"
    cp "${UNITY_LICENSE_CACHE_CONFIG_DIR}/manual-activation.alf" "${SECRETS_DIR}/manual-activation.alf"
    echo ""
    echo "==> [run-unity-docker] Manual activation file copied to .unity-secrets/manual-activation.alf"
    echo "==> [run-unity-docker] To activate this machine, follow these steps:"
    echo "==>   1. The activation file is at: .unity-secrets/manual-activation.alf"
    echo "==>   2. Upload it at https://license.unity3d.com/manual"
    echo "==>   3. Download the .ulf file and save it as: .unity-secrets/license.ulf"
    echo "==>   4. Run: npm run unity:retry-license"
fi

rm -f "${UNITY_LICENSE_CACHE_CONFIG_DIR}/.alf-generated-this-run"

exit "${DOCKER_EXIT}"
