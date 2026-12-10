#!/usr/bin/env node
/**
 * codemap MCP 服务（stdio）。
 *
 * 对外：一行一个 JSON-RPC 消息，支持 initialize / tools/list / tools/call / ping。
 * 对 harness 的 MCP 客户端来说，它只声明 tools 能力，工具原始名是 `codemap`，
 * 公开名由客户端加前缀成 `mcp__codemap__codemap`。
 *
 * 对仓库：第一次 initialize 之后才开始 `fs.watch` + 启动重建；这样 MCP 客户端的
 * 版本协商探测进程（只会发 `server/discover`）不会白建一遍索引。
 *
 * 协议版本：本服务走 2025-era 的 initialize 握手（返回客户端给出的 2025-11-25 等版本）。
 * 客户端若先探测 2026-07-28 的 `server/discover`，这里回 METHOD_NOT_FOUND，SDK 会自动回退。
 */
import { createInterface } from 'node:readline'
import { statSync, watch as fsWatch } from 'node:fs'
import { basename, dirname, join, resolve } from 'node:path'
import { DEFAULTS, KEYS, coerce, describeConfig, ensureConfigFile, loadConfig, parseArgs, saveConfigValue } from './lib/config.js'
import { createIndexer } from './lib/watch.js'
import { DEFAULT_CACHE, runOp } from './lib/indexer.js'

const SERVER_NAME = 'codemap'
const SERVER_VERSION = '1.1.0'
/** 服务能原样回给客户端的旧版协议；不在表里的一律回退到最新旧版。 */
const LEGACY_VERSIONS = new Set(['2024-11-05', '2025-03-26', '2025-06-18', '2025-11-25'])
const DEFAULT_PROTOCOL_VERSION = '2025-11-25'
const OPS = new Set(['map', 'outline', 'find', 'read', 'refs', 'stats', 'index', 'config'])

const TOOL = {
  name: 'codemap',
  description:
    '代码地图（预索引符号表）：先查地图，再按 file:line 精确读取，避免整文件读取与反复 grep。' +
    'op=map 看目录结构与文件量；outline 看单文件符号（含起止行）；find 按名字找定义；' +
    'read 直接取某个符号的源码；refs 找标识符出现位置；stats 看仓库规模与最大文件；index 重建缓存；' +
    'config 读写服务参数（action=get|set，key+value）。' +
    '静态总览在 .agents/cache/codemap/CODE_MAP.md（工程/顶层目录/语言/最大文件）；目录与符号细节用 op=map / outline / read。' +
    '文件变动会自动增量刷新索引；需要立刻刷新时用 op=index force=true。',
  inputSchema: {
    type: 'object',
    additionalProperties: false,
    properties: {
      op: {
        type: 'string',
        enum: [...OPS],
        description: '操作'
      },
      action: { type: 'string', enum: ['get', 'set'], description: 'config 的动作' },
      key: { type: 'string', description: 'config set 的键名（root/watch/debounceMs/…）' },
      value: { type: 'string', description: 'config set 的值（布尔写 true/false，数组用逗号分隔）' },
      path: { type: 'string', description: 'map/outline 的相对路径（目录或文件）' },
      query: { type: 'string', description: 'find 的名字子串，或 /正则/' },
      name: { type: 'string', description: 'read/refs 的符号名（可用限定名）' },
      kind: { type: 'string', description: 'find 的符号种类过滤：type/method/property/class…' },
      depth: { type: 'number', description: 'map 的目录深度，默认 2' },
      limit: { type: 'number', description: '结果条数上限' },
      force: { type: 'boolean', description: 'index 时强制全量重建' },
      root: { type: 'string', description: '仓库根目录，默认取服务配置的 root' }
    },
    required: ['op']
  }
}

const log = (level, message) => {
  try { process.stderr.write(`[codemap] ${level}: ${message}\n`) } catch { /* ignore */ }
}

let config = null
let service = null
let configWatcher = null
let suppressConfigWatch = 0
let argv = process.argv.slice(2)
let rl = null
let closing = false

const rpcError = (code, message, data) => Object.assign(new Error(message), { code, data })

function send(message) {
  if (closing || !process.stdout.writable) return
  process.stdout.write(JSON.stringify(message) + '\n')
}

function sendResult(id, result) {
  send({ jsonrpc: '2.0', id, result })
}

function sendError(id, code, message, data) {
  const error = { code, message }
  if (data !== undefined) error.data = data
  send({ jsonrpc: '2.0', id, error })
}

function assertDirectory(path) {
  let stat
  try {
    stat = statSync(path)
  } catch {
    throw new Error(`root does not exist: ${path}`)
  }
  if (!stat.isDirectory()) throw new Error(`root is not a directory: ${path}`)
}

function startService() {
  if (service) return
  service = createIndexer({ getConfig: () => config.values, log })
  service.start()
  watchConfigFile()
}

/**
 * 配置文件也可能被手改；保存后重读并应用。写配置时用 suppressConfigWatch
 * 挡掉自己触发的那一次，避免 set → reload → rebuild 的循环。
 */
function watchConfigFile() {
  try { configWatcher?.close() } catch { /* ignore */ }
  configWatcher = null
  // 监听父目录而不是文件本身：Windows 上 fs.watch(file) 会占住文件句柄，
  // 用户/编辑器保存 config.json 时会报“文件被另一个进程使用”。
  const configDir = dirname(config.configPath)
  try {
    configWatcher = fsWatch(configDir, { persistent: false }, (_event, filename) => {
      if (closing || Date.now() < suppressConfigWatch) return
      if (filename && basename(String(filename)) !== basename(config.configPath)) return
      void (async () => {
        const reloaded = await loadConfig(argv, log)
        if (JSON.stringify(reloaded.values) === JSON.stringify(config.values)) return
        config = reloaded
        log('info', `config reloaded: ${config.configPath}`)
        service?.reconfigure()
        watchConfigFile()
      })()
    })
    configWatcher.on('error', (error) => log('warn', `config watch error: ${error?.message ?? error}`))
  } catch (error) {
    if (error?.code !== 'ENOENT') log('warn', `cannot watch config: ${error?.message ?? error}`)
  }
}

function initialize(params) {
  const requested = String(params?.protocolVersion ?? '')
  const protocolVersion = LEGACY_VERSIONS.has(requested) ? requested : DEFAULT_PROTOCOL_VERSION
  startService()
  return {
    protocolVersion,
    capabilities: { tools: { listChanged: false } },
    serverInfo: { name: SERVER_NAME, version: SERVER_VERSION }
  }
}

function formatIndexStats(stats, cachePath) {
  if (!stats) return `index rebuilt: ${cachePath}`
  const fmt = (n) => Number(n).toLocaleString('en-US')
  return `indexed ${fmt(stats.files)} files (${stats.parsed} parsed, ${stats.reused} reused) in ${stats.ms}ms\n` +
    `${fmt(stats.symbols)} symbols, ${fmt(stats.lines)} lines, ~${fmt(Math.round(stats.bytes / 3.6))} tokens\n` +
    `cache: ${cachePath}`
}

async function runTool(args) {
  const op = String(args.op ?? '')
  if (!OPS.has(op)) {
    throw new Error(`unknown op: ${op} (expected ${[...OPS].join('|')})`)
  }
  if (op === 'config') return await handleConfig(args)

  const c = config.values
  const root = resolve(String(args.root ?? '').trim() || c.root)
  assertDirectory(root)
  startService()

  // op=index 走 service.rebuild：force=true 时连地图一起完整重写，而不是只换内存索引。
  if (op === 'index') {
    await service.rebuild({ force: args.force === true, root })
    return formatIndexStats(service.status().stats, join(root, DEFAULT_CACHE))
  }

  await service.ensureFresh(root, c.maxAgeMs)
  return String(await runOp(op, { ...args, root }, root, join(root, DEFAULT_CACHE)))
}

async function callTool(params) {
  if (params?.name !== TOOL.name) {
    throw rpcError(-32602, `Unknown tool: ${String(params?.name)}`)
  }
  const args = params?.arguments
  if (args !== undefined && (args === null || typeof args !== 'object' || Array.isArray(args))) {
    throw rpcError(-32602, 'arguments must be an object')
  }
  try {
    const text = await runTool(args ?? {})
    return { content: [{ type: 'text', text }] }
  } catch (error) {
    log('warn', `tool ${args?.op ?? '?'} failed: ${error?.message ?? error}`)
    return { content: [{ type: 'text', text: String(error?.message ?? error) }], isError: true }
  }
}

async function handleConfig(args) {
  const action = String(args.action ?? 'get')
  if (action === 'get') return describeConfig(config.values, config.configPath)
  if (action !== 'set') throw new Error(`unknown config action: ${action} (expected get|set)`)

  const key = String(args.key ?? '')
  if (!KEYS.includes(key)) throw new Error(`unknown key: ${key} (known: ${KEYS.join(', ')})`)
  const value = coerce(key, args.value)
  if (key === 'root') assertDirectory(resolve(String(value)))

  suppressConfigWatch = Date.now() + 1500
  await saveConfigValue(config.configPath, key, value, log)
  config = await loadConfig(argv, log)
  service?.reconfigure()
  watchConfigFile()
  log('info', `config ${key} -> ${JSON.stringify(value)}`)
  return `${key} = ${JSON.stringify(value)}（已写入 ${config.configPath} 并应用）`
}

async function dispatch(method, params) {
  switch (method) {
    case 'initialize':
      return initialize(params)
    case 'ping':
      return {}
    case 'tools/list':
      return { tools: [TOOL] }
    case 'tools/call':
      return await callTool(params)
    case 'resources/list':
      return { resources: [] }
    case 'resources/templates/list':
      return { resourceTemplates: [] }
    case 'prompts/list':
      return { prompts: [] }
    case 'logging/setLevel':
      return {}
    case 'shutdown':
      return {}
    default:
      throw rpcError(-32601, `Method not found: ${method}`)
  }
}

function onNotification(method) {
  if (method === 'notifications/initialized') {
    startService()
  } else if (method === 'exit') {
    shutdown()
  }
}

async function handleMessage(message) {
  if (!message || typeof message !== 'object' || message.jsonrpc !== '2.0' || typeof message.method !== 'string') {
    // 客户端对我们发起的请求的响应：本服务从不发请求，忽略。
    if (message && message.id !== undefined && message.method === undefined) return
    if (message && message.id !== undefined) sendError(message.id, -32600, 'Invalid Request')
    return
  }
  if (message.id === undefined) {
    onNotification(message.method)
    return
  }
  const id = message.id
  try {
    const result = await dispatch(message.method, message.params ?? {})
    sendResult(id, result)
  } catch (error) {
    const code = Number.isInteger(error?.code) ? error.code : -32603
    sendError(id, code, error?.message ?? String(error), error?.data)
  }
}

function handleLine(line) {
  if (!line.trim()) return
  let message
  try {
    message = JSON.parse(line)
  } catch {
    sendError(null, -32700, 'Parse error')
    return
  }
  if (Array.isArray(message)) {
    for (const item of message) void handleMessage(item)
    return
  }
  void handleMessage(message)
}

function shutdown() {
  if (closing) return
  closing = true
  try { service?.stop() } catch { /* ignore */ }
  try { configWatcher?.close() } catch { /* ignore */ }
  try { rl?.close() } catch { /* ignore */ }
  // stdout 是管道时 write 是异步的；给最后一条响应一点排空时间。
  setTimeout(() => process.exit(0), 50)
}

function usage() {
  return [
    'codemap MCP server (stdio)',
    '',
    '用法: node server.mjs [--root <仓库根>] [--config <config.json>]',
    '                       [--debounce-ms <ms>] [--dirs <a,b>] [--export-dir <dir>]',
    '                       [--max-age-ms <ms>] [--no-watch] [--no-export]',
    '',
    `配置键: ${KEYS.join(', ')}`,
    `默认值: ${JSON.stringify(DEFAULTS)}`
  ].join('\n')
}

async function main() {
  const parsed = parseArgs(argv)
  if (parsed.help) {
    process.stderr.write(usage() + '\n')
    process.exit(0)
  }
  config = await loadConfig(argv, log)
  await ensureConfigFile(config.configPath, log)
  log('info', `root=${config.values.root} config=${config.configPath}`)

  rl = createInterface({ input: process.stdin, crlfDelay: Infinity })
  rl.on('line', handleLine)
  rl.on('close', shutdown)

  process.stdout.on('error', shutdown)
  process.on('SIGTERM', shutdown)
  process.on('SIGINT', shutdown)
  process.on('uncaughtException', (error) => {
    log('error', `uncaught: ${error?.stack ?? error}`)
    shutdown()
  })
  process.on('unhandledRejection', (error) => {
    log('error', `unhandled rejection: ${error?.stack ?? error}`)
  })
}

await main()
