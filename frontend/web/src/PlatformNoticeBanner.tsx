import { useEffect, useState } from 'react'
import { api } from './api'

type ActiveNotice = { id: number; level: string; title: string; message: string; endUtc: string }
type Availability = { serverTimeUtc: string; maintenance: {
  id: number; mode: string; title: string; message: string; endUtc: string
} | null; announcements: ActiveNotice[] }
type Snapshot = { value: Availability; receivedAt: number; serverTime: number }

// All notice content is server-provided plain text; never insert HTML.
export default function PlatformNoticeBanner() {
  const [snapshot, setSnapshot] = useState<Snapshot | null>(null)
  const [hidden, setHidden] = useState<string[]>([])
  const [clock, setClock] = useState(0)
  useEffect(() => {
    let active = true
    let inFlight = false
    let lastRequest = -Infinity
    async function refresh() {
      if (inFlight || performance.now() - lastRequest < 60_000) return
      inFlight = true
      lastRequest = performance.now()
      try {
        const value = await api<Availability>('/public/platform-availability')
        const receivedAt = performance.now()
        const serverTime = Date.parse(value.serverTimeUtc)
        if (active) {
          setSnapshot(Number.isFinite(serverTime) ? { value, receivedAt, serverTime } : null)
          setClock(receivedAt)
        }
      } catch {
        // Keep the last successful snapshot, but still expire its notices locally.
      } finally { inFlight = false }
    }
    function onVisible() {
      if (document.visibilityState === 'visible') {
        setClock(performance.now())
        void refresh()
      }
    }
    void refresh()
    document.addEventListener('visibilitychange', onVisible)
    return () => {
      active = false
      document.removeEventListener('visibilitychange', onVisible)
    }
  }, [])

  // Use the last server clock plus elapsed monotonic time, not the device's
  // wall clock. One local timer at the next expiry; no network polling.
  const now = snapshot ? snapshot.serverTime + Math.max(0, clock - snapshot.receivedAt) : 0
  useEffect(() => {
    if (!snapshot) return
    const current = snapshot.serverTime + Math.max(0, performance.now() - snapshot.receivedAt)
    const ends = [snapshot.value.maintenance?.endUtc, ...snapshot.value.announcements.map(x => x.endUtc)]
      .map(value => Date.parse(value ?? '')).filter(value => value > now)
    if (!ends.length) return
    const timer = window.setTimeout(() => setClock(performance.now()),
      Math.max(1, Math.min(...ends) - current + 1))
    return () => window.clearTimeout(timer)
  }, [snapshot, now])

  if (!snapshot) return null
  const data = snapshot.value
  const notices = [
    ...(data.maintenance ? [{
      key: 'maintenance-' + data.maintenance.id,
      level: data.maintenance.mode === 'NoticeOnly' ? 'Information' : 'Warning',
      title: data.maintenance.title, message: data.maintenance.message, endUtc: data.maintenance.endUtc
    }] : []),
    ...data.announcements.map(x => ({
      key: 'announcement-' + x.id, level: x.level, title: x.title, message: x.message, endUtc: x.endUtc
    }))
  ].filter(x => Date.parse(x.endUtc) > now && !hidden.includes(x.key))

  return <div className="platform-public-notices" aria-label="Platform notices">
    {notices.map(x => <div key={x.key} role="status"
      className={`platform-public-notice level-${x.level.toLowerCase()}`}>
      <span><strong>{x.title}</strong> {x.message}</span>
      <button type="button" aria-label={`Dismiss ${x.title}`}
        onClick={() => setHidden(current => [...current, x.key])}>Dismiss</button>
    </div>)}
  </div>
}
