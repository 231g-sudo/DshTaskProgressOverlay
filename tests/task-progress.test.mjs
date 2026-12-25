// 合成会话与临时目录测试：不需要真实 DSH 数据，也不启动悬浮条 EXE。
import test from 'node:test'
import assert from 'node:assert/strict'
import { createConnection } from 'node:net'
import { randomBytes } from 'node:crypto'
import { existsSync, mkdtempSync, readFileSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { apply } from '../packages/dsh-task-progress/index.js'

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms))

async function waitFor(check, label, timeoutMs = 4000) {
  const deadline = Date.now() + timeoutMs
  while (Date.now() < deadline) {
    if (check()) return
    await sleep(20)
  }
  assert.fail(`等待超时: ${label}`)
}

function mount(sessions, config = {}) {
  const disposers = []
  const ctx = {
    sessions: { list: () => sessions },
    get: () => null,
    effect(callback) {
      disposers.push(callback())
    },
  }
  const cfg = {
    pipeName: `dsh-progress-test-${process.pid}-${randomBytes(8).toString('hex')}`,
    autoLaunch: false,
    tickMs: 20,
    pushMs: 20,
    ...config,
  }
  apply(ctx, cfg)
  return {
    pipeName: cfg.pipeName,
    async close() {
      for (const dispose of disposers.reverse()) {
        try { dispose() } catch {}
      }
      await sleep(40)
    },
  }
}

function readLog(file) {
  return readFileSync(file, 'utf8').split(/\r?\n/).filter(Boolean).map((line) => JSON.parse(line))
}

function firstFrame(pipeName, timeoutMs = 1500) {
  return new Promise((resolve, reject) => {
    const socket = createConnection(`\\\\.\\pipe\\${pipeName}`)
    let buffer = ''
    let settled = false
    const finish = (fn, value) => {
      if (settled) return
      settled = true
      clearTimeout(timer)
      socket.destroy()
      fn(value)
    }
    const timer = setTimeout(() => finish(reject, new Error('pipe timeout')), timeoutMs)
    socket.on('data', (chunk) => {
      buffer += chunk.toString('utf8')
      const end = buffer.indexOf('\n')
      if (end >= 0) {
        try { finish(resolve, JSON.parse(buffer.slice(0, end))) } catch (error) { finish(reject, error) }
      }
    })
    socket.on('error', (error) => finish(reject, error))
    socket.on('end', () => finish(reject, new Error('pipe closed before a frame arrived')))
  })
}

async function waitForSnapshot(pipeName, accept, timeoutMs = 4000) {
  const deadline = Date.now() + timeoutMs
  let lastError = null
  while (Date.now() < deadline) {
    try {
      const snapshot = await firstFrame(pipeName)
      if (accept(snapshot)) return snapshot
    } catch (error) {
      lastError = error
    }
    await sleep(30)
  }
  assert.fail(`没有收到预期快照: ${lastError?.message || 'predicate false'}`)
}

test('启用日志文件时，默认脱敏会话 ID、标题、错误原文和本地路径', async (t) => {
  const dir = mkdtempSync(join(tmpdir(), 'dsh-progress-log-'))
  const logFile = join(dir, 'plugin.log')
  const syntheticId = 'synthetic-session-id-0001'
  const firstTitle = '合成测试标题甲-不应进入默认日志'
  const secondTitle = '合成测试标题乙-不应进入默认日志'
  let title = firstTitle
  let seq = 1
  const sessions = []
  const makeSession = () => ({
    id: syntheticId,
    header: { title },
    seq,
    snapshotEvents: () => [],
  })
  sessions.push(makeSession())
  const harness = mount(sessions, { logFile })
  t.after(async () => {
    await harness.close()
    rmSync(dir, { recursive: true, force: true })
  })

  await waitFor(() => existsSync(logFile) && readFileSync(logFile, 'utf8').includes('"ev":"session"'), 'session log')
  title = secondTitle
  seq = 2
  sessions[0] = makeSession()
  await waitFor(() => readFileSync(logFile, 'utf8').includes('"ev":"title"'), 'title log')

  const raw = readFileSync(logFile, 'utf8')
  for (const sensitive of [syntheticId, firstTitle, secondTitle, harness.pipeName]) {
    assert.equal(raw.includes(sensitive), false, `默认日志不应包含敏感值: ${sensitive.slice(0, 12)}…`)
  }
  const rows = readLog(logFile)
  const sessionRow = rows.find((row) => row.ev === 'session')
  const titleRow = rows.find((row) => row.ev === 'title')
  const readyRow = rows.find((row) => row.ev === 'ready')
  assert.ok(sessionRow && titleRow && readyRow)
  assert.equal(sessionRow.hasSessionId, true)
  assert.equal(sessionRow.hasTitle, true)
  assert.equal('id' in sessionRow, false)
  assert.equal('title' in sessionRow, false)
  assert.equal('title' in titleRow, false)
  assert.equal('pipePath' in readyRow, false)
})

test('只有显式开启 logSensitive，诊断日志才保留标题和会话 ID', async (t) => {
  const dir = mkdtempSync(join(tmpdir(), 'dsh-progress-verbose-'))
  const logFile = join(dir, 'plugin.log')
  const syntheticId = 'synthetic-session-id-0002'
  const firstTitle = '合成测试标题丙-显式诊断开关'
  const secondTitle = '合成测试标题丁-显式诊断开关'
  let title = firstTitle
  let seq = 1
  const sessions = []
  const makeSession = () => ({ id: syntheticId, header: { title }, seq, snapshotEvents: () => [] })
  sessions.push(makeSession())
  const harness = mount(sessions, { logFile, logSensitive: true })
  t.after(async () => {
    await harness.close()
    rmSync(dir, { recursive: true, force: true })
  })

  await waitFor(() => existsSync(logFile) && readFileSync(logFile, 'utf8').includes('"ev":"session"'), 'session log')
  title = secondTitle
  seq = 2
  sessions[0] = makeSession()
  await waitFor(() => readFileSync(logFile, 'utf8').includes('"ev":"title"'), 'title log')
  const rows = readLog(logFile)
  assert.equal(rows.find((row) => row.ev === 'session').id, syntheticId)
  assert.equal(rows.find((row) => row.ev === 'session').title, firstTitle)
  assert.equal(rows.find((row) => row.ev === 'title').title, secondTitle)
})

test('本机管道仅发送渲染所需字段，并正确汇总进度与审批状态', async (t) => {
  const syntheticId = 'synthetic-progress-id-0003'
  const syntheticReason = '合成审批理由-不应离开插件进程'
  const title = '合成进度测试会话'
  const events = [
    { type: 'turn/start', time: 1000, data: { turn: 2 } },
    { type: 'tool/call', time: 1001, data: { name: 'read_file' } },
    { type: 'todo/upsert', time: 1002, data: { items: [{ status: 'completed' }, { status: 'pending' }] } },
    { type: 'job/registered', time: 1003, data: { jobId: 'synthetic-job-0001' } },
    { type: 'subagent/catalog', time: 1004, data: { childId: 'synthetic-child-0001' } },
    { type: 'approval/asked', time: 1005, data: { id: 'synthetic-approval-0001', toolName: 'shell', reason: syntheticReason } },
  ]
  const sessions = [{ id: syntheticId, header: { title }, seq: 6, snapshotEvents: () => events }]
  const harness = mount(sessions)
  t.after(() => harness.close())

  const snapshot = await waitForSnapshot(harness.pipeName, (frame) => frame.sessions?.length === 1)
  assert.equal(snapshot.v, 1)
  assert.equal(snapshot.running, 1)
  assert.equal(snapshot.waiting, 1)
  assert.equal(snapshot.jobs, 1)
  const row = snapshot.sessions[0]
  assert.deepEqual(Object.keys(row).sort(), [
    'approvalTool', 'jobs', 'running', 'startedAt', 'status', 'subagents', 'subagentsActive',
    'title', 'todoDone', 'todoTotal', 'tool', 'turn', 'unread', 'waitKind', 'waiting',
  ])
  assert.equal(row.title, title)
  assert.equal(row.running, true)
  assert.equal(row.waiting, true)
  assert.equal(row.status, 'waiting')
  assert.equal(row.approvalTool, 'shell')
  assert.equal(row.waitKind, 'approval')
  assert.equal(row.tool, 'read_file')
  assert.equal(row.turn, 2)
  assert.equal(row.todoDone, 1)
  assert.equal(row.todoTotal, 2)
  assert.equal(row.jobs, 1)
  assert.equal(row.subagents, 1)
  const wire = JSON.stringify(snapshot)
  for (const internal of [syntheticId, syntheticReason, 'synthetic-job-0001', 'synthetic-child-0001', 'synthetic-approval-0001']) {
    assert.equal(wire.includes(internal), false, `内部字段不应进入管道快照: ${internal}`)
  }
})
