# Production Goal Session

Use this plan for the bare objective shown below and for continuations of that objective.
Follow the user's explicit scope and priorities. Honor any shorter time limit they set.

```text
/goal Achieve GOAL.md
```

Read the repository's [agent guidance](../context.md) and [Maintain Plan skill](../skills/maintain-plan.md).
Read the root goal and work plan if they are present. In a fresh checkout, apply this objective
directly. Aim for zero open issues in priority order while protecting correctness, compatibility,
and reliability. Exclude cybersecurity work. Close as many issues as the session can fully verify
and deliver.

## Session Files

The session queue and records are machine-local. They live under the ignored `progress/` folder
and are never committed.

| File                     | Contents                                                                                                                                                                                                    |
| ------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `progress/tasks.json`    | Ranked queue. Each task has an issue list, priority, track, acceptance check, status (`todo`; `red` when a failing witness exists; `green`; `pr`; `merged`; `blocked`), PR, worktree, evidence, and blocker |
| `progress/metrics.jsonl` | One line per session: start, end, PRs merged, issues closed and split, open-issue counts at start and end, median PR open-to-merge minutes, notes                                                           |
| `progress/session-*.md`  | Start time, deadline, short narrative, and a three-to-five-line retrospective                                                                                                                               |

Change a task's status, PR, worktree, evidence, and blocker as work moves. Add, split, or reorder
tasks only during triage, and record why in the session log.

## Open the Session (ten minutes or less)

- Record the start in UTC and a deadline three hours later in the session log, or the user's
  shorter limit. CI, review, and closeout count against the clock. Carry the deadline through
  turns, interruptions, and context compaction.
- Inspect the working tree, branches, worktrees, and remotes. Identify the canonical repository
  and base branch from live evidence. Preserve existing changes, worktrees, and Unity MCP state.
- Check canonical main's CI. A red main is the first task. Record the canonical main SHA and the
  open-issue and draft-inclusive open-PR counts for the metrics line.
- Read the previous session log and `progress/tasks.json`. In a fresh checkout, create an empty
  queue and a new session log. Recheck the live state of every task with status `red`, `green`, or
  `pr` and resume those first. A task is ready when its status is `todo` and it has no blocker.
- Reconcile the queue with the open issues. Add any open issue missing from the queue, ranked by
  priority, so a new high-priority issue is selected before older lower-priority tasks.
- When fewer than five tasks are ready, triage the backlog: rank open issues by the work plan's
  priority order, group issues that share a failure class into one task, split umbrella issues into
  child issues with acceptance checks, and close issues that landed work fully proves, with an
  evidence comment.

## Run Deliveries in Parallel

- One PR closes a whole issue or failure class. Sweep every sibling type, serializer, platform,
  and entry point with the same defect in the same PR.
- Keep at most three PRs in flight. Give each its own worktree and branch from updated canonical
  main. Keep their changed files disjoint. Before starting another task and before each push,
  compare each branch's committed changes (`git diff --name-only origin/main...HEAD`) plus its
  uncommitted ones (`git status --porcelain`). On overlap, stack the PRs or hold the later one. Use a native GitHub stack for dependent PRs; it counts as one delivery.
- Start the next ready task while CI or review runs on another. The session lead owns
  `progress/tasks.json` and hands each implementation subagent its task directly: its own
  worktree, a written spec, and the acceptance command.
- Read the canonical issue, comments, and retained evidence. Resume at the first unmet acceptance
  criterion. Record the expected failure and pass condition before editing. When a task needs a
  platform, fixture, or decision that is not available, mark it blocked, record the blocker on the
  issue, and take the next ready task.
- Reproduce the expected failure, pass the same check with the fix, and recheck after
  simplification. Exercise the real entry point and affected platforms. Keep performance
  comparisons matched and preserve failed or inconclusive evidence.

## Deliver and Close

- Run the applicable local checks before publishing. Run the repository feedback backstop after
  every push and before merge. Read inline threads, conversation, review summaries, and check
  annotations. Reproduce findings before changing code. Require applicable CI and required reviews on the current head.
- For licensed Unity work, verify the actual test and package evidence, plus license return and
  lock release. Check cancellation behavior before replacing a live run. Preserve original
  failures and artifacts. Leave billing and branch protections intact.
- Follow the [GitHub operations skill](../skills/github-operations.md). Qualify the integration
  tree as the [Maintain Plan skill](../skills/maintain-plan.md#work-selection-and-delivery) describes.
  Use protected asynchronous merge with the expected head and bypass disabled. Confirm the merge
  through GitHub readback, fetch canonical main, and compare the landed tree with the qualified
  tree. Respect advertised retry times.
- Close an issue only when landed work proves its full acceptance. Record partial work and the
  precise remaining criteria on the canonical issue.
- Stop taking new tasks when the time to deliver one no longer fits before the deadline. Estimate
  it from this session's merges, from the median in `progress/metrics.jsonl` before the first, or
  as 60 minutes when neither exists.
  Use the remaining time to land in-flight PRs.
- Before the deadline, append the metrics line, finish the session log and retrospective, and
  record each unfinished task's branch, head, base, pending gates, live job or merge handles, and
  first resume action in `progress/tasks.json`. Push unpublished work to its branch.
- At the deadline, stop implementation, polling, pushes, and merges. Let running workflows finish
  their configured cleanup. Start a fresh clock only when the user authorizes another session.
