# Agent Instructions (YARG fork)

## Folders

The main checkout is `D:\Projects\RockHero\Game`. Next to it are `Server` (website, installer and publish tool) and `Content`
(exported venues, characters and instruments, about 56 GB). Never put exports in a checkout of the game.

## Git Worktrees

Make worktrees with `Tools\new-worktree.ps1 <task>`, not with `git worktree add` alone. It puts them in `.worktrees\<task>` on branch
`codex/<task>`, and copies Unity's import cache (`Library/`, about 6 GB) and other files that Git doesn't track. Without those, Unity
imports everything again. Close Unity in this checkout first, and remove the worktree when the task is merged.

`.worktrees\content` stays. Use it for converting venues and characters: it is the only place for the Festival assets they need.
