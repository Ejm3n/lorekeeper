---
name: unity-setup
description: Create or change the Unity side of Lorekeeper (the com.lorekeeper.client package, its scripts, the demo scene, plugin DLLs) through the Unity MCP server. Use for any task that touches the unity/ folder or the game client.
---

# Unity side, through Unity MCP only

The Unity client is the UPM package `unity/com.lorekeeper.client`. It is thin: `Lorekeeper.Core` and
`Lorekeeper.Wire` run in the game as DLLs, and the package only adapts them (HTTP transport, composition root,
uGUI views). The game holds no API keys and no vendor SDKs; it talks to the gateway. The Unity 6000.3 project
`unity/LorekeeperDemo` adds the package by path and owns the demo scene and the project settings.

## Hard rules

- Every Unity-serialized change goes through the `unityMCP` server: objects, components, serialized fields,
  packages, scenes, prefabs, build settings. Never edit `.unity`, `.prefab`, `.asset`, `.meta` or
  `ProjectSettings/*` as text. A hook blocks it.
- **If `unityMCP` is not connected, stop.** Tell the user that Unity is not running and list what is blocked.
  Do not prepare files to apply later and do not look for another way in. The server is registered per Unity
  project folder, so a session outside that folder has no Unity tools even when the editor is open.
- Check compilation through the editor (console and compile state from MCP), not against old DLLs.

## Layout

Paths are under `unity/`.

| path | what | in git |
|---|---|---|
| `com.lorekeeper.client/package.json` | name, Unity version, dependencies (Newtonsoft 3.2.2, uGUI) | yes |
| `com.lorekeeper.client/Runtime/*.cs`, `Runtime/Lorekeeper.Client.asmdef` | adapters | yes, with the `.meta` files Unity generates |
| `com.lorekeeper.client/Plugins/` | `Lorekeeper.Core.dll`, `Lorekeeper.Wire.dll` | no, synced by the build |
| `com.lorekeeper.client/Runtime/Resources/Lorekeeper/` | `content/lore/*.md`, `content/world/world.json` | no, synced by the build |
| `LorekeeperDemo/Assets/`, `Packages/`, `ProjectSettings/` | demo scene `Assets/Scenes/Lorekeeper.unity`, the manifest (`file:../../com.lorekeeper.client`), settings | yes |
| `LorekeeperDemo/Directory.Build.props`, `.targets` | keep the IDE projects Unity generates off the repo's net9.0 build settings | yes |
| `LorekeeperDemo/Library/`, `Temp/`, `Logs/`, `UserSettings/`, IDE files | editor caches | no, `LorekeeperDemo/.gitignore` |

## Steps

1. **Sync.** `dotnet build Lorekeeper.sln -c Release -p:SyncUnityPlugins=true` copies the DLLs and the content
   into the package. Rerun it after any change to Core, Wire or `content/`. Run it before the first open of
   `unity/LorekeeperDemo`: without the DLLs the package does not compile.
2. **Package reference.** The demo project already has it. Another project adds it with MCP
   `manage_packages add_package`, as `file:` plus the path relative to that project's `Packages/` folder. Unity
   resolves the dependencies in `package.json`.
3. **Scripts.** Edit the `.cs` files in `Runtime/`, then refresh through MCP and read the console. Unity creates
   the `.meta` for a new file; commit it with the file. Logic that is not about Unity belongs in Core or Wire.
4. **Scene.** Build objects through MCP. Use built-in uGUI controls (`DefaultControls`) and layout groups rather
   than code that positions widgets. Set serialized fields with `SerializedObject`, then read the hierarchy and
   every reference back.
5. **Verify** in Play mode:
   - An unfocused editor pauses Play. Set `Application.runInBackground = true` after entering Play mode, then
     set `PlayerSettings.runInBackground` back to `false` before leaving it, and check that `ProjectSettings` is
     unchanged.
   - Gateway down: the NPC must answer with its fallback line after the retries and unlock the input.
   - Happy path for free: run a local stub on the gateway port that answers `POST /v1/chat` in `ChatJsonCodec`'s
     format with one `tool_call` and then a text reply. The inventory must update from the world event.
   - The real gateway (`dotnet run --project src/Lorekeeper.Gateway`) needs API keys and spends money. Ask first.

## Known failure

`CS1705 ... uses 'System.Runtime, Version=9.0.0.0'` means Core or Wire were built for net9.0. They get
netstandard2.1 and C# 9 only from `build/UnityPlugin.props`, imported at the top of their `.csproj`.
