import { useEffect, useRef, useState } from 'react'
import { api, post, operationKey, ApiResponseError, type RetailDashboard } from './api'
import { moneyCents } from './posMoney'
import { MasterLookup } from './LookupDialog'

interface Session {
  id: number; actorUserId: number; currencyCode: string; locationId: number; openingCash: number
  openedAtUtc: string; closedAtUtc: string | null; closingExpectedCash: number | null
  closingActualCash: number | null; variance: number | null; closingReason: string | null
  closedByUserId: number | null; closingRequestKey: string | null
}
interface RegisterPage { items: Session[]; hasMore: boolean; canClose: boolean; canMove?: boolean }
interface Summary {
  sessionId: number; currencyCode: string; openingCash: number; cashSales: number; cashRefunds: number
  netExchangeSettlement: number; creditCollections: number; cashIn: number; cashOut: number; expectedCash: number
}
interface CloseRequest { locationId: number; expectedCash: number; actualCash: number; reason: string; requestKey: string }

interface MovementRequest { locationId: number; isCashIn: boolean; amount: number; reason: string; requestKey: string }
interface Movement extends Omit<MovementRequest, 'locationId'> {
  id: number; registerSessionId: number; actorUserId: number; postedAtUtc: string
}

interface MovementHistoryPage {
  sessionId: number; currencyCode: string; page: number; hasMore: boolean
  items: Pick<Movement, 'id' | 'actorUserId' | 'isCashIn' | 'amount' | 'reason' | 'postedAtUtc'>[]
}

function CashMovementHistory({ session, base, timeZone, revision }: {
  session: Session; base: string; timeZone: string; revision: number
}) {
  const [expanded, setExpanded] = useState(false)
  const [page, setPage] = useState(1)
  const [reload, setReload] = useState(0)
  const [data, setData] = useState<MovementHistoryPage | null>(null)
  const [error, setError] = useState('')
  useEffect(() => {
    if (!expanded) return
    const controller = new AbortController()
    setData(null); setError('')
    api<MovementHistoryPage>(base + '/' + session.id + '/movements?locationId=' + session.locationId + '&page=' + page,
      { signal: controller.signal }).then(value => {
      if (controller.signal.aborted) return
      if (value.sessionId !== session.id || value.currencyCode !== session.currencyCode || value.page !== page)
        throw new Error('Cash movement history did not match the selected shift.')
      setData(value)
    }).catch(cause => {
      if (!controller.signal.aborted) setError(cause instanceof Error ? cause.message : 'Unable to load cash movements.')
    })
    return () => controller.abort()
  }, [expanded, base, session.id, session.locationId, session.currencyCode, page, reload, revision])
  return <section className="border rounded p-2 mt-3" aria-label="Cash movement history">
    <div className="d-flex flex-wrap align-items-center justify-content-between gap-2">
      <strong>Cash movement history</strong>
      <button type="button" className="btn btn-sm btn-outline-secondary" aria-expanded={expanded}
        onClick={() => setExpanded(value => !value)}>{expanded ? 'Hide cash movements' : 'View cash movements'}</button>
    </div>
    {expanded && <>
      <p className="small text-body-secondary mb-2">Manual Cash In / Cash Out only. Sales, refunds and collections are shown in the shift summary.</p>
      {error && <p role="alert" className="text-danger">{error}{' '}
        <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => setReload(n => n + 1)}>Retry history</button></p>}
      {!data && !error && <p role="status">Loading cash movements…</p>}
      {data && <>
        {data.items.length ? <div className="table-responsive"><table className="table table-sm align-middle mb-2">
          <thead><tr><th>Movement</th><th>Posted</th><th>Type</th><th className="text-end">Amount</th><th>Reason</th><th>Operator</th></tr></thead>
          <tbody>{data.items.map(item => <tr key={item.id}>
            <td>#{item.id}</td><td>{new Date(item.postedAtUtc).toLocaleString(undefined, { timeZone })}</td>
            <td>{item.isCashIn ? 'Cash In' : 'Cash Out'}</td>
            <td className="text-end text-nowrap">{item.isCashIn ? '+' : '−'}{session.currencyCode} {item.amount.toFixed(2)}</td>
            <td>{item.reason}</td><td>#{item.actorUserId}</td>
          </tr>)}</tbody></table></div> : <p className="small">No cash movements recorded on this page.</p>}
        <div className="d-flex flex-wrap gap-2 align-items-center">
          <button type="button" className="btn btn-sm btn-outline-secondary" disabled={page === 1} onClick={() => setPage(n => n - 1)}>Previous movements</button>
          <small>Page {page}</small>
          <button type="button" className="btn btn-sm btn-outline-secondary" disabled={!data.hasMore} onClick={() => setPage(n => n + 1)}>Next movements</button>
          <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => { setPage(1); setReload(n => n + 1) }}>Refresh movements</button>
        </div>
      </>}
    </>}
  </section>
}

function matchesClosing(saved: Session, session: Session, request: CloseRequest, userId: number) {
  return saved.id === session.id && saved.locationId === request.locationId &&
    saved.currencyCode === session.currencyCode && saved.actorUserId === session.actorUserId &&
    typeof saved.closedAtUtc === 'string' && Number.isFinite(Date.parse(saved.closedAtUtc)) &&
    saved.closedByUserId === userId && saved.closingRequestKey === request.requestKey &&
    saved.closingExpectedCash === request.expectedCash && saved.closingActualCash === request.actualCash &&
    saved.closingReason === request.reason
}

function ClosingDetail({ session, base, canClose, canMove, timeZone, userId, businessId, onClosed, onBack }: {
  session: Session; base: string; canClose: boolean; canMove: boolean; timeZone: string; userId: number; businessId: number
  onClosed: () => void; onBack: () => void
}) {
  const storageKey = 'cash-register-closing:' + userId + ':' + businessId + ':' + session.id
  const movementKey = 'cash-register-movement:' + userId + ':' + businessId + ':' + session.id
  const [movement, setMovement] = useState<MovementRequest | null>(null)
  const [movementType, setMovementType] = useState<'in' | 'out' | null>(null)
  const [movementAmount, setMovementAmount] = useState('')
  const [movementReason, setMovementReason] = useState('')
  const [movementError, setMovementError] = useState('')
  const [movementNotice, setMovementNotice] = useState('')
  const [movementStorageReady, setMovementStorageReady] = useState(false)
  const [summary, setSummary] = useState<Summary | null>(null)
  const [actual, setActual] = useState('')
  const [reason, setReason] = useState('')
  const [confirmed, setConfirmed] = useState(false)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [pending, setPending] = useState<CloseRequest | null>(null)
  const [recount, setRecount] = useState(false)
  const [storageReady, setStorageReady] = useState(false)
  const [storageError, setStorageError] = useState('')
  const [recovered, setRecovered] = useState(false)
  const lock = useRef(false)
  useEffect(() => {
    const controller = new AbortController()
    setSummary(null); setConfirmed(false); setError('')
    api<Summary>(base + '/' + session.id + '/summary?locationId=' + session.locationId, { signal: controller.signal })
      .then(value => {
        if (controller.signal.aborted) return
        if (value.sessionId !== session.id || value.currencyCode !== session.currencyCode)
          throw new Error('Register summary did not match the selected shift.')
        setSummary(value)
      })
      .catch(cause => { if (!controller.signal.aborted) setError(cause instanceof Error ? cause.message : 'Unable to reconcile register.') })
    return () => controller.abort()
  }, [base, session.id, session.locationId, session.currencyCode, reload])
  useEffect(() => {
    try {
      const raw = sessionStorage.getItem(storageKey)
      if (raw) {
        const saved = JSON.parse(raw) as CloseRequest
        if (!saved || saved.locationId !== session.locationId ||
          typeof saved.requestKey !== 'string' || !/^[0-9a-f]{32}$/.test(saved.requestKey) ||
          typeof saved.expectedCash !== 'number' || !Number.isFinite(moneyCents(Math.abs(saved.expectedCash))) ||
          typeof saved.actualCash !== 'number' || !Number.isFinite(moneyCents(saved.actualCash)) ||
          typeof saved.reason !== 'string' || saved.reason.length > 200 ||
          (saved.actualCash !== saved.expectedCash && saved.reason.trim().length < 5))
          throw new Error('Invalid saved register closing.')
        if (session.closedAtUtc) {
          if (!matchesClosing(session, session, saved, userId)) {
            setStorageError('This shift was closed with different details. Review the recorded closing; the saved request has not been cleared.')
            return
          }
          sessionStorage.removeItem(storageKey)
          setRecovered(true)
        } else {
          setPending(saved)
          setActual(String(saved.actualCash))
          setReason(saved.reason)
        }
      }
      setStorageReady(true)
    } catch {
      setStorageError('Closing recovery storage is unavailable. Review shift history before attempting another closing.')
    }
  }, [storageKey, session, userId])
  useEffect(() => {
    try {
      const raw = sessionStorage.getItem(movementKey)
      if (raw) {
        const saved = JSON.parse(raw) as MovementRequest
        if (!saved || saved.locationId !== session.locationId ||
          typeof saved.requestKey !== 'string' || !/^[0-9a-f]{32}$/.test(saved.requestKey) ||
          typeof saved.isCashIn !== 'boolean' || typeof saved.amount !== 'number' ||
          !Number.isFinite(moneyCents(saved.amount)) || saved.amount <= 0 ||
          typeof saved.reason !== 'string' || saved.reason.trim().length < 5 || saved.reason.length > 200)
          throw new Error('Invalid saved cash movement.')
        setMovement(saved)
        setMovementType(saved.isCashIn ? 'in' : 'out')
        setMovementAmount(String(saved.amount))
        setMovementReason(saved.reason)
      }
      setMovementStorageReady(true)
    } catch {
      setMovementError('Cash movement recovery storage is unavailable. Reconcile the shift before posting.')
    }
  }, [movementKey, session.locationId])
  const movementCents = moneyCents(movementAmount)
  const movementValid = movementType !== null && Number.isFinite(movementCents) && movementCents > 0 &&
    movementReason.trim().length >= 5 && movementReason.trim().length <= 200
  async function recordMovement() {
    if (lock.current || !movementStorageReady || !summary || !storageReady || storageError || pending ||
      (!movement && (!canMove || session.closedAtUtc || !movementValid))) return
    const request = movement ?? { locationId: session.locationId, isCashIn: movementType === 'in',
      amount: movementCents / 100, reason: movementReason.trim(), requestKey: operationKey() }
    lock.current = true; setBusy(true); setMovementError(''); setMovementNotice('')
    try {
      sessionStorage.setItem(movementKey, JSON.stringify(request))
      setMovement(request)
      const saved = await post<Movement>(base + '/' + session.id + '/movements', request)
      if (!Number.isSafeInteger(saved.id) || saved.id <= 0 || saved.registerSessionId !== session.id ||
        saved.actorUserId !== userId || saved.requestKey !== request.requestKey ||
        saved.isCashIn !== request.isCashIn || saved.amount !== request.amount || saved.reason !== request.reason ||
        typeof saved.postedAtUtc !== 'string' || !Number.isFinite(Date.parse(saved.postedAtUtc)))
        throw new Error('Cash movement confirmation did not match.')
      sessionStorage.removeItem(movementKey)
      setMovement(null); setMovementType(null); setMovementAmount(''); setMovementReason('')
      setActual(''); setReason(''); setConfirmed(false); setRecount(false)
      setMovementNotice('Cash movement #' + saved.id + ' verified. Review the refreshed balance.')
      setReload(n => n + 1)
    } catch (cause) {
      setMovementError((cause instanceof Error ? cause.message : 'Unable to verify cash movement.') +
        ' Reconcile the original request before recording another movement.')
    } finally { lock.current = false; setBusy(false) }
  }
  const cents = moneyCents(actual)
  const variance = summary && Number.isFinite(cents) ? cents / 100 - summary.expectedCash : null
  const valid = summary && Number.isFinite(cents) && Number.isSafeInteger(Math.round(summary.expectedCash * 100)) &&
    (Math.round((variance ?? 0) * 100) === 0 || reason.trim().length >= 5) && confirmed
  const money = (n: number) => session.currencyCode + ' ' + n.toFixed(2)
  async function close() {
    if (lock.current || !canClose || !storageReady || storageError || !movementStorageReady || movement || session.closedAtUtc || (!pending && !valid) || !summary) return
    const request = pending ?? { locationId: session.locationId, expectedCash: summary.expectedCash,
      actualCash: cents / 100, reason: reason.trim(), requestKey: operationKey() }
    lock.current = true; setBusy(true); setError(''); setRecount(false)
    try {
      // Never send an unpersisted financial request, even when storage is unavailable.
      sessionStorage.setItem(storageKey, JSON.stringify(request))
    } catch {
      setStorageError('Closing not sent. Browser recovery storage is unavailable.')
      lock.current = false; setBusy(false)
      return
    }
    setPending(request)
    try {
      const saved = await post<Session>(base + '/' + session.id + '/close', request)
      if (!matchesClosing(saved, session, request, userId)) throw new Error('Closing confirmation did not match.')
      sessionStorage.removeItem(storageKey)
      onClosed()
    } catch (cause) {
      if (cause instanceof ApiResponseError && cause.code === 'REGISTER_BALANCE_CHANGED') {
        // A definite server rejection of this request permits a fresh count. Unknown writes still use the original key.
        try {
          sessionStorage.removeItem(storageKey)
          setPending(null); setConfirmed(false); setActual(''); setReason('')
          setReload(n => n + 1)
          setRecount(true)
        } catch {
          setStorageError('Unable to clear the rejected closing request. Restore recovery storage before recounting.')
        }
      } else {
        setError((cause instanceof Error ? cause.message : 'Unable to verify closing.') + ' Check register history before counting or recording again.')
      }
    } finally { lock.current = false; setBusy(false) }
  }
  return <section aria-label="Register closing details">
    <div className="d-flex justify-content-between align-items-center mb-2">
      <h4 className="h6 mb-0">Shift #{session.id} · Operator #{session.actorUserId}</h4>
      <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy} onClick={onBack}>Back to shifts</button>
    </div>
    <p className="small">Opened {new Date(session.openedAtUtc).toLocaleString(undefined, { timeZone })}</p>
    {session.closedAtUtc && <div className="border rounded p-2 mb-2">
      <strong>Closed {new Date(session.closedAtUtc).toLocaleString(undefined, { timeZone })}</strong>
      {session.closingActualCash !== null && session.closingExpectedCash !== null && session.variance !== null
        ? <p className="mb-0">Expected {money(session.closingExpectedCash)} · Counted {money(session.closingActualCash)} · Variance {money(session.variance)}<br />Closed by #{session.closedByUserId} · {session.closingReason || 'Balanced'}</p>
        : <p>Historical closure has no counted-cash snapshot.</p>}
    </div>}
    {storageError && <p role="alert" className="text-danger">{storageError}</p>}
    {recovered && <p role="status" className="text-success">Saved closing verified in shift history.</p>}
    {error && <p role="alert" className="text-danger">{error}</p>}
    {recount && <p role="status">Cash changed before closing. Review the refreshed summary and recount.</p>}
    {!summary && !error && <p role="status">Reconciling posted cash…</p>}
    {!summary && error && <button className="btn btn-sm btn-outline-secondary" onClick={() => setReload(n => n + 1)}>Retry summary</button>}
    {summary && <>
      <div className="table-responsive"><table className="table table-sm">
        <tbody>{([
          ['Opening cash', summary.openingCash], ['Cash sales', summary.cashSales],
          ['Cash refunds', -summary.cashRefunds], ['Net exchange settlement', summary.netExchangeSettlement],
          ['Credit collections', summary.creditCollections], ['Cash in', summary.cashIn],
          ['Cash out', -summary.cashOut], ['Expected cash', summary.expectedCash]
        ] as const).map(([label, amount]) => <tr key={label}><th scope="row">{label}</th><td className="text-end">{money(amount)}</td></tr>)}</tbody>
      </table></div>
      {movementError && <p role="alert" className="text-danger">{movementError}</p>}
      {movementNotice && <p role="status" className="text-success">{movementNotice}</p>}
      {(movement || (canMove && !session.closedAtUtc)) && <div className="border rounded p-2 mb-3">
        <div className="d-flex flex-wrap align-items-center gap-2">
          <strong>Cash movements</strong>
          <button type="button" className="btn btn-sm btn-outline-primary" disabled={busy || !!movement || !!pending || !storageReady || !!storageError || !movementStorageReady}
            onClick={() => { setMovementType('in'); setMovementAmount(''); setMovementReason(''); setMovementNotice('') }}>Cash In</button>
          <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy || !!movement || !!pending || !storageReady || !!storageError || !movementStorageReady}
            onClick={() => { setMovementType('out'); setMovementAmount(''); setMovementReason(''); setMovementNotice('') }}>Cash Out</button>
        </div>
        {movementType && <form className="mt-2" aria-label="Cash movement entry" onSubmit={event => { event.preventDefault(); void recordMovement() }}>
          <fieldset disabled={busy || !!movement || !!pending || !movementStorageReady}>
            <div className="row g-2">
              <div className="col-12 col-sm-4"><label className="form-label" htmlFor="register-movement-amount">{movementType === 'in' ? 'Cash In amount' : 'Cash Out amount'} ({session.currencyCode})</label>
                <input id="register-movement-amount" className="form-control" inputMode="decimal" required value={movementAmount} onChange={event => setMovementAmount(event.target.value)} /></div>
              <div className="col-12 col-sm-8"><label className="form-label" htmlFor="register-movement-reason">Cash movement reason</label>
                <input id="register-movement-reason" className="form-control" required maxLength={200} value={movementReason} onChange={event => setMovementReason(event.target.value)} /></div>
            </div>
          </fieldset>
          {movement && <p role="status" className="small mt-2">Pending cash movement. Retry the original record; do not move cash again.</p>}
          <div className="d-flex flex-wrap gap-2 mt-2">
            <button type="submit" className="btn btn-sm btn-primary" disabled={busy || !!pending || !storageReady || !!storageError || !movementStorageReady ||
              (!movement && (!canMove || !!session.closedAtUtc || !movementValid))}>{movement ? 'Retry same cash movement' : 'Record cash movement'}</button>
            {!movement && <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy} onClick={() => setMovementType(null)}>Cancel</button>}
          </div>
        </form>}
      </div>}
      {!session.closedAtUtc && (canClose ? <form onSubmit={event => { event.preventDefault(); void close() }}>
        <fieldset disabled={busy || !!pending || !!movement || !movementStorageReady || !storageReady || !!storageError}>
          <label className="form-label" htmlFor="register-actual">Actual counted cash</label>
          <input id="register-actual" className="form-control mb-2" required type="number" min="0" step="0.01"
            value={actual} onChange={event => { setActual(event.target.value); setConfirmed(false) }} />
          {variance !== null && <p role="status">Cash variance: <strong>{money(variance)}</strong> ({variance < -0.005 ? 'Shortage' : variance > 0.005 ? 'Excess' : 'Balanced'})</p>}
          <label className="form-label" htmlFor="register-reason">Variance reason (required for differences)</label>
          <input id="register-reason" className="form-control mb-2" maxLength={200} value={reason}
            onChange={event => { setReason(event.target.value); setConfirmed(false) }} />
          <label className="form-check mb-2"><input type="checkbox" className="form-check-input" checked={confirmed}
            onChange={event => setConfirmed(event.target.checked)} />I counted this shift's cash and confirm closing.</label>
        </fieldset>
        {pending && <p role="status">Unresolved closing request. Retry the same record or open shift history.</p>}
        <button className="btn btn-primary" type="submit" disabled={busy || !!movement || !movementStorageReady || !storageReady || !!storageError || (!pending && !valid)}>
          {busy ? 'Closing…' : pending ? 'Retry same closing' : 'Close shift'}
        </button>
      </form> : <p>Register closing is unavailable: check subscription, release state or maintenance.</p>)}
    </>}
    <CashMovementHistory session={session} base={base} timeZone={timeZone} revision={reload} />
  </section>
}

export default function BusinessRegisterClosing({ dashboard, userId }: { dashboard: RetailDashboard; userId: number }) {
  const { business, locations } = dashboard
  const [locationId, setLocationId] = useState(locations[0]?.id ?? 0)
  const [openOnly, setOpenOnly] = useState(true)
  const [page, setPage] = useState(1)
  const [reload, setReload] = useState(0)
  const [data, setData] = useState<RegisterPage | null>(null)
  const [selected, setSelected] = useState<Session | null>(null)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const base = '/businesses/' + business.id + '/cash-register'
  useEffect(() => {
    if (!locationId) return
    const controller = new AbortController()
    setData(null); setError('')
    api<RegisterPage>(base + '?locationId=' + locationId + '&openOnly=' + openOnly + '&page=' + page, { signal: controller.signal })
      .then(value => { if (!controller.signal.aborted) setData(value) })
      .catch(cause => { if (!controller.signal.aborted) setError(cause instanceof Error ? cause.message : 'Unable to load registers.') })
    return () => controller.abort()
  }, [base, locationId, openOnly, page, reload])
  function refresh() { setSelected(null); setReload(n => n + 1) }
  if (selected && data) return <ClosingDetail key={selected.id} session={selected} base={base} canClose={data.canClose} canMove={data.canMove === true}
    timeZone={business.timeZoneId} userId={userId} businessId={business.id} onBack={refresh} onClosed={() => { setNotice('Shift #' + selected.id + ' closed successfully.'); setOpenOnly(false); setPage(1); refresh() }} />
  return <>
    <div className="d-flex flex-wrap align-items-end gap-2 mb-3">
      <div><label className="form-label" htmlFor="closing-location">Location</label>
        <MasterLookup id="closing-location" title="Select register location" value={locationId}
          emptyLabel="Select location" options={locations} onChange={id => { setLocationId(id); setPage(1); setNotice('') }} /></div>
      <label className="form-label mb-0">Shifts<select aria-label="Shifts" className="form-select" value={openOnly ? 'open' : 'all'}
        onChange={event => { setOpenOnly(event.target.value === 'open'); setPage(1) }}>
        <option value="open">Open shifts</option><option value="all">All shifts / history</option></select></label>
      <button type="button" className="btn btn-outline-secondary" onClick={refresh}>Refresh</button>
    </div>
    {notice && <p role="status" className="text-success">{notice}</p>}
    {error && <p role="alert" className="text-danger">{error}</p>}
    {!data && !error && locationId > 0 && <p role="status">Loading registers…</p>}
    {!locationId && <p>Choose a location.</p>}
    {data && <>
      <div className="table-responsive"><table className="table table-sm">
        <thead><tr><th>Shift / operator</th><th>Opened</th><th>Status</th><th>Variance</th><th>Action</th></tr></thead>
        <tbody>{data.items.map(session => <tr key={session.id}>
          <td>#{session.id} / #{session.actorUserId}</td>
          <td>{new Date(session.openedAtUtc).toLocaleString(undefined, { timeZone: business.timeZoneId })}</td>
          <td>{session.closedAtUtc ? 'Closed' : 'Open'}</td>
          <td>{session.variance == null ? '—' : session.currencyCode + ' ' + session.variance.toFixed(2)}</td>
          <td><button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => setSelected(session)}>
            {session.closedAtUtc ? 'View closing' : 'Review shift'}</button></td>
        </tr>)}</tbody>
      </table></div>
      {!data.items.length && <p>No matching shifts.</p>}
      <div className="d-flex gap-2"><button className="btn btn-sm btn-outline-secondary" disabled={page === 1} onClick={() => setPage(n => n - 1)}>Previous</button>
        <button className="btn btn-sm btn-outline-secondary" disabled={!data.hasMore} onClick={() => setPage(n => n + 1)}>Next</button></div>
    </>}
  </>
}
