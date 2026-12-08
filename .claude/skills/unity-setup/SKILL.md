---
name: unity-setup
description: Create or change the Unity side of Lorekeeper (project, packages, scene, NPC components, plugin DLLs) through the Unity MCP server. Use for any task that touches the unity/ folder or the game client.
---

# Unity side, through Unity MCP only

The Unity client is thin: `Lorekeeper.Core` and `Lorekeeper.Wire` run in the game as DLLs, and MonoBehaviours only
adapt them (HTTP transport, input, UI, world events). The game holds no API keys and no vendor SDKs; it talks to
the gateway.

## Hard rules

- Every Unity-serialized change goes through the `unityMCP` server: creating objects and components, setting
  serialized fields, packages, scenes, prefabs. Never edit `.unity`, `.prefab`, `.asset`, `.meta` or
  `ProjectSettings/*` as text. A hook blocks it.
- **If `unityMCP` is not connected, stop.** Tell the user that Unity is not running and list what is blocked.
  Do not prepare files to apply later and do not look for another way in.
- Check compilation through the editor (console and compile state from MCP), not against old DLLs.

## Steps, once Unity is open with MCP connected

1. **Plugins.** Build with `dotnet build Lorekeeper.sln -p:SyncUnityPlugins=true`. This copies `Lorekeeper.Core.dll`
   and `Lorekeeper.Wire.dll` into `unity/Assets/Plugins/Lorekeeper/`. Let Unity import them, then check the console.
2. **Newtonsoft.** Add the `com.unity.nuget.newtonsoft-json` package through MCP package management. Wire needs it,
   and Unity's own build is IL2CPP-safe.
3. **Scripts** (C#, in `unity/Assets/Lorekeeper/Runtime/` with an asmdef created through MCP):
   - an `IHttpTransport` over `UnityWebRequest` (main thread, honours `Retry-After`);
   - one composition root MonoBehaviour that builds the `GatewayLlmClient`, the lore retriever (`LoreIndex.Build`
     over lore shipped as TextAssets) and one `NpcAgent` per NPC;
   - an NPC dialogue component that calls `RespondAsync`, shows `NpcText`, and disables input while a turn runs;
   - a relay from game events to `IGameWorld` so tool calls change the real game state.
4. **Scene.** Create the NPC objects and wire references with MCP. Read the hierarchy back to confirm.
5. **Verify** in Play mode with the gateway running locally (`dotnet run --project src/Lorekeeper.Gateway`).
