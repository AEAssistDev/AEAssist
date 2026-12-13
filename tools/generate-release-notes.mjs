import { execFileSync } from 'node:child_process'
import { existsSync, readFileSync, writeFileSync } from 'node:fs'
import { isAbsolute, relative, resolve, sep } from 'node:path'
import { fileURLToPath } from 'node:url'
import { collectNotes } from './commit-policy.mjs'

const root = fileURLToPath(new URL('../', import.meta.url))
const json = path => JSON.parse(readFileSync(path, 'utf8').replace(/^\uFEFF/, ''))
const versionPattern = /^\d+\.\d+\.\d+$/

const categories = { feature: '新增功能', improvement: '功能优化', job: '职业调整', fix: '问题修复' }
function ordered(notes) {
  const unique = [...new Map(notes.map(note => [note.zh, note])).values()]
  return Object.keys(categories).flatMap(category => unique.filter(note => note.category === category))
}

export function generate(repo, versionPath, seed, strict = false) {
  versionPath = resolve(repo, versionPath)
  const current = json(versionPath).version
  if (!versionPattern.test(current)) throw new Error('Invalid release version')
  const git = (...args) => execFileSync('git', args, { cwd: repo, encoding: 'utf8', windowsHide: true,
    maxBuffer: 16 * 1024 * 1024, stdio: ['ignore', 'pipe', 'pipe'] }).trim()
  const releases = {}
  for (const [version, entries] of Object.entries(seed.releases)) {
    if (!versionPattern.test(version) || entries.some(note => !Object.hasOwn(categories, note.category)
      || !note.zh?.trim() || !note.en?.trim())) throw new Error('Invalid release notes seed: ' + version)
    releases[version] = ordered(entries)
  }
  let start = seed.through
  const append = (version, end) => {
    const notes = collectNotes(repo, start, end, strict && end === 'HEAD')
    releases[version] = ordered([...(seed.releases[version] ?? []), ...notes])
    start = end
  }
  try {
    if (strict && git('rev-parse', '--is-shallow-repository') === 'true')
      throw new Error('Release notes require full Git history. Fetch the complete repository before publishing.')
    git('merge-base', '--is-ancestor', start, 'HEAD')
    // 发布后 version.json 才递增；边界提交的父版本才是刚刚发布的版本。区间内保留合入分支的实际提交。
    const input = relative(repo, versionPath).split(sep).join('/')
    const path = input.startsWith('../') || isAbsolute(input) ? 'version.json' : input
    const bumps = git('log', '--first-parent', '--reverse', '--format=%H', `${start}..HEAD`, '--', path)
    const readVersion = rev => JSON.parse(git('show', `${rev}:${path}`).replace(/^\uFEFF/, '')).version
    for (const bump of bumps.split('\n').filter(Boolean)) {
      if (!git('ls-tree', bump + '^', '--', path)) continue
      const previous = readVersion(bump + '^')
      const next = readVersion(bump)
      if (!versionPattern.test(previous) || !versionPattern.test(next)) throw new Error('Invalid historical version')
      if (previous !== next) append(previous, bump)
    }
    append(current, 'HEAD')
  } catch (error) {
    if (strict) throw error
    console.warn('Release notes: incomplete Git history; using bundled notes only.')
    return releases
  }
  return releases
}

if (resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const [, , versionPath, output, mode] = process.argv
  const seed = json(new URL('release-notes.seed.json', import.meta.url))
  try {
    const preview = output === '--check'
    const releases = generate(root, resolve(versionPath), seed, preview || mode === 'strict')
    if (preview) {
      const current = json(versionPath).version
      const notes = releases[current]
      console.log('v' + current + ' · ' + notes.length + ' 条更新说明')
      for (const note of notes) console.log('[' + categories[note.category] + '] ' + note.zh)
      if (!notes.length) console.warn('本次没有公开条目，界面将显示维护提示。')
    } else if (!output) console.log(JSON.stringify(releases, null, 2))
    else {
      const text = JSON.stringify(releases) + '\n'
      if (!existsSync(output) || readFileSync(output, 'utf8') !== text) writeFileSync(output, text)
    }
  } catch (error) {
    console.error(error.message)
    process.exitCode = 1
  }
}
