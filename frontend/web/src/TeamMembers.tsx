import { useEffect, useState, type FormEvent } from 'react'
import { api, post, SessionExpiredError, type StaffMember } from './api'
import { ActionButton, useActionFeedback } from './ActionFeedback'

export default function TeamMembers({ businessId, canOperate, cashSaleEnabled, locations }: { businessId: number; canOperate: boolean; cashSaleEnabled: boolean; locations: { id: number; name: string }[] }) {
  const { run } = useActionFeedback()
  const [members, setMembers] = useState<StaffMember[]>([])
  const [email, setEmail] = useState('')
  const [locationIds, setLocationIds] = useState<number[]>([])
  const [editing, setEditing] = useState<StaffMember | null>(null)
  const [adding, setAdding] = useState(false)
  const [role, setRole] = useState<'Manager' | 'Cashier'>('Manager')
  const [loading, setLoading] = useState(true)
  const [loadFailed, setLoadFailed] = useState(false)
  const [reload, setReload] = useState(0)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [confirmRemove, setConfirmRemove] = useState<number | null>(null)
  const path = `/businesses/${businessId}/staff`

  useEffect(() => {
    let active = true
    setLoading(true)
    setLoadFailed(false)
    setMembers([])
    setError('')
    api<StaffMember[]>(path)
      .then(list => { if (active) setMembers(list) })
      .catch(cause => {
        if (!active || cause instanceof SessionExpiredError) return
        setLoadFailed(true)
        setError(cause instanceof Error ? cause.message : 'Unable to load staff.')
      })
      .finally(() => { if (active) setLoading(false) })

    return () => { active = false }
  }, [path, reload])

  async function add(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy || !canOperate || loading || loadFailed || !adding || !locationIds.length) return
    setBusy(true)
    setError('')
    try {
      const member = await run('Adding team member…', 'Team member added.',
        () => post<StaffMember>(path, { email: email.trim(), roleCode: role, locationIds }))
      setMembers(current => [...current, member])
      setEmail('')
      setAdding(false)
    } catch {
      // The app-wide status popup handles the failed or ambiguous mutation.
    } finally {
      setBusy(false)
    }
  }

  async function saveLocations(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!editing || busy || !canOperate) return
    setBusy(true)
    try {
      const result = await run('Saving branch access…', 'Branch access saved.', () =>
        api<{ userId: number; locationIds: number[] }>(path + '/' + editing.userId + '/locations', {
          method: 'PUT', body: JSON.stringify({ locationIds, expectedLocationIds: editing.locationIds })
        }))
      setMembers(rows => rows.map(row => row.userId === result.userId ? { ...row, locationIds: result.locationIds } : row))
      setEditing(null)
    } catch {
      // Reload the authoritative access list after a conflicting or uncertain write.
      setEditing(null); setReload(value => value + 1)
    } finally { setBusy(false) }
  }

  function branchChoices() {
    return <fieldset className="mb-2"><legend className="form-label">Assigned branches</legend>
      {locations.map(location => <label key={location.id} className="form-check">
        <input className="form-check-input" type="checkbox" checked={locationIds.includes(location.id)} disabled={busy}
          onChange={event => setLocationIds(ids => event.target.checked ? [...ids, location.id] : ids.filter(id => id !== location.id))} />
        <span className="form-check-label">{location.name}</span>
      </label>)}
      {locationIds.length === 0 && <p className="small mb-0">No branch access.</p>}
    </fieldset>
  }

  async function remove(member: StaffMember) {
    if (busy || confirmRemove !== member.userId) return
    setBusy(true)
    setError('')
    try {
      await run('Removing team access…', 'Business access removed.',
        () => api<void>(`${path}/${member.userId}`, { method: 'DELETE' }))
      setMembers(current => current.filter(item => item.userId !== member.userId))
      setConfirmRemove(null)
    } catch {
      // Keep the row and the explicit confirmation for safe reconciliation.
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="content-section" aria-labelledby="team-heading">
      <div className="d-flex justify-content-between align-items-center gap-2 mb-3">
        <h2 id="team-heading" className="mb-0">Team Access</h2>
        {canOperate && !adding && !editing && <button type="button" className="btn btn-primary" disabled={busy || loading || loadFailed}
          onClick={() => { setEmail(''); setRole('Manager'); setLocationIds(locations.length === 1 ? [locations[0].id] : []); setConfirmRemove(null); setAdding(true) }}>Add Team Member</button>}
      </div>
      <p className="text-secondary small mb-3">
        Only existing accounts can be added. Managers and cashiers can work only in assigned branches. {cashSaleEnabled ? "Cashiers can record cash sales." : "Cash checkout is unavailable."}
      </p>
      {error && <div className="alert alert-danger" role="alert">{error}</div>}
      {!canOperate && <p role="status">Team access is read-only while the subscription is inactive.</p>}
      {canOperate && adding && <form onSubmit={event => void add(event)} className="product-form" aria-busy={busy}>
        <h3>New team member</h3>
        <div className="form-grid">
        <div>
          <label className="form-label" htmlFor="staff-email">Account email</label>
          <input id="staff-email" className="form-control" type="email" autoFocus autoComplete="off" disabled={busy}
            value={email} onChange={event => setEmail(event.target.value)}
            placeholder="person@example.com" maxLength={256} required />
        </div>
        <div>
          <label className="form-label" htmlFor="staff-role">Access level</label>
          <select id="staff-role" className="form-select" value={role} disabled={busy}
            onChange={event => setRole(event.target.value as 'Manager' | 'Cashier')}>
            <option value="Manager">Manager</option>
            <option value="Cashier">Cashier</option>
          </select>
        </div>
        </div>
        {branchChoices()}
        <div className="form-footer">
          <button type="button" className="btn btn-outline-secondary" disabled={busy} onClick={() => setAdding(false)}>Cancel</button>
          <ActionButton busy={busy} disabled={!canOperate || loading || loadFailed || !locationIds.length}>Save</ActionButton>
        </div>
      </form>}

      {editing && <form className="product-form" onSubmit={event => void saveLocations(event)} aria-busy={busy}>
        <h3>Edit branch access — {editing.email}</h3>
        {branchChoices()}
        <p className="small">Clearing every branch revokes operational branch access, not business membership.</p>
        <div className="form-footer">
          <button type="button" className="btn btn-outline-secondary" disabled={busy} onClick={() => setEditing(null)}>Cancel</button>
          <ActionButton busy={busy} disabled={!canOperate}>Save</ActionButton>
        </div>
      </form>}
      {!adding && !editing && (loading ? <p className="text-secondary" role="status">Loading team…</p>
        : loadFailed ? <button type="button" className="btn btn-outline-secondary"
            onClick={() => setReload(value => value + 1)}>Retry loading team</button>
          : members.length === 0 ? <p className="text-secondary">No team members yet.</p>
            : <div className="table-responsive">
            <table className="table table-sm align-middle mb-0">
              <thead><tr><th scope="col">Account</th><th scope="col">Role</th><th scope="col">Branches</th><th scope="col" className="text-end">Action</th></tr></thead>
              <tbody>
                {members.map(member => (
                  <tr key={member.userId}>
                    <td className="text-break">{member.email}</td>
                    <td>{member.roleCode}</td>
                    <td>{member.roleCode === 'Owner' ? 'All branches' : locations.filter(x => member.locationIds?.includes(x.id)).map(x => x.name).join(', ') || 'No branch access'}</td>
                    <td className="text-end">
                      {member.roleCode !== 'Owner' && confirmRemove !== member.userId && <button type="button" className="btn btn-outline-secondary btn-sm me-1"
                        disabled={!canOperate || busy} onClick={() => { setEditing(member); setLocationIds(member.locationIds ?? []); setConfirmRemove(null) }}
                        aria-label={`Edit branches for ${member.email}`}>Branches</button>}
                      {member.roleCode !== 'Owner' && (confirmRemove === member.userId
                        ? <span role="group" aria-label={`Confirm removal of ${member.email}`}
                          className="d-inline-flex align-items-center flex-wrap gap-2">
                            <span className="small">Remove access?</span>
                            <button type="button" className="btn btn-danger btn-sm" disabled={!canOperate || busy}
                              onClick={() => void remove(member)}>Confirm</button>
                            <button type="button" className="btn btn-outline-secondary btn-sm" disabled={busy}
                              onClick={() => setConfirmRemove(null)}>Cancel</button>
                          </span>
                        : <button type="button" className="btn btn-outline-danger btn-sm"
                            disabled={!canOperate || busy} onClick={() => setConfirmRemove(member.userId)}
                            aria-label={`Remove ${member.email}`}>Remove</button>)}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>)}
    </section>
  )
}
