# Agent Instructions (YARG fork)

## Folders

The main checkout is `D:\Projects\RockHero\Game`. Next to it are `Server` (website, installer and publish tool) and `Content`
(exported venues, characters and instruments, about 56 GB). Never put exports in a checkout of the game.

## Git Worktrees

Make worktrees with `Tools\new-worktree.ps1 <task>`, not with `git worktree add` alone. It puts them in `.worktrees\<task>` on branch
`codex/<task>`, and copies Unity's import cache (`Library/`, about 6 GB) and other files that Git doesn't track. Without those, Unity
imports everything again. Close Unity in this checkout first, and remove the worktree when the task is merged.

No worktree is permanent, and nothing may exist only in one. Converting venues or characters again needs the Festival package: import
`Content\venues\AXL\Festival.unitypackage` in a new worktree, as `docs/converted-venues.md` describes, and remove that afterwards.
