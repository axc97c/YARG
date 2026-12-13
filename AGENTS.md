# Agent Instructions (YARG fork)

## Git Worktrees

Do not use Git worktrees in this repository. This overrides the global worktree default.
Unity keeps a large per-checkout `Library/` import cache, so every worktree would force a full
re-import and Unity Hub only has `D:\Projects\YARG` registered. Work on a task branch
(`codex/<task>`) in this checkout instead, then merge into `master` and push as usual.
