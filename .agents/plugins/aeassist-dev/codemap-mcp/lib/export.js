/**
 * export — 把索引渲染成一份紧凑的 `CODE_MAP.md` 总览。
 *
 * MCP 已经提供按需查询：`op=map` 看任意目录的文件量/顶层类型，`op=outline` 看单文件符号，
 * `op=read` 按符号取源码，`op=find` 按名字找定义。静态地图再按目录拆成几十页就是重复：
 * 所以这里只写一份总览（工程、顶层目录、语言、最大的文件），细节留给工具按需取。
 *
 * 输出是 `<outDir>/CODE_MAP.md`；如果旧的按目录拆页（每个目录一个 `_index.md`）还在，
 * 顺手清掉并删除因此变空的目录。
 */
import { writeFile, mkdir, rename, readdir, unlink, rmdir } from 'node:fs/promises'
import { dirname, join } from 'node:path'

const TYPE_KINDS = new Set(['class', 'interface', 'struct', 'record', 'enum', 'delegate'])
const fmt = (n) => n.toLocaleString('en-US')
const typeCount = (file) => (file.s ?? []).filter((s) => TYPE_KINDS.has(s.k)).length

async function writeFileAtomic(file, body) {
  await mkdir(dirname(file), { recursive: true })
  const temp = `${file}.tmp`
  await writeFile(temp, body)
  await rename(temp, file)
}

/**
 * 删掉旧的按目录拆页。只动 `_index.md`；目录清空后才 rmdir。
 * @returns 该目录在清理后是否为空（供上层决定是否删除自己）
 */
async function removeOldPages(dir) {
  let entries
  try {
    entries = await readdir(dir, { withFileTypes: true })
  } catch {
    return false
  }
  let empty = true
  for (const entry of entries) {
    const full = join(dir, entry.name)
    if (entry.isDirectory()) {
      const childEmpty = await removeOldPages(full)
      if (childEmpty) await rmdir(full).catch(() => {})
      else empty = false
    } else if (entry.name === '_index.md' || entry.name === '_index.md.tmp') {
      // 旧版按目录拆页，以及写到一半留下的临时页；一起清掉才能把空目录删掉。
      await unlink(full).catch(() => {})
    } else {
      empty = false
    }
  }
  return empty
}

/** 每个 `.cs` 归属到最近的、不再跨子目录的 `.csproj`。 */
function ownerOf(rel, csprojFiles) {
  const parts = rel.split('/')
  for (let i = parts.length - 1; i > 0; i--) {
    const candidate = parts.slice(0, i).join('/')
    const project = csprojFiles.find(
      (p) => p.startsWith(candidate + '/') && !p.slice(candidate.length + 1).includes('/')
    )
    if (project) return project
  }
  return ''
}

/**
 * 渲染并写出单文件总览。
 * @param index `buildIndex()`/`ensureIndex()` 返回的索引对象
 * @param outDir 输出目录绝对路径（文件写在 `<outDir>/CODE_MAP.md`）
 * @param note 写进页首的来源说明
 * @returns { files, lines, bytes }
 */
export async function exportCodeMap(index, outDir, note = '') {
  const files = Object.entries(index.files)
  const csprojFiles = files.map(([rel]) => rel).filter((rel) => rel.endsWith('.csproj'))
  const projects = new Map()
  const topDirs = new Map()
  const languages = new Map()

  for (const [rel, file] of files) {
    const types = typeCount(file)
    const seg = rel.includes('/') ? rel.slice(0, rel.indexOf('/')) : '(仓库根)'
    const top = topDirs.get(seg) ?? { files: 0, lines: 0, types: 0 }
    top.files++
    top.lines += file.l
    top.types += types
    topDirs.set(seg, top)

    const ext = rel.includes('.') ? rel.slice(rel.lastIndexOf('.')).toLowerCase() : '(无扩展名)'
    const lang = languages.get(ext) ?? { files: 0, lines: 0 }
    lang.files++
    lang.lines += file.l
    languages.set(ext, lang)

    if (rel.endsWith('.cs')) {
      const owner = ownerOf(rel, csprojFiles)
      const project = projects.get(owner) ?? { files: 0, lines: 0, types: 0 }
      project.files++
      project.lines += file.l
      project.types += types
      projects.set(owner, project)
    }
  }

  const stamp = new Date(index.builtAt ?? Date.now()).toISOString()
  const totalFiles = files.length
  const totalLines = files.reduce((sum, [, file]) => sum + file.l, 0)
  const totalTypes = files.reduce((sum, [, file]) => sum + typeCount(file), 0)
  const totalSymbols = files.reduce((sum, [, file]) => sum + (file.s?.length ?? 0), 0)
  const lines = [
    `# 代码地图 — ${fmt(totalFiles)} 文件 · ${fmt(totalLines)} 行 · ${fmt(totalTypes)} 类型`,
    '',
    `> 生成于 ${stamp} · ${note || '本页由 codemap MCP 服务自动生成，不要手改。'}`,
    '> 细节用 `mcp__codemap__codemap`：`op=map` 看目录/文件量/顶层类型，`op=outline` 看单文件符号，',
    '> `op=read` 按符号读源码，`op=find` 按名字找定义。静态地图只保留这一份总览。',
    '',
    '## 工程',
    '',
    '| 工程 | .cs 文件 | 行数 | 类型 |',
    '|---|---:|---:|---:|'
  ]

  for (const [project, stats] of [...projects].sort((a, b) => b[1].lines - a[1].lines)) {
    lines.push(`| \`${project || '(未归属)'}\` | ${stats.files} | ${fmt(stats.lines)} | ${stats.types} |`)
  }

  lines.push('', '## 顶层目录', '', '| 目录 | 文件 | 行数 | 类型 |', '|---|---:|---:|---:|')
  for (const [dir, stats] of [...topDirs].sort((a, b) => b[1].lines - a[1].lines)) {
    lines.push(`| \`${dir === '(仓库根)' ? dir : dir + '/'}\` | ${stats.files} | ${fmt(stats.lines)} | ${stats.types} |`)
  }

  lines.push('', '## 语言', '', '| 扩展名 | 文件 | 行数 |', '|---|---:|---:|')
  for (const [ext, stats] of [...languages].sort((a, b) => b[1].lines - a[1].lines).slice(0, 8)) {
    lines.push(`| \`${ext}\` | ${stats.files} | ${fmt(stats.lines)} |`)
  }

  lines.push('', '## 最大的文件', '', '| 文件 | 行数 | 类型 |', '|---|---:|---:|')
  const largest = files
    .map(([rel, file]) => ({ rel, lines: file.l, types: typeCount(file) }))
    .sort((a, b) => b.lines - a.lines)
    .slice(0, 12)
  for (const file of largest) {
    lines.push(`| \`${file.rel}\` | ${fmt(file.lines)} | ${file.types} |`)
  }

  const body = lines.join('\n')
  const target = join(outDir, 'CODE_MAP.md')
  await writeFileAtomic(target, body)
  // 旧版单文件地图可能在上层目录：删掉，免得被当成最新。
  const legacy = join(dirname(outDir), 'CODE_MAP.md')
  if (legacy !== target) await unlink(legacy).catch(() => {})
  // 清掉按目录拆页的旧产物（只删 _index.md，不碰别的文件）。
  await removeOldPages(outDir)

  return { files: 1, lines: lines.length, bytes: Buffer.byteLength(body), symbols: totalSymbols }
}
