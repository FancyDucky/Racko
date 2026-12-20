# Ten Up

A card game for 2–4 players, online over Steam or against bots. Get your ten cards in order, lowest on the left to
highest on the right, before anyone else. Made in Unity 6000.6.9f1. The cards bounce, lean and tilt like the
ones in Ultra Puck's card screen.

## How to play

- The deck has 40 cards for 2 players, 50 for 3 and 60 for 4, numbered from 1 up, each number once.
- Everyone is dealt ten cards into a rack, in the order they come. You can see only your own rack.
- On your turn, take the top card of the **deck** (face down) or the **pile** (face up). Put it into any slot of your rack.
  The card that was there goes on the pile. You can also throw a card from the deck straight back onto the pile.
  A card taken from the pile has to go into your rack.
- The first player with all ten cards in order wins the round. Scoring: 5 points for each card in order from the
  left slot, and the winner gets 75 (all ten cards plus a 25-point bonus). The first to 500 wins the game.

Mouse: click or drag from the deck or the pile, then drop the card on a slot (or on the pile to throw it away).
Keys: `D` deck, `P` pile, `1`–`9` and `0` pick a slot, `X` throws the card away, `Esc` opens the menu.

Controller (Steam Deck, Xbox, PlayStation...): on your turn, move left and right with the D-pad or left stick to choose
the deck or the pile, then press **A** to take the card. Then walk along your rack (the highlight starts where the number
roughly belongs) and press **A** to put the card there, or **B** to throw it away. Up moves to the pile. The right stick
tilts the highlighted card. In menus, the D-pad moves between buttons, **A** presses the button, **B** goes back, and
**Start** opens the menu. The arrow keys and Enter work the same way.

## Steam Deck

The game has a native Linux version, so you don't need Proton. Release.bat makes `Racko-Linux.tar.gz`. On the Deck, switch to
Desktop Mode, extract it to somewhere like `~/Games`, then in Steam add `Racko/Racko.x86_64` with **Add a Non-Steam
Game**. It plays in Game Mode with the built-in controls, and when you start it from Steam, the overlay and invites work.

## Online (Steam)

Steam must be running and logged in. Use **Host a game on Steam**, then invite friends from the list (or with the
Steam overlay). Friends can also use **Find games on Steam**, or **Join game** from your name in their Steam friends
list. Connections go through Valve's relay network, so nobody has to forward ports.

Until the game has its own Steam app id it uses Valve's test app 480 (`steam_appid.txt`), so Steam shows "Spacewar".
Each player needs their own Steam account. When you get an app id, put it in `steam_appid.txt`.

## Updates

Each copy of the game checks https://github.com/FancyDucky/Racko/releases when it starts. If there's a newer version
it downloads it, swaps the files and restarts. To publish a new version, double-click **Release.bat**. It bumps
`version.txt`, builds Windows and Linux, uploads a GitHub release with `Racko-Windows.zip`, `Racko-Linux.tar.gz` and
`version.txt`, then commits and pushes. It needs the `gh` command, logged in.

## Project layout

- `Assets/Racko/Core/`: the rules (`Match`), the bot (`Bot`) and online play (`Net/Session`, `Net/Transport`).
  This code doesn't use Unity, floats or the clock, so every PC computes exactly the same game.
- `Assets/Racko/Game/`: the Unity side. `Runner` handles the menus, lobby and bot turns. `Table` lays out the cards
  and handles the mouse. `CardView` is the card physics. `SteamNet` covers Steam lobbies and the transport.
  `Updater` is the self-updater, `Sound` the sound effects (made in code), and `Ui` the menu drawing.
- `Assets/Racko/Resources/Racko/`: shaders for the card, felt and text.
- `Assets/Racko/Tests/`: tests for the rules, the bots and online play.
- `Tools/`: the release script and the Linux packer.
