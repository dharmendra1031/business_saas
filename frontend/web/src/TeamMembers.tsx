import { useEffect, useState, type FormEvent } from 'react'
import { api, post, SessionExpiredError, type StaffMember } from './api'
import { ActionButton, useActionFeedback } from './ActionFeedback'
import { useLocalization } from './Localization'
import { ChevronDown, Plus } from 'lucide-react'

export default function TeamMembers({ businessId, canOperate, cashSaleEnabled, locations }: { businessId: number; canOperate: boolean; cashSaleEnabled: boolean; locations: { id: number; name: string }[] }) {
  const { run } = useActionFeedback()
  const { t } = useLocalization()
  const [expandedId, setExpandedId] = useState<number | null>(null)
  const [members, setMembers] = useState<StaffMember[]>([])
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [passwordConfirm, setPasswordConfirm] = useState('')
  const [resetting, setResetting] = useState<StaffMember | null>(null)
  const [reason, setReason] = useState('')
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
    setExpandedId(null)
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
    if (busy || !canOperate || loading || loadFailed || !adding || !locationIds.length || password.length < 12 || password !== passwordConfirm) return
    setBusy(true)
    setError('')
    try {
      const member = await run('Adding team member…', 'Team member added.',
        () => post<StaffMember>(path, { email: email.trim(), password, roleCode: role, locationIds }))
      setMembers(current => [...current, member])
      setEmail('')
      setPassword(''); setPasswordConfirm('')
      setAdding(false)
    } catch {
      // Reconcile possible committed account creation before a retry.
      setAdding(false); setPassword(''); setPasswordConfirm(''); setReload(value => value + 1)
    } finally {
      setBusy(false)
    }
  }

  async function resetPassword(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!resetting || busy || !canOperate || password.length < 12 ||
        password !== passwordConfirm || reason.trim().length < 10) return
    setBusy(true)
    try {
      await run('Resetting password…', 'Password reset. Previous sessions signed out.', () =>
        post<void>(path + '/' + resetting.userId + '/reset-password', { password, reason: reason.trim() }))
      setResetting(null)
      setExpandedId(null)
    } catch {
      // Do not retain passwords after uncertain requests.
      setResetting(null)
    } finally { setPassword(''); setPasswordConfirm(''); setReason(''); setBusy(false) }
  }

  async function changeStatus(member: StaffMember) {
    if (busy || !canOperate || member.roleCode === 'Owner') return
    const active = member.isActive !== false
    if (!window.confirm(active ? 'Deactivate this account and sign out its sessions?' : 'Activate this account?')) return
    setBusy(true)
    try {
      await run('Updating account status…', 'Account status updated.', () =>
        api<void>(path + '/' + member.userId + '/status', {
          method: 'PUT', body: JSON.stringify({ isActive: !active, expectedIsActive: active })
        }))
    } catch {
      // Reload authoritative state even after ambiguous responses.
    } finally { setReload(value => value + 1); setBusy(false) }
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
    if (adding && locations.length === 1) return <div className="staff-single-branch"><span>{t('staff.branches')}</span><strong>{locations[0].name}</strong></div>
    return <fieldset className="staff-branch-choices mb-2"><legend className="form-label">{t('staff.branches')}</legend>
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
    <section className="content-section staff-workspace" aria-labelledby="team-heading">
      <div className="staff-workspace-heading">
        <h2 id="team-heading" className="mb-0">Team Access</h2>
        {canOperate && !adding && !editing && !resetting && <button type="button" className="btn btn-primary" disabled={busy || loading || loadFailed}
          onClick={() => { setEmail(''); setPassword(''); setPasswordConfirm(''); setRole('Manager'); setLocationIds(locations.length === 1 ? [locations[0].id] : []); setConfirmRemove(null); setAdding(true) }}><Plus size={17} aria-hidden="true" /> {t('staff.add')}</button>}
      </div>
      <p className="text-secondary small mb-3">
        {t('staff.intro')} {!cashSaleEnabled && t('staff.cashUnavailable')}
      </p>
      {error && <div className="alert alert-danger" role="alert">{error}</div>}
      {!canOperate && <p role="status">Team access is read-only while the subscription is inactive.</p>}
      {canOperate && adding && <form onSubmit={event => void add(event)} className="product-form" aria-busy={busy}>
        <h3>New team member</h3>
        <div className="form-grid">
        <div>
          <label className="form-label" htmlFor="staff-email">{t('staff.login')}</label>
          <input id="staff-email" className="form-control" type="email" autoFocus autoComplete="off" disabled={busy}
            value={email} onChange={event => setEmail(event.target.value)}
            placeholder="person@example.com" maxLength={256} required />
        </div>
        <div>
          <label className="form-label" htmlFor="staff-password">Password</label>
          <input id="staff-password" type="password" className="form-control" autoComplete="new-password"
            minLength={12} maxLength={128} required disabled={busy} value={password}
            onChange={event => setPassword(event.target.value)} />
        </div>
        <div>
          <label className="form-label" htmlFor="staff-password-confirm">Confirm password</label>
          <input id="staff-password-confirm" type="password" className="form-control" autoComplete="new-password"
            minLength={12} maxLength={128} required disabled={busy} value={passwordConfirm}
            onChange={event => setPasswordConfirm(event.target.value)} />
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
        <p className="staff-form-hint">{t('staff.passwordHint')}</p>
        {passwordConfirm && password !== passwordConfirm && <p className="small text-danger" role="status">{t('staff.mismatch')}</p>}
        {branchChoices()}
        <div className="form-footer">
          <button type="button" className="btn btn-outline-secondary" disabled={busy} onClick={() => { setAdding(false); setPassword(''); setPasswordConfirm('') }}>Cancel</button>
          <ActionButton busy={busy} disabled={!canOperate || loading || loadFailed || !locationIds.length || password.length < 12 || password !== passwordConfirm}>Save</ActionButton>
        </div>
      </form>}

      {resetting && <form className="product-form" onSubmit={event => void resetPassword(event)} aria-busy={busy}>
        <h3>Reset password — {resetting.email}</h3>
        <p>Existing sessions will be signed out. Share the new password privately.</p>
        <div className="form-grid">
          <div><label className="form-label" htmlFor="reset-staff-password">New password</label>
            <input id="reset-staff-password" type="password" className="form-control" autoComplete="new-password" required
              minLength={12} maxLength={128} disabled={busy} value={password} onChange={e => setPassword(e.target.value)} /></div>
          <div><label className="form-label" htmlFor="reset-staff-confirm">Confirm password</label>
            <input id="reset-staff-confirm" type="password" className="form-control" autoComplete="new-password" required
              minLength={12} maxLength={128} disabled={busy} value={passwordConfirm} onChange={e => setPasswordConfirm(e.target.value)} /></div>
          <div><label className="form-label" htmlFor="reset-staff-reason">Reason</label>
            <input id="reset-staff-reason" className="form-control" minLength={10} maxLength={200} required disabled={busy}
              value={reason} onChange={e => setReason(e.target.value)} /></div>
        </div>
        <div className="form-footer"><button type="button" className="btn btn-outline-secondary" disabled={busy}
          onClick={() => { setResetting(null); setPassword(''); setPasswordConfirm(''); setReason('') }}>Cancel</button>
          <ActionButton busy={busy} disabled={!canOperate || password.length < 12 || password !== passwordConfirm || reason.trim().length < 10}>Reset password</ActionButton>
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
      {!adding && !editing && !resetting && (loading ? <p className="text-secondary" role="status">Loading team…</p>
        : loadFailed ? <button type="button" className="btn btn-outline-secondary"
            onClick={() => setReload(value => value + 1)}>Retry loading team</button>
          : members.length === 0 ? <p className="text-secondary">No team members yet.</p>
            : <div className="table-responsive">
            <table className="table table-sm align-middle mb-0 staff-table">
              <thead><tr><th scope="col">Account</th><th scope="col" className="staff-desktop-meta">Role</th><th scope="col">Status</th><th scope="col" className="staff-desktop-meta">Branches</th><th scope="col" className="text-end">Action</th></tr></thead>
              <tbody>
                {members.map(member => (
                  <tr key={member.userId}>
                    <td className="text-break"><strong>{member.email}</strong>
                      <small className="staff-mobile-meta">{member.roleCode} · {member.roleCode === 'Owner' ? 'All branches' : locations.filter(x => member.locationIds?.includes(x.id)).map(x => x.name).join(', ') || 'No branch access'}</small>
                    </td>
                    <td className="staff-desktop-meta">{member.roleCode}</td>
                    <td><span className={'staff-status ' + (member.isActive === false ? 'is-inactive' : 'is-active')}>{member.isActive === false ? t('staff.inactive') : t('staff.active')}</span></td>
                    <td className="staff-desktop-meta">{member.roleCode === 'Owner' ? 'All branches' : locations.filter(x => member.locationIds?.includes(x.id)).map(x => x.name).join(', ') || 'No branch access'}</td>
                    <td className="text-end">
                      {member.roleCode !== 'Owner' && <button type="button" className="btn btn-outline-secondary btn-sm staff-manage"
                        disabled={!canOperate || busy} aria-expanded={expandedId === member.userId}
                        onClick={() => { setExpandedId(id => id === member.userId ? null : member.userId); setConfirmRemove(null) }}>
                        {t('staff.manage')} <ChevronDown size={14} aria-hidden="true" />
                      </button>}
                      {member.roleCode !== 'Owner' && expandedId === member.userId && <div className="staff-row-actions">
                      <>
                        <button type="button" className="btn btn-outline-secondary btn-sm me-1" disabled={!canOperate || busy}
                          onClick={() => { setResetting(member); setPassword(''); setPasswordConfirm(''); setReason(''); setConfirmRemove(null) }}>Reset password</button>
                        <button type="button" className="btn btn-outline-secondary btn-sm me-1" disabled={!canOperate || busy}
                          onClick={() => void changeStatus(member)}>{member.isActive === false ? 'Activate' : 'Deactivate'}</button>
                      </>}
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
                      </div>}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>)}
    </section>
  )
}
