#!/usr/bin/env node
// PreToolUse hook: blocks Edit/Write on files Unity serializes. Those go through the Unity MCP server,
// which edits them the way the editor does (GUIDs, fileIDs, references). Exit 2 = block, stderr goes to Claude.
import { readFileSync } from "node:fs";

const UNITY_EXTENSIONS = new Set([
  ".unity", ".prefab", ".asset", ".meta", ".mat", ".anim", ".controller", ".overridecontroller",
  ".physicmaterial", ".physicsmaterial2d", ".lighting", ".playable", ".signal", ".mask", ".preset",
  ".spriteatlas", ".spriteatlasv2", ".terrainlayer", ".brush", ".flare", ".guiskin", ".fontsettings",
  ".rendertexture", ".cubemap", ".giparams", ".shadervariants", ".mixer", ".inputactions",
]);
const UNITY_FILES = [/(^|\/)ProjectSettings\//i, /(^|\/)Packages\/(manifest|packages-lock)\.json$/i];

const input = JSON.parse(readFileSync(0, "utf8"));
const path = String(input.tool_input?.file_path ?? input.tool_input?.notebook_path ?? "").replaceAll("\\", "/");
const dot = path.lastIndexOf(".");
const extension = dot >= 0 ? path.slice(dot).toLowerCase() : "";

if (UNITY_EXTENSIONS.has(extension) || UNITY_FILES.some((re) => re.test(path))) {
  process.stderr.write(
    `Blocked: ${path} is serialized by Unity. Make this change through the Unity MCP server ` +
      `(objects, components, assets, packages). If Unity MCP is not connected, stop and tell the user ` +
      `that Unity is not running and what is blocked. Do not edit the file another way.\n`,
  );
  process.exit(2);
}
process.exit(0);
