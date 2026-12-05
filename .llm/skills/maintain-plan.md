# Skill: Maintain Plan

<!-- trigger: plan, roadmap, backlog, PLAN.md, GOAL.md, plan-hygiene | Keeping goals and plans general and ordered by priority | Core -->

**Trigger**: When creating, reviewing, or updating the root goal, the root plan, or repository planning guidance.

---

## Purpose

The root planning files are local scaffolding:

```text
GOAL.md: general objective and broad completion criteria
PLAN.md: general strategy and priority order
```

The issue tracker owns the current backlog and each issue's scope and acceptance criteria.

## Goal and Plan Boundaries

- Keep the root goal limited to the general objective and broad completion criteria.
- Keep the root plan limited to priority ordering, work selection, validation, and delivery rules.
- Never put specific issue or PR numbers, selected-issue lists, fixed issue quotas, delivery-round
  inventories, or task-specific implementation and acceptance details in either file. Keep those
  details with the canonical issue or PR; use ignored local notes for temporary selection details.
- Never store session logs, progress tracking, status updates, completed-work summaries,
  measurements, validation results, CI handles, blockers, or retrospectives in either file.
- Update these files only when the user changes the objective, strategy, or broad completion criteria.
  Starting or completing an issue or session does not require a goal or plan update.

## Session Limit

Keep the **hard three-hour wall-clock limit** in the goal and plan. Follow the
[production session plan](../PLAN.d/production-session.md) for the session queue, parallel
deliveries, and closeout. Use the earlier deadline when the user sets a shorter limit. Count CI,
review, and closeout against the same clock across turns. Stop taking new tasks when one no
longer fits before the deadline. Stop work at the deadline. Resume unfinished acceptance only in
a newly authorized session.

## Priority Order

1. Gameplay correctness and retained player data.
2. Runtime safety, lifecycle reliability, and compatibility.
3. Measured performance and resource use.
4. Editor workflows, build reliability, and developer iteration.
5. Documentation, consistency, and style.

Respect explicit user priorities and scope. Resolve dependencies that prevent higher-priority work.

## Work Selection and Delivery

At session start, check canonical main's CI and inventory open PRs (including drafts),
unfinished local work, and the ignored session queue in `progress/tasks.json`. Resume tasks that
already have a PR or a failing witness. Keep one PR on the remote at a time, because draft PRs also run the
shared CI. While its CI or review is pending, prepare up to three other tasks as reviewed `local-ready`
branches in separate worktrees, not yet pushed. Push the next one only when no PR is open on the remote.
Make each PR close a whole issue or failure class.

Resolve actionable feedback and verify required reviews on the current head before requesting
merge. For a direct merge, record the PR test merge commit's tree and verify all applicable
required checks passed on it. If CI tests only the head, integrate the current canonical base
into the branch and qualify the updated head. Repeat qualification when the integration tree changes.
Immediately before a direct merge, confirm canonical main still matches the base of the qualified
test merge. If it moved, integrate the new base and qualify again.

For a queued merge, let the queue enforce required checks on its merge group. Read the tested
group's tree and check results when available, including after an automatic merge. For either
path, confirm GitHub reports the PR merged and compare the landed integration tree with the
tested tree.

A native stack of dependent PRs counts as one delivery. Prepare its branches and PRs together
under the [native stack procedure](../references/github-stacked-pull-requests.md).
Verify its atomic merge and landed tree.

1. Triage the complete issue backlog with terminal pagination when the session queue runs low.
2. Select the highest-priority ready task, accounting for dependencies and user direction. Group
   issues that share a failure class into one task. Split an umbrella issue into child issues with
   acceptance checks before working it.
3. Read the canonical issue's full scope and acceptance criteria; reproduce the problem before fixing it.
4. Implement a complete fix and check for the same failure elsewhere.
5. Validate with appropriate tests and evidence; verify the current PR head and every feedback surface.
6. Close an issue only when its full acceptance criteria are proven. Retain partial work and remaining
   requirements in the canonical issue; an inventory or documentation cleanup does not prove closure.
7. Reassess the backlog and repeat within the session deadline while actionable issues remain.
   Report blocked or unauthorized issues accurately and preserve unfinished acceptance.

## Route Work Records

| Information                                     | Destination                           |
| ----------------------------------------------- | ------------------------------------- |
| Session queue, next actions, raw output         | Ignored local `progress/` files       |
| Session throughput                              | Ignored `progress/metrics.jsonl`      |
| Issue scope, dependencies, remaining acceptance | Canonical issue or design             |
| Durable evidence, measurements, decisions       | Canonical issue or commit body        |
| PR state, checks, and reviewer discussion       | Canonical PR                          |
| Repository-wide invariant or convention         | [context](../context.md)              |
| Reusable procedure                              | `.llm/skills/`                        |
| Reusable technical facts                        | `.llm/references/`                    |
| Feature behavior and architecture               | `docs/` or the canonical issue/design |

Never stage or force-add `progress/` or `progress.meta`. These are disposable agent scratch files.

## Cleanup and Validation

1. Save the original goal or plan in an ignored local `progress/` file before removing work records.
2. Preserve any unique unfinished requirements in their canonical issues or local notes. Removing
   them from the goal or plan does not complete, cancel, reopen, or authorize the underlying work.
3. Rewrite the goal and plan around their general objective and strategy; remove issue-specific
   selections and all session or progress records without summarizing them in place.
4. Format and lint both files explicitly: they are gitignored, so normal changed-file checks may skip them.
5. Verify that neither file contains specific issue selections, PR state, progress records, or results.

Keep the root plan under 150 lines, targeting 100 or fewer. A passing line count alone does not prove
that the plan is general or free of tracking. Check the content as well as its size.

```bash
line_count=$(wc -l < PLAN.md)
test "$line_count" -le 150
! rg -n '#[0-9]+|^## (Session|Progress|Shipped|Done|Closed|Retired)' GOAL.md PLAN.md
```

## Related Skills

- [review-plan](./review-plan.md) - Review issue-specific designs before implementation.
- [run-retrospective](./run-retrospective.md) - Keep session evidence and learnings in their proper homes.
- [manage-skills](./manage-skills.md) - Maintain procedural agent knowledge.
