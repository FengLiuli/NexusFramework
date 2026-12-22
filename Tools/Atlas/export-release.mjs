// Publisher only. The reviewed report stays outside the release repository.
import assert from 'node:assert/strict'
import { randomUUID } from 'node:crypto'
import { mkdirSync, readFileSync, realpathSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { pathToFileURL } from 'node:url'
import { usageScopes } from './publication.mjs'

const json = path => JSON.parse(readFileSync(path, 'utf8').replace(/^\uFEFF/, ''))

export async function exportRelease(report, checkout, revision, destination, read) {
  assert(report.usage && /^[0-9a-f]{40}$/.test(revision))
  const outputs = new Map()
  const specs = usageScopes(report)
  for (const [key, spec] of specs) {
    assert(/^[a-z]+$/.test(key))
    const folder = report.packages[key].path
    assert(/^Assets\/NexusFramework(\.[A-Za-z]+)?$/.test(folder))
    const pkg = json(join(checkout, folder, 'package.json'))
    assert.equal(spec.component, pkg.name)
    assert.equal(spec.version, pkg.version)
    assert.deepEqual(pkg.dependencies, report.packages[key].dependencies)
    spec.revision = revision
    spec.release = 'all-v' + report.versions.all
    for (const target of spec.dependencies) target.revision = revision
    const result = await read('package.preflight', spec)
    assert(result.ready && result.review, JSON.stringify(result.issues))
    assert.equal(result.members.length, spec.allow.length)
    assert.equal(result.references.filter(r => r.action === 'redact').length, spec.redact.length)
    const file = await read('package.export', { ...spec, review: result.review })
    assert.equal(file.digest, result.digest)
    const pack = JSON.parse(file.content)
    assert.equal(pack.digest, result.digest)
    const expected = report.pages.filter(p => p.group.split('+')[0] === key)
    const edges = pack.edges.filter(e => e.kind === 'ref')
    let refs = 0
    for (const p of expected) {
      const m = pack.members.find(x => x.id === p.id)
      assert.deepEqual(m.at, p.at)
      assert.equal(m.data.title, p.title)
      assert.equal(m.omitted.references, p.redact.length)
      for (const link of p.links) {
        if (p.redact.includes(link.position)) continue
        const e = edges.find(e => e.from.id === p.id && e.position.endsWith('/' + link.position))
        assert(e, 'Missing link ' + link.position)
        assert.deepEqual([e.dst, e.at, e.role, e.required],
          [link.target.id, link.target.at, link.roleId, link.required])
        refs++
      }
    }
    assert.equal(refs, edges.length)
    outputs.set(key, file.content)
    console.log(key, expected.length, refs, file.digest)
  }
  mkdirSync(destination)
  for (const [key, content] of outputs)
    writeFileSync(join(destination, key + '.atlas.json'), content, { flag: 'wx' })
}

if (import.meta.main) {
  const [reportFile, checkout, revision, destination] = process.argv.slice(2)
  assert(destination, 'export-release.mjs REVIEWED_USAGE_REPORT SOURCE_CHECKOUT SOURCE_COMMIT NEW_DIRECTORY')
  const report = json(reportFile)
  const load = file => import(pathToFileURL(resolve(process.env.NEXUSATLAS_ROOT, file)))
  const { projectCommand } = await load('apps/cli/dist/project.js')
  const { openLibrary } = await load('packages/host/dist/index.js')
  const { data, seq } = await projectCommand('status', [], randomUUID())
  assert.equal(data.root, realpathSync('.'))
  for (const field of ['library','epoch','space']) assert.equal(data[field], report.context[field])
  assert.equal(seq, report.seq, 'Rerun review after a library change')
  const db = openLibrary(data.location, { readOnly: true })
  try {
    await exportRelease(report, checkout, revision, destination, async (op, args) => {
      const res = await db.dispatch({ v: 1, requestId: randomUUID(), context: report.context,
        method: 'read', params: { op, args, limit: 200 } })
      assert(res.ok, JSON.stringify(res.issues))
      assert.equal(seq, res.seq)
      return res.data
    })
  } finally { db.close() }
}
