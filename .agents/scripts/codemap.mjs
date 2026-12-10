#!/usr/bin/env node
/**
 * codemap CLI 兜底入口（复用 codemap-mcp/lib/indexer.js）：
 * 当客户端未挂载 codemap MCP 时使用：
 *   node .agents/scripts/codemap.mjs outline src/AEAssist4/Modules/CombatRoutine/Scheduling/CombatScheduler.cs
 *   node .agents/scripts/codemap.mjs find CombatScheduler
 *   node .agents/scripts/codemap.mjs read CombatScheduler.SelectIntent
 */
import { resolve, dirname } from 'node:path'
import { fileURLToPath } from 'node:url'
import { runOp } from '../plugins/aeassist-dev/codemap-mcp/lib/indexer.js'

const root = resolve(dirname(fileURLToPath(import.meta.url)), '../..')
const [, , op, arg1, arg2] = process.argv
if (!op) {
  console.error('usage: node .agents/scripts/codemap.mjs <map|outline|find|read|refs|stats|index> [arg] [--force]')
  process.exit(2)
}

const args = { root }
if (op === 'map' || op === 'outline') args.path = arg1
else if (op === 'find') { args.query = arg1; if (arg2) args.kind = arg2 }
else if (op === 'read' || op === 'refs') args.name = arg1
else if (op === 'index') args.force = process.argv.includes('--force')

console.log(await runOp(op, args, root))
