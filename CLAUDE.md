@AGENTS.md

## Claude Code in this repo

- **MCP servers** (`.mcp.json`): `lorekeeper` provides `search_lore`, `get_world`, `estimate_cost` and
  `estimate_tokens` over the same content and retriever the game uses. `unityMCP` is the Unity editor, and it
  is only available while Unity is open.
- **Skills** (`.claude/skills/`): `run-evals`, `add-npc-tool`, `update-pricing`, `unity-setup`.
- **Subagents** (`.claude/agents/`): `code-reviewer` checks a diff against the rules above, `eval-analyst`
  explains an eval report and checks the decision against the rule, and `lore-keeper` checks new lore and eval
  cases for contradictions.
- **Hook**: `.claude/hooks/guard-unity-yaml.mjs` blocks Edit and Write on Unity-serialized files.
- Before you quote a model's price or behaviour, check `config/pricing.json` and the vendor docs, not memory.
