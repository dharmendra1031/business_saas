// Keep converted quantities exact to the same three decimals as the stock ledger.
export function baseQuantity(quantity: number, factor: number): number | null {
  if (!Number.isFinite(quantity) || quantity <= 0 || quantity > 9999999.999 ||
    !Number.isFinite(factor) || factor < 0.001 || factor > 9999999.999 ||
    Math.round(quantity * 1000) / 1000 !== quantity ||
    Math.round(factor * 1000) / 1000 !== factor) return null
  const scaled = BigInt(Math.round(quantity * 1000)) * BigInt(Math.round(factor * 1000))
  if (scaled % 1000n !== 0n || scaled / 1000n > 9999999999999n) return null
  return Number(scaled / 1000n) / 1000
}

function scaled(value: string, digits: number): bigint | null {
  if (!/^\d+(?:\.\d+)?$/.test(value)) return null
  const [whole, fraction = ''] = value.split('.')
  if (fraction.length > digits || whole.length > 10) return null
  return BigInt(whole + fraction.padEnd(digits, '0'))
}
export function openingValueCents(quantity: string, cost: string): bigint | null {
  const q = scaled(quantity, 3), c = scaled(cost, 2)
  if (q === null || c === null || q > 9999999999999n || c > 999999999999n) return null
  const value = (q * c + 500n) / 1000n
  return value <= 999999999999n ? value : null
}
export function displayOpeningValue(value: bigint) {
  return (value / 100n).toString() + '.' + (value % 100n).toString().padStart(2, '0')
}
