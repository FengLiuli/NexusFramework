// Translate a reviewed NF selection into NexusAtlas v2 publisher inputs.
// Selections pin original pages. Only the usage profile can request exact omissions.
import assert from 'node:assert/strict'
import { mkdirSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'

const prefix = 'com.nexusframework.'
const pin = ({ id, at }) => ({ id, at })

export function usageSelection(catalog, profile) {
  const selected = {}
  for (const [group, rows] of Object.entries(profile)) {
    selected[group] = rows.map(({ id, stamp, redact = [], omitRecords = false }) => {
      const page = catalog[group]?.find(p => p.id === id)
      assert(page && stamp === page.at.stamp, 'Review usage page ' + id)
      assert(Array.isArray(redact) && new Set(redact).size === redact.length, 'Invalid positions ' + id)
      assert.equal(typeof omitRecords, 'boolean')
      return { ...page, redact, omitRecords }
    })
  }
  return selected
}

export function previewScopes({ versions, packages, pages }) {
  const specs = new Map()
  const owners = new Map()
  const label = key => {
    const hash = packages[key]?.sha256
    assert(/^[a-f0-9]{64}$/.test(hash), key + ': missing package snapshot hash')
    return { component: prefix + key, version: versions[key], revision: 'sha256-' + hash }
  }
  for (const key of Object.keys(versions)) {
    specs.set(key, {
      format: 'atlas-knowledge/2', ...label(key), release: 'nf-local-preview',
      roots: [], allow: [], dependencies: [], conditions: []
    })
  }
  function dependency(spec, key) {
    assert(specs.has(key) && spec !== specs.get(key), 'Invalid dependency ' + key)
    let dep = spec.dependencies.find(d => d.component === prefix + key)
    if (!dep) {
      dep = { ...label(key), required: false, targets: [] }
      spec.dependencies.push(dep)
    }
    return dep
  }
  for (const [key, spec] of specs) {
    for (const [name, version] of Object.entries(packages[key].dependencies)) {
      if (!name.startsWith(prefix)) continue
      const dep = dependency(spec, name.slice(prefix.length))
      assert.equal(dep.version, version, key + ' requires ' + name)
      dep.required = true
    }
  }
  for (const page of pages) {
    const [key, ...optional] = page.group.split('+')
    const spec = specs.get(key)
    assert(spec && !owners.has(page.id), 'Missing or duplicate owner ' + page.id)
    owners.set(page.id, key)
    if (optional.length) {
      const requires = optional.map(k => dependency(spec, k).component)
      spec.conditions.push({ id: page.id, requires })
    } else if (!spec.roots.length) spec.roots.push({ id: page.id })
    spec.allow.push(pin(page))
  }
  const byId = new Map(pages.map(p => [p.id, p]))
  for (const page of pages) {
    const key = owners.get(page.id)
    for (const edge of page.links) {
      const other = owners.get(edge.target.id)
      // Leave unknown and mismatched pins for Atlas to diagnose. A reference
      // is not permission to distribute a new page or its historical versions.
      if (!other || other === key || edge.kind !== 'ref') continue
      const target = pin(byId.get(edge.target.id))
      const fixed = edge.target.at
      if (fixed && (fixed.rev !== target.at.rev || fixed.stamp !== target.at.stamp)) continue
      const dep = dependency(specs.get(key), other)
      if (!dep.targets.some(t => t.id === target.id)) dep.targets.push(target)
    }
  }
  for (const [key, spec] of specs) assert(spec.roots.length, 'Missing root ' + key)
  return specs
}

export function usageScopes(report) {
  const specs = previewScopes(report)
  for (const spec of specs.values()) {
    spec.release = 'nf-local-staged'
    spec.omit = []
    spec.redact = []
  }
  const selected = new Set(report.pages.map(p => p.id))
  for (const page of report.pages) {
    const spec = specs.get(page.group.split('+')[0])
    const from = pin(page)
    const records = page.flags.some(f => f.startsWith('records:'))
    assert.equal(page.omitRecords, records, 'Review records ' + page.id)
    if (records) spec.omit.push({ from, records: true })
    const remaining = new Set(page.redact)
    for (const link of page.links) {
      if (!remaining.delete(link.position)) {
        assert(!link.problems.length, 'Review reference ' + page.id + '/' + link.position)
        continue
      }
      assert(link.kind === 'ref' && link.required === false && !selected.has(link.target.id),
        'Cannot omit a required or selected target ' + link.position)
      spec.redact.push({ from, position: link.position })
    }
    assert(!remaining.size, 'Unknown position in ' + page.id)
  }
  return specs
}

// The UPM stager already resolved the NF dependencies for each selection.
// Pair those components with reviewed native files, without installing anything.
export function publicationPlan(roots, manifest, packages, results) {
  const names = Object.keys(manifest.dependencies).filter(name => name.startsWith(prefix))
  const install = roots.map(key => prefix + key)
  assert(install.length && install.every(name => names.includes(name)), 'Missing UPM roots')
  const files = names.map(name => {
    const key = name.slice(prefix.length)
    const path = packages[key]?.path
    const result = results[key]
    assert(/^Assets\/[\w.-]+$/.test(path) && !path.endsWith('/..'), 'Invalid package path ' + key)
    assert(result?.ready && /^[a-f0-9]{64}$/.test(result.digest), 'Missing review ' + key)
    for (const dependency of Object.keys(packages[key].dependencies)) {
      if (dependency.startsWith(prefix)) assert(names.includes(dependency), 'Missing ' + dependency)
    }
    return { file: path + '/Documentation~/Atlas/' + key + '.atlas.json', digest: result.digest }
  })
  return { install, packages: files }
}

export async function preflight(report, read, directory) {
  const specs = report.usage ? usageScopes(report) : previewScopes(report)
  mkdirSync(directory)
  const save = (name, value) => writeFileSync(join(directory, name + '.json'),
    JSON.stringify(value, null, 2) + '\n', { flag: 'wx' })
  const results = {}
  for (const [key, spec] of specs) {
    save(key + '.publish', spec)
    const result = await read('package.preflight', spec)
    save(key + '.review', result)
    const reasons = {}
    for (const issue of result.issues) {
      const reason = issue.reason.replace(/^(undeclared target|missing fixed revision) .*/, '$1')
      reasons[reason] = (reasons[reason] ?? 0) + 1
    }
    const kept = result.references.filter(r => r.action !== 'redact')
    results[key] = { ready: result.ready, complete: result.complete, pages: spec.allow.length,
      references: kept.length, roles: kept.filter(r => r.role).length,
      redacted: result.references.length - kept.length, digest: result.digest, reasons }
  }
  save('summary', { internalReviewOnly: true, seq: report.seq, results })
  if (report.usage && Object.values(results).every(r => r.ready)) {
    for (const [label, { roots, manifest }] of Object.entries(report.plans)) {
      assert(/^[a-z][a-z-]*$/.test(label), 'Invalid selection name')
      save('atlas-' + label, publicationPlan(roots, manifest, report.packages, results))
    }
  }
  console.log(JSON.stringify(results))
  return Object.values(results).every(r => r.ready && r.complete)
}
