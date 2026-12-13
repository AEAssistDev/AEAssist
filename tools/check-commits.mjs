import { execFileSync } from 'node:child_process'
import { readFileSync } from 'node:fs'
import { collectNotes, parseCommit } from './commit-policy.mjs'

const [, , mode, first, last] = process.argv
try {
  if (mode === '--file' && first) {
    // 去掉编辑器模板注释；真实的合并提交由 Hook 和 git log --no-merges 排除。
    const message = execFileSync('git', ['stripspace', '--strip-comments'], { input: readFileSync(first), encoding: 'utf8' })
    const { errors } = parseCommit(message)
    if (errors.length) throw new Error(errors.join('\n') + '\n参见 CONTRIBUTING.md。')
  } else if (mode === '--range' && [first, last].every(s => /^[a-f0-9]{40}$/.test(s ?? ''))) {
    const notes = collectNotes(process.cwd(), first, last, true)
    console.log(`提交检查通过，提取到 ${notes.length} 条用户说明。`)
  } else throw new Error('用法：node tools/check-commits.mjs --file <路径> 或 --range <base SHA> <head SHA>')
} catch (error) {
  console.error(error.message)
  process.exitCode = 1
}
