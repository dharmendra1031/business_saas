import { useRef, useState } from 'react'
import { api, post, UncertainWriteError } from './api'
import { ActionButton, useActionFeedback } from './ActionFeedback'
import { CatalogueSearch, TemplateList, type CatalogueItem, type Template, type TemplateDetail } from './StarterCatalogue'

const path = '/platform/starter-templates'
const maxProducts = 500
export default function PlatformStarterTemplates({ onBack }: { onBack: () => void }) {
  const { run } = useActionFeedback()
  const lock = useRef(false)
  const [editing, setEditing] = useState<TemplateDetail | null>(null)
  const [selected, setSelected] = useState<CatalogueItem[]>([])
  const [busy, setBusy] = useState(false)
  const [uncertain, setUncertain] = useState(false)
  const [error, setError] = useState('')
  const [refresh, setRefresh] = useState(0)
  function create() {
    setSelected([]); setError(''); setUncertain(false)
    setEditing({ id: 0, name: '', isActive: true, revision: 0, items: [] })
  }
  async function open(item: Template) {
    if (lock.current) return
    lock.current = true; setBusy(true); setError('')
    try {
      const detail = await api<TemplateDetail>(path + '/' + item.id)
      setEditing(detail); setSelected(detail.items); setUncertain(false)
    } catch (cause) { setError(cause instanceof Error ? cause.message : 'Unable to open template.') }
    finally { lock.current = false; setBusy(false) }
  }
  function add(items: CatalogueItem[]) {
    setSelected(current => [...current, ...items.filter(item => item.isActive && !current.some(x => x.id === item.id))].slice(0, maxProducts))
  }
  function toggle(item: CatalogueItem) {
    setSelected(current => current.some(x => x.id === item.id) ? current.filter(x => x.id !== item.id) :
      item.isActive && current.length < maxProducts ? [...current, item] : current)
  }
  function cancel() { setEditing(null); setSelected([]); setError(''); setRefresh(v => v + 1) }
  async function save() {
    if (!editing || lock.current || uncertain || editing.name.trim().length < 2 || (editing.isActive && !selected.some(x => x.isActive))) return
    lock.current = true; setBusy(true); setError('')
    const payload = { name: editing.name, isActive: editing.isActive, expectedRevision: editing.id ? editing.revision : null,
      productIds: selected.map(item => item.id) }
    try {
      await run('Saving starter template…', 'Starter template saved.', () => editing.id
        ? api(path + '/' + editing.id, { method: 'PUT', body: JSON.stringify(payload) }) : post(path, payload))
      cancel()
    } catch (cause) {
      if (cause instanceof UncertainWriteError) setUncertain(true)
      setError(cause instanceof Error ? cause.message : 'Unable to save template.')
    } finally { lock.current = false; setBusy(false) }
  }
  return <>
    <div className="page-header"><h1>Starter Templates</h1><div className="d-flex flex-wrap gap-2">
      <button type="button" className="btn btn-outline-secondary" disabled={busy} onClick={onBack}>Global Products</button>
      {!editing && <button type="button" className="btn btn-primary" disabled={busy} onClick={create}>Add Template</button>}
    </div></div>
    <section className="content-section" aria-label="Starter templates">
      {error && <p role="alert" className="alert alert-danger">{error}</p>}
      {!editing ? <TemplateList path={path} refresh={refresh} disabled={busy} onOpen={item => void open(item)} /> : <>
        <h2>{editing.id ? 'Edit starter template' : 'New starter template'}</h2>
        <fieldset disabled={busy || uncertain}>
          <label className="form-label" htmlFor="template-name">Template name *</label>
          <input id="template-name" className="form-control" maxLength={100} value={editing.name}
            onChange={event => setEditing(current => current && ({ ...current, name: event.target.value }))}/>
          <label className="form-check mt-2 mb-3"><input className="form-check-input" type="checkbox" checked={editing.isActive}
            onChange={event => setEditing(current => current && ({ ...current, isActive: event.target.checked }))}/> Active</label>
          <div className="row g-3">
            <div className="col-12 col-lg-6"><h3 className="h6">Find catalogue products</h3>
              <CatalogueSearch path="/platform/global-products" selected={new Set(selected.map(x => x.id))} limit={maxProducts}
                onToggle={toggle} onSelect={add} disabled={busy || uncertain}/>
            </div>
            <div className="col-12 col-lg-6"><h3 className="h6">Selected products ({selected.length}/{maxProducts})</h3>
              <div className="list-group overflow-auto" style={{ maxHeight: 480 }}>
                {selected.map(item => <div key={item.id} className="list-group-item d-flex align-items-center justify-content-between gap-2">
                  <span>{item.name}{!item.isActive && <small className="d-block text-muted">Inactive · not available to businesses</small>}</span>
                  <button type="button" className="btn btn-sm btn-outline-secondary" aria-label={'Remove ' + item.name}
                    onClick={() => setSelected(current => current.filter(x => x.id !== item.id))}>Remove</button>
                </div>)}
              </div>
            </div>
          </div>
        </fieldset>
        {uncertain && <p role="alert" className="alert alert-warning">Save status unknown. Return to the list and review before retrying.</p>}
        <div className="form-footer mt-3">
          <button type="button" className="btn btn-outline-secondary" disabled={busy} onClick={cancel}>{uncertain ? 'Review templates' : 'Cancel'}</button>
          <ActionButton busy={busy} disabled={uncertain || editing.name.trim().length < 2 || (editing.isActive && !selected.some(x => x.isActive))}
            onClick={() => void save()}>Save Template</ActionButton>
        </div>
      </>}
    </section>
  </>
}
