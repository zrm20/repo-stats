# Working in repo-stats

Read the [development workflow](docs/development/workflow.md) before starting work.
[GitHub Issues](https://github.com/zrm20/repo-stats/issues) is the shared record across sessions.
**Keep it current as you work without waiting for reminders.** Use the GitHub connector
or GitHub CLI with `--repo zrm20/repo-stats`. Respect the user's limits on remote writes.

## Start a session

1. Read the requested issue, comments, parent, dependencies and linked PRs. Search for
   existing work before filing anything. For an untracked task, open the appropriate
   issue when authorized. Never create duplicates just to record a new session.
2. When asked to pick work, filter by requested component and task type. For example,
   `is:open is:issue label:spec label:"status: ready" label:"mod: bellablaster" no:assignee`.
   Check priority, then oldest first. Verify dependencies, approval and recent claims
   in the thread even if the labels look correct.
3. Match the requested phase. Diagnosis or scoping alone does not authorize coding.
   Record evidence and uncertainties. Stop for maintainer approval of the technical
   plan before creating implementation specs. Never self-approve. Implement only
   ready specs, triaged ready bugs or ready maintenance tasks.
4. Recheck ownership immediately before claiming. Assign the working account when
   appropriate and leave a short claim with scope and branch or session identifier.
   Check for competing claims before editing. Use `status: scoping` for investigation
   of ideas and `status: in-progress` for active diagnosis or implementation.

## Update GitHub during the session

- At each meaningful change, update the issue immediately. Record a verified root
  cause, feasibility finding, decision, completed milestone or changed dependency.
  Include evidence and the next step. Edit your own progress comment for small
  updates. Avoid a running transcript of commands.
- On a blocker, state what was tried, what is missing, who can unblock it and how
  to resume. Set the appropriate waiting status. Record scope changes on the
  parent and return material changes to the maintainer for approval.
- When opening a PR, link it to the implementation issue, update status and report
  acceptance criteria, tests run, results and remaining gameplay checks. Update the
  parent checklist and dependent issues as work is verified.
- Before ending or handing off, reread the issue. Ensure its status, owner, links,
  completed work, remaining work and next action are accurate. Release your claim
  if handing off. Verify writes and include the issue link in your final response.
  Never merge your own PR or close work that still needs verification.

Use one status at a time. Preserve unrelated labels, assignments and contributor
text. If labels are missing, record the phase in a comment and search by issue
text too. If GitHub writes are unavailable or unauthorized, provide the exact
pending update and issue link if known in the handoff. Never imply it was posted.
Avoid unclaimed implementation when ownership or approval cannot be verified.
Never publish raw logs, secrets, player identifiers or private session details.

## Repository boundaries

- Keep `mods/source/RepoStats.Tracer` passive. Check database and viewer compatibility when changing
  recorded events. Gameplay changes belong under `mods/source/<ModName>/`.
- Follow the [build instructions](README.md#rebuild-and-install-plugins). Build only
  affected plugins where practical. Installing into the game is a separate action.
- Distinguish source inspection, successful builds, automated checks and actual
  gameplay observations. Track host and guest verification separately.
