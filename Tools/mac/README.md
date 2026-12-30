# Testing on the Mac mini

The Mac mini (`adam@192.168.5.29`) has the game in `~/dev/RockHero`: `Game` (the app), `Save` (its own scores and settings), and a few test
`Songs`, `Content` and `Data`. The scripts of this folder are copied to `~/dev/RockHero/scripts`; change them here and copy them again:

```bash
scp Tools/mac/*.{sh,py,command} adam@192.168.5.29:dev/RockHero/scripts/
```

| Script | |
| --- | --- |
| `Play Rock Hero.command` | Starts the game with that `Save` folder. Can be double-clicked |
| `sign-test.sh` | Installs a test build. First build with `-buildTarget OSXUniversal -buildOSXUniversalPlayer <folder>/RockHero.app`, and upload the app as `~/dev/RockHero/app.tar` |
| `venuetest.sh <venue file or none> <song> <picture> <seconds>` | Restarts the game with a venue, lets a bot play the song, and takes a picture |
| `scoretest.py` | Plays a whole song on the virtual gamepad and shows the results and what was saved. Needs the game running from `venuetest.sh`, with its song in `Songs` |

- The tests use [remote control](../../docs/remote-control.md) on port 8765. Pictures end up in `Save/remote-control`.
- The game freezes while the display sleeps: run `caffeinate -u -d -t 1500` first.
- Other sessions use this Mac for iPad apps: don't close what you didn't start.
- To publish a Mac version, follow "Mac" in `docs/steam-deck.md` of the Server repo. The setup of the Mac itself is in `Mac/README.md` of the
  infrastructure repo (`D:\Projects\Server`).
