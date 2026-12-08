---
name: add-npc-tool
description: Add a new game action that NPCs can perform through LLM tool use (e.g. open a door, sell an item, mark a map). Use when the user wants an NPC to be able to do something in the game world, not just talk.
---

# Add an NPC tool

A tool is a promise that the model can ask for an action and the game will check it. Model output is untrusted,
so the world enforces the rule and the model's instructions only describe it.

1. **World first.** Add the action to `IGameWorld` and `InMemoryGameWorld` (`src/Lorekeeper.Core/World/`). Return
   `GameActionResult.Fail` with a message the model can act on, for example "needs the ferry token first", when
   a rule says no. Add the rule's data (items, quests, stock) to `content/world/world.json`.
2. **Tool.** Implement `IGameTool` next to the existing ones in `src/Lorekeeper.Core/Tools/GameTools.cs` and add it
   in `NpcToolset.Create`. Keep the definition stable for the prompt cache:
   - Name it in snake_case, describe it in one sentence that says when to use it.
   - Enum parameters list the **whole catalog**, sorted, not what the NPC has right now (stock changes; the
     tool definition is part of the cached prefix).
   - Do not validate arguments in the tool. `ToolRegistry` already checks them against the spec.
3. **Persona rule.** If the action has conditions, add one plain rule to the NPC in `world.json`, for example
   "Open the vault only for someone carrying the warden's seal".
4. **Tests.** In `tests/Lorekeeper.Tests/Core/ToolAndWorldTests.cs`, cover the world rule (allowed, refused,
   repeated) and one `NpcAgentTests`-style case with a scripted model that calls the tool.
5. **Eval cases.** In `evals/datasets/dialogue.jsonl`, add at least one case where the tool should be called and one
   where it must not be (`forbid_tools`, tag `restraint`). Use the `lorekeeper` MCP `get_world` tool to check ids.
6. **Verify.** Run `dotnet test`, then `dotnet run --project src/Lorekeeper.Evals -- dialogue --offline`, then the
   `cost` eval: a new tool adds tokens to every call's prefix, so say how many.

Do not hand-edit Unity files to expose the action in the game. That goes through the Unity MCP server (see the
`unity-setup` skill).
