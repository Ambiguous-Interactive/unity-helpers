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

| File                     | Contents                                                                                                                                                                                                                                                                                  |
| ------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `progress/tasks.json`    | Ranked queue. Each task has an issue list, priority, track, acceptance check, status (`todo`; `red` when a failing witness exists; `green`; `local-ready` when committed, locally validated, and reviewed but not pushed; `pr`; `merged`; `blocked`), PR, worktree, evidence, and blocker |
| `progress/metrics.jsonl` | One line per session: start, end, PRs merged, issues closed and split, open-issue counts at start and end, median PR open-to-merge minutes, notes                                                                                                                                         |
| `progress/session-*.md`  | Start time, deadline, short narrative, and a three-to-five-line retrospective                                                                                                                                                                                                             |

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
- Read the previous session log and `progress/tasks.json`. In a fresh checkout, copy `progress/`
  from the previous checkout when it is reachable, restore every task branch with
  `git fetch <source> 'refs/heads/*:refs/heads/*'`, where the source is the previous checkout's
  repository when reachable (it holds every current branch) and otherwise
  `progress/handoff.bundle` if it exists, and create a new worktree for
  each task that names a branch, recording its path in place of the copied one. Otherwise create
  an empty queue and a new session log. Recheck the live state of every task with status `red`, `green`,
  `local-ready`, or `pr` and resume those first. Recheck each `blocked` task's blocker. When it has
  cleared, clear the task's `blocker` field and return the task to `todo`. A task is ready when its status is `todo` and it has no
  blocker.
- Reconcile the queue with the open issues. Add any open issue in the session scope (no
  cybersecurity work) that is missing from the queue, ranked by priority, so a new high-priority
  issue is selected before older lower-priority tasks.
- When fewer than five tasks are ready, triage the backlog: rank open issues by the work plan's
  priority order, group issues that share a failure class into one task, split umbrella issues into
  child issues with acceptance checks, and close issues that landed work fully proves, with an
  evidence comment.

## Serialize Remote PRs, Parallelize Local Work

- One PR closes a whole issue or failure class. Sweep every sibling type, serializer, platform,
  and entry point with the same defect in the same PR.
- CI runners are shared, and draft PRs run the full CI too. Keep only one PR on the remote at a
  time; a native GitHub stack of dependent PRs counts as one. Push nothing else while it is open.
- Work up to three tasks in parallel locally. Give each its own worktree and branch from updated
  canonical main. Take each through red, green, local checks, and adversarial review to
  `local-ready`, then hold it as a branch that is not yet pushed.
- Whenever no PR is on the remote, rebase the next `local-ready` branch onto canonical main, rerun
  its local checks, push it, and open its PR. Prefer the highest priority, then the smallest diff.
- Keep the changed files of parallel branches disjoint where possible. Before starting another
  task and before rebasing, compare each branch's committed changes
  (`git diff --name-only --no-renames origin/main...HEAD`) plus its uncommitted ones
  (`git status --porcelain --untracked-files=all`).
  Overlap in shared files such as the changelog is resolved at rebase.
- Every push runs full CI. Batch review fixes into one push per round, and finish local review
  before the first push.
- The session lead owns `progress/tasks.json` and hands each implementation subagent its task
  directly: its own worktree, a written spec, and the acceptance command.
- Read the canonical issue, comments, and retained evidence. Resume at the first unmet acceptance
  criterion. Record the expected failure and pass condition before editing. When a task needs a
  platform, fixture, or decision that is not available, mark it blocked, record the blocker on the
  issue, and take the next ready task.
- Reproduce the expected failure, pass the same check with the fix, and recheck after
  simplification. Exercise the real entry point and affected platforms. Keep performance
  comparisons matched and preserve failed or inconclusive evidence.

## Deliver and Close

- Never rerun a failed CI job, workflow or attempt to reach green, and never call a rerun an
  "extra sample". Root-cause every red job from its logs and artifacts, record the evidence on
  the canonical issue, and land a durable fix for the failure class. When the cause is not the
  pull request, mark the pull request blocked on that issue and take the fix as the next task, or
  ask the owner. A green result after an unexplained red is not evidence. A job that exits on its
  stale-head guard after a newer head was pushed is superseded, not a defect: the current head's
  own run gates the pull request.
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
- Stop taking new tasks when the time to deliver one no longer fits before the deadline. Count
  the queued `local-ready` branches ahead of it, since each needs its own CI run. Estimate
  it from this session's merges, from the median in `progress/metrics.jsonl` before the first, or
  as 60 minutes when neither exists.
  Use the remaining time to land in-flight PRs.
- Before the deadline, append the metrics line, finish the session log and retrospective, and
  record each unfinished task's branch, head, base, pending gates, live job or merge handles, and
  first resume action in `progress/tasks.json`. Commit unfinished edits to the task branch as a
  work-in-progress commit, keep the branch local, and record the branch head after that commit.
- Keep one self-contained bundle of every task branch, published or not, at
  `progress/handoff.bundle`: rewrite it with `git bundle create progress/handoff.bundle <branches>`
  whenever a task reaches `local-ready` and again at closeout, deleting a stale
  `progress/handoff.bundle.lock` first. Delete the bundle when no task has a branch.
- At the deadline, stop implementation, polling, pushes, and merges. Let running workflows finish
  their configured cleanup. Start a fresh clock only when the user authorizes another session.
