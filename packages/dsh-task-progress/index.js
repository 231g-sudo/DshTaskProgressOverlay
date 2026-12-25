import { randomBytes } from 'node:crypto'
import { createServer } from 'node:net'
import { spawn } from 'node:child_process'
import { existsSync, appendFileSync, mkdirSync } from 'node:fs'
import { dirname, join, basename } from 'node:path'
import { fileURLToPath } from 'node:url'

export const name = 'dsh-task-progress'
export const inject = ['sessions']

const here = dirname(fileURLToPath(import.meta.url))
// Tools that park the turn on a human answer. Approval questions arrive as
// their own event; these arrive as an ordinary blocking tool call.
const QUESTION_TOOLS = new Set(['ask_user_question'])
const makePipeName = () => `dsh-progress-${process.pid}-${randomBytes(12).toString('hex')}`

const DEFAULTS = {
  pipeName: makePipeName(),
  overlayPath: '',
  autoLaunch: true,
  logFile: '',
  // 默认不把标题、会话 ID、完整路径或错误原文写入日志；仅显式开启时保留详细信息。
  logSensitive: false,
  tickMs: 500,
  pushMs: 300,
  idleMs: 900000,
}

export function apply(ctx, config) {
  const cfg = { ...DEFAULTS, ...(config || {}) }
  const pipePath = `\\\\.\\pipe\\${cfg.pipeName}`

  const log = (row) => {
    if (!cfg.logFile) return
    let out = row
    if (!cfg.logSensitive) {
      // 诊断日志默认只保留事件类型、计数和状态；敏感字段必须显式 opt-in。
      out = { ...row }
      if ('id' in out) {
        out.hasSessionId = Boolean(out.id)
        delete out.id
      }
      if ('title' in out) {
        out.hasTitle = typeof out.title === 'string' && out.title.length > 0
        delete out.title
      }
      if (Array.isArray(out.ids)) {
        out.idsCount = out.ids.length
        delete out.ids
      }
      if ('message' in out) out.message = '[redacted]'
      if ('exe' in out) out.exe = basename(String(out.exe))
      if ('pipePath' in out) delete out.pipePath
    }
    try {
      mkdirSync(dirname(cfg.logFile), { recursive: true })
      appendFileSync(cfg.logFile, `${JSON.stringify({ t: Date.now(), ...out })}\n`)
    } catch {}
  }

  const sessions = ctx.sessions
  let titleService = null
  const probeTitleService = () => {
    if (titleService) return
    try {
      titleService = (typeof ctx.get === 'function' ? ctx.get('sessionTitle') : null) || null
    } catch {
      titleService = null
    }
  }
  probeTitleService()

  // Archived sessions keep their slot in the registry but must not show up on the
  // overlay: the user already filed them away. Probed lazily because the registry
  // belongs to another plugin and may be absent in a bare profile.
  let registryService = null
  const probeRegistry = () => {
    if (registryService) return
    try {
      registryService = (typeof ctx.get === 'function' ? ctx.get('workspaceRegistry') : null) || null
    } catch {
      registryService = null
    }
  }
  let archivedLogged = false
  const archivedIds = () => {
    probeRegistry()
    try {
      const ids = registryService?.archivedSessionIds
      if (!Array.isArray(ids)) return null
      const set = new Set(ids.map(String))
      if (!archivedLogged) {
        archivedLogged = true
        log({ ev: 'archived-ids', count: set.size, ids: [...set] })
      }
      return set
    } catch {
      return null
    }
  }

  const states = new Map()
  const cursors = new Map()
  const jobOwner = new Map()
  let child = null
  let childExit = false

  // Sessions the Web page is currently following. DSH's own sidebar marks a
  // finished session green only while the user has not looked at it: a turn
  // that ends under an open view is already read. The Host has no "viewed"
  // event, but every opened Session page holds one `sessionController.follow`
  // stream, so the live follow count is that signal on this side.
  const viewing = new Map()
  const viewTimers = new Map()
  const settledViews = new Set()
  let followPatched = false
  // A catalog/skill/command read also opens a short follow stream, so opening
  // one is not by itself "the user is looking at this page". Only a stream that
  // stays open counts, which is what the main-view retain does.
  const VIEW_SETTLE_MS = 1500
  const beginView = (id) => {
    viewing.set(id, (viewing.get(id) || 0) + 1)
    if (viewTimers.has(id) || settledViews.has(id)) return
    const timer = setTimeout(() => {
      viewTimers.delete(id)
      if (!viewing.has(id)) return
      settledViews.add(id)
      const state = states.get(id)
      const wasUnread = Boolean(state && state.unread)
      if (state && state.unread) state.unread = false
      log({ ev: 'view-settle', id, wasUnread })
    }, VIEW_SETTLE_MS)
    if (typeof timer.unref === 'function') timer.unref()
    viewTimers.set(id, timer)
  }
  const endView = (id) => {
    const count = (viewing.get(id) || 0) - 1
    if (count > 0) viewing.set(id, count)
    else viewing.delete(id)
    if (viewing.has(id)) return
    settledViews.delete(id)
    const timer = viewTimers.get(id)
    if (timer) {
      clearTimeout(timer)
      viewTimers.delete(id)
    }
  }
  const isViewed = (id) => settledViews.has(id)
  const addressOf = (request) => {
    const address = request?.address
    if (!address) return ''
    return String(address.kind === 'session' ? address.sessionId : address.childSessionId || '')
  }
  const patchFollow = () => {
    if (followPatched) return
    let service = null
    try {
      service = (typeof ctx.get === 'function' ? ctx.get('sessionController') : null) || null
    } catch {
      service = null
    }
    if (!service || typeof service.follow !== 'function') return
    const original = service.follow
    const tracked = async function* (request, signal) {
      const id = addressOf(request)
      if (!id) {
        yield* original.call(this, request, signal)
        return
      }
      beginView(id)
      try {
        yield* original.call(this, request, signal)
      } finally {
        endView(id)
      }
    }
    try {
      service.follow = function (request, signal) {
        return tracked.call(this, request, signal)
      }
      followPatched = service.follow !== original
    } catch {
      followPatched = false
    }
    log({ ev: 'follow-patch', ok: followPatched })
  }

  // ---------- pipe server ----------
  const clients = new Set()
  const server = createServer((socket) => {
    clients.add(socket)
    socket.on('close', () => clients.delete(socket))
    socket.on('error', () => clients.delete(socket))
    send(socket) // immediate first frame
  })
  server.on('error', (error) => log({ ev: 'pipe-error', message: String(error) }))
  server.listen(pipePath)

  let lastPayload = ''
  const broadcast = () => {
    const snapshot = buildSnapshot()
    const line = `${JSON.stringify(snapshot)}\n`
    if (line === lastPayload) return
    lastPayload = line
    for (const socket of clients) {
      try { socket.write(line) } catch { clients.delete(socket) }
    }
  }
  const send = (socket) => {
    try { socket.write(`${JSON.stringify(buildSnapshot())}\n`) } catch {}
  }

  // Walk up the delegation chain to the session the user actually sees a row
  // for. Guarded by a depth cap so a malformed header cannot loop forever.
  const rootOf = (state) => {
    let current = state
    for (let depth = 0; depth < 8; depth += 1) {
      const parent = current.parent ? states.get(String(current.parent)) : null
      if (!parent || parent === current) return current.id
      current = parent
    }
    return current.id
  }

  // The first unanswered approval of one session, if any. A child's approval
  // also blocks the ancestor the user actually sees, so callers fold it upward.
  const blockOf = (state) => (state.approvals.size > 0 ? state.approvals.values().next().value : null)

  const buildSnapshot = () => {
    const now = Date.now()
    // A subagent's own children are folded into its nearest visible ancestor, so
    // one row counts every delegation run beneath it, not only the direct ones.
    for (let pass = 0; pass < 5; pass += 1) {
      let changed = false
      for (const state of states.values()) {
        if (state.origin !== 'subagent' || state.children.size === 0) continue
        const root = states.get(rootOf(state))
        if (!root || root === state) continue
        for (const childId of state.children) {
          if (root.children.has(childId)) continue
          root.children.add(childId)
          changed = true
        }
      }
      if (!changed) break
    }
    const activeChildren = new Map()
    for (const state of states.values()) {
      if (state.origin !== 'subagent' || !state.running) continue
      const root = rootOf(state)
      activeChildren.set(root, (activeChildren.get(root) || 0) + 1)
    }
    // A child that blocks on the user blocks the whole delegation, so the row the
    // user sees must turn amber even though the asking session has no row.
    const childBlocks = new Map()
    for (const state of states.values()) {
      if (state.origin !== 'subagent') continue
      const block = blockOf(state)
      if (!block) continue
      const root = rootOf(state)
      if (root === state.id || childBlocks.has(root)) continue
      childBlocks.set(root, block)
    }
    const perSessionJobs = new Map()
    for (const owner of jobOwner.values()) {
      perSessionJobs.set(owner, (perSessionJobs.get(owner) || 0) + 1)
    }
    const list = []
    const archived = archivedIds()
    for (const state of states.values()) {
      // Subagent sessions live inside their parent's row: listing them again
      // would fill the overlay with rows the user never started.
      if (state.origin === 'subagent') continue
      if (archived && archived.has(String(state.id))) continue
      // A session that has not produced a single event yet is an empty shell
      // (fresh session page); it would render as a meaningless "空闲" row.
      if (state.events === 0) continue
      const ownApproval = blockOf(state)
      const inherited = ownApproval ? null : childBlocks.get(state.id)
      // ask_user_question blocks the turn exactly like an approval does, but it
      // is a tool call, not an approval event: the call sits in `tool` until the
      // human answers. Show it amber too instead of a green "执行".
      const ownQuestion = !ownApproval && !inherited && state.running && QUESTION_TOOLS.has(state.tool)
      const waiting = Boolean(ownApproval || inherited || ownQuestion)
      // A pending approval is not idleness: the user may sit on it for a while
      // and the row must stay highlighted instead of fading into "空闲".
      const idle = !waiting && state.running && !state.tool && now - state.lastEventAt > cfg.idleMs
      const running = state.running && !idle
      const firstApproval = ownApproval || inherited || null
      // 仅发送悬浮条实际消费的最小字段；内部会话 ID、step、lastEventAt 与审批理由不离开插件进程。
      list.push({
        title: state.title,
        running,
        waiting,
        approvalTool: waiting ? String(firstApproval?.tool || (ownQuestion ? state.tool : '')) : '',
        waitKind: waiting ? (firstApproval ? 'approval' : 'question') : '',
        // `done` plus `unread` is the green "finished, not looked at yet" state
        // DSH's own session list shows; a done session the user has seen falls
        // back to the plain grey row.
        unread: state.status === 'done' && Boolean(state.unread) && !running && !waiting,
        status: waiting ? 'waiting' : (running ? 'running' : (idle ? 'idle' : (state.status || 'idle'))),
        turn: state.turn,
        tool: running ? state.tool : '',
        startedAt: state.startedAt,
        todoDone: state.todoDone,
        todoTotal: state.todoTotal,
        jobs: perSessionJobs.get(state.id) || 0,
        subagents: state.children.size,
        subagentsActive: activeChildren.get(state.id) || 0,
      })
    }
    const rank = (item) => (item.waiting ? 0 : (item.running ? 1 : 2))
    list.sort((a, b) => (rank(a) === rank(b) ? b.lastEventAt - a.lastEventAt : rank(a) - rank(b)))
    return {
      v: 1,
      ts: now,
      sessions: list,
      running: list.filter((item) => item.running).length,
      waiting: list.filter((item) => item.waiting).length,
      jobs: list.reduce((sum, item) => sum + item.jobs, 0),
    }
  }

  // ---------- session state ----------
  const titleOf = (session, state) => {
    try {
      const live = titleService?.get?.(session)
      if (live && typeof live.title === 'string' && live.title.trim()) return live.title.trim()
    } catch {}
    const header = session.header || {}
    // 优先使用当前 header 标题，再退回旧缓存；这样标题服务不可用时也能感知标题更新。
    const candidates = [
      header.title,
      header.meta?.title,
      header.meta?.name,
      state.title,
    ]
    for (const value of candidates) if (typeof value === 'string' && value.trim()) return value.trim()
    const cwd = header.meta?.cwd || session.meta?.cwd
    if (typeof cwd === 'string' && cwd) return basename(cwd)
    return `会话 ${String(state.id).slice(-6)}`
  }

  const ensure = (session) => {
    const id = session.id ?? session.sessionId
    if (!id) return null
    let state = states.get(id)
    if (!state) {
      state = {
        id, title: '', running: false, status: 'idle', turn: 0, step: 0, tool: '', startedAt: 0,
        lastEventAt: Date.now(), todoDone: 0, todoTotal: 0, events: 0, approvals: new Map(),
        origin: '', parent: '', children: new Set(), unread: false,
      }
      states.set(id, state)
      state.title = titleOf(session, state)
      const h = session.header || {}
      // `origin: 'subagent'` plus `parentSession` is what DSH itself uses to
      // tell a delegated child apart from a session the user opened.
      state.origin = String(h.origin || '')
      state.parent = String(h.parentSession || '')
      log({ ev: 'session', id, title: state.title })
    }
    return state
  }

  const applyEvent = (state, event) => {
    const data = event.data || {}
    const at = Number(event.time) || Date.now()
    state.lastEventAt = at
    state.events += 1
    switch (event.type) {
      case 'turn/start':
        state.running = true
        state.status = 'running'
        state.unread = false
        state.turn = data.turn ?? state.turn
        state.step = 0
        state.tool = ''
        state.startedAt = at
        // The todo list belongs to one turn: a fresh turn starts with no list
        // until it writes one, so a stale 4/4 from an older turn never shows.
        state.todoDone = 0
        state.todoTotal = 0
        state.approvals.clear()
        break
      case 'turn/end': {
        state.running = false
        state.tool = ''
        state.step = 0
        state.approvals.clear()
        const kind = String(data.reason?.kind || data.reason || '')
        state.status = kind === 'error' || kind === 'aborted' ? 'error' : 'done'
        // DSH greens a session that finished while the user was elsewhere and
        // clears that mark once its page is open. A turn that ends under a live
        // follow was watched, so it never becomes unread.
        state.unread = state.status === 'done' && !isViewed(state.id)
        break
      }
      case 'step/start':
        state.step = data.step ?? state.step
        break
      case 'tool/call':
        state.tool = data.name || state.tool
        break
      case 'tool/result':
        state.tool = ''
        break
      case 'todo/write':
      case 'todo/upsert': {
        const items = Array.isArray(data.items) ? data.items
          : Array.isArray(data.todos) ? data.todos
          : Array.isArray(data.list) ? data.list
          : Array.isArray(data) ? data
          : []
        state.todoTotal = items.length
        state.todoDone = items.filter((item) => ['completed', 'done', 'complete'].includes(String(item?.status))).length
        break
      }
      case 'job/registered':
        if (data.jobId) jobOwner.set(String(data.jobId), state.id)
        break
      case 'job/settled':
        if (data.jobId) jobOwner.delete(String(data.jobId))
        break
      // An approval question blocks the turn until the user answers, so it
      // outranks "running" in the overlay: a green row would hide the wait.
      case 'approval/asked':
        if (data.id) {
          // reason 不参与展示，也不在内存或管道快照中保留。
          state.approvals.set(String(data.id), {
            tool: String(data.toolName || ''),
          })
        }
        break
      case 'approval/decided':
        if (data.id) state.approvals.delete(String(data.id))
        break
      // The parent's own log announces each delegated child, so the count is
      // durable: it survives the child being disposed and its row disappearing.
      case 'subagent/catalog': {
        const childId = data.childId ? String(data.childId) : ''
        if (!childId) break
        state.children.add(childId)
        const child = states.get(childId)
        if (child) {
          child.origin = 'subagent'
          if (!child.parent) child.parent = String(state.id)
        }
        break
      }
      default:
        break
    }
  }

  const tick = () => {
    probeTitleService()
    patchFollow()
    let list
    try {
      list = sessions.list()
    } catch (error) {
      log({ ev: 'error', where: 'list', message: String(error) })
      return
    }
    const live = new Set()
    for (const session of list) {
      try {
        const state = ensure(session)
        if (!state) continue
        live.add(String(state.id))
        const nextTitle = titleOf(session, state)
        if (nextTitle !== state.title) {
          state.title = nextTitle
          log({ ev: 'title', id: state.id, title: nextTitle })
        }
        const seq = Number(session.seq ?? 0)
        if (!cursors.has(state.id)) {
          // The first replay covers the whole existing log, including turns that
          // ended long before this plugin started. Those are history, not news:
          // DSH's own green marker is memory-only too, so they start as read.
          state.unread = false
          try {
            for (const event of session.snapshotEvents(0, seq)) applyEvent(state, event)
          } catch (error) {
            log({ ev: 'error', where: 'replay', message: String(error) })
          }
          state.unread = false
          cursors.set(state.id, seq)
          continue
        }
        const from = cursors.get(state.id)
        if (seq <= from) continue
        for (const event of session.snapshotEvents(from, seq)) applyEvent(state, event)
        cursors.set(state.id, seq)
      } catch (error) {
        log({ ev: 'error', where: 'tick', message: String(error) })
      }
    }
    // A session leaves `sessions.list()` once it is disposed (a finished
    // subagent, a closed tab). Its last row would otherwise stay frozen on the
    // overlay forever, still claiming to run. Keep only live sessions.
    for (const [id, state] of states) {
      if (live.has(String(id))) continue
      states.delete(id)
      cursors.delete(id)
      log({ ev: 'drop', id, title: state.title })
    }
  }

  const tickTimer = setInterval(tick, cfg.tickMs)
  const pushTimer = setInterval(broadcast, cfg.pushMs)
  if (typeof tickTimer.unref === 'function') tickTimer.unref()
  if (typeof pushTimer.unref === 'function') pushTimer.unref()

  // ---------- overlay process ----------
  const overlayExe = () => {
    if (cfg.overlayPath) return cfg.overlayPath
    const bundled = join(here, 'overlay', 'TaskProgressOverlay.exe')
    return existsSync(bundled) ? bundled : ''
  }

  const launch = () => {
    if (!cfg.autoLaunch || child) return
    const exe = overlayExe()
    if (!exe) {
      log({ ev: 'overlay-missing' })
      return
    }
    try {
      child = spawn(exe, [cfg.pipeName], { windowsHide: true, stdio: 'ignore' })
      child.on('exit', (code) => { log({ ev: 'overlay-exit', code }); child = null })
      child.on('error', (error) => { log({ ev: 'overlay-error', message: String(error) }); child = null })
      log({ ev: 'overlay-spawn', exe, pid: child.pid })
    } catch (error) {
      log({ ev: 'overlay-error', message: String(error) })
      child = null
    }
  }
  const launchTimer = setTimeout(launch, 1200)
  if (typeof launchTimer.unref === 'function') launchTimer.unref()

  ctx.effect(() => () => {
    clearInterval(tickTimer)
    clearInterval(pushTimer)
    clearTimeout(launchTimer)
    if (child && !childExit) {
      childExit = true
      try { child.kill() } catch {}
    }
    for (const socket of clients) {
      try { socket.destroy() } catch {}
    }
    clients.clear()
    try { server.close() } catch {}
  })

  log({ ev: 'ready', pipePath })
}
