# Skill: Unity MCP Configuration

<!-- trigger: mcp, unity mcp, mcp.json, bridge, endpoint, agent tools, wrong project | Configure/verify the per-developer Unity MCP client config; configs are gitignored and validated | Feature -->

**Trigger**: When configuring the Unity MCP server for an agent (Claude Code, Cursor, Codex, VS Code/Copilot), when the `Unity_*` tools are missing from an agent, or when editing anything under `scripts/mcp/` or the MCP client config files.

---

## What this is

Unity runs on a Windows host; agents run in a Linux devcontainer. The Windows
relay speaks stdio, which cannot cross into the container, so `scripts/mcp/unity-mcp.mjs`
bridges it to authenticated streamable HTTP and the container's agents point at that
endpoint. Full setup: [MCP local setup guide](../../Tests/InternalDocs/mcp-local-setup.md);
script details: [MCP helper README](../../scripts/mcp/README.md).

```text
Unity (Windows, stdio) → unity-mcp bridge → http://<host>:9007/mcp → agent clients (Linux container)
```

Three npm commands, no PowerShell: `unity:mcp:bridge` on the host,
`unity:mcp:configure` and `unity:mcp:probe` in the container.

## The config files are machine-local (never commit)

The bridge `host:port` is per-developer, so all five generated client configs are
**gitignored** and regenerated locally:

| Client            | File                 | Ignored by     |
| ----------------- | -------------------- | -------------- |
| Claude Code       | `.mcp.json`          | explicit entry |
| Cursor            | `.cursor/mcp.json`   | explicit entry |
| VS Code / Copilot | `.vscode/mcp.json`   | `.vscode/**`   |
| Codex             | `.codex/config.toml` | `.codex/*`     |
| OpenCode          | `opencode.json`      | explicit entry |

`.env.local` holds the values they are generated from and is ignored too.

Generate/refresh them all:

```bash
npm run unity:mcp:configure
```

`.devcontainer/sync-mcp.sh` runs on create, start, and attach, then mirrors the generated files into
persistent git worktrees and merges the OpenCode server map into `~/.config/opencode`. Run
Restart the OpenCode CLI after a refresh (or run `opencode reload` on versions that expose it)
to bind the running agent.

## Sync copies without weakening another checkout

When generated client configs are copied into worktrees or a user-global config:

- Merge `.env.local` **by key**. Replace only keys the source defines and keep unrelated
  destination keys; never replace the whole file just because one credential changed.
- Merge the global MCP server map (`{ ...existing.mcp, ...source.mcp }`) so a repository entry
  replaces a same-named server without deleting unrelated personal servers.
- Write complete contents to a private temporary file in the destination directory, then rename.
  A reader must never observe a truncated credential or JSON file.
- Parse JSONC comments and trailing commas outside strings only. A regex over the whole document
  corrupts values such as `"Keep ,] unchanged"`.
- Keep every written file mode `0600`; print counts or server names, never values. After a
  refresh, restart the client (or use `opencode reload` on versions that expose it).

## ALWAYS confirm which project answered

An endpoint is a host and port; a bridge is bound to one editor. A successful
connection proves nothing about which project is open, and checking that
`Packages/com.wallstop-studios.unity-helpers` exists proves nothing either — a
consumer project has it too. That is issue #333, and it cost a full session of
compile-gating the wrong project.

```bash
npm run unity:mcp:probe   # prints "Unity project: <root>"
```

`configure` pins that root into `.env.local` as `UNITY_MCP_PROJECT_ROOT` on first
success and every later run verifies against it, failing loudly on a mismatch.
When calling the MCP tools directly, `Unity_ManageEditor GetProjectRoot` is the
same one-request check — make it the first call of any session that is about to
trust the editor.

## The editor compiles your working tree

The container workspace and the host project's embedded package are the same filesystem, so the
editor on the other end of this bridge builds the code you are editing. That makes the bridge a real
test runner when no Unity license is available -- see
[unity-mcp-fixture-runner](./unity-mcp-fixture-runner.md)
for the reflection loop and its three constraints.

## "My agent has no `Unity_*` tools"

Most often the server is reachable but the agent session is stale. Order of checks:

1. **Reachability and identity** — `npm run unity:mcp:probe`. A healthy bridge
   completes an MCP `initialize` and names the project it serves.
2. **Config present + valid** — `npm run validate:mcp-config`.
3. **Bind to the agent** — generating the config does NOT attach the server to an
   already-running agent. Reload it: restart the editor/CLI, or in Claude Code
   re-approve the project MCP server. Only then do the `Unity_*` tools appear.

## Enforced forever

`npm run validate:mcp-config` runs the locked Python validator in Repo Lint and
fails the build on:

- `UNH-MCP-TRACKED` — a machine-local config path is not gitignored.
- `UNH-MCP-INVALID` — a present config is malformed or its `unity-mcp-remote` URL
  does not end with `/mcp`.
- `UNH-MCP-MISSINGREF` — an MCP doc references a `scripts/mcp/*.sh|*.ps1` that does
  not exist (the dangling-helper-script class of bug).

- `UNH-MCP-PORT` — the bridge's default port drifted off this repository's own
  (9007) or adopted a sibling project's, which is how a config lands on another
  project's editor.

When you add a new MCP client config path, update `clientConfigPaths` in
`scripts/mcp/unity-mcp.mjs`, `.gitignore`, and the `LOCAL_CONFIGS` tuple in
`scripts/validate_mcp_config.py` together.

## Related Skills

- [Unity devcontainer testing](./unity-devcontainer-testing.md) — running Unity from the devcontainer.
- [Unity MCP fixture runner](./unity-mcp-fixture-runner.md) — running the real fixtures through the bridge.
- [Unity MCP measurement](./unity-mcp-measurement.md) — timing and allocation probes that cannot fabricate a result.
