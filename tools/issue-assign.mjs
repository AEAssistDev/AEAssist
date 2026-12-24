import fs from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

const GITHUB_API_VERSION = '2022-11-28'
const USER_AGENT = 'aeassist-issue-assign'

/**
 * 解析 Issue 评论里的自助认领命令。
 * 仅接受整条评论单独写 `/assign` 或 `/unassign`（忽略首尾空白与大小写）；
 * 带参数时返回 invalid_args，以便提示用户不要代替他人认领或移除他人；
 * 其余讨论文本返回 null，静默忽略。
 */
export function parseIssueCommand(body) {
  const trimmed = String(body ?? '').trim()
  if (!trimmed || /[\r\n]/.test(trimmed)) return null

  if (/^\/assign$/i.test(trimmed)) return { kind: 'assign' }
  if (/^\/unassign$/i.test(trimmed)) return { kind: 'unassign' }

  const withArgs = trimmed.match(/^\/(assign|unassign)[ \t]+\S+/i)
  if (withArgs) {
    return { kind: 'invalid_args', command: withArgs[1].toLowerCase() }
  }

  return null
}

/**
 * 创建轻量 GitHub REST API 客户端（零第三方依赖）。
 */
export function createGitHubClient({
  token,
  apiBaseUrl = 'https://api.github.com',
  owner,
  repo,
  fetchImpl = fetch,
}) {
  if (!token) throw new Error('Missing GITHUB_TOKEN.')
  if (!owner || !repo) throw new Error(`Invalid repository owner/repo: "${owner}/${repo}".`)

  const base = apiBaseUrl.replace(/\/+$/, '')
  const repoPrefix = `${base}/repos/${encodeURIComponent(owner)}/${encodeURIComponent(repo)}`

  async function request(method, url, body) {
    const headers = {
      Accept: 'application/vnd.github+json',
      Authorization: `Bearer ${token}`,
      'X-GitHub-Api-Version': GITHUB_API_VERSION,
      'User-Agent': USER_AGENT,
    }
    const init = { method, headers }
    if (body !== undefined) {
      headers['Content-Type'] = 'application/json'
      init.body = JSON.stringify(body)
    }

    const res = await fetchImpl(url, init)
    const text = await res.text()
    if (!res.ok) {
      const snippet = text.length > 300 ? `${text.slice(0, 300)}...` : text
      throw new Error(`GitHub API ${method} ${url} failed with HTTP ${res.status}: ${snippet}`)
    }
    return text ? JSON.parse(text) : null
  }

  return {
    getIssue: issueNumber => request('GET', `${repoPrefix}/issues/${issueNumber}`),
    addAssignees: (issueNumber, assignees) =>
      request('POST', `${repoPrefix}/issues/${issueNumber}/assignees`, { assignees }),
    removeAssignees: (issueNumber, assignees) =>
      request('DELETE', `${repoPrefix}/issues/${issueNumber}/assignees`, { assignees }),
    createComment: (issueNumber, body) =>
      request('POST', `${repoPrefix}/issues/${issueNumber}/comments`, { body }),
    createCommentReaction: (commentId, content) =>
      request('POST', `${repoPrefix}/issues/comments/${commentId}/reactions`, { content }),
  }
}

function formatMentions(logins) {
  return logins.map(login => `@${login}`).join('、')
}

/**
 * 处理 GitHub `issue_comment.created` 事件 payload。
 * 为避免并发认领竞态，命中有效命令后一律实时调用 `getIssue` 读取最新负责人与开关状态。
 */
export async function handleIssueCommentEvent(payload, client, logger = console) {
  const issuePayload = payload?.issue
  const commentPayload = payload?.comment
  if (!issuePayload || !commentPayload) {
    return { action: 'ignored' }
  }
  if (issuePayload.pull_request) {
    return { action: 'ignored' }
  }
  if (commentPayload.user?.type === 'Bot') {
    return { action: 'ignored' }
  }

  const actor = commentPayload.user?.login
  const issueNumber = issuePayload.number
  if (!actor || !issueNumber) {
    return { action: 'ignored' }
  }

  const command = parseIssueCommand(commentPayload.body)
  if (!command) {
    return { action: 'ignored' }
  }

  const issue = await client.getIssue(issueNumber)
  if (!issue || issue.pull_request) {
    return { action: 'ignored' }
  }

  async function tryReact(content) {
    if (!commentPayload.id) return
    try {
      await client.createCommentReaction(commentPayload.id, content)
    } catch (err) {
      logger.warn?.(`Failed to add reaction "${content}" on comment ${commentPayload.id}: ${err?.message ?? err}`)
    }
  }

  if (command.kind === 'invalid_args') {
    await client.createComment(
      issueNumber,
      '仅支持单独评论 `/assign` 认领给自己，或单独评论 `/unassign` 取消自己的认领，不支持代替他人认领或移除他人。',
    )
    return { action: 'invalid_args' }
  }

  const assignees = Array.isArray(issue.assignees)
    ? issue.assignees.map(user => user?.login).filter(Boolean)
    : []
  const actorLower = actor.toLowerCase()
  const matchedSelf = assignees.find(login => login.toLowerCase() === actorLower) ?? null

  if (command.kind === 'assign') {
    if (issue.state !== 'open') {
      await client.createComment(issueNumber, '该 Issue 当前已关闭，暂不支持认领。')
      return { action: 'closed' }
    }
    if (matchedSelf) {
      await tryReact('+1')
      await client.createComment(issueNumber, `@${matchedSelf} 你已经是本 Issue 的负责人。`)
      return { action: 'already_self', assignee: matchedSelf }
    }
    if (assignees.length > 0) {
      await client.createComment(
        issueNumber,
        `该 Issue 当前已由 ${formatMentions(assignees)} 认领，为避免重复开发，请先在评论区沟通协调。`,
      )
      return { action: 'already_assigned', assignees }
    }

    const updated = await client.addAssignees(issueNumber, [actor])
    const updatedAssignees = Array.isArray(updated?.assignees)
      ? updated.assignees.map(user => user?.login).filter(Boolean)
      : []
    const applied = updatedAssignees.some(login => login.toLowerCase() === actorLower)
    if (!applied) {
      logger.warn?.(`GitHub did not apply assignee "${actor}" on issue ${issueNumber}.`)
      await client.createComment(
        issueNumber,
        `无法自动将本 Issue 指派给 @${actor}（可能受账号类型或仓库权限限制），请联系维护者协助处理。`,
      )
      return { action: 'assign_failed', assignee: actor }
    }

    await tryReact('rocket')
    await client.createComment(
      issueNumber,
      `已将本 Issue 指派给 @${actor}。如后续暂不跟进，可单独评论 \`/unassign\` 释放。`,
    )
    return { action: 'assigned', assignee: actor }
  }

  // command.kind === 'unassign'
  if (issue.state !== 'open') {
    await client.createComment(issueNumber, '该 Issue 当前已关闭，无法变更认领状态。')
    return { action: 'closed' }
  }
  if (matchedSelf) {
    await client.removeAssignees(issueNumber, [matchedSelf])
    await tryReact('+1')
    await client.createComment(
      issueNumber,
      `已取消 @${matchedSelf} 对本 Issue 的认领，其他贡献者现在可以单独评论 \`/assign\` 接手。`,
    )
    return { action: 'unassigned', assignee: matchedSelf }
  }
  if (assignees.length === 0) {
    await client.createComment(issueNumber, '本 Issue 当前无人认领，无需取消。')
    return { action: 'not_assigned' }
  }

  await client.createComment(
    issueNumber,
    `仅当前负责人（${formatMentions(assignees)}）可以取消自己的认领，不支持移除他人。`,
  )
  return { action: 'cannot_unassign_other', assignees }
}

/**
 * CLI 入口：由 GitHub Actions 在 `issue_comment.created` 事件中调用。
 */
export async function main(env = process.env, logger = console) {
  const eventPath = env.GITHUB_EVENT_PATH
  const repository = env.GITHUB_REPOSITORY ?? ''
  const token = env.GITHUB_TOKEN ?? ''
  const apiBaseUrl = env.GITHUB_API_URL || 'https://api.github.com'

  if (!eventPath) throw new Error('Missing GITHUB_EVENT_PATH.')
  const [owner, repo] = repository.split('/')
  if (!owner || !repo) throw new Error(`Invalid GITHUB_REPOSITORY: "${repository}".`)

  const payload = JSON.parse(fs.readFileSync(eventPath, 'utf8'))
  const client = createGitHubClient({ token, apiBaseUrl, owner, repo })
  const result = await handleIssueCommentEvent(payload, client, logger)
  logger.log?.(`issue-assign result: ${JSON.stringify(result)}`)
  return result
}

const isDirectRun = process.argv[1]
  && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)

if (isDirectRun) {
  main().catch(err => {
    console.error(err?.stack ?? err)
    process.exitCode = 1
  })
}
