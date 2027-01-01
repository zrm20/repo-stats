# Contributing to repo-stats

Start in [GitHub Issues](https://github.com/zrm20/repo-stats/issues). Search open
and closed issues first. Add evidence to an existing report when possible.
Anyone can report a bug or suggest an idea. If you cannot apply labels, use a
title such as `[Bug] Tracer records a death twice`. A maintainer can label it.

## Report a bug

Include the affected mod or component, mod and game versions, reproduction steps,
expected and actual results, and how often it happens. Mention solo, host or guest
play and other installed mods. Attach relevant excerpts from
`BepInEx/LogOutput.log` or screenshots if helpful. Remove names, Steam IDs,
personal paths and secrets before posting.

## Suggest a feature or new mod

Describe the problem and what a player should experience. Say whether it belongs
to an existing mod or a new one. Examples are welcome. No technical plan is required.
The Tracer records gameplay events to SQLite. Independent gameplay mods live in
`mods/source/`, starting with [BellaBlaster](mods/source/BellaBlaster).

## Work on an issue

1. Look for [ready work](https://github.com/zrm20/repo-stats/issues?q=is%3Aissue+is%3Aopen+label%3A%22status%3A+ready%22).
   Check the latest comments for approval, blockers and claims. While labels are
   being introduced, check the full issue list for written readiness decisions.
2. Claim one issue in a comment before coding. Share your intended scope. Update
   the thread when you discover something important, need help or stop working.
3. Use a focused branch such as `bug/42-duplicate-deaths`. Follow the
   [build instructions](README.md#rebuild-and-install-plugins) and test the
   acceptance criteria. Report any checks you couldn't perform.
4. Open a focused PR linking the issue. Include what changed, evidence, remaining
   risks and steps for any manual tests. Request maintainer review.

See the [development workflow](docs/development/workflow.md) for approval, scoping,
specs and completion rules. Agents also follow [AGENTS.md](AGENTS.md).
