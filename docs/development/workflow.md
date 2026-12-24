# Development workflow

Use one GitHub issue per unit of work, including documentation and tooling.
Keep decisions and progress on the issue so a new contributor can resume from
GitHub alone. Keep lasting architecture and build guidance in the repository.
Any project board should reflect the issues. A board is optional.

## Triage and labels

Maintainers check for duplicates, identify the affected components, set priority
and choose the next action. Link duplicates to the original before closing.
Document why declined requests were closed. Until a label exists, write its
intended value in the issue or a comment. Label changes alone never grant approval.

| Group | Convention |
| --- | --- |
| One type | `bug`, `idea`, `spec`, `maintenance` |
| One or more components | `mod: tracer`, `mod: bellablaster`, `area: new-mod`, `area: viewer`, `area: database`, `area: infrastructure`, `area: documentation` |
| One priority after triage | `priority: critical` for crashes or data loss, `priority: high` for major impact, `priority: normal` for routine work, `priority: low` for minor improvements |
| Optional flags | `needs: gameplay-test`, `needs: multiplayer-test`, `breaking-change`, `good first issue`, `help wanted`, `duplicate`, `wontfix` |

Give each approved new mod its own lowercase `mod: <name>` label. Use one status
per open issue. Replace the previous status when moving between phases.

| Status | Next action |
| --- | --- |
| `status: triage` | Classify the report or proposal and decide what needs investigation. |
| `status: scoping` | Investigate feasibility and discuss the plan. |
| `status: needs-info` | Ask a specific question and identify who can answer. |
| `status: needs-approval` | Request an explicit maintainer decision on the linked plan. |
| `status: ready` | Claim approved work with clear acceptance criteria and satisfied dependencies. |
| `status: in-progress` | Diagnose, implement or coordinate approved child specs. |
| `status: blocked` | Link the dependency and state the condition for resuming. |
| `status: review` | Review the linked PR against the issue. |
| `status: testing` | Perform outstanding verification and record results. |

When a wait ends, return to the applicable phase. Remove the active status on
closure. Reopen failed work with evidence and a next action.

## Bugs and maintenance

For a bug, record reproduction conditions, expected and observed behavior,
evidence, likely cause and confidence. Ask for missing information when needed.
For a confirmed, bounded fix, add regression criteria and a test plan to the
same issue. A maintainer can mark it ready. Route architectural or uncertain
fixes through scoping and linked specs with the bug as parent.

Routine maintenance can go straight from triage to ready with a bounded outcome
and verification steps. Treat new player-facing behavior as an idea.

## Ideas and technical approval

Keep the idea open as the parent through delivery. Post a report using these
headings, discuss it with the maintainer and link the agreed revision.

### Scoping report

- **Player outcome** — describe observable behavior and exclusions.
- **Feasibility** — feasible, limited, uncertain or infeasible. Explain why.
- **Evidence** — identify inspected versions, classes, method signatures,
  Harmony patch points, relevant code and experiments. Separate assumptions.
- **Multiplayer** — explain authority, synchronization, host and guest behavior
  and installation requirements.
- **Design** — describe components, dependencies, data compatibility,
  alternatives, tradeoffs and risks.
- **Verification** — list automated checks, gameplay scenarios and unknowns.
- **Decision requested** — recommend a plan, proposed work breakdown and open questions.

For unresolved feasibility, track a bounded research task with a question and
success condition. Record experimental results before recommending implementation.
For infeasible ideas, preserve evidence and ask the maintainer for disposition.

Move a proposed plan to `status: needs-approval`. Record explicit maintainer
approval on the parent with a link to the approved plan. Silence is insufficient.
Only then create implementation specs and move the parent to `status: in-progress`.

## Implementation specs

Use GitHub sub-issues or a linked checklist on the parent. Each spec should fit
one focused session. Copy this outline into each issue.

```markdown
## Objective and parent
Link the parent, approved plan and relevant findings. State the observable outcome.

## Scope and exclusions
Identify affected components, likely files and behavior that must stay unchanged.

## Dependencies
List blocking and downstream issue numbers, interfaces and required versions.

## Implementation requirements
Include verified references, constraints, failure cases and compatibility needs.

## Acceptance criteria
- [ ] Describe an observable result for a specific starting condition and action.

## Verification
Give commands, setup, expected results and separate solo, host and guest checks as applicable.

## Completion
List documentation, migration, packaging and review requirements.
```

Mark a spec ready only when a fresh contributor can execute it without private
chat context, the plan covers its scope and its dependencies are satisfied.
Otherwise record the blocker. Independent specs may proceed concurrently.
For example, detection and UI can proceed together once their shared interface
is defined. Integration waits for both.

## Review and completion

Prefer one PR per implementation issue. Use `Refs #123` while checks will remain
after merge. Use `Closes #123` only when merge should complete that issue.
Link the parent without closing it. Require maintainer review before merge.

Record each check as passed, failed or untested with the environment and evidence.
For pending game tests, name the tester if known and provide reproducible steps
and expected results. A successful build alone cannot verify gameplay.

After merge and verification, close the child, update the parent's checklist
and reassess blocked dependents. Close the parent only after its approved scope
and integration checks are complete or a maintainer records a change of scope.
