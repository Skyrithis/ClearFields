# Clear Fields (Roots of Pacha)

A small BepInEx 5 plugin for Roots of Pacha. Press a key to clear rocks, twigs, weeds, tall grass and stumps
around your character - on the surface and in caves. Resources break the normal way and drop their items.

Nexus Mods page: https://www.nexusmods.com/rootsofpacha/mods/71

## Keys (changeable in the config)
- **Home** - clear everything allowed, in a radius around you
- **Insert** - open the in-game settings window (radius, what to clear, language EN/UK)
- **End** - write nearby resources to `BepInEx\LogOutput.log` (changes nothing in the game)

## Install
1. Install BepInEx 5 for Roots of Pacha and start the game once.
2. Put `ClearFields.dll` into `Roots of Pacha\BepInEx\plugins`.

## Build from source
1. Install the .NET SDK.
2. Open `ClearFields.csproj` and set `GameDir` to your game folder.
3. Run `dotnet build -c Release`. The result is `bin\Release\net472\ClearFields.dll`.

The plugin reaches the game's classes by name through reflection, so `Assembly-CSharp.dll`
is not needed for building. A game update that renames those classes can break the mod.

## Credits
Code written with Claude (Anthropic AI); tested and published by the author.

## License
MIT - see `LICENSE`.
