# MCP servers in the devcontainer

`configure-shared` writes the repository's shared servers to every supported agent client:
Claude Code, Cursor, VS Code and GitHub Copilot, Codex, OpenCode, nanocoder, and the Copilot CLI.
The devcontainer pre-installs the local npm and uv runtimes, warms the GitHub Docker image, runs
shared configuration after container creation, and repairs it on every start and attach through
`.devcontainer/sync-mcp.sh`. Shared launchers locate the workspace at startup instead of embedding
host-specific absolute paths. Launch clients from the repository or one of its subdirectories.
Unity discovery runs independently and prints connection failures; it never prevents shared
configuration repair. See [startup troubleshooting](../../Tests/InternalDocs/mcp-local-setup.md#startup-failures-despite-valid-credentials)
for host/container path and loopback failures.

```bash
npm run mcp:configure-shared
```

The generated catalog contains `github`, `zai-vision`, `zai-web-search`, `zai-web-reader`,
`zai-zread`, `context7`, `git`, and `fetch`. Z.AI documents its four as the Vision, Web Search, Web
Reader, and Zread MCP services. Vision runs locally through `@z_ai/mcp-server`; the three HTTP
services use `mcp-remote` so all seven frontends receive one consistent stdio configuration.
`context7` runs the official `@upstash/context7-mcp` stdio package, which serves version-specific
third-party library documentation without credentials. `git` and `fetch` are credential-free uv
tools (`mcp-server-git`, `mcp-server-fetch`) baked into the image.

`zai-mcp.mjs` resolves `Z_AI_API_KEY` from the process environment first and `.env.local` second.
Remote authorization is written to a private temporary header file and deleted at exit, keeping the
secret out of generated configs and process arguments. The launcher refuses to start without a key.

```bash
Z_AI_API_KEY=<Z.AI API key>
```

First-party references: [Z.AI Vision](https://docs.z.ai/devpack/mcp/vision-mcp-server),
[Web Search](https://docs.z.ai/devpack/mcp/search-mcp-server),
[Web Reader](https://docs.z.ai/devpack/mcp/reader-mcp-server), and
[Zread](https://docs.z.ai/devpack/mcp/zread-mcp-server).

## Unity MCP with a Windows host

Unity runs on Windows; agents run inside a Linux devcontainer. Unity's MCP server speaks stdio and
cannot run in the container, so `unity-mcp.mjs` bridges it to authenticated HTTP on the host and
writes the container's client configs to match.

```text
Unity (Windows) → unity mcp (stdio) → unity-mcp bridge (HTTP + bearer) → agent clients (container)
```

One script, four subcommands:

| Command                        | Runs on   | Does                                                           |
| ------------------------------ | --------- | -------------------------------------------------------------- |
| `npm run unity:mcp:bridge`     | host      | Serves Unity MCP over authenticated streamable HTTP            |
| `npm run unity:mcp:configure`  | container | Discovers the endpoint and writes every MCP client config      |
| `npm run unity:mcp:probe`      | container | Handshakes with the endpoint and reports which project answers |
| `npm run mcp:configure-shared` | container | Writes GitHub, Z.AI, git, and fetch entries without Unity      |

`node scripts/mcp/unity-mcp.mjs --help` lists every flag.

The bridge spawns one child MCP server per session. `UNITY_MCP_BACKEND=cli` (the default) spawns
`unity mcp --project-path <project>` — the Unity CLI plus the Pipeline package
(`com.unity.pipeline`), the supported tooling; `--project-path` selects which running editor
answers when several are open. `UNITY_MCP_BACKEND=relay` spawns the legacy AI Assistant relay
under `~/.unity/relay` instead. When the selected editor has not loaded the Pipeline package
(usually a compilation failure), the CLI still completes its handshake with zero tools; the bridge
rewrites that first empty tool listing into an error naming the fix instead of letting every
client render a connected-but-useless server.

## The GitHub MCP server

`github-mcp.sh` runs [the official GitHub MCP server](https://github.com/github/github-mcp-server)
in Docker for every client configured here, so an agent can read and write issues and pull requests
without a `gh` invocation.

```bash
bash scripts/mcp/github-mcp.sh    # what each client launches; speaks MCP on stdio
```

It is a launcher rather than a bare `docker run` line in five config files because an MCP client
config cannot run a shell substitution. The alternatives were a token literal duplicated across
five files, or an exported environment variable that every client's parent process happens to
carry -- and a missing variable starts an **unauthenticated** server, which reads as "GitHub is
down" rather than "you are not logged in". The launcher resolves `GITHUB_PERSONAL_ACCESS_TOKEN`
from the process environment, then `.env.local`, then the one mode-0600 credential cache through
`scripts/github-token.sh`. It exits **3** with the fix printed when all three are empty. The token
reaches Docker through the environment, never on the command line, because a command line is
visible in `ps`.

Set `GITHUB_MCP_IMAGE` to pin a tag other than `latest`. Its credential cache and the package retry
state live in a named devcontainer volume, so both survive a full container rebuild.

## Which Unity, not just which port

A bridge is bound to one editor; a client config names a host and port. Whichever editor claimed the
port answers, and a successful connection says nothing about which project is open on the other end.
That is [#333](https://github.com/Ambiguous-Interactive/unity-helpers/issues/333): agents
compile-gated a completely different project while every check reported success, and the obvious
sanity check did not help, because a consumer project contains
`Packages/com.wallstop-studios.unity-helpers` too.

Three layers keep it pinned, and none of them is sufficient alone:

1. **The child is told the project.** `bridge` passes `--project-path`, so `unity mcp` (or the
   legacy relay) opens a named project instead of whichever editor it discovers first.
   `--project` overrides deliberately.

   **This repository is a package, not a Unity project**, which is where the sibling studio repos
   differ: they _are_ projects, so they can pass their own repo root. Here the repo lives at
   `<project>/Packages/com.wallstop-studios.unity-helpers` and has no `Assets`/`ProjectSettings` of
   its own, so `bridge` walks **up** from the script's location to the first directory containing
   **both** markers. Both are required because the repo root carries a stray, untracked `Assets/`;
   matching on that alone would stop at the package and hand the child a non-project.

2. **Each project owns a port.** This repository uses **9007**; DxMessaging 9003, IshoBoy 9004,
   DoxReloaded 9010, qora-redux 9020. Discovery probes 9007 only — probing a neighbor's port is
   exactly how a config ends up aimed at another project's editor.
3. **The endpoint is asked who it is.** After the MCP handshake, `probe` and `configure` call
   `editor_status` first, then `Unity_ManageEditor GetProjectRoot` as a fallback. `probe` always prints the answer; `configure` records it in
   `.env.local` as `UNITY_MCP_PROJECT_ROOT` on first success, and every later run verifies against
   it. A mismatch is a hard failure that names both projects and writes nothing.

Comparison is normalized for separator direction, trailing separators, and case, because the
container sees `/workspaces/...` while the editor reports `D:\Code\...`.

Use `--any-project` to skip the pinned-project comparison when connecting to another project is the point.
The endpoint must still report a nonempty project identity, including during first setup.

## Failure statuses

`probe` classifies every attempt rather than reporting a single yes/no:

| Status             | Meaning                                                                                                                                              |
| ------------------ | ---------------------------------------------------------------------------------------------------------------------------------------------------- |
| `unreachable`      | No TCP listener, or a probe request failed in transport                                                                                              |
| `unauthorized`     | HTTP 401/403 rejected the client bearer token                                                                                                        |
| `http-error`       | An HTTP request failed with a status other than 401/403                                                                                              |
| `backend-error`    | A JSON-RPC or tool-result error rejected a backend request; includes bounded, credential-redacted context                                            |
| `malformed`        | Answered, but produced no valid JSON-RPC `initialize` result                                                                                         |
| `no-editor`        | Bridge is up and authenticating, but exposes no tools: no editor attached (relay), or the Pipeline package never loaded in the selected editor (cli) |
| `unidentified`     | Handshook, but did not provide a nonempty project root; first setup and `--any-project` also fail                                                    |
| `project-mismatch` | Healthy bridge, wrong editor — it names the project it actually serves                                                                               |

`configure` refuses to write or generate a token when a live bridge rejects authentication, exposes no tools,
fails initialization or a backend request, cannot identify its project, or names a mismatched project.
HTTP initialization errors, malformed replies, and unreadable response bodies also leave files unchanged.
Offline generation remains available when no server responds; it does not verify an editor. Probe sessions close
on success and failure. An unavailable tool-count method remains compatible when a valid project identity
answers; a known registry error cannot pass as an unknown count. A known Pipeline identity failure cannot
be hidden by a successful legacy identity fallback. Method-not-found and the SDK's exact missing-tool
response for the requested identity tool permit that fallback; invalid arguments and disabled tools do not.

`backend-error` is separate from HTTP bearer rejection. For an MCP error reporting backend authentication
failure, check the host Unity backend's authentication and connection. Replacing the client's bearer token
does not repair the backend, and the probe does not change credentials. `no-editor` preserves the backend's
safe error context: CLI users receive Pipeline install/compile/status/list guidance, while relay users
receive editor-connection guidance. These diagnostics identify the next check; they do not repair the host.

## Machine-local files

These carry machine-local absolute launcher paths, endpoints, and credentials and are all
gitignored:

- `.mcp.json` (Claude Code **and** nanocoder — see the note below)
- `.nanocoder/mcp.json` (nanocoder's dedicated config, via `NANOCODER_MCPSERVERS_FILE`)
- `.copilot/mcp-config.json` (Copilot CLI, via `COPILOT_HOME`)
- `.cursor/mcp.json`
- `.vscode/mcp.json`
- `.codex/config.toml`
- `opencode.json` (OpenCode)
- `.env.local` (the source of the values above)

Claude Code and nanocoder both load `.mcp.json` from the project root, but they select the HTTP
transport with different keys: Claude Code reads `type`, nanocoder reads `transport`. The generated
entry carries **both** keys, so one file configures both agents; each ignores the other's key.

`npm run validate:mcp-config` fails if any of them stops being ignored, if a present config is
malformed or does not target `/mcp`, or if these docs reference a script that does not exist.

`sync-client-configs.mjs` mirrors these generated files into every persistent git worktree under
the home directory or repository, and merges the OpenCode server map into the global OpenCode
config under `~/.config/opencode`. Every copy is mode `0600`; the script prints counts only.
Run it from `.devcontainer/sync-mcp.sh` or directly after refreshing the project config:

```bash
node scripts/mcp/sync-client-configs.mjs
# Restart OpenCode, or run `opencode reload` on versions that expose that command.
```

Writes are transactional: files are staged as `0600` temporaries and renamed, and a failure part-way
rolls every already-committed file back. Only the six repository-owned server entries are replaced,
so unrelated MCP servers in the same file survive. JSON configs are read as JSONC, since VS Code's
own "MCP: Add Server" scaffolding writes comments into `.vscode/mcp.json`; comments are not preserved
on rewrite.

## Setup

Full walkthrough: [MCP local setup guide](../../Tests/InternalDocs/mcp-local-setup.md). Install the Unity
CLI per the [Unity CLI guide](https://docs.unity.com/hub/unity-cli) and the Pipeline package with
`unity pipeline install --project-path <project>`; the default `cli` backend finds the CLI on PATH
and under the platform install locations (`--cli <path>` overrides). On Windows, select the native
`unity.exe`; command scripts such as `.cmd`, `.bat`, and `.ps1` are skipped on PATH and rejected as
explicit overrides. Hosts that still need the
legacy Assistant relay install it per the
[Unity MCP documentation](https://docs.unity3d.com/Packages/com.unity.ai.assistant@2.9/manual/integration/unity-mcp-get-started.html)
and set `UNITY_MCP_BACKEND=relay`; `bridge` looks for it under `~/.unity/relay` and `--relay <path>`
overrides. Windows relay overrides also require a native executable.

## "My agent has no Unity tools"

1. **Is a bridge there, and is the right one?** `npm run unity:mcp:probe`. It prints the project.
2. **Is a config present and valid?** `npm run validate:mcp-config`.
3. **Is the agent bound?** Generating a config does not attach the server to an already-running
   agent. Restart the editor/CLI, or in Claude Code re-approve the project MCP server. A reachable
   endpoint and a stale agent session look identical from the outside.
4. **Did the Pipeline package load?** A `cli`-backend bridge that handshakes but exposes no tools
   reports the fix through an error on the first tool listing: run `unity pipeline install
   --project-path <project>` on the host, confirm `unity status` and
   `unity list --project-path <project>` return a nonempty catalog, and check compilation.

`probe` diagnoses this directly: an endpoint that handshakes but exposes no `editor_status` tools
reports `no-editor` rather than "reachable". Pipeline registers those tools from inside the editor,
so an empty `tools/list` means the package never loaded — the editor is closed, still importing, or
compilation failed.
