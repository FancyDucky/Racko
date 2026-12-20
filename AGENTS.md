# Working on Ten Up / Racko (notes for AI assistants)

Unity **6000.6.9f1**, built-in render pipeline, Mono, IMGUI menus. Input uses both systems: the mouse and keys go
through the legacy `Input` class, and controllers through the Input System package (`Pad`). The `AudioListener` is on
the table camera, because the scene's own camera is switched off. The scene is empty: `Runner`
builds everything at startup (`RuntimeInitializeOnLoadMethod`). The player-facing name is **Ten Up**
(`Runner.Title`). Files and the repo are called Racko. Keep the game original: don't use another game's name, art
or text.

## Rules for changes
1. `Assets/Racko/Core/` must be deterministic: no `UnityEngine`, floats, `System.Random`, clock or hash ordering.
   Online play depends on every PC getting the same result from the same seed and moves.
2. If you change the rules or the network messages, bump `Session.Version` and add a note to its comment.
3. Run the tests before saying something works:
   `"C:\Program Files\Unity\Hub\Editor\6000.6.9f1\Editor\Unity.exe" -batchmode -projectPath . -runTests -testPlatform EditMode -testResults <out.xml> -logFile <log>`
4. To check it builds: `-batchmode -quit -projectPath . -executeMethod Racko.Editor.BuildScript.BuildWindows` (also `BuildLinux`).
   Close the editor first.
5. To look at the game, use screenshot mode. It plays a quick game by itself, takes pictures and quits, with no sound:
   set `RACKO_SHOTS=<folder>` (optionally `RACKO_SHOTS_BOTS=1..3`) and `RACKO_NOSTEAM=1`, then run
   `Builds/Windows/Racko.exe -screen-width 1280 -screen-height 720 -screen-fullscreen 0 -logFile <elsewhere>`.
   Use 1280x800 to check the Steam Deck's screen. One turn is played with a pretend controller (`Pad.Fake`). To check that
   sound comes out without listening, set `RACKO_SHOTS_VOLUME=0.001`: each `Racko shot:` log line then gives the output level.
6. Don't commit, push or release unless asked. To release, run `Release.bat` (or `Tools/release.ps1 -Bump -Notes "..."`).

## Card feel (CardView)
The table only sets targets (`TPos`, `TRot`, `TScale`); `CardView.Step` springs towards them. On top of that, the
card leans into its motion, sways at rest and gets `Juice()` kicks. A card can't sink below where it lands on the
table, and it doesn't tip forwards or back near the table, so it never dips behind the cards under it on a pile
(their numbers would show through).
