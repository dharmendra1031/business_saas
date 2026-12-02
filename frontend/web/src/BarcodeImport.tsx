import { useEffect, useRef, useState, type FormEvent } from 'react'
import { post } from './api'
import { moneyCents } from './posMoney'
import type { CatalogueItem } from './StarterCatalogue'

type Input = { barcode: string; price: string }
type Match = { index: number; barcode: string; status: string; product: CatalogueItem | null }
type Preview = Match & { price: string }
const matchLimit = 50
const fileLimit = 5000
const previewPageSize = 50
const labels: Record<string, string> = {
  invalid: 'Invalid GTIN', duplicate: 'Duplicate barcode', 'not-found': 'Not in global catalogue',
  inactive: 'Inactive catalogue product', 'already-adopted': 'Already in My Products', matched: 'Matched'
}

// Strict two-column CSV; supports Excel's quoted fields, escaped quotes and CRLF.
function parseCsv(text: string): Input[] {
  const records: string[][] = []
  let row: string[] = [], field = '', quoted = false, closed = false
  const pushField = () => { row.push(field.trim()); field = ''; closed = false }
  const pushRow = () => { pushField(); if (row.some(Boolean)) records.push(row); row = [] }
  const source = text.replace(/^\uFEFF/, '')
  for (let i = 0; i < source.length; i++) {
    const ch = source[i]
    if (quoted) {
      if (ch === '"' && source[i + 1] === '"') { field += '"'; i++ }
      else if (ch === '"') { quoted = false; closed = true }
      else field += ch
    } else if (ch === ',') pushField()
    else if (ch === '\n' || ch === '\r') {
      if (ch === '\r' && source[i + 1] === '\n') i++
      pushRow()
    } else if (ch === '"' && field === '' && !closed) quoted = true
    else if (closed || ch === '"') throw new Error('Invalid CSV quoting.')
    else field += ch
  }
  if (quoted) throw new Error('Unclosed CSV quote.')
  if (field || row.length || closed) pushRow()
  const header = records.shift()?.map(value => value.toLowerCase())
  if (header?.length !== 2 || header[0] !== 'barcode' || header[1] !== 'sellingprice')
    throw new Error('Use CSV headers Barcode,SellingPrice.')
  if (!records.length || records.length > fileLimit) throw new Error('Import 1–5,000 rows per file.')
  return records.map((values, i) => {
    if (values.length !== 2 || !values[0] || values[0].length > 32 ||
        (values[1] !== '' && (!/^\d+(?:\.\d{1,2})?$/.test(values[1]) || !(moneyCents(values[1]) >= 0 && moneyCents(values[1]) <= 999999999999))))
      throw new Error('Invalid barcode or selling price at CSV row ' + (i + 2) + '.')
    return { barcode: values[0], price: values[1] }
  })
}

export default function BarcodeImport({ base, selected, remaining, disabled, onAdd }: {
  base: string; selected: ReadonlySet<number>; remaining: number; disabled: boolean;
  onAdd: (rows: { product: CatalogueItem; price: string }[]) => void
}) {
  const [barcode, setBarcode] = useState('')
  const [preview, setPreview] = useState<Preview[]>([])
  const [previewPage, setPreviewPage] = useState(0)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState('')
  const lock = useRef(false)
  const input = useRef<HTMLInputElement>(null)
  const mounted = useRef(true)
  useEffect(() => { mounted.current = true; return () => { mounted.current = false } }, [])
  async function match(rows: Input[]) {
    const response = await post<{ items: Match[] }>(base + '/global-products/match-barcodes', { barcodes: rows.map(row => row.barcode) })
    return response.items.map(item => ({ ...item, price: rows[item.index].price }))
  }
  async function scan(event: FormEvent) {
    event.preventDefault()
    if (lock.current || disabled || !barcode.trim() || remaining <= 0 || preview.length) return
    lock.current = true; setBusy(true); setMessage('')
    try {
      const [item] = await match([{ barcode: barcode.trim(), price: '' }])
      if (!mounted.current) return
      if (item.product && !selected.has(item.product.id)) { onAdd([{ product: item.product, price: '' }]); setMessage(item.product.name + ' selected.') }
      else setMessage(item.product ? 'Already selected.' : labels[item.status] ?? 'Unable to match barcode.')
      setBarcode('')
    } catch (cause) { setMessage(cause instanceof Error ? cause.message : 'Barcode lookup failed.') }
    finally {
      lock.current = false; setBusy(false)
      requestAnimationFrame(() => {
        // Keep continuous scanning, but do not steal focus from a price field
        // or CSV chooser that the operator has already moved to.
        const field = input.current
        const active = document.activeElement
        if (field && mounted.current && (active === field || active === document.body ||
            active?.parentElement === field.parentElement)) field.focus()
      })
    }
  }
  async function load(file: File) {
    if (lock.current || disabled) return
    lock.current = true; setBusy(true); setMessage(''); setPreview([])
    try {
      if (file.size > 1024 * 1024) throw new Error('CSV file must be 1 MB or smaller.')
      const rows = parseCsv(await file.text())
      const matches: Preview[] = []
      const seen = new Set<number>()
      for (let offset = 0; offset < rows.length; offset += matchLimit) {
        if (!mounted.current) return
        setMessage('Matching rows ' + (offset + 1) + '–' + Math.min(offset + matchLimit, rows.length) + ' of ' + rows.length)
        const batch = await match(rows.slice(offset, offset + matchLimit))
        for (const item of batch) {
          if (item.product && seen.has(item.product.id)) matches.push({ ...item, index: offset + item.index, status: 'duplicate', product: null })
          else {
            if (item.product) seen.add(item.product.id)
            matches.push({ ...item, index: offset + item.index })
          }
        }
      }
      if (mounted.current) { setPreview(matches); setPreviewPage(0); setMessage('') }
    } catch (cause) { setMessage(cause instanceof Error ? cause.message : 'Unable to read CSV.') }
    finally { lock.current = false; setBusy(false) }
  }
  const available = preview.filter(item => item.product && !selected.has(item.product.id))
  return <div>
    <form className="d-flex gap-2 mb-2" onSubmit={event => void scan(event)}>
      <input ref={input} className="form-control" inputMode="numeric" aria-label="Scan barcode" placeholder="Scan barcode + Enter"
        maxLength={14} value={barcode} readOnly={busy} disabled={disabled || remaining <= 0 || preview.length > 0}
        onChange={event => setBarcode(event.target.value)}/>
      <button type="submit" className="btn btn-outline-primary" disabled={disabled || busy || remaining <= 0 || !barcode.trim() || preview.length > 0}>Scan</button>
    </form>
    <p className="small">Keyboard-wedge scanner: scan a barcode and press Enter. Enter prices on the selected products list.</p>
    <label className="form-label" htmlFor="catalogue-csv">Excel CSV import</label>
    <input id="catalogue-csv" type="file" accept=".csv,text/csv" className="form-control" disabled={disabled || busy}
      onChange={event => { const file = event.target.files?.[0]; event.target.value = ''; if (file) void load(file) }}/>
    <p className="small mt-2">Save Excel as UTF-8 CSV with headers Barcode,SellingPrice. Keep barcode cells as text. SellingPrice may be blank. Maximum 5,000 rows; matched in groups of 50.</p>
    {busy && <p role="status">Matching catalogue…</p>}
    {message && <p role="status">{message}</p>}
    {preview.length > 0 && <>
      <h4 className="h6">Import preview</h4>
      <div className="list-group overflow-auto" style={{ maxHeight: 320 }}>
        {preview.slice(previewPage * previewPageSize, (previewPage + 1) * previewPageSize).map(item => <div key={item.index} className="list-group-item">
          <strong>{item.product?.name ?? item.barcode}</strong>
          <small className="d-block">{item.product && selected.has(item.product.id) ? 'Already selected' : labels[item.status]} · {item.price}</small>
        </div>)}
      </div>
      {preview.length > previewPageSize && <div className="d-flex align-items-center justify-content-between gap-2 mt-2">
        <button type="button" className="btn btn-sm btn-outline-secondary" disabled={previewPage === 0} onClick={() => setPreviewPage(v => v - 1)}>Previous preview</button>
        <span className="small">{previewPage + 1} / {Math.ceil(preview.length / previewPageSize)}</span>
        <button type="button" className="btn btn-sm btn-outline-secondary" disabled={(previewPage + 1) * previewPageSize >= preview.length} onClick={() => setPreviewPage(v => v + 1)}>Next preview</button>
      </div>}
      <p className="small mt-2">{available.length} matching products can be added. {preview.length - available.length} rows skipped. Unmatched rows are not created.</p>
      <div className="d-flex gap-2">
        <button type="button" className="btn btn-outline-secondary" disabled={disabled || busy} onClick={() => setPreview([])}>Clear preview</button>
        <button type="button" className="btn btn-primary" disabled={disabled || busy || !available.length || available.length > remaining}
          onClick={() => { onAdd(available.flatMap(item => item.product ? [{ product: item.product, price: item.price }] : [])); setPreview([]) }}>Add matched rows</button>
      </div>
      {available.length > remaining && <p className="text-danger small">Save or remove selected products before importing this file.</p>}
    </>}
  </div>
}
