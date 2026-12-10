/**
 * config — codemap MCP 服务的参数：默认值、CLI/env 默认值、配置文件读写。
 *
 * 优先级：`DEFAULTS` < CLI/env（安装时的默认值）< `.agents/cache/codemap/config.json` 里显式写下的键。
 * 配置文件放在仓库根的生成目录里（`.agents/cache/codemap/` 已 gitignore），`op=config set` 写它并立即应用；
 * 服务同时也监听这个文件，手改保存后同样生效。
 */
import { readFile, writeFile, mkdir, rename } from 'node:fs/promises'
import { dirname, join, resolve } from 'node:path'

/** 配置文件相对仓库根的位置。 */
export const CONFIG_REL = '.agents/cache/codemap/config.json'

/** 全部可配置键及默认值。顺序就是 `op=config get` 的输出顺序。 */
export const DEFAULTS = Object.freeze({
  root: '',
  watch: true,
  debounceMs: 3000,
  dirs: [],
  autoExport: true,
  exportDir: '.agents/cache/codemap',
  // 0 = 每次工具调用都做一次增量校验（扫目录 + stat，没变的文件复用解析结果），
  // 这样即使 fs.watch 漏事件也不会读到旧索引。想省这点开销可调大（如 120000）。
  maxAgeMs: 0
})

export const KEYS = Object.keys(DEFAULTS)

const num = (value, fallback) => {
  const n = Number(value)
  return Number.isFinite(n) ? n : fallback
}

const bool = (value) => {
  if (typeof value === 'string') return !/^(false|0|no|off)$/i.test(value.trim())
  return Boolean(value)
}

const list = (value) => {
  if (Array.isArray(value)) return value.map(String).map((s) => s.trim()).filter(Boolean)
  return String(value ?? '').split(',').map((s) => s.trim()).filter(Boolean)
}

/** 把任意来源（CLI / JSON / 默认值）的同名字段收敛成服务内部使用的形状。 */
export function normalizeValues(raw, bootstrapRoot) {
  const root = String(raw.root ?? '').trim()
  return {
    root: resolve(root || bootstrapRoot),
    watch: bool(raw.watch),
    debounceMs: Math.max(200, num(raw.debounceMs, DEFAULTS.debounceMs)),
    dirs: list(raw.dirs),
    autoExport: bool(raw.autoExport),
    exportDir: String(raw.exportDir ?? DEFAULTS.exportDir).trim() || DEFAULTS.exportDir,
    maxAgeMs: Math.max(0, num(raw.maxAgeMs, DEFAULTS.maxAgeMs))
  }
}

/**
 * 解析命令行。只返回**显式给出**的键，没给的键留给默认值与配置文件。
 * 支持 `--key value` 与 `--key=value`。
 */
export function parseArgs(argv = process.argv.slice(2)) {
  const out = {}
  const take = (index, arg) => {
    const eq = arg.indexOf('=')
    if (eq >= 0) return { value: arg.slice(eq + 1), next: index }
    const value = argv[index + 1]
    if (value === undefined) throw new Error(`missing value for ${arg}`)
    return { value, next: index + 1 }
  }
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i]
    const name = arg.includes('=') ? arg.slice(0, arg.indexOf('=')) : arg
    switch (name) {
      case '--root': {
        const { value, next } = take(i, arg)
        out.root = value
        i = next
        break
      }
      case '--config': {
        const { value, next } = take(i, arg)
        out.configPath = value
        i = next
        break
      }
      case '--debounce-ms': {
        const { value, next } = take(i, arg)
        out.debounceMs = num(value, DEFAULTS.debounceMs)
        i = next
        break
      }
      case '--dirs': {
        const { value, next } = take(i, arg)
        out.dirs = list(value)
        i = next
        break
      }
      case '--export-dir': {
        const { value, next } = take(i, arg)
        out.exportDir = value
        i = next
        break
      }
      case '--max-age-ms': {
        const { value, next } = take(i, arg)
        out.maxAgeMs = num(value, DEFAULTS.maxAgeMs)
        i = next
        break
      }
      case '--no-watch':
        out.watch = false
        break
      case '--no-export':
        out.autoExport = false
        break
      case '--help':
        out.help = true
        break
      default:
        throw new Error(`unknown argument: ${arg}`)
    }
  }
  return out
}

async function readJsonObject(file, log) {
  try {
    // Windows PowerShell 5.1 的 `Set-Content -Encoding utf8` 会写 BOM；JSON.parse 不认。
    const text = (await readFile(file, 'utf8')).replace(/^\uFEFF/, '')
    const data = JSON.parse(text)
    if (data && typeof data === 'object' && !Array.isArray(data)) return data
    log?.('warn', `${file} 不是 JSON 对象，已忽略`)
  } catch (error) {
    if (error?.code !== 'ENOENT') log?.('warn', `读取 ${file} 失败：${error?.message ?? error}`)
  }
  return {}
}

/**
 * 装载配置：先用 CLI/env 定出仓库根与配置文件位置，再用配置文件里的显式键覆盖。
 * @returns {{values: object, configPath: string, bootstrapRoot: string, cli: object}}
 */
export async function loadConfig(argv = process.argv.slice(2), log) {
  const cli = parseArgs(argv)
  const bootstrapRoot = resolve(cli.root || process.env.CODEMAP_ROOT || process.cwd())
  const configPath = resolve(
    cli.configPath || process.env.CODEMAP_CONFIG || join(bootstrapRoot, CONFIG_REL)
  )
  const file = await readJsonObject(configPath, log)
  const cliValues = {}
  for (const key of KEYS) if (cli[key] !== undefined) cliValues[key] = cli[key]
  const values = normalizeValues({ ...DEFAULTS, ...cliValues, ...file }, bootstrapRoot)
  return { values, configPath, bootstrapRoot, cli }
}

/**
 * 确保配置文件存在（空对象即可）。这样服务启动时就能挂上配置文件监听，
 * 用户后来手改/新建该文件也会被重读；不写任何默认键，避免覆盖 CLI 默认值。
 */
export async function ensureConfigFile(configPath, log) {
  try {
    await readFile(configPath, 'utf8')
    return
  } catch (error) {
    if (error?.code !== 'ENOENT') {
      log?.('warn', `cannot read ${configPath}: ${error?.message ?? error}`)
      return
    }
  }
  try {
    await mkdir(dirname(configPath), { recursive: true })
    await writeFile(configPath, '{}\n', 'utf8')
  } catch (error) {
    log?.('warn', `cannot create ${configPath}: ${error?.message ?? error}`)
  }
}

/** 把 `op=config set` 的值写回配置文件（只动这一个键，其余键保持原样）。 */
export async function saveConfigValue(configPath, key, value, log) {
  const data = await readJsonObject(configPath, log)
  data[key] = value
  await mkdir(dirname(configPath), { recursive: true })
  const temp = `${configPath}.tmp-${process.pid}-${Date.now()}`
  await writeFile(temp, JSON.stringify(data, null, 2) + '\n', 'utf8')
  await rename(temp, configPath)
}

/** 按目标键的默认值类型解析用户给的字符串。 */
export function coerce(key, raw) {
  const fallback = DEFAULTS[key]
  if (fallback === undefined) throw new Error(`unknown key: ${key} (known: ${KEYS.join(', ')})`)
  if (typeof fallback === 'boolean') return bool(raw)
  if (typeof fallback === 'number') {
    const n = Number(raw)
    if (!Number.isFinite(n)) throw new Error(`${key} expects a number, got ${JSON.stringify(raw)}`)
    return n
  }
  if (Array.isArray(fallback)) return list(raw)
  return String(raw ?? '')
}

/** `op=config get` 的文本投影。 */
export function describeConfig(values, configPath) {
  const lines = KEYS.map((key) => `${key} = ${JSON.stringify(values[key])}`)
  lines.push(`config = ${JSON.stringify(configPath)}`)
  return lines.join('\n')
}
